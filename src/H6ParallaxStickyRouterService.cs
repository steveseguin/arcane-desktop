using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Pure C# 7.3 faithful port of h6_p2p_parallax_router_ref (parallax_router.py):
    // - Strict arcane-cap-v1 capability advertisement validator (schema, bounds, CIDR, enums,
    //   duplicate JSON keys, non-finite numbers, control/BiDi chars, prompt-injection & secret rejection)
    // - Parallax scoring formula: EMA(tok/s) / (1 + q) - lambda * RTT + beta * prefixMatch
    //   with max(remote_queue, local_inflight) anti-double-count guard & deterministic peer_id tie-break
    // - Privacy-safe SHA-256 / HMAC-SHA256 sticky session pinning with bounded LRU + TTL eviction
    // - aux / compaction / ajax-router offloading to idle small-VRAM peers with clean fallback
    // - Per-peer circuit breaker (CLOSED -> OPEN -> HALF_OPEN -> CLOSED) and pre-first-token failover
    // - Defense-in-depth telemetry & error scrubbing integrating SwanSpeculativeToolGuard.RedactSecrets
    internal static class H6ParallaxConstants
    {
        internal const string CapSchema = ArcaneCapV1PeerListService.SchemaId;
        internal const int CapMinTtlMs = 1000;
        internal const int CapMaxTtlMs = 300000;
        internal const int CapMaxBytes = 61440;
        internal const int CapMaxLanCidrs = 16;
        internal const int CapMaxGpus = 32;
        internal const int CapMaxActiveModels = 16;
        internal const int CapMaxAliases = 16;
        internal const int CapMaxPrefixHashes = 64;
        internal const int MinSafeChunkBytes = 1024;
        internal const int MaxSafeChunkBytes = 61440;
        internal const int MinMaxMsgBytes = 1024;
        internal const int MaxMaxMsgBytes = 1048576;
        internal const int USplitMinK = 4;

        internal static readonly HashSet<int> CapWireVersions = new HashSet<int> { 1, 2 };

        internal static readonly string[] SessionHeadersPriority = {
            "x-claude-code-session-id",
            "x-arcane-session-id",
            "x-session-id"
        };

        internal static readonly HashSet<string> AllowedPausedReasons = new HashSet<string>(StringComparer.Ordinal) {
            "gaming", "local_priority", "thermal", "battery", "quota_exceeded"
        };

        internal static readonly HashSet<string> AllowedGpuVendors = new HashSet<string>(StringComparer.Ordinal) {
            "intel", "nvidia", "amd", "apple", "other"
        };

        internal static readonly HashSet<string> AllowedNativeDtypes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "fp32", "int8", "int4", "fp8_e4m3fn", "fp8_e4m3fnuz", "mxfp4", "nvfp4"
        };

        internal static readonly HashSet<string> AllowedWeightDtypes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "fp32", "int8", "int4_sym", "q4_k", "q6_k", "q8_0",
            "mxfp4", "nvfp4", "fp8_e4m3fn", "fp8_e4m3fnuz"
        };

        internal static readonly HashSet<string> AllowedKvDtypes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "q8_0", "k8v4", "int4", "fp4", "loomkv_pool"
        };

        internal static readonly HashSet<string> AllowedQualityModes = new HashSet<string>(StringComparer.Ordinal) {
            "lossless", "balanced", "speed"
        };

        internal static readonly HashSet<string> AllowedPrefixDigestKinds = new HashSet<string>(StringComparer.Ordinal) {
            "sha256_block256", "hmac_sha256_128_block256"
        };

        internal static readonly HashSet<string> AllowedEndpoints = new HashSet<string>(StringComparer.Ordinal) {
            "chat", "messages", "responses", "completions", "audio_transcriptions", "audio_speech", "realtime"
        };

        internal static readonly HashSet<string> AllowedPrivacyModes = new HashSet<string>(StringComparer.Ordinal) {
            "tier0_pinned_lan", "tier1_trusted_room", "tier2_usplit_swarm"
        };

        internal static readonly HashSet<string> AllowedLatencyClasses = new HashSet<string>(StringComparer.Ordinal) {
            "lan_sub1ms", "lan_sub5ms", "wan_low", "wan_high", "relay_turn"
        };

        internal static readonly HashSet<H6TaskClass> AuxiliaryTaskClasses = new HashSet<H6TaskClass> {
            H6TaskClass.Auxiliary,
            H6TaskClass.Compaction,
            H6TaskClass.AjaxRouter
        };

        internal static string ToWire(H6PrivacyMode mode)
        {
            switch (mode) {
                case H6PrivacyMode.Tier0PinnedLan: return "tier0_pinned_lan";
                case H6PrivacyMode.Tier1TrustedRoom: return "tier1_trusted_room";
                case H6PrivacyMode.Tier2USplitSwarm: return "tier2_usplit_swarm";
                default: throw new H6CapabilityValidationException("cap_bad_trust_tier", "unknown privacyMode");
            }
        }

        internal static bool TryParsePrivacyMode(string raw, out H6PrivacyMode mode)
        {
            mode = H6PrivacyMode.Tier2USplitSwarm;
            switch (raw) {
                case "tier0_pinned_lan": mode = H6PrivacyMode.Tier0PinnedLan; return true;
                case "tier1_trusted_room": mode = H6PrivacyMode.Tier1TrustedRoom; return true;
                case "tier2_usplit_swarm": mode = H6PrivacyMode.Tier2USplitSwarm; return true;
                default: return false;
            }
        }

        internal static int PrivacyRank(H6PrivacyMode mode)
        {
            switch (mode) {
                case H6PrivacyMode.Tier0PinnedLan: return 0;
                case H6PrivacyMode.Tier1TrustedRoom: return 1;
                case H6PrivacyMode.Tier2USplitSwarm: return 2;
                default: return int.MaxValue;
            }
        }

        internal static bool TryParseLatencyClass(string raw, out H6LatencyClass lc)
        {
            lc = H6LatencyClass.RelayTurn;
            switch (raw) {
                case "lan_sub1ms": lc = H6LatencyClass.LanSub1Ms; return true;
                case "lan_sub5ms": lc = H6LatencyClass.LanSub5Ms; return true;
                case "wan_low": lc = H6LatencyClass.WanLow; return true;
                case "wan_high": lc = H6LatencyClass.WanHigh; return true;
                case "relay_turn": lc = H6LatencyClass.RelayTurn; return true;
                default: return false;
            }
        }

        internal static string ToWire(H6TaskClass tc)
        {
            switch (tc) {
                case H6TaskClass.Primary: return "primary";
                case H6TaskClass.Auxiliary: return "auxiliary";
                case H6TaskClass.Compaction: return "compaction";
                case H6TaskClass.AjaxRouter: return "ajax-router";
                default: throw new H6RouterException("invalid_task_class", "unknown task_class");
            }
        }

        internal static H6TaskClass NormalizeTaskClass(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                throw new H6RouterException("invalid_task_class", "task_class must be a non-empty string");
            switch (raw.Trim().ToLowerInvariant()) {
                case "primary":
                case "chat":
                case "agent":
                    return H6TaskClass.Primary;
                case "auxiliary":
                case "aux":
                case "background":
                    return H6TaskClass.Auxiliary;
                case "compaction":
                case "compact":
                case "summary":
                    return H6TaskClass.Compaction;
                case "ajax-router":
                case "ajax_router":
                case "router":
                    return H6TaskClass.AjaxRouter;
                default:
                    throw new H6RouterException("invalid_task_class", "unknown task_class");
            }
        }

        internal static string ToWire(H6CircuitState state)
        {
            switch (state) {
                case H6CircuitState.Closed: return "CLOSED";
                case H6CircuitState.Open: return "OPEN";
                case H6CircuitState.HalfOpen: return "HALF_OPEN";
                default: return "OPEN";
            }
        }

        internal static string ToWire(H6FailureKind kind)
        {
            switch (kind) {
                case H6FailureKind.PeerDrop: return "peer_drop";
                case H6FailureKind.Timeout: return "timeout";
                case H6FailureKind.Http5xx: return "http_5xx";
                case H6FailureKind.TransportError: return "transport_error";
                default: return "transport_error";
            }
        }
    }

    internal enum H6PrivacyMode
    {
        Tier0PinnedLan,
        Tier1TrustedRoom,
        Tier2USplitSwarm
    }

    internal enum H6LatencyClass
    {
        LanSub1Ms,
        LanSub5Ms,
        WanLow,
        WanHigh,
        RelayTurn
    }

    internal enum H6TaskClass
    {
        Primary,
        Auxiliary,
        Compaction,
        AjaxRouter
    }

    internal enum H6CircuitState
    {
        Closed,
        Open,
        HalfOpen
    }

    internal enum H6FailureKind
    {
        PeerDrop,
        Timeout,
        Http5xx,
        TransportError
    }

    internal class H6RouterException : Exception
    {
        internal string Code { get; }
        internal string SafeMessage { get; }

        internal H6RouterException(string code, string message)
            : base(code + ": " + H6TelemetryScrubber.ScrubSensitiveText(message))
        {
            Code = code ?? "router_error";
            SafeMessage = H6TelemetryScrubber.ScrubSensitiveText(message);
        }
    }

    internal sealed class H6CapabilityValidationException : H6RouterException
    {
        internal H6CapabilityValidationException(string code, string message)
            : base(code, message)
        {
        }
    }

    internal sealed class H6NoEligiblePeerException : H6RouterException
    {
        internal H6NoEligiblePeerException(string code, string message)
            : base(code, message)
        {
        }
    }

    internal sealed class H6AttemptFailureException : Exception
    {
        internal H6FailureKind Kind { get; }
        internal string Detail { get; }
        internal bool EmittedFirstToken { get; }

        internal H6AttemptFailureException(H6FailureKind kind, string detail = "", bool emittedFirstToken = false)
            : base(H6ParallaxConstants.ToWire(kind) + ": " + H6TelemetryScrubber.ScrubSensitiveText(detail))
        {
            Kind = kind;
            Detail = H6TelemetryScrubber.ScrubSensitiveText(detail);
            EmittedFirstToken = emittedFirstToken;
        }
    }

    // Defense-in-depth scrubbing combining SwanSpeculativeToolGuard.RedactSecrets with
    // H6 ninja-p2p rules (ANSI/control/BiDi stripping, b70_/arcane_/pk-/xai-/hf_ keys,
    // room passwords, session header/key redaction, and caller-registered secrets).
    internal static class H6TelemetryScrubber
    {
        static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

        static readonly Regex AnsiRegex = new Regex(
            @"\x1b\[[0-9;?]*[ -/]*[@-~]",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        static readonly Regex ControlOrFormatRegex = new Regex(
            @"[\x00-\x1f\x7f-\x9f\u061c\u200b-\u200f\u2028-\u202e\u2066-\u2069\ufeff]",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        sealed class RedactRule
        {
            internal Regex Pattern { get; }
            internal string Replacement { get; }

            internal RedactRule(string pattern, string replacement)
            {
                Pattern = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
                Replacement = replacement;
            }
        }

        static readonly RedactRule[] Rules = {
            new RedactRule(@"(?i)\bBearer\s+[A-Za-z0-9._~+/=-]+", "Bearer [REDACTED]"),
            new RedactRule(@"(?i)\bBasic\s+[A-Za-z0-9+/=]{8,}", "Basic [REDACTED]"),
            new RedactRule(
                @"(?i)\b(NINJA_PASSWORD|ROOM_PASSWORD|P2P_PASSWORD|API_KEY|OPENAI_API_KEY|" +
                @"ANTHROPIC_API_KEY|HF_TOKEN|AUTH_TOKEN|ACCESS_TOKEN|REFRESH_TOKEN|" +
                @"SECRET|PASSWORD|PASSWD|TOKEN|PRIVATE_KEY|COOKIE|SET-COOKIE|" +
                @"AUTHORIZATION|X-API-KEY|X-CLAUDE-CODE-SESSION-ID|" +
                @"X-ARCANE-SESSION-ID|X-SESSION-ID|SESSION_ID|SESSION|SID)(\s*[:=]\s*)" +
                @"(?!\[REDACTED(?:_[A-Z]+)?\](?:\s|$|[,;}\]]))(?:\""[^\""]*\""|'[^']*'|[^\s,;}\]]+)",
                "$1$2[REDACTED]"),
            new RedactRule(
                @"(?i)([?&](?:api_key|apikey|token|access_token|password|pwd|secret|key|session|session_id)=)[^&#\s]+",
                "$1[REDACTED]"),
            new RedactRule(
                @"\b(?:eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{6,})\b",
                "[REDACTED_JWT]"),
            new RedactRule(@"\b(?:sk|pk|xai)-[A-Za-z0-9_-]{8,}\b", "[REDACTED_KEY]"),
            new RedactRule(@"\bhf_[A-Za-z0-9]{8,}\b", "[REDACTED_KEY]"),
            new RedactRule(@"\b(?:gh[pousr]_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{12,})\b", "[REDACTED_KEY]"),
            new RedactRule(@"\bAIza[0-9A-Za-z_-]{16,}\b", "[REDACTED_KEY]"),
            new RedactRule(@"\b(?:b70|arcane)_[A-Za-z0-9_-]{8,}\b", "[REDACTED_KEY]")
        };

        static readonly HashSet<string> SensitiveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "authorization", "api_key", "apikey", "token", "password", "passwd", "secret",
            "cookie", "set-cookie", "x-api-key", "x-claude-code-session-id",
            "x-arcane-session-id", "x-session-id", "raw_session_id", "client_session_key",
            "ninja_password", "room_password", "p2p_password", "hmac_key", "session_hash_salt"
        };

        internal static bool HasControlOrAnsi(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try {
                return ControlOrFormatRegex.IsMatch(text) || AnsiRegex.IsMatch(text);
            } catch (RegexMatchTimeoutException) {
                return true;
            }
        }

        internal static string ScrubSensitiveText(string text, IEnumerable<string> extraSecrets = null)
        {
            if (text == null) return "";
            string cleaned = text;
            try {
                cleaned = AnsiRegex.Replace(cleaned, "");
                cleaned = ControlOrFormatRegex.Replace(cleaned, " ");
                cleaned = SwanSpeculativeToolGuard.RedactSecrets(cleaned);
                for (int i = 0; i < Rules.Length; i++) {
                    cleaned = Rules[i].Pattern.Replace(cleaned, Rules[i].Replacement);
                }
            } catch (RegexMatchTimeoutException) {
                return "[REDACTED_REGEX_TIMEOUT]";
            }

            if (extraSecrets != null) {
                foreach (string secret in extraSecrets) {
                    if (!string.IsNullOrEmpty(secret) && secret.Length >= 6 &&
                        cleaned.IndexOf(secret, StringComparison.Ordinal) >= 0) {
                        cleaned = cleaned.Replace(secret, "[REDACTED]");
                    }
                }
            }
            return cleaned;
        }

        internal static object ScrubTelemetryRecord(object value, IEnumerable<string> extraSecrets = null)
        {
            if (value == null || value is bool) return value;
            if (value is int || value is long || value is short || value is byte ||
                value is uint || value is ulong || value is ushort || value is sbyte)
                return value;
            if (value is double d)
                return H6NumericHelpers.IsFinite(d) ? (object)Math.Round(d, 6) : null;
            if (value is float f)
                return H6NumericHelpers.IsFinite(f) ? (object)Math.Round((double)f, 6) : null;
            if (value is decimal dec)
                return Math.Round((double)dec, 6);
            if (value is string s)
                return ScrubSensitiveText(s, extraSecrets);

            var map = value as IDictionary<string, object>;
            if (map != null) {
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var kv in map) {
                    string safeKey = ScrubSensitiveText(kv.Key ?? "", extraSecrets);
                    if (SensitiveKeys.Contains(safeKey))
                        result[safeKey] = "[REDACTED]";
                    else
                        result[safeKey] = ScrubTelemetryRecord(kv.Value, extraSecrets);
                }
                return result;
            }

            var seq = value as System.Collections.IEnumerable;
            if (seq != null) {
                var list = new List<object>();
                foreach (object item in seq)
                    list.Add(ScrubTelemetryRecord(item, extraSecrets));
                return list.ToArray();
            }

            return ScrubSensitiveText(value.ToString(), extraSecrets);
        }
    }

    internal static class H6NumericHelpers
    {
        internal static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        internal static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static double CheckNonNegNum(double val, string name)
        {
            if (!IsFinite(val) || val < 0.0)
                throw new H6RouterException("invalid_score_input", name + " must be a finite number >= 0");
            return val;
        }

        internal static string BytesToLowerHex(byte[] bytes, int maxHexChars = -1)
        {
            int len = bytes == null ? 0 : bytes.Length;
            int outChars = maxHexChars >= 0 && maxHexChars < len * 2 ? maxHexChars : len * 2;
            var sb = new StringBuilder(outChars);
            for (int i = 0; i < len && sb.Length < outChars; i++) {
                string hx = bytes[i].ToString("x2", CultureInfo.InvariantCulture);
                if (sb.Length + 2 <= outChars)
                    sb.Append(hx);
                else
                    sb.Append(hx[0]);
            }
            return sb.ToString();
        }
    }

    // Validated capability models (arcane-cap-v1).
    internal sealed class H6TrustCap
    {
        internal string[] LanCidrs { get; set; } = Array.Empty<string>();
        internal string CertFingerprint { get; set; } = "";
        internal bool SignalingEncrypted { get; set; }
        internal bool AllowRelayTurn { get; set; }
    }

    internal sealed class H6QuotaCap
    {
        internal long MaxConcurrentReqs { get; set; }
        internal long ActiveReqs { get; set; }
        internal long MaxTokensPerMin { get; set; }
        internal long TokensUsedLastMin { get; set; }
        internal long MaxPromptTokens { get; set; }
        internal long DailyTokenBudgetRemaining { get; set; }
        internal string PausedReason { get; set; }
        internal long RetryAfterSec { get; set; }
    }

    internal sealed class H6GpuCap
    {
        internal string Vendor { get; set; } = "";
        internal string Arch { get; set; } = "";
        internal string Name { get; set; } = "";
        internal long VramTotalMb { get; set; }
        internal long VramFreeMb { get; set; }
        internal double BwGbps { get; set; }
        internal double PrefillTflopsBf16 { get; set; }
        internal bool IsDisplay { get; set; }
        internal string[] NativeDtypes { get; set; } = Array.Empty<string>();
    }

    internal sealed class H6ActiveModelCap
    {
        internal string Id { get; set; } = "";
        internal string[] Aliases { get; set; } = Array.Empty<string>();
        internal string ModelSha256 { get; set; } = "";
        internal string TokenizerSha256 { get; set; }
        internal string AdapterSha256 { get; set; }
        internal string MmprojSha256 { get; set; }
        internal string Quant { get; set; } = "";
        internal string WeightDtypeTag { get; set; } = "";
        internal string KvDtype { get; set; } = "";
        internal string QualityMode { get; set; } = "";
        internal long HiddenDim { get; set; }
        internal long LayersTotal { get; set; }
        internal long LayersHostedStart { get; set; }
        internal long LayersHostedEnd { get; set; }
        internal double PerLayerWeightMb { get; set; }
        internal long PerTokenKvBytes { get; set; }
        internal long RecurrentStateBytesPerSlot { get; set; }
        internal long CtxMax { get; set; }
        internal long KvFreeSlots { get; set; }
        internal long KvFreeTokens { get; set; }
        internal double? MeasuredDecodeTokS { get; set; }
        internal double? MeasuredPrefillTokS { get; set; }
        internal long QueueDepth { get; set; }
        internal long InFlightTokens { get; set; }
        internal string PrefixDigestKind { get; set; } = "";
        internal string[] WarmPrefixHashes { get; set; } = Array.Empty<string>();
    }

    internal sealed class H6SupportsCap
    {
        internal bool BinaryLane { get; set; }
        internal int BinHeaderVersion { get; set; }
        internal long MaxMessageSize { get; set; }
        internal long SafeChunkCapBytes { get; set; }
        internal bool PipelineWorker { get; set; }
        internal bool USplitLocal { get; set; }
        internal int USplitMinK { get; set; }
        internal bool Int8Activations { get; set; }
        internal bool AudioStream { get; set; }
        internal string[] Endpoints { get; set; } = Array.Empty<string>();
    }

    internal sealed class H6ArcaneCapability
    {
        internal string Schema { get; set; } = H6ParallaxConstants.CapSchema;
        internal int WireVersion { get; set; }
        internal string PeerId { get; set; } = "";
        internal string InstanceId { get; set; } = "";
        internal long Seq { get; set; }
        internal long TimestampMs { get; set; }
        internal int TtlMs { get; set; }
        internal string Runtime { get; set; } = "";
        internal H6PrivacyMode PrivacyMode { get; set; }
        internal bool ZeroArchive { get; set; }
        internal H6LatencyClass LatencyClass { get; set; }
        internal H6TrustCap Trust { get; set; }
        internal H6QuotaCap Quota { get; set; }
        internal H6GpuCap[] Gpus { get; set; } = Array.Empty<H6GpuCap>();
        internal long HostRamFreeMb { get; set; }
        internal H6ActiveModelCap[] ActiveModels { get; set; } = Array.Empty<H6ActiveModelCap>();
        internal H6SupportsCap Supports { get; set; }

        internal long TotalVramMb
        {
            get
            {
                long total = 0;
                if (Gpus != null) {
                    for (int i = 0; i < Gpus.Length; i++)
                        total += Gpus[i].VramTotalMb;
                }
                return total;
            }
        }

        internal long FreeVramMb
        {
            get
            {
                long total = 0;
                if (Gpus != null) {
                    for (int i = 0; i < Gpus.Length; i++)
                        total += Gpus[i].VramFreeMb;
                }
                return total;
            }
        }

        internal H6ActiveModelCap FindModel(string modelId)
        {
            if (ActiveModels == null || string.IsNullOrEmpty(modelId)) return null;
            for (int i = 0; i < ActiveModels.Length; i++) {
                var m = ActiveModels[i];
                if (string.Equals(m.Id, modelId, StringComparison.Ordinal)) return m;
                if (m.Aliases != null && m.Aliases.Any(a => string.Equals(a, modelId, StringComparison.Ordinal)))
                    return m;
            }
            return null;
        }
    }

    // Strict arcane-cap-v1 payload validator integrating ToolChoiceValidator.TryParseStrictJson.
    internal static class H6CapabilityValidator
    {
        static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

        // Use \A...\z so trailing '\n' is strictly rejected (matching Python re.fullmatch).
        static readonly Regex IdRegex = new Regex(@"\A[A-Za-z0-9_:-]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        static readonly Regex CidrRegex = new Regex(@"\A[0-9a-fA-F.:]+/[0-9]{1,3}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        static readonly Regex CertFpRegex = new Regex(@"\Asha256:[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        static readonly Regex Hex64Regex = new Regex(@"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        internal static readonly Regex Hex32Regex = new Regex(@"\A[0-9a-fA-F]{32}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);

        static readonly Regex[] InjectionOrSecretPatterns = {
            new Regex(@"ignore\s+(?:all\s+)?(?:previous|prior|above)\s+instructions?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"disregard\s+(?:all\s+)?(?:previous|prior|above)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"override\s+(?:system|safety|policy|instructions?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"you\s+are\s+now\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"<\|(?:im_start|im_end|system|user|assistant|endoftext)\|>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\[/?INST\]|<<SYS>>|<</SYS>>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"###\s*(?:system|instruction|prompt)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"(?:^|\s)(?:system|assistant|developer)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\btool_call\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bBearer\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bBasic\s+[A-Za-z0-9+/=]{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:NINJA_PASSWORD|ROOM_PASSWORD|P2P_PASSWORD|API_KEY|AUTH_TOKEN)\s*[:=]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:sk|pk|xai)-[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bhf_[A-Za-z0-9]{8,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:gh[pousr]_[A-Za-z0-9]{12,}|github_pat_[A-Za-z0-9_]{12,})", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:b70|arcane)_[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)
        };

        static readonly HashSet<string> RootRequired = new HashSet<string>(StringComparer.Ordinal) {
            "schema", "wireVersion", "peerId", "instanceId", "seq", "timestampMs", "ttlMs",
            "runtime", "privacyMode", "zeroArchive", "latencyClass", "trust", "quota",
            "gpus", "hostRamFreeMb", "activeModels", "supports"
        };

        static readonly HashSet<string> TrustRequired = new HashSet<string>(StringComparer.Ordinal) {
            "lanCidrs", "certFingerprint", "signalingEncrypted", "allowRelayTurn"
        };

        static readonly HashSet<string> QuotaRequired = new HashSet<string>(StringComparer.Ordinal) {
            "maxConcurrentReqs", "activeReqs", "maxTokensPerMin", "tokensUsedLastMin",
            "maxPromptTokens", "dailyTokenBudgetRemaining", "pausedReason", "retryAfterSec"
        };

        static readonly HashSet<string> GpuRequired = new HashSet<string>(StringComparer.Ordinal) {
            "vendor", "arch", "name", "vramTotalMb", "vramFreeMb", "bwGbps",
            "prefillTflopsBf16", "isDisplay", "nativeDtypes"
        };

        static readonly HashSet<string> ModelRequired = new HashSet<string>(StringComparer.Ordinal) {
            "id", "aliases", "modelSha256", "tokenizerSha256", "adapterSha256", "mmprojSha256",
            "quant", "weightDtypeTag", "kvDtype", "qualityMode", "hiddenDim", "layersTotal",
            "layersHosted", "perLayerWeightMb", "perTokenKvBytes", "recurrentStateBytesPerSlot",
            "ctxMax", "kvFreeSlots", "kvFreeTokens", "queueDepth", "inFlightTokens",
            "prefixDigestKind", "warmPrefixHashes"
        };

        static readonly HashSet<string> ModelAllowed = new HashSet<string>(ModelRequired, StringComparer.Ordinal) {
            "measuredDecodeTokS", "measuredPrefillTokS"
        };

        static readonly HashSet<string> SupportsRequired = new HashSet<string>(StringComparer.Ordinal) {
            "binaryLane", "binHeaderVersion", "maxMessageSize", "safeChunkCapBytes",
            "pipelineWorker", "uSplitLocal", "uSplitMinK", "int8Activations",
            "audioStream", "endpoints"
        };

        internal static bool IsValidHex32(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            try { return Hex32Regex.IsMatch(value); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        internal static H6ArcaneCapability ParseCapabilityJson(string raw, int maxBytes = H6ParallaxConstants.CapMaxBytes)
        {
            if (raw == null)
                throw new H6CapabilityValidationException("cap_bad_type", "raw capability payload must be a string or bytes");

            byte[] rawBytes;
            try {
                rawBytes = new UTF8Encoding(false, true).GetBytes(raw);
            } catch (EncoderFallbackException) {
                throw new H6CapabilityValidationException("cap_bad_utf8", "capability payload contains invalid UTF-16/UTF-8 sequence");
            }
            return ParseCapabilityJson(rawBytes, maxBytes);
        }

        internal static H6ArcaneCapability ParseCapabilityJson(byte[] rawBytes, int maxBytes = H6ParallaxConstants.CapMaxBytes)
        {
            if (rawBytes == null)
                throw new H6CapabilityValidationException("cap_bad_type", "raw capability payload must be a string or bytes");
            if (rawBytes.Length > maxBytes)
                throw new H6CapabilityValidationException("cap_too_large", "capability payload exceeds " + maxBytes + " bytes");

            string decoded;
            try {
                decoded = new UTF8Encoding(false, true).GetString(rawBytes);
            } catch (DecoderFallbackException) {
                throw new H6CapabilityValidationException("cap_bad_utf8", "capability payload is not valid UTF-8");
            }

            object parsed;
            string errCode;
            string errMsg;
            if (!ToolChoiceValidator.TryParseStrictJson(decoded, out parsed, out errCode, out errMsg)) {
                string mappedCode = "cap_bad_json";
                if (string.Equals(errCode, "duplicate_json_key", StringComparison.Ordinal))
                    mappedCode = "cap_duplicate_key";
                else if (string.Equals(errCode, "payload_too_large", StringComparison.Ordinal))
                    mappedCode = "cap_too_large";
                else if (!string.IsNullOrEmpty(errMsg) &&
                         (errMsg.IndexOf("NaN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          errMsg.IndexOf("Infinity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          errMsg.IndexOf("bare token", StringComparison.OrdinalIgnoreCase) >= 0))
                    mappedCode = "cap_non_finite";
                throw new H6CapabilityValidationException(mappedCode, errMsg ?? "invalid JSON capability payload");
            }

            return ValidateObject(parsed, maxBytes);
        }

        internal static H6ArcaneCapability ValidateObject(object payload, int maxBytes = H6ParallaxConstants.CapMaxBytes)
        {
            var obj = CheckObjectKeys(payload, RootRequired, RootRequired, "$");

            EnsureFiniteJsonTree(obj, 0);
            string serialized;
            try {
                serialized = Json.Write(obj);
            } catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) {
                throw new H6CapabilityValidationException("cap_non_finite", "payload contains non-JSON or non-finite values");
            }
            if (Encoding.UTF8.GetByteCount(serialized) > maxBytes)
                throw new H6CapabilityValidationException("cap_too_large", "capability payload exceeds " + maxBytes + " bytes");

            object rawSchema;
            if (!obj.TryGetValue("schema", out rawSchema) || !(rawSchema is string schema) ||
                !string.Equals(schema, H6ParallaxConstants.CapSchema, StringComparison.Ordinal)) {
                throw new H6CapabilityValidationException("cap_bad_schema", "schema must equal '" + H6ParallaxConstants.CapSchema + "'");
            }

            int wireVersion = (int)CheckInt(obj["wireVersion"], "$.wireVersion", 1, 2);
            if (!H6ParallaxConstants.CapWireVersions.Contains(wireVersion))
                throw new H6CapabilityValidationException("cap_bad_wire_version", "unsupported wireVersion");

            string peerId = CheckPattern(obj["peerId"], IdRegex, "$.peerId", "cap_bad_peer_id");
            string instanceId = CheckPattern(obj["instanceId"], IdRegex, "$.instanceId", "cap_bad_instance_id");
            long seq = CheckInt(obj["seq"], "$.seq", 0, null);
            long timestampMs = CheckInt(obj["timestampMs"], "$.timestampMs", 0, null);
            int ttlMs = (int)CheckInt(obj["ttlMs"], "$.ttlMs", H6ParallaxConstants.CapMinTtlMs, H6ParallaxConstants.CapMaxTtlMs);
            string runtime = CheckSafeText(obj["runtime"], "$.runtime", 1, 64);

            string privacyRaw = CheckEnum(obj["privacyMode"], H6ParallaxConstants.AllowedPrivacyModes, "$.privacyMode", "cap_bad_trust_tier");
            H6PrivacyMode privacyMode;
            if (!H6ParallaxConstants.TryParsePrivacyMode(privacyRaw, out privacyMode))
                throw new H6CapabilityValidationException("cap_bad_trust_tier", "$.privacyMode has unknown value");

            bool zeroArchive = CheckBool(obj["zeroArchive"], "$.zeroArchive");

            string latencyRaw = CheckEnum(obj["latencyClass"], H6ParallaxConstants.AllowedLatencyClasses, "$.latencyClass", "cap_bad_latency_class");
            H6LatencyClass latencyClass;
            if (!H6ParallaxConstants.TryParseLatencyClass(latencyRaw, out latencyClass))
                throw new H6CapabilityValidationException("cap_bad_latency_class", "$.latencyClass has unknown value");

            // trust
            var tObj = CheckObjectKeys(obj["trust"], TrustRequired, TrustRequired, "$.trust");
            var cidrsArr = tObj["lanCidrs"] as object[];
            if (cidrsArr == null || cidrsArr.Length > H6ParallaxConstants.CapMaxLanCidrs)
                throw new H6CapabilityValidationException("cap_bad_cidrs", "$.trust.lanCidrs must be an array (<=16)");
            var cidrs = new string[cidrsArr.Length];
            for (int i = 0; i < cidrsArr.Length; i++) {
                string c = CheckPattern(cidrsArr[i], CidrRegex, "$.trust.lanCidrs[" + i + "]", "cap_bad_cidr");
                if (!IsValidCidr(c))
                    throw new H6CapabilityValidationException("cap_bad_cidr", "$.trust.lanCidrs[" + i + "] is not a valid CIDR network");
                cidrs[i] = c;
            }
            string certFp = CheckPattern(tObj["certFingerprint"], CertFpRegex, "$.trust.certFingerprint", "cap_bad_cert_fingerprint");
            var trust = new H6TrustCap {
                LanCidrs = cidrs,
                CertFingerprint = certFp.ToLowerInvariant(),
                SignalingEncrypted = CheckBool(tObj["signalingEncrypted"], "$.trust.signalingEncrypted"),
                AllowRelayTurn = CheckBool(tObj["allowRelayTurn"], "$.trust.allowRelayTurn")
            };

            // quota
            var qObj = CheckObjectKeys(obj["quota"], QuotaRequired, QuotaRequired, "$.quota");
            object pausedObj = qObj["pausedReason"];
            string pausedReason = null;
            if (pausedObj != null) {
                if (!(pausedObj is string pr) || !H6ParallaxConstants.AllowedPausedReasons.Contains(pr))
                    throw new H6CapabilityValidationException("cap_bad_paused_reason", "$.quota.pausedReason unknown value");
                pausedReason = pr;
            }
            var quota = new H6QuotaCap {
                MaxConcurrentReqs = CheckInt(qObj["maxConcurrentReqs"], "$.quota.maxConcurrentReqs", 0, null),
                ActiveReqs = CheckInt(qObj["activeReqs"], "$.quota.activeReqs", 0, null),
                MaxTokensPerMin = CheckInt(qObj["maxTokensPerMin"], "$.quota.maxTokensPerMin", 0, null),
                TokensUsedLastMin = CheckInt(qObj["tokensUsedLastMin"], "$.quota.tokensUsedLastMin", 0, null),
                MaxPromptTokens = CheckInt(qObj["maxPromptTokens"], "$.quota.maxPromptTokens", 0, null),
                DailyTokenBudgetRemaining = CheckInt(qObj["dailyTokenBudgetRemaining"], "$.quota.dailyTokenBudgetRemaining", 0, null),
                PausedReason = pausedReason,
                RetryAfterSec = CheckInt(qObj["retryAfterSec"], "$.quota.retryAfterSec", 0, null)
            };

            // gpus
            var gpusArr = obj["gpus"] as object[];
            if (gpusArr == null || gpusArr.Length > H6ParallaxConstants.CapMaxGpus)
                throw new H6CapabilityValidationException("cap_bad_gpus", "$.gpus must be an array (<=" + H6ParallaxConstants.CapMaxGpus + ")");
            var gpus = new H6GpuCap[gpusArr.Length];
            for (int i = 0; i < gpusArr.Length; i++) {
                string gPath = "$.gpus[" + i + "]";
                var gObj = CheckObjectKeys(gpusArr[i], GpuRequired, GpuRequired, gPath);
                long vramTotal = CheckInt(gObj["vramTotalMb"], gPath + ".vramTotalMb", 0, null);
                long vramFree = CheckInt(gObj["vramFreeMb"], gPath + ".vramFreeMb", 0, null);
                if (vramFree > vramTotal)
                    throw new H6CapabilityValidationException("cap_bad_vram", gPath + ".vramFreeMb (" + vramFree + ") exceeds vramTotalMb (" + vramTotal + ")");

                var dtypesArr = gObj["nativeDtypes"] as object[];
                if (dtypesArr == null)
                    throw new H6CapabilityValidationException("cap_bad_dtypes", gPath + ".nativeDtypes must be an array");
                var seenDtypes = new HashSet<string>(StringComparer.Ordinal);
                var nativeDtypes = new string[dtypesArr.Length];
                for (int d = 0; d < dtypesArr.Length; d++) {
                    string dt = CheckEnum(dtypesArr[d], H6ParallaxConstants.AllowedNativeDtypes, gPath + ".nativeDtypes[" + d + "]");
                    if (!seenDtypes.Add(dt))
                        throw new H6CapabilityValidationException("cap_duplicate_item", gPath + ".nativeDtypes contains duplicate '" + dt + "'");
                    nativeDtypes[d] = dt;
                }

                gpus[i] = new H6GpuCap {
                    Vendor = CheckEnum(gObj["vendor"], H6ParallaxConstants.AllowedGpuVendors, gPath + ".vendor"),
                    Arch = CheckSafeText(gObj["arch"], gPath + ".arch", 1, 32),
                    Name = CheckSafeText(gObj["name"], gPath + ".name", 1, 128),
                    VramTotalMb = vramTotal,
                    VramFreeMb = vramFree,
                    BwGbps = CheckNum(gObj["bwGbps"], gPath + ".bwGbps", 0.0, false).Value,
                    PrefillTflopsBf16 = CheckNum(gObj["prefillTflopsBf16"], gPath + ".prefillTflopsBf16", 0.0, false).Value,
                    IsDisplay = CheckBool(gObj["isDisplay"], gPath + ".isDisplay"),
                    NativeDtypes = nativeDtypes
                };
            }

            long hostRamFreeMb = CheckInt(obj["hostRamFreeMb"], "$.hostRamFreeMb", 0, null);

            // activeModels
            var modelsArr = obj["activeModels"] as object[];
            if (modelsArr == null || modelsArr.Length > H6ParallaxConstants.CapMaxActiveModels)
                throw new H6CapabilityValidationException("cap_bad_models", "$.activeModels must be an array (<=" + H6ParallaxConstants.CapMaxActiveModels + ")");
            var seenModelIds = new HashSet<string>(StringComparer.Ordinal);
            var activeModels = new H6ActiveModelCap[modelsArr.Length];
            for (int i = 0; i < modelsArr.Length; i++) {
                string mPath = "$.activeModels[" + i + "]";
                var mObj = CheckObjectKeys(modelsArr[i], ModelRequired, ModelAllowed, mPath);
                string mid = CheckSafeText(mObj["id"], mPath + ".id", 1, 128);
                if (!seenModelIds.Add(mid))
                    throw new H6CapabilityValidationException("cap_duplicate_model", "duplicate activeModels id '" + mid + "'");

                var aliasesArr = mObj["aliases"] as object[];
                if (aliasesArr == null || aliasesArr.Length > H6ParallaxConstants.CapMaxAliases)
                    throw new H6CapabilityValidationException("cap_bad_aliases", mPath + ".aliases must be an array (<=" + H6ParallaxConstants.CapMaxAliases + ")");
                var aliases = new string[aliasesArr.Length];
                for (int a = 0; a < aliasesArr.Length; a++)
                    aliases[a] = CheckSafeText(aliasesArr[a], mPath + ".aliases[" + a + "]", 1, 64);

                string modelSha256 = CheckPattern(mObj["modelSha256"], Hex64Regex, mPath + ".modelSha256", "cap_bad_sha256").ToLowerInvariant();
                long layersTotal = CheckInt(mObj["layersTotal"], mPath + ".layersTotal", 1, null);
                var hostedArr = mObj["layersHosted"] as object[];
                if (hostedArr == null || hostedArr.Length != 2)
                    throw new H6CapabilityValidationException("cap_bad_layers_hosted", mPath + ".layersHosted must be a 2-element integer array");
                long lh0 = CheckInt(hostedArr[0], mPath + ".layersHosted[0]", 0, null);
                long lh1 = CheckInt(hostedArr[1], mPath + ".layersHosted[1]", 0, null);
                if (lh0 > lh1 || lh1 > layersTotal)
                    throw new H6CapabilityValidationException("cap_bad_layers_hosted", mPath + ".layersHosted bounds invalid for layersTotal=" + layersTotal);

                var prefixesArr = mObj["warmPrefixHashes"] as object[];
                if (prefixesArr == null || prefixesArr.Length > H6ParallaxConstants.CapMaxPrefixHashes)
                    throw new H6CapabilityValidationException("cap_bad_prefixes", mPath + ".warmPrefixHashes must be an array (<=" + H6ParallaxConstants.CapMaxPrefixHashes + ")");
                var warmPrefixes = new string[prefixesArr.Length];
                for (int p = 0; p < prefixesArr.Length; p++)
                    warmPrefixes[p] = CheckPattern(prefixesArr[p], Hex32Regex, mPath + ".warmPrefixHashes[" + p + "]", "cap_bad_prefix_hash").ToLowerInvariant();

                object rawDecode = null;
                mObj.TryGetValue("measuredDecodeTokS", out rawDecode);
                object rawPrefill = null;
                mObj.TryGetValue("measuredPrefillTokS", out rawPrefill);

                activeModels[i] = new H6ActiveModelCap {
                    Id = mid,
                    Aliases = aliases,
                    ModelSha256 = modelSha256,
                    TokenizerSha256 = CheckOptionalHex64(mObj["tokenizerSha256"], mPath + ".tokenizerSha256"),
                    AdapterSha256 = CheckOptionalHex64(mObj["adapterSha256"], mPath + ".adapterSha256"),
                    MmprojSha256 = CheckOptionalHex64(mObj["mmprojSha256"], mPath + ".mmprojSha256"),
                    Quant = CheckSafeText(mObj["quant"], mPath + ".quant", 1, 64),
                    WeightDtypeTag = CheckEnum(mObj["weightDtypeTag"], H6ParallaxConstants.AllowedWeightDtypes, mPath + ".weightDtypeTag", "cap_bad_dtype_tag"),
                    KvDtype = CheckEnum(mObj["kvDtype"], H6ParallaxConstants.AllowedKvDtypes, mPath + ".kvDtype"),
                    QualityMode = CheckEnum(mObj["qualityMode"], H6ParallaxConstants.AllowedQualityModes, mPath + ".qualityMode"),
                    HiddenDim = CheckInt(mObj["hiddenDim"], mPath + ".hiddenDim", 1, null),
                    LayersTotal = layersTotal,
                    LayersHostedStart = lh0,
                    LayersHostedEnd = lh1,
                    PerLayerWeightMb = CheckNum(mObj["perLayerWeightMb"], mPath + ".perLayerWeightMb", 0.0, false).Value,
                    PerTokenKvBytes = CheckInt(mObj["perTokenKvBytes"], mPath + ".perTokenKvBytes", 0, null),
                    RecurrentStateBytesPerSlot = CheckInt(mObj["recurrentStateBytesPerSlot"], mPath + ".recurrentStateBytesPerSlot", 0, null),
                    CtxMax = CheckInt(mObj["ctxMax"], mPath + ".ctxMax", 1, null),
                    KvFreeSlots = CheckInt(mObj["kvFreeSlots"], mPath + ".kvFreeSlots", 0, null),
                    KvFreeTokens = CheckInt(mObj["kvFreeTokens"], mPath + ".kvFreeTokens", 0, null),
                    MeasuredDecodeTokS = CheckNum(rawDecode, mPath + ".measuredDecodeTokS", 0.0, true),
                    MeasuredPrefillTokS = CheckNum(rawPrefill, mPath + ".measuredPrefillTokS", 0.0, true),
                    QueueDepth = CheckInt(mObj["queueDepth"], mPath + ".queueDepth", 0, null),
                    InFlightTokens = CheckInt(mObj["inFlightTokens"], mPath + ".inFlightTokens", 0, null),
                    PrefixDigestKind = CheckEnum(mObj["prefixDigestKind"], H6ParallaxConstants.AllowedPrefixDigestKinds, mPath + ".prefixDigestKind"),
                    WarmPrefixHashes = warmPrefixes
                };
            }

            // supports
            var sObj = CheckObjectKeys(obj["supports"], SupportsRequired, SupportsRequired, "$.supports");
            var epsArr = sObj["endpoints"] as object[];
            if (epsArr == null)
                throw new H6CapabilityValidationException("cap_bad_endpoints", "$.supports.endpoints must be an array");
            var seenEps = new HashSet<string>(StringComparer.Ordinal);
            var endpoints = new string[epsArr.Length];
            for (int e = 0; e < epsArr.Length; e++) {
                string ep = CheckEnum(epsArr[e], H6ParallaxConstants.AllowedEndpoints, "$.supports.endpoints[" + e + "]");
                if (!seenEps.Add(ep))
                    throw new H6CapabilityValidationException("cap_duplicate_item", "$.supports.endpoints contains duplicate '" + ep + "'");
                endpoints[e] = ep;
            }

            var supports = new H6SupportsCap {
                BinaryLane = CheckBool(sObj["binaryLane"], "$.supports.binaryLane"),
                BinHeaderVersion = (int)CheckInt(sObj["binHeaderVersion"], "$.supports.binHeaderVersion", 1, 2),
                MaxMessageSize = CheckInt(sObj["maxMessageSize"], "$.supports.maxMessageSize", H6ParallaxConstants.MinMaxMsgBytes, H6ParallaxConstants.MaxMaxMsgBytes),
                SafeChunkCapBytes = CheckInt(sObj["safeChunkCapBytes"], "$.supports.safeChunkCapBytes", H6ParallaxConstants.MinSafeChunkBytes, H6ParallaxConstants.MaxSafeChunkBytes),
                PipelineWorker = CheckBool(sObj["pipelineWorker"], "$.supports.pipelineWorker"),
                USplitLocal = CheckBool(sObj["uSplitLocal"], "$.supports.uSplitLocal"),
                USplitMinK = (int)CheckInt(sObj["uSplitMinK"], "$.supports.uSplitMinK", H6ParallaxConstants.USplitMinK, null),
                Int8Activations = CheckBool(sObj["int8Activations"], "$.supports.int8Activations"),
                AudioStream = CheckBool(sObj["audioStream"], "$.supports.audioStream"),
                Endpoints = endpoints
            };

            return new H6ArcaneCapability {
                Schema = schema,
                WireVersion = wireVersion,
                PeerId = peerId,
                InstanceId = instanceId,
                Seq = seq,
                TimestampMs = timestampMs,
                TtlMs = ttlMs,
                Runtime = runtime,
                PrivacyMode = privacyMode,
                ZeroArchive = zeroArchive,
                LatencyClass = latencyClass,
                Trust = trust,
                Quota = quota,
                Gpus = gpus,
                HostRamFreeMb = hostRamFreeMb,
                ActiveModels = activeModels,
                Supports = supports
            };
        }

        // Bridges an existing ArcaneCapV1PeerEntry (from ArcaneCapV1PeerListService) into a validated
        // H6ArcaneCapability advertisement without loosening any validation rules.
        internal static H6ArcaneCapability FromPeerListEntry(
            ArcaneCapV1PeerEntry entry,
            long seq = 1,
            string instanceId = "peer-list-v1",
            long timestampMs = 0,
            int ttlMs = 60000,
            H6PrivacyMode privacyMode = H6PrivacyMode.Tier1TrustedRoom,
            H6LatencyClass latencyClass = H6LatencyClass.LanSub5Ms,
            double defaultDecodeTokS = 40.0,
            long maxConcurrentReqs = 8)
        {
            if (entry == null)
                throw new H6CapabilityValidationException("cap_bad_type", "peer entry must not be null");
            if (!string.Equals(entry.Schema, ArcaneCapV1PeerListService.SchemaId, StringComparison.Ordinal))
                throw new H6CapabilityValidationException("cap_bad_schema", "peer entry schema must equal '" + ArcaneCapV1PeerListService.SchemaId + "'");
            if (!H6NumericHelpers.IsFinite(entry.TotalVramGb) || entry.TotalVramGb < 0.0)
                throw new H6CapabilityValidationException("cap_bad_vram", "peer entry TotalVramGb must be finite >= 0");
            if (entry.LatencyMs.HasValue && (!H6NumericHelpers.IsFinite(entry.LatencyMs.Value) || entry.LatencyMs.Value < 0.0))
                throw new H6CapabilityValidationException("cap_out_of_range", "peer entry LatencyMs must be finite >= 0");

            string certDigest = H6ParallaxStickyRouterService.Sha256Hex("cert-" + (entry.PeerId ?? ""));
            var gpusList = new List<object>();
            if (entry.Gpus != null && entry.Gpus.Length > 0) {
                foreach (var g in entry.Gpus) {
                    if (g == null) continue;
                    long totalMb = (long)Math.Round(Math.Max(0.0, g.VramGb) * 1024.0);
                    string vendor = InferVendor(g.Name);
                    gpusList.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["vendor"] = vendor,
                        ["arch"] = vendor == "intel" ? "xe2" : "generic",
                        ["name"] = string.IsNullOrWhiteSpace(g.Name) ? "Unknown GPU" : g.Name,
                        ["vramTotalMb"] = totalMb,
                        ["vramFreeMb"] = totalMb,
                        ["bwGbps"] = 0.0,
                        ["prefillTflopsBf16"] = 0.0,
                        ["isDisplay"] = false,
                        ["nativeDtypes"] = new object[] { "fp16", "bf16" }
                    });
                }
            } else if (entry.TotalVramGb > 0.0) {
                long totalMb = (long)Math.Round(entry.TotalVramGb * 1024.0);
                gpusList.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["vendor"] = "other",
                    ["arch"] = "generic",
                    ["name"] = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.PeerId : entry.DisplayName,
                    ["vramTotalMb"] = totalMb,
                    ["vramFreeMb"] = totalMb,
                    ["bwGbps"] = 0.0,
                    ["prefillTflopsBf16"] = 0.0,
                    ["isDisplay"] = false,
                    ["nativeDtypes"] = new object[] { "fp16", "bf16" }
                });
            }

            var modelsList = new List<object>();
            foreach (string mid in entry.Models ?? Array.Empty<string>()) {
                modelsList.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["id"] = mid,
                    ["aliases"] = Array.Empty<object>(),
                    ["modelSha256"] = H6ParallaxStickyRouterService.Sha256Hex(mid),
                    ["tokenizerSha256"] = null,
                    ["adapterSha256"] = null,
                    ["mmprojSha256"] = null,
                    ["quant"] = "Q4_K_M",
                    ["weightDtypeTag"] = "q4_k",
                    ["kvDtype"] = "fp16",
                    ["qualityMode"] = "balanced",
                    ["hiddenDim"] = 2048L,
                    ["layersTotal"] = 32L,
                    ["layersHosted"] = new object[] { 0L, 32L },
                    ["perLayerWeightMb"] = 256.0,
                    ["perTokenKvBytes"] = 16384L,
                    ["recurrentStateBytesPerSlot"] = 0L,
                    ["ctxMax"] = 65536L,
                    ["kvFreeSlots"] = 8L,
                    ["kvFreeTokens"] = 65536L,
                    ["measuredDecodeTokS"] = defaultDecodeTokS,
                    ["measuredPrefillTokS"] = null,
                    ["queueDepth"] = entry.Status == ArcaneCapV1PeerStatus.Busy ? 1L : 0L,
                    ["inFlightTokens"] = 0L,
                    ["prefixDigestKind"] = "hmac_sha256_128_block256",
                    ["warmPrefixHashes"] = Array.Empty<object>()
                });
            }

            var eps = new List<object>();
            if (entry.Capabilities != null) {
                foreach (string c in entry.Capabilities) {
                    string lower = (c ?? "").Trim().ToLowerInvariant();
                    if (H6ParallaxConstants.AllowedEndpoints.Contains(lower) && !eps.Contains(lower))
                        eps.Add(lower);
                }
            }
            if (eps.Count == 0) {
                eps.Add("chat");
                eps.Add("responses");
            }

            var dict = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = ArcaneCapV1PeerListService.SchemaId,
                ["wireVersion"] = 2L,
                ["peerId"] = entry.PeerId,
                ["instanceId"] = instanceId,
                ["seq"] = seq,
                ["timestampMs"] = timestampMs,
                ["ttlMs"] = (long)ttlMs,
                ["runtime"] = string.IsNullOrWhiteSpace(entry.Runtime) ? "arcane-peer/1" : entry.Runtime,
                ["privacyMode"] = H6ParallaxConstants.ToWire(privacyMode),
                ["zeroArchive"] = entry.HasCapability("zero_archive"),
                ["latencyClass"] = LatencyWire(latencyClass),
                ["trust"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["lanCidrs"] = new object[] { "127.0.0.1/32" },
                    ["certFingerprint"] = "sha256:" + certDigest,
                    ["signalingEncrypted"] = true,
                    ["allowRelayTurn"] = false
                },
                ["quota"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["maxConcurrentReqs"] = maxConcurrentReqs,
                    ["activeReqs"] = entry.Status == ArcaneCapV1PeerStatus.Busy ? 1L : 0L,
                    ["maxTokensPerMin"] = 200000L,
                    ["tokensUsedLastMin"] = 0L,
                    ["maxPromptTokens"] = 65536L,
                    ["dailyTokenBudgetRemaining"] = 5000000L,
                    ["pausedReason"] = null,
                    ["retryAfterSec"] = 0L
                },
                ["gpus"] = gpusList.ToArray(),
                ["hostRamFreeMb"] = 16384L,
                ["activeModels"] = modelsList.ToArray(),
                ["supports"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["binaryLane"] = true,
                    ["binHeaderVersion"] = 2L,
                    ["maxMessageSize"] = 65536L,
                    ["safeChunkCapBytes"] = 61440L,
                    ["pipelineWorker"] = true,
                    ["uSplitLocal"] = true,
                    ["uSplitMinK"] = 4L,
                    ["int8Activations"] = true,
                    ["audioStream"] = false,
                    ["endpoints"] = eps.ToArray()
                }
            };

            return ValidateObject(dict, H6ParallaxConstants.CapMaxBytes);
        }

        static string InferVendor(string gpuName)
        {
            string lower = (gpuName ?? "").ToLowerInvariant();
            if (lower.Contains("intel") || lower.Contains("arc") || lower.Contains("b70") || lower.Contains("b580") || lower.Contains("b60"))
                return "intel";
            if (lower.Contains("nvidia") || lower.Contains("rtx") || lower.Contains("geforce"))
                return "nvidia";
            if (lower.Contains("amd") || lower.Contains("radeon"))
                return "amd";
            if (lower.Contains("apple"))
                return "apple";
            return "other";
        }

        static string LatencyWire(H6LatencyClass lc)
        {
            switch (lc) {
                case H6LatencyClass.LanSub1Ms: return "lan_sub1ms";
                case H6LatencyClass.LanSub5Ms: return "lan_sub5ms";
                case H6LatencyClass.WanLow: return "wan_low";
                case H6LatencyClass.WanHigh: return "wan_high";
                default: return "relay_turn";
            }
        }

        static void EnsureFiniteJsonTree(object node, int depth)
        {
            if (depth > 32)
                throw new H6CapabilityValidationException("cap_bad_json", "capability payload nesting exceeded limit");
            if (node == null || node is bool || node is string ||
                node is int || node is long || node is short || node is byte ||
                node is uint || node is ulong || node is ushort || node is sbyte ||
                node is decimal)
                return;
            if (node is double d) {
                if (!H6NumericHelpers.IsFinite(d))
                    throw new H6CapabilityValidationException("cap_non_finite", "payload contains non-finite float value");
                return;
            }
            if (node is float f) {
                if (!H6NumericHelpers.IsFinite(f))
                    throw new H6CapabilityValidationException("cap_non_finite", "payload contains non-finite float value");
                return;
            }
            var dict = node as IDictionary<string, object>;
            if (dict != null) {
                foreach (var kv in dict) {
                    if (kv.Key == null)
                        throw new H6CapabilityValidationException("cap_bad_key", "object key must be a string");
                    EnsureFiniteJsonTree(kv.Value, depth + 1);
                }
                return;
            }
            var arr = node as object[];
            if (arr != null) {
                for (int i = 0; i < arr.Length; i++)
                    EnsureFiniteJsonTree(arr[i], depth + 1);
                return;
            }
            if (node is System.Collections.IList list) {
                for (int i = 0; i < list.Count; i++)
                    EnsureFiniteJsonTree(list[i], depth + 1);
                return;
            }
            throw new H6CapabilityValidationException("cap_non_finite", "payload contains unsupported JSON value type");
        }

        static IDictionary<string, object> CheckObjectKeys(
            object obj,
            HashSet<string> required,
            HashSet<string> allowed,
            string path)
        {
            var dict = obj as IDictionary<string, object>;
            if (dict == null)
                throw new H6CapabilityValidationException("cap_bad_type", path + " must be an object");

            var missing = new List<string>();
            foreach (string req in required) {
                if (!dict.ContainsKey(req))
                    missing.Add(req);
            }
            if (missing.Count > 0) {
                missing.Sort(StringComparer.Ordinal);
                throw new H6CapabilityValidationException("cap_missing_field", path + " missing required field(s): [" + string.Join(", ", missing) + "]");
            }

            var extra = new List<string>();
            foreach (string key in dict.Keys) {
                if (key == null)
                    throw new H6CapabilityValidationException("cap_bad_key", path + " keys must be strings");
                if (!allowed.Contains(key))
                    extra.Add(key);
            }
            if (extra.Count > 0) {
                extra.Sort(StringComparer.Ordinal);
                throw new H6CapabilityValidationException("cap_extra_field", path + " unexpected field(s): [" + string.Join(", ", extra) + "]");
            }
            return dict;
        }

        static long CheckInt(object val, string path, long minimum, long? maximum)
        {
            long n;
            if (val is int i) n = i;
            else if (val is long l) n = l;
            else if (val is short s) n = s;
            else if (val is byte b) n = b;
            else throw new H6CapabilityValidationException("cap_bad_int", path + " must be an integer");

            if (n < minimum)
                throw new H6CapabilityValidationException("cap_out_of_range", path + " must be >= " + minimum);
            if (maximum.HasValue && n > maximum.Value)
                throw new H6CapabilityValidationException("cap_out_of_range", path + " must be <= " + maximum.Value);
            return n;
        }

        static double? CheckNum(object val, string path, double minimum, bool nullable)
        {
            if (val == null) {
                if (nullable) return null;
                throw new H6CapabilityValidationException("cap_bad_number", path + " must be a finite number");
            }
            double d;
            if (val is int i) d = i;
            else if (val is long l) d = l;
            else if (val is short s) d = s;
            else if (val is byte b) d = b;
            else if (val is double dbl) d = dbl;
            else if (val is float flt) d = flt;
            else if (val is decimal dec) d = (double)dec;
            else throw new H6CapabilityValidationException("cap_bad_number", path + " must be a finite number");

            if (!H6NumericHelpers.IsFinite(d))
                throw new H6CapabilityValidationException("cap_non_finite", path + " must be finite (no NaN/Inf)");
            if (d < minimum)
                throw new H6CapabilityValidationException("cap_out_of_range", path + " must be >= " + minimum.ToString(CultureInfo.InvariantCulture));
            return d;
        }

        static bool CheckBool(object val, string path)
        {
            if (val is bool b) return b;
            throw new H6CapabilityValidationException("cap_bad_bool", path + " must be a boolean");
        }

        static string CheckPattern(object val, Regex pattern, string path, string code)
        {
            string s = val as string;
            if (s == null)
                throw new H6CapabilityValidationException(code, path + " must be a string");
            bool match;
            try { match = pattern.IsMatch(s); }
            catch (RegexMatchTimeoutException) { match = false; }
            if (!match)
                throw new H6CapabilityValidationException(code, path + " failed format check");
            return s;
        }

        static string CheckOptionalHex64(object val, string path)
        {
            if (val == null) return null;
            return CheckPattern(val, Hex64Regex, path, "cap_bad_sha256").ToLowerInvariant();
        }

        static string CheckSafeText(object val, string path, int minLen, int maxLen)
        {
            string s = val as string;
            if (s == null)
                throw new H6CapabilityValidationException("cap_bad_string", path + " must be a string");
            if (s.Length < minLen || s.Length > maxLen)
                throw new H6CapabilityValidationException("cap_bad_length", path + " length must be in [" + minLen + ", " + maxLen + "]");
            if (H6TelemetryScrubber.HasControlOrAnsi(s))
                throw new H6CapabilityValidationException("cap_control_char", path + " contains disallowed control or format characters");
            for (int i = 0; i < InjectionOrSecretPatterns.Length; i++) {
                try {
                    if (InjectionOrSecretPatterns[i].IsMatch(s))
                        throw new H6CapabilityValidationException("cap_injection_or_secret", path + " contains disallowed prompt-injection or secret marker");
                } catch (RegexMatchTimeoutException) {
                    throw new H6CapabilityValidationException("cap_injection_or_secret", path + " failed safety validation");
                }
            }
            return s;
        }

        static string CheckEnum(object val, HashSet<string> allowed, string path, string code = "cap_bad_enum")
        {
            string s = val as string;
            if (s == null || !allowed.Contains(s))
                throw new H6CapabilityValidationException(code, path + " has unknown value");
            return s;
        }

        static bool IsValidCidr(string cidr)
        {
            int slash = cidr.IndexOf('/');
            if (slash <= 0 || slash >= cidr.Length - 1) return false;
            string addrStr = cidr.Substring(0, slash);
            string prefixStr = cidr.Substring(slash + 1);
            int prefix;
            if (!int.TryParse(prefixStr, NumberStyles.None, CultureInfo.InvariantCulture, out prefix))
                return false;

            if (addrStr.IndexOf(':') >= 0) {
                IPAddress ip6;
                if (!IPAddress.TryParse(addrStr, out ip6) || ip6.AddressFamily != AddressFamily.InterNetworkV6)
                    return false;
                return prefix >= 0 && prefix <= 128;
            }

            // Strict dotted-quad IPv4 check (rejects numeric shorthand accepted by IPAddress.TryParse).
            string[] parts = addrStr.Split('.');
            if (parts.Length != 4) return false;
            for (int i = 0; i < 4; i++) {
                int octet;
                if (parts[i].Length == 0 || parts[i].Length > 3 ||
                    !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out octet) ||
                    octet < 0 || octet > 255)
                    return false;
            }
            return prefix >= 0 && prefix <= 32;
        }
    }

    // Configuration, request, decision, and telemetry models.
    internal sealed class H6RouterConfig
    {
        internal double LambdaRtt { get; set; } = 0.25;
        internal double BetaPrefix { get; set; } = 30.0;
        internal double EmaAlpha { get; set; } = 0.30;
        internal double DefaultTokS { get; set; } = 20.0;
        internal int WarmAffinityMaxQueue { get; set; } = 2;
        internal double WarmAffinityMaxScoreDeficit { get; set; } = 25.0;
        internal bool OverrideUpdatesPin { get; set; }
        internal long SmallPeerVramThresholdMb { get; set; } = 16384;
        internal int AuxMaxSmallQueue { get; set; } = 4;
        internal double SessionTtlSec { get; set; } = 1800.0;
        internal int SessionMaxEntries { get; set; } = 4096;
        internal int CbFailureThreshold { get; set; } = 3;
        internal double CbOpenCooldownSec { get; set; } = 30.0;
        internal int CbHalfOpenSuccessThreshold { get; set; } = 2;
        internal int CbHalfOpenMaxProbes { get; set; } = 1;
        internal bool PeerDropTripsImmediately { get; set; } = true;
        internal bool RequireEncryptedSignaling { get; set; } = true;
        internal int MaxEvents { get; set; } = 10000;
        internal int MaxCapBytes { get; set; } = H6ParallaxConstants.CapMaxBytes;

        internal void Validate()
        {
            CheckConfigNonNeg(LambdaRtt, "lambda_rtt");
            CheckConfigNonNeg(BetaPrefix, "beta_prefix");
            double a = CheckConfigNonNeg(EmaAlpha, "ema_alpha");
            if (a == 0.0 || a > 1.0)
                throw new H6RouterException("invalid_config", "ema_alpha must be in (0.0, 1.0]");
            CheckConfigNonNeg(DefaultTokS, "default_tok_s");
            CheckConfigNonNeg(WarmAffinityMaxScoreDeficit, "warm_affinity_max_score_deficit");
            if (WarmAffinityMaxQueue < 0)
                throw new H6RouterException("invalid_config", "warm_affinity_max_queue must be >= 0");
            if (SmallPeerVramThresholdMb < 0)
                throw new H6RouterException("invalid_config", "small_peer_vram_threshold_mb must be >= 0");
            if (AuxMaxSmallQueue < 0)
                throw new H6RouterException("invalid_config", "aux_max_small_queue must be >= 0");
            double ttl = CheckConfigNonNeg(SessionTtlSec, "session_ttl_sec");
            if (ttl <= 0.0)
                throw new H6RouterException("invalid_config", "session_ttl_sec must be > 0");
            if (SessionMaxEntries < 1)
                throw new H6RouterException("invalid_config", "session_max_entries must be >= 1");
            if (CbFailureThreshold < 1)
                throw new H6RouterException("invalid_config", "cb_failure_threshold must be >= 1");
            double cool = CheckConfigNonNeg(CbOpenCooldownSec, "cb_open_cooldown_sec");
            if (cool <= 0.0)
                throw new H6RouterException("invalid_config", "cb_open_cooldown_sec must be > 0");
            if (CbHalfOpenSuccessThreshold < 1)
                throw new H6RouterException("invalid_config", "cb_half_open_success_threshold must be >= 1");
            if (CbHalfOpenMaxProbes < 1)
                throw new H6RouterException("invalid_config", "cb_half_open_max_probes must be >= 1");
            if (MaxEvents < 1)
                throw new H6RouterException("invalid_config", "max_events must be >= 1");
            if (MaxCapBytes < 1024)
                throw new H6RouterException("invalid_config", "max_cap_bytes must be >= 1024");
        }

        static double CheckConfigNonNeg(double val, string name)
        {
            if (!H6NumericHelpers.IsFinite(val) || val < 0.0)
                throw new H6RouterException("invalid_config", name + " must be a finite number >= 0");
            return val;
        }
    }

    internal sealed class H6RoutingRequest
    {
        internal string ModelId { get; set; } = "";
        internal H6TaskClass TaskClass { get; set; } = H6TaskClass.Primary;
        internal string RawTaskClass { get; set; }
        internal IDictionary<string, string> Headers { get; set; }
        internal string ClientSessionKey { get; set; }
        internal string[] PrefixHashes { get; set; } = Array.Empty<string>();
        internal long PromptTokens { get; set; }
        internal long EstTotalTokens { get; set; }
        internal long CtxNeeded { get; set; }
        internal H6PrivacyMode RequiredPrivacyTier { get; set; } = H6PrivacyMode.Tier2USplitSwarm;
        internal bool ZeroArchive { get; set; }
        internal string RequiredEndpoint { get; set; }
        internal string ModelSha256 { get; set; }
        internal string TokenizerSha256 { get; set; }
        internal string AdapterSha256 { get; set; }
        internal string MmprojSha256 { get; set; }
        internal string WeightDtypeTag { get; set; }
        internal string QualityMode { get; set; }
    }

    internal sealed class H6CandidateScore
    {
        internal string PeerId { get; set; } = "";
        internal double Score { get; set; }
        internal double EmaTokS { get; set; }
        internal long QueueDepth { get; set; }
        internal double RttMs { get; set; }
        internal double PrefixMatch { get; set; }
        internal long TotalVramMb { get; set; }
        internal H6CircuitState CircuitState { get; set; }
    }

    internal sealed class H6RoutingDecision
    {
        internal string PeerId { get; set; } = "";
        internal string ModelId { get; set; } = "";
        internal H6TaskClass TaskClass { get; set; }
        internal double Score { get; set; }
        internal double EmaTokS { get; set; }
        internal long QueueDepth { get; set; }
        internal double RttMs { get; set; }
        internal double PrefixMatch { get; set; }
        internal string SessionDigest { get; set; }
        internal bool StickyHit { get; set; }
        internal bool StickyOverride { get; set; }
        internal bool AuxOffloaded { get; set; }
        internal string Reason { get; set; } = "";
        internal H6CircuitState CircuitState { get; set; }
        internal bool IsHalfOpenProbe { get; set; }
        internal H6CandidateScore[] Candidates { get; set; } = Array.Empty<H6CandidateScore>();
    }

    internal sealed class H6TelemetryEvent
    {
        internal string EventType { get; set; } = "";
        internal double Ts { get; set; }
        internal string PeerId { get; set; }
        internal string ModelId { get; set; }
        internal string TaskClass { get; set; }
        internal double? Score { get; set; }
        internal long? QueueDepth { get; set; }
        internal double? RttMs { get; set; }
        internal double? PrefixMatch { get; set; }
        internal string SessionDigest { get; set; }
        internal bool? StickyHit { get; set; }
        internal bool? StickyOverride { get; set; }
        internal bool? AuxOffloaded { get; set; }
        internal string Reason { get; set; }
        internal string CircuitFrom { get; set; }
        internal string CircuitTo { get; set; }
        internal string FailureKind { get; set; }
        internal string Detail { get; set; }

        internal Dictionary<string, object> ToDictionary(IEnumerable<string> extraSecrets = null)
        {
            var raw = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["event_type"] = EventType,
                ["ts"] = Ts
            };
            if (PeerId != null) raw["peer_id"] = PeerId;
            if (ModelId != null) raw["model_id"] = ModelId;
            if (TaskClass != null) raw["task_class"] = TaskClass;
            if (Score.HasValue) raw["score"] = Score.Value;
            if (QueueDepth.HasValue) raw["queue_depth"] = QueueDepth.Value;
            if (RttMs.HasValue) raw["rtt_ms"] = RttMs.Value;
            if (PrefixMatch.HasValue) raw["prefix_match"] = PrefixMatch.Value;
            if (SessionDigest != null) raw["session_digest"] = SessionDigest;
            if (StickyHit.HasValue) raw["sticky_hit"] = StickyHit.Value;
            if (StickyOverride.HasValue) raw["sticky_override"] = StickyOverride.Value;
            if (AuxOffloaded.HasValue) raw["aux_offloaded"] = AuxOffloaded.Value;
            if (Reason != null) raw["reason"] = Reason;
            if (CircuitFrom != null) raw["circuit_from"] = CircuitFrom;
            if (CircuitTo != null) raw["circuit_to"] = CircuitTo;
            if (FailureKind != null) raw["failure_kind"] = FailureKind;
            if (Detail != null) raw["detail"] = Detail;
            return (Dictionary<string, object>)H6TelemetryScrubber.ScrubTelemetryRecord(raw, extraSecrets);
        }

        internal string ToJson(IEnumerable<string> extraSecrets = null)
        {
            var dict = ToDictionary(extraSecrets);
            var sorted = new SortedDictionary<string, object>(dict, StringComparer.Ordinal);
            return Json.Write(sorted);
        }
    }

    internal sealed class H6CircuitTransition
    {
        internal H6CircuitState FromState { get; set; }
        internal H6CircuitState ToState { get; set; }
        internal string Reason { get; set; } = "";
    }

    internal sealed class H6CircuitBreakerStatus
    {
        internal H6CircuitState State { get; set; }
        internal int ConsecutiveFailures { get; set; }
        internal int HalfOpenSuccesses { get; set; }
        internal int HalfOpenInFlight { get; set; }
        internal int TotalFailures { get; set; }
        internal int TotalSuccesses { get; set; }
        internal int TotalOpens { get; set; }
        internal double? OpenedAt { get; set; }
        internal double? LastTransitionTs { get; set; }
        internal string LastTransitionReason { get; set; } = "";
    }

    // Per-peer CLOSED -> OPEN -> HALF_OPEN -> CLOSED state machine.
    internal sealed class H6PeerCircuitBreaker
    {
        readonly int failureThreshold;
        readonly double openCooldownSec;
        readonly int halfOpenSuccessThreshold;
        readonly int halfOpenMaxProbes;
        readonly bool peerDropTripsImmediately;

        internal H6CircuitState State { get; private set; } = H6CircuitState.Closed;
        internal int ConsecutiveFailures { get; private set; }
        internal int HalfOpenSuccesses { get; private set; }
        internal int HalfOpenInFlight { get; private set; }
        internal int TotalFailures { get; private set; }
        internal int TotalSuccesses { get; private set; }
        internal int TotalOpens { get; private set; }
        internal double? OpenedAt { get; private set; }
        internal double? LastTransitionTs { get; private set; }
        internal string LastTransitionReason { get; private set; } = "init";

        internal H6PeerCircuitBreaker(
            int failureThreshold = 3,
            double openCooldownSec = 30.0,
            int halfOpenSuccessThreshold = 2,
            int halfOpenMaxProbes = 1,
            bool peerDropTripsImmediately = true)
        {
            this.failureThreshold = failureThreshold;
            this.openCooldownSec = openCooldownSec;
            this.halfOpenSuccessThreshold = halfOpenSuccessThreshold;
            this.halfOpenMaxProbes = halfOpenMaxProbes;
            this.peerDropTripsImmediately = peerDropTripsImmediately;
        }

        H6CircuitTransition Transition(H6CircuitState nextState, double now, string reason)
        {
            H6CircuitState prev = State;
            State = nextState;
            LastTransitionTs = now;
            LastTransitionReason = reason;
            if (nextState == H6CircuitState.Open) {
                OpenedAt = now;
                TotalOpens++;
                HalfOpenSuccesses = 0;
                HalfOpenInFlight = 0;
            } else if (nextState == H6CircuitState.HalfOpen) {
                HalfOpenSuccesses = 0;
                HalfOpenInFlight = 0;
            } else if (nextState == H6CircuitState.Closed) {
                ConsecutiveFailures = 0;
                HalfOpenSuccesses = 0;
                HalfOpenInFlight = 0;
                OpenedAt = null;
            }
            return new H6CircuitTransition {
                FromState = prev,
                ToState = nextState,
                Reason = reason
            };
        }

        internal H6CircuitTransition Refresh(double now)
        {
            if (State == H6CircuitState.Open && OpenedAt.HasValue && (now - OpenedAt.Value) >= openCooldownSec)
                return Transition(H6CircuitState.HalfOpen, now, "cooldown_elapsed");
            return null;
        }

        internal bool AllowRequest(double now, out H6CircuitTransition transition)
        {
            transition = Refresh(now);
            if (State == H6CircuitState.Closed) return true;
            if (State == H6CircuitState.Open) return false;
            return HalfOpenInFlight < halfOpenMaxProbes;
        }

        internal bool AcquireProbe()
        {
            if (State != H6CircuitState.HalfOpen) return false;
            if (HalfOpenInFlight >= halfOpenMaxProbes) return false;
            HalfOpenInFlight++;
            return true;
        }

        internal void ReleaseProbe()
        {
            if (HalfOpenInFlight > 0) HalfOpenInFlight--;
        }

        internal H6CircuitTransition RecordSuccess(double now, bool wasProbe = false)
        {
            TotalSuccesses++;
            if (wasProbe) ReleaseProbe();
            if (State == H6CircuitState.Closed) {
                ConsecutiveFailures = 0;
                return null;
            }
            if (State == H6CircuitState.HalfOpen) {
                HalfOpenSuccesses++;
                if (HalfOpenSuccesses >= halfOpenSuccessThreshold)
                    return Transition(H6CircuitState.Closed, now, "half_open_recovered");
                return null;
            }
            return null;
        }

        internal H6CircuitTransition RecordFailure(double now, H6FailureKind kind, bool wasProbe = false)
        {
            TotalFailures++;
            ConsecutiveFailures++;
            if (wasProbe) ReleaseProbe();
            if (State == H6CircuitState.HalfOpen)
                return Transition(H6CircuitState.Open, now, "half_open_" + H6ParallaxConstants.ToWire(kind));
            if (State == H6CircuitState.Closed) {
                if ((kind == H6FailureKind.PeerDrop && peerDropTripsImmediately) ||
                    ConsecutiveFailures >= failureThreshold)
                    return Transition(H6CircuitState.Open, now, "trip_" + H6ParallaxConstants.ToWire(kind));
            }
            return null;
        }

        internal H6CircuitBreakerStatus Status()
        {
            return new H6CircuitBreakerStatus {
                State = State,
                ConsecutiveFailures = ConsecutiveFailures,
                HalfOpenSuccesses = HalfOpenSuccesses,
                HalfOpenInFlight = HalfOpenInFlight,
                TotalFailures = TotalFailures,
                TotalSuccesses = TotalSuccesses,
                TotalOpens = TotalOpens,
                OpenedAt = OpenedAt,
                LastTransitionTs = LastTransitionTs,
                LastTransitionReason = LastTransitionReason
            };
        }
    }

    // Bounded LRU + TTL sticky session pin store (digests only — zero raw keys).
    internal sealed class H6SessionPinStore
    {
        struct PinKey : IEquatable<PinKey>
        {
            internal readonly string SessionHash;
            internal readonly string ModelId;
            internal readonly bool IsAux;

            internal PinKey(string sessionHash, string modelId, bool isAux)
            {
                SessionHash = sessionHash;
                ModelId = modelId;
                IsAux = isAux;
            }

            public bool Equals(PinKey other) =>
                IsAux == other.IsAux &&
                string.Equals(SessionHash, other.SessionHash, StringComparison.Ordinal) &&
                string.Equals(ModelId, other.ModelId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is PinKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked {
                    int h = 17;
                    h = h * 31 + (SessionHash != null ? StringComparer.Ordinal.GetHashCode(SessionHash) : 0);
                    h = h * 31 + (ModelId != null ? StringComparer.Ordinal.GetHashCode(ModelId) : 0);
                    h = h * 31 + (IsAux ? 1 : 0);
                    return h;
                }
            }
        }

        sealed class PinEntry
        {
            internal PinKey Key;
            internal string PeerId;
            internal double LastSeen;
            internal double PinnedAt;
            internal int HitCount;
        }

        readonly double ttlSec;
        readonly int maxEntries;
        readonly Dictionary<PinKey, LinkedListNode<PinEntry>> map = new Dictionary<PinKey, LinkedListNode<PinEntry>>();
        readonly LinkedList<PinEntry> lru = new LinkedList<PinEntry>();

        internal H6SessionPinStore(double ttlSec, int maxEntries)
        {
            this.ttlSec = ttlSec;
            this.maxEntries = maxEntries;
        }

        internal int Count => map.Count;

        internal int PruneExpired(double now)
        {
            var expired = new List<LinkedListNode<PinEntry>>();
            var node = lru.First;
            while (node != null) {
                if ((now - node.Value.LastSeen) > ttlSec)
                    expired.Add(node);
                node = node.Next;
            }
            for (int i = 0; i < expired.Count; i++) {
                map.Remove(expired[i].Value.Key);
                lru.Remove(expired[i]);
            }
            return expired.Count;
        }

        internal string Get(string sessionHash, string modelId, bool isAux, double now)
        {
            PruneExpired(now);
            var key = new PinKey(sessionHash, modelId, isAux);
            LinkedListNode<PinEntry> node;
            if (!map.TryGetValue(key, out node)) return null;
            lru.Remove(node);
            lru.AddLast(node);
            return node.Value.PeerId;
        }

        internal void Pin(string sessionHash, string modelId, bool isAux, string peerId, double now, bool isHit = false)
        {
            PruneExpired(now);
            var key = new PinKey(sessionHash, modelId, isAux);
            LinkedListNode<PinEntry> node;
            if (map.TryGetValue(key, out node)) {
                if (string.Equals(node.Value.PeerId, peerId, StringComparison.Ordinal)) {
                    node.Value.LastSeen = now;
                    if (isHit) node.Value.HitCount++;
                    lru.Remove(node);
                    lru.AddLast(node);
                    return;
                }
                node.Value.PeerId = peerId;
                node.Value.LastSeen = now;
                node.Value.PinnedAt = now;
                node.Value.HitCount = isHit ? 1 : 0;
                lru.Remove(node);
                lru.AddLast(node);
                return;
            }

            var entry = new PinEntry {
                Key = key,
                PeerId = peerId,
                LastSeen = now,
                PinnedAt = now,
                HitCount = isHit ? 1 : 0
            };
            var created = lru.AddLast(entry);
            map[key] = created;
            while (map.Count > maxEntries && lru.First != null) {
                var oldest = lru.First;
                lru.RemoveFirst();
                map.Remove(oldest.Value.Key);
            }
        }

        internal int UnpinPeer(string peerId)
        {
            var doomed = new List<LinkedListNode<PinEntry>>();
            var node = lru.First;
            while (node != null) {
                if (string.Equals(node.Value.PeerId, peerId, StringComparison.Ordinal))
                    doomed.Add(node);
                node = node.Next;
            }
            for (int i = 0; i < doomed.Count; i++) {
                map.Remove(doomed[i].Value.Key);
                lru.Remove(doomed[i]);
            }
            return doomed.Count;
        }
    }

    internal sealed class H6RouteLease : IDisposable
    {
        readonly H6ParallaxStickyRouterService router;
        readonly double? nowOverride;
        readonly string[] extraSecrets;
        bool finalized;

        internal H6RoutingDecision Decision { get; }

        internal H6RouteLease(
            H6ParallaxStickyRouterService router,
            H6RoutingDecision decision,
            double? nowOverride,
            string[] extraSecrets)
        {
            this.router = router;
            Decision = decision;
            this.nowOverride = nowOverride;
            this.extraSecrets = extraSecrets;
        }

        internal void MarkSucceeded(double? observedTokS = null, double? rttMs = null)
        {
            if (finalized) return;
            finalized = true;
            router.RecordSuccess(
                Decision.PeerId,
                Decision.ModelId,
                observedTokS: observedTokS,
                rttMs: rttMs,
                releaseReservation: true,
                wasProbe: Decision.IsHalfOpenProbe,
                now: nowOverride);
        }

        internal H6CircuitState MarkFailed(H6FailureKind kind, string detail = null)
        {
            if (finalized) return router.GetCircuitStatus(Decision.PeerId, nowOverride).State;
            finalized = true;
            return router.RecordFailure(
                Decision.PeerId,
                Decision.ModelId,
                kind,
                releaseReservation: true,
                wasProbe: Decision.IsHalfOpenProbe,
                detail: detail,
                extraSecrets: extraSecrets,
                now: nowOverride);
        }

        public void Dispose()
        {
            if (finalized) return;
            finalized = true;
            router.ReleaseLeaseOnly(Decision.PeerId, Decision.ModelId, Decision.IsHalfOpenProbe);
        }
    }

    // Thread-safe arcane-cap-v1 Parallax sticky-prefix multi-peer router.
    internal sealed class H6ParallaxStickyRouterService
    {
        sealed class PeerRecord
        {
            internal H6ArcaneCapability Cap;
            internal double RttMs;
            internal double ReceivedAt;
            internal long LocalInFlightTotal;
            internal readonly Dictionary<string, long> LocalInFlightByModel = new Dictionary<string, long>(StringComparer.Ordinal);
            internal readonly Dictionary<string, double> EmaTokSByModel = new Dictionary<string, double>(StringComparer.Ordinal);
        }

        static readonly System.Diagnostics.Stopwatch MonotonicWatch = System.Diagnostics.Stopwatch.StartNew();

        readonly object sync = new object();
        readonly Func<double> clock;
        readonly byte[] sessionHashSalt;
        readonly Dictionary<string, PeerRecord> peers = new Dictionary<string, PeerRecord>(StringComparer.Ordinal);
        readonly Dictionary<string, H6PeerCircuitBreaker> breakers = new Dictionary<string, H6PeerCircuitBreaker>(StringComparer.Ordinal);
        readonly H6SessionPinStore pins;
        readonly Queue<H6TelemetryEvent> events = new Queue<H6TelemetryEvent>();
        readonly HashSet<string> redactionSecrets = new HashSet<string>(StringComparer.Ordinal);

        internal H6RouterConfig Config { get; }

        internal H6ParallaxStickyRouterService(
            H6RouterConfig config = null,
            byte[] sessionHashSalt = null,
            Func<double> clock = null)
        {
            Config = config ?? new H6RouterConfig();
            Config.Validate();
            this.clock = clock ?? (() => MonotonicWatch.Elapsed.TotalSeconds);
            if (sessionHashSalt == null) {
                var salt = new byte[32];
                using (var rng = RandomNumberGenerator.Create())
                    rng.GetBytes(salt);
                this.sessionHashSalt = salt;
            } else {
                this.sessionHashSalt = (byte[])sessionHashSalt.Clone();
            }
            pins = new H6SessionPinStore(Config.SessionTtlSec, Config.SessionMaxEntries);
        }

        // Static hashing, prefix matching, EMA, and Parallax scoring helpers.
        internal static string Sha256Hex(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            using (var sha = SHA256.Create())
                return H6NumericHelpers.BytesToLowerHex(sha.ComputeHash(bytes));
        }

        internal static string HashSessionKey(string rawKey, byte[] salt = null)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
                throw new H6RouterException("invalid_session_key", "session key must be a non-empty string");
            byte[] payload = Encoding.UTF8.GetBytes(rawKey.Trim());
            if (salt != null && salt.Length > 0) {
                byte[] prefix = Encoding.UTF8.GetBytes("arcane-session-v1\0");
                byte[] combined = new byte[prefix.Length + payload.Length];
                Buffer.BlockCopy(prefix, 0, combined, 0, prefix.Length);
                Buffer.BlockCopy(payload, 0, combined, prefix.Length, payload.Length);
                using (var hmac = new HMACSHA256(salt))
                    return H6NumericHelpers.BytesToLowerHex(hmac.ComputeHash(combined));
            }
            using (var sha = SHA256.Create())
                return H6NumericHelpers.BytesToLowerHex(sha.ComputeHash(payload));
        }

        internal static string ExtractSessionKeyRaw(IDictionary<string, string> headers, string clientSessionKey = null)
        {
            if (headers != null) {
                var lowered = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in headers) {
                    if (kv.Key != null && kv.Value != null)
                        lowered[kv.Key.Trim().ToLowerInvariant()] = kv.Value.Trim();
                }
                for (int i = 0; i < H6ParallaxConstants.SessionHeadersPriority.Length; i++) {
                    string val;
                    if (lowered.TryGetValue(H6ParallaxConstants.SessionHeadersPriority[i], out val) &&
                        !string.IsNullOrEmpty(val))
                        return val;
                }
            }
            if (!string.IsNullOrEmpty(clientSessionKey)) {
                string trimmed = clientSessionKey.Trim();
                if (trimmed.Length > 0) return trimmed;
            }
            return null;
        }

        internal static string ComputePrefixHash(byte[] block, byte[] salt = null)
        {
            if (block == null)
                throw new H6RouterException("invalid_prefix_block", "prefix block must not be null");
            if (salt != null && salt.Length > 0) {
                using (var hmac = new HMACSHA256(salt))
                    return H6NumericHelpers.BytesToLowerHex(hmac.ComputeHash(block), 32);
            }
            using (var sha = SHA256.Create())
                return H6NumericHelpers.BytesToLowerHex(sha.ComputeHash(block), 32);
        }

        internal static double PrefixMatchRatio(IList<string> requestPrefixHashes, IList<string> warmPrefixHashes)
        {
            if (requestPrefixHashes == null || requestPrefixHashes.Count == 0) return 0.0;
            if (warmPrefixHashes == null || warmPrefixHashes.Count == 0) return 0.0;
            var warmSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < warmPrefixHashes.Count; i++) {
                string wh = warmPrefixHashes[i];
                if (H6CapabilityValidator.IsValidHex32(wh))
                    warmSet.Add(wh.ToLowerInvariant());
            }
            if (warmSet.Count == 0) return 0.0;
            int matched = 0;
            for (int i = 0; i < requestPrefixHashes.Count; i++) {
                string rh = requestPrefixHashes[i];
                if (!H6CapabilityValidator.IsValidHex32(rh))
                    throw new H6RouterException("invalid_prefix_hash", "prefix hash must be 32 hex characters");
                if (warmSet.Contains(rh.ToLowerInvariant()))
                    matched++;
                else
                    break;
            }
            return matched / (double)requestPrefixHashes.Count;
        }

        internal static double UpdateEma(double? prevEma, double sampleTokS, double alpha)
        {
            double sample = H6NumericHelpers.CheckNonNegNum(sampleTokS, "sample_tok_s");
            double a = H6NumericHelpers.CheckNonNegNum(alpha, "ema_alpha");
            if (a == 0.0 || a > 1.0)
                throw new H6RouterException("invalid_score_input", "ema_alpha must be in (0.0, 1.0]");
            if (!prevEma.HasValue) return sample;
            double prev = H6NumericHelpers.CheckNonNegNum(prevEma.Value, "prev_ema");
            double result = (a * sample) + ((1.0 - a) * prev);
            if (!H6NumericHelpers.IsFinite(result))
                throw new H6RouterException("invalid_score_input", "EMA result is non-finite");
            return result;
        }

        // Exact H6 Parallax score: EMA(tok/s) / (1 + q) - lambda * RTT + beta * prefixMatch
        internal static double ComputeParallaxScore(
            double emaTokS,
            double queueDepth,
            double rttMs,
            double prefixMatch,
            double lambdaRtt = 0.25,
            double betaPrefix = 30.0)
        {
            double tokS = H6NumericHelpers.CheckNonNegNum(emaTokS, "ema_tok_s");
            double q = H6NumericHelpers.CheckNonNegNum(queueDepth, "queue_depth");
            double rtt = H6NumericHelpers.CheckNonNegNum(rttMs, "rtt_ms");
            double pm = H6NumericHelpers.CheckNonNegNum(prefixMatch, "prefix_match");
            double lam = H6NumericHelpers.CheckNonNegNum(lambdaRtt, "lambda_rtt");
            double beta = H6NumericHelpers.CheckNonNegNum(betaPrefix, "beta_prefix");
            if (pm > 1.0)
                throw new H6RouterException("invalid_score_input", "prefix_match must be <= 1.0");
            double score = (tokS / (1.0 + q)) - (lam * rtt) + (beta * pm);
            if (!H6NumericHelpers.IsFinite(score))
                throw new H6RouterException("invalid_score_input", "computed Parallax score is non-finite");
            return score;
        }

        double Now(double? nowOverride)
        {
            double val = nowOverride.HasValue
                ? H6NumericHelpers.CheckNonNegNum(nowOverride.Value, "now")
                : clock();
            if (!H6NumericHelpers.IsFinite(val))
                throw new H6RouterException("invalid_clock", "clock timestamp must be finite");
            return val;
        }

        internal void RegisterRedactionSecret(string secret)
        {
            if (string.IsNullOrEmpty(secret) || secret.Length < 6)
                throw new H6RouterException("invalid_secret", "redaction secret must be a string of length >= 6");
            lock (sync) {
                redactionSecrets.Add(secret);
            }
        }

        H6TelemetryEvent EmitLocked(H6TelemetryEvent ev, IEnumerable<string> extraSecrets = null)
        {
            var allSecrets = new List<string>(redactionSecrets);
            if (extraSecrets != null) allSecrets.AddRange(extraSecrets);

            var clean = new H6TelemetryEvent {
                EventType = H6TelemetryScrubber.ScrubSensitiveText(ev.EventType, allSecrets),
                Ts = H6NumericHelpers.IsFinite(ev.Ts) ? Math.Round(ev.Ts, 6) : 0.0,
                PeerId = ev.PeerId != null ? H6TelemetryScrubber.ScrubSensitiveText(ev.PeerId, allSecrets) : null,
                ModelId = ev.ModelId != null ? H6TelemetryScrubber.ScrubSensitiveText(ev.ModelId, allSecrets) : null,
                TaskClass = ev.TaskClass != null ? H6TelemetryScrubber.ScrubSensitiveText(ev.TaskClass, allSecrets) : null,
                Score = ev.Score.HasValue && H6NumericHelpers.IsFinite(ev.Score.Value) ? (double?)Math.Round(ev.Score.Value, 6) : null,
                QueueDepth = ev.QueueDepth,
                RttMs = ev.RttMs.HasValue && H6NumericHelpers.IsFinite(ev.RttMs.Value) ? (double?)Math.Round(ev.RttMs.Value, 6) : null,
                PrefixMatch = ev.PrefixMatch.HasValue && H6NumericHelpers.IsFinite(ev.PrefixMatch.Value) ? (double?)Math.Round(ev.PrefixMatch.Value, 6) : null,
                SessionDigest = ev.SessionDigest,
                StickyHit = ev.StickyHit,
                StickyOverride = ev.StickyOverride,
                AuxOffloaded = ev.AuxOffloaded,
                Reason = ev.Reason != null ? H6TelemetryScrubber.ScrubSensitiveText(ev.Reason, allSecrets) : null,
                CircuitFrom = ev.CircuitFrom,
                CircuitTo = ev.CircuitTo,
                FailureKind = ev.FailureKind,
                Detail = ev.Detail != null ? H6TelemetryScrubber.ScrubSensitiveText(ev.Detail, allSecrets) : null
            };
            while (events.Count >= Config.MaxEvents)
                events.Dequeue();
            events.Enqueue(clean);
            return clean;
        }

        H6PeerCircuitBreaker GetBreakerLocked(string peerId)
        {
            H6PeerCircuitBreaker cb;
            if (!breakers.TryGetValue(peerId, out cb)) {
                cb = new H6PeerCircuitBreaker(
                    Config.CbFailureThreshold,
                    Config.CbOpenCooldownSec,
                    Config.CbHalfOpenSuccessThreshold,
                    Config.CbHalfOpenMaxProbes,
                    Config.PeerDropTripsImmediately);
                breakers[peerId] = cb;
            }
            return cb;
        }

        void EmitCbTransitionLocked(string peerId, H6CircuitTransition tr, double now)
        {
            if (tr == null) return;
            EmitLocked(new H6TelemetryEvent {
                EventType = "circuit_transition",
                Ts = now,
                PeerId = peerId,
                CircuitFrom = H6ParallaxConstants.ToWire(tr.FromState),
                CircuitTo = H6ParallaxConstants.ToWire(tr.ToState),
                Reason = tr.Reason
            });
        }

        internal H6ArcaneCapability RegisterPeer(string rawJson, double rttMs, double? now = null, long? nowEpochMs = null)
        {
            H6ArcaneCapability cap = H6CapabilityValidator.ParseCapabilityJson(rawJson, Config.MaxCapBytes);
            return RegisterPeer(cap, rttMs, now, nowEpochMs);
        }

        internal H6ArcaneCapability RegisterPeer(byte[] rawBytes, double rttMs, double? now = null, long? nowEpochMs = null)
        {
            H6ArcaneCapability cap = H6CapabilityValidator.ParseCapabilityJson(rawBytes, Config.MaxCapBytes);
            return RegisterPeer(cap, rttMs, now, nowEpochMs);
        }

        internal H6ArcaneCapability RegisterPeer(IDictionary<string, object> payload, double rttMs, double? now = null, long? nowEpochMs = null)
        {
            H6ArcaneCapability cap = H6CapabilityValidator.ValidateObject(payload, Config.MaxCapBytes);
            return RegisterPeer(cap, rttMs, now, nowEpochMs);
        }

        internal H6ArcaneCapability RegisterPeer(H6ArcaneCapability cap, double rttMs, double? now = null, long? nowEpochMs = null)
        {
            if (cap == null)
                throw new H6CapabilityValidationException("cap_bad_type", "capability must not be null");
            double ts = Now(now);
            double rtt = H6NumericHelpers.CheckNonNegNum(rttMs, "rtt_ms");

            if (nowEpochMs.HasValue) {
                if (nowEpochMs.Value < 0)
                    throw new H6CapabilityValidationException("cap_bad_epoch", "now_epoch_ms must be >= 0");
                if (nowEpochMs.Value - cap.TimestampMs > cap.TtlMs)
                    throw new H6CapabilityValidationException("cap_expired", "capability timestamp already expired");
            }

            lock (sync) {
                PeerRecord existing;
                bool hadExisting = peers.TryGetValue(cap.PeerId, out existing);
                if (hadExisting) {
                    if (string.Equals(existing.Cap.InstanceId, cap.InstanceId, StringComparison.Ordinal)) {
                        if (cap.Seq < existing.Cap.Seq) {
                            throw new H6CapabilityValidationException(
                                "cap_seq_regression",
                                "peer " + cap.PeerId + " seq " + cap.Seq + " < current " + existing.Cap.Seq);
                        }
                        existing.Cap = cap;
                        existing.RttMs = rtt;
                        existing.ReceivedAt = ts;
                    } else {
                        // Peer restart (new instanceId): refresh record but intentionally preserve circuit breaker state.
                        peers[cap.PeerId] = new PeerRecord { Cap = cap, RttMs = rtt, ReceivedAt = ts };
                        EmitLocked(new H6TelemetryEvent {
                            EventType = "peer_restarted",
                            Ts = ts,
                            PeerId = cap.PeerId,
                            RttMs = rtt,
                            Reason = "new_instance_id"
                        });
                    }
                } else {
                    peers[cap.PeerId] = new PeerRecord { Cap = cap, RttMs = rtt, ReceivedAt = ts };
                    GetBreakerLocked(cap.PeerId);
                }

                EmitLocked(new H6TelemetryEvent {
                    EventType = "peer_registered",
                    Ts = ts,
                    PeerId = cap.PeerId,
                    RttMs = rtt,
                    Reason = hadExisting ? "capability_updated" : "capability_added"
                });
                return cap;
            }
        }

        internal int RegisterFromPeerListSnapshot(
            ArcaneCapV1PeerListSnapshot snapshot,
            double fallbackRttMs = 5.0,
            long seq = 1,
            double? now = null)
        {
            if (snapshot == null || snapshot.Peers == null) return 0;
            int registered = 0;
            for (int i = 0; i < snapshot.Peers.Length; i++) {
                var entry = snapshot.Peers[i];
                if (entry == null) continue;
                if (entry.Status != ArcaneCapV1PeerStatus.Online && entry.Status != ArcaneCapV1PeerStatus.Busy)
                    continue;
                var cap = H6CapabilityValidator.FromPeerListEntry(entry, seq: seq);
                double rtt = entry.LatencyMs.HasValue ? entry.LatencyMs.Value : fallbackRttMs;
                RegisterPeer(cap, rtt, now);
                registered++;
            }
            return registered;
        }

        internal void UpdatePeerRtt(string peerId, double rttMs, double? now = null)
        {
            double ts = Now(now);
            double rtt = H6NumericHelpers.CheckNonNegNum(rttMs, "rtt_ms");
            lock (sync) {
                PeerRecord rec;
                if (!peers.TryGetValue(peerId ?? "", out rec))
                    throw new H6RouterException("unknown_peer", "peer '" + (peerId ?? "") + "' not registered");
                rec.RttMs = rtt;
                EmitLocked(new H6TelemetryEvent {
                    EventType = "peer_rtt_updated",
                    Ts = ts,
                    PeerId = peerId,
                    RttMs = rtt
                });
            }
        }

        internal void RemovePeer(string peerId, double? now = null)
        {
            double ts = Now(now);
            lock (sync) {
                peers.Remove(peerId ?? "");
                pins.UnpinPeer(peerId ?? "");
                EmitLocked(new H6TelemetryEvent {
                    EventType = "peer_removed",
                    Ts = ts,
                    PeerId = peerId,
                    Reason = "explicit_remove"
                });
            }
        }

        internal H6CircuitBreakerStatus GetCircuitStatus(string peerId, double? now = null)
        {
            double ts = Now(now);
            lock (sync) {
                var cb = GetBreakerLocked(peerId ?? "");
                var tr = cb.Refresh(ts);
                EmitCbTransitionLocked(peerId, tr, ts);
                return cb.Status();
            }
        }

        internal H6TelemetryEvent[] GetEvents()
        {
            lock (sync) {
                return events.ToArray();
            }
        }

        internal Dictionary<string, object>[] GetEventsAsDictionaries()
        {
            lock (sync) {
                var arr = events.ToArray();
                var result = new Dictionary<string, object>[arr.Length];
                for (int i = 0; i < arr.Length; i++)
                    result[i] = arr[i].ToDictionary(redactionSecrets);
                return result;
            }
        }

        internal string GetEventsJsonLines()
        {
            lock (sync) {
                var sb = new StringBuilder();
                bool first = true;
                foreach (var ev in events) {
                    if (!first) sb.Append('\n');
                    first = false;
                    sb.Append(ev.ToJson(redactionSecrets));
                }
                return sb.ToString();
            }
        }

        internal void ClearEvents()
        {
            lock (sync) {
                events.Clear();
            }
        }

        internal int GetPinCount(double? now = null)
        {
            double ts = Now(now);
            lock (sync) {
                pins.PruneExpired(ts);
                return pins.Count;
            }
        }

        double EffectiveEmaTokS(PeerRecord rec, H6ActiveModelCap model)
        {
            double ema;
            if (rec.EmaTokSByModel.TryGetValue(model.Id, out ema)) return ema;
            if (model.MeasuredDecodeTokS.HasValue) return model.MeasuredDecodeTokS.Value;
            return Config.DefaultTokS;
        }

        static H6TaskClass ValidateRequest(H6RoutingRequest req)
        {
            if (req == null)
                throw new H6RouterException("invalid_request", "routing request must not be null");
            if (string.IsNullOrWhiteSpace(req.ModelId))
                throw new H6RouterException("invalid_request", "model_id must be a non-empty string");
            H6TaskClass tc = req.RawTaskClass != null
                ? H6ParallaxConstants.NormalizeTaskClass(req.RawTaskClass)
                : H6ParallaxConstants.NormalizeTaskClass(H6ParallaxConstants.ToWire(req.TaskClass));
            if (req.PromptTokens < 0)
                throw new H6RouterException("invalid_request", "prompt_tokens must be >= 0");
            if (req.EstTotalTokens < 0)
                throw new H6RouterException("invalid_request", "est_total_tokens must be >= 0");
            if (req.CtxNeeded < 0)
                throw new H6RouterException("invalid_request", "ctx_needed must be >= 0");
            if (req.PrefixHashes != null) {
                for (int i = 0; i < req.PrefixHashes.Length; i++) {
                    if (!H6CapabilityValidator.IsValidHex32(req.PrefixHashes[i]))
                        throw new H6RouterException("invalid_prefix_hash", "prefix hash must be 32 hex chars");
                }
            }
            return tc;
        }

        static bool ModelMatches(H6RoutingRequest req, H6ActiveModelCap model)
        {
            bool idMatch = string.Equals(model.Id, req.ModelId, StringComparison.Ordinal) ||
                (model.Aliases != null && model.Aliases.Any(a => string.Equals(a, req.ModelId, StringComparison.Ordinal)));
            if (!idMatch) return false;
            if (req.ModelSha256 != null && !string.Equals(model.ModelSha256, req.ModelSha256.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
            if (req.TokenizerSha256 != null && !string.Equals(model.TokenizerSha256, req.TokenizerSha256.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
            if (req.AdapterSha256 != null && !string.Equals(model.AdapterSha256, req.AdapterSha256.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
            if (req.MmprojSha256 != null && !string.Equals(model.MmprojSha256, req.MmprojSha256.ToLowerInvariant(), StringComparison.Ordinal))
                return false;
            if (req.WeightDtypeTag != null && !string.Equals(model.WeightDtypeTag, req.WeightDtypeTag, StringComparison.Ordinal))
                return false;
            if (req.QualityMode != null && !string.Equals(model.QualityMode, req.QualityMode, StringComparison.Ordinal))
                return false;
            if (req.CtxNeeded > model.CtxMax || model.KvFreeSlots < 1)
                return false;
            if (req.CtxNeeded > 0 && model.KvFreeTokens < req.CtxNeeded)
                return false;
            return true;
        }

        H6ActiveModelCap IsPeerEligibleLocked(
            PeerRecord rec,
            H6RoutingRequest req,
            double now,
            ISet<string> excludePeerIds)
        {
            var cap = rec.Cap;
            if (excludePeerIds != null && excludePeerIds.Contains(cap.PeerId)) return null;
            if ((now - rec.ReceivedAt) > (cap.TtlMs / 1000.0)) return null;
            if (cap.Quota.PausedReason != null) return null;
            if (Config.RequireEncryptedSignaling && !cap.Trust.SignalingEncrypted) return null;
            if (H6ParallaxConstants.PrivacyRank(cap.PrivacyMode) > H6ParallaxConstants.PrivacyRank(req.RequiredPrivacyTier))
                return null;
            if (req.RequiredPrivacyTier == H6PrivacyMode.Tier0PinnedLan && cap.LatencyClass == H6LatencyClass.RelayTurn)
                return null;
            if (cap.LatencyClass == H6LatencyClass.RelayTurn && !cap.Trust.AllowRelayTurn)
                return null;
            if (req.ZeroArchive && !cap.ZeroArchive) return null;
            if (req.RequiredEndpoint != null && (cap.Supports.Endpoints == null || !cap.Supports.Endpoints.Contains(req.RequiredEndpoint)))
                return null;

            // Use max() so peer heartbeats echoing our own in-flight requests never double-count.
            if (Math.Max(cap.Quota.ActiveReqs, rec.LocalInFlightTotal) >= cap.Quota.MaxConcurrentReqs)
                return null;
            if (cap.Quota.TokensUsedLastMin + req.EstTotalTokens > cap.Quota.MaxTokensPerMin)
                return null;
            if (req.PromptTokens > cap.Quota.MaxPromptTokens)
                return null;
            if (req.EstTotalTokens > 0 && req.EstTotalTokens > cap.Quota.DailyTokenBudgetRemaining)
                return null;

            var cb = GetBreakerLocked(cap.PeerId);
            H6CircuitTransition tr;
            bool allowed = cb.AllowRequest(now, out tr);
            EmitCbTransitionLocked(cap.PeerId, tr, now);
            if (!allowed) return null;

            if (cap.ActiveModels != null) {
                for (int i = 0; i < cap.ActiveModels.Length; i++) {
                    if (ModelMatches(req, cap.ActiveModels[i]))
                        return cap.ActiveModels[i];
                }
            }
            return null;
        }

        static bool ReserveLocked(PeerRecord rec, string modelId, H6PeerCircuitBreaker cb)
        {
            rec.LocalInFlightTotal++;
            long cur;
            rec.LocalInFlightByModel.TryGetValue(modelId, out cur);
            rec.LocalInFlightByModel[modelId] = cur + 1;
            return cb.AcquireProbe();
        }

        void ReleaseLocked(string peerId, string modelId)
        {
            PeerRecord rec;
            if (!peers.TryGetValue(peerId ?? "", out rec)) return;
            if (rec.LocalInFlightTotal > 0) rec.LocalInFlightTotal--;
            long cur;
            if (rec.LocalInFlightByModel.TryGetValue(modelId ?? "", out cur)) {
                if (cur > 1) rec.LocalInFlightByModel[modelId] = cur - 1;
                else rec.LocalInFlightByModel.Remove(modelId);
            }
        }

        internal void ReleaseLeaseOnly(string peerId, string modelId, bool wasProbe)
        {
            lock (sync) {
                ReleaseLocked(peerId, modelId);
                if (wasProbe) {
                    H6PeerCircuitBreaker cb;
                    if (breakers.TryGetValue(peerId ?? "", out cb))
                        cb.ReleaseProbe();
                }
            }
        }

        struct CandidateRow
        {
            internal PeerRecord Rec;
            internal H6ActiveModelCap Model;
            internal H6CandidateScore Cand;
        }

        internal H6RoutingDecision Route(
            H6RoutingRequest req,
            double? now = null,
            ISet<string> excludePeerIds = null,
            bool reserve = false)
        {
            double ts = Now(now);
            H6TaskClass taskClass = ValidateRequest(req);
            bool isAux = H6ParallaxConstants.AuxiliaryTaskClasses.Contains(taskClass);

            string rawSession = ExtractSessionKeyRaw(req.Headers, req.ClientSessionKey);
            string sessionHash = null;
            string sessionDigest = null;
            string[] extraScrub = Array.Empty<string>();
            if (rawSession != null) {
                sessionHash = HashSessionKey(rawSession, sessionHashSalt);
                sessionDigest = "sha256:" + sessionHash.Substring(0, 16);
                extraScrub = new[] { rawSession };
                rawSession = null;
            }

            lock (sync) {
                var sortedPeerIds = peers.Keys.ToList();
                sortedPeerIds.Sort(StringComparer.Ordinal);

                var eligible = new List<CandidateRow>();
                for (int i = 0; i < sortedPeerIds.Count; i++) {
                    string pid = sortedPeerIds[i];
                    var rec = peers[pid];
                    var model = IsPeerEligibleLocked(rec, req, ts, excludePeerIds);
                    if (model == null) continue;

                    long localModelInFlight;
                    rec.LocalInFlightByModel.TryGetValue(model.Id, out localModelInFlight);
                    long qEff = Math.Max(model.QueueDepth, localModelInFlight);
                    double ema = EffectiveEmaTokS(rec, model);
                    double pm = PrefixMatchRatio(req.PrefixHashes, model.WarmPrefixHashes);
                    double score = ComputeParallaxScore(ema, qEff, rec.RttMs, pm, Config.LambdaRtt, Config.BetaPrefix);
                    var cb = GetBreakerLocked(pid);

                    eligible.Add(new CandidateRow {
                        Rec = rec,
                        Model = model,
                        Cand = new H6CandidateScore {
                            PeerId = pid,
                            Score = score,
                            EmaTokS = ema,
                            QueueDepth = qEff,
                            RttMs = rec.RttMs,
                            PrefixMatch = pm,
                            TotalVramMb = rec.Cap.TotalVramMb,
                            CircuitState = cb.State
                        }
                    });
                }

                if (eligible.Count == 0) {
                    EmitLocked(new H6TelemetryEvent {
                        EventType = "route_failed",
                        Ts = ts,
                        ModelId = req.ModelId,
                        TaskClass = H6ParallaxConstants.ToWire(taskClass),
                        SessionDigest = sessionDigest,
                        Reason = "no_eligible_peer"
                    }, extraScrub);
                    throw new H6NoEligiblePeerException(
                        "no_eligible_peer",
                        "no healthy peer eligible for model='" + req.ModelId + "' task=" + H6ParallaxConstants.ToWire(taskClass));
                }

                eligible.Sort((a, b) => {
                    int cmp = b.Cand.Score.CompareTo(a.Cand.Score);
                    return cmp != 0 ? cmp : string.Compare(a.Cand.PeerId, b.Cand.PeerId, StringComparison.Ordinal);
                });

                var allCandidates = eligible.Select(r => r.Cand).ToArray();
                CandidateRow selected;
                bool stickyHit = false;
                bool stickyOverride = false;
                bool auxOffloaded = false;
                string reason = "parallax_best";

                string pinnedPeerId = sessionHash != null ? pins.Get(sessionHash, req.ModelId, isAux, ts) : null;

                if (isAux) {
                    var smallRows = eligible
                        .Where(r => r.Cand.TotalVramMb <= Config.SmallPeerVramThresholdMb &&
                                    r.Cand.QueueDepth <= Config.AuxMaxSmallQueue)
                        .ToList();
                    if (smallRows.Count > 0) {
                        var idleSmall = smallRows.Where(r => r.Cand.QueueDepth == 0).ToList();
                        var pool = idleSmall.Count > 0 ? idleSmall : smallRows;
                        pool.Sort((a, b) => {
                            int cmp = b.Cand.Score.CompareTo(a.Cand.Score);
                            return cmp != 0 ? cmp : string.Compare(a.Cand.PeerId, b.Cand.PeerId, StringComparison.Ordinal);
                        });
                        selected = pool[0];
                        auxOffloaded = true;
                        reason = idleSmall.Count > 0 ? "aux_small_idle_peer" : "aux_small_peer";
                        if (string.Equals(pinnedPeerId, selected.Cand.PeerId, StringComparison.Ordinal))
                            stickyHit = true;
                    } else {
                        selected = eligible[0];
                        auxOffloaded = false;
                        reason = "aux_fallback_large_peer";
                    }
                } else {
                    var best = eligible[0];
                    if (pinnedPeerId != null) {
                        int pinIdx = eligible.FindIndex(r => string.Equals(r.Cand.PeerId, pinnedPeerId, StringComparison.Ordinal));
                        if (pinIdx >= 0) {
                            var pinned = eligible[pinIdx];
                            double deficit = best.Cand.Score - pinned.Cand.Score;
                            if (pinned.Cand.QueueDepth <= Config.WarmAffinityMaxQueue &&
                                deficit <= Config.WarmAffinityMaxScoreDeficit) {
                                selected = pinned;
                                stickyHit = true;
                                reason = "sticky_pin_hit";
                            } else {
                                selected = best;
                                stickyOverride = true;
                                reason = pinned.Cand.QueueDepth > Config.WarmAffinityMaxQueue
                                    ? "sticky_override_queue"
                                    : "sticky_override_score_deficit";
                            }
                        } else {
                            selected = best;
                            var cbState = GetBreakerLocked(pinnedPeerId).State;
                            reason = cbState == H6CircuitState.Open
                                ? "sticky_failover_circuit_open"
                                : "sticky_failover_ineligible";
                        }
                    } else {
                        selected = best;
                        reason = sessionHash != null ? "parallax_initial_pin" : "parallax_best";
                    }
                }

                if (sessionHash != null) {
                    bool shouldPin = !(stickyOverride && !Config.OverrideUpdatesPin);
                    if (shouldPin)
                        pins.Pin(sessionHash, req.ModelId, isAux, selected.Cand.PeerId, ts, isHit: stickyHit);
                }

                var selCb = GetBreakerLocked(selected.Cand.PeerId);
                bool isProbe = reserve && ReserveLocked(selected.Rec, selected.Model.Id, selCb);

                var decision = new H6RoutingDecision {
                    PeerId = selected.Cand.PeerId,
                    ModelId = selected.Model.Id,
                    TaskClass = taskClass,
                    Score = selected.Cand.Score,
                    EmaTokS = selected.Cand.EmaTokS,
                    QueueDepth = selected.Cand.QueueDepth,
                    RttMs = selected.Cand.RttMs,
                    PrefixMatch = selected.Cand.PrefixMatch,
                    SessionDigest = sessionDigest,
                    StickyHit = stickyHit,
                    StickyOverride = stickyOverride,
                    AuxOffloaded = auxOffloaded,
                    Reason = reason,
                    CircuitState = selCb.State,
                    IsHalfOpenProbe = isProbe,
                    Candidates = allCandidates
                };

                EmitLocked(new H6TelemetryEvent {
                    EventType = "route_decision",
                    Ts = ts,
                    PeerId = decision.PeerId,
                    ModelId = decision.ModelId,
                    TaskClass = H6ParallaxConstants.ToWire(decision.TaskClass),
                    Score = decision.Score,
                    QueueDepth = decision.QueueDepth,
                    RttMs = decision.RttMs,
                    PrefixMatch = decision.PrefixMatch,
                    SessionDigest = decision.SessionDigest,
                    StickyHit = decision.StickyHit,
                    StickyOverride = decision.StickyOverride,
                    AuxOffloaded = decision.AuxOffloaded,
                    Reason = decision.Reason,
                    CircuitFrom = H6ParallaxConstants.ToWire(decision.CircuitState)
                }, extraScrub);

                return decision;
            }
        }

        internal void RecordSuccess(
            string peerId,
            string modelId,
            double? observedTokS = null,
            double? rttMs = null,
            bool releaseReservation = false,
            bool wasProbe = false,
            double? now = null)
        {
            double ts = Now(now);
            if (observedTokS.HasValue) H6NumericHelpers.CheckNonNegNum(observedTokS.Value, "observed_tok_s");
            if (rttMs.HasValue) H6NumericHelpers.CheckNonNegNum(rttMs.Value, "rtt_ms");

            lock (sync) {
                if (releaseReservation) ReleaseLocked(peerId, modelId);
                PeerRecord rec;
                double? emittedRtt = rttMs;
                if (peers.TryGetValue(peerId ?? "", out rec)) {
                    if (rttMs.HasValue) rec.RttMs = rttMs.Value;
                    emittedRtt = rec.RttMs;
                    if (observedTokS.HasValue) {
                        double prev;
                        double? prevOpt = rec.EmaTokSByModel.TryGetValue(modelId ?? "", out prev) ? (double?)prev : null;
                        rec.EmaTokSByModel[modelId ?? ""] = UpdateEma(prevOpt, observedTokS.Value, Config.EmaAlpha);
                    }
                }
                var cb = GetBreakerLocked(peerId ?? "");
                var tr = cb.RecordSuccess(ts, wasProbe);
                EmitCbTransitionLocked(peerId, tr, ts);
                EmitLocked(new H6TelemetryEvent {
                    EventType = "request_success",
                    Ts = ts,
                    PeerId = peerId,
                    ModelId = modelId,
                    RttMs = emittedRtt
                });
            }
        }

        internal H6CircuitState RecordFailure(
            string peerId,
            string modelId,
            H6FailureKind kind,
            bool releaseReservation = false,
            bool wasProbe = false,
            string detail = null,
            IEnumerable<string> extraSecrets = null,
            double? now = null)
        {
            double ts = Now(now);
            lock (sync) {
                if (releaseReservation) ReleaseLocked(peerId, modelId);
                var cb = GetBreakerLocked(peerId ?? "");
                var tr = cb.RecordFailure(ts, kind, wasProbe);
                EmitCbTransitionLocked(peerId, tr, ts);
                EmitLocked(new H6TelemetryEvent {
                    EventType = "request_failure",
                    Ts = ts,
                    PeerId = peerId,
                    ModelId = modelId,
                    FailureKind = H6ParallaxConstants.ToWire(kind),
                    CircuitTo = H6ParallaxConstants.ToWire(cb.State),
                    Detail = detail
                }, extraSecrets);
                return cb.State;
            }
        }

        internal H6RouteLease Lease(H6RoutingRequest req, double? now = null, ISet<string> excludePeerIds = null)
        {
            string rawSession = req != null ? ExtractSessionKeyRaw(req.Headers, req.ClientSessionKey) : null;
            string[] extraScrub = rawSession != null ? new[] { rawSession } : Array.Empty<string>();
            var decision = Route(req, now, excludePeerIds, reserve: true);
            return new H6RouteLease(this, decision, now, extraScrub);
        }

        internal T ExecuteWithLease<T>(
            H6RoutingRequest req,
            Func<H6RoutingDecision, T> invokeFn,
            double? now = null,
            ISet<string> excludePeerIds = null,
            Func<T, double?> observedTokSFn = null)
        {
            if (invokeFn == null)
                throw new H6RouterException("invalid_request", "invokeFn must not be null");
            using (var lease = Lease(req, now, excludePeerIds)) {
                try {
                    T result = invokeFn(lease.Decision);
                    double? tokS = observedTokSFn != null ? observedTokSFn(result) : null;
                    lease.MarkSucceeded(observedTokS: tokS);
                    return result;
                } catch (H6AttemptFailureException ex) {
                    lease.MarkFailed(ex.Kind, ex.Detail);
                    throw;
                } catch (Exception ex) {
                    lease.MarkFailed(H6FailureKind.TransportError, ex.Message);
                    throw;
                }
            }
        }

        internal H6FailoverResult<T> RouteWithFailover<T>(
            H6RoutingRequest req,
            Func<H6RoutingDecision, T> invokeFn,
            int maxAttempts = 3,
            double? now = null,
            Func<T, double?> observedTokSFn = null)
        {
            if (maxAttempts < 1)
                throw new H6RouterException("invalid_config", "max_attempts must be >= 1");
            if (invokeFn == null)
                throw new H6RouterException("invalid_request", "invokeFn must not be null");

            string rawSession = req != null ? ExtractSessionKeyRaw(req.Headers, req.ClientSessionKey) : null;
            string[] extraScrub = rawSession != null ? new[] { rawSession } : Array.Empty<string>();
            rawSession = null;

            var excluded = new HashSet<string>(StringComparer.Ordinal);
            Exception lastEx = null;

            for (int attempt = 0; attempt < maxAttempts; attempt++) {
                var decision = Route(req, now, excluded, reserve: true);
                T result;
                try {
                    result = invokeFn(decision);
                } catch (H6AttemptFailureException ex) {
                    RecordFailure(
                        decision.PeerId,
                        decision.ModelId,
                        ex.Kind,
                        releaseReservation: true,
                        wasProbe: decision.IsHalfOpenProbe,
                        detail: ex.Detail,
                        extraSecrets: extraScrub,
                        now: now);
                    if (ex.EmittedFirstToken) {
                        // Zero-retry-after-first-token invariant.
                        throw;
                    }
                    excluded.Add(decision.PeerId);
                    lastEx = ex;
                    continue;
                } catch (Exception ex) {
                    RecordFailure(
                        decision.PeerId,
                        decision.ModelId,
                        H6FailureKind.TransportError,
                        releaseReservation: true,
                        wasProbe: decision.IsHalfOpenProbe,
                        detail: ex.Message,
                        extraSecrets: extraScrub,
                        now: now);
                    excluded.Add(decision.PeerId);
                    lastEx = ex;
                    continue;
                }

                double? obsTokS = observedTokSFn != null ? observedTokSFn(result) : null;
                RecordSuccess(
                    decision.PeerId,
                    decision.ModelId,
                    observedTokS: obsTokS,
                    releaseReservation: true,
                    wasProbe: decision.IsHalfOpenProbe,
                    now: now);

                return new H6FailoverResult<T> {
                    Decision = decision,
                    Value = result,
                    AttemptsUsed = attempt + 1
                };
            }

            string tail = H6TelemetryScrubber.ScrubSensitiveText(lastEx != null ? lastEx.Message : "unknown", extraScrub);
            throw new H6NoEligiblePeerException(
                "failover_exhausted",
                "all " + maxAttempts + " failover attempt(s) failed: " + tail);
        }
    }

    internal sealed class H6FailoverResult<T>
    {
        internal H6RoutingDecision Decision { get; set; }
        internal T Value { get; set; }
        internal int AttemptsUsed { get; set; }
    }
}
