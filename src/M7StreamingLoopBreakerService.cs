using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    /// <summary>
    /// Constants, pinned HF metadata, and guardrail thresholds matching M7 v1.1
    /// (m7_loop_breaker.py, m7_verify_presets.py, m7_tier1_presets.json).
    /// Pure C# 7.3 / .NET Framework 4.x with zero external dependencies.
    /// </summary>
    internal static class M7Constants
    {
        internal const string SchemaVersion = "arcane.m7.tier1_presets.v1";

        internal const string PreserveThinkingPolicyNote =
            "Arcane M7 enforces preserve_thinking=True by default across multi-turn " +
            "agent and reasoning sessions. Disabling preserve_thinking risks silent " +
            "skip-think collapse (reported 47%->72%->94% on Qwen4 and 54.5%->72.2% " +
            "DeepSWE regression on NemoChonk). Live HF template inspection also shows " +
            "unsloth/gemma-4-*-it-GGUF Jinja templates default preserve_thinking=false, " +
            "so the server MUST pass preserve_thinking=True explicitly.";

        internal const string Gemma4ThoughtChannelOpen = "<|channel|>thought";
        internal const string Gemma4ThoughtChannelOpenAlt = "<|channel>thought";
        internal const string Gemma4ChannelClose = "<channel|>";

        internal const string OrnithUnverifiedLicenseUrl =
            "https://huggingface.co/ornith-ai/Ornith-1.5-35B-A3B/resolve/main/LICENSE";
        internal const long Gemma426BMtpQ4Bytes = 251939328L;
        internal const long Gemma426BQatUnslothBytes = 14249047104L;
        internal const long Gemma426BQatGoogleBytes = 14439363584L;
        internal const long Glm47FlashUdQ4Bytes = 17520169312L;
        internal const long Ornith15Q4Bytes = 21713463040L;
        internal const long MuseGlimmer15Int4Bytes = 15686273440L;
        internal const string MuseGlimmerUsagePolicyFile = "USAGE_POLICY.md";
        internal const string Qwen38FlashNextLicense = "qwen-community-1.0";

        // Intentionally excludes "id" so distinct business lookups (e.g. get_user({"id":1}) vs {"id":2}) never collide.
        internal static readonly string[] DefaultIgnoredVolatileKeys = {
            "call_id",
            "request_id",
            "trace_id",
            "timestamp",
            "ts",
            "nonce"
        };

        internal static readonly string[] Gemma4AudioAllowedIds = {
            "gemma4-e2b-it",
            "gemma4-e4b-it",
            "gemma4-12b-it"
        };

        internal static readonly string[] Gemma4AudioForbiddenIds = {
            "gemma4-26b-a4b-it",
            "gemma4-31b-it"
        };

        internal static readonly string[] RequiredPresetIds = {
            "gemma4-e2b-it",
            "gemma4-e4b-it",
            "gemma4-12b-it",
            "gemma4-26b-a4b-it",
            "gemma4-31b-it",
            "glm-4.7-flash",
            "ornith-1.5-35b-a3b",
            "muse-glimmer-1.5-30b",
            "qwen3.8-flash-next"
        };

        internal static readonly string[] RequiredSkus = {
            "b580_12gb",
            "b50_16gb",
            "b60_24gb",
            "b65_super",
            "b70_32gb",
            "win11_b70_32gb",
            "linux_2x_b70",
            "linux_4x_b70",
            "mac",
            "nvidia",
            "amd"
        };

        internal static readonly string[] AllowedVerificationStates = {
            "VERIFIED_LIVE",
            "[UNVERIFIED]"
        };

        internal static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        internal static string ToWireValue(M7StopReason reason)
        {
            switch (reason) {
                case M7StopReason.LoopBreakerToolRepeat: return "loop_breaker_tool_repeat";
                case M7StopReason.LoopBreakerToolCycle: return "loop_breaker_tool_cycle";
                case M7StopReason.LoopBreakerReasoningRepeat: return "loop_breaker_reasoning_repeat";
                default: return "none";
            }
        }
    }

    internal enum M7StopReason
    {
        None = 0,
        LoopBreakerToolRepeat = 1,
        LoopBreakerToolCycle = 2,
        LoopBreakerReasoningRepeat = 3
    }

    internal sealed class M7LoopBreakerConfig
    {
        internal bool Enabled { get; set; } = true;
        internal int MaxToolRepeats { get; set; } = 3;
        internal int MaxToolCycleRepeats { get; set; } = 3;
        internal int MaxCycleLen { get; set; } = 4;
        internal int ToolWindowSize { get; set; } = 16;
        internal bool NormalizeNearIdentical { get; set; } = true;
        internal HashSet<string> IgnoredArgKeys { get; set; } =
            new HashSet<string>(M7Constants.DefaultIgnoredVolatileKeys, StringComparer.Ordinal);
        internal int MaxToolBytes { get; set; } = 65536;
        internal int MaxJsonDepth { get; set; } = 16;
        internal int MaxInflightToolCalls { get; set; } = 8;
        internal int ReasoningNgramSize { get; set; } = 8;
        internal int ReasoningNgramRepeatThreshold { get; set; } = 5;
        internal int ReasoningWindowNgrams { get; set; } = 512;
        internal int MaxTokenChars { get; set; } = 32;
        internal bool PreserveThinking { get; set; } = true;

        internal void Validate()
        {
            if (MaxToolRepeats < 2)
                throw new ArgumentOutOfRangeException(nameof(MaxToolRepeats), "max_tool_repeats must be >= 2.");
            if (MaxToolCycleRepeats < 2)
                throw new ArgumentOutOfRangeException(nameof(MaxToolCycleRepeats), "max_tool_cycle_repeats must be >= 2.");
            if (MaxCycleLen < 2 || MaxCycleLen > 8)
                throw new ArgumentOutOfRangeException(nameof(MaxCycleLen), "max_cycle_len must be in [2, 8].");
            int minWindow = MaxCycleLen * MaxToolCycleRepeats;
            if (ToolWindowSize < minWindow)
                throw new ArgumentOutOfRangeException(nameof(ToolWindowSize),
                    "tool_window_size (" + ToolWindowSize + ") must be >= max_cycle_len * max_tool_cycle_repeats (" + minWindow + ").");
            if (ToolWindowSize > 256)
                throw new ArgumentOutOfRangeException(nameof(ToolWindowSize), "tool_window_size must be <= 256 to stay bounded.");
            if (MaxToolBytes < 64 || MaxToolBytes > 1048576)
                throw new ArgumentOutOfRangeException(nameof(MaxToolBytes), "max_tool_bytes must be in [64, 1048576].");
            if (MaxJsonDepth < 2 || MaxJsonDepth > 64)
                throw new ArgumentOutOfRangeException(nameof(MaxJsonDepth), "max_json_depth must be in [2, 64].");
            if (MaxInflightToolCalls < 1 || MaxInflightToolCalls > 32)
                throw new ArgumentOutOfRangeException(nameof(MaxInflightToolCalls), "max_inflight_tool_calls must be in [1, 32].");
            if (ReasoningNgramSize < 2 || ReasoningNgramSize > 32)
                throw new ArgumentOutOfRangeException(nameof(ReasoningNgramSize), "reasoning_ngram_size must be in [2, 32].");
            if (ReasoningNgramRepeatThreshold < 2)
                throw new ArgumentOutOfRangeException(nameof(ReasoningNgramRepeatThreshold), "reasoning_ngram_repeat_threshold must be >= 2.");
            if (ReasoningWindowNgrams < 16 || ReasoningWindowNgrams > 4096)
                throw new ArgumentOutOfRangeException(nameof(ReasoningWindowNgrams), "reasoning_window_ngrams must be in [16, 4096].");
            if (MaxTokenChars < 4 || MaxTokenChars > 256)
                throw new ArgumentOutOfRangeException(nameof(MaxTokenChars), "max_token_chars must be in [4, 256].");
        }

        internal M7LoopBreakerConfig Clone()
        {
            return new M7LoopBreakerConfig {
                Enabled = Enabled,
                MaxToolRepeats = MaxToolRepeats,
                MaxToolCycleRepeats = MaxToolCycleRepeats,
                MaxCycleLen = MaxCycleLen,
                ToolWindowSize = ToolWindowSize,
                NormalizeNearIdentical = NormalizeNearIdentical,
                IgnoredArgKeys = IgnoredArgKeys == null
                    ? new HashSet<string>(M7Constants.DefaultIgnoredVolatileKeys, StringComparer.Ordinal)
                    : new HashSet<string>(IgnoredArgKeys, StringComparer.Ordinal),
                MaxToolBytes = MaxToolBytes,
                MaxJsonDepth = MaxJsonDepth,
                MaxInflightToolCalls = MaxInflightToolCalls,
                ReasoningNgramSize = ReasoningNgramSize,
                ReasoningNgramRepeatThreshold = ReasoningNgramRepeatThreshold,
                ReasoningWindowNgrams = ReasoningWindowNgrams,
                MaxTokenChars = MaxTokenChars,
                PreserveThinking = PreserveThinking
            };
        }

        internal static M7LoopBreakerConfig FromPreset(M7Tier1Preset preset)
        {
            if (preset == null || preset.LoopBreaker == null)
                throw new ArgumentException("Preset missing 'loop_breaker' configuration.", nameof(preset));
            var lb = preset.LoopBreaker;
            int minWin = lb.MaxCycleLen * lb.MaxToolCycleRepeats;
            var cfg = new M7LoopBreakerConfig {
                Enabled = lb.Enabled,
                MaxToolRepeats = lb.MaxToolRepeats,
                MaxToolCycleRepeats = lb.MaxToolCycleRepeats,
                MaxCycleLen = lb.MaxCycleLen,
                ToolWindowSize = Math.Max(lb.ToolWindowSize, minWin),
                NormalizeNearIdentical = lb.NormalizeNearIdentical,
                ReasoningNgramSize = lb.ReasoningNgramSize,
                ReasoningNgramRepeatThreshold = lb.ReasoningNgramRepeatThreshold,
                ReasoningWindowNgrams = lb.ReasoningWindowNgrams,
                PreserveThinking = lb.PreserveThinking
            };
            cfg.Validate();
            return cfg;
        }

        internal static M7LoopBreakerConfig ForPresetId(string presetId)
        {
            var preset = M7Tier1PresetVerifier.FindBuiltInPreset(presetId);
            if (preset == null)
                throw new ArgumentException("Unknown M7 preset id: '" + (presetId ?? "") + "'.", nameof(presetId));
            return FromPreset(preset);
        }
    }

    internal sealed class M7LoopBreakerEvent
    {
        internal bool Triggered { get; set; }
        internal M7StopReason StopReason { get; set; }
        internal string ToolNameRedacted { get; set; }
        internal string TelemetrySig { get; set; } = "";
        internal int RepeatCount { get; set; }
        internal int CycleLength { get; set; }
        internal int StepIndex { get; set; }
        internal long BytesProcessed { get; set; }
        internal bool PreserveThinkingEnforced { get; set; }
        internal string RequestRef { get; set; } = "";

        internal Dictionary<string, object> ToTelemetryDictionary()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["event"] = Triggered ? "arcane_loop_breaker_triggered" : "arcane_loop_breaker_ok",
                ["stop_reason"] = M7Constants.ToWireValue(StopReason),
                ["tool_name"] = ToolNameRedacted,
                ["telemetry_sig"] = TelemetrySig,
                ["repeat_count"] = RepeatCount,
                ["cycle_length"] = CycleLength,
                ["step_index"] = StepIndex,
                ["bytes_processed"] = BytesProcessed,
                ["preserve_thinking_enforced"] = PreserveThinkingEnforced,
                ["request_ref"] = RequestRef
            };
        }
    }

    internal sealed class M7MemoryStats
    {
        internal int ToolWindowLen { get; set; }
        internal int ToolBufChars { get; set; }
        internal int InflightSlots { get; set; }
        internal int InflightChars { get; set; }
        internal int NgramRingLen { get; set; }
        internal int NgramMapLen { get; set; }
        internal int TokBufChars { get; set; }
        internal int PendingTagChars { get; set; }
    }

    internal sealed class M7PreserveThinkingResult
    {
        internal Dictionary<string, object> RequestArgs { get; set; } =
            new Dictionary<string, object>(StringComparer.Ordinal);
        internal bool PreserveThinking { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
    }

    internal sealed class M7StreamingLoopBreaker
    {
        enum StreamState
        {
            Normal = 0,
            InThink = 1,
            InToolCall = 2
        }

        struct ByteDigest16 : IEquatable<ByteDigest16>
        {
            internal readonly ulong Lo;
            internal readonly ulong Hi;

            internal ByteDigest16(byte[] hash16)
            {
                Lo = BitConverter.ToUInt64(hash16, 0);
                Hi = BitConverter.ToUInt64(hash16, 8);
            }

            public bool Equals(ByteDigest16 other) => Lo == other.Lo && Hi == other.Hi;
            public override bool Equals(object obj) => obj is ByteDigest16 other && Equals(other);
            public override int GetHashCode()
            {
                unchecked {
                    int h = 17;
                    h = h * 31 + Lo.GetHashCode();
                    h = h * 31 + Hi.GetHashCode();
                    return h;
                }
            }
        }

        sealed class NgramEntry
        {
            internal ByteDigest16 Key;
            internal int Count;
        }

        sealed class InflightToolSlot
        {
            internal int Index;
            internal StringBuilder NameBuilder = new StringBuilder();
            internal StringBuilder ArgBuilder = new StringBuilder();
            internal int ArgChars;
            internal bool Overflowed;
            internal Decoder Utf8Decoder;
            internal SHA256 OverflowHasher;

            internal void DisposeHasher()
            {
                if (OverflowHasher != null) {
                    OverflowHasher.Dispose();
                    OverflowHasher = null;
                }
            }
        }

        static readonly Regex WsCollapseRegex = new Regex(@"[ \t\r\n]+", RegexOptions.Compiled);
        static readonly Regex SafeToolNameRegex = new Regex(@"^[A-Za-z0-9_.:-]{1,48}$", RegexOptions.Compiled);
        static readonly Regex SecretPrefixRegex = new Regex(@"^(?:sk-|ghp_|hf_|glpat-|xox[abp]-|AKIA)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly UTF8Encoding SafeUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

        const string TagThinkOpen = "<think>";
        const string TagThinkClose = "</think>";
        const string TagToolOpen = "<tool_call>";
        const string TagToolClose = "</tool_call>";

        static readonly string[] NormalTags = {
            TagThinkOpen,
            TagToolOpen,
            M7Constants.Gemma4ThoughtChannelOpen,
            M7Constants.Gemma4ThoughtChannelOpenAlt
        };
        static readonly string[] ThinkTags = {
            TagThinkClose,
            M7Constants.Gemma4ChannelClose
        };
        static readonly string[] ToolTags = { TagToolClose };
        static readonly int MaxTagLen = NormalTags.Concat(ThinkTags).Concat(ToolTags).Max(t => t.Length);

        readonly M7LoopBreakerConfig config;
        byte[] telemetrySalt;
        string requestRef;
        Decoder utf8Decoder;
        StreamState state;
        string pendingTag;

        Queue<byte[]> toolWindow;
        byte[][] toolWindowSnapshot;
        int toolCount;
        StringBuilder toolBuf;
        bool toolBufOverflowed;
        SHA256 toolOverflowHasher;

        Dictionary<int, LinkedListNode<InflightToolSlot>> inflightMap;
        LinkedList<InflightToolSlot> inflightOrder;

        StringBuilder tokBuf;
        Queue<ulong> ngramRing;
        Dictionary<ByteDigest16, LinkedListNode<NgramEntry>> ngramMap;
        LinkedList<NgramEntry> ngramOrder;
        int reasoningTokens;

        long bytesProcessed;
        M7LoopBreakerEvent triggeredEvent;

        internal M7LoopBreakerConfig Config => config;
        internal bool Triggered => triggeredEvent != null;
        internal M7LoopBreakerEvent Event => triggeredEvent;
        internal string RequestRef => requestRef;

        internal M7StreamingLoopBreaker(M7LoopBreakerConfig config = null, string requestId = null)
        {
            this.config = config == null ? new M7LoopBreakerConfig() : config.Clone();
            this.config.Validate();
            Reset(requestId);
        }

        internal void Reset(string requestId = null)
        {
            DisposeHashers();

            telemetrySalt = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) {
                rng.GetBytes(telemetrySalt);
            }

            if (!string.IsNullOrEmpty(requestId)) {
                byte[] reqHash = ComputeHmacSha256(telemetrySalt, SafeUtf8.GetBytes(requestId));
                requestRef = "req_" + ToLowerHex(reqHash, 0, 6);
            } else {
                byte[] rnd = new byte[6];
                using (var rng = new RNGCryptoServiceProvider()) {
                    rng.GetBytes(rnd);
                }
                requestRef = "req_" + ToLowerHex(rnd, 0, rnd.Length);
            }

            utf8Decoder = SafeUtf8.GetDecoder();
            state = StreamState.Normal;
            pendingTag = "";

            toolWindow = new Queue<byte[]>(config.ToolWindowSize);
            toolWindowSnapshot = null;
            toolCount = 0;
            toolBuf = new StringBuilder();
            toolBufOverflowed = false;
            toolOverflowHasher = SHA256.Create();

            inflightMap = new Dictionary<int, LinkedListNode<InflightToolSlot>>();
            inflightOrder = new LinkedList<InflightToolSlot>();

            tokBuf = new StringBuilder();
            ngramRing = new Queue<ulong>(config.ReasoningNgramSize);
            ngramMap = new Dictionary<ByteDigest16, LinkedListNode<NgramEntry>>();
            ngramOrder = new LinkedList<NgramEntry>();
            reasoningTokens = 0;

            bytesProcessed = 0L;
            triggeredEvent = null;
        }

        void DisposeHashers()
        {
            if (toolOverflowHasher != null) {
                toolOverflowHasher.Dispose();
                toolOverflowHasher = null;
            }
            if (inflightOrder != null) {
                foreach (var slot in inflightOrder)
                    slot.DisposeHasher();
            }
        }

        internal static M7PreserveThinkingResult EnforcePreserveThinking(
            IDictionary<string, object> requestKwargs,
            bool allowUnsafeSkipThinking = false)
        {
            var output = new Dictionary<string, object>(StringComparer.Ordinal);
            if (requestKwargs != null) {
                foreach (var kv in requestKwargs)
                    output[kv.Key] = kv.Value;
            }

            var warnings = new List<string>();
            object existing;
            if (!output.TryGetValue("preserve_thinking", out existing) || existing == null) {
                output["preserve_thinking"] = true;
                warnings.Add(
                    "preserve_thinking omitted; defaulting to True to prevent skip-think collapse " +
                    "(note: Gemma 4 Jinja templates default to false).");
            } else if (existing is bool && (bool)existing == false) {
                if (allowUnsafeSkipThinking) {
                    output["preserve_thinking"] = false;
                    warnings.Add(
                        "WARNING: allow_unsafe_skip_thinking=True permitted preserve_thinking=False " +
                        "(may degrade agentic reasoning and lock skip-think behavior).");
                } else {
                    output["preserve_thinking"] = true;
                    warnings.Add(
                        "preserve_thinking=False overridden to True by Arcane M7 policy. " +
                        M7Constants.PreserveThinkingPolicyNote);
                }
            } else {
                bool parsed = CoerceBool(existing);
                if (!parsed) {
                    if (allowUnsafeSkipThinking) {
                        output["preserve_thinking"] = false;
                        warnings.Add(
                            "WARNING: allow_unsafe_skip_thinking=True permitted preserve_thinking=False " +
                            "(may degrade agentic reasoning and lock skip-think behavior).");
                    } else {
                        output["preserve_thinking"] = true;
                        warnings.Add(
                            "preserve_thinking=False overridden to True by Arcane M7 policy. " +
                            M7Constants.PreserveThinkingPolicyNote);
                    }
                } else {
                    output["preserve_thinking"] = true;
                }
            }

            return new M7PreserveThinkingResult {
                RequestArgs = output,
                PreserveThinking = (bool)output["preserve_thinking"],
                Warnings = warnings.ToArray()
            };
        }

        static bool CoerceBool(object val)
        {
            if (val is bool b) return b;
            if (val is string s) return s.Length > 0;
            if (val is int i) return i != 0;
            if (val is long l) return l != 0L;
            if (val is double d) return d != 0.0 && !double.IsNaN(d);
            return val != null;
        }

        internal static string SanitizeToolName(string name)
        {
            if (name == null) return null;
            string cleaned = name.Trim();
            if (SafeToolNameRegex.IsMatch(cleaned) && !SecretPrefixRegex.IsMatch(cleaned))
                return cleaned;
            return "<redacted_tool>";
        }

        static bool IsCjkChar(char ch)
        {
            int cp = ch;
            return (cp >= 0x3040 && cp <= 0x30FF)
                || (cp >= 0x3400 && cp <= 0x4DBF)
                || (cp >= 0x4E00 && cp <= 0x9FFF)
                || (cp >= 0xAC00 && cp <= 0xD7AF);
        }

        string ComputeTelemetrySig(byte[] digest)
        {
            byte[] h = ComputeHmacSha256(telemetrySalt, digest);
            return ToLowerHex(h, 0, 6);
        }

        M7LoopBreakerEvent Trip(
            M7StopReason reason,
            byte[] digest,
            string toolName,
            int repeatCount,
            int cycleLength,
            int stepIndex)
        {
            var ev = new M7LoopBreakerEvent {
                Triggered = true,
                StopReason = reason,
                ToolNameRedacted = SanitizeToolName(toolName),
                TelemetrySig = ComputeTelemetrySig(digest),
                RepeatCount = repeatCount,
                CycleLength = cycleLength,
                StepIndex = stepIndex,
                BytesProcessed = bytesProcessed,
                PreserveThinkingEnforced = config.PreserveThinking,
                RequestRef = requestRef
            };
            triggeredEvent = ev;
            return ev;
        }

        // ------------------------------------------------------------------
        // Tool-call recording & cycle detection (O(1) bounded work & memory)
        // ------------------------------------------------------------------

        internal M7LoopBreakerEvent RecordToolCall(string name, object arguments)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;

            byte[] digest = ComputeCanonicalToolDigest(
                name ?? "",
                arguments,
                config.NormalizeNearIdentical,
                config.IgnoredArgKeys,
                config.MaxToolBytes,
                config.MaxJsonDepth);
            return PushToolDigest(digest, name ?? "");
        }

        M7LoopBreakerEvent PushToolDigest(byte[] digest, string toolName)
        {
            while (toolWindow.Count >= config.ToolWindowSize)
                toolWindow.Dequeue();
            toolWindow.Enqueue(digest);
            toolWindowSnapshot = toolWindow.ToArray();
            toolCount++;

            byte[][] win = toolWindowSnapshot;
            int n = win.Length;

            // (a) Consecutive identical / near-identical tool repeat check (p = 1)
            int reqRep = config.MaxToolRepeats;
            if (n >= reqRep) {
                int consec = 1;
                for (int i = n - 2; i >= 0; i--) {
                    if (BytesEqual(win[i], digest))
                        consec++;
                    else
                        break;
                }
                if (consec >= reqRep) {
                    return Trip(
                        M7StopReason.LoopBreakerToolRepeat,
                        digest,
                        toolName,
                        consec,
                        1,
                        toolCount);
                }
            }

            // (b) Alternating / multi-step tool cycle check (p in 2..MaxCycleLen)
            int cycRep = config.MaxToolCycleRepeats;
            for (int p = 2; p <= config.MaxCycleLen; p++) {
                int needed = p * cycRep;
                if (n < needed) break;

                int tailStart = n - p;
                var cycle = new byte[p][];
                bool allEqual = true;
                for (int k = 0; k < p; k++) {
                    cycle[k] = win[tailStart + k];
                    if (k > 0 && !BytesEqual(cycle[k], cycle[0]))
                        allEqual = false;
                }
                // Skip degenerate all-equal cycles so p=1 owns A-A-A
                if (allEqual) continue;

                bool matched = true;
                for (int r = 1; r < cycRep && matched; r++) {
                    int baseIdx = n - (r + 1) * p;
                    for (int k = 0; k < p; k++) {
                        if (!BytesEqual(win[baseIdx + k], cycle[k])) {
                            matched = false;
                            break;
                        }
                    }
                }
                if (matched) {
                    byte[] combined = new byte[p * 32];
                    for (int k = 0; k < p; k++)
                        Buffer.BlockCopy(cycle[k], 0, combined, k * 32, 32);
                    byte[] cycDigest = ComputeSha256(combined);
                    return Trip(
                        M7StopReason.LoopBreakerToolCycle,
                        cycDigest,
                        toolName,
                        cycRep,
                        p,
                        toolCount);
                }
            }

            return null;
        }

        internal M7LoopBreakerEvent FeedToolCallDelta(int index, string name = null, string argumentsChunk = "")
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index), "tool call index must be non-negative.");

            string chunk = argumentsChunk ?? "";
            bytesProcessed += SafeUtf8.GetByteCount(chunk);

            LinkedListNode<InflightToolSlot> node;
            InflightToolSlot slot;
            if (!inflightMap.TryGetValue(index, out node)) {
                while (inflightOrder.Count >= config.MaxInflightToolCalls) {
                    var oldest = inflightOrder.First;
                    inflightOrder.RemoveFirst();
                    inflightMap.Remove(oldest.Value.Index);
                    oldest.Value.DisposeHasher();
                }
                slot = new InflightToolSlot {
                    Index = index,
                    Utf8Decoder = SafeUtf8.GetDecoder(),
                    OverflowHasher = SHA256.Create()
                };
                node = inflightOrder.AddLast(slot);
                inflightMap[index] = node;
            } else {
                slot = node.Value;
                inflightOrder.Remove(node);
                inflightOrder.AddLast(node);
            }

            if (!string.IsNullOrEmpty(name)) {
                int rem = 128 - slot.NameBuilder.Length;
                if (rem > 0)
                    slot.NameBuilder.Append(name.Length <= rem ? name : name.Substring(0, rem));
            }

            if (chunk.Length > 0) {
                if (!slot.Overflowed) {
                    if (slot.ArgChars + chunk.Length <= config.MaxToolBytes) {
                        slot.ArgBuilder.Append(chunk);
                        slot.ArgChars += chunk.Length;
                    } else {
                        slot.Overflowed = true;
                        HashFeed(slot.OverflowHasher, SafeUtf8.GetBytes(slot.ArgBuilder.ToString()));
                        HashFeed(slot.OverflowHasher, SafeUtf8.GetBytes(chunk));
                        slot.ArgBuilder.Clear();
                        slot.ArgChars = 0;
                    }
                } else {
                    HashFeed(slot.OverflowHasher, SafeUtf8.GetBytes(chunk));
                }
            }

            return null;
        }

        internal M7LoopBreakerEvent FeedToolCallDeltaBytes(int index, string name = null, byte[] argumentsBytes = null)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index), "tool call index must be non-negative.");

            byte[] raw = argumentsBytes ?? Array.Empty<byte>();
            LinkedListNode<InflightToolSlot> node;
            if (!inflightMap.TryGetValue(index, out node)) {
                var initEv = FeedToolCallDelta(index, name, "");
                if (initEv != null) return initEv;
                node = inflightMap[index];
                name = null;
            }

            string decoded = DecodeIncremental(node.Value.Utf8Decoder, raw, final: false);
            int decLen = SafeUtf8.GetByteCount(decoded);
            var ev = FeedToolCallDelta(index, name, decoded);
            bytesProcessed += raw.Length - decLen;
            return ev;
        }

        internal M7LoopBreakerEvent FinalizeToolCall(int index)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;

            LinkedListNode<InflightToolSlot> node;
            if (!inflightMap.TryGetValue(index, out node))
                return null;
            inflightMap.Remove(index);
            inflightOrder.Remove(node);
            var slot = node.Value;

            string tail = DecodeIncremental(slot.Utf8Decoder, Array.Empty<byte>(), final: true);
            string name = slot.NameBuilder.ToString().Trim();
            if (name.Length == 0) name = "unknown_tool";

            if (slot.Overflowed) {
                if (tail.Length > 0)
                    HashFeed(slot.OverflowHasher, SafeUtf8.GetBytes(tail));
                slot.OverflowHasher.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                byte[] inner = slot.OverflowHasher.Hash;
                slot.DisposeHasher();
                byte[] prefix = SafeUtf8.GetBytes(name.ToLowerInvariant() + ":overflow:");
                byte[] combined = new byte[prefix.Length + inner.Length];
                Buffer.BlockCopy(prefix, 0, combined, 0, prefix.Length);
                Buffer.BlockCopy(inner, 0, combined, prefix.Length, inner.Length);
                return PushToolDigest(ComputeSha256(combined), name);
            }

            slot.DisposeHasher();
            string argsStr = slot.ArgBuilder.ToString() + tail;
            return RecordToolCall(name, argsStr);
        }

        internal M7LoopBreakerEvent FinalizeToolCalls()
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;

            var indices = new List<int>(inflightOrder.Count);
            foreach (var slot in inflightOrder)
                indices.Add(slot.Index);
            for (int i = 0; i < indices.Count; i++) {
                var ev = FinalizeToolCall(indices[i]);
                if (ev != null) return ev;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Reasoning (<think> / <|channel|>thought / reasoning_content) n-gram loop detection
        // ------------------------------------------------------------------

        internal M7LoopBreakerEvent FeedReasoningBytes(byte[] chunk, bool final = false)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            byte[] data = chunk ?? Array.Empty<byte>();
            bytesProcessed += data.Length;
            string text = DecodeIncremental(utf8Decoder, data, final);
            return FeedReasoningDelta(text);
        }

        internal M7LoopBreakerEvent FeedReasoningDelta(string text)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            if (string.IsNullOrEmpty(text)) return null;

            // Strip explicit Gemma 4 thought-channel control markers if passed inline so they do not skew n-grams.
            string cleaned = text;
            if (cleaned.IndexOf("channel", StringComparison.OrdinalIgnoreCase) >= 0) {
                cleaned = cleaned
                    .Replace(M7Constants.Gemma4ThoughtChannelOpen, " ")
                    .Replace(M7Constants.Gemma4ThoughtChannelOpenAlt, " ")
                    .Replace(M7Constants.Gemma4ChannelClose, " ");
            }

            for (int i = 0; i < cleaned.Length; i++) {
                var ev = FeedReasoningChar(cleaned[i]);
                if (ev != null) return ev;
            }
            return null;
        }

        M7LoopBreakerEvent FeedReasoningChar(char ch)
        {
            if (IsCjkChar(ch)) {
                var ev = FlushReasoningToken();
                if (ev != null) return ev;
                tokBuf.Append(ch);
                return FlushReasoningToken();
            }

            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '\'') {
                tokBuf.Append(ch);
                if (tokBuf.Length >= config.MaxTokenChars)
                    return FlushReasoningToken();
                return null;
            }

            return FlushReasoningToken();
        }

        M7LoopBreakerEvent FlushReasoningToken()
        {
            if (tokBuf.Length == 0) return null;
            string tok = tokBuf.ToString().ToLowerInvariant();
            tokBuf.Clear();

            byte[] tokDigest = ComputeSha256(SafeUtf8.GetBytes(tok));
            ulong tokHash = BitConverter.ToUInt64(tokDigest, 0);
            while (ngramRing.Count >= config.ReasoningNgramSize)
                ngramRing.Dequeue();
            ngramRing.Enqueue(tokHash);
            reasoningTokens++;

            int n = config.ReasoningNgramSize;
            if (ngramRing.Count < n) return null;

            byte[] packed = new byte[n * 8];
            int idx = 0;
            foreach (ulong h in ngramRing) {
                Buffer.BlockCopy(BitConverter.GetBytes(h), 0, packed, idx * 8, 8);
                idx++;
            }
            byte[] fullDigest = ComputeSha256(packed);
            byte[] ng16 = new byte[16];
            Buffer.BlockCopy(fullDigest, 0, ng16, 0, 16);
            var key = new ByteDigest16(ng16);

            int count;
            LinkedListNode<NgramEntry> node;
            if (ngramMap.TryGetValue(key, out node)) {
                node.Value.Count++;
                count = node.Value.Count;
                ngramOrder.Remove(node);
                ngramOrder.AddLast(node);
            } else {
                var entry = new NgramEntry { Key = key, Count = 1 };
                node = ngramOrder.AddLast(entry);
                ngramMap[key] = node;
                count = 1;
                while (ngramOrder.Count > config.ReasoningWindowNgrams) {
                    var oldest = ngramOrder.First;
                    ngramOrder.RemoveFirst();
                    ngramMap.Remove(oldest.Value.Key);
                }
            }

            if (count >= config.ReasoningNgramRepeatThreshold) {
                return Trip(
                    M7StopReason.LoopBreakerReasoningRepeat,
                    ng16,
                    null,
                    count,
                    0,
                    reasoningTokens);
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Raw byte / text streaming FSM (<think>, <|channel|>thought, <tool_call>)
        // ------------------------------------------------------------------

        internal M7LoopBreakerEvent FeedBytes(byte[] chunk, bool final = false)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            byte[] data = chunk ?? Array.Empty<byte>();
            bytesProcessed += data.Length;
            string text = DecodeIncremental(utf8Decoder, data, final);
            return FeedTextInternal(text, countBytes: false);
        }

        internal M7LoopBreakerEvent FeedText(string text)
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;
            if (string.IsNullOrEmpty(text)) return null;
            return FeedTextInternal(text, countBytes: true);
        }

        internal M7LoopBreakerEvent Flush()
        {
            if (!config.Enabled) return null;
            if (triggeredEvent != null) return triggeredEvent;

            string tail = DecodeIncremental(utf8Decoder, Array.Empty<byte>(), final: true);
            if (tail.Length > 0) {
                var ev = FeedTextInternal(tail, countBytes: false);
                if (ev != null) return ev;
            }
            if (pendingTag.Length > 0) {
                string pt = pendingTag;
                pendingTag = "";
                var ev = EmitPayload(pt);
                if (ev != null) return ev;
            }
            if (state == StreamState.InThink) {
                var ev = FlushReasoningToken();
                if (ev != null) return ev;
            }
            return FinalizeToolCalls();
        }

        M7LoopBreakerEvent EmitPayload(string data)
        {
            if (string.IsNullOrEmpty(data)) return null;
            if (state == StreamState.InThink)
                return FeedReasoningDelta(data);
            if (state == StreamState.InToolCall) {
                if (!toolBufOverflowed) {
                    if (toolBuf.Length + data.Length <= config.MaxToolBytes) {
                        toolBuf.Append(data);
                    } else {
                        toolBufOverflowed = true;
                        HashFeed(toolOverflowHasher, SafeUtf8.GetBytes(toolBuf.ToString()));
                        HashFeed(toolOverflowHasher, SafeUtf8.GetBytes(data));
                        toolBuf.Clear();
                    }
                } else {
                    HashFeed(toolOverflowHasher, SafeUtf8.GetBytes(data));
                }
            }
            return null;
        }

        M7LoopBreakerEvent CompleteXmlToolCall()
        {
            if (toolBufOverflowed) {
                toolOverflowHasher.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                byte[] inner = toolOverflowHasher.Hash;
                toolOverflowHasher.Dispose();
                toolOverflowHasher = SHA256.Create();
                toolBufOverflowed = false;
                byte[] prefix = SafeUtf8.GetBytes("xml:overflow:");
                byte[] combined = new byte[prefix.Length + inner.Length];
                Buffer.BlockCopy(prefix, 0, combined, 0, prefix.Length);
                Buffer.BlockCopy(inner, 0, combined, prefix.Length, inner.Length);
                return PushToolDigest(ComputeSha256(combined), "<xml_tool_overflow>");
            }

            string raw = toolBuf.ToString().Trim();
            toolBuf.Clear();
            if (raw.Length == 0) return null;

            object parsed;
            bool ok = M7MiniJson.TryParse(raw, config.MaxJsonDepth + 4, out parsed);
            if (!ok)
                return RecordToolCall("<malformed_tool_call>", raw);

            var dict = parsed as Dictionary<string, object>;
            if (dict != null) {
                object nameObj;
                if (!dict.TryGetValue("name", out nameObj) || nameObj == null || string.IsNullOrEmpty(Convert.ToString(nameObj, CultureInfo.InvariantCulture))) {
                    if (!dict.TryGetValue("tool", out nameObj) || nameObj == null || string.IsNullOrEmpty(Convert.ToString(nameObj, CultureInfo.InvariantCulture)))
                        nameObj = "<unnamed_tool>";
                }
                string name = Convert.ToString(nameObj, CultureInfo.InvariantCulture);

                object argsObj;
                if (!dict.TryGetValue("arguments", out argsObj)) {
                    if (!dict.TryGetValue("parameters", out argsObj)) {
                        if (!dict.TryGetValue("args", out argsObj))
                            argsObj = new Dictionary<string, object>(StringComparer.Ordinal);
                    }
                }
                return RecordToolCall(name, argsObj);
            }

            return RecordToolCall("<non_object_tool_call>", parsed);
        }

        M7LoopBreakerEvent FeedTextInternal(string text, bool countBytes)
        {
            if (countBytes)
                bytesProcessed += SafeUtf8.GetByteCount(text);

            int i = 0;
            int length = text.Length;
            while (i < length) {
                if (pendingTag.Length == 0) {
                    int lt = text.IndexOf('<', i);
                    if (lt < 0) {
                        var ev = EmitPayload(text.Substring(i));
                        if (ev != null) return ev;
                        break;
                    }
                    if (lt > i) {
                        var ev = EmitPayload(text.Substring(i, lt - i));
                        if (ev != null) return ev;
                    }
                    pendingTag = "<";
                    i = lt + 1;
                    if (i >= length) break;
                }

                char ch = text[i++];
                string cand = pendingTag + ch;
                string candLow = cand.ToLowerInvariant();

                string[] tags = state == StreamState.Normal
                    ? NormalTags
                    : (state == StreamState.InThink ? ThinkTags : ToolTags);

                bool exact = false;
                for (int t = 0; t < tags.Length; t++) {
                    if (string.Equals(tags[t], candLow, StringComparison.Ordinal)) {
                        exact = true;
                        break;
                    }
                }

                if (exact) {
                    pendingTag = "";
                    if (candLow == TagThinkOpen ||
                        candLow == M7Constants.Gemma4ThoughtChannelOpen ||
                        candLow == M7Constants.Gemma4ThoughtChannelOpenAlt) {
                        state = StreamState.InThink;
                        tokBuf.Clear();
                    } else if (candLow == TagThinkClose || candLow == M7Constants.Gemma4ChannelClose) {
                        var ev = FlushReasoningToken();
                        state = StreamState.Normal;
                        if (ev != null) return ev;
                    } else if (candLow == TagToolOpen) {
                        state = StreamState.InToolCall;
                        toolBuf.Clear();
                        toolBufOverflowed = false;
                        toolOverflowHasher.Dispose();
                        toolOverflowHasher = SHA256.Create();
                    } else if (candLow == TagToolClose) {
                        state = StreamState.Normal;
                        var ev = CompleteXmlToolCall();
                        if (ev != null) return ev;
                    }
                    continue;
                }

                bool prefix = false;
                if (cand.Length < MaxTagLen) {
                    for (int t = 0; t < tags.Length; t++) {
                        if (tags[t].StartsWith(candLow, StringComparison.Ordinal)) {
                            prefix = true;
                            break;
                        }
                    }
                }

                if (prefix) {
                    pendingTag = cand;
                } else if (ch == '<') {
                    string prev = pendingTag;
                    pendingTag = "<";
                    var ev = EmitPayload(prev);
                    if (ev != null) return ev;
                } else {
                    pendingTag = "";
                    var ev = EmitPayload(cand);
                    if (ev != null) return ev;
                }
            }
            return null;
        }

        internal M7MemoryStats GetMemoryStats()
        {
            int inflightChars = 0;
            foreach (var slot in inflightOrder)
                inflightChars += slot.ArgChars;
            return new M7MemoryStats {
                ToolWindowLen = toolWindow.Count,
                ToolBufChars = toolBuf.Length,
                InflightSlots = inflightOrder.Count,
                InflightChars = inflightChars,
                NgramRingLen = ngramRing.Count,
                NgramMapLen = ngramOrder.Count,
                TokBufChars = tokBuf.Length,
                PendingTagChars = pendingTag.Length
            };
        }

        // ------------------------------------------------------------------
        // Canonical JSON digesting
        // ------------------------------------------------------------------

        static byte[] ComputeCanonicalToolDigest(
            string name,
            object arguments,
            bool normalize,
            HashSet<string> ignoredKeys,
            int maxToolBytes,
            int maxDepth)
        {
            string normName = normalize ? name.Trim().ToLowerInvariant() : name;
            object parsedArgs = arguments;
            bool rawFallback = false;

            byte[] argBytes = arguments as byte[];
            if (argBytes != null) {
                int take = Math.Min(argBytes.Length, maxToolBytes);
                string rawText = SafeUtf8.GetString(argBytes, 0, take);
                object parsed;
                if (M7MiniJson.TryParse(rawText, maxDepth + 4, out parsed))
                    parsedArgs = parsed;
                else {
                    parsedArgs = normalize ? WsCollapseRegex.Replace(rawText.Trim(), " ") : rawText;
                    rawFallback = true;
                }
            } else if (arguments is string argStr) {
                string clipped = argStr.Length > maxToolBytes ? argStr.Substring(0, maxToolBytes) : argStr;
                object parsed;
                if (M7MiniJson.TryParse(clipped, maxDepth + 4, out parsed))
                    parsedArgs = parsed;
                else {
                    parsedArgs = normalize ? WsCollapseRegex.Replace(clipped.Trim(), " ") : clipped;
                    rawFallback = true;
                }
            }

            byte[] payload;
            if (!rawFallback) {
                object canonArgs = CanonicalizeObj(parsedArgs, normalize, ignoredKeys, 0, maxDepth);
                var wrapper = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["arguments"] = canonArgs,
                    ["name"] = normName
                };
                string json = M7MiniJson.SerializeCanonical(wrapper);
                payload = SafeUtf8.GetBytes(json);
            } else {
                payload = SafeUtf8.GetBytes(normName + ":raw:" + Convert.ToString(parsedArgs, CultureInfo.InvariantCulture));
            }

            int cap = maxToolBytes * 2;
            if (payload.Length > cap) {
                byte[] trimmed = new byte[cap];
                Buffer.BlockCopy(payload, 0, trimmed, 0, cap);
                payload = trimmed;
            }
            return ComputeSha256(payload);
        }

        static object CanonicalizeObj(
            object obj,
            bool normalize,
            HashSet<string> ignoredKeys,
            int depth,
            int maxDepth)
        {
            if (depth >= maxDepth)
                return "<max_depth>";
            if (obj == null) return null;

            var dict = obj as IDictionary<string, object>;
            if (dict != null) {
                var sorted = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var kv in dict) {
                    string k = kv.Key ?? "";
                    if (normalize && ignoredKeys != null && ignoredKeys.Contains(k))
                        continue;
                    sorted[k] = CanonicalizeObj(kv.Value, normalize, ignoredKeys, depth + 1, maxDepth);
                }
                return sorted;
            }

            var list = obj as IList<object>;
            if (list != null) {
                var outList = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    outList.Add(CanonicalizeObj(list[i], normalize, ignoredKeys, depth + 1, maxDepth));
                return outList;
            }

            var str = obj as string;
            if (str != null)
                return normalize ? WsCollapseRegex.Replace(str.Trim(), " ") : str;

            return obj;
        }

        static string DecodeIncremental(Decoder decoder, byte[] raw, bool final)
        {
            if (raw.Length == 0 && !final) return "";
            int maxChars = decoder.GetCharCount(raw, 0, raw.Length, final);
            if (maxChars == 0) return "";
            char[] chars = new char[maxChars];
            int count = decoder.GetChars(raw, 0, raw.Length, chars, 0, final);
            return new string(chars, 0, count);
        }

        static void HashFeed(SHA256 sha, byte[] data)
        {
            if (data != null && data.Length > 0)
                sha.TransformBlock(data, 0, data.Length, null, 0);
        }

        static byte[] ComputeSha256(byte[] data)
        {
            using (var sha = SHA256.Create()) {
                return sha.ComputeHash(data ?? Array.Empty<byte>());
            }
        }

        static byte[] ComputeHmacSha256(byte[] key, byte[] data)
        {
            using (var hmac = new HMACSHA256(key)) {
                return hmac.ComputeHash(data ?? Array.Empty<byte>());
            }
        }

        static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        static string ToLowerHex(byte[] bytes, int offset, int count)
        {
            const string hex = "0123456789abcdef";
            char[] c = new char[count * 2];
            for (int i = 0; i < count; i++) {
                byte v = bytes[offset + i];
                c[i * 2] = hex[v >> 4];
                c[i * 2 + 1] = hex[v & 0xF];
            }
            return new string(c);
        }
    }

    // Minimal depth-capped JSON parser & canonical serializer (pure C# 7.3).
    internal static class M7MiniJson
    {
        internal static bool TryParse(string json, int maxDepth, out object value)
        {
            value = null;
            if (string.IsNullOrEmpty(json)) return false;
            var p = new Parser(json, maxDepth);
            try {
                p.SkipWs();
                value = p.ParseValue(0);
                p.SkipWs();
                return p.AtEnd && !p.HitError;
            } catch {
                value = null;
                return false;
            }
        }

        internal static string SerializeCanonical(object obj)
        {
            var sb = new StringBuilder();
            WriteValue(sb, obj);
            return sb.ToString();
        }

        static void WriteValue(StringBuilder sb, object obj)
        {
            if (obj == null) { sb.Append("null"); return; }
            if (obj is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (obj is string s) { WriteString(sb, s); return; }
            if (obj is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
            if (obj is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
            if (obj is double d) {
                if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
                else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (obj is float f) {
                if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
                else sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (obj is decimal dec) { sb.Append(dec.ToString(CultureInfo.InvariantCulture)); return; }

            var dict = obj as IDictionary<string, object>;
            if (dict != null) {
                var keys = dict.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
                sb.Append('{');
                for (int idx = 0; idx < keys.Length; idx++) {
                    if (idx > 0) sb.Append(',');
                    WriteString(sb, keys[idx]);
                    sb.Append(':');
                    WriteValue(sb, dict[keys[idx]]);
                }
                sb.Append('}');
                return;
            }

            var list = obj as IList<object>;
            if (list != null) {
                sb.Append('[');
                for (int idx = 0; idx < list.Count; idx++) {
                    if (idx > 0) sb.Append(',');
                    WriteValue(sb, list[idx]);
                }
                sb.Append(']');
                return;
            }

            WriteString(sb, Convert.ToString(obj, CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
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
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        sealed class Parser
        {
            readonly string text;
            readonly int maxDepth;
            int pos;
            internal bool HitError;
            internal bool AtEnd => pos >= text.Length;

            internal Parser(string text, int maxDepth)
            {
                this.text = text;
                this.maxDepth = Math.Max(2, maxDepth);
            }

            internal void SkipWs()
            {
                while (pos < text.Length) {
                    char c = text[pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                    else break;
                }
            }

            internal object ParseValue(int depth)
            {
                if (depth > maxDepth || pos >= text.Length) { HitError = true; return null; }
                SkipWs();
                if (pos >= text.Length) { HitError = true; return null; }
                char c = text[pos];
                if (c == '{') return ParseObject(depth + 1);
                if (c == '[') return ParseArray(depth + 1);
                if (c == '"') return ParseString();
                if (c == 't') return ExpectLiteral("true", true);
                if (c == 'f') return ExpectLiteral("false", false);
                if (c == 'n') return ExpectLiteral("null", null);
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                HitError = true;
                return null;
            }

            object ExpectLiteral(string lit, object val)
            {
                if (pos + lit.Length > text.Length) { HitError = true; return null; }
                for (int i = 0; i < lit.Length; i++) {
                    if (text[pos + i] != lit[i]) { HitError = true; return null; }
                }
                pos += lit.Length;
                return val;
            }

            Dictionary<string, object> ParseObject(int depth)
            {
                if (depth > maxDepth) { HitError = true; return null; }
                pos++; // '{'
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs();
                if (pos < text.Length && text[pos] == '}') { pos++; return dict; }
                while (!HitError) {
                    SkipWs();
                    if (pos >= text.Length || text[pos] != '"') { HitError = true; return null; }
                    string key = ParseString();
                    if (HitError) return null;
                    SkipWs();
                    if (pos >= text.Length || text[pos] != ':') { HitError = true; return null; }
                    pos++;
                    object val = ParseValue(depth);
                    if (HitError) return null;
                    dict[key] = val;
                    SkipWs();
                    if (pos >= text.Length) { HitError = true; return null; }
                    if (text[pos] == '}') { pos++; return dict; }
                    if (text[pos] != ',') { HitError = true; return null; }
                    pos++;
                }
                return null;
            }

            List<object> ParseArray(int depth)
            {
                if (depth > maxDepth) { HitError = true; return null; }
                pos++; // '['
                var list = new List<object>();
                SkipWs();
                if (pos < text.Length && text[pos] == ']') { pos++; return list; }
                while (!HitError) {
                    object val = ParseValue(depth);
                    if (HitError) return null;
                    list.Add(val);
                    SkipWs();
                    if (pos >= text.Length) { HitError = true; return null; }
                    if (text[pos] == ']') { pos++; return list; }
                    if (text[pos] != ',') { HitError = true; return null; }
                    pos++;
                }
                return null;
            }

            string ParseString()
            {
                if (pos >= text.Length || text[pos] != '"') { HitError = true; return ""; }
                pos++;
                var sb = new StringBuilder();
                while (pos < text.Length) {
                    char c = text[pos++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) { HitError = true; return ""; }
                    if (c == '\\') {
                        if (pos >= text.Length) { HitError = true; return ""; }
                        char esc = text[pos++];
                        switch (esc) {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (pos + 4 > text.Length) { HitError = true; return ""; }
                                int code;
                                if (!int.TryParse(text.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) {
                                    HitError = true;
                                    return "";
                                }
                                sb.Append((char)code);
                                pos += 4;
                                break;
                            default:
                                HitError = true;
                                return "";
                        }
                    } else {
                        sb.Append(c);
                    }
                }
                HitError = true;
                return "";
            }

            object ParseNumber()
            {
                int start = pos;
                bool isFloat = false;
                if (pos < text.Length && text[pos] == '-') pos++;
                if (pos >= text.Length || text[pos] < '0' || text[pos] > '9') { HitError = true; return null; }
                if (text[pos] == '0') pos++;
                else { while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++; }
                if (pos < text.Length && text[pos] == '.') {
                    isFloat = true;
                    pos++;
                    if (pos >= text.Length || text[pos] < '0' || text[pos] > '9') { HitError = true; return null; }
                    while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
                }
                if (pos < text.Length && (text[pos] == 'e' || text[pos] == 'E')) {
                    isFloat = true;
                    pos++;
                    if (pos < text.Length && (text[pos] == '+' || text[pos] == '-')) pos++;
                    if (pos >= text.Length || text[pos] < '0' || text[pos] > '9') { HitError = true; return null; }
                    while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
                }
                string slice = text.Substring(start, pos - start);
                if (!isFloat) {
                    long lv;
                    if (long.TryParse(slice, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out lv))
                        return lv;
                }
                double dv;
                if (double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out dv) &&
                    !double.IsNaN(dv) && !double.IsInfinity(dv))
                    return dv;
                HitError = true;
                return null;
            }
        }
    }

    // =========================================================================
    // M7 Tier-1 Preset Manifest Models & Fail-Closed Offline Verifier
    // =========================================================================

    internal sealed class M7FilePin
    {
        internal string Role { get; set; } = "";
        internal string Rfilename { get; set; } = "";
        internal long Bytes { get; set; }
        internal double Gib { get; set; }
        internal double GbSi { get; set; }
        internal string Sha256 { get; set; } = "";
    }

    internal sealed class M7RepoPin
    {
        internal string Role { get; set; } = "";
        internal string RepoId { get; set; } = "";
        internal string CanonicalId { get; set; } = "";
        internal string VerificationStatus { get; set; } = "VERIFIED_LIVE";
        internal string CommitSha { get; set; } = "";
        internal bool Gated { get; set; }
        internal string CardLicense { get; set; } = "";
        internal string CardLicenseName { get; set; }
        internal string GgufArchObserved { get; set; } = "";
        internal M7FilePin[] Files { get; set; } = Array.Empty<M7FilePin>();
    }

    internal sealed class M7AutoFetchTarget
    {
        internal string Role { get; set; } = "";
        internal string RepoId { get; set; } = "";
        internal string Rfilename { get; set; } = "";
    }

    internal sealed class M7ModalitiesInfo
    {
        internal bool TextIn { get; set; } = true;
        internal bool TextOut { get; set; } = true;
        internal bool VisionIn { get; set; }
        internal bool AudioIn { get; set; }
        internal bool AudioOut { get; set; }
        internal bool ConfigHasNonNullAudioConfig { get; set; }
    }

    internal sealed class M7LicenseInfo
    {
        internal string EffectiveLicense { get; set; } = "";
        internal string CardLicenseName { get; set; }
        internal bool CommercialOk { get; set; } = true;
        internal string UsagePolicyFile { get; set; }
    }

    internal sealed class M7SamplingInfo
    {
        internal double Temperature { get; set; } = 1.0;
        internal double RepeatPenalty { get; set; } = 1.0;
        internal bool PreserveThinking { get; set; } = true;
    }

    internal sealed class M7LoopBreakerPresetPolicy
    {
        internal bool Enabled { get; set; } = true;
        internal int MaxToolRepeats { get; set; } = 3;
        internal int MaxToolCycleRepeats { get; set; } = 3;
        internal int MaxCycleLen { get; set; } = 4;
        internal int ToolWindowSize { get; set; } = 16;
        internal bool NormalizeNearIdentical { get; set; } = true;
        internal int ReasoningNgramSize { get; set; } = 8;
        internal int ReasoningNgramRepeatThreshold { get; set; } = 5;
        internal int ReasoningWindowNgrams { get; set; } = 512;
        internal bool PreserveThinking { get; set; } = true;
    }

    internal sealed class M7SkuMeasurementRow
    {
        internal object BalancedTokS { get; set; } = "N/A";
        internal object LosslessTokS { get; set; } = "N/A";
        internal object PrefillTokS { get; set; } = "N/A";
        internal bool IsSiliconVerified { get; set; }
        internal string ReceiptRef { get; set; }
    }

    internal sealed class M7UnverifiedEndpoint
    {
        internal string Url { get; set; } = "";
        internal int HttpStatus { get; set; }
        internal string AuditLabel { get; set; } = "[UNVERIFIED]";
    }

    internal sealed class M7Tier1Preset
    {
        internal string Id { get; set; } = "";
        internal string Family { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string EngineArch { get; set; } = "";
        internal string[] EngineArchAliases { get; set; } = Array.Empty<string>();
        internal M7ModalitiesInfo Modalities { get; set; } = new M7ModalitiesInfo();
        internal M7LicenseInfo License { get; set; } = new M7LicenseInfo();
        internal M7SamplingInfo Sampling { get; set; } = new M7SamplingInfo();
        internal M7RepoPin[] Repos { get; set; } = Array.Empty<M7RepoPin>();
        internal M7AutoFetchTarget[] AutoFetch { get; set; } = Array.Empty<M7AutoFetchTarget>();
        internal M7LoopBreakerPresetPolicy LoopBreaker { get; set; } = new M7LoopBreakerPresetPolicy();
        internal Dictionary<string, M7SkuMeasurementRow> SkuMeasurements { get; set; } =
            new Dictionary<string, M7SkuMeasurementRow>(StringComparer.Ordinal);
    }

    internal sealed class M7PresetManifest
    {
        internal string SchemaVersion { get; set; } = M7Constants.SchemaVersion;
        internal bool PreserveThinkingDefault { get; set; } = true;
        internal M7UnverifiedEndpoint[] UnverifiedEndpoints { get; set; } = Array.Empty<M7UnverifiedEndpoint>();
        internal M7Tier1Preset[] Presets { get; set; } = Array.Empty<M7Tier1Preset>();
    }

    internal sealed class M7VerificationResult
    {
        internal bool Passed { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal int PresetCount { get; set; }
        internal int RepoCount { get; set; }
        internal int FileCount { get; set; }
    }

    internal static class M7Tier1PresetVerifier
    {
        static readonly Regex Sha256Regex = new Regex(@"^[0-9a-f]{64}$", RegexOptions.Compiled);
        static readonly Regex CommitRegex = new Regex(@"^[0-9a-f]{40}$", RegexOptions.Compiled);
        static readonly Regex DrivePrefixRegex = new Regex(@"^[A-Za-z]:", RegexOptions.Compiled);
        static readonly HashSet<char> WindowsIllegalChars = new HashSet<char>("<>:\"|?*");

        internal static bool IsSafeRfilename(string fn)
        {
            if (string.IsNullOrEmpty(fn)) return false;
            if (!string.Equals(fn, fn.Trim(), StringComparison.Ordinal)) return false;
            if (fn.StartsWith("/", StringComparison.Ordinal) || fn.EndsWith("/", StringComparison.Ordinal)) return false;
            if (fn.IndexOf('\\') >= 0 || fn.IndexOf(':') >= 0) return false;
            if (DrivePrefixRegex.IsMatch(fn)) return false;

            for (int i = 0; i < fn.Length; i++) {
                char ch = fn[i];
                if (ch < 0x20 || ch == 0x7F || WindowsIllegalChars.Contains(ch))
                    return false;
            }

            string[] segs = fn.Split('/');
            for (int i = 0; i < segs.Length; i++) {
                string seg = segs[i];
                if (seg.Length == 0 || seg == "." || seg == "..") return false;
                if (!string.Equals(seg, seg.Trim(), StringComparison.Ordinal)) return false;
                if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal)) return false;
                int dot = seg.IndexOf('.');
                string stem = (dot >= 0 ? seg.Substring(0, dot) : seg).TrimEnd(' ').ToUpperInvariant();
                if (M7Constants.WindowsReservedNames.Contains(stem))
                    return false;
            }
            return true;
        }

        internal static M7VerificationResult VerifyPresetPolicy(M7Tier1Preset preset)
        {
            var errs = ValidatePresetOffline(preset);
            int repoCount = preset?.Repos?.Length ?? 0;
            int fileCount = 0;
            if (preset?.Repos != null) {
                for (int i = 0; i < preset.Repos.Length; i++)
                    fileCount += preset.Repos[i]?.Files?.Length ?? 0;
            }
            return new M7VerificationResult {
                Passed = errs.Count == 0,
                Errors = errs.ToArray(),
                PresetCount = preset == null ? 0 : 1,
                RepoCount = repoCount,
                FileCount = fileCount
            };
        }

        internal static M7VerificationResult VerifyManifestOffline(M7PresetManifest manifest)
        {
            var errs = new List<string>();
            int repoCount = 0;
            int fileCount = 0;

            if (manifest == null) {
                errs.Add("manifest is null");
                return new M7VerificationResult { Passed = false, Errors = errs.ToArray() };
            }

            if (!string.Equals(manifest.SchemaVersion, M7Constants.SchemaVersion, StringComparison.Ordinal))
                errs.Add("unexpected schema_version '" + (manifest.SchemaVersion ?? "<null>") + "' (expected '" + M7Constants.SchemaVersion + "')");
            if (!manifest.PreserveThinkingDefault)
                errs.Add("global_policies.preserve_thinking_default must be true");

            if (manifest.Presets == null || manifest.Presets.Length == 0) {
                errs.Add("manifest.presets must be a non-empty list");
                return new M7VerificationResult { Passed = false, Errors = errs.ToArray() };
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < manifest.Presets.Length; i++) {
                var p = manifest.Presets[i];
                string pid = p?.Id ?? "";
                if (seen.Contains(pid))
                    errs.Add("duplicate preset id: " + pid);
                seen.Add(pid);
                errs.AddRange(ValidatePresetOffline(p));
                if (p?.Repos != null) {
                    repoCount += p.Repos.Length;
                    for (int r = 0; r < p.Repos.Length; r++)
                        fileCount += p.Repos[r]?.Files?.Length ?? 0;
                }
            }

            for (int i = 0; i < M7Constants.RequiredPresetIds.Length; i++) {
                string req = M7Constants.RequiredPresetIds[i];
                if (!seen.Contains(req))
                    errs.Add("missing required M7 preset id '" + req + "'");
            }

            return new M7VerificationResult {
                Passed = errs.Count == 0,
                Errors = errs.ToArray(),
                PresetCount = manifest.Presets.Length,
                RepoCount = repoCount,
                FileCount = fileCount
            };
        }

        static List<string> ValidatePresetOffline(M7Tier1Preset preset)
        {
            var errs = new List<string>();
            if (preset == null) {
                errs.Add("<missing>: preset is null");
                return errs;
            }
            string pid = string.IsNullOrEmpty(preset.Id) ? "<missing>" : preset.Id;
            if (string.IsNullOrEmpty(preset.Id)) errs.Add(pid + ": missing required key 'id'");
            if (string.IsNullOrEmpty(preset.Family)) errs.Add(pid + ": missing required key 'family'");
            if (string.IsNullOrEmpty(preset.DisplayName)) errs.Add(pid + ": missing required key 'display_name'");
            if (string.IsNullOrEmpty(preset.EngineArch)) errs.Add(pid + ": missing required key 'engine_arch'");
            if (preset.EngineArchAliases == null) errs.Add(pid + ": missing required key 'engine_arch_aliases'");

            // Modalities & Gemma 4 audio-in boundary
            var mod = preset.Modalities;
            if (mod == null) {
                errs.Add(pid + ": missing required key 'modalities'");
            } else if (M7Constants.Gemma4AudioForbiddenIds.Contains(pid, StringComparer.Ordinal)) {
                if (mod.AudioIn || mod.AudioOut)
                    errs.Add(pid + ": Gemma 4 26B/31B MUST have audio_in=false and audio_out=false");
                if (mod.ConfigHasNonNullAudioConfig)
                    errs.Add(pid + ": conflicting audio_config evidence for non-audio Gemma 4 SKU");
            } else if (M7Constants.Gemma4AudioAllowedIds.Contains(pid, StringComparer.Ordinal)) {
                if (!mod.AudioIn)
                    errs.Add(pid + ": Gemma 4 E2B/E4B/12B expected audio_in=true");
                if (mod.AudioOut)
                    errs.Add(pid + ": Gemma 4 E2B/E4B/12B are input-only audio (audio_out must be false)");
            }

            // License guards
            var lic = preset.License;
            if (lic == null) {
                errs.Add(pid + ": missing required key 'license'");
            } else {
                string effLic = lic.EffectiveLicense ?? "";
                if (effLic.Length == 0)
                    errs.Add(pid + ": empty license.effective_license");
                if (effLic.IndexOf("non-commercial", StringComparison.OrdinalIgnoreCase) >= 0 && lic.CommercialOk)
                    errs.Add(pid + ": non-commercial license must set commercial_ok=false");
                if (pid == "qwen3.8-flash-next") {
                    if (string.Equals(effLic, "apache-2.0", StringComparison.OrdinalIgnoreCase) ||
                        effLic.IndexOf(M7Constants.Qwen38FlashNextLicense, StringComparison.OrdinalIgnoreCase) < 0)
                        errs.Add(pid + ": license MUST be qwen-community-1.0 (NOT Apache-2.0)");
                    if (!string.Equals(lic.CardLicenseName, M7Constants.Qwen38FlashNextLicense, StringComparison.Ordinal))
                        errs.Add(pid + ": card_license_name must be 'qwen-community-1.0'");
                }
                if (pid == "muse-glimmer-1.5-30b" && string.IsNullOrEmpty(lic.UsagePolicyFile))
                    errs.Add(pid + ": Muse Glimmer 1.5 must record Meta USAGE_POLICY.md");
            }

            // Sampling & preserve_thinking policy guards
            var samp = preset.Sampling;
            if (samp == null) {
                errs.Add(pid + ": missing required key 'sampling'");
            } else {
                if (!samp.PreserveThinking)
                    errs.Add(pid + ": sampling.preserve_thinking MUST be true");
                if (pid == "glm-4.7-flash") {
                    if (Math.Abs(samp.Temperature - 1.0) > 1e-12 || Math.Abs(samp.RepeatPenalty - 1.0) > 1e-12)
                        errs.Add(pid + ": GLM-4.7-Flash must pin temperature=1.0 and repeat_penalty=1.0");
                    var aliases = preset.EngineArchAliases ?? Array.Empty<string>();
                    if (!aliases.Contains("deepseek2", StringComparer.Ordinal) ||
                        !aliases.Contains("glm4moelite", StringComparer.Ordinal))
                        errs.Add(pid + ": GLM-4.7-Flash must declare both 'deepseek2' and 'glm4moelite' aliases");
                }
            }

            // Loop-breaker guards
            var lb = preset.LoopBreaker;
            if (lb == null) {
                errs.Add(pid + ": missing required key 'loop_breaker'");
            } else {
                if (!lb.Enabled)
                    errs.Add(pid + ": loop_breaker.enabled must be true for Tier-1 M7 presets");
                if (!lb.PreserveThinking)
                    errs.Add(pid + ": loop_breaker.preserve_thinking must be true");
                if (pid == "muse-glimmer-1.5-30b" && lb.MaxToolCycleRepeats > 2)
                    errs.Add(pid + ": Muse Glimmer 1.5 must enforce max_tool_cycle_repeats <= 2 (A-B-A-B guard)");
            }

            // Repo pins & auto_fetch integrity
            var repos = preset.Repos ?? Array.Empty<M7RepoPin>();
            if (repos.Length == 0)
                errs.Add(pid + ": repos must be a non-empty list");

            var aliasesSet = new HashSet<string>(preset.EngineArchAliases ?? Array.Empty<string>(), StringComparer.Ordinal);
            var fileIndex = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 0; r < repos.Length; r++) {
                var repo = repos[r];
                string rid = string.IsNullOrEmpty(repo?.RepoId) ? "<missing>" : repo.RepoId;
                if (repo == null) { errs.Add(pid + ": null repo entry"); continue; }
                if (!M7Constants.AllowedVerificationStates.Contains(repo.VerificationStatus ?? "", StringComparer.Ordinal))
                    errs.Add(pid + "/" + rid + ": invalid verification_status '" + (repo.VerificationStatus ?? "") + "'");
                if (string.IsNullOrEmpty(repo.CommitSha) || !CommitRegex.IsMatch(repo.CommitSha))
                    errs.Add(pid + "/" + rid + ": invalid commit_sha '" + (repo.CommitSha ?? "") + "'");
                if (string.IsNullOrEmpty(repo.CanonicalId))
                    errs.Add(pid + "/" + rid + ": missing canonical_id");
                if (!aliasesSet.Contains(repo.GgufArchObserved ?? ""))
                    errs.Add(pid + "/" + rid + ": observed gguf_arch '" + (repo.GgufArchObserved ?? "") + "' not in engine_arch_aliases");

                var files = repo.Files ?? Array.Empty<M7FilePin>();
                if (files.Length == 0)
                    errs.Add(pid + "/" + rid + ": files list cannot be empty");
                for (int f = 0; f < files.Length; f++) {
                    ValidateFilePin(rid, files[f], errs);
                    if (files[f] != null)
                        fileIndex.Add(rid + "\0" + (files[f].Rfilename ?? ""));
                }
            }

            var autoFetch = preset.AutoFetch ?? Array.Empty<M7AutoFetchTarget>();
            if (autoFetch.Length == 0) {
                errs.Add(pid + ": auto_fetch must be non-empty");
            } else {
                for (int i = 0; i < autoFetch.Length; i++) {
                    var af = autoFetch[i];
                    string pairKey = (af?.RepoId ?? "") + "\0" + (af?.Rfilename ?? "");
                    if (!fileIndex.Contains(pairKey))
                        errs.Add(pid + ": auto_fetch target (" + (af?.RepoId ?? "") + ", " + (af?.Rfilename ?? "") + ") is not pinned in repos[].files");
                }
            }

            // Anti-fabrication SKU honesty rule
            var metrics = preset.SkuMeasurements;
            for (int i = 0; i < M7Constants.RequiredSkus.Length; i++) {
                string sku = M7Constants.RequiredSkus[i];
                M7SkuMeasurementRow row;
                if (metrics == null || !metrics.TryGetValue(sku, out row) || row == null) {
                    errs.Add(pid + ": missing SKU measurement row '" + sku + "'");
                    continue;
                }
                if (row.IsSiliconVerified && string.IsNullOrEmpty(row.ReceiptRef))
                    errs.Add(pid + "/" + sku + ": is_silicon_verified=true requires non-empty receipt_ref");
                if (!row.IsSiliconVerified) {
                    if (!IsExactNa(row.BalancedTokS))
                        errs.Add(pid + "/" + sku + ".balanced_tok_s: unverified cell must be strictly 'N/A'");
                    if (!IsExactNa(row.LosslessTokS))
                        errs.Add(pid + "/" + sku + ".lossless_tok_s: unverified cell must be strictly 'N/A'");
                    if (!IsExactNa(row.PrefillTokS))
                        errs.Add(pid + "/" + sku + ".prefill_tok_s: unverified cell must be strictly 'N/A'");
                }
            }

            return errs;
        }

        static bool IsExactNa(object v) => v is string s && string.Equals(s, "N/A", StringComparison.Ordinal);

        static void ValidateFilePin(string rid, M7FilePin fobj, List<string> errs)
        {
            if (fobj == null) { errs.Add(rid + "/<missing>: file pin is null"); return; }
            string fn = fobj.Rfilename ?? "<missing>";
            if (!IsSafeRfilename(fobj.Rfilename))
                errs.Add(rid + "/" + fn + ": unsafe or missing rfilename");
            if (string.IsNullOrEmpty(fobj.Role))
                errs.Add(rid + "/" + fn + ": missing file role");
            if (fobj.Bytes <= 0L) {
                errs.Add(rid + "/" + fn + ": invalid byte size " + fobj.Bytes);
            } else {
                double expGib = Math.Round(fobj.Bytes / 1073741824.0, 4, MidpointRounding.ToEven);
                double expGb = Math.Round(fobj.Bytes / 1e9, 4, MidpointRounding.ToEven);
                if (Math.Abs(fobj.Gib - expGib) > 1e-12)
                    errs.Add(rid + "/" + fn + ": GiB math mismatch " + fobj.Gib.ToString(CultureInfo.InvariantCulture) + " != " + expGib.ToString(CultureInfo.InvariantCulture));
                if (Math.Abs(fobj.GbSi - expGb) > 1e-12)
                    errs.Add(rid + "/" + fn + ": GB(SI) math mismatch " + fobj.GbSi.ToString(CultureInfo.InvariantCulture) + " != " + expGb.ToString(CultureInfo.InvariantCulture));
            }
            if (string.IsNullOrEmpty(fobj.Sha256) || !Sha256Regex.IsMatch(fobj.Sha256))
                errs.Add(rid + "/" + fn + ": invalid SHA-256 '" + (fobj.Sha256 ?? "") + "'");
        }

        static Dictionary<string, M7SkuMeasurementRow> BuildAllUnverifiedSkus()
        {
            var dict = new Dictionary<string, M7SkuMeasurementRow>(StringComparer.Ordinal);
            for (int i = 0; i < M7Constants.RequiredSkus.Length; i++) {
                dict[M7Constants.RequiredSkus[i]] = new M7SkuMeasurementRow {
                    BalancedTokS = "N/A",
                    LosslessTokS = "N/A",
                    PrefillTokS = "N/A",
                    IsSiliconVerified = false,
                    ReceiptRef = null
                };
            }
            return dict;
        }

        static M7FilePin F(string role, string rfilename, long bytes, double gib, double gbSi, string sha256)
        {
            return new M7FilePin {
                Role = role,
                Rfilename = rfilename,
                Bytes = bytes,
                Gib = gib,
                GbSi = gbSi,
                Sha256 = sha256
            };
        }

        static M7AutoFetchTarget Af(string role, string repoId, string rfilename)
        {
            return new M7AutoFetchTarget { Role = role, RepoId = repoId, Rfilename = rfilename };
        }

        internal static M7Tier1Preset FindBuiltInPreset(string presetId)
        {
            if (string.IsNullOrEmpty(presetId)) return null;
            var manifest = GetBuiltInManifest();
            for (int i = 0; i < manifest.Presets.Length; i++) {
                if (string.Equals(manifest.Presets[i].Id, presetId, StringComparison.Ordinal))
                    return manifest.Presets[i];
            }
            return null;
        }

        internal static M7PresetManifest GetBuiltInManifest()
        {
            return new M7PresetManifest {
                SchemaVersion = M7Constants.SchemaVersion,
                PreserveThinkingDefault = true,
                UnverifiedEndpoints = new[] {
                    new M7UnverifiedEndpoint {
                        Url = M7Constants.OrnithUnverifiedLicenseUrl,
                        HttpStatus = 404,
                        AuditLabel = "[UNVERIFIED]"
                    }
                },
                Presets = new[] {
                    new M7Tier1Preset {
                        Id = "gemma4-e2b-it", Family = "gemma4", DisplayName = "Gemma 4 E2B IT (Audio/Vision In)",
                        EngineArch = "gemma4", EngineArchAliases = new[] { "gemma4" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true, AudioIn = true, AudioOut = false, ConfigHasNonNullAudioConfig = true },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "unsloth/gemma-4-E2B-it-qat-GGUF", "gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf"),
                            Af("mmproj", "unsloth/gemma-4-E2B-it-qat-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/gemma-4-E2B-it-qat-GGUF", "MTP/mtp-gemma-4-E2B-it-Q4_0.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/gemma-4-E2B-it-GGUF", CanonicalId = "unsloth/gemma-4-E2B-it-GGUF",
                                CommitSha = "0314792d7f1f7e229411f620751375812bb9faf2", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E2B-it-Q4_K_M.gguf", 3106738272L, 2.8934, 3.1067, "740185b21d22ceb83a11c3aa62ad5842ef32c70f6096d756bbee85a1e4ec34b8"),
                                    F("weights_alt", "gemma-4-E2B-it-UD-Q4_K_XL.gguf", 3184496736L, 2.9658, 3.1845, "b52f438017efaec5debf1c0d8be690571e212a07c312f1102bbce927258cfc32"),
                                    F("mmproj", "mmproj-F16.gguf", 985654080L, 0.918, 0.9857, "140be8d7849741f88c50757d529b84373ee8e27052cc2236855b537f4a8215fa"),
                                    F("drafter", "MTP/mtp-gemma-4-E2B-it-Q8_0.gguf", 97817664L, 0.0911, 0.0978, "9eba819938efccfd6044f8af84e3bbfddc639a2bcf32ebc36420e6a649191919")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_unsloth", RepoId = "unsloth/gemma-4-E2B-it-qat-GGUF", CanonicalId = "unsloth/gemma-4-E2B-it-qat-GGUF",
                                CommitSha = "66a399f68ddd113b06dff02fca9523e55465d11d", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E2B-it-qat-UD-Q4_K_XL.gguf", 2620370976L, 2.4404, 2.6204, "e531007218dfab990486a5de7676a6932d6ea8dea233d1f698d7c21cf8a16889"),
                                    F("mmproj", "mmproj-F16.gguf", 985654080L, 0.918, 0.9857, "13c8966d1635d02e6727f27402880614906fa291850c07feda18dbcddf2291b6"),
                                    F("drafter", "MTP/mtp-gemma-4-E2B-it-Q4_0.gguf", 59235648L, 0.0552, 0.0592, "586f2460b909008640981ec34060aa864e03c144fbabfb3173c4335087e4aae0")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_google", RepoId = "google/gemma-4-E2B-it-qat-q4_0-gguf", CanonicalId = "google/gemma-4-E2B-it-qat-q4_0-gguf",
                                CommitSha = "675cff42a74c774d6cb76f76d8eacb49b48c9b93", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E2B_q4_0-it.gguf", 3349516256L, 3.1195, 3.3495, "fa401b55b07ee70a54c6dae3903c783a6e65064312529ea57175cb5f8dec6634"),
                                    F("mmproj", "gemma-4-E2B-it-mmproj.gguf", 986833664L, 0.9191, 0.9868, "021059cce659fe7f9170d5599761d7bbaf644b798dab9503aca30dc43e6beb14")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "gemma4-e4b-it", Family = "gemma4", DisplayName = "Gemma 4 E4B IT (Audio/Vision In)",
                        EngineArch = "gemma4", EngineArchAliases = new[] { "gemma4" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true, AudioIn = true, AudioOut = false, ConfigHasNonNullAudioConfig = true },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "unsloth/gemma-4-E4B-it-qat-GGUF", "gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf"),
                            Af("mmproj", "unsloth/gemma-4-E4B-it-qat-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/gemma-4-E4B-it-qat-GGUF", "MTP/mtp-gemma-4-E4B-it-Q4_0.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/gemma-4-E4B-it-GGUF", CanonicalId = "unsloth/gemma-4-E4B-it-GGUF",
                                CommitSha = "bfc15c382204943c3a8fff0c750b94ae2364d7a3", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E4B-it-Q4_K_M.gguf", 4977171584L, 4.6354, 4.9772, "85a896a047553e842f25297ee5b031d64ff30147d9c4af17b1e4b394cd1fab87"),
                                    F("weights_alt", "gemma-4-E4B-it-UD-Q4_K_XL.gguf", 5126306944L, 4.7742, 5.1263, "3cf61de12daa015ee0f7b68e7b7c541405bf220e1e942bad8b47cab827d7df80"),
                                    F("mmproj", "mmproj-F16.gguf", 990372672L, 0.9224, 0.9904, "ddf46c21d7078e95338cfc22306b19b276a29a5ad089023449dd54d4b6170a51"),
                                    F("drafter", "MTP/mtp-gemma-4-E4B-it-Q8_0.gguf", 98653248L, 0.0919, 0.0987, "b6a723115efa510d3b3215db1e26790dae84cd08c2134a764f3d194f1f0c3376")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_unsloth", RepoId = "unsloth/gemma-4-E4B-it-qat-GGUF", CanonicalId = "unsloth/gemma-4-E4B-it-qat-GGUF",
                                CommitSha = "8c5a9e4fd5482e2be20fe0bf013b4c262a8f4265", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E4B-it-qat-UD-Q4_K_XL.gguf", 4215695776L, 3.9262, 4.2157, "df0fd4ee07072c607c29a0a1cb4f98918426cca12f45a2776bdd6ee6d09a4de3"),
                                    F("mmproj", "mmproj-F16.gguf", 990372672L, 0.9224, 0.9904, "6a255159ee4b01b304f633a57f017dd7d5a69d30fff52abb2614bf0813cef034"),
                                    F("drafter", "MTP/mtp-gemma-4-E4B-it-Q4_0.gguf", 59678016L, 0.0556, 0.0597, "423074e537504b4f9ec5eafed5c639fac82c96631626efccacdd3c4039b20605")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_google", RepoId = "google/gemma-4-E4B-it-qat-q4_0-gguf", CanonicalId = "google/gemma-4-E4B-it-qat-q4_0-gguf",
                                CommitSha = "4b4a2c1d584be7264f87aac328a1bc739ce81b6c", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-E4B_q4_0-it.gguf", 5154941280L, 4.8009, 5.1549, "676c35070db6dbe52f93e9c864ee0fba4eddea94b9c875d9cb10daff453fbaee"),
                                    F("mmproj", "gemma-4-E4B-it-mmproj.gguf", 991552256L, 0.9235, 0.9916, "7498a37cb619e55f2fcf87eb931f56e99389ed6d432e4c5c66110694c0d65578")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "gemma4-12b-it", Family = "gemma4", DisplayName = "Gemma 4 12B Unified (Encoder-Free Audio/Vision In)",
                        EngineArch = "gemma4", EngineArchAliases = new[] { "gemma4", "gemma4_unified" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true, AudioIn = true, AudioOut = false, ConfigHasNonNullAudioConfig = true },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "unsloth/gemma-4-12B-it-qat-GGUF", "gemma-4-12B-it-qat-UD-Q4_K_XL.gguf"),
                            Af("mmproj", "unsloth/gemma-4-12B-it-qat-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/gemma-4-12B-it-qat-GGUF", "MTP/mtp-gemma-4-12B-it-Q4_0.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/gemma-4-12b-it-GGUF", CanonicalId = "unsloth/gemma-4-12b-it-GGUF",
                                CommitSha = "fc034cfff751157913579611efad8462ac1be606", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-12b-it-Q4_K_M.gguf", 7121861440L, 6.6328, 7.1219, "0a270ec9fe6b34f4a0d33992b6135117b484ebc4766ab76b51d4ae8c457e4c42"),
                                    F("weights_alt", "gemma-4-12b-it-UD-Q4_K_XL.gguf", 7366423360L, 6.8605, 7.3664, "90fd944d227e9d9b68e7e2c7d5b57b79d4c66ed521b0919fbbd932cf834f6f8e"),
                                    F("mmproj", "mmproj-F16.gguf", 175115840L, 0.1631, 0.1751, "91f086971e56d7a7d8d39e271873fccdb49541bd259d6e02c401a4f1cb7a219e"),
                                    F("drafter", "MTP/mtp-gemma-4-12b-it-Q8_0.gguf", 465109248L, 0.4332, 0.4651, "145db9094bc0f85f1701e255a2ed216dcc9800fc8bc8631ad00905b456bd451b")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_unsloth", RepoId = "unsloth/gemma-4-12B-it-qat-GGUF", CanonicalId = "unsloth/gemma-4-12B-it-qat-GGUF",
                                CommitSha = "980b060c40a8539ac159e0501a3e0f66a6365af3", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-12B-it-qat-UD-Q4_K_XL.gguf", 6716356800L, 6.2551, 6.7164, "90fd44e29e0d7cffeb0fd00dc73cfdab9ed0b0e95306ecf7821ea634c940c370"),
                                    F("mmproj", "mmproj-F16.gguf", 175115840L, 0.1631, 0.1751, "ecc4e93128da8363b7dbf2193eab98cf1142353f52ceaa0c95c0872997aaadd3"),
                                    F("drafter", "MTP/mtp-gemma-4-12B-it-Q4_0.gguf", 253708800L, 0.2363, 0.2537, "fcb35dea42c71333db904cee11baac525c9ef872818ee3753f6cb156f3c6f4f6")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_google", RepoId = "google/gemma-4-12B-it-qat-q4_0-gguf", CanonicalId = "google/gemma-4-12B-it-qat-q4_0-gguf",
                                CommitSha = "29d097773436b69ff9feafd636ab4cf873786537", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-12b-it-qat-q4_0.gguf", 6975879296L, 6.4968, 6.9759, "93567e57a8fe10b23569b9d9ec38cd005deedf71e29477c421a4b83f418a538b"),
                                    F("mmproj", "mmproj-gemma-4-12b-it-qat-q4_0.gguf", 175115616L, 0.1631, 0.1751, "cb018338a7538a9814d994bfe54644c71eb7ed54e31eae2f721e45fd3c260da7")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "gemma4-26b-a4b-it", Family = "gemma4", DisplayName = "Gemma 4 26B-A4B IT (Text/Vision Only - No Audio)",
                        EngineArch = "gemma4", EngineArchAliases = new[] { "gemma4" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true, AudioIn = false, AudioOut = false, ConfigHasNonNullAudioConfig = false },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "unsloth/gemma-4-26B-A4B-it-qat-GGUF", "gemma-4-26B-A4B-it-qat-UD-Q4_K_XL.gguf"),
                            Af("mmproj", "unsloth/gemma-4-26B-A4B-it-qat-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/gemma-4-26B-A4B-it-qat-GGUF", "MTP/mtp-gemma-4-26B-A4B-it-Q4_0.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "qat_unsloth", RepoId = "unsloth/gemma-4-26B-A4B-it-qat-GGUF", CanonicalId = "unsloth/gemma-4-26B-A4B-it-qat-GGUF",
                                CommitSha = "7b92b5b28818151e8669af2e45e88d6086f490dd", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-26B-A4B-it-qat-UD-Q4_K_XL.gguf", M7Constants.Gemma426BQatUnslothBytes, 13.2705, 14.249, "a7c5bc715f5ff8e99a3e8901ce7d2b42b402c669bf24f7c5250747633d0f5891"),
                                    F("mmproj", "mmproj-F16.gguf", 1193058784L, 1.1111, 1.1931, "d00f211a7d4f7fb19bd9b75d8e9342eccffb5920b08fd9562167560fdfcc5dd1"),
                                    F("drafter", "MTP/mtp-gemma-4-26B-A4B-it-Q4_0.gguf", M7Constants.Gemma426BMtpQ4Bytes, 0.2346, 0.2519, "7272d97595f0d4c74bd7b623492b7dbdaafd8b7c72f329a8270ba4eca68f768a")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_google", RepoId = "google/gemma-4-26B-A4B-it-qat-q4_0-gguf", CanonicalId = "google/gemma-4-26B-A4B-it-qat-q4_0-gguf",
                                CommitSha = "d1c082be9cf3c8a514acf63b8761f4b41935842e", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-26B_q4_0-it.gguf", M7Constants.Gemma426BQatGoogleBytes, 13.4477, 14.4394, "3eca3b8f6d7baf218a7dd6bba5fb59a56ee25fe2d567b6f5f589b4f697eca51d"),
                                    F("mmproj", "gemma-4-26B-it-mmproj.gguf", 1194828160L, 1.1128, 1.1948, "a359953a076b877db30c31dbbb4c6d93b4a6e017ee5db5784247e4d4c0dd4f3b")
                                }
                            },
                            new M7RepoPin {
                                Role = "primary_non_qat", RepoId = "unsloth/gemma-4-26B-A4B-it-GGUF", CanonicalId = "unsloth/gemma-4-26B-A4B-it-GGUF",
                                CommitSha = "c099eb48e663fd284577b04978a94ffccb261841", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-26B-A4B-it-UD-Q4_K_XL.gguf", 17010980576L, 15.8427, 17.011, "ef728c8e0c337fd1067b947af006e38a9ef2419e56feced4fd29b4bf0636e30c"),
                                    F("weights_alt_mxfp4", "gemma-4-26B-A4B-it-MXFP4_MOE.gguf", 16551048928L, 15.4144, 16.551, "a8908250f2a72a5824382d488158f12b65effa24e6c6b1244e5b4818ac0a1459"),
                                    F("weights_alt_q8", "gemma-4-26B-A4B-it-UD-Q8_K_XL.gguf", 27636232928L, 25.7382, 27.6362, "d4bf9791d727d7b88aeea89aba309c68086a4d51cf337047c4e51dde7e243058"),
                                    F("mmproj", "mmproj-F16.gguf", 1193058784L, 1.1111, 1.1931, "418a6d8723067cd712235facbbc5cba6c8fbbd413fc1292d2aace5a027d5a42f"),
                                    F("drafter", "MTP/mtp-gemma-4-26B-A4B-it-Q8_0.gguf", 461766816L, 0.4301, 0.4618, "6326fb9f5e487aa8dcdd313a091e3c67724cb2a666ec3b7d2895b5b26d93ed1b")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "gemma4-31b-it", Family = "gemma4", DisplayName = "Gemma 4 31B Dense IT (Text/Vision Only - No Audio)",
                        EngineArch = "gemma4", EngineArchAliases = new[] { "gemma4" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true, AudioIn = false, AudioOut = false, ConfigHasNonNullAudioConfig = false },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "unsloth/gemma-4-31B-it-qat-GGUF", "gemma-4-31B-it-qat-UD-Q4_K_XL.gguf"),
                            Af("mmproj", "unsloth/gemma-4-31B-it-qat-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/gemma-4-31B-it-qat-GGUF", "MTP/mtp-gemma-4-31B-it-Q4_0.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/gemma-4-31B-it-GGUF", CanonicalId = "unsloth/gemma-4-31B-it-GGUF",
                                CommitSha = "c1ac76e99d5513b141e8adde7288b85c3f9c32ec", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-31B-it-Q4_K_M.gguf", 18323733440L, 17.0653, 18.3237, "38bd64c852c4b460434cc7162fa9bdcf242faf86502581a754cb72956bb17f84"),
                                    F("weights_alt", "gemma-4-31B-it-UD-Q4_K_XL.gguf", 18822970304L, 17.5303, 18.823, "9e92cb6236044c6a9870af406029c74a76e0571c157a6f95df724dcc8c7a1575"),
                                    F("mmproj", "mmproj-F16.gguf", 1198957024L, 1.1166, 1.199, "6edcca228213c28d3567a35d22f849eea52d8360875093851959adf5d2f270eb"),
                                    F("drafter", "MTP/mtp-gemma-4-31B-it-Q8_0.gguf", 514687104L, 0.4793, 0.5147, "5ae8b0117bed601e8924c6305bd5b0585de361d51f0e77091bcb4252cf1f27de")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_unsloth", RepoId = "unsloth/gemma-4-31B-it-qat-GGUF", CanonicalId = "unsloth/gemma-4-31B-it-qat-GGUF",
                                CommitSha = "43cc1aeb31adf47ec06a854507ce552cd9862e6f", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-31B-it-qat-UD-Q4_K_XL.gguf", 17287670048L, 16.1004, 17.2877, "00b5a7c497f0c8934033088c10a7fa9a4c015e46ee6d89e9c6890650ba5d0e71"),
                                    F("mmproj", "mmproj-F16.gguf", 1198957024L, 1.1166, 1.199, "4775e1bf6ef6f8df94caed2d672c74432f0722565e5225a170c72949ebe4cf23"),
                                    F("drafter", "MTP/mtp-gemma-4-31B-it-Q4_0.gguf", 279955968L, 0.2607, 0.28, "3a5e99fd8d0b23afb1fccd1ee0c9ebd1f571d00399c2dae2292d217feeec0f6b")
                                }
                            },
                            new M7RepoPin {
                                Role = "qat_google", RepoId = "google/gemma-4-31B-it-qat-q4_0-gguf", CanonicalId = "google/gemma-4-31B-it-qat-q4_0-gguf",
                                CommitSha = "59dde24573e7e61570dba08b18a2e1fe246955ed", CardLicense = "apache-2.0", GgufArchObserved = "gemma4",
                                Files = new[] {
                                    F("weights", "gemma-4-31B_q4_0-it.gguf", 17651001568L, 16.4388, 17.651, "179cfb99212709597eae5929112cfca677e1bbf566178b479ae1da0c4772874b"),
                                    F("mmproj", "gemma-4-31B-it-mmproj.gguf", 1200726368L, 1.1183, 1.2007, "6bd60bdb958548b4093196d38744b0f2290c12503a3fddd7486bffa9c5eb07a4")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "glm-4.7-flash", Family = "glm4", DisplayName = "GLM-4.7-Flash (UD-Q4_K_XL)",
                        EngineArch = "deepseek2", EngineArchAliases = new[] { "deepseek2", "glm4moelite" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true },
                        License = new M7LicenseInfo { EffectiveLicense = "MIT", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] { Af("weights", "unsloth/GLM-4.7-Flash-GGUF", "GLM-4.7-Flash-UD-Q4_K_XL.gguf") },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/GLM-4.7-Flash-GGUF", CanonicalId = "unsloth/GLM-4.7-Flash-GGUF",
                                CommitSha = "0d32489ecb9db6d2a4fc93bd27ef01519f95474d", CardLicense = "mit", GgufArchObserved = "deepseek2",
                                Files = new[] {
                                    F("weights", "GLM-4.7-Flash-UD-Q4_K_XL.gguf", M7Constants.Glm47FlashUdQ4Bytes, 16.3169, 17.5202, "b0d4fbc1211f891b4cfbf2a497160bfe06a49412420068904d426b7a13f4ba7f"),
                                    F("weights_alt_mxfp4", "GLM-4.7-Flash-MXFP4_MOE.gguf", 16968499296L, 15.8031, 16.9685, "ecf4f3fd9448e45d01e1cacb54d9feaf308253d77e97893fac22b78bd9d04c4e"),
                                    F("weights_alt_q8", "GLM-4.7-Flash-UD-Q8_K_XL.gguf", 35624923488L, 33.1783, 35.6249, "f07a3b8fce22b5774610ba60f7db9176ea9538ea9f6be357c4a1fced0c7c0882")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "ornith-1.5-35b-a3b", Family = "ornith", DisplayName = "Ornith 1.5 35B-A3B",
                        EngineArch = "qwen35moe", EngineArchAliases = new[] { "qwen35moe", "qwen3_5_moe" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true },
                        License = new M7LicenseInfo { EffectiveLicense = "MIT", CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 0.6, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "ornith-ai/Ornith-1.5-35B-A3B-GGUF", "Ornith-1.5-35B-Q4_K_M.gguf"),
                            Af("mmproj", "ornith-ai/Ornith-1.5-35B-A3B-GGUF", "mmproj-Ornith-1.5-35B-BF16.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "ornith-ai/Ornith-1.5-35B-A3B-GGUF", CanonicalId = "ornith-ai/Ornith-1.5-35B-A3B-GGUF",
                                CommitSha = "12393612fd4f730ff5aadc23e9b8f9648aa49ceb", CardLicense = "mit", GgufArchObserved = "qwen35moe",
                                Files = new[] {
                                    F("weights", "Ornith-1.5-35B-Q4_K_M.gguf", M7Constants.Ornith15Q4Bytes, 20.2222, 21.7135, "42739874cc2ccfdb8523b23fbe52e29b2a7555c8176737ca9ca0b5d59859d41f"),
                                    F("weights_alt_q5", "Ornith-1.5-35B-Q5_K_M.gguf", 25347532544L, 23.6067, 25.3475, "91df97de5845100e850b4b5ec5ff35695382020b880fad6f7f51787b3a953bd0"),
                                    F("mmproj", "mmproj-Ornith-1.5-35B-BF16.gguf", 902822240L, 0.8408, 0.9028, "1921a36a85aee56cd2abd27f46701802c9d85a33474792e600df6c3b282a135d")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "muse-glimmer-1.5-30b", Family = "muse-glimmer", DisplayName = "Muse Glimmer 1.5 30B",
                        EngineArch = "muse-glimmer", EngineArchAliases = new[] { "muse-glimmer" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true },
                        License = new M7LicenseInfo { EffectiveLicense = "Apache-2.0", CommercialOk = true, UsagePolicyFile = M7Constants.MuseGlimmerUsagePolicyFile },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 2, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights", "meta-models/Muse-Glimmer-1.5-30B-GGUF", "Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf"),
                            Af("mmproj", "meta-models/Muse-Glimmer-1.5-30B-GGUF", "mmproj-Muse-Glimmer-1.5-30B-INT4.gguf"),
                            Af("drafter", "meta-models/Muse-Glimmer-1.5-30B-GGUF", "dflash-Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary_official", RepoId = "meta-models/Muse-Glimmer-1.5-30B-GGUF", CanonicalId = "meta-models/Muse-Glimmer-1.5-30B-GGUF",
                                CommitSha = "916bf4e6737f6e99751310a7d4c569f21da516aa", CardLicense = "apache-2.0", GgufArchObserved = "muse-glimmer",
                                Files = new[] {
                                    F("weights", "Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf", M7Constants.MuseGlimmer15Int4Bytes, 14.609, 15.6863, "ded20b3bb3e98b9872a53e6e4c59b4b2e4c77d793c9559ac5c534d415addeb91"),
                                    F("mmproj", "mmproj-Muse-Glimmer-1.5-30B-INT4.gguf", 1664293760L, 1.55, 1.6643, "7b7ccaf0d05732d42c6c41add16616086cffdf426c7c55b9460db82429da2827"),
                                    F("drafter", "dflash-Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf", 1883980192L, 1.7546, 1.884, "f60ab6dee1087d830cea161e8b9aa0190fe4e1dd857a78caa892aa2664f461d2")
                                }
                            },
                            new M7RepoPin {
                                Role = "alt_unsloth", RepoId = "unsloth/Muse-Glimmer-1.5-30B-GGUF", CanonicalId = "unsloth/Muse-Glimmer-1.5-30B-GGUF",
                                CommitSha = "3fd47b689ebdc2e160b537717cae869a85e1811a", CardLicense = "apache-2.0", GgufArchObserved = "muse-glimmer",
                                Files = new[] {
                                    F("weights", "Muse-Glimmer-1.5-30B-UD-Q4_K_XL.gguf", 15686273120L, 14.609, 15.6863, "638bff03d01a73b9a6efb869f8044e629f42664e947d1fc41956cdc192d584fa"),
                                    F("weights_alt_q5", "Muse-Glimmer-1.5-30B-UD-Q5_K_XL.gguf", 21777060128L, 20.2815, 21.7771, "875403b2b9fa8764ad62953b323f196814361ef3067f50e645f329f31869cb54"),
                                    F("mmproj", "mmproj-Muse-Glimmer-1.5-30B-Q4_K_M.gguf", 1664293824L, 1.55, 1.6643, "117d56155de6e58119cc05d29ec1a7a9870c27430ec519648c3323bd3179a629"),
                                    F("drafter", "dflash-Muse-Glimmer-1.5-30B-Q4_K_M.gguf", 1883987232L, 1.7546, 1.884, "06617fd223cfaaa9ced6eb06d926a63e28b91f3ddfe9601de39933203f0e4be9")
                                }
                            },
                            new M7RepoPin {
                                Role = "alt_gsq_rco", RepoId = "ISTA-DASLab/Muse-Glimmer-1.5-30B-GSQ-RCO-GGUF", CanonicalId = "ISTA-DASLab/Muse-Glimmer-1.5-30B-GSQ-RCO-GGUF",
                                CommitSha = "910b6e20c9764098ef08b708df2e2be98a3c8394", CardLicense = "apache-2.0", GgufArchObserved = "muse-glimmer",
                                Files = new[] {
                                    F("weights", "Muse-Glimmer-1.5-30B-GSQ-RCO-IQ3_XXS.gguf", 12627774976L, 11.7605, 12.6278, "744d7b43e7b256047920671588dc3e6ad6fb23b99f5cc68e512cfc856c620762"),
                                    F("drafter", "dflash-Muse-Glimmer-1.5-30B-Q4_K.gguf", 1883988992L, 1.7546, 1.884, "0293c28e24edb27727b0609e0bcf26a19dc1b9b3d19bdf5f34274e08a0be1745"),
                                    F("mmproj", "mmproj-Muse-Glimmer-1.5-30B-Q8_0.gguf", 2055298080L, 1.9141, 2.0553, "8934867026bc5c3a34ae42a2fc56b122c30c4e3e8c6724c3ec5ab598371dc107")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    },
                    new M7Tier1Preset {
                        Id = "qwen3.8-flash-next", Family = "qwen4exp", DisplayName = "Qwen 3.8 Flash-Next (125B-A6B + 51B PLE)",
                        EngineArch = "qwen4exp", EngineArchAliases = new[] { "qwen4exp" },
                        Modalities = new M7ModalitiesInfo { TextIn = true, TextOut = true, VisionIn = true },
                        License = new M7LicenseInfo { EffectiveLicense = M7Constants.Qwen38FlashNextLicense, CardLicenseName = M7Constants.Qwen38FlashNextLicense, CommercialOk = true },
                        Sampling = new M7SamplingInfo { Temperature = 1.0, RepeatPenalty = 1.0, PreserveThinking = true },
                        LoopBreaker = new M7LoopBreakerPresetPolicy { Enabled = true, MaxToolRepeats = 3, MaxToolCycleRepeats = 3, MaxCycleLen = 4, ToolWindowSize = 16, PreserveThinking = true },
                        AutoFetch = new[] {
                            Af("weights_shard_1", "unsloth/Qwen3.8-Flash-Next-GGUF", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00001-of-00004.gguf"),
                            Af("weights_shard_2", "unsloth/Qwen3.8-Flash-Next-GGUF", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00002-of-00004.gguf"),
                            Af("weights_shard_3", "unsloth/Qwen3.8-Flash-Next-GGUF", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00003-of-00004.gguf"),
                            Af("weights_shard_4", "unsloth/Qwen3.8-Flash-Next-GGUF", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00004-of-00004.gguf"),
                            Af("mmproj", "unsloth/Qwen3.8-Flash-Next-GGUF", "mmproj-F16.gguf"),
                            Af("drafter", "unsloth/Qwen3.8-Flash-Next-GGUF", "MTP/mtp-Qwen3.8-Flash-Next-Q4_K_M.gguf")
                        },
                        Repos = new[] {
                            new M7RepoPin {
                                Role = "primary", RepoId = "unsloth/Qwen3.8-Flash-Next-GGUF", CanonicalId = "unsloth/Qwen3.8-Flash-Next-GGUF",
                                CommitSha = "f5d175de2cf7f720d45d6064019a81fcf056e986", CardLicense = "other", CardLicenseName = M7Constants.Qwen38FlashNextLicense, GgufArchObserved = "qwen4exp",
                                Files = new[] {
                                    F("weights_shard_1", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00001-of-00004.gguf", 10946618L, 0.0102, 0.0109, "acc44040f74d0e55fb89c3967056cce5dbda1bcc52e909c3ba6fc72b5e9c0858"),
                                    F("weights_shard_2", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00002-of-00004.gguf", 49720539552L, 46.3059, 49.7205, "45792ae869072d8229384c51c7c73dd959e191505252b41dd71852d9746f5ce4"),
                                    F("weights_shard_3", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00003-of-00004.gguf", 32803030176L, 30.5502, 32.803, "8c76e79d444b16a663d9c8db54e585ed3b1da13eebd2619c37b0c355da803c82"),
                                    F("weights_shard_4", "UD-Q4_K_XL/Qwen3.8-Flash-Next-UD-Q4_K_XL-00004-of-00004.gguf", 28800138432L, 26.8222, 28.8001, "5de8b5dbf89409acc39468decafd4a4a95b13c29d88a14b0356107897829ec36"),
                                    F("mmproj", "mmproj-F16.gguf", 904004000L, 0.8419, 0.904, "1f7b7f0b984cf065c604360c29c8098362ed61b290db0ff12c6f360bb1a8a980"),
                                    F("drafter", "MTP/mtp-Qwen3.8-Flash-Next-Q4_K_M.gguf", 2786204800L, 2.5949, 2.7862, "8087dbb39fc73f79ac069b1debe4069a44b73ada900c8bd761569d43a5a90231")
                                }
                            }
                        },
                        SkuMeasurements = BuildAllUnverifiedSkus()
                    }
                }
            };
        }
    }
}
