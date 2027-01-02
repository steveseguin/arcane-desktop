// Pure C# 7.3 / .NET Framework 4.8 services for Track W17 parity & resilience:
//   1. V5-Hybrid-GPU adaptive s0 boundary-ring policy, BND_POLICY telemetry parser,
//      and co-resident RX 9060 XT s1 VRAM PAL overhead guard.
//   2. Conservative qwen4exp runtime VRAM calibration (matching doctor.py e668a037fb)
//      and phantom +1 pipeline layer guard for nextn MTP heads across ranks.
//   3. cli_r14f v1.2 Win11 pure-ASCII pipe fallback and platform example GGUF path formatter.
//   4. Win32 EPERM renameSync atomic state retry backoff, transient error classifier,
//      dirty-check snapshot tracker, rate-limited warning, and sustained failure ceiling.
//
// Strict rules: pure managed C# 7.3, zero unsafe, zero #pragma, zero IsFinite APIs, pure ASCII.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArcaneDesktop
{
    internal sealed class V5BoundaryDecisionResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string RequestedMode { get; set; } = "";
        internal string EffectiveCodec { get; set; } = "";
        internal string Decision { get; set; } = "";
        internal long RawChunkBytes { get; set; }
        internal long EstimatedWireBytes { get; set; }
        internal int Rows { get; set; }
        internal long ThresholdBytes { get; set; } = W17V5CalibrationAndResilienceService.V5DefaultAutoThresholdBytes;
        internal bool UsedOverride { get; set; }
        internal bool ForcedFp32ForDecode { get; set; }
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["requested_mode"] = RequestedMode,
                ["effective_codec"] = EffectiveCodec,
                ["decision"] = Decision,
                ["raw_chunk_bytes"] = RawChunkBytes,
                ["estimated_wire_bytes"] = EstimatedWireBytes,
                ["rows"] = Rows,
                ["threshold_bytes"] = ThresholdBytes,
                ["used_override"] = UsedOverride,
                ["forced_fp32_for_decode"] = ForcedFp32ForDecode,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class V5BndPolicyTelemetry
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string Req { get; set; } = "";
        internal string Eff { get; set; } = "";
        internal string Decision { get; set; } = "";
        internal long ThresholdBytes { get; set; }
        internal string PolicySrc { get; set; } = "";
        internal long Chunk0RawBytes { get; set; }
        internal long Chunk0WireBytes { get; set; }
        internal long TotalRawBytes { get; set; }
        internal long TotalWireBytes { get; set; }
        internal string DecodeBndEff { get; set; } = "";
        internal string DecodeBndDecision { get; set; } = "";
        internal double Chunk0CompressionRatio { get; set; }
        internal double TotalCompressionRatio { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["req"] = Req,
                ["eff"] = Eff,
                ["decision"] = Decision,
                ["threshold_bytes"] = ThresholdBytes,
                ["policy_src"] = PolicySrc,
                ["chunk0_raw_bytes"] = Chunk0RawBytes,
                ["chunk0_wire_bytes"] = Chunk0WireBytes,
                ["total_raw_bytes"] = TotalRawBytes,
                ["total_wire_bytes"] = TotalWireBytes,
                ["decode_bnd_eff"] = DecodeBndEff,
                ["decode_bnd_decision"] = DecodeBndDecision,
                ["chunk0_compression_ratio"] = Chunk0CompressionRatio,
                ["total_compression_ratio"] = TotalCompressionRatio
            };
        }
    }

    internal sealed class CoResidentS1VramGuardResult
    {
        internal bool Valid { get; set; }
        internal bool SafeToLaunch { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal double FreeVramMiB { get; set; }
        internal double HardCapMiB { get; set; }
        internal double AnalyticalS1MiB { get; set; }
        internal double PalOverheadMarginMiB { get; set; }
        internal double GuardedDemandMiB { get; set; }
        internal double EffectiveBudgetMiB { get; set; }
        internal double HeadroomMiB { get; set; }
        internal string Verdict { get; set; } = "invalid"; // "allow" | "block_cap" | "block_free_vram" | "block_both" | "invalid"
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["safe_to_launch"] = SafeToLaunch,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["free_vram_mib"] = Valid ? (object)FreeVramMiB : null,
                ["hard_cap_mib"] = Valid ? (object)HardCapMiB : null,
                ["analytical_s1_mib"] = Valid ? (object)AnalyticalS1MiB : null,
                ["pal_overhead_margin_mib"] = Valid ? (object)PalOverheadMarginMiB : null,
                ["guarded_demand_mib"] = Valid ? (object)GuardedDemandMiB : null,
                ["effective_budget_mib"] = Valid ? (object)EffectiveBudgetMiB : null,
                ["headroom_mib"] = Valid ? (object)HeadroomMiB : null,
                ["verdict"] = Verdict,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class Qwen4CalibrationInput
    {
        internal int Ctx { get; set; }
        internal int Slots { get; set; } = 1;
        internal double KvMiB { get; set; }
        internal double WeightsMiB { get; set; }
        internal string ModelId { get; set; } = "";
        internal int? BlockCount { get; set; }
        internal int? Nextn { get; set; }
        internal int? FullAttentionInterval { get; set; }
        internal bool[] Recurrent { get; set; }
        internal int? NEmbd { get; set; }
        internal int? Hc { get; set; }
        internal int? HcLr { get; set; }
        internal int? NHeads { get; set; }
        internal int? NKvHeads { get; set; }
        internal int? HeadDim { get; set; }
        internal int? HK { get; set; }
        internal int? HV { get; set; }
        internal int? SsmState { get; set; }
        internal int? ExpertCount { get; set; }
        internal int? ExpertUsedCount { get; set; }
        internal int? MoeFf { get; set; }
        internal int? ShexpFf { get; set; }
        internal bool? HasPle { get; set; }
        internal int? PleDim { get; set; }
        internal int? PleNgram { get; set; }
        internal int? PleHeadsPerNgram { get; set; }
        internal int? IdxNh { get; set; }
        internal int? IdxDim { get; set; }
        internal int? TopK { get; set; }
        internal int? Vocab { get; set; }
        internal bool? HasMtp { get; set; }
        internal double? OutputWeightMiB { get; set; }
    }

    internal sealed class Qwen4RuntimeCalibrationResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal int TrunkLayers { get; set; }
        internal int RecurrentLayers { get; set; }
        internal int FullAttentionLayers { get; set; }
        internal int PrefillChunkCap { get; set; }
        internal bool QsaCanTrigger { get; set; }
        internal bool VmmExpected { get; set; }
        internal int MtpDraftDepth { get; set; }
        internal double StateMiB { get; set; }
        internal double PrefillScratchMiB { get; set; }
        internal double FixedStagingMiB { get; set; }
        internal double ShortlistMiB { get; set; }
        internal double SafetyMiB { get; set; }
        internal double RuntimeOverheadMiB { get; set; }
        internal int TotalRequiredVramMiB { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["trunk_layers"] = TrunkLayers,
                ["recurrent_layers"] = RecurrentLayers,
                ["full_attention_layers"] = FullAttentionLayers,
                ["prefill_chunk_cap"] = PrefillChunkCap,
                ["qsa_can_trigger"] = QsaCanTrigger,
                ["vmm_expected"] = VmmExpected,
                ["mtp_draft_depth"] = MtpDraftDepth,
                ["state_mib"] = StateMiB,
                ["prefill_scratch_mib"] = PrefillScratchMiB,
                ["fixed_staging_mib"] = FixedStagingMiB,
                ["shortlist_mib"] = ShortlistMiB,
                ["safety_mib"] = SafetyMiB,
                ["runtime_overhead_mib"] = RuntimeOverheadMiB,
                ["total_required_vram_mib"] = TotalRequiredVramMiB,
                ["warnings"] = Warnings ?? Array.Empty<string>()
            };
        }
    }

    internal sealed class EffectivePipelineLayersResult
    {
        internal bool Valid { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal int TotalLayersInput { get; set; }
        internal int TrunkLayers { get; set; }
        internal int NextnHeads { get; set; }
        internal int RankCount { get; set; }
        internal int NextnPipelineLayerCount { get; set; }
        internal int TrunkLocalHeadsPerRank { get; set; }
        internal int EffectiveLayers { get; set; }
        internal int NaiveDoubleCountedLayers { get; set; }
        internal int PhantomLayersAvoided { get; set; }
        internal bool PhantomGuardTriggered { get; set; }
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["valid"] = Valid,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["total_layers_input"] = TotalLayersInput,
                ["trunk_layers"] = TrunkLayers,
                ["nextn_heads"] = NextnHeads,
                ["rank_count"] = RankCount,
                ["nextn_pipeline_layer_count"] = NextnPipelineLayerCount,
                ["trunk_local_heads_per_rank"] = TrunkLocalHeadsPerRank,
                ["effective_layers"] = EffectiveLayers,
                ["naive_double_counted_layers"] = NaiveDoubleCountedLayers,
                ["phantom_layers_avoided"] = PhantomLayersAvoided,
                ["phantom_guard_triggered"] = PhantomGuardTriggered,
                ["summary"] = Summary
            };
        }
    }

    internal sealed class Win32AtomicRetryDecision
    {
        internal bool IsTransient { get; set; }
        internal bool ShouldRetry { get; set; }
        internal bool ShouldFailFast { get; set; }
        internal string NormalizedCode { get; set; } = "";
        internal int? Win32ErrorCode { get; set; }
        internal string Reason { get; set; } = "";
    }

    internal sealed class Win32RenameAttemptOutcome
    {
        internal bool Succeeded { get; set; }
        internal string ErrorCode { get; set; }
        internal int? Win32ErrorCode { get; set; }
        internal string Detail { get; set; }

        internal static Win32RenameAttemptOutcome Ok()
        {
            return new Win32RenameAttemptOutcome { Succeeded = true };
        }

        internal static Win32RenameAttemptOutcome Fail(string errorCode, int? win32ErrorCode = null, string detail = null)
        {
            return new Win32RenameAttemptOutcome {
                Succeeded = false,
                ErrorCode = errorCode,
                Win32ErrorCode = win32ErrorCode,
                Detail = detail
            };
        }
    }

    internal sealed class Win32RetryExecutionResult
    {
        internal bool Succeeded { get; set; }
        internal int Attempts { get; set; }
        internal int RetriesUsed { get; set; }
        internal bool FailedFast { get; set; }
        internal bool ExhaustedRetries { get; set; }
        internal int[] DelaysAppliedMs { get; set; } = Array.Empty<int>();
        internal Win32RenameAttemptOutcome FinalOutcome { get; set; }
        internal Win32AtomicRetryDecision LastDecision { get; set; }
    }

    internal sealed class PeersSnapshotPersistResult
    {
        internal bool Valid { get; set; }
        internal bool Succeeded { get; set; }
        internal bool SkippedUnchanged { get; set; }
        internal bool RetainedDirty { get; set; }
        internal bool DirtyAfter { get; set; }
        internal bool FailedFast { get; set; }
        internal bool ExhaustedRetries { get; set; }
        internal bool EmitWarning { get; set; }
        internal bool WarningSuppressedByRateLimit { get; set; }
        internal bool SustainedFailureCeilingReached { get; set; }
        internal int WriteAttempts { get; set; }
        internal int ConsecutiveFailures { get; set; }
        internal long ElapsedFailureMs { get; set; }
        internal int[] DelaysAppliedMs { get; set; } = Array.Empty<int>();
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
    }

    internal static class Win32AtomicStatePolicy
    {
        internal const int MaxRetries = 5;
        internal const int MaxTotalAttempts = 6;
        internal const double DefaultJitterRatio = 0.25;
        internal const int SustainedFailureCountThreshold = 60;
        internal const long SustainedFailureElapsedMsThreshold = 30000L;
        internal const long DefaultWarningRateLimitMs = 5000L;

        internal const int Win32ErrorFileNotFound = 2;
        internal const int Win32ErrorPathNotFound = 3;
        internal const int Win32ErrorAccessDenied = 5;
        internal const int Win32ErrorSharingViolation = 32;
        internal const int Win32ErrorLockViolation = 33;
        internal const int Win32ErrorHandleDiskFull = 39;
        internal const int Win32ErrorInvalidParameter = 87;
        internal const int Win32ErrorDiskFull = 112;

        static readonly int[] BackoffScheduleMs = { 15, 30, 60, 120, 240 };

        static readonly HashSet<string> TransientSymbolicCodes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "EPERM",
                "EACCES",
                "EBUSY",
                "ERROR_SHARING_VIOLATION",
                "ERROR_LOCK_VIOLATION"
            };

        static readonly HashSet<string> NonTransientSymbolicCodes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "ENOSPC",
                "ERROR_DISK_FULL",
                "ERROR_HANDLE_DISK_FULL",
                "EINVAL",
                "ENOENT",
                "ENAMETOOLONG",
                "EISDIR",
                "EXDEV",
                "EROFS"
            };

        internal static int[] GetBackoffScheduleMs()
        {
            var copy = new int[BackoffScheduleMs.Length];
            Array.Copy(BackoffScheduleMs, copy, BackoffScheduleMs.Length);
            return copy;
        }

        internal static int GetRetryDelayMs(int retryIndex, double jitterSample01 = 0.0, double jitterRatio = DefaultJitterRatio)
        {
            if (retryIndex < 0 || retryIndex >= BackoffScheduleMs.Length)
                throw new ArgumentOutOfRangeException(nameof(retryIndex), "retryIndex must be between 0 and 4.");

            double effSample = (double.IsNaN(jitterSample01) || double.IsInfinity(jitterSample01))
                ? 0.0
                : Math.Max(0.0, Math.Min(1.0, jitterSample01));
            double effRatio = (double.IsNaN(jitterRatio) || double.IsInfinity(jitterRatio))
                ? 0.0
                : Math.Max(0.0, Math.Min(0.5, jitterRatio));

            int baseMs = BackoffScheduleMs[retryIndex];
            int maxJitterMs = (int)Math.Floor(baseMs * effRatio);
            int jitterMs = (int)Math.Floor(maxJitterMs * effSample);
            return baseMs + jitterMs;
        }

        internal static Win32AtomicRetryDecision ClassifyRenameError(string errorCode, int? win32ErrorCode = null)
        {
            string norm = string.IsNullOrWhiteSpace(errorCode) ? "" : errorCode.Trim().ToUpperInvariant();

            // Non-transient disk/path/parameter failures always fail fast, even if paired unexpectedly.
            if (win32ErrorCode.HasValue) {
                int w = win32ErrorCode.Value;
                if (w == Win32ErrorDiskFull || w == Win32ErrorHandleDiskFull) {
                    return new Win32AtomicRetryDecision {
                        IsTransient = false,
                        ShouldRetry = false,
                        ShouldFailFast = true,
                        NormalizedCode = norm.Length > 0 ? norm : (w == Win32ErrorDiskFull ? "ERROR_DISK_FULL" : "ERROR_HANDLE_DISK_FULL"),
                        Win32ErrorCode = w,
                        Reason = "Non-transient disk-full error (" + w.ToString(CultureInfo.InvariantCulture) + "); fail fast."
                    };
                }
                if (w == Win32ErrorFileNotFound || w == Win32ErrorPathNotFound || w == Win32ErrorInvalidParameter) {
                    return new Win32AtomicRetryDecision {
                        IsTransient = false,
                        ShouldRetry = false,
                        ShouldFailFast = true,
                        NormalizedCode = norm.Length > 0 ? norm : ("WIN32_" + w.ToString(CultureInfo.InvariantCulture)),
                        Win32ErrorCode = w,
                        Reason = "Non-transient Win32 error (" + w.ToString(CultureInfo.InvariantCulture) + "); fail fast."
                    };
                }
            }

            if (norm.Length > 0 && NonTransientSymbolicCodes.Contains(norm)) {
                return new Win32AtomicRetryDecision {
                    IsTransient = false,
                    ShouldRetry = false,
                    ShouldFailFast = true,
                    NormalizedCode = norm,
                    Win32ErrorCode = win32ErrorCode,
                    Reason = "Non-transient error code '" + norm + "'; fail fast."
                };
            }

            if (win32ErrorCode.HasValue &&
                (win32ErrorCode.Value == Win32ErrorSharingViolation ||
                 win32ErrorCode.Value == Win32ErrorLockViolation ||
                 win32ErrorCode.Value == Win32ErrorAccessDenied)) {
                int w = win32ErrorCode.Value;
                string fallbackCode = w == Win32ErrorSharingViolation
                    ? "ERROR_SHARING_VIOLATION"
                    : (w == Win32ErrorLockViolation ? "ERROR_LOCK_VIOLATION" : "ERROR_ACCESS_DENIED");
                return new Win32AtomicRetryDecision {
                    IsTransient = true,
                    ShouldRetry = true,
                    ShouldFailFast = false,
                    NormalizedCode = norm.Length > 0 ? norm : fallbackCode,
                    Win32ErrorCode = w,
                    Reason = "Transient Win32 sharing/lock/access contention (" + w.ToString(CultureInfo.InvariantCulture) + "); retry with backoff."
                };
            }

            if (norm.Length > 0 && TransientSymbolicCodes.Contains(norm)) {
                return new Win32AtomicRetryDecision {
                    IsTransient = true,
                    ShouldRetry = true,
                    ShouldFailFast = false,
                    NormalizedCode = norm,
                    Win32ErrorCode = win32ErrorCode,
                    Reason = "Transient Win32 atomic rename error '" + norm + "'; retry with backoff."
                };
            }

            return new Win32AtomicRetryDecision {
                IsTransient = false,
                ShouldRetry = false,
                ShouldFailFast = true,
                NormalizedCode = norm,
                Win32ErrorCode = win32ErrorCode,
                Reason = "Unclassified error code; fail fast closed."
            };
        }

        internal static bool IsTransientRenameError(string errorCode, int? win32ErrorCode = null)
        {
            return ClassifyRenameError(errorCode, win32ErrorCode).IsTransient;
        }

        internal static Win32RetryExecutionResult ExecuteWithRetry(
            Func<int, Win32RenameAttemptOutcome> attemptAction,
            Action<int> sleepMs = null,
            double jitterSample01 = 0.0,
            double jitterRatio = DefaultJitterRatio)
        {
            if (attemptAction == null) throw new ArgumentNullException(nameof(attemptAction));

            var delays = new List<int>(MaxRetries);
            Win32RenameAttemptOutcome lastOutcome = null;
            Win32AtomicRetryDecision lastDecision = null;

            for (int attempt = 0; attempt < MaxTotalAttempts; attempt++) {
                lastOutcome = attemptAction(attempt) ?? Win32RenameAttemptOutcome.Fail("UNKNOWN");
                if (lastOutcome.Succeeded) {
                    return new Win32RetryExecutionResult {
                        Succeeded = true,
                        Attempts = attempt + 1,
                        RetriesUsed = attempt,
                        FailedFast = false,
                        ExhaustedRetries = false,
                        DelaysAppliedMs = delays.ToArray(),
                        FinalOutcome = lastOutcome,
                        LastDecision = null
                    };
                }

                lastDecision = ClassifyRenameError(lastOutcome.ErrorCode, lastOutcome.Win32ErrorCode);
                if (!lastDecision.ShouldRetry) {
                    return new Win32RetryExecutionResult {
                        Succeeded = false,
                        Attempts = attempt + 1,
                        RetriesUsed = attempt,
                        FailedFast = true,
                        ExhaustedRetries = false,
                        DelaysAppliedMs = delays.ToArray(),
                        FinalOutcome = lastOutcome,
                        LastDecision = lastDecision
                    };
                }

                if (attempt < MaxRetries) {
                    int delayMs = GetRetryDelayMs(attempt, jitterSample01, jitterRatio);
                    delays.Add(delayMs);
                    sleepMs?.Invoke(delayMs);
                }
            }

            return new Win32RetryExecutionResult {
                Succeeded = false,
                Attempts = MaxTotalAttempts,
                RetriesUsed = MaxRetries,
                FailedFast = false,
                ExhaustedRetries = true,
                DelaysAppliedMs = delays.ToArray(),
                FinalOutcome = lastOutcome,
                LastDecision = lastDecision
            };
        }

        internal static bool IsSustainedFailureCeilingReached(int consecutiveFailures, long elapsedMs)
        {
            return consecutiveFailures >= SustainedFailureCountThreshold &&
                   elapsedMs >= SustainedFailureElapsedMsThreshold;
        }
    }

    internal sealed class PeersSnapshotDirtyTracker
    {
        readonly object gate = new object();
        readonly long warningRateLimitMs;

        bool hasLastPersisted;
        int lastPersistedLength;
        byte[] lastPersistedHash;
        bool isDirty;
        long writeGeneration;
        long lastPersistedGeneration;
        int consecutiveFailures;
        long? firstFailureTimestampMs;
        long? lastWarningTimestampMs;
        int emittedWarnings;
        int suppressedWarnings;

        internal PeersSnapshotDirtyTracker(long warningRateLimitMs = Win32AtomicStatePolicy.DefaultWarningRateLimitMs)
        {
            if (warningRateLimitMs < 0L)
                throw new ArgumentOutOfRangeException(nameof(warningRateLimitMs), "warningRateLimitMs must be non-negative.");
            this.warningRateLimitMs = warningRateLimitMs;
        }

        internal bool IsDirty
        {
            get { lock (gate) { return isDirty; } }
        }

        internal int ConsecutiveFailures
        {
            get { lock (gate) { return consecutiveFailures; } }
        }

        internal int EmittedWarnings
        {
            get { lock (gate) { return emittedWarnings; } }
        }

        internal int SuppressedWarnings
        {
            get { lock (gate) { return suppressedWarnings; } }
        }

        internal void MarkDirty()
        {
            lock (gate) { isDirty = true; }
        }

        internal bool IsSustainedFailureCeilingReached(long nowMs)
        {
            lock (gate) {
                if (!firstFailureTimestampMs.HasValue) return false;
                long elapsed = Math.Max(0L, nowMs - firstFailureTimestampMs.Value);
                return Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(consecutiveFailures, elapsed);
            }
        }

        static byte[] ComputeUtf8Sha256(string text)
        {
            using (var sha = SHA256.Create()) {
                return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            }
        }

        static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        internal PeersSnapshotPersistResult TryPersistSnapshot(
            string serializedJson,
            long nowMs,
            Func<string, Win32RenameAttemptOutcome> writeAction,
            Action<int> sleepMs = null,
            double jitterSample01 = 0.0,
            double jitterRatio = Win32AtomicStatePolicy.DefaultJitterRatio)
        {
            if (writeAction == null) throw new ArgumentNullException(nameof(writeAction));
            if (serializedJson == null) {
                return new PeersSnapshotPersistResult {
                    Valid = false,
                    Succeeded = false,
                    DirtyAfter = IsDirty,
                    ErrorCode = "NULL_SNAPSHOT",
                    ErrorMessage = "Serialized peers snapshot JSON must not be null."
                };
            }

            byte[] hash = ComputeUtf8Sha256(serializedJson);
            long gen;
            lock (gate) {
                if (!isDirty && hasLastPersisted && serializedJson.Length == lastPersistedLength && BytesEqual(hash, lastPersistedHash)) {
                    return new PeersSnapshotPersistResult {
                        Valid = true,
                        Succeeded = true,
                        SkippedUnchanged = true,
                        RetainedDirty = false,
                        DirtyAfter = false,
                        WriteAttempts = 0,
                        ConsecutiveFailures = consecutiveFailures,
                        ElapsedFailureMs = firstFailureTimestampMs.HasValue ? Math.Max(0L, nowMs - firstFailureTimestampMs.Value) : 0L,
                        DelaysAppliedMs = Array.Empty<int>()
                    };
                }

                isDirty = true;
                gen = ++writeGeneration;
            }

            Win32RetryExecutionResult exec = Win32AtomicStatePolicy.ExecuteWithRetry(
                _ => writeAction(serializedJson),
                sleepMs,
                jitterSample01,
                jitterRatio);

            lock (gate) {
                if (exec.Succeeded) {
                    bool isLatestCompletion = gen >= lastPersistedGeneration;
                    bool isLatestStarted = gen == writeGeneration;
                    if (isLatestCompletion) {
                        hasLastPersisted = true;
                        lastPersistedLength = serializedJson.Length;
                        lastPersistedHash = hash;
                        lastPersistedGeneration = gen;
                        consecutiveFailures = 0;
                        firstFailureTimestampMs = null;
                        lastWarningTimestampMs = null;
                    }
                    if (isLatestStarted) {
                        isDirty = false;
                    }
                    return new PeersSnapshotPersistResult {
                        Valid = true,
                        Succeeded = true,
                        SkippedUnchanged = false,
                        RetainedDirty = isDirty,
                        DirtyAfter = isDirty,
                        WriteAttempts = exec.Attempts,
                        ConsecutiveFailures = consecutiveFailures,
                        ElapsedFailureMs = 0L,
                        DelaysAppliedMs = exec.DelaysAppliedMs
                    };
                }

                // Keep dirty flag set so the next tick retries persisting the snapshot.
                isDirty = true;
                consecutiveFailures++;
                if (!firstFailureTimestampMs.HasValue || nowMs < firstFailureTimestampMs.Value) {
                    firstFailureTimestampMs = nowMs;
                }
                long elapsedMs = Math.Max(0L, nowMs - firstFailureTimestampMs.Value);
                bool ceiling = Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(consecutiveFailures, elapsedMs);

                bool emitWarn = false;
                bool suppressed = false;
                if (!lastWarningTimestampMs.HasValue || (nowMs - lastWarningTimestampMs.Value) >= warningRateLimitMs) {
                    emitWarn = true;
                    lastWarningTimestampMs = nowMs;
                    emittedWarnings++;
                } else {
                    suppressed = true;
                    suppressedWarnings++;
                }

                return new PeersSnapshotPersistResult {
                    Valid = true,
                    Succeeded = false,
                    SkippedUnchanged = false,
                    RetainedDirty = true,
                    DirtyAfter = true,
                    FailedFast = exec.FailedFast,
                    ExhaustedRetries = exec.ExhaustedRetries,
                    EmitWarning = emitWarn,
                    WarningSuppressedByRateLimit = suppressed,
                    SustainedFailureCeilingReached = ceiling,
                    WriteAttempts = exec.Attempts,
                    ConsecutiveFailures = consecutiveFailures,
                    ElapsedFailureMs = elapsedMs,
                    DelaysAppliedMs = exec.DelaysAppliedMs,
                    ErrorCode = exec.LastDecision != null ? exec.LastDecision.NormalizedCode : "UNKNOWN",
                    ErrorMessage = exec.LastDecision != null ? exec.LastDecision.Reason : "Snapshot persistence failed."
                };
            }
        }
    }

    internal sealed class W17V5CalibrationAndResilienceService
    {
        // V5-Hybrid-GPU adaptive s0 boundary-ring constants (verified live receipt).
        internal const long V5DefaultAutoThresholdBytes = 2747269L; // 2.62 MiB
        internal const int V5MinRowsForCompression = 4;
        internal const double V5DefaultPalOverheadMarginMiB = 62.5;
        internal const string V5PluginCapKey = "ikc_bnd_auto_threshold_bytes";
        internal const string V5PolicyPrefix = "BND_POLICY ";
        internal const int V5MaxPolicyLineChars = 4096;

        // qwen4exp conservative runtime VRAM constants (doctor.py e668a037fb).
        internal const long Qwen4VmmAutoThresholdBytes = 256L * 1024L * 1024L;
        internal const int Qwen4Prefill1xThreshold = 16384;
        internal const int Qwen4MaxPrefillChunk = 256;
        internal const int Qwen4MaxPrefillChunk1x = 2048;
        internal const int Qwen4PrefillChunk1xLong = 1024;
        internal const int Qwen4DefaultMtpShortlist = 81920;
        internal const double Qwen4ShortlistFallbackMiB = 192.0;
        internal const double Qwen4RuntimeSafetyMiB = 64.0;
        internal const double DefaultRuntimeOverheadMiB = 768.0;

        // cli_r14f v1.2 platform example path constants.
        internal const string DefaultExampleModelFileName = "model.gguf";
        internal const string WindowsExampleModelDir = "C:\\models\\";
        internal const string PosixExampleModelDir = "/path/to/";
        internal const int MaxExampleFileNameLength = 128;

        // Error codes.
        internal const string ErrV5InvalidMode = "V5_INVALID_MODE";
        internal const string ErrV5InvalidChunkBytes = "V5_INVALID_CHUNK_BYTES";
        internal const string ErrV5InvalidRows = "V5_INVALID_ROWS";
        internal const string ErrV5InvalidThreshold = "V5_INVALID_THRESHOLD";
        internal const string ErrV5PolicyMalformed = "V5_POLICY_MALFORMED";
        internal const string ErrV5PolicyMissingKey = "V5_POLICY_MISSING_KEY";
        internal const string ErrV5PolicyDuplicateKey = "V5_POLICY_DUPLICATE_KEY";
        internal const string ErrV5PolicyUnknownKey = "V5_POLICY_UNKNOWN_KEY";
        internal const string ErrV5PolicyInvalidValue = "V5_POLICY_INVALID_VALUE";
        internal const string ErrV5PolicyInvariant = "V5_POLICY_INVARIANT_VIOLATION";
        internal const string ErrV5GuardInvalidInput = "V5_GUARD_INVALID_INPUT";
        internal const string ErrQwen4InvalidInput = "QWEN4_CAL_INVALID_INPUT";
        internal const string ErrLayersInvalidInput = "PIPELINE_LAYERS_INVALID_INPUT";

        static readonly HashSet<string> V5ValidRequestedModes =
            new HashSet<string>(StringComparer.Ordinal) { "auto", "fp32", "fp16", "q8_0" };

        static readonly HashSet<string> V5ValidEffectiveCodecs =
            new HashSet<string>(StringComparer.Ordinal) { "fp32", "fp16", "q8_0" };

        static readonly HashSet<string> V5ValidDecisions =
            new HashSet<string>(StringComparer.Ordinal) {
                "auto->fp32",
                "auto->fp16",
                "auto->fp32_small_rows",
                "override:fp32",
                "override:fp16",
                "override:q8_0"
            };

        static readonly HashSet<string> V5ValidDecodeDecisions =
            new HashSet<string>(StringComparer.Ordinal) {
                "auto->fp32_small_rows",
                "override:fp32",
                "override:fp16->fp32_small_rows",
                "override:q8_0->fp32_small_rows"
            };

        static readonly string[] V5RequiredPolicyKeys = {
            "req",
            "eff",
            "decision",
            "threshold_bytes",
            "policy_src",
            "chunk0_raw_bytes",
            "chunk0_wire_bytes",
            "total_raw_bytes",
            "total_wire_bytes",
            "decode_bnd_eff",
            "decode_bnd_decision"
        };

        static readonly HashSet<string> V5RequiredPolicyKeySet =
            new HashSet<string>(V5RequiredPolicyKeys, StringComparer.Ordinal);

        static readonly HashSet<string> WindowsReservedBaseNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };

        static bool IsFiniteDouble(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        static bool IsAllAsciiDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        static bool TryParseNonNegInt64Strict(string text, out long value)
        {
            value = 0L;
            if (!IsAllAsciiDigits(text)) return false;
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0L;
        }

        static bool IsSafeAsciiToken(string text, bool allowColonAndArrow)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 96) return false;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                bool alphaNum = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                bool common = c == '_' || c == '.' || c == '-';
                bool extra = allowColonAndArrow && (c == ':' || c == '>');
                if (!alphaNum && !common && !extra) return false;
            }
            return true;
        }

        static long EstimateWireBytes(long rawChunkBytes, string effectiveCodec)
        {
            if (rawChunkBytes <= 0L) return 0L;
            if (string.Equals(effectiveCodec, "fp16", StringComparison.Ordinal)) {
                return (rawChunkBytes + 1L) / 2L;
            }
            if (string.Equals(effectiveCodec, "q8_0", StringComparison.Ordinal)) {
                // q8_0 encodes 32 fp32 floats (128 B) into 34 B blocks (32 int8 + fp16 scale).
                long blocks = (rawChunkBytes + 127L) / 128L;
                return blocks * 34L;
            }
            return rawChunkBytes;
        }

        // =====================================================================
        // 1. V5-Hybrid-GPU Adaptive s0 Boundary-Ring Policy & Guards
        // =====================================================================

        internal static V5BoundaryDecisionResult ResolveV5BoundaryDecision(
            string requestedMode,
            long rawChunkBytes,
            int rows,
            long thresholdBytes = V5DefaultAutoThresholdBytes)
        {
            if (string.IsNullOrWhiteSpace(requestedMode)) {
                return new V5BoundaryDecisionResult {
                    Valid = false,
                    ErrorCode = ErrV5InvalidMode,
                    ErrorMessage = "Requested boundary mode must be one of: auto, fp32, fp16, q8_0."
                };
            }
            string req = requestedMode.Trim().ToLowerInvariant();
            if (!V5ValidRequestedModes.Contains(req)) {
                return new V5BoundaryDecisionResult {
                    Valid = false,
                    RequestedMode = req,
                    ErrorCode = ErrV5InvalidMode,
                    ErrorMessage = "Unsupported boundary mode '" + req + "'. Expected auto, fp32, fp16, or q8_0."
                };
            }
            if (rawChunkBytes < 0L) {
                return new V5BoundaryDecisionResult {
                    Valid = false,
                    RequestedMode = req,
                    RawChunkBytes = rawChunkBytes,
                    ErrorCode = ErrV5InvalidChunkBytes,
                    ErrorMessage = "rawChunkBytes must be non-negative."
                };
            }
            if (rows <= 0) {
                return new V5BoundaryDecisionResult {
                    Valid = false,
                    RequestedMode = req,
                    RawChunkBytes = rawChunkBytes,
                    Rows = rows,
                    ErrorCode = ErrV5InvalidRows,
                    ErrorMessage = "rows must be >= 1."
                };
            }
            if (thresholdBytes <= 0L) {
                return new V5BoundaryDecisionResult {
                    Valid = false,
                    RequestedMode = req,
                    RawChunkBytes = rawChunkBytes,
                    Rows = rows,
                    ThresholdBytes = thresholdBytes,
                    ErrorCode = ErrV5InvalidThreshold,
                    ErrorMessage = "thresholdBytes must be > 0."
                };
            }

            string eff;
            string decision;
            bool usedOverride = !string.Equals(req, "auto", StringComparison.Ordinal);
            bool forcedDecode = false;

            if (!usedOverride) {
                if (rows < V5MinRowsForCompression) {
                    eff = "fp32";
                    decision = "auto->fp32_small_rows";
                    forcedDecode = rows == 1;
                } else if (rawChunkBytes < thresholdBytes) {
                    eff = "fp32";
                    decision = "auto->fp32";
                } else {
                    eff = "fp16";
                    decision = "auto->fp16";
                }
            } else if (rows == 1) {
                // M=1 decode always remains bit-exact s0_fp32 regardless of override.
                eff = "fp32";
                forcedDecode = true;
                decision = string.Equals(req, "fp32", StringComparison.Ordinal)
                    ? "override:fp32"
                    : "override:" + req + "->fp32_small_rows";
            } else {
                eff = req;
                decision = "override:" + req;
            }

            long wireBytes = EstimateWireBytes(rawChunkBytes, eff);
            string summary = "req=" + req + " eff=" + eff + " decision=" + decision +
                             " raw=" + rawChunkBytes.ToString(CultureInfo.InvariantCulture) +
                             " wire=" + wireBytes.ToString(CultureInfo.InvariantCulture) +
                             " rows=" + rows.ToString(CultureInfo.InvariantCulture) +
                             " threshold=" + thresholdBytes.ToString(CultureInfo.InvariantCulture);

            return new V5BoundaryDecisionResult {
                Valid = true,
                RequestedMode = req,
                EffectiveCodec = eff,
                Decision = decision,
                RawChunkBytes = rawChunkBytes,
                EstimatedWireBytes = wireBytes,
                Rows = rows,
                ThresholdBytes = thresholdBytes,
                UsedOverride = usedOverride,
                ForcedFp32ForDecode = forcedDecode,
                Summary = summary
            };
        }

        internal static V5BndPolicyTelemetry ParseV5BndPolicyLine(string stdoutLine)
        {
            if (stdoutLine == null) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyMalformed,
                    ErrorMessage = "BND_POLICY line is null."
                };
            }
            if (stdoutLine.Length > V5MaxPolicyLineChars) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyMalformed,
                    ErrorMessage = "BND_POLICY line exceeds max length."
                };
            }
            for (int i = 0; i < stdoutLine.Length; i++) {
                char c = stdoutLine[i];
                if (c == '\0' || c == '\r' || c == '\n' || (c < 0x20 && c != '\t') || c > 0x7E) {
                    return new V5BndPolicyTelemetry {
                        Valid = false,
                        ErrorCode = ErrV5PolicyMalformed,
                        ErrorMessage = "BND_POLICY line contains invalid control or non-ASCII characters."
                    };
                }
            }

            string trimmed = stdoutLine.Trim();
            if (!trimmed.StartsWith(V5PolicyPrefix, StringComparison.Ordinal)) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyMalformed,
                    ErrorMessage = "Line does not start with 'BND_POLICY '."
                };
            }

            string rest = trimmed.Substring(V5PolicyPrefix.Length);
            string[] tokens = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < tokens.Length; i++) {
                string tok = tokens[i];
                int eq = tok.IndexOf('=');
                if (eq <= 0 || eq == tok.Length - 1 || tok.IndexOf('=', eq + 1) >= 0) {
                    return new V5BndPolicyTelemetry {
                        Valid = false,
                        ErrorCode = ErrV5PolicyMalformed,
                        ErrorMessage = "Malformed key=value token in BND_POLICY line."
                    };
                }
                string key = tok.Substring(0, eq);
                string val = tok.Substring(eq + 1);
                if (!V5RequiredPolicyKeySet.Contains(key)) {
                    return new V5BndPolicyTelemetry {
                        Valid = false,
                        ErrorCode = ErrV5PolicyUnknownKey,
                        ErrorMessage = "Unexpected BND_POLICY key '" + key + "'."
                    };
                }
                if (map.ContainsKey(key)) {
                    return new V5BndPolicyTelemetry {
                        Valid = false,
                        ErrorCode = ErrV5PolicyDuplicateKey,
                        ErrorMessage = "Duplicate BND_POLICY key '" + key + "'."
                    };
                }
                map[key] = val;
            }

            for (int i = 0; i < V5RequiredPolicyKeys.Length; i++) {
                string reqKey = V5RequiredPolicyKeys[i];
                if (!map.ContainsKey(reqKey)) {
                    return new V5BndPolicyTelemetry {
                        Valid = false,
                        ErrorCode = ErrV5PolicyMissingKey,
                        ErrorMessage = "Missing required BND_POLICY key '" + reqKey + "'."
                    };
                }
            }

            string req = map["req"];
            string eff = map["eff"];
            string decision = map["decision"];
            string policySrc = map["policy_src"];
            string decodeEff = map["decode_bnd_eff"];
            string decodeDecision = map["decode_bnd_decision"];

            if (!V5ValidRequestedModes.Contains(req) ||
                !V5ValidEffectiveCodecs.Contains(eff) ||
                !V5ValidDecisions.Contains(decision) ||
                !IsSafeAsciiToken(policySrc, false) ||
                !string.Equals(decodeEff, "fp32", StringComparison.Ordinal) ||
                !V5ValidDecodeDecisions.Contains(decodeDecision)) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyInvalidValue,
                    ErrorMessage = "One or more BND_POLICY enum or token fields failed validation."
                };
            }

            long thresholdBytes;
            long chunk0Raw;
            long chunk0Wire;
            long totalRaw;
            long totalWire;
            if (!TryParseNonNegInt64Strict(map["threshold_bytes"], out thresholdBytes) ||
                thresholdBytes <= 0L ||
                !TryParseNonNegInt64Strict(map["chunk0_raw_bytes"], out chunk0Raw) ||
                !TryParseNonNegInt64Strict(map["chunk0_wire_bytes"], out chunk0Wire) ||
                !TryParseNonNegInt64Strict(map["total_raw_bytes"], out totalRaw) ||
                !TryParseNonNegInt64Strict(map["total_wire_bytes"], out totalWire)) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyInvalidValue,
                    ErrorMessage = "BND_POLICY byte fields must be valid non-negative integers (threshold_bytes > 0)."
                };
            }

            if (chunk0Wire > chunk0Raw ||
                totalWire > totalRaw ||
                totalRaw < chunk0Raw ||
                totalWire < chunk0Wire) {
                return new V5BndPolicyTelemetry {
                    Valid = false,
                    ErrorCode = ErrV5PolicyInvariant,
                    ErrorMessage = "BND_POLICY byte totals violate invariant (wire <= raw and total >= chunk0)."
                };
            }

            return new V5BndPolicyTelemetry {
                Valid = true,
                Req = req,
                Eff = eff,
                Decision = decision,
                ThresholdBytes = thresholdBytes,
                PolicySrc = policySrc,
                Chunk0RawBytes = chunk0Raw,
                Chunk0WireBytes = chunk0Wire,
                TotalRawBytes = totalRaw,
                TotalWireBytes = totalWire,
                DecodeBndEff = decodeEff,
                DecodeBndDecision = decodeDecision,
                Chunk0CompressionRatio = chunk0Wire > 0L ? (double)chunk0Raw / chunk0Wire : 0.0,
                TotalCompressionRatio = totalWire > 0L ? (double)totalRaw / totalWire : 0.0
            };
        }

        internal static CoResidentS1VramGuardResult EvaluateCoResidentS1VramGuard(
            double freeVramMiB,
            double hardCapMiB,
            double analyticalS1MiB,
            double palOverheadMarginMiB = V5DefaultPalOverheadMarginMiB)
        {
            if (!IsFiniteDouble(freeVramMiB) || freeVramMiB < 0.0 ||
                !IsFiniteDouble(hardCapMiB) || hardCapMiB < 0.0 ||
                !IsFiniteDouble(analyticalS1MiB) || analyticalS1MiB < 0.0 ||
                !IsFiniteDouble(palOverheadMarginMiB) || palOverheadMarginMiB < 0.0) {
                return new CoResidentS1VramGuardResult {
                    Valid = false,
                    SafeToLaunch = false,
                    Verdict = "invalid",
                    ErrorCode = ErrV5GuardInvalidInput,
                    ErrorMessage = "All VRAM guard values must be non-negative finite numbers in MiB.",
                    Summary = "Invalid co-resident s1 VRAM guard input."
                };
            }

            double guardedDemand = analyticalS1MiB + palOverheadMarginMiB;
            double effBudget = Math.Min(freeVramMiB, hardCapMiB);
            double headroom = effBudget - guardedDemand;
            bool fitsCap = guardedDemand <= hardCapMiB;
            bool fitsFree = guardedDemand <= freeVramMiB;
            bool safe = fitsCap && fitsFree;

            string verdict;
            string summary;
            if (safe) {
                verdict = "allow";
                summary = "Co-resident s1 VRAM guard PASS: guarded demand " +
                          guardedDemand.ToString("0.00", CultureInfo.InvariantCulture) + " MiB fits within cap " +
                          hardCapMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB and free VRAM " +
                          freeVramMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB (headroom " +
                          headroom.ToString("0.00", CultureInfo.InvariantCulture) + " MiB).";
            } else if (!fitsCap && !fitsFree) {
                verdict = "block_both";
                summary = "Co-resident s1 VRAM guard BLOCK: guarded demand " +
                          guardedDemand.ToString("0.00", CultureInfo.InvariantCulture) + " MiB (incl. " +
                          palOverheadMarginMiB.ToString("0.0", CultureInfo.InvariantCulture) + " MiB PAL margin) exceeds both hard cap (" +
                          hardCapMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB) and free VRAM (" +
                          freeVramMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB).";
            } else if (!fitsCap) {
                verdict = "block_cap";
                summary = "Co-resident s1 VRAM guard BLOCK: guarded demand " +
                          guardedDemand.ToString("0.00", CultureInfo.InvariantCulture) + " MiB exceeds hard cap " +
                          hardCapMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB (incl. " +
                          palOverheadMarginMiB.ToString("0.0", CultureInfo.InvariantCulture) + " MiB PAL margin).";
            } else {
                verdict = "block_free_vram";
                summary = "Co-resident s1 VRAM guard BLOCK: guarded demand " +
                          guardedDemand.ToString("0.00", CultureInfo.InvariantCulture) + " MiB exceeds free VRAM " +
                          freeVramMiB.ToString("0.00", CultureInfo.InvariantCulture) + " MiB (incl. " +
                          palOverheadMarginMiB.ToString("0.0", CultureInfo.InvariantCulture) + " MiB PAL margin).";
            }

            return new CoResidentS1VramGuardResult {
                Valid = true,
                SafeToLaunch = safe,
                FreeVramMiB = freeVramMiB,
                HardCapMiB = hardCapMiB,
                AnalyticalS1MiB = analyticalS1MiB,
                PalOverheadMarginMiB = palOverheadMarginMiB,
                GuardedDemandMiB = guardedDemand,
                EffectiveBudgetMiB = effBudget,
                HeadroomMiB = headroom,
                Verdict = verdict,
                Summary = summary
            };
        }

        // =====================================================================
        // 2. Conservative qwen4exp VRAM Calibration & Phantom +1 Layer Guard
        // =====================================================================

        internal static Qwen4RuntimeCalibrationResult ComputeQwen4RuntimeCalibration(Qwen4CalibrationInput input)
        {
            if (input == null || input.Ctx < 1 || input.Slots < 1 ||
                !IsFiniteDouble(input.KvMiB) || input.KvMiB < 0.0 ||
                !IsFiniteDouble(input.WeightsMiB) || input.WeightsMiB < 0.0 ||
                (input.OutputWeightMiB.HasValue && (!IsFiniteDouble(input.OutputWeightMiB.Value) || input.OutputWeightMiB.Value < 0.0))) {
                return new Qwen4RuntimeCalibrationResult {
                    Valid = false,
                    ErrorCode = ErrQwen4InvalidInput,
                    ErrorMessage = "Qwen4 calibration requires ctx >= 1, slots >= 1, and finite non-negative MiB values."
                };
            }

            int ctx = input.Ctx;
            int slots = input.Slots;
            double kvMiB = input.KvMiB;
            string lowId = (input.ModelId ?? "").Trim().ToLowerInvariant();
            int defTrunk = lowId.Contains("agnes") ? 48 : 40;
            int defRec = lowId.Contains("agnes") ? 36 : 30;
            int defFull = lowId.Contains("agnes") ? 13 : 11;

            int bc = input.BlockCount ?? 0;
            int nx = input.Nextn ?? 0;
            int trunk;
            int nRec;
            int nFull;
            if (bc > 0) {
                trunk = Math.Max(1, bc - nx);
                int total = bc;
                if (input.Recurrent != null && input.Recurrent.Length >= trunk) {
                    nRec = 0;
                    for (int i = 0; i < trunk; i++) {
                        if (input.Recurrent[i]) nRec++;
                    }
                    nFull = 0;
                    for (int i = 0; i < total; i++) {
                        if (i >= trunk || !input.Recurrent[i]) nFull++;
                    }
                } else {
                    int interval = (input.FullAttentionInterval.HasValue && input.FullAttentionInterval.Value > 0)
                        ? input.FullAttentionInterval.Value
                        : 4;
                    nRec = 0;
                    for (int i = 0; i < trunk; i++) {
                        if ((i + 1) % interval != 0) nRec++;
                    }
                    nFull = (trunk - nRec) + nx;
                }
            } else {
                trunk = defTrunk;
                nRec = defRec;
                nFull = defFull;
            }

            long nEmbd = PosOrDefault(input.NEmbd, 2048);
            long hc = PosOrDefault(input.Hc, 4);
            long hcLr = PosOrDefault(input.HcLr, 256);
            long hcDim = hc * nEmbd;
            long nHeads = PosOrDefault(input.NHeads, 16);
            long nKvHeads = PosOrDefault(input.NKvHeads, 2);
            long headDim = PosOrDefault(input.HeadDim, 256);
            long qDim = nHeads * headDim;
            long kvDim = nKvHeads * headDim;
            long hK = PosOrDefault(input.HK, 16);
            long hV = PosOrDefault(input.HV, 32);
            long ssmState = PosOrDefault(input.SsmState, 128);
            long qkDim = hK * ssmState;
            long vDim = hV * ssmState;
            long convDim = 2L * qkDim + vDim;
            long expCount = PosOrDefault(input.ExpertCount, 256);
            long expUsed = PosOrDefault(input.ExpertUsedCount, 8);
            long moeFf = PosOrDefault(input.MoeFf, 512);
            long shexpFf = PosOrDefault(input.ShexpFf, 512);
            long scratchFf = Math.Max(moeFf, shexpFf);
            bool hasPle = input.HasPle ?? true;
            long pleDim = PosOrDefault(input.PleDim, 128);
            long pleNgram = PosOrDefault(input.PleNgram, 3);
            long pleHpn = PosOrDefault(input.PleHeadsPerNgram, 8);
            long pleEmbDim = Math.Max(1L, pleNgram - 1L) * pleHpn * pleDim;
            long idxNh = PosOrDefault(input.IdxNh, 4);
            long idxDim = PosOrDefault(input.IdxDim, 128);
            long topK = PosOrDefault(input.TopK, 2048);
            const long kpool = 4L;
            long vocab = PosOrDefault(input.Vocab, 248320);
            int effectiveNextnForMtp = input.Nextn ?? 1;
            bool hasMtp = input.HasMtp ?? (effectiveNextnForMtp >= 1);

            int cap;
            if (slots == 1) {
                int def1x = ctx <= Qwen4Prefill1xThreshold ? Qwen4MaxPrefillChunk1x : Qwen4PrefillChunk1xLong;
                cap = Math.Max(Qwen4MaxPrefillChunk, Math.Min(def1x, Math.Max(Qwen4MaxPrefillChunk, ctx)));
            } else {
                cap = Math.Max(Qwen4MaxPrefillChunk, Math.Min(Qwen4PrefillChunk1xLong, Math.Max(Qwen4MaxPrefillChunk, ctx)));
            }
            long capL = cap;

            bool qsaCanTrigger = (slots == 1) && (ctx > topK + kpool - 1L);
            long maxBlocks = (ctx + kpool - 1L) / kpool + 1L;
            long nTopPool = topK / kpool;
            long rawRingCap = Math.Max(1024L, capL + kpool + 7L + 64L);
            long logitBatchCap = Math.Max(8L, slots);

            int mtpDraft = (hasMtp && slots == 1) ? 2 : 0;
            long nStateSlabs = mtpDraft > 0 ? (1L + mtpDraft) : 1L;
            long stateSlabs = (long)slots * nStateSlabs;
            const long mvMax = 8L;

            // Recurrent, PLE, and QSA indexer state buffers.
            long convSlab;
            long ssmLayer;
            long ssmSlab;
            long replay;
            long pleConv;
            long idxRing;
            long idxPool;
            long stateBytes;
            long prefillBytes;
            long fixedBytes;
            try {
                checked {
                    convSlab = stateSlabs * nRec * convDim * 3L * 4L;
                    ssmLayer = hV * ssmState * ssmState;
                    ssmSlab = Math.Max(nRec * ssmLayer, (nRec * ssmLayer) / 2L + ssmLayer) * slots * nStateSlabs * 4L;
                    replay = mtpDraft > 0 ? (long)nRec * mvMax * (2L * qkDim + vDim + 2L * hV) * 4L : 0L;
                    pleConv = hasPle ? stateSlabs * hcDim * 9L * 4L : 0L;
                    idxRing = qsaCanTrigger ? (long)nFull * rawRingCap * idxDim * 4L : 0L;
                    idxPool = qsaCanTrigger ? (long)nFull * maxBlocks * idxDim * 2L : 0L;
                    stateBytes = convSlab + ssmSlab + replay + pleConv + idxRing + idxPool;

                    // Prefill activation scratch buffers (qwen4_graph.hpp:5030-5122).
                    prefillBytes = capL * (1L + nEmbd + hcDim + hcDim + (hcLr + hc) + hcLr + hc + hcDim + nEmbd + nEmbd) * 4L;
                    if (hasPle) {
                        prefillBytes += capL * (pleEmbDim + hcDim + nEmbd + hcDim + hcDim) * 4L;
                    }
                    prefillBytes += capL * (2L * qDim + qDim + qDim + kvDim + kvDim + qDim) * 4L;
                    if (qsaCanTrigger) {
                        prefillBytes += capL * (idxNh * idxDim + idxDim + maxBlocks + nTopPool) * 4L;
                    }
                    prefillBytes += capL * ((convDim + vDim) + 2L * hV + hV + hV + qkDim + qkDim + vDim + vDim + vDim) * 4L;
                    prefillBytes += capL * (2L * scratchFf + scratchFf + scratchFf) * 4L;
                    if (expCount > 0L) {
                        prefillBytes += capL * (expCount + expUsed + expUsed + expUsed * moeFf + nEmbd) * 4L;
                    }

                    // Logits and MTP staging buffers (qwen4_graph.hpp:5124-5135).
                    fixedBytes = logitBatchCap * vocab * 4L;
                    if (mtpDraft > 0) {
                        fixedBytes += ((long)slots * hcDim + 256L * hcDim + 256L * hc * 2L * nEmbd + 256L * hcDim) * 4L;
                    }
                }
            } catch (OverflowException) {
                return new Qwen4RuntimeCalibrationResult {
                    Valid = false,
                    ErrorCode = ErrQwen4InvalidInput,
                    ErrorMessage = "Model geometry buffer calculation overflowed safe 64-bit integer bounds."
                };
            }

            double shortlistMiB = 0.0;
            if (mtpDraft > 0) {
                long slRows = Math.Min((long)Qwen4DefaultMtpShortlist, vocab);
                if (input.OutputWeightMiB.HasValue && input.OutputWeightMiB.Value > 0.0 && vocab > 0L) {
                    shortlistMiB = input.OutputWeightMiB.Value * (slRows / (double)vocab) + (slRows * 4.0) / (1024.0 * 1024.0);
                } else {
                    shortlistMiB = Qwen4ShortlistFallbackMiB;
                }
            }

            const double bytesPerMiB = 1024.0 * 1024.0;
            double stateMiB = stateBytes / bytesPerMiB;
            double prefillMiB = prefillBytes / bytesPerMiB;
            double fixedMiB = fixedBytes / bytesPerMiB;
            double overheadMiB = (stateBytes + prefillBytes + fixedBytes) / bytesPerMiB + shortlistMiB + Qwen4RuntimeSafetyMiB;
            bool vmmExpected = (kvMiB * bytesPerMiB) >= Qwen4VmmAutoThresholdBytes;

            var warnings = new List<string>();
            if (slots == 1 && ctx <= Qwen4Prefill1xThreshold && cap > Qwen4PrefillChunk1xLong) {
                warnings.Add(
                    "qwen4exp ctx=" + ctx.ToString(CultureInfo.InvariantCulture) +
                    " (<=16384) selects prefill_chunk_cap=" + cap.ToString(CultureInfo.InvariantCulture) +
                    " (higher activation scratch than ctx>16384 cap=1024); included in required_vram_mb.");
            }
            if (vmmExpected) {
                warnings.Add(
                    "qwen4exp enables lazy VMM paged KV when static KV >= 256 MiB; " +
                    "boot VRAM may be lower than required_vram_mb until the full context fills.");
            }

            double totalReqDouble = Math.Ceiling(input.WeightsMiB + kvMiB + overheadMiB);
            if (!IsFiniteDouble(totalReqDouble) || totalReqDouble < 0.0 || totalReqDouble > int.MaxValue) {
                return new Qwen4RuntimeCalibrationResult {
                    Valid = false,
                    ErrorCode = ErrQwen4InvalidInput,
                    ErrorMessage = "Required VRAM calculation exceeded safe 32-bit integer bounds."
                };
            }
            int totalReqMiB = (int)totalReqDouble;
            return new Qwen4RuntimeCalibrationResult {
                Valid = true,
                TrunkLayers = trunk,
                RecurrentLayers = nRec,
                FullAttentionLayers = nFull,
                PrefillChunkCap = cap,
                QsaCanTrigger = qsaCanTrigger,
                VmmExpected = vmmExpected,
                MtpDraftDepth = mtpDraft,
                StateMiB = stateMiB,
                PrefillScratchMiB = prefillMiB,
                FixedStagingMiB = fixedMiB,
                ShortlistMiB = shortlistMiB,
                SafetyMiB = Qwen4RuntimeSafetyMiB,
                RuntimeOverheadMiB = overheadMiB,
                TotalRequiredVramMiB = totalReqMiB,
                Warnings = warnings.ToArray()
            };
        }

        static long PosOrDefault(int? value, long fallback)
        {
            return (value.HasValue && value.Value > 0) ? value.Value : fallback;
        }

        internal static EffectivePipelineLayersResult ComputeEffectivePipelineLayers(
            int totalLayers,
            int nextnHeads,
            int rankCount)
        {
            if (totalLayers <= 0 || nextnHeads < 0 || rankCount <= 0) {
                return new EffectivePipelineLayersResult {
                    Valid = false,
                    TotalLayersInput = totalLayers,
                    NextnHeads = nextnHeads,
                    RankCount = rankCount,
                    ErrorCode = ErrLayersInvalidInput,
                    ErrorMessage = "totalLayers and rankCount must be >= 1, and nextnHeads must be >= 0.",
                    Summary = "Invalid pipeline layer count parameters."
                };
            }

            int nextnLayerCount = nextnHeads > 0 ? 1 : 0;
            int trunkLayers = Math.Max(0, totalLayers - nextnLayerCount);
            long trunkLocalHeadsL = nextnHeads > 0 ? ((long)nextnHeads + (long)rankCount - 1L) / (long)rankCount : 0L;
            int trunkLocalHeads = trunkLocalHeadsL > int.MaxValue ? int.MaxValue : (int)trunkLocalHeadsL;

            // Mirror planner.py:4602 -- nextn keeps full kv_heads on each rank, never adding phantom +1 layers.
            long naiveNextnCountL = (nextnHeads > 0 && rankCount > 1 && nextnHeads > trunkLocalHeadsL)
                ? ((long)nextnHeads + trunkLocalHeadsL - 1L) / trunkLocalHeadsL
                : (long)nextnLayerCount;
            long naiveTotalL = (long)trunkLayers + naiveNextnCountL;
            int naiveTotal = naiveTotalL > int.MaxValue ? int.MaxValue : (int)naiveTotalL;
            int avoided = Math.Max(0, naiveTotal - totalLayers);

            string summary = "Effective pipeline layers: " + totalLayers.ToString(CultureInfo.InvariantCulture) +
                             " (trunk=" + trunkLayers.ToString(CultureInfo.InvariantCulture) +
                             ", nextn_layers=" + nextnLayerCount.ToString(CultureInfo.InvariantCulture) +
                             ", ranks=" + rankCount.ToString(CultureInfo.InvariantCulture) +
                             (avoided > 0
                                 ? "; prevented " + avoided.ToString(CultureInfo.InvariantCulture) +
                                   " phantom double-counted layer vs naive " + naiveTotal.ToString(CultureInfo.InvariantCulture) + ")."
                                 : ").");

            return new EffectivePipelineLayersResult {
                Valid = true,
                TotalLayersInput = totalLayers,
                TrunkLayers = trunkLayers,
                NextnHeads = nextnHeads,
                RankCount = rankCount,
                NextnPipelineLayerCount = nextnLayerCount,
                TrunkLocalHeadsPerRank = trunkLocalHeads,
                EffectiveLayers = totalLayers,
                NaiveDoubleCountedLayers = naiveTotal,
                PhantomLayersAvoided = avoided,
                PhantomGuardTriggered = avoided > 0,
                Summary = summary
            };
        }

        // =====================================================================
        // 3. cli_r14f v1.2 Pure-ASCII Pipe Fallback & Platform Example Path
        // =====================================================================

        internal static bool IsPureAscii(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            for (int i = 0; i < text.Length; i++) {
                if (text[i] > 0x7F) return false;
            }
            return true;
        }

        internal static string FormatConsoleSafeText(string text, bool utf8Supported)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (utf8Supported) return text;

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (c <= 0x7F) {
                    sb.Append(c);
                    continue;
                }

                switch (c) {
                    case '\u2014': sb.Append("--"); break;       // em dash
                    case '\u2013': sb.Append('-'); break;        // en dash
                    case '\u2192': sb.Append("->"); break;       // right arrow
                    case '\u2190': sb.Append("<-"); break;       // left arrow
                    case '\u2194': sb.Append("<->"); break;      // left-right arrow
                    case '\u00d7': sb.Append('x'); break;        // multiplication sign
                    case '\u00b7': sb.Append('*'); break;        // middle dot
                    case '\u2022': sb.Append('*'); break;        // bullet
                    case '\u2713':
                    case '\u2714': sb.Append("[OK]"); break;     // check marks
                    case '\u2717':
                    case '\u2718': sb.Append("[FAIL]"); break;   // cross marks
                    case '\u26a0': sb.Append("[WARN]"); break;   // warning sign
                    case '\u2018':
                    case '\u2019': sb.Append('\''); break;       // curly single quotes
                    case '\u201c':
                    case '\u201d': sb.Append('"'); break;        // curly double quotes
                    case '\u2026': sb.Append("..."); break;      // ellipsis
                    case '\u00a0': sb.Append(' '); break;        // non-breaking space
                    case '\u2265': sb.Append(">="); break;       // greater-or-equal
                    case '\u2264': sb.Append("<="); break;       // less-or-equal
                    case '\u00b1': sb.Append("+/-"); break;      // plus-minus
                    case '\u2248': sb.Append('~'); break;        // approximately equal
                    case '\u00b0': break;                        // degree sign (matches cli_r14f v1.2)
                    case '\ufe0e':
                    case '\ufe0f':
                    case '\u200b':
                    case '\u200d':
                        break;                                   // variation selectors / zero-width joiners
                    default:
                        if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) {
                            i++;
                        }
                        sb.Append('?');
                        break;
                }
            }
            return sb.ToString();
        }

        internal static bool TryFormatPlatformExampleModelPath(
            bool isWindows,
            string fileName,
            out string formattedPath,
            out string errorMessage)
        {
            formattedPath = null;
            errorMessage = null;

            string effective = string.IsNullOrWhiteSpace(fileName) ? DefaultExampleModelFileName : fileName;
            if (effective.Length > MaxExampleFileNameLength) {
                errorMessage = "Model file name exceeds maximum length of 128 characters.";
                return false;
            }
            if (effective[0] == ' ' || effective[effective.Length - 1] == ' ' ||
                effective[0] == '.' || effective[effective.Length - 1] == '.') {
                errorMessage = "Model file name cannot start or end with a space or dot.";
                return false;
            }
            if (effective.IndexOf("..", StringComparison.Ordinal) >= 0) {
                errorMessage = "Model file name cannot contain path traversal sequences ('..').";
                return false;
            }

            for (int i = 0; i < effective.Length; i++) {
                char c = effective[i];
                if (c < 0x20 || c >= 0x7F) {
                    errorMessage = "Model file name contains control or non-ASCII characters.";
                    return false;
                }
                if (c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' ||
                    c == '"' || c == '<' || c == '>' || c == '|') {
                    errorMessage = "Model file name contains forbidden path or shell characters.";
                    return false;
                }
            }

            int dotIdx = effective.IndexOf('.');
            string baseName = dotIdx >= 0 ? effective.Substring(0, dotIdx) : effective;
            if (WindowsReservedBaseNames.Contains(baseName)) {
                errorMessage = "Model file name cannot use a reserved Windows device name.";
                return false;
            }

            formattedPath = (isWindows ? WindowsExampleModelDir : PosixExampleModelDir) + effective;
            return true;
        }

        internal static string FormatPlatformExampleModelPath(
            bool isWindows,
            string fileName = DefaultExampleModelFileName)
        {
            string formatted;
            string error;
            if (!TryFormatPlatformExampleModelPath(isWindows, fileName, out formatted, out error)) {
                throw new ArgumentException(error, nameof(fileName));
            }
            return formatted;
        }

        // =====================================================================
        // Instance Facade Helpers (called via ArcaneWorkbenchServices)
        // =====================================================================

        internal V5BoundaryDecisionResult ResolveBoundaryDecision(
            string requestedMode,
            long rawChunkBytes,
            int rows,
            long thresholdBytes = V5DefaultAutoThresholdBytes)
        {
            return ResolveV5BoundaryDecision(requestedMode, rawChunkBytes, rows, thresholdBytes);
        }

        internal V5BndPolicyTelemetry ParseBndPolicyLine(string stdoutLine)
        {
            return ParseV5BndPolicyLine(stdoutLine);
        }

        internal CoResidentS1VramGuardResult EvaluateS1VramGuard(
            double freeVramMiB,
            double hardCapMiB,
            double analyticalS1MiB,
            double palOverheadMarginMiB = V5DefaultPalOverheadMarginMiB)
        {
            return EvaluateCoResidentS1VramGuard(freeVramMiB, hardCapMiB, analyticalS1MiB, palOverheadMarginMiB);
        }

        internal Qwen4RuntimeCalibrationResult CalibrateQwen4Runtime(Qwen4CalibrationInput input)
        {
            return ComputeQwen4RuntimeCalibration(input);
        }

        internal EffectivePipelineLayersResult EffectivePipelineLayers(int totalLayers, int nextnHeads, int rankCount)
        {
            return ComputeEffectivePipelineLayers(totalLayers, nextnHeads, rankCount);
        }

        internal string FormatConsoleSafe(string text, bool utf8Supported)
        {
            return FormatConsoleSafeText(text, utf8Supported);
        }

        internal string FormatExampleModelPath(bool isWindows, string fileName = DefaultExampleModelFileName)
        {
            return FormatPlatformExampleModelPath(isWindows, fileName);
        }

        internal Win32AtomicRetryDecision ClassifyRenameError(string errorCode, int? win32ErrorCode = null)
        {
            return Win32AtomicStatePolicy.ClassifyRenameError(errorCode, win32ErrorCode);
        }

        internal int[] GetBackoffScheduleMs()
        {
            return Win32AtomicStatePolicy.GetBackoffScheduleMs();
        }

        internal PeersSnapshotDirtyTracker CreateDirtyTracker(long warningRateLimitMs = Win32AtomicStatePolicy.DefaultWarningRateLimitMs)
        {
            return new PeersSnapshotDirtyTracker(warningRateLimitMs);
        }
    }
}
