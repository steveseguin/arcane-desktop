using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    // =========================================================================
    // Shared Wave W9 Exceptions & C# 7.3 Helpers (zero unsafe / pragma / IsFinite)
    // =========================================================================

    internal sealed class TelemetryErrorException : Exception
    {
        internal string Code { get; }
        internal string Detail { get; }

        internal TelemetryErrorException(string code, string message)
            : base((code ?? "TELEMETRY_ERROR") + ": " + (message ?? ""))
        {
            Code = code ?? "TELEMETRY_ERROR";
            Detail = message ?? "";
        }
    }

    internal sealed class FitStorageErrorException : Exception
    {
        internal string Code { get; }
        internal string Detail { get; }

        internal FitStorageErrorException(string code, string message)
            : base((code ?? "FIT_STORAGE_ERROR") + ": " + (message ?? ""))
        {
            Code = code ?? "FIT_STORAGE_ERROR";
            Detail = message ?? "";
        }
    }

    internal sealed class PairingErrorException : Exception
    {
        internal string Code { get; }
        internal string Detail { get; }

        internal PairingErrorException(string code, string message)
            : base((code ?? "PAIRING_ERROR") + ": " + (message ?? ""))
        {
            Code = code ?? "PAIRING_ERROR";
            Detail = message ?? "";
        }
    }

    internal static class W9Compat
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        internal static double RoundHalfToEven(double value, int digits)
        {
            return Math.Round(value, digits, MidpointRounding.ToEven);
        }

        internal static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            byte[] ba = Utf8NoBom.GetBytes(a);
            byte[] bb = Utf8NoBom.GetBytes(b);
            if (ba.Length != bb.Length) return false;
            int diff = 0;
            for (int i = 0; i < ba.Length; i++) diff |= ba[i] ^ bb[i];
            return diff == 0;
        }

        internal static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        internal static string ToLowerHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        internal static byte[] FromHexStrict(string hex)
        {
            if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0)
                throw new FormatException("Hex string must have even non-zero length.");
            var output = new byte[hex.Length / 2];
            for (int i = 0; i < output.Length; i++) {
                int hi = HexVal(hex[i * 2]);
                int lo = HexVal(hex[i * 2 + 1]);
                if (hi < 0 || lo < 0)
                    throw new FormatException("Invalid hex character.");
                output[i] = (byte)((hi << 4) | lo);
            }
            return output;
        }

        static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        internal static bool TryParseRealInt64(object value, out long result)
        {
            result = 0;
            if (value == null || value is bool) return false;
            if (value is int i) { result = i; return true; }
            if (value is long l) { result = l; return true; }
            if (value is short s) { result = s; return true; }
            if (value is byte b) { result = b; return true; }
            if (value is uint ui) { result = ui; return true; }
            if (value is ulong ul && ul <= (ulong)long.MaxValue) { result = (long)ul; return true; }
            return false;
        }

        internal static bool TryParseRealDouble(object value, out double result)
        {
            result = 0.0;
            if (value == null || value is bool) return false;
            if (value is int i) { result = i; return true; }
            if (value is long l) { result = l; return true; }
            if (value is short s) { result = s; return true; }
            if (value is byte b) { result = b; return true; }
            if (value is uint ui) { result = ui; return true; }
            if (value is ulong ul) { result = ul; return true; }
            if (value is float f) {
                if (!IsFinite(f)) return false;
                result = f;
                return true;
            }
            if (value is double d) {
                if (!IsFinite(d)) return false;
                result = d;
                return true;
            }
            if (value is decimal m) {
                result = (double)m;
                return IsFinite(result);
            }
            return false;
        }

        internal static bool IsRealNumber(object value)
        {
            double ignored;
            return TryParseRealDouble(value, out ignored);
        }

        internal static string DumpsAsciiJson(object payload, int indent = 0)
        {
            var sb = new StringBuilder();
            WriteJsonValue(sb, payload, indent, 0);
            return sb.ToString();
        }

        static void WriteJsonValue(StringBuilder sb, object value, int indent, int depth)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is string s) { WriteJsonString(sb, s); return; }
            if (value is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is uint ui) { sb.Append(ui.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is ulong ul) { sb.Append(ul.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is short sh) { sb.Append(sh.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is byte by) { sb.Append(by.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is decimal dec) { sb.Append(dec.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is float f) {
                if (!IsFinite(f)) throw new ArgumentException("NaN/Infinity forbidden in JSON output.");
                sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is double d) {
                if (!IsFinite(d)) throw new ArgumentException("NaN/Infinity forbidden in JSON output.");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is IDictionary dict) {
                WriteJsonDict(sb, dict, indent, depth);
                return;
            }
            if (value is IEnumerable seq) {
                WriteJsonArray(sb, seq, indent, depth);
                return;
            }
            WriteJsonString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        static void WriteJsonDict(StringBuilder sb, IDictionary dict, int indent, int depth)
        {
            if (dict.Count == 0) { sb.Append("{}"); return; }
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict) {
                if (!first) sb.Append(',');
                first = false;
                if (indent > 0) {
                    sb.Append('\n');
                    sb.Append(' ', (depth + 1) * indent);
                }
                WriteJsonString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "");
                sb.Append(indent > 0 ? ": " : ":");
                WriteJsonValue(sb, entry.Value, indent, depth + 1);
            }
            if (indent > 0) {
                sb.Append('\n');
                sb.Append(' ', depth * indent);
            }
            sb.Append('}');
        }

        static void WriteJsonArray(StringBuilder sb, IEnumerable seq, int indent, int depth)
        {
            var items = new List<object>();
            foreach (object item in seq) items.Add(item);
            if (items.Count == 0) { sb.Append("[]"); return; }
            sb.Append('[');
            for (int i = 0; i < items.Count; i++) {
                if (i > 0) sb.Append(',');
                if (indent > 0) {
                    sb.Append('\n');
                    sb.Append(' ', (depth + 1) * indent);
                }
                WriteJsonValue(sb, items[i], indent, depth + 1);
            }
            if (indent > 0) {
                sb.Append('\n');
                sb.Append(' ', depth * indent);
            }
            sb.Append(']');
        }

        static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c >= 0x7f) {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        } else {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        internal static bool IsAllAscii(string s)
        {
            if (s == null) return true;
            for (int i = 0; i < s.Length; i++) {
                if (s[i] >= 128) return false;
            }
            return true;
        }

        internal static string GenerateRandomBytesHex(int numBytes)
        {
            var buf = new byte[numBytes];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            return ToLowerHex(buf);
        }

        internal static int RandomIntBelow(int maxExclusive)
        {
            if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            uint limit = (uint)maxExclusive;
            uint maxUnbiased = uint.MaxValue - ((uint.MaxValue % limit) + 1u) % limit;
            var buf = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) {
                while (true) {
                    rng.GetBytes(buf);
                    uint v = BitConverter.ToUInt32(buf, 0);
                    if (v <= maxUnbiased) return (int)(v % limit);
                }
            }
        }

        internal static string GenerateUrlSafeToken(int numBytes)
        {
            var buf = new byte[numBytes];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            return Convert.ToBase64String(buf).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        internal static byte[] HmacSha256(byte[] key, byte[] message)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(message);
        }

        internal static string HmacSha256Hex(byte[] key, byte[] message)
        {
            return ToLowerHex(HmacSha256(key, message));
        }

        internal static long UnixTimeSecondsNow()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        internal static long UnixTimeMillisecondsNow()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
    }

    // =========================================================================
    // U2 -- Real JSON >= 1 Hz SSE Progress & Engine /ui Oversight Snapshot
    // =========================================================================

    internal sealed class U2ParsedSseEvent
    {
        internal string Event { get; set; } = "message";
        internal string Id { get; set; }
        internal Dictionary<string, object> Data { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class U2ParsedSseStream
    {
        internal List<U2ParsedSseEvent> ProgressEvents { get; set; } = new List<U2ParsedSseEvent>();
        internal List<U2ParsedSseEvent> OtherDataEvents { get; set; } = new List<U2ParsedSseEvent>();
        internal List<PromptProgressEvent> PromptProgressEvents { get; set; } = new List<PromptProgressEvent>();
        internal List<string> CommentLines { get; set; } = new List<string>();
        internal bool DoneMarkerSeen { get; set; }
    }

    internal sealed class U2ProgressStreamReport
    {
        internal bool Ok { get; set; }
        internal int EventCount { get; set; }
        internal int PromptProgressCount { get; set; }
        internal int CommentLinesIgnored { get; set; }
        internal double SpanS { get; set; }
        internal long MaxGapMs { get; set; }
        internal double EffectiveHz { get; set; }
        internal bool DoneMarkerSeen { get; set; }
    }

    internal sealed class U2OversightPlainEnglishView
    {
        internal string OverallBadge { get; set; } = "Checking...";
        internal string SlotsLabel { get; set; } = "Active chats: Not measured";
        internal string MemoryLabel { get; set; } = "Memory: Not measured";
        internal string MemoryReuseLabel { get; set; } = "Memory reuse: Not measured";
        internal string SpeedLabel { get; set; } = "Speed: Not measured";
        internal string SpeedDetail { get; set; } = "";
        internal string HealthLabel { get; set; } = "Hardware health: Not checked yet";
        internal string PcMemoryLabel { get; set; } = "PC memory: Not measured";
        internal string SharingLabel { get; set; } = "Device sharing: Off";
        internal Dictionary<string, string> Cards { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            var cardCopy = new Dictionary<string, object>(StringComparer.Ordinal);
            if (Cards != null) {
                foreach (var kv in Cards)
                    cardCopy[kv.Key] = kv.Value ?? "";
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["overall_badge"] = OverallBadge ?? "",
                ["slots_label"] = SlotsLabel ?? "",
                ["memory_label"] = MemoryLabel ?? "",
                ["memory_reuse_label"] = MemoryReuseLabel ?? "",
                ["speed_label"] = SpeedLabel ?? "",
                ["speed_detail"] = SpeedDetail ?? "",
                ["health_label"] = HealthLabel ?? "",
                ["pc_memory_label"] = PcMemoryLabel ?? "",
                ["sharing_label"] = SharingLabel ?? "",
                ["cards"] = cardCopy
            };
        }
    }

    internal sealed class U2OversightGpuInput
    {
        internal int Index { get; set; }
        internal string Name { get; set; }
        internal string Vendor { get; set; }
        internal string Arch { get; set; }
        internal bool? IsDisplay { get; set; }
        internal double? VramUsedMiB { get; set; }
        internal double? VramTotalMiB { get; set; }
        internal double? UtilPct { get; set; }
        internal double? TempC { get; set; }
        internal double? PowerW { get; set; }
    }

    internal sealed class U2OversightSnapshotRequest
    {
        internal string ActiveModel { get; set; }
        internal string Lora { get; set; }
        internal string Mmproj { get; set; }
        internal string QualityPill { get; set; }
        internal string KvDtype { get; set; }
        internal string Sampling { get; set; }
        internal double? TokS { get; set; }
        internal double? TtftMs { get; set; }
        internal double? KvHitPct { get; set; }
        internal int? ContextUsedTokens { get; set; }
        internal int? ContextMaxTokens { get; set; }
        internal int? ActiveSlots { get; set; }
        internal int? MaxSlots { get; set; }
        internal int? FaultDelta { get; set; }
        internal U2OversightGpuInput[] Gpus { get; set; } = Array.Empty<U2OversightGpuInput>();
        internal long? CommitMiB { get; set; }
        internal long? PredictedCommitMiB { get; set; }
        internal long? CommitLimitMiB { get; set; }
        internal bool P2pEnabled { get; set; }
        internal bool P2pPaused { get; set; }
        internal string P2pPauseReason { get; set; }
        internal int P2pPeerCount { get; set; }
        internal int P2pActiveJobs { get; set; }
        internal bool SmokeDrawerEnabled { get; set; } = true;
        internal bool SmokeDrawerCollapsed { get; set; } = true;
        internal int SmokeDrawerMaxTokens { get; set; } = 64;
        internal long? TimestampMs { get; set; }
    }

    internal sealed class U2ProgressSseEmitter
    {
        readonly string requestId;
        readonly double intervalS;
        readonly string qualityMode;
        readonly Func<double> clockS;
        readonly Func<long> wallMs;
        readonly double startS;
        int seq;
        double? lastEmitS;

        internal int Seq => seq;

        internal U2ProgressSseEmitter(
            string requestId,
            double intervalS = 0.5,
            string qualityMode = "Lossless",
            Func<double> clockS = null,
            Func<long> wallMs = null)
        {
            if (string.IsNullOrEmpty(requestId) || requestId.IndexOf('\r') >= 0 || requestId.IndexOf('\n') >= 0)
                throw new TelemetryErrorException("INVALID_REQUEST_ID", "request_id must be non-empty single-line text");
            if (!W9Compat.IsFinite(intervalS) || intervalS <= 0.0 || intervalS > 1.0)
                throw new TelemetryErrorException("INVALID_INTERVAL", "interval_s must be in (0, 1.0] to guarantee >=1 Hz SSE");
            if (!U2TelemetrySse.ValidQualityPills.Contains(qualityMode))
                throw new TelemetryErrorException("INVALID_QUALITY_PILL", "Unsupported quality_mode: " + qualityMode);

            this.requestId = requestId;
            this.intervalS = intervalS;
            this.qualityMode = qualityMode;
            this.clockS = clockS ?? (() => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency);
            this.wallMs = wallMs ?? W9Compat.UnixTimeMillisecondsNow;
            startS = this.clockS();
        }

        internal Dictionary<string, object> BuildPayload(
            string phase,
            int promptTokensProcessed = 0,
            int promptTokensTotal = 0,
            int generatedTokens = 0,
            object decodeTokS = null,
            object ttftMs = null,
            object kvHitPct = null,
            object contextFullnessPct = null,
            string activeModel = null,
            IDictionary<string, object> extra = null)
        {
            if (!U2TelemetrySse.ValidPhases.Contains(phase))
                throw new TelemetryErrorException("INVALID_PHASE", "Unknown progress phase: " + phase);
            if (promptTokensProcessed < 0)
                throw new TelemetryErrorException("INVALID_COUNTER", "prompt_tokens_processed must be a non-negative integer");
            if (promptTokensTotal < 0)
                throw new TelemetryErrorException("INVALID_COUNTER", "prompt_tokens_total must be a non-negative integer");
            if (generatedTokens < 0)
                throw new TelemetryErrorException("INVALID_COUNTER", "generated_tokens must be a non-negative integer");

            double nowS = clockS();
            long elapsedMs = Math.Max(0L, (long)W9Compat.RoundHalfToEven((nowS - startS) * 1000.0, 0));
            seq++;
            lastEmitS = nowS;

            object decVal = U2TelemetrySse.MetricOrNa(decodeTokS ?? U2TelemetrySse.NaSentinel, 0.0, null, 2);
            double decNum;
            object wordsSec = W9Compat.TryParseRealDouble(decVal, out decNum)
                ? (object)W9Compat.RoundHalfToEven(decNum * U2TelemetrySse.ApproxWordsPerToken, 1)
                : U2TelemetrySse.NaSentinel;

            var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = U2TelemetrySse.SseProgressSchema,
                ["type"] = "progress",
                ["request_id"] = requestId,
                ["seq"] = seq,
                ["timestamp_ms"] = wallMs(),
                ["elapsed_ms"] = elapsedMs,
                ["phase"] = phase,
                ["return_progress"] = true,
                ["active_model"] = string.IsNullOrEmpty(activeModel) ? U2TelemetrySse.NaSentinel : activeModel,
                ["prompt_tokens_processed"] = promptTokensProcessed,
                ["prompt_tokens_total"] = promptTokensTotal,
                ["generated_tokens"] = generatedTokens,
                ["decode_tok_s"] = decVal,
                ["words_per_sec_approx"] = wordsSec,
                ["ttft_ms"] = U2TelemetrySse.MetricOrNa(ttftMs ?? U2TelemetrySse.NaSentinel, 0.0, null, 2),
                ["kv_hit_pct"] = U2TelemetrySse.MetricOrNa(kvHitPct ?? U2TelemetrySse.NaSentinel, 0.0, 100.0, 2),
                ["context_fullness_pct"] = U2TelemetrySse.MetricOrNa(contextFullnessPct ?? U2TelemetrySse.NaSentinel, 0.0, 100.0, 2),
                ["quality_mode"] = qualityMode
            };

            if (extra != null) {
                U2TelemetrySse.AssertNoChatCreep(extra, "$");
                foreach (var kv in extra) {
                    if (!payload.ContainsKey(kv.Key))
                        payload[kv.Key] = kv.Value;
                }
            }

            return (Dictionary<string, object>)U2TelemetrySse.RedactSecrets(payload);
        }

        internal string EmitIfDue(
            string phase,
            int promptTokensProcessed = 0,
            int promptTokensTotal = 0,
            int generatedTokens = 0,
            object decodeTokS = null,
            object ttftMs = null,
            object kvHitPct = null,
            object contextFullnessPct = null,
            string activeModel = null,
            IDictionary<string, object> extra = null)
        {
            double nowS = clockS();
            if (lastEmitS.HasValue && (nowS - lastEmitS.Value) + 1e-9 < intervalS)
                return null;
            var payload = BuildPayload(phase, promptTokensProcessed, promptTokensTotal, generatedTokens,
                decodeTokS, ttftMs, kvHitPct, contextFullnessPct, activeModel, extra);
            return U2TelemetrySse.FormatSseProgressFrame(payload, "progress", Convert.ToString(payload["seq"], CultureInfo.InvariantCulture));
        }

        internal string ForceEmit(
            string phase,
            int promptTokensProcessed = 0,
            int promptTokensTotal = 0,
            int generatedTokens = 0,
            object decodeTokS = null,
            object ttftMs = null,
            object kvHitPct = null,
            object contextFullnessPct = null,
            string activeModel = null,
            IDictionary<string, object> extra = null)
        {
            var payload = BuildPayload(phase, promptTokensProcessed, promptTokensTotal, generatedTokens,
                decodeTokS, ttftMs, kvHitPct, contextFullnessPct, activeModel, extra);
            return U2TelemetrySse.FormatSseProgressFrame(payload, "progress", Convert.ToString(payload["seq"], CultureInfo.InvariantCulture));
        }
    }

    internal static class U2TelemetrySse
    {
        internal const string SseProgressSchema = "arcane.progress.v1";
        internal const string OversightSchema = "arcane.ui.oversight.v1";
        internal const string ConsoleRole = "oversight_management_config";
        internal const string NaSentinel = "N/A";
        internal const double ApproxWordsPerToken = 0.75;

        internal static readonly HashSet<string> ValidPhases = new HashSet<string>(StringComparer.Ordinal) {
            "queued", "prefill", "decode", "done", "error"
        };
        internal static readonly HashSet<string> ValidQualityPills = new HashSet<string>(StringComparer.Ordinal) {
            "Lossless", "Balanced", "Speed", NaSentinel
        };
        internal static readonly HashSet<string> ValidSampling = new HashSet<string>(StringComparer.Ordinal) {
            "T>0", "T=0", NaSentinel
        };
        internal static readonly HashSet<string> ValidFaultStatus = new HashSet<string>(StringComparer.Ordinal) {
            "OK", "FAULT", NaSentinel
        };
        internal static readonly HashSet<string> LossyKvDtypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "q8_0", "k8v4", "int4", "q4_0", "fp4"
        };
        internal static readonly HashSet<string> ForbiddenChatUiKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "messages", "chat_history", "chat_log", "chat_input", "conversation", "conversation_history",
            "transcript", "prompt_text", "user_prompt", "raw_prompt", "system_prompt", "assistant_reply",
            "raw_response", "completion_text", "composer", "composer_text", "attachments",
            "rendered_markdown", "reasoning_trace", "thinking_text"
        };

        static readonly HashSet<string> SensitiveKeyExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "api_key", "apikey", "auth_token", "auth", "authorization", "proxy_authorization",
            "cookie", "set_cookie", "token", "access_token", "refresh_token", "session_token",
            "id_token", "hf_token", "github_token", "secret", "client_secret", "room_secret",
            "ninja_password", "password", "passwd", "pwd", "passphrase", "psk", "pin",
            "pairing_pin", "private_key", "bearer", "credential", "credentials",
            "sealed_envelope", "pairing_key"
        };

        static readonly string[] SensitiveKeySuffixes = {
            "_api_key", "_apikey", "_auth_token", "_access_token", "_refresh_token",
            "_session_token", "_secret", "_password", "_passwd", "_private_key", "_pairing_pin"
        };

        static readonly HashSet<string> SensitiveQueryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "password", "passwd", "pwd", "pswd", "secret", "room_secret", "pin", "pairing_pin",
            "key", "api_key", "apikey", "token", "auth", "auth_token", "access_token", "psk", "passphrase"
        };

        static readonly string[] RequiredProgressKeys = {
            "schema", "type", "request_id", "seq", "timestamp_ms", "elapsed_ms", "phase",
            "return_progress", "prompt_tokens_processed", "prompt_tokens_total",
            "generated_tokens", "decode_tok_s", "ttft_ms", "kv_hit_pct",
            "context_fullness_pct", "quality_mode"
        };

        static readonly string[] RequiredSnapshotKeys = {
            "schema_version", "console_role", "zero_cdn", "timestamp_ms", "active_model",
            "lora", "mmproj", "quality_pill", "kv_dtype", "sampling", "throughput",
            "fault_delta", "fault_status", "gpus", "commit", "p2p", "smoke_test_drawer"
        };

        static readonly Regex BearerRe = new Regex(@"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/=]{6,}", RegexOptions.Compiled);
        static readonly Regex AuthHdrRe = new Regex(@"(?i)\b((?:Proxy-)?Authorization)\s*[:=]\s*(?!\[REDACTED\])[^\s,;""']+(?:\s+[^\s,;""']+)?", RegexOptions.Compiled);
        static readonly Regex TokenPrefixRe = new Regex(@"\b(?:sk-[A-Za-z0-9_\-]{12,}|hf_[A-Za-z0-9]{12,}|gh[pousr]_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{20,})\b", RegexOptions.Compiled);
        static readonly Regex UrlRe = new Regex(@"(?i)\bhttps?://[^\s'""<>]+", RegexOptions.Compiled);
        static readonly Regex RelQuerySecretRe = new Regex(@"(?i)([?&](?:password|passwd|pwd|secret|room_secret|pin|pairing_pin|key|api_key|apikey|token|auth|auth_token|access_token|psk|passphrase)=)([^&\s'""<>#]+)", RegexOptions.Compiled);
        static readonly Regex RelPswdSecretRe = new Regex(@"(?i)([?&]pswd=)(?!(?:true|false)(?:[&\s'""<>#]|$))([^&\s'""<>#]+)", RegexOptions.Compiled);
        static readonly Regex LoopbackHostRe = new Regex(@"^(?:127\.0\.0\.1|localhost|\[?::1\]?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex[] ExternalCdnPatterns = {
            new Regex(@"(?i)@import\b", RegexOptions.Compiled),
            new Regex(@"(?i)(?:src|href)\s*=\s*['""]//", RegexOptions.Compiled),
            new Regex(@"(?i)url\s*\(\s*['""]?(?:https?:|//)", RegexOptions.Compiled),
            new Regex(@"(?i)\b(?:fonts\.googleapis|unpkg\.com|jsdelivr|cdnjs|analytics|gtag)\b", RegexOptions.Compiled)
        };

        internal static object MetricOrNa(object value, double minVal = 0.0, double? maxVal = null, int ndigits = 2)
        {
            if (value == null) return NaSentinel;
            if (value is string s) {
                string t = s.Trim();
                if (t == NaSentinel || t.Length == 0) return NaSentinel;
                string tl = t.ToLowerInvariant();
                if (tl == "unknown" || tl == "unmeasured" || tl == "none" || tl == "null" || tl == "n/a")
                    return NaSentinel;
                throw new TelemetryErrorException("INVALID_METRIC", "Expected number or 'N/A', got string '" + s + "'");
            }
            if (value is bool) return NaSentinel;
            long intVal;
            if (W9Compat.TryParseRealInt64(value, out intVal)) {
                if (intVal < minVal)
                    throw new TelemetryErrorException("INVALID_METRIC", "Metric " + intVal + " below minimum " + minVal);
                if (maxVal.HasValue && intVal > maxVal.Value)
                    throw new TelemetryErrorException("INVALID_METRIC", "Metric " + intVal + " above maximum " + maxVal.Value);
                return intVal;
            }
            double fval;
            if (!W9Compat.TryParseRealDouble(value, out fval))
                return NaSentinel;
            if (fval < minVal)
                throw new TelemetryErrorException("INVALID_METRIC", "Metric " + fval + " below minimum " + minVal);
            if (maxVal.HasValue && fval > maxVal.Value)
                throw new TelemetryErrorException("INVALID_METRIC", "Metric " + fval + " above maximum " + maxVal.Value);
            return W9Compat.RoundHalfToEven(fval, ndigits);
        }

        internal static bool IsSensitiveKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string norm = key.Trim().ToLowerInvariant().Replace('-', '_');
            if (SensitiveKeyExact.Contains(norm)) return true;
            for (int i = 0; i < SensitiveKeySuffixes.Length; i++) {
                if (norm.EndsWith(SensitiveKeySuffixes[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        static string RedactUrlString(string url)
        {
            string normalized = url.Replace('\\', '/');
            Uri uri;
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out uri)) return url;

            bool changed = false;
            string userInfo = uri.UserInfo;
            string hostPart = uri.Host;
            if (uri.HostNameType == UriHostNameType.IPv6 && !hostPart.StartsWith("[", StringComparison.Ordinal))
                hostPart = "[" + hostPart + "]";
            string portPart = uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);

            string newAuth = hostPart + portPart;
            if (!string.IsNullOrEmpty(userInfo)) {
                newAuth = "[REDACTED]@" + newAuth;
                changed = true;
            }

            string query = uri.Query;
            if (!string.IsNullOrEmpty(query) && query.StartsWith("?", StringComparison.Ordinal)) {
                string rawQ = query.Substring(1);
                string[] parts = rawQ.Split('&');
                var newParts = new List<string>(parts.Length);
                bool qChanged = false;
                for (int i = 0; i < parts.Length; i++) {
                    string p = parts[i];
                    if (p.Length == 0) continue;
                    int eq = p.IndexOf('=');
                    string k = eq >= 0 ? Uri.UnescapeDataString(p.Substring(0, eq).Replace('+', ' ')) : Uri.UnescapeDataString(p.Replace('+', ' '));
                    string v = eq >= 0 ? Uri.UnescapeDataString(p.Substring(eq + 1).Replace('+', ' ')) : "";
                    string kl = k.Trim().ToLowerInvariant();
                    if (kl == "pswd" && (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase))) {
                        newParts.Add(Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(v));
                    } else if (SensitiveQueryKeys.Contains(kl)) {
                        newParts.Add(Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString("[REDACTED]"));
                        qChanged = true;
                    } else {
                        newParts.Add(p);
                    }
                }
                if (qChanged) {
                    query = "?" + string.Join("&", newParts);
                    changed = true;
                }
            }

            string fragment = uri.Fragment;
            if (!string.IsNullOrEmpty(fragment) && TokenPrefixRe.IsMatch(fragment)) {
                fragment = TokenPrefixRe.Replace(fragment, "[REDACTED]");
                changed = true;
            }

            if (!changed) return url;
            return uri.Scheme + "://" + newAuth + uri.AbsolutePath + query + fragment;
        }

        internal static string RedactSecretsInText(string text, IEnumerable<string> extraSecrets = null)
        {
            if (text == null) return null;
            string outText = UrlRe.Replace(text, m => RedactUrlString(m.Value));
            outText = RelQuerySecretRe.Replace(outText, m => m.Groups[1].Value + "[REDACTED]");
            outText = RelPswdSecretRe.Replace(outText, m => m.Groups[1].Value + "[REDACTED]");
            outText = AuthHdrRe.Replace(outText, m => m.Groups[1].Value + ": [REDACTED]");
            outText = BearerRe.Replace(outText, m => m.Groups[1].Value + " [REDACTED]");
            outText = TokenPrefixRe.Replace(outText, "[REDACTED]");
            if (extraSecrets != null) {
                foreach (string sec in extraSecrets) {
                    if (!string.IsNullOrEmpty(sec) && sec.Length >= 4 && outText.IndexOf(sec, StringComparison.Ordinal) >= 0)
                        outText = outText.Replace(sec, "[REDACTED]");
                }
            }
            return outText;
        }

        internal static object RedactSecrets(object value, IEnumerable<string> extraSecrets = null)
        {
            if (value == null) return null;
            if (value is string s) return RedactSecretsInText(s, extraSecrets);
            if (value is IDictionary dict) {
                var cleaned = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (DictionaryEntry entry in dict) {
                    string k = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "";
                    object v = entry.Value;
                    if (IsSensitiveKey(k)) {
                        bool isEmptyOrFalse = v == null || (v is string sv && sv.Length == 0) || (v is bool bv && !bv);
                        cleaned[k] = isEmptyOrFalse ? v : "[REDACTED]";
                    } else {
                        cleaned[k] = RedactSecrets(v, extraSecrets);
                    }
                }
                return cleaned;
            }
            if (value is IList list) {
                var cleaned = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++) cleaned.Add(RedactSecrets(list[i], extraSecrets));
                return cleaned;
            }
            return value;
        }

        static string SanitizeSseField(string value, string fieldName)
        {
            if (value == null) value = "";
            if (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0 || value.IndexOf('\0') >= 0)
                throw new TelemetryErrorException("SSE_CRLF_INJECTION", "Control newline/NUL forbidden in SSE " + fieldName);
            return value;
        }

        internal static string FormatSseProgressFrame(
            IDictionary<string, object> payload,
            string eventName = "progress",
            string eventId = null)
        {
            string safeEvent = SanitizeSseField(eventName, "event");
            if (safeEvent.Length == 0)
                throw new TelemetryErrorException("SSE_INVALID_EVENT", "event_name must be non-empty");
            object cleanPayload = RedactSecrets(payload ?? new Dictionary<string, object>(StringComparer.Ordinal));
            string encoded = W9Compat.DumpsAsciiJson(cleanPayload);
            var sb = new StringBuilder();
            if (eventId != null)
                sb.Append("id: ").Append(SanitizeSseField(eventId, "id")).Append('\n');
            sb.Append("event: ").Append(safeEvent).Append('\n');
            sb.Append("data: ").Append(encoded).Append("\n\n");
            return sb.ToString();
        }

        internal static string FormatSseComment(string text = "ping")
        {
            return ": " + SanitizeSseField(text, "comment") + "\n\n";
        }

        internal static void AssertNoChatCreep(object obj, string path = "$")
        {
            if (obj is IDictionary dict) {
                foreach (DictionaryEntry entry in dict) {
                    string k = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "";
                    string kl = k.Trim().ToLowerInvariant();
                    if (ForbiddenChatUiKeys.Contains(kl)) {
                        throw new TelemetryErrorException(
                            "UI_BOUNDARY_CHAT_CREEP",
                            "Forbidden chat/Studio field '" + k + "' at " + path + ". Prompting belongs in Arcane Desktop, not Engine /ui.");
                    }
                    AssertNoChatCreep(entry.Value, path + "." + k);
                }
            } else if (obj is IList list) {
                for (int i = 0; i < list.Count; i++)
                    AssertNoChatCreep(list[i], path + "[" + i + "]");
            }
        }

        internal static List<string> CheckNoExternalCdn(string text)
        {
            var violations = new List<string>();
            if (string.IsNullOrEmpty(text)) return violations;
            for (int i = 0; i < ExternalCdnPatterns.Length; i++) {
                Match m = ExternalCdnPatterns[i].Match(text);
                if (m.Success)
                    violations.Add("Matched forbidden CDN/import pattern: " + m.Value);
            }
            foreach (Match m in UrlRe.Matches(text)) {
                string u = m.Value.Replace('\\', '/');
                Uri uri;
                if (!Uri.TryCreate(u, UriKind.Absolute, out uri)) {
                    violations.Add("Malformed URL: " + u);
                    continue;
                }
                string host = (uri.Host ?? "").Trim();
                if (uri.HostNameType == UriHostNameType.IPv6 && !host.StartsWith("[", StringComparison.Ordinal))
                    host = "[" + host + "]";
                if (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) || !LoopbackHostRe.IsMatch(host))
                    violations.Add("Non-loopback external URL forbidden in offline /ui: " + u);
            }
            return violations;
        }

        static Dictionary<string, object> ParseJsonObject(string rawData)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024, RecursionLimit = 64 };
            object parsed;
            try {
                parsed = ser.DeserializeObject(rawData);
            } catch (Exception ex) {
                throw new TelemetryErrorException("SSE_INVALID_JSON", "Non-JSON SSE data payload: " + ex.Message);
            }
            var dict = parsed as Dictionary<string, object>;
            if (dict == null)
                throw new TelemetryErrorException("SSE_INVALID_PAYLOAD", "SSE data JSON must be an object");
            return dict;
        }

        internal static U2ParsedSseStream ParseSseStream(string rawText)
        {
            string text = (rawText ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            string[] blocks = text.Split(new[] { "\n\n" }, StringSplitOptions.None);
            var stream = new U2ParsedSseStream();

            for (int b = 0; b < blocks.Length; b++) {
                string block = blocks[b];
                if (block.Length == 0) continue;
                string eventType = "message";
                string eventId = null;
                var dataLines = new List<string>();
                string[] lines = block.Split('\n');
                for (int i = 0; i < lines.Length; i++) {
                    string line = lines[i];
                    if (line.Length == 0) continue;
                    if (line.StartsWith(":", StringComparison.Ordinal)) {
                        stream.CommentLines.Add(line.Substring(1).TrimStart());
                        continue;
                    }
                    string field;
                    string val;
                    int colon = line.IndexOf(':');
                    if (colon >= 0) {
                        field = line.Substring(0, colon);
                        val = line.Substring(colon + 1);
                        if (val.StartsWith(" ", StringComparison.Ordinal)) val = val.Substring(1);
                    } else {
                        field = line;
                        val = "";
                    }
                    if (field == "event") eventType = val;
                    else if (field == "id") eventId = val;
                    else if (field == "data") dataLines.Add(val);
                }
                if (dataLines.Count == 0) continue;
                string rawData = string.Join("\n", dataLines);
                if (rawData == "[DONE]") {
                    stream.DoneMarkerSeen = true;
                    continue;
                }
                Dictionary<string, object> obj = ParseJsonObject(rawData);
                AssertNoChatCreep(obj, "$");

                var entry = new U2ParsedSseEvent { Event = eventType, Id = eventId, Data = obj };
                object schemaObj;
                object typeObj;
                if (obj.TryGetValue("schema", out schemaObj) &&
                    obj.TryGetValue("type", out typeObj) &&
                    Equals(schemaObj, SseProgressSchema) &&
                    Equals(typeObj, "progress")) {
                    stream.ProgressEvents.Add(entry);
                } else {
                    stream.OtherDataEvents.Add(entry);
                    object ppRaw;
                    if (obj.TryGetValue("prompt_progress", out ppRaw) && ppRaw is IDictionary<string, object> ppDict) {
                        PromptProgressEvent ppEv;
                        string ppErr;
                        if (!PromptProgressSseParser.TryParseProgressMap(ppDict, out ppEv, out ppErr))
                            throw new TelemetryErrorException("SSE_INVALID_PROMPT_PROGRESS", ppErr);
                        stream.PromptProgressEvents.Add(ppEv);
                    }
                }
            }
            return stream;
        }

        internal static U2ProgressStreamReport ValidateProgressStream(
            string rawText,
            double minHz = 1.0,
            double? totalDurationS = null,
            double jitterToleranceS = 0.05)
        {
            if (!W9Compat.IsFinite(minHz) || minHz <= 0.0)
                throw new TelemetryErrorException("INVALID_MIN_HZ", "min_hz must be positive");
            if (!W9Compat.IsFinite(jitterToleranceS) || jitterToleranceS < 0.0)
                throw new TelemetryErrorException("INVALID_JITTER_TOLERANCE", "jitter_tolerance_s must be a non-negative finite number");
            if (totalDurationS.HasValue && (!W9Compat.IsFinite(totalDurationS.Value) || totalDurationS.Value < 0.0))
                throw new TelemetryErrorException("INVALID_TOTAL_DURATION", "total_duration_s must be a non-negative finite number");

            U2ParsedSseStream parsed = ParseSseStream(rawText);
            if (parsed.ProgressEvents.Count == 0) {
                if (parsed.CommentLines.Count > 0) {
                    throw new TelemetryErrorException(
                        "SSE_COMMENT_ONLY_KEEPALIVE",
                        "Stream contained " + parsed.CommentLines.Count + " comment line(s) (e.g. ': ping') and 0 real JSON progress events.");
                }
                throw new TelemetryErrorException("SSE_NO_PROGRESS_EVENTS", "Stream contained 0 real JSON progress events.");
            }

            double maxGapS = (1.0 / minHz) + Math.Max(0.0, jitterToleranceS);
            long? prevSeq = null;
            long? prevElapsedMs = null;
            long? prevTsMs = null;
            long maxObservedGapMs = 0;

            for (int i = 0; i < parsed.ProgressEvents.Count; i++) {
                Dictionary<string, object> data = parsed.ProgressEvents[i].Data;
                var missing = RequiredProgressKeys.Where(k => !data.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToArray();
                if (missing.Length > 0)
                    throw new TelemetryErrorException("SSE_MISSING_FIELDS", "Progress event missing required keys: " + string.Join(", ", missing));
                if (!(data["return_progress"] is bool rp) || !rp)
                    throw new TelemetryErrorException("SSE_RETURN_PROGRESS_FALSE", "return_progress must be boolean true");
                string phase = data["phase"] as string;
                if (phase == null || !ValidPhases.Contains(phase))
                    throw new TelemetryErrorException("SSE_INVALID_PHASE", "Invalid phase: " + Convert.ToString(data["phase"], CultureInfo.InvariantCulture));
                string qm = data["quality_mode"] as string;
                if (qm == null || !ValidQualityPills.Contains(qm))
                    throw new TelemetryErrorException("SSE_INVALID_QUALITY", "Invalid quality_mode: " + Convert.ToString(data["quality_mode"], CultureInfo.InvariantCulture));

                long seqVal, tsMs, elapsedMs;
                if (!W9Compat.TryParseRealInt64(data["seq"], out seqVal) || seqVal < 1)
                    throw new TelemetryErrorException("SSE_INVALID_SEQ", "seq must be a positive integer");
                if (!W9Compat.TryParseRealInt64(data["timestamp_ms"], out tsMs) || tsMs < 0)
                    throw new TelemetryErrorException("SSE_INVALID_TIMESTAMP", "timestamp_ms must be a non-negative integer");
                if (!W9Compat.TryParseRealInt64(data["elapsed_ms"], out elapsedMs) || elapsedMs < 0)
                    throw new TelemetryErrorException("SSE_INVALID_ELAPSED", "elapsed_ms must be a non-negative integer");

                if (prevSeq.HasValue && seqVal <= prevSeq.Value)
                    throw new TelemetryErrorException("SSE_NON_MONOTONIC_SEQ", "seq " + seqVal + " did not advance past " + prevSeq.Value);
                if (prevTsMs.HasValue && tsMs < prevTsMs.Value)
                    throw new TelemetryErrorException("SSE_NON_MONOTONIC_TS", "timestamp_ms regressed from " + prevTsMs.Value + " to " + tsMs);
                if (prevElapsedMs.HasValue) {
                    if (elapsedMs < prevElapsedMs.Value)
                        throw new TelemetryErrorException("SSE_NON_MONOTONIC_ELAPSED", "elapsed_ms regressed");
                    long gapMs = elapsedMs - prevElapsedMs.Value;
                    if (gapMs > maxObservedGapMs) maxObservedGapMs = gapMs;
                    if ((gapMs / 1000.0) > maxGapS) {
                        throw new TelemetryErrorException(
                            "SSE_GAP_TOO_LARGE",
                            "Real JSON progress gap " + gapMs + " ms exceeded max " + (long)W9Compat.RoundHalfToEven(maxGapS * 1000.0, 0) + " ms for " + minHz + " Hz");
                    }
                }
                prevSeq = seqVal;
                prevTsMs = tsMs;
                prevElapsedMs = elapsedMs;
            }

            long firstElapsed;
            long lastElapsed;
            W9Compat.TryParseRealInt64(parsed.ProgressEvents[0].Data["elapsed_ms"], out firstElapsed);
            W9Compat.TryParseRealInt64(parsed.ProgressEvents[parsed.ProgressEvents.Count - 1].Data["elapsed_ms"], out lastElapsed);
            double observedSpanS = Math.Max(0.0, (lastElapsed - firstElapsed) / 1000.0);
            double spanS = totalDurationS.HasValue ? totalDurationS.Value : observedSpanS;
            int eventCount = parsed.ProgressEvents.Count;
            double effectiveHz;
            if (spanS > 0.0) {
                double rawMinRequired = spanS * minHz;
                double minRequiredD = (!W9Compat.IsFinite(rawMinRequired) || rawMinRequired > int.MaxValue)
                    ? double.MaxValue
                    : Math.Max(1.0, Math.Floor(rawMinRequired));
                if (eventCount < minRequiredD) {
                    string reqLabel = minRequiredD >= int.MaxValue
                        ? "> " + int.MaxValue.ToString(CultureInfo.InvariantCulture)
                        : ((long)minRequiredD).ToString(CultureInfo.InvariantCulture);
                    throw new TelemetryErrorException(
                        "SSE_RATE_TOO_LOW",
                        "Only " + eventCount + " real JSON progress event(s) in " + spanS.ToString("F2", CultureInfo.InvariantCulture) + "s (need >= " + reqLabel + " for " + minHz + " Hz)");
                }
                effectiveHz = W9Compat.RoundHalfToEven(eventCount / spanS, 2);
            } else {
                effectiveHz = eventCount;
            }

            return new U2ProgressStreamReport {
                Ok = true,
                EventCount = eventCount,
                PromptProgressCount = parsed.PromptProgressEvents.Count,
                CommentLinesIgnored = parsed.CommentLines.Count,
                SpanS = W9Compat.RoundHalfToEven(spanS, 3),
                MaxGapMs = maxObservedGapMs,
                EffectiveHz = effectiveHz,
                DoneMarkerSeen = parsed.DoneMarkerSeen
            };
        }

        internal static Dictionary<string, object> BuildOversightSnapshot(U2OversightSnapshotRequest request)
        {
            var req = request ?? new U2OversightSnapshotRequest();
            string qPill = string.IsNullOrEmpty(req.QualityPill) ? NaSentinel : req.QualityPill;
            string kvStr = !string.IsNullOrWhiteSpace(req.KvDtype) ? req.KvDtype.ToLowerInvariant() : NaSentinel;
            string samp = string.IsNullOrEmpty(req.Sampling) ? NaSentinel : req.Sampling;

            object tokVal = req.TokS.HasValue ? MetricOrNa(req.TokS.Value, 0.0, null, 2) : NaSentinel;
            double tokNum;
            object wordsApprox = W9Compat.TryParseRealDouble(tokVal, out tokNum)
                ? (object)W9Compat.RoundHalfToEven(tokNum * ApproxWordsPerToken, 1)
                : NaSentinel;

            object ctxFull;
            if (req.ContextUsedTokens.HasValue && req.ContextMaxTokens.HasValue && req.ContextMaxTokens.Value > 0) {
                double pct = ((double)req.ContextUsedTokens.Value / req.ContextMaxTokens.Value) * 100.0;
                ctxFull = W9Compat.RoundHalfToEven(Math.Min(100.0, Math.Max(0.0, pct)), 1);
            } else {
                ctxFull = NaSentinel;
            }

            object fdVal;
            string fStatus;
            if (!req.FaultDelta.HasValue) {
                fdVal = NaSentinel;
                fStatus = NaSentinel;
            } else {
                if (req.FaultDelta.Value < 0)
                    throw new TelemetryErrorException("INVALID_FAULT_DELTA", "fault_delta must be a non-negative integer or null");
                fdVal = req.FaultDelta.Value;
                fStatus = req.FaultDelta.Value == 0 ? "OK" : "FAULT";
            }

            var gpuRows = new List<object>();
            var gpus = req.Gpus ?? Array.Empty<U2OversightGpuInput>();
            for (int i = 0; i < gpus.Length; i++) {
                U2OversightGpuInput g = gpus[i] ?? new U2OversightGpuInput { Index = i };
                gpuRows.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["index"] = g.Index,
                    ["name"] = string.IsNullOrEmpty(g.Name) ? NaSentinel : g.Name,
                    ["vendor"] = string.IsNullOrEmpty(g.Vendor) ? NaSentinel : g.Vendor,
                    ["arch"] = string.IsNullOrEmpty(g.Arch) ? NaSentinel : g.Arch,
                    ["is_display"] = g.IsDisplay.HasValue ? (object)g.IsDisplay.Value : NaSentinel,
                    ["vram_used_mib"] = g.VramUsedMiB.HasValue ? MetricOrNa(g.VramUsedMiB.Value, 0.0, null, 2) : NaSentinel,
                    ["vram_total_mib"] = g.VramTotalMiB.HasValue ? MetricOrNa(g.VramTotalMiB.Value, 0.0, null, 2) : NaSentinel,
                    ["util_pct"] = g.UtilPct.HasValue ? MetricOrNa(g.UtilPct.Value, 0.0, 100.0, 2) : NaSentinel,
                    ["temp_c"] = g.TempC.HasValue ? MetricOrNa(g.TempC.Value, -40.0, 150.0, 2) : NaSentinel,
                    ["power_w"] = g.PowerW.HasValue ? MetricOrNa(g.PowerW.Value, 0.0, 2000.0, 2) : NaSentinel
                });
            }

            var snapshot = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = OversightSchema,
                ["console_role"] = ConsoleRole,
                ["zero_cdn"] = true,
                ["timestamp_ms"] = req.TimestampMs ?? W9Compat.UnixTimeMillisecondsNow(),
                ["active_model"] = string.IsNullOrEmpty(req.ActiveModel) ? NaSentinel : req.ActiveModel,
                ["lora"] = string.IsNullOrEmpty(req.Lora) ? null : req.Lora,
                ["mmproj"] = string.IsNullOrEmpty(req.Mmproj) ? null : req.Mmproj,
                ["quality_pill"] = qPill,
                ["kv_dtype"] = kvStr,
                ["sampling"] = samp,
                ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tok_s"] = tokVal,
                    ["words_per_sec_approx"] = wordsApprox,
                    ["ttft_ms"] = req.TtftMs.HasValue ? MetricOrNa(req.TtftMs.Value, 0.0, null, 2) : NaSentinel,
                    ["kv_hit_pct"] = req.KvHitPct.HasValue ? MetricOrNa(req.KvHitPct.Value, 0.0, 100.0, 2) : NaSentinel,
                    ["context_fullness_pct"] = ctxFull,
                    ["context_used_tokens"] = req.ContextUsedTokens.HasValue ? MetricOrNa(req.ContextUsedTokens.Value, 0.0, null, 2) : NaSentinel,
                    ["context_max_tokens"] = req.ContextMaxTokens.HasValue ? MetricOrNa(req.ContextMaxTokens.Value, 1.0, null, 2) : NaSentinel,
                    ["active_slots"] = req.ActiveSlots.HasValue ? MetricOrNa(req.ActiveSlots.Value, 0.0, null, 2) : NaSentinel,
                    ["max_slots"] = req.MaxSlots.HasValue ? MetricOrNa(req.MaxSlots.Value, 1.0, null, 2) : NaSentinel
                },
                ["fault_delta"] = fdVal,
                ["fault_status"] = fStatus,
                ["gpus"] = gpuRows,
                ["commit"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["committed_mib"] = req.CommitMiB.HasValue ? MetricOrNa(req.CommitMiB.Value, 0.0, null, 2) : NaSentinel,
                    ["predicted_commit_mib"] = req.PredictedCommitMiB.HasValue ? MetricOrNa(req.PredictedCommitMiB.Value, 0.0, null, 2) : NaSentinel,
                    ["commit_limit_mib"] = req.CommitLimitMiB.HasValue ? MetricOrNa(req.CommitLimitMiB.Value, 0.0, null, 2) : NaSentinel
                },
                ["p2p"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["enabled"] = req.P2pEnabled,
                    ["paused"] = req.P2pPaused,
                    ["pause_reason"] = req.P2pPauseReason,
                    ["peer_count"] = Math.Max(0, req.P2pPeerCount),
                    ["active_jobs"] = Math.Max(0, req.P2pActiveJobs)
                },
                ["smoke_test_drawer"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["enabled"] = req.SmokeDrawerEnabled,
                    ["collapsed_by_default"] = req.SmokeDrawerCollapsed,
                    ["max_tokens"] = req.SmokeDrawerMaxTokens
                }
            };

            var redacted = (Dictionary<string, object>)RedactSecrets(snapshot);
            redacted["plain_english"] = FormatOversightPlainEnglish(redacted).ToPublicJsonObject();
            ValidateOversightSnapshot(redacted);
            return redacted;
        }

        internal static U2OversightPlainEnglishView FormatOversightPlainEnglish(U2OversightSnapshotRequest request)
        {
            return FormatOversightPlainEnglish(BuildOversightSnapshot(request));
        }

        internal static U2OversightPlainEnglishView FormatOversightPlainEnglish(IDictionary<string, object> snapshot)
        {
            var view = new U2OversightPlainEnglishView();
            if (snapshot == null) {
                view.Cards = BuildOversightCardMap(view);
                return view;
            }

            var tp = snapshot.ContainsKey("throughput") ? snapshot["throughput"] as IDictionary<string, object> : null;
            var commit = snapshot.ContainsKey("commit") ? snapshot["commit"] as IDictionary<string, object> : null;
            var p2p = snapshot.ContainsKey("p2p") ? snapshot["p2p"] as IDictionary<string, object> : null;
            var gpus = snapshot.ContainsKey("gpus") ? snapshot["gpus"] as IList : null;

            // 1. Active chats / slots
            double activeSlots;
            double maxSlots;
            bool hasActive = TryReadOversightNum(tp, "active_slots", out activeSlots);
            bool hasMax = TryReadOversightNum(tp, "max_slots", out maxSlots) && maxSlots >= 1.0;
            if (hasActive && hasMax) {
                long act = (long)Math.Round(activeSlots);
                long mx = (long)Math.Round(maxSlots);
                view.SlotsLabel = act == 0
                    ? "No chats active (" + mx.ToString(CultureInfo.InvariantCulture) + " available)"
                    : act.ToString(CultureInfo.InvariantCulture) + " of " + mx.ToString(CultureInfo.InvariantCulture) + " chats active";
            } else if (hasActive) {
                long act = (long)Math.Round(activeSlots);
                view.SlotsLabel = act == 0
                    ? "No chats active"
                    : act == 1 ? "1 chat active" : act.ToString(CultureInfo.InvariantCulture) + " chats active";
            } else {
                view.SlotsLabel = "Active chats: Not measured";
            }

            // 2. Memory fullness (context fullness first, else first GPU VRAM%)
            double memPct = 0.0;
            bool hasMemPct = TryReadOversightNum(tp, "context_fullness_pct", out memPct);
            if (!hasMemPct && gpus != null) {
                for (int i = 0; i < gpus.Count; i++) {
                    var gd = gpus[i] as IDictionary<string, object>;
                    double used;
                    double total;
                    if (TryReadOversightNum(gd, "vram_used_mib", out used) &&
                        TryReadOversightNum(gd, "vram_total_mib", out total) &&
                        total > 0.0) {
                        memPct = Math.Min(100.0, Math.Max(0.0, W9Compat.RoundHalfToEven((used / total) * 100.0, 1)));
                        hasMemPct = true;
                        break;
                    }
                }
            }
            bool memTight = false;
            if (hasMemPct) {
                string pctStr = memPct.ToString("0.#", CultureInfo.InvariantCulture);
                if (memPct >= 95.0) {
                    view.MemoryLabel = "Memory " + pctStr + "% used (nearly full)";
                    memTight = true;
                } else if (memPct >= 85.0) {
                    view.MemoryLabel = "Memory " + pctStr + "% used (getting full)";
                    memTight = true;
                } else {
                    view.MemoryLabel = "Memory " + pctStr + "% used";
                }
            } else {
                view.MemoryLabel = "Memory: Not measured";
            }

            // 3. KV reuse hit rate
            double kvHitPct;
            if (TryReadOversightNum(tp, "kv_hit_pct", out kvHitPct)) {
                view.MemoryReuseLabel = "Memory reuse: " + kvHitPct.ToString("0.#", CultureInfo.InvariantCulture) + "% cached";
            } else {
                view.MemoryReuseLabel = "Memory reuse: Not measured";
            }

            // 4. Speed in friendly words/sec
            double tokS;
            double wordsS;
            bool hasTok = TryReadOversightNum(tp, "tok_s", out tokS);
            bool hasWords = TryReadOversightNum(tp, "words_per_sec_approx", out wordsS);
            if (hasTok) {
                if (!hasWords)
                    wordsS = W9Compat.RoundHalfToEven(tokS * ApproxWordsPerToken, 1);
                if (tokS <= 0.0) {
                    view.SpeedLabel = "Speed: Idle";
                    view.SpeedDetail = "";
                } else {
                    string pace = tokS < 10.0 ? "relaxed"
                        : tokS < 25.0 ? "smooth"
                        : tokS < 50.0 ? "brisk"
                        : "fast";
                    view.SpeedLabel = "Speed: " + wordsS.ToString("0.0", CultureInfo.InvariantCulture) + " words/sec (" + pace + ")";
                    view.SpeedDetail = "~" + tokS.ToString("0.0", CultureInfo.InvariantCulture) + " tokens/sec";
                }
            } else if (hasWords) {
                if (wordsS <= 0.0) {
                    view.SpeedLabel = "Speed: Idle";
                } else {
                    string pace = wordsS < 7.5 ? "relaxed"
                        : wordsS < 18.75 ? "smooth"
                        : wordsS < 37.5 ? "brisk"
                        : "fast";
                    view.SpeedLabel = "Speed: " + wordsS.ToString("0.0", CultureInfo.InvariantCulture) + " words/sec (" + pace + ")";
                }
            } else {
                view.SpeedLabel = "Speed: Not measured";
            }

            // 5. Hardware health (calm age 10-80 wording)
            object fdObj = snapshot.ContainsKey("fault_delta") ? snapshot["fault_delta"] : NaSentinel;
            long fdInt;
            bool hasFault = false;
            bool healthMeasured = false;
            if (W9Compat.TryParseRealInt64(fdObj, out fdInt) && fdInt >= 0) {
                healthMeasured = true;
                if (fdInt == 0) {
                    view.HealthLabel = "Hardware health: All clear";
                } else {
                    hasFault = true;
                    view.HealthLabel = "Hardware health: Needs attention (" +
                        fdInt.ToString(CultureInfo.InvariantCulture) + " correctable notice(s), non-fatal)";
                }
            } else {
                view.HealthLabel = "Hardware health: Not checked yet";
            }

            // 6. PC memory commit headroom
            double committedMib;
            double predictedMib;
            double limitMib;
            bool hasCommitted = TryReadOversightNum(commit, "committed_mib", out committedMib);
            bool hasPredicted = TryReadOversightNum(commit, "predicted_commit_mib", out predictedMib);
            bool hasLimit = TryReadOversightNum(commit, "commit_limit_mib", out limitMib) && limitMib > 0.0;
            bool pcMemTight = false;
            if (hasLimit && (hasCommitted || hasPredicted)) {
                double activeMib = hasPredicted && predictedMib > committedMib ? predictedMib : committedMib;
                double pct = W9Compat.RoundHalfToEven(Math.Max(0.0, (activeMib / limitMib) * 100.0), 0);
                if (activeMib > limitMib || pct >= 95.0) {
                    view.PcMemoryLabel = "PC memory: Very tight for big AI models -- close heavy apps or pick a smaller model";
                    pcMemTight = true;
                } else if (pct >= 80.0) {
                    view.PcMemoryLabel = "PC memory: Getting tight (" + pct.ToString("0", CultureInfo.InvariantCulture) + "% used) -- close extra tabs if slow";
                    pcMemTight = true;
                } else {
                    view.PcMemoryLabel = "PC memory: Plenty of room (" + pct.ToString("0", CultureInfo.InvariantCulture) + "% used)";
                }
            } else {
                view.PcMemoryLabel = "PC memory: Not measured";
            }

            // 7. Device sharing (P2P)
            bool p2pEnabled = p2p != null && p2p.ContainsKey("enabled") && Equals(p2p["enabled"], true);
            bool p2pPaused = p2p != null && p2p.ContainsKey("paused") && Equals(p2p["paused"], true);
            long peerCount = 0;
            long activeJobs = 0;
            if (p2p != null) {
                object pcObj;
                if (p2p.TryGetValue("peer_count", out pcObj)) W9Compat.TryParseRealInt64(pcObj, out peerCount);
                object ajObj;
                if (p2p.TryGetValue("active_jobs", out ajObj)) W9Compat.TryParseRealInt64(ajObj, out activeJobs);
            }
            if (!p2pEnabled) {
                view.SharingLabel = "Device sharing: Off";
            } else if (p2pPaused) {
                string reason = p2p.ContainsKey("pause_reason") ? RedactSecretsInText(p2p["pause_reason"] as string) : null;
                view.SharingLabel = string.IsNullOrWhiteSpace(reason)
                    ? "Device sharing: Paused"
                    : "Device sharing: Paused (" + reason.Trim() + ")";
            } else {
                view.SharingLabel = "Device sharing: Active (" +
                    Math.Max(0L, peerCount).ToString(CultureInfo.InvariantCulture) + " connected, " +
                    Math.Max(0L, activeJobs).ToString(CultureInfo.InvariantCulture) + " busy)";
            }

            // 8. Overall calm badge
            if (hasFault) {
                view.OverallBadge = "Action Recommended (non-fatal)";
            } else if (pcMemTight || memTight) {
                view.OverallBadge = "Good (memory getting tight)";
            } else if (healthMeasured || hasMemPct || hasTok || hasActive) {
                view.OverallBadge = "All clear";
            } else {
                view.OverallBadge = "Checking...";
            }

            view.Cards = BuildOversightCardMap(view);
            return view;
        }

        static Dictionary<string, string> BuildOversightCardMap(U2OversightPlainEnglishView view)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal) {
                ["overall"] = view.OverallBadge ?? "",
                ["slots"] = view.SlotsLabel ?? "",
                ["memory"] = view.MemoryLabel ?? "",
                ["memory_reuse"] = view.MemoryReuseLabel ?? "",
                ["speed"] = view.SpeedLabel ?? "",
                ["health"] = view.HealthLabel ?? "",
                ["pc_memory"] = view.PcMemoryLabel ?? "",
                ["sharing"] = view.SharingLabel ?? ""
            };
        }

        static bool TryReadOversightNum(IDictionary<string, object> dict, string key, out double result)
        {
            result = 0.0;
            if (dict == null || !dict.ContainsKey(key)) return false;
            object val = dict[key];
            if (val == null || Equals(val, NaSentinel)) return false;
            return W9Compat.TryParseRealDouble(val, out result);
        }

        internal static void ValidateOversightSnapshot(IDictionary<string, object> doc)
        {
            if (doc == null)
                throw new TelemetryErrorException("INVALID_SNAPSHOT", "Snapshot must be a JSON object");
            AssertNoChatCreep(doc, "$");

            var missing = RequiredSnapshotKeys.Where(k => !doc.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0)
                throw new TelemetryErrorException("SNAPSHOT_MISSING_FIELDS", "Missing required fields: " + string.Join(", ", missing));
            if (!Equals(doc["schema_version"], OversightSchema))
                throw new TelemetryErrorException("INVALID_SCHEMA_VERSION", "Expected " + OversightSchema);
            if (!Equals(doc["console_role"], ConsoleRole))
                throw new TelemetryErrorException("INVALID_CONSOLE_ROLE", "Engine /ui role must be '" + ConsoleRole + "'");
            if (!(doc["zero_cdn"] is bool zc) || !zc)
                throw new TelemetryErrorException("CDN_NOT_DISABLED", "zero_cdn must be true for offline Engine /ui");

            string qPill = doc["quality_pill"] as string;
            if (qPill == null || !ValidQualityPills.Contains(qPill))
                throw new TelemetryErrorException("INVALID_QUALITY_PILL", "Invalid quality_pill: " + Convert.ToString(doc["quality_pill"], CultureInfo.InvariantCulture));
            string kv = (Convert.ToString(doc["kv_dtype"], CultureInfo.InvariantCulture) ?? "").ToLowerInvariant();
            if (qPill == "Lossless" && LossyKvDtypes.Contains(kv))
                throw new TelemetryErrorException("QUALITY_MODE_MISMATCH", "Cannot label quality_pill='Lossless' with lossy kv_dtype='" + kv + "'");
            string samp = doc["sampling"] as string;
            if (samp == null || !ValidSampling.Contains(samp))
                throw new TelemetryErrorException("INVALID_SAMPLING", "Invalid sampling tag: " + Convert.ToString(doc["sampling"], CultureInfo.InvariantCulture));

            object fd = doc["fault_delta"];
            string fs = doc["fault_status"] as string;
            if (fs == null || !ValidFaultStatus.Contains(fs))
                throw new TelemetryErrorException("INVALID_FAULT_STATUS", "Invalid fault_status: " + Convert.ToString(doc["fault_status"], CultureInfo.InvariantCulture));
            long fdInt;
            if (Equals(fd, NaSentinel)) {
                if (fs != NaSentinel)
                    throw new TelemetryErrorException("FAULT_MISMATCH", "Unmeasured fault_delta='N/A' requires fault_status='N/A'");
            } else if (W9Compat.TryParseRealInt64(fd, out fdInt) && fdInt == 0) {
                if (fs != "OK")
                    throw new TelemetryErrorException("FAULT_MISMATCH", "fault_delta=0 requires fault_status='OK'");
            } else if (W9Compat.TryParseRealInt64(fd, out fdInt) && fdInt > 0) {
                if (fs != "FAULT")
                    throw new TelemetryErrorException("FAULT_MISMATCH", "fault_delta>0 requires fault_status='FAULT'");
            } else {
                throw new TelemetryErrorException("INVALID_FAULT_DELTA", "fault_delta must be non-negative int or 'N/A'");
            }

            var drawer = doc["smoke_test_drawer"] as IDictionary<string, object>;
            if (drawer == null)
                throw new TelemetryErrorException("INVALID_DRAWER", "smoke_test_drawer must be an object");
            object colObj;
            if (!drawer.TryGetValue("collapsed_by_default", out colObj) || !(colObj is bool col) || !col)
                throw new TelemetryErrorException("UI_BOUNDARY_DRAWER_OPEN", "smoke_test_drawer must remain collapsed_by_default=true inside Engine /ui");
            object mtObj;
            long maxTok;
            if (!drawer.TryGetValue("max_tokens", out mtObj) || !W9Compat.TryParseRealInt64(mtObj, out maxTok) || maxTok < 1 || maxTok > 256)
                throw new TelemetryErrorException("UI_BOUNDARY_DRAWER_SCOPE", "smoke_test_drawer.max_tokens must be in 1..256");

            var tp = doc["throughput"] as IDictionary<string, object>;
            if (tp == null)
                throw new TelemetryErrorException("INVALID_THROUGHPUT", "throughput must be an object");
            string[] tpKeys = { "tok_s", "ttft_ms", "kv_hit_pct", "context_fullness_pct", "words_per_sec_approx" };
            for (int i = 0; i < tpKeys.Length; i++) {
                object val;
                tp.TryGetValue(tpKeys[i], out val);
                if (!Equals(val, NaSentinel)) {
                    double dv;
                    if (!W9Compat.TryParseRealDouble(val, out dv) || dv < 0.0)
                        throw new TelemetryErrorException("INVALID_THROUGHPUT_FIELD", tpKeys[i] + " must be non-negative number or 'N/A'");
                }
            }
            string[] pctKeys = { "kv_hit_pct", "context_fullness_pct" };
            for (int i = 0; i < pctKeys.Length; i++) {
                object val;
                tp.TryGetValue(pctKeys[i], out val);
                if (!Equals(val, NaSentinel)) {
                    double dv;
                    W9Compat.TryParseRealDouble(val, out dv);
                    if (dv > 100.0)
                        throw new TelemetryErrorException("INVALID_PCT", pctKeys[i] + " cannot exceed 100.0");
                }
            }
            if (!(doc["gpus"] is IList))
                throw new TelemetryErrorException("INVALID_GPUS", "gpus must be a list");
        }
    }

    // =========================================================================
    // U5 -- Fit-Card Badges, Exact Integer Win11 Commit, Headless GPU Picker & Safe Trash
    // =========================================================================

    internal sealed class U5FitCardRequest
    {
        internal string Model { get; set; } = "test-model";
        internal string Quant { get; set; } = "Q4_K_M";
        internal string GpuSummary { get; set; } = "Arc Test GPU";
        internal long UsableVramMiB { get; set; }
        internal long RamTotalMiB { get; set; }
        internal string OsName { get; set; } = "windows";
        internal string HardwareSource { get; set; } = "unit_test";
        internal long WeightsDenseMiB { get; set; }
        internal long WeightsExpertsMiB { get; set; }
        internal long PleVramMiB { get; set; }
        internal long PleHostMappedMiB { get; set; }
        internal long KvAtCtxMiB { get; set; } = 1024;
        internal long DrafterMiB { get; set; }
        internal long MmprojMiB { get; set; }
        internal bool Vision { get; set; }
        internal long ScratchAndSliceMiB { get; set; } = 400;
        internal long VmmReservedVaMiB { get; set; }
        internal long HpcBudgetMiB { get; set; }
        internal long? Win11PagefileStepMiB { get; set; }
        internal bool Win11PagefileAutoGrow { get; set; } = true;
        internal long P2pPoolAvailableVramMiB { get; set; }
        internal long DiskRequiredMiB { get; set; }
        internal long DiskFreeMiB { get; set; } = 100000;
        internal int CtxRequested { get; set; } = 32768;
        internal int CtxCappedMin { get; set; } = 8192;
        internal long? KvAtCappedCtxMiB { get; set; }
        internal int Slots { get; set; } = 1;
        internal string Kv { get; set; } = "fp16";
        internal string QualityMode { get; set; } = "lossless";
        internal string Drafter { get; set; } = "none";
        internal bool RingMode { get; set; } = true;
        internal bool Xcpu { get; set; }
        internal double? EstimatedTokS { get; set; }
        internal double? EstimatedPrefill4kTokS { get; set; }
        internal string EstimateSource { get; set; } = "heuristic";
        internal string EstimateConfidence { get; set; } = "medium";
        internal string Sampling { get; set; } = "T>0";
        internal string Provenance { get; set; }
    }

    internal sealed class U5FitCardBundle
    {
        internal Dictionary<string, object> FitV1 { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal Dictionary<string, object> UiCard { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class U5GpuCandidate
    {
        internal int Index { get; set; }
        internal string Name { get; set; } = "";
        internal string Vendor { get; set; } = "unknown";
        internal string Arch { get; set; } = "unknown";
        internal long VramTotalMiB { get; set; }
        internal long VramFreeMiB { get; set; }
        internal bool IsDisplay { get; set; }
        internal bool IsIntegrated { get; set; }
        internal double BwGbps { get; set; }
        internal bool Healthy { get; set; } = true;
    }

    internal sealed class U5GpuPickResult
    {
        internal int Index { get; set; }
        internal string Name { get; set; } = "";
        internal string Vendor { get; set; } = "";
        internal string Arch { get; set; } = "";
        internal bool IsDisplay { get; set; }
        internal bool IsIntegrated { get; set; }
        internal long VramTotalMiB { get; set; }
        internal long VramFreeMiB { get; set; }
        internal long UsableVramMiB { get; set; }
        internal long CompositorReserveMiB { get; set; }
        internal string Reason { get; set; } = "";
        internal string Warning { get; set; }
    }

    internal sealed class U5StorageActionResult
    {
        internal string Action { get; set; } = "";
        internal bool DryRun { get; set; }
        internal bool Executed { get; set; }
        internal string EntryId { get; set; }
        internal string Source { get; set; }
        internal string Destination { get; set; }
        internal int FileCount { get; set; }
        internal long Bytes { get; set; }
    }

    internal sealed class U5StorageItem
    {
        internal string Name { get; set; } = "";
        internal string Path { get; set; } = "";
        internal string Root { get; set; } = "";
        internal string Kind { get; set; } = "";
        internal int FileCount { get; set; }
        internal long Bytes { get; set; }
        internal bool IsPartial { get; set; }
    }

    internal sealed class U5StorageInventory
    {
        internal string[] Roots { get; set; } = Array.Empty<string>();
        internal int ItemCount { get; set; }
        internal long TotalBytes { get; set; }
        internal long TrashBytes { get; set; }
        internal string[] SkippedSymlinks { get; set; } = Array.Empty<string>();
        internal U5StorageItem[] Items { get; set; } = Array.Empty<U5StorageItem>();
    }

    internal static class U5FitAndStorage
    {
        internal const string FitSchemaVersion = "arcane.fit.v1";
        internal const string TrashDirName = ".arcane_trash";
        internal const double ApproxWordsPerToken = 0.75;
        internal const int FileAttributeReparsePoint = 0x0400;

        internal static readonly Dictionary<string, Tuple<string, string>> FitTierBadge =
            new Dictionary<string, Tuple<string, string>>(StringComparer.Ordinal) {
                ["full_vram"] = Tuple.Create("green", "Fits in GPU Memory"),
                ["full_vram_ctx_capped"] = Tuple.Create("amber", "Fits w/ Context Cap"),
                ["p2p_pool"] = Tuple.Create("cyan", "Fits via P2P Pool"),
                ["ram_stream"] = Tuple.Create("orange", "Runs w/ RAM Offload"),
                ["nvme_3tier"] = Tuple.Create("orange", "Runs w/ SSD + RAM Offload"),
                ["no_fit"] = Tuple.Create("red", "Too Large / No Fit")
            };

        internal static readonly HashSet<string> ValidKvModes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "q8_0", "k8v4", "int4", "loomkv_pool"
        };
        internal static readonly HashSet<string> ValidQualityModes = new HashSet<string>(StringComparer.Ordinal) {
            "lossless", "balanced", "speed"
        };
        internal static readonly HashSet<string> ValidDrafters = new HashSet<string>(StringComparer.Ordinal) {
            "none", "mtp", "dflash2", "dspark", "loop_draft"
        };
        internal static readonly HashSet<string> ValidOs = new HashSet<string>(StringComparer.Ordinal) {
            "linux", "windows"
        };
        internal static readonly HashSet<string> ValidSeverities = new HashSet<string>(StringComparer.Ordinal) {
            "info", "warn", "critical"
        };

        internal static readonly HashSet<string> WinReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
            "COM\u00b9", "COM\u00b2", "COM\u00b3",
            "LPT\u00b9", "LPT\u00b2", "LPT\u00b3"
        };

        static readonly HashSet<string> FitTopKeys = new HashSet<string>(StringComparer.Ordinal) {
            "schema_version", "model", "quant", "fit_tier", "badge", "badge_label",
            "win11_pagefile_warning", "hardware", "memory_mib", "recommended_preset",
            "speed_estimate", "warnings"
        };
        static readonly HashSet<string> FitHwReq = new HashSet<string>(StringComparer.Ordinal) {
            "gpu_summary", "ram_total_mib", "os", "hardware_source"
        };
        static readonly HashSet<string> FitHwOpt = new HashSet<string>(StringComparer.Ordinal) {
            "win11_pagefile_step_mib"
        };
        static readonly HashSet<string> FitMemReq = new HashSet<string>(StringComparer.Ordinal) {
            "usable_vram_mib", "weights_dense_mib", "weights_experts_mib", "ple_vram_mib",
            "kv_at_ctx_mib", "drafter_mib", "mmproj_mib", "scratch_and_slice_mib",
            "total_vram_mib", "headroom_vram_mib", "offloaded_ram_mib", "host_pin_budget_mib",
            "wddm_predicted_commit_mib", "disk_required_mib", "disk_free_mib"
        };
        static readonly HashSet<string> FitMemOpt = new HashSet<string>(StringComparer.Ordinal) {
            "vmm_reserved_va_mib", "hpc_budget_mib"
        };

        static readonly Regex UrlSchemeRe = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]*://", RegexOptions.Compiled);
        static readonly Regex DrivePrefixRe = new Regex(@"^[A-Za-z]:", RegexOptions.Compiled);
        internal static readonly Regex TrashIdRe = new Regex(@"^[0-9]{10,16}_[0-9a-f]{8}_[A-Za-z0-9._\-]{1,80}$", RegexOptions.Compiled);

        static long RequireNonNeg(long val, string name)
        {
            if (val < 0)
                throw new FitStorageErrorException("INVALID_INT", name + " must be a non-negative integer");
            return val;
        }

        // Exact Win11 WDDM commit: ceil(1.011 * (vram + vmm_reserved_va) + hpc_budget + 1000)
        // Integer arithmetic eliminates IEEE-754 ceil drift (e.g. 1000 -> 2011, 10770+2048 -> 13959).
        internal static long PredictWin11CommitMiB(long vramMiB, long vmmReservedVaMiB = 0, long hpcBudgetMiB = 0)
        {
            long vram = RequireNonNeg(vramMiB, "vram_mib");
            long vmm = RequireNonNeg(vmmReservedVaMiB, "vmm_reserved_va_mib");
            long hpc = RequireNonNeg(hpcBudgetMiB, "hpc_budget_mib");
            long sum = checked(vram + vmm);
            long scaledCeil = checked(1011L * sum + 999L) / 1000L;
            return checked(scaledCeil + hpc + 1000L);
        }

        internal static Dictionary<string, object> TokensPerSecToWordsSec(double? tokS, double wordsPerToken = ApproxWordsPerToken)
        {
            if (!tokS.HasValue) return null;
            double v = tokS.Value;
            if (!W9Compat.IsFinite(v) || v < 0.0)
                throw new FitStorageErrorException("INVALID_SPEED", "tok_s must be a non-negative finite number");
            double wordsS = W9Compat.RoundHalfToEven(v * wordsPerToken, 1);
            string feel;
            if (wordsS >= 40.0) feel = "faster than you can read (about a full paragraph every 2 seconds)";
            else if (wordsS >= 15.0) feel = "comfortable brisk reading speed";
            else if (wordsS >= 5.0) feel = "steady typing pace";
            else feel = "slow (noticeable wait between sentences)";

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["tok_s"] = W9Compat.RoundHalfToEven(v, 2),
                ["approx_words_per_sec"] = wordsS,
                ["approx_factor"] = wordsPerToken,
                ["is_approx"] = true,
                ["display_label"] = "~" + wordsS.ToString("F1", CultureInfo.InvariantCulture) + " words/sec (approx, " +
                    v.ToString("F1", CultureInfo.InvariantCulture) + " tok/s x ~" +
                    wordsPerToken.ToString("F2", CultureInfo.InvariantCulture) + ")",
                ["reading_feel"] = feel
            };
        }

        internal static long HostPinBudgetMiB(long ramTotalMiB)
        {
            if (ramTotalMiB <= 16384L) return Math.Min(3072L, ramTotalMiB / 4L);
            if (ramTotalMiB <= 24576L) return 4096L;
            return Math.Min(8192L, ramTotalMiB / 4L);
        }

        static Dictionary<string, object> ComputeStackedBar(Tuple<string, long>[] segments, long capacity)
        {
            long total = 0;
            for (int i = 0; i < segments.Length; i++) total += Math.Max(0L, segments[i].Item2);
            long denom = Math.Max(1L, Math.Max(capacity, total));
            var outSegs = new List<object>(segments.Length);
            for (int i = 0; i < segments.Length; i++) {
                long clamped = Math.Max(0L, segments[i].Item2);
                outSegs.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["key"] = segments[i].Item1,
                    ["mib"] = clamped,
                    ["pct_of_bar"] = W9Compat.RoundHalfToEven(((double)clamped / denom) * 100.0, 2)
                });
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["capacity_mib"] = capacity,
                ["used_mib"] = total,
                ["overflow_mib"] = Math.Max(0L, total - capacity),
                ["segments"] = outSegs
            };
        }

        internal static U5FitCardBundle BuildFitCard(U5FitCardRequest req)
        {
            if (req == null) throw new FitStorageErrorException("INVALID_REQUEST", "FitCardRequest must not be null");
            if (!ValidOs.Contains(req.OsName ?? ""))
                throw new FitStorageErrorException("INVALID_OS", "os_name must be 'linux' or 'windows'");
            if (!ValidKvModes.Contains(req.Kv ?? ""))
                throw new FitStorageErrorException("INVALID_KV", "Invalid kv mode: " + req.Kv);
            if (!ValidQualityModes.Contains(req.QualityMode ?? ""))
                throw new FitStorageErrorException("INVALID_QUALITY_MODE", "Invalid quality_mode: " + req.QualityMode);
            if (!ValidDrafters.Contains(req.Drafter ?? ""))
                throw new FitStorageErrorException("INVALID_DRAFTER", "Invalid drafter: " + req.Drafter);
            if (req.EstimateSource != "measured" && req.EstimateSource != "heuristic")
                throw new FitStorageErrorException("INVALID_ESTIMATE_SOURCE", "estimate_source must be 'measured' or 'heuristic'");
            if (req.Sampling != "T>0" && req.Sampling != "T=0")
                throw new FitStorageErrorException("INVALID_SAMPLING", "sampling must be 'T>0' or 'T=0'");

            long usableVram = RequireNonNeg(req.UsableVramMiB, "usable_vram_mib");
            long ramTotal = RequireNonNeg(req.RamTotalMiB, "ram_total_mib");
            long wDense = RequireNonNeg(req.WeightsDenseMiB, "weights_dense_mib");
            long wExp = RequireNonNeg(req.WeightsExpertsMiB, "weights_experts_mib");
            long pleVram = RequireNonNeg(req.PleVramMiB, "ple_vram_mib");
            long pleHost = RequireNonNeg(req.PleHostMappedMiB, "ple_host_mapped_mib");
            long kvMiB = RequireNonNeg(req.KvAtCtxMiB, "kv_at_ctx_mib");
            long draftMiB = RequireNonNeg(req.DrafterMiB, "drafter_mib");
            long rawMmproj = RequireNonNeg(req.MmprojMiB, "mmproj_mib");
            long effMmproj = req.Vision ? rawMmproj : 0L;
            long scratch = RequireNonNeg(req.ScratchAndSliceMiB, "scratch_and_slice_mib");
            long vmmVa = RequireNonNeg(req.VmmReservedVaMiB, "vmm_reserved_va_mib");
            long hpc = RequireNonNeg(req.HpcBudgetMiB, "hpc_budget_mib");
            long p2pVram = RequireNonNeg(req.P2pPoolAvailableVramMiB, "p2p_pool_available_vram_mib");
            long diskReq = RequireNonNeg(req.DiskRequiredMiB, "disk_required_mib");
            long diskFree = RequireNonNeg(req.DiskFreeMiB, "disk_free_mib");

            var warnings = new List<object>();
            string model = req.Model ?? "";
            string quant = req.Quant ?? "";
            string modelLc = model.ToLowerInvariant();
            string quantLc = quant.ToLowerInvariant();

            if (!req.Vision && rawMmproj > 0) {
                warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["code"] = "LAZY_MMPROJ_SAVINGS",
                    ["severity"] = "info",
                    ["message"] = "Vision disabled; lazy mmproj saves " + rawMmproj + " MiB VRAM in text-only mode.",
                    ["model_scope"] = model,
                    ["doc_ref"] = "BACKLOG_2027.md#K4"
                });
            }

            string effQuality = req.QualityMode;
            if (modelLc.Contains("qwen3.5-9b") && req.Kv == "q8_0" && req.QualityMode == "lossless") {
                effQuality = "balanced";
                warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["code"] = "QWEN35_9B_BALANCED_MODE_WARNING",
                    ["severity"] = "warn",
                    ["message"] = "Qwen3.5-9B with --kv q8_0 auto-promotes quality_mode from lossless to balanced; pass --kv fp16 for bit-exact Lossless KV.",
                    ["model_scope"] = model,
                    ["doc_ref"] = "spec_b70_doctor_and_never_oom.md#0.4"
                });
            }
            if (modelLc.Contains("qwen3.8-27b") &&
                (quantLc == "q4_0" || quantLc == "q4_k_m" || quantLc == "q4_k_s" || quantLc == "iq4_xs")) {
                warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["code"] = "QWEN38_GDN_MIXED_PREC_REQUIRED",
                    ["severity"] = "warn",
                    ["message"] = "Keep GDN/attention layers protected at FP8/Q8_0/F16 to avoid long-CoT drift.",
                    ["model_scope"] = model,
                    ["doc_ref"] = "BACKLOG_2027.md#M1"
                });
            }

            long totalVramReq = checked(wDense + wExp + pleVram + kvMiB + draftMiB + effMmproj + scratch);
            long cappedKvMiB = req.KvAtCappedCtxMiB.HasValue ? RequireNonNeg(req.KvAtCappedCtxMiB.Value, "kv_at_capped_ctx_mib") : Math.Max(256L, kvMiB / 4L);
            long totalVramCapped = checked(wDense + wExp + pleVram + cappedKvMiB + draftMiB + effMmproj + scratch);
            long denseFloorVram = checked(wDense + pleVram + cappedKvMiB + scratch);

            long hostPinBudget = HostPinBudgetMiB(ramTotal);
            bool diskOk = diskReq <= diskFree;
            long offloadedRam = pleHost;
            int effCtx = req.CtxRequested;
            long effKvMiB = kvMiB;
            string fitTier = "no_fit";

            if (!diskOk || denseFloorVram > checked(usableVram + p2pVram)) {
                fitTier = "no_fit";
                offloadedRam = Math.Max(0L, totalVramReq - usableVram) + pleHost;
                warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["code"] = "INSUFFICIENT_DISK_AND_VRAM",
                    ["severity"] = "critical",
                    ["message"] = "Requires " + diskReq + " MiB disk (" + diskFree + " MiB free) and " + denseFloorVram + " MiB dense VRAM (" + usableVram + " MiB usable).",
                    ["model_scope"] = model,
                    ["doc_ref"] = null
                });
            } else if (totalVramReq <= usableVram) {
                fitTier = "full_vram";
            } else if (totalVramCapped <= usableVram) {
                fitTier = "full_vram_ctx_capped";
                effCtx = Math.Max(256, Math.Min(req.CtxRequested, req.CtxCappedMin));
                effKvMiB = cappedKvMiB;
            } else if (p2pVram > 0 && totalVramReq <= checked(usableVram + p2pVram)) {
                fitTier = "p2p_pool";
            } else if (wExp > 0 && denseFloorVram <= usableVram) {
                long needOffload = Math.Max(0L, totalVramCapped - usableVram);
                offloadedRam = needOffload + pleHost;
                long ramBudgetForOffload = Math.Max(0L, ramTotal - 4096L);
                if (offloadedRam <= ramBudgetForOffload) {
                    fitTier = "ram_stream";
                    effCtx = Math.Max(256, Math.Min(req.CtxRequested, req.CtxCappedMin));
                    effKvMiB = cappedKvMiB;
                } else if (diskOk) {
                    fitTier = "nvme_3tier";
                    effCtx = Math.Max(256, Math.Min(req.CtxRequested, req.CtxCappedMin));
                    effKvMiB = cappedKvMiB;
                } else {
                    fitTier = "no_fit";
                }
            } else {
                fitTier = "no_fit";
                offloadedRam = Math.Max(0L, totalVramReq - usableVram) + pleHost;
                warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["code"] = "INSUFFICIENT_DISK_AND_VRAM",
                    ["severity"] = "critical",
                    ["message"] = "Model requires " + totalVramCapped + " MiB VRAM (minimum ctx), exceeding usable " + usableVram + " MiB.",
                    ["model_scope"] = model,
                    ["doc_ref"] = null
                });
            }

            long residentVram = Math.Min(fitTier != "full_vram_ctx_capped" ? totalVramReq : totalVramCapped, usableVram);
            long usedForCommit;
            long headroom;
            if (fitTier == "full_vram" || fitTier == "full_vram_ctx_capped") {
                usedForCommit = wDense + wExp + pleVram + effKvMiB + draftMiB + effMmproj + scratch;
                headroom = Math.Max(0L, usableVram - usedForCommit);
            } else if (fitTier == "no_fit") {
                usedForCommit = totalVramReq;
                headroom = 0L;
            } else {
                usedForCommit = residentVram;
                headroom = Math.Max(0L, usableVram - residentVram);
            }

            long? wddmCommit = null;
            bool win11PfWarn = false;
            if (req.OsName == "windows" && fitTier != "no_fit") {
                wddmCommit = PredictWin11CommitMiB(usedForCommit, vmmVa, hpc);
                long step = req.Win11PagefileStepMiB ?? 0L;
                if (wddmCommit.Value + step > ramTotal) {
                    win11PfWarn = true;
                    string modeNote = req.Win11PagefileAutoGrow
                        ? "Windows pagefile can auto-grow (expect disk churn, not hard OOM)."
                        : "Fixed pagefile may fail allocation; increase pagefile or reduce ctx.";
                    warnings.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["code"] = "WIN11_PAGEFILE_WARNING",
                        ["severity"] = "warn",
                        ["message"] = "Predicted WDDM commit (" + wddmCommit.Value + " MiB) + step (" + step + " MiB) exceeds RAM (" + ramTotal + " MiB). " + modeNote,
                        ["model_scope"] = null,
                        ["doc_ref"] = "spec_b70_doctor_and_never_oom.md#2.2"
                    });
                }
            }

            Tuple<string, string> badgeInfo = FitTierBadge[fitTier];
            string badge = badgeInfo.Item1;
            string badgeLabel = badgeInfo.Item2;

            Dictionary<string, object> recPreset = null;
            Dictionary<string, object> speedEst = null;
            double tokSVal = 0.0;
            if (fitTier != "no_fit") {
                recPreset = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["quant"] = quant,
                    ["ctx"] = effCtx,
                    ["slots"] = Math.Max(1, req.Slots),
                    ["kv"] = req.Kv,
                    ["quality_mode"] = effQuality,
                    ["vision"] = req.Vision,
                    ["drafter"] = req.Drafter,
                    ["ring_mode"] = req.RingMode ? 1 : 0,
                    ["xcpu"] = req.Xcpu ? 1 : 0,
                    ["recommended_max_slots"] = Math.Max(1, req.Slots)
                };
                tokSVal = (req.EstimatedTokS.HasValue && req.EstimatedTokS.Value > 0.0 && W9Compat.IsFinite(req.EstimatedTokS.Value))
                    ? req.EstimatedTokS.Value
                    : 25.0;
                speedEst = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["estimate_source"] = req.EstimateSource,
                    ["confidence"] = req.EstimateConfidence,
                    ["sampling"] = req.Sampling,
                    ["mode"] = effQuality,
                    ["decode_tok_s"] = W9Compat.RoundHalfToEven(tokSVal, 2),
                    ["decode_agg_tok_s"] = null,
                    ["decode_range"] = new List<object> {
                        W9Compat.RoundHalfToEven(tokSVal * 0.78, 2),
                        W9Compat.RoundHalfToEven(tokSVal * 1.18, 2)
                    },
                    ["prefill_4k_tok_s"] = req.EstimatedPrefill4kTokS.HasValue
                        ? (object)W9Compat.RoundHalfToEven(req.EstimatedPrefill4kTokS.Value, 1)
                        : null,
                    ["provenance"] = !string.IsNullOrEmpty(req.Provenance)
                        ? req.Provenance
                        : "Roofline heuristic (tier=" + fitTier + ", kv=" + req.Kv + ", mode=" + effQuality + ")"
                };
            }

            var hw = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["gpu_summary"] = req.GpuSummary ?? "",
                ["ram_total_mib"] = ramTotal,
                ["os"] = req.OsName,
                ["hardware_source"] = req.HardwareSource ?? ""
            };
            if (req.Win11PagefileStepMiB.HasValue)
                hw["win11_pagefile_step_mib"] = req.Win11PagefileStepMiB.Value;

            long totalVramSum = wDense + wExp + pleVram + effKvMiB + draftMiB + effMmproj + scratch;
            var mem = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["usable_vram_mib"] = usableVram,
                ["weights_dense_mib"] = wDense,
                ["weights_experts_mib"] = wExp,
                ["ple_vram_mib"] = pleVram,
                ["kv_at_ctx_mib"] = effKvMiB,
                ["drafter_mib"] = draftMiB,
                ["mmproj_mib"] = effMmproj,
                ["scratch_and_slice_mib"] = scratch,
                ["total_vram_mib"] = totalVramSum,
                ["headroom_vram_mib"] = headroom,
                ["offloaded_ram_mib"] = offloadedRam,
                ["host_pin_budget_mib"] = hostPinBudget,
                ["wddm_predicted_commit_mib"] = wddmCommit.HasValue ? (object)wddmCommit.Value : null,
                ["disk_required_mib"] = diskReq,
                ["disk_free_mib"] = diskFree,
                ["vmm_reserved_va_mib"] = req.OsName == "windows" ? (object)vmmVa : null,
                ["hpc_budget_mib"] = req.OsName == "windows" ? (object)hpc : null
            };

            var fitV1 = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = FitSchemaVersion,
                ["model"] = model,
                ["quant"] = quant,
                ["fit_tier"] = fitTier,
                ["badge"] = badge,
                ["badge_label"] = badgeLabel,
                ["win11_pagefile_warning"] = win11PfWarn,
                ["hardware"] = hw,
                ["memory_mib"] = mem,
                ["recommended_preset"] = recPreset,
                ["speed_estimate"] = speedEst,
                ["warnings"] = warnings
            };

            ValidateFitV1(fitV1);

            var vramBar = ComputeStackedBar(new[] {
                Tuple.Create("weights_dense", wDense),
                Tuple.Create("weights_experts", wExp),
                Tuple.Create("ple_vram", pleVram),
                Tuple.Create("kv_at_ctx", effKvMiB),
                Tuple.Create("drafter", draftMiB),
                Tuple.Create("mmproj", effMmproj),
                Tuple.Create("scratch_and_slice", scratch),
                Tuple.Create("headroom", headroom)
            }, usableVram);

            var ramBar = ComputeStackedBar(new[] {
                Tuple.Create("offloaded_model_and_ple", offloadedRam),
                Tuple.Create("host_pin_budget", hostPinBudget)
            }, ramTotal);

            Dictionary<string, object> commitBar = wddmCommit.HasValue
                ? ComputeStackedBar(new[] {
                    Tuple.Create("wddm_predicted_commit", wddmCommit.Value),
                    Tuple.Create("win11_pagefile_step", req.Win11PagefileStepMiB ?? 0L)
                }, ramTotal)
                : null;

            Dictionary<string, object> humanSpeed = speedEst != null
                ? TokensPerSecToWordsSec(Convert.ToDouble(speedEst["decode_tok_s"], CultureInfo.InvariantCulture))
                : null;
            if (humanSpeed != null && speedEst != null) {
                humanSpeed["estimate_source"] = speedEst["estimate_source"];
                humanSpeed["sampling"] = speedEst["sampling"];
            }

            var uiCard = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["model"] = model,
                ["quant"] = quant,
                ["badge"] = badge,
                ["badge_label"] = badgeLabel,
                ["fit_tier"] = fitTier,
                ["ple_host_mapped_mib"] = pleHost,
                ["vram_bar"] = vramBar,
                ["ram_bar"] = ramBar,
                ["win11_commit_bar"] = commitBar,
                ["human_speed"] = humanSpeed != null ? (object)humanSpeed : "N/A",
                ["warnings_count"] = warnings.Count
            };

            return new U5FitCardBundle { FitV1 = fitV1, UiCard = uiCard };
        }

        internal static void ValidateFitV1(IDictionary<string, object> doc)
        {
            if (doc == null) throw new FitStorageErrorException("FIT_KEYS", "fit_v1 doc is null");
            if (doc.Count != FitTopKeys.Count || !FitTopKeys.All(k => doc.ContainsKey(k)))
                throw new FitStorageErrorException("FIT_KEYS", "Invalid top-level keys in arcane.fit.v1");
            if (!Equals(doc["schema_version"], FitSchemaVersion))
                throw new FitStorageErrorException("FIT_SCHEMA", "Expected " + FitSchemaVersion);
            string tier = doc["fit_tier"] as string;
            if (tier == null || !FitTierBadge.ContainsKey(tier))
                throw new FitStorageErrorException("FIT_TIER", "Invalid fit_tier: " + Convert.ToString(doc["fit_tier"], CultureInfo.InvariantCulture));
            string expectedBadge = FitTierBadge[tier].Item1;
            if (!Equals(doc["badge"], expectedBadge))
                throw new FitStorageErrorException("FIT_BADGE_MISMATCH", "Tier '" + tier + "' requires badge '" + expectedBadge + "'");
            if (tier == "no_fit" && doc["speed_estimate"] != null)
                throw new FitStorageErrorException("FIT_NO_FIT_SPEED", "no_fit must have speed_estimate=null");
            if (!(doc["win11_pagefile_warning"] is bool))
                throw new FitStorageErrorException("FIT_PF_WARN", "win11_pagefile_warning must be boolean");

            var hw = doc["hardware"] as IDictionary<string, object>;
            if (hw == null || !FitHwReq.All(k => hw.ContainsKey(k)) || hw.Keys.Any(k => !FitHwReq.Contains(k) && !FitHwOpt.Contains(k)))
                throw new FitStorageErrorException("FIT_HW_KEYS", "Invalid hardware keys");
            if (!ValidOs.Contains(Convert.ToString(hw["os"], CultureInfo.InvariantCulture)))
                throw new FitStorageErrorException("FIT_HW_OS", "Invalid os");
            long hwRam;
            if (!W9Compat.TryParseRealInt64(hw["ram_total_mib"], out hwRam) || hwRam < 0)
                throw new FitStorageErrorException("INVALID_INT", "hardware.ram_total_mib must be non-negative int");

            var mem = doc["memory_mib"] as IDictionary<string, object>;
            if (mem == null || !FitMemReq.All(k => mem.ContainsKey(k)) || mem.Keys.Any(k => !FitMemReq.Contains(k) && !FitMemOpt.Contains(k)))
                throw new FitStorageErrorException("FIT_MEM_KEYS", "Invalid memory_mib keys");
            foreach (string k in FitMemReq) {
                if (k == "wddm_predicted_commit_mib") continue;
                long v;
                if (!W9Compat.TryParseRealInt64(mem[k], out v) || v < 0)
                    throw new FitStorageErrorException("INVALID_INT", "memory_mib." + k + " must be non-negative int");
            }
            string[] optMemNums = { "wddm_predicted_commit_mib", "vmm_reserved_va_mib", "hpc_budget_mib" };
            for (int i = 0; i < optMemNums.Length; i++) {
                object raw;
                if (mem.TryGetValue(optMemNums[i], out raw) && raw != null) {
                    long v;
                    if (!W9Compat.TryParseRealInt64(raw, out v) || v < 0)
                        throw new FitStorageErrorException("INVALID_INT", "memory_mib." + optMemNums[i] + " must be non-negative int");
                }
            }

            var warnList = doc["warnings"] as IList;
            if (warnList == null) throw new FitStorageErrorException("FIT_WARNING", "warnings must be a list");
            for (int i = 0; i < warnList.Count; i++) {
                var w = warnList[i] as IDictionary<string, object>;
                if (w == null) throw new FitStorageErrorException("FIT_WARNING", "Malformed warning entry");
                object sev, code, msg;
                if (!w.TryGetValue("severity", out sev) || !ValidSeverities.Contains(Convert.ToString(sev, CultureInfo.InvariantCulture)) ||
                    !w.TryGetValue("code", out code) || string.IsNullOrEmpty(Convert.ToString(code, CultureInfo.InvariantCulture)) ||
                    !w.TryGetValue("message", out msg) || string.IsNullOrEmpty(Convert.ToString(msg, CultureInfo.InvariantCulture)))
                    throw new FitStorageErrorException("FIT_WARNING", "Malformed warning entry");
            }
        }

        internal static U5GpuPickResult PickPreferredGpu(
            IEnumerable<U5GpuCandidate> gpus,
            long minVramFreeMiB = 0,
            bool allowDisplayFallback = true)
        {
            if (gpus == null) return null;
            var eligible = gpus
                .Where(g => g != null && g.Healthy && g.VramFreeMiB >= minVramFreeMiB)
                .ToList();
            if (!allowDisplayFallback)
                eligible = eligible.Where(g => !g.IsDisplay).ToList();
            if (eligible.Count == 0) return null;

            eligible.Sort((a, b) => {
                int c = (a.IsDisplay ? 1 : 0).CompareTo(b.IsDisplay ? 1 : 0);
                if (c != 0) return c;
                c = (a.IsIntegrated ? 1 : 0).CompareTo(b.IsIntegrated ? 1 : 0);
                if (c != 0) return c;
                c = b.VramFreeMiB.CompareTo(a.VramFreeMiB);
                if (c != 0) return c;
                c = b.BwGbps.CompareTo(a.BwGbps);
                if (c != 0) return c;
                return a.Index.CompareTo(b.Index);
            });

            U5GpuCandidate chosen = eligible[0];
            long reserve = chosen.IsDisplay ? 1024L : 512L;
            long usable = Math.Max(0L, chosen.VramFreeMiB - reserve);
            string reason = chosen.IsDisplay ? "display_gpu_fallback" : "headless_preferred";
            string warning = chosen.IsDisplay
                ? "Only display-attached GPU " + chosen.Name + " is eligible; reserving " + reserve + " MiB for desktop compositor."
                : null;

            return new U5GpuPickResult {
                Index = chosen.Index,
                Name = chosen.Name,
                Vendor = chosen.Vendor,
                Arch = chosen.Arch,
                IsDisplay = chosen.IsDisplay,
                IsIntegrated = chosen.IsIntegrated,
                VramTotalMiB = chosen.VramTotalMiB,
                VramFreeMiB = chosen.VramFreeMiB,
                UsableVramMiB = usable,
                CompositorReserveMiB = reserve,
                Reason = reason,
                Warning = warning
            };
        }

        internal static string ValidatePathSyntax(string rawPath)
        {
            if (string.IsNullOrEmpty(rawPath))
                throw new FitStorageErrorException("INVALID_PATH", "Path must be a non-empty string");
            for (int i = 0; i < rawPath.Length; i++) {
                if (rawPath[i] < 32)
                    throw new FitStorageErrorException("INVALID_PATH_CTRL", "Path contains NUL or control characters");
            }
            if (UrlSchemeRe.IsMatch(rawPath.Trim()))
                throw new FitStorageErrorException("INVALID_PATH_URL", "URLs are not valid filesystem paths");
            if (rawPath.StartsWith("\\\\", StringComparison.Ordinal) || rawPath.StartsWith("//", StringComparison.Ordinal))
                throw new FitStorageErrorException("INVALID_PATH_UNC", "UNC/network paths are rejected");

            string norm = rawPath.Replace('\\', '/');
            string rest = norm;
            if (DrivePrefixRe.IsMatch(norm)) {
                if (norm.Length < 3 || norm[2] != '/')
                    throw new FitStorageErrorException("INVALID_PATH_DRIVE_REL", "Drive-relative Windows path rejected");
                rest = norm.Substring(3);
            }
            if (rest.IndexOf(':') >= 0)
                throw new FitStorageErrorException("INVALID_PATH_ADS", "Colon / NTFS alternate data stream rejected");

            string[] parts = rest.Split('/');
            for (int i = 0; i < parts.Length; i++) {
                string part = parts[i];
                if (part.Length == 0) continue;
                if (part == ".." || part == ".")
                    throw new FitStorageErrorException("PATH_TRAVERSAL", "Path traversal component '" + part + "' rejected");
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal))
                    throw new FitStorageErrorException("NTFS_TRAILING_DOT_SPACE", "NTFS trailing dot/space rejected: '" + part + "'");
                int dot = part.IndexOf('.');
                string stem = (dot >= 0 ? part.Substring(0, dot) : part).ToUpperInvariant();
                if (WinReservedNames.Contains(stem))
                    throw new FitStorageErrorException("NTFS_RESERVED_NAME", "NTFS reserved device name rejected: '" + part + "'");
            }
            return norm;
        }

        internal static bool IsReparseOrSymlink(string path)
        {
            try {
                if (!File.Exists(path) && !Directory.Exists(path)) return false;
                FileAttributes attrs = File.GetAttributes(path);
                return (attrs & FileAttributes.ReparsePoint) != 0 || ((int)attrs & FileAttributeReparsePoint) != 0;
            } catch {
                return false;
            }
        }

        internal static bool IsStrictlyWithin(string baseDir, string targetPath)
        {
            string normBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normTarget = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(normBase, normTarget, StringComparison.OrdinalIgnoreCase)) return false;
            string prefix = normBase + Path.DirectorySeparatorChar;
            return normTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool PathEquals(string a, string b)
        {
            string na = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string nb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        static bool IsFilesystemRoot(string fullPath)
        {
            string root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root)) return false;
            return string.Equals(
                fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsUnsafeRootPath(string fullPath)
        {
            if (IsFilesystemRoot(fullPath)) return true;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home) && PathEquals(fullPath, home)) return true;
            return false;
        }
    }

    internal sealed class U5SafeStorageManager
    {
        readonly Func<string, bool> isReparseCheck;
        internal string[] AllowedRoots { get; }

        internal U5SafeStorageManager(IEnumerable<string> allowedRoots, Func<string, bool> isReparseOverride = null)
        {
            if (allowedRoots == null)
                throw new FitStorageErrorException("NO_MODEL_ROOTS", "At least one allowed model root must be configured");
            isReparseCheck = isReparseOverride ?? U5FitAndStorage.IsReparseOrSymlink;

            var resolved = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in allowedRoots) {
                U5FitAndStorage.ValidatePathSyntax(raw);
                string absRoot = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (isReparseCheck(absRoot))
                    throw new FitStorageErrorException("SYMLINK_ROOT", "Model root cannot be a symlink/junction: " + raw);
                if (!Directory.Exists(absRoot))
                    throw new FitStorageErrorException("MISSING_ROOT", "Model root does not exist or is not a directory: " + raw);
                if (U5FitAndStorage.IsUnsafeRootPath(absRoot))
                    throw new FitStorageErrorException("UNSAFE_ROOT", "Refusing filesystem root or home directory as model root: " + raw);
                if (seen.Add(absRoot))
                    resolved.Add(absRoot);
            }
            if (resolved.Count == 0)
                throw new FitStorageErrorException("NO_MODEL_ROOTS", "At least one allowed model root must be configured");
            AllowedRoots = resolved.ToArray();
        }

        void FindContainingRoot(string candidateRaw, bool allowTrashEntry, out string matchedRoot, out string absPath)
        {
            U5FitAndStorage.ValidatePathSyntax(candidateRaw);
            absPath = Path.GetFullPath(candidateRaw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            matchedRoot = null;
            for (int i = 0; i < AllowedRoots.Length; i++) {
                string root = AllowedRoots[i];
                if (U5FitAndStorage.PathEquals(absPath, root))
                    throw new FitStorageErrorException("REFUSE_ROOT_DELETE", "Refusing to modify or delete a configured model root");
                if (U5FitAndStorage.IsStrictlyWithin(root, absPath)) {
                    matchedRoot = root;
                    break;
                }
            }
            if (matchedRoot == null)
                throw new FitStorageErrorException("OUTSIDE_MODEL_ROOTS", "Path is outside configured model roots: " + candidateRaw);

            string rel = absPath.Substring(matchedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string[] relParts = rel.Replace('\\', '/').Split('/');
            if (!allowTrashEntry && relParts.Length > 0 && string.Equals(relParts[0], U5FitAndStorage.TrashDirName, StringComparison.OrdinalIgnoreCase))
                throw new FitStorageErrorException("PROTECTED_TRASH_DIR", "Use restore_from_trash for " + U5FitAndStorage.TrashDirName);

            string cur = matchedRoot;
            for (int i = 0; i < relParts.Length; i++) {
                if (relParts[i].Length == 0) continue;
                cur = Path.Combine(cur, relParts[i]);
                if (isReparseCheck(cur))
                    throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/junction component: " + cur);
            }
            if (!File.Exists(absPath) && !Directory.Exists(absPath))
                throw new FitStorageErrorException("NOT_FOUND", "Target does not exist: " + candidateRaw);
        }

        void WalkMeasureAndCheck(string target, out int fileCount, out long totalBytes)
        {
            if (isReparseCheck(target))
                throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/junction target: " + target);
            if (File.Exists(target)) {
                fileCount = 1;
                totalBytes = new FileInfo(target).Length;
                return;
            }
            if (!Directory.Exists(target))
                throw new FitStorageErrorException("INVALID_TARGET_TYPE", "Unsupported file type: " + target);

            fileCount = 0;
            totalBytes = 0;
            var stack = new Stack<string>();
            stack.Push(target);
            while (stack.Count > 0) {
                string dir = stack.Pop();
                foreach (string subDir in Directory.EnumerateDirectories(dir)) {
                    if (isReparseCheck(subDir))
                        throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/junction subdir: " + subDir);
                    stack.Push(subDir);
                }
                foreach (string file in Directory.EnumerateFiles(dir)) {
                    if (isReparseCheck(file))
                        throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/reparse file: " + file);
                    fileCount++;
                    totalBytes += new FileInfo(file).Length;
                }
            }
        }

        internal U5StorageInventory ScanStorage()
        {
            var items = new List<U5StorageItem>();
            var skipped = new List<string>();
            long totalBytes = 0;
            long trashBytes = 0;

            for (int r = 0; r < AllowedRoots.Length; r++) {
                string root = AllowedRoots[r];
                if (isReparseCheck(root)) {
                    skipped.Add(root);
                    continue;
                }
                var entries = Directory.EnumerateFileSystemEntries(root)
                    .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                    .ToList();
                for (int i = 0; i < entries.Count; i++) {
                    string entryPath = entries[i];
                    string name = Path.GetFileName(entryPath);
                    if (string.Equals(name, U5FitAndStorage.TrashDirName, StringComparison.OrdinalIgnoreCase)) {
                        if (!isReparseCheck(entryPath) && Directory.Exists(entryPath)) {
                            int tc;
                            long tb;
                            try {
                                WalkMeasureAndCheck(entryPath, out tc, out tb);
                                trashBytes += tb;
                            } catch (FitStorageErrorException) {
                                skipped.Add(entryPath);
                            }
                        }
                        continue;
                    }
                    if (isReparseCheck(entryPath)) {
                        skipped.Add(entryPath);
                        continue;
                    }
                    int fc;
                    long fb;
                    try {
                        WalkMeasureAndCheck(entryPath, out fc, out fb);
                    } catch (FitStorageErrorException) {
                        skipped.Add(entryPath);
                        continue;
                    }
                    totalBytes += fb;
                    string nl = name.ToLowerInvariant();
                    bool isPartial = nl.EndsWith(".part", StringComparison.Ordinal) ||
                        nl.EndsWith(".tmp", StringComparison.Ordinal) ||
                        nl.EndsWith(".download", StringComparison.Ordinal);
                    items.Add(new U5StorageItem {
                        Name = name,
                        Path = entryPath,
                        Root = root,
                        Kind = Directory.Exists(entryPath) ? "dir" : "file",
                        FileCount = fc,
                        Bytes = fb,
                        IsPartial = isPartial
                    });
                }
            }

            return new U5StorageInventory {
                Roots = AllowedRoots.ToArray(),
                ItemCount = items.Count,
                TotalBytes = totalBytes,
                TrashBytes = trashBytes,
                SkippedSymlinks = skipped.ToArray(),
                Items = items.ToArray()
            };
        }

        internal U5StorageActionResult TrashItem(string targetPath, bool dryRun = true)
        {
            string root;
            string absTarget;
            FindContainingRoot(targetPath, false, out root, out absTarget);
            int fileCount;
            long byteCount;
            WalkMeasureAndCheck(absTarget, out fileCount, out byteCount);

            string rawName = Path.GetFileName(absTarget) ?? "item";
            string safeName = Regex.Replace(rawName, @"[^A-Za-z0-9._\-]", "_");
            if (safeName.Length > 80) safeName = safeName.Substring(0, 80);
            if (safeName.Length == 0) safeName = "item";

            string entryId = W9Compat.UnixTimeSecondsNow().ToString(CultureInfo.InvariantCulture) + "_" +
                W9Compat.GenerateRandomBytesHex(4) + "_" + safeName;
            string trashRoot = Path.Combine(root, U5FitAndStorage.TrashDirName);
            string entryDir = Path.Combine(trashRoot, entryId);
            string payloadDest = Path.Combine(entryDir, "payload");

            if (dryRun) {
                return new U5StorageActionResult {
                    Action = "trash",
                    DryRun = true,
                    Executed = false,
                    EntryId = entryId,
                    Source = absTarget,
                    Destination = payloadDest,
                    FileCount = fileCount,
                    Bytes = byteCount
                };
            }

            Directory.CreateDirectory(trashRoot);
            if (isReparseCheck(trashRoot))
                throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlinked trash dir: " + trashRoot);
            Directory.CreateDirectory(entryDir);
            if (Directory.Exists(absTarget))
                Directory.Move(absTarget, payloadDest);
            else
                File.Move(absTarget, payloadDest);

            var meta = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["entry_id"] = entryId,
                ["original_path"] = absTarget,
                ["root"] = root,
                ["file_count"] = fileCount,
                ["bytes"] = byteCount,
                ["trashed_at_ms"] = W9Compat.UnixTimeMillisecondsNow()
            };
            File.WriteAllText(Path.Combine(entryDir, "metadata.json"), W9Compat.DumpsAsciiJson(meta, 2) + "\n", new UTF8Encoding(false));

            return new U5StorageActionResult {
                Action = "trash",
                DryRun = false,
                Executed = true,
                EntryId = entryId,
                Source = absTarget,
                Destination = payloadDest,
                FileCount = fileCount,
                Bytes = byteCount
            };
        }

        internal U5StorageActionResult RestoreFromTrash(string entryId, int rootIndex = 0, bool dryRun = true)
        {
            if (string.IsNullOrEmpty(entryId) || !U5FitAndStorage.TrashIdRe.IsMatch(entryId))
                throw new FitStorageErrorException("INVALID_TRASH_ID", "Malformed trash entry_id: " + entryId);
            if (rootIndex < 0 || rootIndex >= AllowedRoots.Length)
                throw new FitStorageErrorException("INVALID_ROOT_INDEX", "root_index out of range");

            string root = AllowedRoots[rootIndex];
            string entryDir = Path.Combine(root, U5FitAndStorage.TrashDirName, entryId);
            if (isReparseCheck(entryDir) || !Directory.Exists(entryDir))
                throw new FitStorageErrorException("NOT_FOUND", "Trash entry not found: " + entryId);
            string metaPath = Path.Combine(entryDir, "metadata.json");
            string payloadPath = Path.Combine(entryDir, "payload");
            if (isReparseCheck(metaPath) || isReparseCheck(payloadPath))
                throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink inside trash entry");

            var ser = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            var meta = ser.DeserializeObject(File.ReadAllText(metaPath, Encoding.UTF8)) as Dictionary<string, object>;
            if (meta == null || !meta.ContainsKey("original_path"))
                throw new FitStorageErrorException("INVALID_METADATA", "Malformed trash metadata.json");
            string orig = Convert.ToString(meta["original_path"], CultureInfo.InvariantCulture);
            U5FitAndStorage.ValidatePathSyntax(orig);
            if (!U5FitAndStorage.IsStrictlyWithin(root, orig))
                throw new FitStorageErrorException("OUTSIDE_MODEL_ROOTS", "Trash metadata original_path escapes root");
            if (File.Exists(orig) || Directory.Exists(orig))
                throw new FitStorageErrorException("DEST_EXISTS", "Cannot restore; destination already exists: " + orig);

            if (dryRun) {
                return new U5StorageActionResult {
                    Action = "restore",
                    DryRun = true,
                    Executed = false,
                    EntryId = entryId,
                    Destination = orig
                };
            }

            string parent = Path.GetDirectoryName(orig);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (Directory.Exists(payloadPath))
                Directory.Move(payloadPath, orig);
            else
                File.Move(payloadPath, orig);
            File.Delete(metaPath);
            Directory.Delete(entryDir, false);

            return new U5StorageActionResult {
                Action = "restore",
                DryRun = false,
                Executed = true,
                EntryId = entryId,
                Destination = orig
            };
        }

        internal U5StorageActionResult PermanentDelete(string targetPath, bool dryRun = true, bool confirmPermanent = false)
        {
            string root;
            string absTarget;
            FindContainingRoot(targetPath, false, out root, out absTarget);
            int fileCount;
            long byteCount;
            WalkMeasureAndCheck(absTarget, out fileCount, out byteCount);

            if (dryRun) {
                return new U5StorageActionResult {
                    Action = "permanent_delete",
                    DryRun = true,
                    Executed = false,
                    Source = absTarget,
                    FileCount = fileCount,
                    Bytes = byteCount
                };
            }
            if (!confirmPermanent)
                throw new FitStorageErrorException("CONFIRM_REQUIRED", "permanent_delete requires confirm_permanent=true");

            if (File.Exists(absTarget)) {
                if (isReparseCheck(absTarget))
                    throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/reparse file: " + absTarget);
                File.Delete(absTarget);
            } else {
                DeleteDirectoryBottomUp(absTarget);
            }

            return new U5StorageActionResult {
                Action = "permanent_delete",
                DryRun = false,
                Executed = true,
                Source = absTarget,
                FileCount = fileCount,
                Bytes = byteCount
            };
        }

        void DeleteDirectoryBottomUp(string dir)
        {
            if (isReparseCheck(dir))
                throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/junction subdir: " + dir);
            foreach (string file in Directory.EnumerateFiles(dir)) {
                if (isReparseCheck(file))
                    throw new FitStorageErrorException("SYMLINK_REJECTED", "Refusing symlink/reparse file: " + file);
                File.Delete(file);
            }
            foreach (string sub in Directory.EnumerateDirectories(dir))
                DeleteDirectoryBottomUp(sub);
            Directory.Delete(dir, false);
        }
    }

    // =========================================================================
    // U6 -- 6-Digit LAN PIN (?room=&pswd=true ONLY, HMAC 5-Try Lockout) & PauseWhenBusyGovernor
    // =========================================================================

    internal sealed class U6SealedEnvelope
    {
        internal string CiphertextHex { get; set; } = "";
        internal string MacHex { get; set; } = "";
    }

    internal sealed class U6InviteUrlParsed
    {
        internal string Scheme { get; set; } = "";
        internal string Host { get; set; } = "";
        internal int? Port { get; set; }
        internal string Path { get; set; } = "";
        internal string Room { get; set; } = "";
        internal bool Pswd { get; set; }
    }

    internal sealed class U6PairingChallenge
    {
        internal string RoomId { get; set; } = "";
        internal string ChallengeId { get; set; } = "";
        internal string ServerNonce { get; set; } = "";
        internal double ExpiresInS { get; set; }
        internal int AttemptsRemaining { get; set; }
    }

    internal sealed class U6VerifyProofResult
    {
        internal bool Paired { get; set; }
        internal string RoomId { get; set; } = "";
        internal string ClientId { get; set; } = "";
        internal string TrustTier { get; set; } = "tier1_trusted_room";
        internal U6SealedEnvelope SealedRoomSecret { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal int AttemptsRemaining { get; set; }
        internal bool LockedOut { get; set; }
    }

    internal sealed class U6SystemLoadSample
    {
        internal double TimestampS { get; set; }
        internal bool FullscreenAppActive { get; set; }
        internal string FullscreenAppName { get; set; }
        internal double GpuVramUsedPct { get; set; }
        internal double GpuUtilPct { get; set; }
        internal int LocalActiveJobs { get; set; }
        internal double TempC { get; set; } = 45.0;
        internal bool BatteryLow { get; set; }
        internal bool ManualPause { get; set; }
    }

    internal sealed class U6GovernorConfig
    {
        internal double FullscreenEnterHoldS { get; set; } = 1.0;
        internal double BusyEnterHoldS { get; set; } = 2.0;
        internal double GamingResumeHoldS { get; set; } = 15.0;
        internal double IdleResumeHoldS { get; set; } = 15.0;
        internal double VramPausePct { get; set; } = 85.0;
        internal double VramResumePct { get; set; } = 65.0;
        internal double UtilPausePct { get; set; } = 75.0;
        internal double UtilResumePct { get; set; } = 35.0;
        internal double TempPauseC { get; set; } = 88.0;
        internal double TempResumeC { get; set; } = 75.0;
        internal int RetryAfterSec { get; set; } = 15;
    }

    internal sealed class U6GovernorStatus
    {
        internal bool Paused { get; set; }
        internal string PausedReason { get; set; }
        internal string DetailReason { get; set; }
        internal int RetryAfterSec { get; set; }
        internal double IdleHoldElapsedS { get; set; }
    }

    internal static class U6LanPinAndPause
    {
        internal const int RoomSecretBytes = 16;
        internal const int PinDigits = 6;
        internal const double DefaultPinTtlS = 300.0;
        internal const double DefaultChallengeTtlS = 60.0;
        internal const int MaxPairAttempts = 5;
        internal const int MaxReplayCacheSize = 2048;

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly Regex RoomIdRe = new Regex(@"^[A-Za-z0-9_\-]{4,64}$", RegexOptions.Compiled);
        static readonly Regex NonceRe = new Regex(@"^[A-Za-z0-9_\-]{16,128}$", RegexOptions.Compiled);
        static readonly Regex CertFpRe = new Regex(@"^sha256:[0-9a-fA-F]{64}$", RegexOptions.Compiled);
        static readonly Regex RawHexSecretRe = new Regex(@"(?<![0-9a-fA-F])[0-9a-fA-F]{32,}(?![0-9a-fA-F])", RegexOptions.Compiled);
        static readonly Regex RoomSecretHexRe = new Regex(@"^[0-9a-fA-F]{32}$", RegexOptions.Compiled);

        internal static readonly HashSet<string> ForbiddenUrlParamKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "password", "passwd", "pwd", "secret", "room_secret", "pin", "pairing_pin",
            "key", "api_key", "apikey", "token", "auth", "auth_token", "access_token", "psk", "passphrase"
        };
        internal static readonly HashSet<string> ValidMeshModes = new HashSet<string>(StringComparer.Ordinal) {
            "off", "share_and_borrow"
        };
        internal static readonly HashSet<string> ValidPausedReasons = new HashSet<string>(StringComparer.Ordinal) {
            "gaming", "local_priority", "thermal", "battery", "quota_exceeded"
        };
        internal static readonly HashSet<string> ValidTrustTiers = new HashSet<string>(StringComparer.Ordinal) {
            "tier0_pinned_lan", "tier1_trusted_room", "tier2_usplit_swarm"
        };

        internal static bool IsValidRoomId(string roomId) => !string.IsNullOrEmpty(roomId) && RoomIdRe.IsMatch(roomId);
        internal static bool IsValidNonce(string nonce) => !string.IsNullOrEmpty(nonce) && NonceRe.IsMatch(nonce);
        internal static bool IsValidCertFp(string fp) => !string.IsNullOrEmpty(fp) && CertFpRe.IsMatch(fp);
        internal static bool IsValidRoomSecretHex(string hex) => !string.IsNullOrEmpty(hex) && RoomSecretHexRe.IsMatch(hex);

        internal static bool IsValidPin(string pin)
        {
            if (pin == null || pin.Length != PinDigits) return false;
            for (int i = 0; i < pin.Length; i++) {
                if (pin[i] < '0' || pin[i] > '9') return false;
            }
            return true;
        }

        internal static string GenerateRoomSecretHex() => W9Compat.GenerateRandomBytesHex(RoomSecretBytes);

        internal static string GenerateLanPin() =>
            W9Compat.RandomIntBelow(1000000).ToString("D6", CultureInfo.InvariantCulture);

        internal static string FormatPinDisplay(string pin)
        {
            if (!IsValidPin(pin))
                throw new PairingErrorException("INVALID_PIN", "PIN must be exactly 6 ASCII digits");
            return pin.Substring(0, 3) + " " + pin.Substring(3, 3);
        }

        internal static string BuildInviteUrl(
            string roomId,
            string scheme = "https",
            string host = "arcane.local",
            int? port = null,
            bool pswdRequired = true,
            string path = "/pair")
        {
            if (!IsValidRoomId(roomId))
                throw new PairingErrorException("INVALID_ROOM_ID", "room_id must match ^[A-Za-z0-9_-]{4,64}$");
            string schemeL = (scheme ?? "").Trim().ToLowerInvariant();
            if (schemeL != "http" && schemeL != "https")
                throw new PairingErrorException("INVALID_SCHEME", "Invite URL scheme must be http or https");
            if (string.IsNullOrWhiteSpace(host) || host.IndexOf('@') >= 0 || host.IndexOf('\\') >= 0 || host.IndexOf('/') >= 0)
                throw new PairingErrorException("INVALID_HOST", "Invalid invite URL host");
            string cleanPath = (path ?? "/pair").Replace('\\', '/');
            if (!cleanPath.StartsWith("/", StringComparison.Ordinal)) cleanPath = "/" + cleanPath;
            string netloc = port.HasValue ? host.Trim() + ":" + port.Value.ToString(CultureInfo.InvariantCulture) : host.Trim();
            string query = "room=" + Uri.EscapeDataString(roomId) + "&pswd=" + (pswdRequired ? "true" : "false");
            string url = schemeL + "://" + netloc + cleanPath + "?" + query;
            ValidateInviteUrl(url);
            return url;
        }

        internal static U6InviteUrlParsed ValidateInviteUrl(string url, IEnumerable<string> forbiddenSecrets = null)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new PairingErrorException("INVALID_URL", "Invite URL must be non-empty");
            for (int i = 0; i < url.Length; i++) {
                if (url[i] < 32)
                    throw new PairingErrorException("INVALID_URL_CTRL", "Invite URL contains control characters");
            }
            if (url.IndexOf('\\') >= 0)
                throw new PairingErrorException("URL_BACKSLASH_SMUGGLING", "Backslashes forbidden in invite URLs");
            if (forbiddenSecrets != null) {
                string urlLower = url.ToLowerInvariant();
                foreach (string sec in forbiddenSecrets) {
                    if (!string.IsNullOrEmpty(sec) && sec.Length >= 4 && urlLower.IndexOf(sec.ToLowerInvariant(), StringComparison.Ordinal) >= 0)
                        throw new PairingErrorException("SECRET_IN_URL", "Secret material detected in invite URL");
                }
            }

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
                throw new PairingErrorException("INVALID_URL", "Malformed invite URL");
            string schemeL = uri.Scheme.ToLowerInvariant();
            if (schemeL != "http" && schemeL != "https")
                throw new PairingErrorException("INVALID_SCHEME", "Unsupported invite scheme: " + uri.Scheme);
            if (string.IsNullOrEmpty(uri.Host))
                throw new PairingErrorException("INVALID_HOST", "Invite URL missing hostname");
            if (!string.IsNullOrEmpty(uri.UserInfo) || url.IndexOf("@", StringComparison.Ordinal) >= 0 && url.IndexOf("@", StringComparison.Ordinal) < (url.IndexOf("?", StringComparison.Ordinal) >= 0 ? url.IndexOf("?", StringComparison.Ordinal) : url.Length))
                throw new PairingErrorException("USERINFO_IN_URL", "Userinfo credentials forbidden in invite URL");
            if (!string.IsNullOrEmpty(uri.Fragment) || url.IndexOf('#') >= 0)
                throw new PairingErrorException("FRAGMENT_FORBIDDEN", "URL fragments are forbidden on invite URLs");
            if (RawHexSecretRe.IsMatch(uri.AbsolutePath) || RawHexSecretRe.IsMatch(uri.Query))
                throw new PairingErrorException("SECRET_IN_URL", "Hex secret pattern detected in invite URL");

            var qp = new Dictionary<string, string>(StringComparer.Ordinal);
            string rawQ = uri.Query.StartsWith("?", StringComparison.Ordinal) ? uri.Query.Substring(1) : uri.Query;
            if (rawQ.Length > 0) {
                string[] parts = rawQ.Split('&');
                for (int i = 0; i < parts.Length; i++) {
                    string p = parts[i];
                    if (p.Length == 0) continue;
                    int eq = p.IndexOf('=');
                    string k = eq >= 0 ? Uri.UnescapeDataString(p.Substring(0, eq).Replace('+', ' ')) : Uri.UnescapeDataString(p.Replace('+', ' '));
                    string v = eq >= 0 ? Uri.UnescapeDataString(p.Substring(eq + 1).Replace('+', ' ')) : "";
                    string kl = k.Trim().ToLowerInvariant();
                    if (ForbiddenUrlParamKeys.Contains(kl))
                        throw new PairingErrorException("SECRET_PARAM_FORBIDDEN", "Forbidden query parameter '" + k + "' in invite URL");
                    if (qp.ContainsKey(kl))
                        throw new PairingErrorException("DUPLICATE_PARAM", "Duplicate query parameter '" + k + "'");
                    qp[kl] = v;
                }
            }

            string room;
            if (!qp.TryGetValue("room", out room) || !IsValidRoomId(room))
                throw new PairingErrorException("INVALID_ROOM_ID", "Missing or invalid 'room' query parameter");
            string pswdVal;
            if (!qp.TryGetValue("pswd", out pswdVal) || (pswdVal != "true" && pswdVal != "false"))
                throw new PairingErrorException("INVALID_PSWD_FLAG", "'pswd' must strictly be 'true' or 'false' (never a secret value)");
            foreach (string k in qp.Keys) {
                if (k != "room" && k != "pswd")
                    throw new PairingErrorException("UNEXPECTED_QUERY_PARAMS", "Unexpected invite URL query key: " + k);
            }

            return new U6InviteUrlParsed {
                Scheme = schemeL,
                Host = uri.Host,
                Port = uri.IsDefaultPort ? (int?)null : uri.Port,
                Path = uri.AbsolutePath,
                Room = room,
                Pswd = pswdVal == "true"
            };
        }

        internal static Dictionary<string, object> GenerateQrPayload(
            string inviteUrl,
            string peerName = null,
            IEnumerable<string> forbiddenSecrets = null)
        {
            U6InviteUrlParsed parsed = ValidateInviteUrl(inviteUrl, forbiddenSecrets);
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = "arcane.pair.qr.v1",
                ["qr_text"] = inviteUrl,
                ["room"] = parsed.Room,
                ["pswd_required"] = parsed.Pswd,
                ["peer_name"] = string.IsNullOrEmpty(peerName) ? "Arcane Node" : peerName,
                ["note"] = "Enter the 6-digit PIN shown on the host screen. Secret is never in the QR code."
            };
        }

        static byte[] BuildPairingMsg(
            string roomId,
            string challengeId,
            string serverNonce,
            string clientNonce,
            string clientId,
            string peerCertFp)
        {
            string fp = string.IsNullOrEmpty(peerCertFp) ? "" : peerCertFp.ToLowerInvariant();
            string joined = string.Join("\0", new[] {
                "arcane-lan-pin-v1", roomId, challengeId, serverNonce, clientNonce, clientId, fp
            });
            return Utf8NoBom.GetBytes(joined);
        }

        internal static string ComputeClientProof(
            string pin,
            string roomId,
            string challengeId,
            string serverNonce,
            string clientNonce,
            string clientId,
            string peerCertFp = null)
        {
            if (!IsValidPin(pin))
                throw new PairingErrorException("INVALID_PIN", "PIN must be exactly 6 ASCII digits");
            byte[] msg = BuildPairingMsg(roomId, challengeId, serverNonce, clientNonce, clientId, peerCertFp);
            return W9Compat.HmacSha256Hex(Utf8NoBom.GetBytes(pin), msg);
        }

        static byte[] DeriveStreamPad(byte[] key, int length)
        {
            var outBuf = new byte[length];
            int offset = 0;
            uint counter = 0;
            while (offset < length) {
                byte[] ctr = {
                    (byte)((counter >> 24) & 0xFF),
                    (byte)((counter >> 16) & 0xFF),
                    (byte)((counter >> 8) & 0xFF),
                    (byte)(counter & 0xFF)
                };
                byte[] block = W9Compat.HmacSha256(key, ctr);
                int copy = Math.Min(block.Length, length - offset);
                Buffer.BlockCopy(block, 0, outBuf, offset, copy);
                offset += copy;
                counter++;
            }
            return outBuf;
        }

        internal static U6SealedEnvelope SealRoomSecret(
            string pin,
            string roomSecretHex,
            string challengeId,
            string serverNonce,
            string clientNonce)
        {
            byte[] info = Utf8NoBom.GetBytes("arcane-pair-seal-v1\0" + challengeId + "\0" + serverNonce + "\0" + clientNonce);
            byte[] pinBytes = Utf8NoBom.GetBytes(pin);
            byte[] encInfo = Concat(Utf8NoBom.GetBytes("enc\0"), info);
            byte[] macInfo = Concat(Utf8NoBom.GetBytes("mac\0"), info);
            byte[] encKey = W9Compat.HmacSha256(pinBytes, encInfo);
            byte[] macKey = W9Compat.HmacSha256(pinBytes, macInfo);
            byte[] pt = W9Compat.FromHexStrict(roomSecretHex);
            byte[] pad = DeriveStreamPad(encKey, pt.Length);
            var ct = new byte[pt.Length];
            for (int i = 0; i < pt.Length; i++) ct[i] = (byte)(pt[i] ^ pad[i]);
            string tag = W9Compat.HmacSha256Hex(macKey, Concat(info, ct));
            return new U6SealedEnvelope {
                CiphertextHex = W9Compat.ToLowerHex(ct),
                MacHex = tag
            };
        }

        internal static string OpenSealedRoomSecret(
            string pin,
            U6SealedEnvelope envelope,
            string challengeId,
            string serverNonce,
            string clientNonce)
        {
            if (envelope == null) throw new PairingErrorException("ENVELOPE_MAC_INVALID", "Missing sealed envelope");
            byte[] info = Utf8NoBom.GetBytes("arcane-pair-seal-v1\0" + challengeId + "\0" + serverNonce + "\0" + clientNonce);
            byte[] pinBytes = Utf8NoBom.GetBytes(pin);
            byte[] encKey = W9Compat.HmacSha256(pinBytes, Concat(Utf8NoBom.GetBytes("enc\0"), info));
            byte[] macKey = W9Compat.HmacSha256(pinBytes, Concat(Utf8NoBom.GetBytes("mac\0"), info));
            byte[] ct = W9Compat.FromHexStrict(envelope.CiphertextHex);
            string expectedTag = W9Compat.HmacSha256Hex(macKey, Concat(info, ct));
            if (!W9Compat.ConstantTimeEquals(expectedTag, (envelope.MacHex ?? "").ToLowerInvariant()))
                throw new PairingErrorException("ENVELOPE_MAC_INVALID", "Sealed room secret MAC check failed");
            byte[] pad = DeriveStreamPad(encKey, ct.Length);
            var pt = new byte[ct.Length];
            for (int i = 0; i < ct.Length; i++) pt[i] = (byte)(ct[i] ^ pad[i]);
            return W9Compat.ToLowerHex(pt);
        }

        static byte[] Concat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        internal static Dictionary<string, object> BuildMeshStatus(
            string mode = "off",
            string inviteUrl = null,
            U6PauseWhenBusyGovernor governor = null,
            IEnumerable<IDictionary<string, object>> peers = null,
            bool startMinimized = false)
        {
            if (!ValidMeshModes.Contains(mode ?? ""))
                throw new PairingErrorException("INVALID_MESH_MODE", "mode must be 'off' or 'share_and_borrow'");
            string safeUrl = null;
            if (inviteUrl != null) {
                ValidateInviteUrl(inviteUrl);
                safeUrl = inviteUrl;
            }
            var peerRows = new List<object>();
            if (peers != null) {
                foreach (var p in peers) {
                    if (p == null) continue;
                    string tier = p.ContainsKey("trust_tier") ? Convert.ToString(p["trust_tier"], CultureInfo.InvariantCulture) : "tier1_trusted_room";
                    if (!ValidTrustTiers.Contains(tier))
                        throw new PairingErrorException("INVALID_TRUST_TIER", "Invalid trust_tier: " + tier);
                    object prObj;
                    p.TryGetValue("paused_reason", out prObj);
                    string pReason = prObj as string;
                    if (prObj != null && (pReason == null || !ValidPausedReasons.Contains(pReason)))
                        throw new PairingErrorException("INVALID_PAUSED_REASON", "Invalid paused_reason: " + Convert.ToString(prObj, CultureInfo.InvariantCulture));
                    peerRows.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["peer_id"] = p.ContainsKey("peer_id") ? Convert.ToString(p["peer_id"], CultureInfo.InvariantCulture) : "unknown",
                        ["rtt_ms"] = p.ContainsKey("rtt_ms") ? p["rtt_ms"] : "N/A",
                        ["vram_free_mb"] = p.ContainsKey("vram_free_mb") ? p["vram_free_mb"] : "N/A",
                        ["trust_tier"] = tier,
                        ["last_served_ms"] = p.ContainsKey("last_served_ms") ? p["last_served_ms"] : "N/A",
                        ["paused_reason"] = pReason
                    });
                }
            }
            U6GovernorStatus gs = governor != null ? governor.Status() : new U6GovernorStatus();
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = "arcane.p2p.mesh_ui.v1",
                ["mode"] = mode,
                ["invite_url"] = safeUrl,
                ["paused"] = gs.Paused,
                ["pausedReason"] = gs.PausedReason,
                ["retryAfterSec"] = gs.RetryAfterSec,
                ["peers"] = peerRows,
                ["tray_actions"] = new List<object> {
                    "Open /ui", "Copy URL", gs.Paused ? "Resume Sharing" : "Pause Sharing", "Start Minimized"
                },
                ["start_minimized"] = startMinimized
            };
        }
    }

    internal sealed class U6PairingSessionManager
    {
        sealed class ChallengeRecord
        {
            internal string ChallengeId { get; set; }
            internal string RoomId { get; set; }
            internal string ClientId { get; set; }
            internal string ClientNonce { get; set; }
            internal string ServerNonce { get; set; }
            internal string PeerCertFp { get; set; }
            internal double ExpiresAtS { get; set; }
            internal bool Used { get; set; }
        }

        readonly string roomSecretHex;
        readonly string pin;
        readonly Func<double> clockS;
        readonly double expiresAtS;
        readonly Dictionary<string, ChallengeRecord> challenges = new Dictionary<string, ChallengeRecord>(StringComparer.Ordinal);
        readonly List<string> challengeOrder = new List<string>();
        readonly Dictionary<string, double> seenNonces = new Dictionary<string, double>(StringComparer.Ordinal);
        readonly LinkedList<string> nonceOrder = new LinkedList<string>();
        readonly HashSet<string> pairedClients = new HashSet<string>(StringComparer.Ordinal);
        int failedAttempts;
        bool lockedOut;

        internal string RoomId { get; }
        internal double PinTtlS { get; }
        internal double ChallengeTtlS { get; }
        internal int MaxAttempts { get; }
        internal int ReplayCacheSize { get; }
        internal int FailedAttempts => failedAttempts;
        internal bool LockedOut => lockedOut;

        internal U6PairingSessionManager(
            string roomId,
            string roomSecretHex = null,
            string pin = null,
            double pinTtlS = U6LanPinAndPause.DefaultPinTtlS,
            double challengeTtlS = U6LanPinAndPause.DefaultChallengeTtlS,
            int maxAttempts = U6LanPinAndPause.MaxPairAttempts,
            int replayCacheSize = U6LanPinAndPause.MaxReplayCacheSize,
            Func<double> clockS = null)
        {
            if (!U6LanPinAndPause.IsValidRoomId(roomId))
                throw new PairingErrorException("INVALID_ROOM_ID", "room_id must match ^[A-Za-z0-9_-]{4,64}$");
            if (maxAttempts < 1 || maxAttempts > 10)
                throw new PairingErrorException("INVALID_MAX_ATTEMPTS", "max_attempts must be in 1..10");
            if (pinTtlS < 10.0 || pinTtlS > 900.0 || !W9Compat.IsFinite(pinTtlS))
                throw new PairingErrorException("INVALID_TTL", "pin_ttl_s must be in 10..900");
            if (challengeTtlS < 5.0 || challengeTtlS > 300.0 || !W9Compat.IsFinite(challengeTtlS))
                throw new PairingErrorException("INVALID_CHALLENGE_TTL", "challenge_ttl_s must be in 5..300");

            string sec = roomSecretHex ?? U6LanPinAndPause.GenerateRoomSecretHex();
            if (!U6LanPinAndPause.IsValidRoomSecretHex(sec))
                throw new PairingErrorException("INVALID_ROOM_SECRET", "room_secret_hex must be 128-bit (32 hex chars)");
            string chosenPin = pin ?? U6LanPinAndPause.GenerateLanPin();
            if (!U6LanPinAndPause.IsValidPin(chosenPin))
                throw new PairingErrorException("INVALID_PIN", "PIN must be exactly 6 ASCII digits");

            RoomId = roomId;
            this.roomSecretHex = sec.ToLowerInvariant();
            this.pin = chosenPin;
            PinTtlS = pinTtlS;
            ChallengeTtlS = challengeTtlS;
            MaxAttempts = maxAttempts;
            ReplayCacheSize = Math.Max(1, replayCacheSize);
            this.clockS = clockS ?? (() => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency);
            expiresAtS = this.clockS() + PinTtlS;
        }

        public override string ToString()
        {
            return "U6PairingSessionManager(room_id='" + RoomId + "', failed_attempts=" + failedAttempts + ", locked_out=" + lockedOut + ")";
        }

        internal string LocalPinDisplayForHostUi() => U6LanPinAndPause.FormatPinDisplay(pin);

        internal Dictionary<string, object> StatusPublic()
        {
            double now = clockS();
            double remaining = Math.Max(0.0, expiresAtS - now);
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["room_id"] = RoomId,
                ["pswd_required"] = true,
                ["expired"] = remaining <= 0.0,
                ["expires_in_s"] = W9Compat.RoundHalfToEven(remaining, 1),
                ["attempts_used"] = failedAttempts,
                ["attempts_remaining"] = Math.Max(0, MaxAttempts - failedAttempts),
                ["locked_out"] = lockedOut,
                ["paired_count"] = pairedClients.Count
            };
        }

        void EvictNonces(double now)
        {
            double cutoff = now - Math.Max(PinTtlS, ChallengeTtlS);
            while (nonceOrder.Count > 0) {
                string oldestKey = nonceOrder.First.Value;
                double oldestTs = seenNonces[oldestKey];
                if (oldestTs < cutoff || seenNonces.Count > ReplayCacheSize) {
                    nonceOrder.RemoveFirst();
                    seenNonces.Remove(oldestKey);
                } else {
                    break;
                }
            }
        }

        void AssertSessionOpen(double now)
        {
            if (lockedOut || failedAttempts >= MaxAttempts) {
                lockedOut = true;
                throw new PairingErrorException("PIN_LOCKED_OUT", "Pairing session locked after " + MaxAttempts + " failed attempts");
            }
            if (now >= expiresAtS)
                throw new PairingErrorException("PIN_EXPIRED", "Pairing PIN has expired");
        }

        internal U6PairingChallenge IssueChallenge(
            string roomId,
            string clientId,
            string clientNonce,
            string peerCertFp = null)
        {
            double now = clockS();
            AssertSessionOpen(now);
            EvictNonces(now);

            if (!W9Compat.ConstantTimeEquals(roomId, RoomId))
                throw new PairingErrorException("ROOM_MISMATCH", "Requested room_id does not match active session");
            if (string.IsNullOrEmpty(clientId) || clientId.Length > 64)
                throw new PairingErrorException("INVALID_CLIENT_ID", "client_id must be 1..64 chars");
            if (!U6LanPinAndPause.IsValidNonce(clientNonce))
                throw new PairingErrorException("INVALID_NONCE", "client_nonce must be 16..128 URL-safe chars");
            if (peerCertFp != null && !U6LanPinAndPause.IsValidCertFp(peerCertFp))
                throw new PairingErrorException("INVALID_CERT_FP", "peer_cert_fp must match sha256:<64 hex>");
            if (seenNonces.ContainsKey(clientNonce))
                throw new PairingErrorException("REPLAY_NONCE", "client_nonce has already been used");

            seenNonces[clientNonce] = now;
            nonceOrder.AddLast(clientNonce);

            string challengeId = W9Compat.GenerateUrlSafeToken(18);
            string serverNonce = W9Compat.GenerateUrlSafeToken(24);
            double exp = Math.Min(expiresAtS, now + ChallengeTtlS);

            if (challenges.Count >= 64) {
                var expiredIds = challenges.Values
                    .Where(c => c.Used || now >= c.ExpiresAtS)
                    .Select(c => c.ChallengeId)
                    .ToList();
                for (int i = 0; i < expiredIds.Count; i++) {
                    challenges.Remove(expiredIds[i]);
                    challengeOrder.Remove(expiredIds[i]);
                }
                while (challenges.Count >= 64 && challengeOrder.Count > 0) {
                    string oldest = challengeOrder[0];
                    challengeOrder.RemoveAt(0);
                    challenges.Remove(oldest);
                }
            }

            challenges[challengeId] = new ChallengeRecord {
                ChallengeId = challengeId,
                RoomId = RoomId,
                ClientId = clientId,
                ClientNonce = clientNonce,
                ServerNonce = serverNonce,
                PeerCertFp = string.IsNullOrEmpty(peerCertFp) ? null : peerCertFp.ToLowerInvariant(),
                ExpiresAtS = exp,
                Used = false
            };
            challengeOrder.Add(challengeId);

            return new U6PairingChallenge {
                RoomId = RoomId,
                ChallengeId = challengeId,
                ServerNonce = serverNonce,
                ExpiresInS = W9Compat.RoundHalfToEven(Math.Max(0.0, exp - now), 1),
                AttemptsRemaining = Math.Max(0, MaxAttempts - failedAttempts)
            };
        }

        internal U6VerifyProofResult VerifyProof(
            string challengeId,
            string clientId,
            string clientNonce,
            string proofHex,
            string peerCertFp = null)
        {
            double now = clockS();
            AssertSessionOpen(now);

            ChallengeRecord rec;
            if (challengeId == null || !challenges.TryGetValue(challengeId, out rec))
                throw new PairingErrorException("UNKNOWN_CHALLENGE", "Challenge ID not found");
            if (rec.Used)
                throw new PairingErrorException("CHALLENGE_REPLAYED", "Challenge has already been consumed");
            if (now >= rec.ExpiresAtS) {
                rec.Used = true;
                throw new PairingErrorException("CHALLENGE_EXPIRED", "Challenge expired");
            }
            if (!W9Compat.ConstantTimeEquals(rec.ClientId, clientId) ||
                !W9Compat.ConstantTimeEquals(rec.ClientNonce, clientNonce)) {
                rec.Used = true;
                failedAttempts++;
                if (failedAttempts >= MaxAttempts) lockedOut = true;
                throw new PairingErrorException("CHALLENGE_BINDING_MISMATCH", "client_id or client_nonce mismatch");
            }
            string normFp = string.IsNullOrEmpty(peerCertFp) ? null : peerCertFp.ToLowerInvariant();
            if (!string.Equals(rec.PeerCertFp, normFp, StringComparison.Ordinal)) {
                rec.Used = true;
                failedAttempts++;
                if (failedAttempts >= MaxAttempts) lockedOut = true;
                throw new PairingErrorException("CERT_FP_MISMATCH", "TLS/DTLS channel-binding fingerprint mismatch");
            }

            // Mark single-use BEFORE comparing proof so replaying valid/failed proof cannot retry.
            rec.Used = true;
            string expected = U6LanPinAndPause.ComputeClientProof(
                pin, rec.RoomId, rec.ChallengeId, rec.ServerNonce, rec.ClientNonce, rec.ClientId, rec.PeerCertFp);
            if (proofHex == null || !W9Compat.ConstantTimeEquals(expected, proofHex.ToLowerInvariant())) {
                failedAttempts++;
                if (failedAttempts >= MaxAttempts) {
                    lockedOut = true;
                    throw new PairingErrorException("PIN_LOCKED_OUT", "Wrong PIN; locked out after " + MaxAttempts + " attempts");
                }
                throw new PairingErrorException("PIN_INVALID", "Wrong PIN proof (" + (MaxAttempts - failedAttempts) + " attempt(s) remaining)");
            }

            pairedClients.Add(clientId);
            U6SealedEnvelope envelope = U6LanPinAndPause.SealRoomSecret(
                pin, roomSecretHex, rec.ChallengeId, rec.ServerNonce, rec.ClientNonce);
            return new U6VerifyProofResult {
                Paired = true,
                RoomId = RoomId,
                ClientId = clientId,
                TrustTier = "tier1_trusted_room",
                SealedRoomSecret = envelope,
                AttemptsRemaining = Math.Max(0, MaxAttempts - failedAttempts),
                LockedOut = false
            };
        }

        internal U6VerifyProofResult TryVerifyProof(
            string challengeId,
            string clientId,
            string clientNonce,
            string proofHex,
            string peerCertFp = null)
        {
            try {
                return VerifyProof(challengeId, clientId, clientNonce, proofHex, peerCertFp);
            } catch (PairingErrorException ex) {
                return new U6VerifyProofResult {
                    Paired = false,
                    RoomId = RoomId,
                    ClientId = clientId ?? "",
                    ErrorCode = ex.Code,
                    ErrorMessage = ex.Detail,
                    AttemptsRemaining = Math.Max(0, MaxAttempts - failedAttempts),
                    LockedOut = lockedOut
                };
            }
        }
    }

    internal sealed class U6PauseWhenBusyGovernor
    {
        readonly U6GovernorConfig cfg;
        readonly Dictionary<string, double> triggerSinceS = new Dictionary<string, double>(StringComparer.Ordinal);
        bool paused;
        string pausedReason;
        string detailReason;
        double? idleSinceS;
        double? lastSampleS;

        internal bool Paused => paused;
        internal string PausedReason => pausedReason;
        internal string DetailReason => detailReason;
        internal U6GovernorConfig Config => cfg;

        internal U6PauseWhenBusyGovernor(U6GovernorConfig config = null)
        {
            cfg = config ?? new U6GovernorConfig();
            if (cfg.VramResumePct >= cfg.VramPausePct)
                throw new PairingErrorException("INVALID_HYSTERESIS", "vram_resume_pct must be < vram_pause_pct");
            if (cfg.UtilResumePct >= cfg.UtilPausePct)
                throw new PairingErrorException("INVALID_HYSTERESIS", "util_resume_pct must be < util_pause_pct");
            if (cfg.TempResumeC >= cfg.TempPauseC)
                throw new PairingErrorException("INVALID_HYSTERESIS", "temp_resume_c must be < temp_pause_c");
        }

        bool HoldElapsed(string key, bool active, double now, double requiredS)
        {
            if (!active) {
                triggerSinceS.Remove(key);
                return false;
            }
            double start;
            if (!triggerSinceS.TryGetValue(key, out start)) {
                start = now;
                triggerSinceS[key] = start;
            }
            return (now - start) + 1e-9 >= requiredS;
        }

        internal U6GovernorStatus Update(U6SystemLoadSample sample)
        {
            if (sample == null) throw new PairingErrorException("INVALID_SAMPLE", "SystemLoadSample must not be null");
            double now = sample.TimestampS;
            if (!W9Compat.IsFinite(now))
                throw new PairingErrorException("INVALID_TIMESTAMP", "timestamp_s must be finite");
            if (lastSampleS.HasValue && now < lastSampleS.Value)
                throw new PairingErrorException("NON_MONOTONIC_CLOCK", "SystemLoadSample timestamp_s moved backwards");
            lastSampleS = now;

            if (sample.ManualPause) {
                paused = true;
                pausedReason = "local_priority";
                detailReason = "manual_tray_pause";
                idleSinceS = null;
                return Status(now);
            }

            bool gamingHit = HoldElapsed("gaming", sample.FullscreenAppActive, now, cfg.FullscreenEnterHoldS);
            bool thermalHit = HoldElapsed("thermal", sample.TempC >= cfg.TempPauseC, now, cfg.BusyEnterHoldS);
            bool batteryHit = HoldElapsed("battery", sample.BatteryLow, now, 0.0);
            bool busyRaw = sample.LocalActiveJobs > 0 ||
                sample.GpuVramUsedPct >= cfg.VramPausePct ||
                sample.GpuUtilPct >= cfg.UtilPausePct;
            bool busyHit = HoldElapsed("local_priority", busyRaw, now, cfg.BusyEnterHoldS);

            if (sample.FullscreenAppActive && gamingHit) {
                paused = true;
                pausedReason = "gaming";
                detailReason = string.IsNullOrEmpty(sample.FullscreenAppName) ? "fullscreen_app" : sample.FullscreenAppName;
                idleSinceS = null;
            } else if (thermalHit) {
                paused = true;
                pausedReason = "thermal";
                detailReason = "gpu_temp_" + Math.Round(sample.TempC, 0, MidpointRounding.ToEven).ToString("F0", CultureInfo.InvariantCulture) + "C";
                idleSinceS = null;
            } else if (batteryHit) {
                paused = true;
                pausedReason = "battery";
                detailReason = "battery_low";
                idleSinceS = null;
            } else if (busyHit) {
                paused = true;
                pausedReason = "local_priority";
                detailReason = "local_job_or_gpu_busy";
                idleSinceS = null;
            } else if (paused) {
                bool safeToResume = !sample.FullscreenAppActive &&
                    sample.LocalActiveJobs == 0 &&
                    sample.GpuVramUsedPct <= cfg.VramResumePct &&
                    sample.GpuUtilPct <= cfg.UtilResumePct &&
                    sample.TempC <= cfg.TempResumeC &&
                    !sample.BatteryLow;
                if (!safeToResume) {
                    idleSinceS = null;
                } else if (detailReason == "manual_tray_pause") {
                    paused = false;
                    pausedReason = null;
                    detailReason = null;
                    idleSinceS = null;
                } else {
                    if (!idleSinceS.HasValue) idleSinceS = now;
                    double needHold = pausedReason == "gaming" ? cfg.GamingResumeHoldS : cfg.IdleResumeHoldS;
                    if ((now - idleSinceS.Value) + 1e-9 >= needHold) {
                        paused = false;
                        pausedReason = null;
                        detailReason = null;
                        idleSinceS = null;
                    }
                }
            }
            return Status(now);
        }

        internal bool CanAcceptInboundJob(out string reason, out int retryAfterSec)
        {
            if (paused) {
                reason = pausedReason;
                retryAfterSec = cfg.RetryAfterSec;
                return false;
            }
            reason = null;
            retryAfterSec = 0;
            return true;
        }

        internal U6GovernorStatus Status(double? nowS = null)
        {
            double idleElapsed = 0.0;
            if (idleSinceS.HasValue && nowS.HasValue)
                idleElapsed = Math.Max(0.0, nowS.Value - idleSinceS.Value);
            return new U6GovernorStatus {
                Paused = paused,
                PausedReason = pausedReason,
                DetailReason = detailReason,
                RetryAfterSec = paused ? cfg.RetryAfterSec : 0,
                IdleHoldElapsedS = W9Compat.RoundHalfToEven(idleElapsed, 2)
            };
        }
    }
}
