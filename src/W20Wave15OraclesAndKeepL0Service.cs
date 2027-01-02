// Pure C# 7.3 / .NET Framework 4.8 services for Wave 15 parity:
//   1. Issue #925 AMD PAL 64 KiB cliff FP32 H2D chunking oracle (pure math, byte-exact
//      split/reassemble + SHA-256, ABBA/BAAB plan builder, fail-closed gate evaluator).
//   2. Issue #928 LoomKV FP16 compact wire transit & break-even calculator (Wave 10/11
//      measured receipts strictly separated from model assumptions).
//   3. Issue #931 Qwen4-35B-A3B Ko-DFlash2 vs DBlaze-FT screening oracle (live HF metadata
//      snapshot, strict config-contract comparator, plan builder, fail-closed gate).
//   4. Issue #932 NemoChonk Nano runner-up A2 vs 3rd MTP guess C oracle (expected tokens,
//      local step economics vs linear & NC10 drop-C, serial toy oracle, rescue gate).
//   5. Dense K1 Phase 2 (WCS/WCA) slice advisory (512 MiB stash headroom, 12 MiB cap,
//      rollback semantics) + Opt-In K12 KeepL0 exact integer byte/ratio math and fail-closed
//      host-cache policy (hc_env_slots = 0 when keepL0 && q8).
//   6. M8/M9 BMG-G31 silicon parity reference summary & native loop architecture whitelist
//      ("inkling2", "inkling2_loop" ONLY -> "dory2" == false), with calm user-facing copy.
//
// Pure managed C# 7.3, pure ASCII, net48-compatible (no unsafe, no Double.IsFinite).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArcaneDesktop
{
    // =========================================================================
    // Shared Data Contracts
    // =========================================================================

    internal sealed class Wave15MeasuredPalHotEntry
    {
        internal long Bytes { get; set; }
        internal string Label { get; set; } = "";
        internal double AmdH2dUs { get; set; }
        internal double? E2eP50Us { get; set; }
        internal double? E2eP95Us { get; set; }
        internal double? E2eP99Us { get; set; }
        internal string Tag { get; set; } = "";
    }

    internal sealed class Wave15IdleProbeEntry
    {
        internal string Owner { get; set; } = "";
        internal long Bytes { get; set; }
        internal int IdleMs { get; set; }
        internal double B70D2hUs { get; set; }
        internal double AmdH2dUs { get; set; }
        internal double TotalUs { get; set; }
        internal string Tag { get; set; } = "";
    }

    internal sealed class PalChunkSpan
    {
        internal long Offset { get; set; }
        internal long Length { get; set; }
    }

    internal sealed class PalByteExactSplitResult
    {
        internal long TotalBytes { get; set; }
        internal long MaxChunkBytes { get; set; }
        internal int ChunkCount { get; set; }
        internal long[] ChunkLengths { get; set; } = Array.Empty<long>();
        internal bool ByteExact { get; set; }
        internal string Sha256Orig { get; set; } = "";
        internal string Sha256Reassembled { get; set; } = "";
        internal string MeasuredSplitUs { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string SiliconStatus { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class PalArithmeticScreeningRow
    {
        internal long Bytes { get; set; }
        internal double KiB { get; set; }
        internal double Fp32D4096Rows { get; set; }
        internal long[] ChunkLengths { get; set; } = Array.Empty<long>();
        internal int ChunkCount { get; set; }
        internal double? WholeWaveSHotUs { get; set; }
        internal double PerExtraEnqueueUsAssumption { get; set; }
        internal double? ArithmeticSumUs { get; set; }
        internal double? ArithmeticDeltaPct { get; set; }
        internal double? BreakEvenExtraEnqueueUs { get; set; }
        internal long[] MissingChunkSizes { get; set; } = Array.Empty<long>();
        internal string Tag { get; set; } = "";
        internal string MeasuredSplitUs { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string IdleAgeSplitPrediction { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string NativeE2eSpeedup { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class PalArithmeticScreeningTable
    {
        internal string SchemaVersion { get; set; } = "1.0";
        internal int Issue { get; set; } = 925;
        internal string Mode { get; set; } = "arithmetic_screening_only";
        internal long Fp32D4096M4Bytes { get; set; }
        internal long Fp32D4096M6Bytes { get; set; }
        internal long Fp32D4096M8Bytes { get; set; }
        internal long MaxChunkBytes { get; set; }
        internal PalArithmeticScreeningRow[] Rows { get; set; } = Array.Empty<PalArithmeticScreeningRow>();
        internal Wave15IdleProbeEntry[] WaveUIdleAgeControls { get; set; } = Array.Empty<Wave15IdleProbeEntry>();
        internal string SiliconStatus { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class PalAbbaTrial
    {
        internal int TrialId { get; set; }
        internal int PairId { get; set; }
        internal string Owner { get; set; } = "";
        internal int IdleMs { get; set; }
        internal long Bytes { get; set; }
        internal string Arm { get; set; } = "";
        internal int ChunkCount { get; set; }
        internal long[] ChunkLengths { get; set; } = Array.Empty<long>();
        internal string MeasuredWallP50Us { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string MeasuredWallP95Us { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string MeasuredWallP99Us { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string MeasuredDeviceUs { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class PalAbbaPlan
    {
        internal int Issue { get; set; } = 925;
        internal string Status { get; set; } = "PLAN_ONLY_UNMEASURED";
        internal string Owner { get; set; } = "";
        internal bool DefaultChanged { get; set; }
        internal bool WholeWriteFallbackRetained { get; set; } = true;
        internal bool InOrderQueuePreserved { get; set; } = true;
        internal int[] IdleAgesMs { get; set; } = Array.Empty<int>();
        internal long[] SizesBytes { get; set; } = Array.Empty<long>();
        internal int TotalTrials { get; set; }
        internal PalAbbaTrial[] Schedule { get; set; } = Array.Empty<PalAbbaTrial>();
    }

    internal sealed class PalGateArmStats
    {
        internal string Owner { get; set; } = "";
        internal int IdleMs { get; set; }
        internal long Bytes { get; set; }
        internal double WallP50Us { get; set; }
        internal double WallP95Us { get; set; }
        internal double WallP99Us { get; set; }
        internal bool ByteExact { get; set; }
    }

    internal sealed class PalGateResult
    {
        internal string Verdict { get; set; } = "";
        internal string[] Reasons { get; set; } = Array.Empty<string>();
        internal double? P50GainPct { get; set; }
        internal double? P95RegressionPct { get; set; }
        internal double? P99RegressionPct { get; set; }
    }

    internal sealed class LoomKvMeasuredReceipt
    {
        internal string Key { get; set; } = "";
        internal string Tag { get; set; } = "";
        internal string Shape { get; set; } = "";
        internal long Tiles { get; set; }
        internal long RawTileBytes { get; set; }
        internal long RawTotalBytes { get; set; }
        internal long HeaderBytes { get; set; }
        internal double WireRatio { get; set; }
        internal double PayloadRatio { get; set; }
        internal double KRatio { get; set; }
        internal double VRatio { get; set; }
        internal double EncodeGbps { get; set; }
        internal double DecodeGbps { get; set; }
        internal int RawFb { get; set; }
        internal int Err { get; set; }
        internal int WireDiff { get; set; }
        internal long PaddedReadbackBytes { get; set; }
        internal string CompactWireMeasured { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class LoomKvPaddedSlotResult
    {
        internal long Tiles { get; set; }
        internal long RawTileBytes { get; set; }
        internal long HeaderBytes { get; set; }
        internal long RawTotalBytes { get; set; }
        internal long PaddedTotalBytes { get; set; }
        internal double PaddedVsRawRatio { get; set; }
        internal bool ExceedsRaw { get; set; }
    }

    internal sealed class LoomKvCompactOffsetResult
    {
        internal string Tag { get; set; } = "MODEL_ASSUMPTION_COMPACT_LAYOUT";
        internal long Tiles { get; set; }
        internal long RawTotalBytes { get; set; }
        internal long LogicalPackedBytesCeil { get; set; }
        internal long OffsetEntryBytes { get; set; }
        internal long OffsetTableEntries { get; set; }
        internal long OffsetTableBytes { get; set; }
        internal long CompactWireBytes { get; set; }
        internal double EffectiveWireRatio { get; set; }
        internal bool SmallerThanRaw { get; set; }
        internal long WorstCaseFallbackWireBytes { get; set; }
        internal string MeasuredWireTransit { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class LoomKvTransitModelResult
    {
        internal string Tag { get; set; } = "MODEL_ASSUMPTION_NO_COMPACTION_CONTENTION";
        internal double EncodeSingleMs { get; set; }
        internal double WireSingleMs { get; set; }
        internal double DecodeSingleMs { get; set; }
        internal double CompactMs { get; set; }
        internal double OverheadMs { get; set; }
        internal double RawSingleMs { get; set; }
        internal double SerializedCompressedMsPerRawGb { get; set; }
        internal double SerializedRawMsPerRawGb { get; set; }
        internal bool SerializedBeatsRaw { get; set; }
        internal double? BreakEvenLinkGbps { get; set; }
        internal string BreakEvenStatus { get; set; } = "";
        internal double IdealPipeStageMsPerRawGb { get; set; }
        internal double IdealPipeEffectiveRawGbps { get; set; }
        internal double IdealPipeDeltaVsRawLinkPct { get; set; }
        internal string IdealPipeBottleneckStage { get; set; } = "";
        internal string IdealPipeStatus { get; set; } = "";
        internal string MeasuredCompactTransit { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class LoomKvReceiptReportEntry
    {
        internal LoomKvMeasuredReceipt MeasuredReceipt { get; set; }
        internal LoomKvPaddedSlotResult PaddedSlotCheck { get; set; }
        internal LoomKvCompactOffsetResult CompactWithU64Offsets { get; set; }
        internal LoomKvTransitModelResult ModelOneWay { get; set; }
        internal LoomKvTransitModelResult ModelEvictPlusRestore2Trip { get; set; }
        internal LoomKvTransitModelResult ModelPaddedSlotOneWay { get; set; }
    }

    internal sealed class LoomKvReceiptReport
    {
        internal int Issue { get; set; } = 928;
        internal double LinkGbpsAssumption { get; set; }
        internal Dictionary<string, LoomKvReceiptReportEntry> Entries { get; set; } =
            new Dictionary<string, LoomKvReceiptReportEntry>(StringComparer.Ordinal);
        internal string CompactWireSiliconStatus { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class Qwen4DrafterMetadata
    {
        internal string Key { get; set; } = "";
        internal string RepoId { get; set; } = "";
        internal string RevisionSha { get; set; } = "";
        internal string LicenseSpdx { get; set; } = "";
        internal long ModelSafetensorsBytes { get; set; }
        internal string ModelSafetensorsSha256 { get; set; } = "";
        internal bool WeightsFetched { get; set; }
        internal string NativeB70Status { get; set; } = "";
        internal double? NativeB70TokS { get; set; }
        internal string MetadataTag { get; set; } = "";
        internal Dictionary<string, object> ConfigContract { get; set; }
    }

    internal sealed class Qwen4ConfigDiffEntry
    {
        internal object A { get; set; }
        internal object B { get; set; }
    }

    internal sealed class Qwen4ConfigComparisonResult
    {
        internal bool FullJsonEqual { get; set; }
        internal bool ContractMatch { get; set; }
        internal Dictionary<string, Qwen4ConfigDiffEntry> ContractDiffs { get; set; } =
            new Dictionary<string, Qwen4ConfigDiffEntry>(StringComparer.Ordinal);
        internal bool MetadataOnly { get; set; } = true;
        internal string TensorKeyShapeDtypeParity { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string FeatureTapRuntimeParity { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
        internal string LoaderParity { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class Qwen4ScreeningRunSpec
    {
        internal int ContextTokens { get; set; }
        internal int OutputTokens { get; set; }
        internal string CacheState { get; set; } = "";
        internal string Task { get; set; } = "";
        internal string Lang { get; set; } = "";
        internal string Arm { get; set; } = "";
        internal string KvMode { get; set; } = "f16_lossless";
        internal int Slots { get; set; } = 1;
        internal int SpecK { get; set; }
        internal bool MtpEnabled { get; set; }
        internal bool TrustRemoteCode { get; set; }
        internal string MeasuredGoodputJobsPerMin { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class Qwen4ScreeningPlan
    {
        internal int Issue { get; set; } = 931;
        internal string Status { get; set; } = "PLAN_ONLY_UNMEASURED";
        internal bool DefaultChanged { get; set; }
        internal bool DiscoveryAliasesAdded { get; set; }
        internal bool TrustRemoteCode { get; set; }
        internal bool SameTargetHashRequired { get; set; } = true;
        internal bool BeatingRadixArkAlonePasses { get; set; }
        internal int TotalRunsPlanned { get; set; }
        internal Qwen4ScreeningRunSpec[] Matrix { get; set; } = Array.Empty<Qwen4ScreeningRunSpec>();
    }

    internal sealed class Qwen4OracleSpec
    {
        internal string TargetHash { get; set; } = "";
        internal string KvMode { get; set; } = "";
    }

    internal sealed class Qwen4RunMetrics
    {
        internal string TargetHash { get; set; } = "";
        internal string KvMode { get; set; } = "";
        internal int Slots { get; set; }
        internal bool CommittedIdsExactVsOracle { get; set; }
        internal bool ToolArgsExact { get; set; }
        internal bool EditTestsPass { get; set; }
        internal bool EdgeChecksPass { get; set; }
        internal bool SeededSamplingOk { get; set; }
        internal int DriftCount { get; set; }
        internal int SpillCount { get; set; }
        internal int GpuFaultCount { get; set; }
        internal bool VramReserveViolated { get; set; }
        internal double IntendedMixJobsPerMin { get; set; }
        internal double EnglishJobsPerMin { get; set; }
        internal double P95GapMs { get; set; }
    }

    internal sealed class Qwen4GateResult
    {
        internal string Verdict { get; set; } = "";
        internal string[] Reasons { get; set; } = Array.Empty<string>();
        internal double? IntendedMixGainVsFtPct { get; set; }
        internal double? EnglishDeltaVsFtPct { get; set; }
        internal double? P95GapRegressionVsFtPct { get; set; }
        internal bool? BeatsRadixArk { get; set; }
        internal bool DefaultChanged { get; set; }
    }

    internal sealed class Qwen4MetadataSummary
    {
        internal int Issue { get; set; } = 931;
        internal string SnapshotUtc { get; set; } = W20Wave15OraclesAndKeepL0Service.Qwen4HfSnapshotUtc;
        internal bool WeightsFetched { get; set; }
        internal bool ExternalClaimsComparableToB70 { get; set; }
        internal Dictionary<string, Qwen4DrafterMetadata> Drafters { get; set; } =
            new Dictionary<string, Qwen4DrafterMetadata>(StringComparer.Ordinal);
        internal Qwen4ConfigComparisonResult KoVsRadixArkContractDiff { get; set; }
    }

    internal sealed class MtpExpectedTokensResult
    {
        internal string Tag { get; set; } = "MODEL_ASSUMPTION_FIXED_PREFIX_LOCAL_SCREEN";
        internal int VerifierWidth { get; set; } = W20Wave15OraclesAndKeepL0Service.MtpVerifierWidth;
        internal double ETokensLinearChain { get; set; }
        internal double ETokensRunnerUpBranch { get; set; }
        internal double ETokensDropCCtl { get; set; }
        internal double LocalDeltaBranchMinusLinear { get; set; }
        internal double LocalDeltaBranchMinusDropC { get; set; }
        internal bool BranchBeatsLinearInTokens { get; set; }
    }

    internal sealed class MtpStepEconomicsResult
    {
        internal string Tag { get; set; } = "MODEL_ASSUMPTION_LOCAL_STEP_ECONOMICS";
        internal MtpExpectedTokensResult Tokens { get; set; }
        internal double LinearStepMs { get; set; }
        internal double BranchStepMs { get; set; }
        internal double DropCStepMs { get; set; }
        internal double NetBranchOverheadMs { get; set; }
        internal double LinearTokS { get; set; }
        internal double BranchTokS { get; set; }
        internal double DropCTokS { get; set; }
        internal double GainVsLinearPct { get; set; }
        internal double GainVsDropCPct { get; set; }
        internal double MinGainPct { get; set; }
        internal double RequiredPRescueVsLinear { get; set; }
        internal double RequiredPRescueVsDropC { get; set; }
        internal bool ClearsLocalScreen { get; set; }
        internal string NativeB70Measured { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class MtpOracleStep
    {
        internal string PromptId { get; set; }
        internal int A { get; set; }
        internal int A2 { get; set; }
        internal int B { get; set; }
        internal int C { get; set; }
        internal int T0 { get; set; }
        internal int T1IfA { get; set; }
        internal int T2IfAb { get; set; }
        internal int T3IfAbc { get; set; }
        internal int T1IfA2 { get; set; }
        internal int RemainingBudget { get; set; } = W20Wave15OraclesAndKeepL0Service.MtpVerifierWidth;
        internal int? EosTokenId { get; set; }
        internal bool ChainTruncated { get; set; }
        internal double Margin { get; set; }
        internal bool ScoreATie { get; set; }
    }

    internal sealed class MtpOracleStepResult
    {
        internal string PromptId { get; set; }
        internal bool Eligible { get; set; }
        internal double Margin { get; set; }
        internal bool ScoreATie { get; set; }
        internal int RescueScore { get; set; }
        internal int[] LinearCommit { get; set; } = Array.Empty<int>();
        internal int[] BranchCommit { get; set; } = Array.Empty<int>();
        internal int[] DropCCommit { get; set; } = Array.Empty<int>();
        internal bool BranchMatchesLinearPrefixOracle { get; set; }
    }

    internal sealed class MtpRescueTraceSummary
    {
        internal int TotalSteps { get; set; }
        internal int EligibleSteps { get; set; }
        internal int BranchActivatedSteps { get; set; }
        internal double? MarginMaxGate { get; set; }
        internal int RescuesPlus1 { get; set; }
        internal int Lost3rdMinus1 { get; set; }
        internal int Neutral0 { get; set; }
        internal int NetRescueScore { get; set; }
        internal int LinearTokens { get; set; }
        internal int GatedBranchTokens { get; set; }
        internal int DropCTokens { get; set; }
        internal string Tag { get; set; } = "LOCAL_TRACE_SCREEN_ONLY_NOT_E2E_CLAIM";
    }

    internal sealed class MtpRescueGateResult
    {
        internal string Verdict { get; set; } = "";
        internal string[] OverlapPromptIds { get; set; } = Array.Empty<string>();
        internal string[] Reasons { get; set; } = Array.Empty<string>();
        internal MtpRescueTraceSummary Trace { get; set; }
        internal double? LinearTokS { get; set; }
        internal double? DropCTokS { get; set; }
        internal double? GatedBranchTokS { get; set; }
        internal double? GainVsLinearPct { get; set; }
        internal double? GainVsDropCPct { get; set; }
        internal string NativeB70Status { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    internal sealed class NemochonkDefaultReport
    {
        internal int Issue { get; set; } = 932;
        internal MtpStepEconomicsResult[] IllustrativeBreakevenGrid { get; set; } = Array.Empty<MtpStepEconomicsResult>();
        internal string NativeB70RescueCounts { get; set; } = W20Wave15OraclesAndKeepL0Service.NotMeasured;
    }

    // =========================================================================
    // Dense K1 Phase 2 & Opt-In K12 KeepL0 Data Contracts
    // =========================================================================

    internal sealed class KeepL0Policy
    {
        internal int NumLayers { get; set; }
        internal int NKvHeads { get; set; }
        internal int HeadDim { get; set; }
        internal float OtherKvBytesPerElem { get; set; } = 17.0f / 16.0f;
        internal int FullAttnInterval { get; set; } = 1;
        internal bool KeepL0KeysFp16 { get; set; } = true;
    }

    internal sealed class KeepL0LayerKvBytes
    {
        internal ulong KBytes { get; set; }
        internal ulong KScBytes { get; set; }
        internal ulong VBytes { get; set; }
        internal ulong VScBytes { get; set; }
        internal bool Ok { get; set; }

        internal bool TryTotal(out ulong total)
        {
            total = 0;
            if (!Ok) return false;
            try {
                checked {
                    ulong s1 = KBytes + KScBytes;
                    ulong s2 = VBytes + VScBytes;
                    total = s1 + s2;
                }
                return true;
            } catch (OverflowException) {
                total = 0;
                return false;
            }
        }
    }

    internal sealed class KeepL0HostCacheDecision
    {
        internal bool KeepL0Requested { get; set; }
        internal bool KeepL0Active { get; set; }
        internal string KvMode { get; set; } = "";
        internal int HcEnvSlots { get; set; }
        internal bool HostPrefixCacheEnabled { get; set; }
        internal bool WarmRestoreEnabled { get; set; }
        internal bool LayoutOk { get; set; }
        internal ulong ExtraBytesPerTok { get; set; }
        internal double CapacityRatio { get; set; } = double.NaN;
        internal string ReasonCode { get; set; } = "";
        internal string PlainEnglishReason { get; set; } = "";
        internal string UserAdvisory { get; set; } = "";
    }

    internal sealed class DenseK1SliceJobState
    {
        internal bool Active { get; set; }
        internal int Slot { get; set; } = -1;
        internal int Pos0 { get; set; }
        internal int M { get; set; }
        internal bool ComputeLogits { get; set; }
        internal int NextLayer { get; set; }
        internal int LayerLimit { get; set; }
        internal int LcpTarget { get; set; }
        internal ulong LcpSaved { get; set; }
        internal bool LcpArmed { get; set; }
        internal bool TokensQuarantinedOnWaitError { get; set; }
    }

    internal sealed class DenseK1SliceAdvisory
    {
        internal bool Enabled { get; set; }
        internal int RequestedLayerSlice { get; set; }
        internal ulong StashBytes { get; set; }
        internal double StashMiB { get; set; }
        internal int SliceCount { get; set; }
        internal int LastSliceLayers { get; set; }
        internal int SliceTokenArrayLength { get; set; }
        internal string ReasonCode { get; set; } = "";
        internal string PlainEnglishReason { get; set; } = "";
        internal string RollbackSemantics { get; set; } = "";
    }

    // =========================================================================
    // M8/M9 Silicon Parity & Native Loop Gate Data Contracts
    // =========================================================================

    internal sealed class NativeLoopGateDecision
    {
        internal string Architecture { get; set; } = "";
        internal bool Allowed { get; set; }
        internal string ReasonCode { get; set; } = "";
        internal string UserAdvisory { get; set; } = "";
    }

    internal sealed class M8M9CanaryMetric
    {
        internal string CaseId { get; set; } = "";
        internal string Description { get; set; } = "";
        internal double? SqnrDb { get; set; }
        internal double? MaxAbsErr { get; set; }
        internal double? LatencyUsPerStep { get; set; }
        internal bool ExactBitMatch { get; set; }
    }

    internal sealed class M8M9CanarySummary
    {
        internal bool AllPassed { get; set; }
        internal string[] NativeLoopWhitelist { get; set; } = Array.Empty<string>();
        internal bool Dory2Allowed { get; set; }
        internal M8M9CanaryMetric[] Metrics { get; set; } = Array.Empty<M8M9CanaryMetric>();
        internal string UserAdvisory { get; set; } = "";
    }

    // =========================================================================
    // Service Implementation
    // =========================================================================

    internal sealed class W20Wave15OraclesAndKeepL0Service
    {
        internal const string NotMeasured = "N/A";

        // Issue #925 constants
        internal const long PalCliffBytes = 65536L;
        internal static readonly int[] DefaultPalIdleAgesMs = { 0, 1, 5, 20 };
        internal static readonly long[] DefaultPalScreenSizesBytes = {
            32768L, 65536L, 69632L, 98304L, 131072L, 262144L, 524288L
        };

        // Issue #928 constants
        internal const long DecimalGbBytes = 1000000000L;
        internal const double DefaultLoomKvLinkGbps = 24.0;
        internal const long Qwen34bKvBytes = 36L * 512L * 1024L * 2L * 2L;

        // Issue #931 constants
        internal const string Qwen4HfSnapshotUtc = "2027-01-02T14:19:52Z";
        static readonly string[] Qwen4ContractTopKeys = {
            "hidden_size", "vocab_size", "draft_vocab_size", "num_hidden_layers",
            "num_attention_heads", "num_key_value_heads", "head_dim",
            "sliding_window", "block_size", "dtype"
        };
        static readonly string[] Qwen4ContractDflashKeys = {
            "block_size", "target_layer_ids", "mask_token_id", "selector_rank", "selector_top_k"
        };

        // Issue #932 constants
        internal const int MtpVerifierWidth = 4;

        // Dense K1 Phase 2 constants (exact match to dense_graph.hpp)
        internal const int DenseMaxPrefillChunk = 256;
        internal const int DenseSliceTokenBufferLength = DenseMaxPrefillChunk + 1;
        internal const ulong DenseMaxSliceStashBytes = 12UL * 1024UL * 1024UL;
        internal const ulong DenseSliceHeadroomBytes = 512UL << 20;

        // KeepL0 constants (exact match to pro_kv_keepl0.hpp)
        internal const int KeepL0QuantBlockSize = 32;
        internal const float Q8KvBytesPerElem = 17.0f / 16.0f;

        // loopres_guard.hpp exact native loop whitelist
        static readonly string[] NativeLoopArchWhitelist = { "inkling2", "inkling2_loop" };

        static readonly Dictionary<long, Wave15MeasuredPalHotEntry> WaveSAmdH2dHotUs =
            new Dictionary<long, Wave15MeasuredPalHotEntry> {
                [4096L] = new Wave15MeasuredPalHotEntry { Bytes = 4096L, Label = "M1_d2048_fp16", AmdH2dUs = 10.0, E2eP50Us = 17.3, E2eP95Us = 26.8, E2eP99Us = 54.1, Tag = "MEASURED_WAVE_S_PART2B" },
                [8192L] = new Wave15MeasuredPalHotEntry { Bytes = 8192L, Label = "M1_d4096_fp16", AmdH2dUs = 10.3, E2eP50Us = 17.8, E2eP95Us = 34.3, E2eP99Us = 64.9, Tag = "MEASURED_WAVE_S_PART2B" },
                [16384L] = new Wave15MeasuredPalHotEntry { Bytes = 16384L, Label = "M1_d8192_fp16", AmdH2dUs = 11.5, E2eP50Us = 25.9, E2eP95Us = 47.7, E2eP99Us = 68.7, Tag = "MEASURED_WAVE_S_PART2B" },
                [32768L] = new Wave15MeasuredPalHotEntry { Bytes = 32768L, Label = "M4_d4096_fp16", AmdH2dUs = 37.3, E2eP50Us = 46.6, E2eP95Us = 51.7, E2eP99Us = 72.5, Tag = "MEASURED_WAVE_S_PART2B" },
                [65536L] = new Wave15MeasuredPalHotEntry { Bytes = 65536L, Label = "M8_d4096_fp16", AmdH2dUs = 60.0, E2eP50Us = 72.7, E2eP95Us = 88.6, E2eP99Us = 106.3, Tag = "MEASURED_WAVE_S_PART2B" },
                [69632L] = new Wave15MeasuredPalHotEntry { Bytes = 69632L, Label = "cliff_sweep_68KiB", AmdH2dUs = 159.3, E2eP50Us = null, E2eP95Us = null, E2eP99Us = null, Tag = "MEASURED_WAVE_S_PART2B_CLIFF_PROSE" },
                [98304L] = new Wave15MeasuredPalHotEntry { Bytes = 98304L, Label = "M12_d4096_fp16", AmdH2dUs = 176.2, E2eP50Us = 222.5, E2eP95Us = 270.8, E2eP99Us = 337.8, Tag = "MEASURED_WAVE_S_PART2B" },
                [131072L] = new Wave15MeasuredPalHotEntry { Bytes = 131072L, Label = "M16_d4096_fp16", AmdH2dUs = 197.1, E2eP50Us = 217.4, E2eP95Us = 303.3, E2eP99Us = 331.1, Tag = "MEASURED_WAVE_S_PART2B" },
                [262144L] = new Wave15MeasuredPalHotEntry { Bytes = 262144L, Label = "M16_d8192_fp16", AmdH2dUs = 284.7, E2eP50Us = 332.3, E2eP95Us = 423.1, E2eP99Us = 563.7, Tag = "MEASURED_WAVE_S_PART2B" },
                [524288L] = new Wave15MeasuredPalHotEntry { Bytes = 524288L, Label = "M64_d4096_fp16", AmdH2dUs = 416.4, E2eP50Us = 467.9, E2eP95Us = 551.9, E2eP99Us = 646.4, Tag = "MEASURED_WAVE_S_PART2B" },
                [2097152L] = new Wave15MeasuredPalHotEntry { Bytes = 2097152L, Label = "M256_d4096_fp16", AmdH2dUs = 1384.3, E2eP50Us = 1514.7, E2eP95Us = 1687.3, E2eP99Us = 1800.7, Tag = "MEASURED_WAVE_S_PART2B" }
            };

        static readonly Wave15IdleProbeEntry[] WaveUIdleProbeUs = {
            new Wave15IdleProbeEntry { Owner = "s0_b70_pin", Bytes = 557056L, IdleMs = 0, B70D2hUs = 22.2, AmdH2dUs = 39.9, TotalUs = 61.9, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s0_b70_pin", Bytes = 557056L, IdleMs = 20, B70D2hUs = 129.4, AmdH2dUs = 2800.6, TotalUs = 2914.7, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s1_amd_pin", Bytes = 557056L, IdleMs = 0, B70D2hUs = 64.6, AmdH2dUs = 436.1, TotalUs = 501.5, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s1_amd_pin", Bytes = 557056L, IdleMs = 20, B70D2hUs = 273.4, AmdH2dUs = 1133.7, TotalUs = 1407.1, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s0_b70_pin", Bytes = 2097152L, IdleMs = 0, B70D2hUs = 73.9, AmdH2dUs = 1493.8, TotalUs = 1574.7, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s0_b70_pin", Bytes = 2097152L, IdleMs = 20, B70D2hUs = 253.8, AmdH2dUs = 1526.5, TotalUs = 1784.3, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s1_amd_pin", Bytes = 2097152L, IdleMs = 0, B70D2hUs = 144.9, AmdH2dUs = 1352.2, TotalUs = 1500.9, Tag = "MEASURED_WAVE_U_PART2C" },
            new Wave15IdleProbeEntry { Owner = "s1_amd_pin", Bytes = 2097152L, IdleMs = 20, B70D2hUs = 356.2, AmdH2dUs = 2156.6, TotalUs = 2534.0, Tag = "MEASURED_WAVE_U_PART2C" }
        };

        static readonly LoomKvMeasuredReceipt[] LoomKvReceiptsOrder = {
            new LoomKvMeasuredReceipt {
                Key = "wave10_128x128", Tag = "MEASURED_WAVE_10_V1_IN_DEVICE_CODEC", Shape = "128x128",
                Tiles = 2304L, RawTileBytes = 32768L, RawTotalBytes = Qwen34bKvBytes, HeaderBytes = 48L,
                WireRatio = 0.8822, PayloadRatio = 0.8808, KRatio = 0.8947, VRatio = 0.8697,
                EncodeGbps = 28.66, DecodeGbps = 10.89, PaddedReadbackBytes = 2304L * (48L + 32768L)
            },
            new LoomKvMeasuredReceipt {
                Key = "wave10_512x128", Tag = "MEASURED_WAVE_10_V1_IN_DEVICE_CODEC", Shape = "512x128",
                Tiles = 576L, RawTileBytes = 131072L, RawTotalBytes = Qwen34bKvBytes, HeaderBytes = 48L,
                WireRatio = 0.8816, PayloadRatio = 0.8812, KRatio = 0.8940, VRatio = 0.8691,
                EncodeGbps = 19.37, DecodeGbps = 5.57, PaddedReadbackBytes = 576L * (48L + 131072L)
            },
            new LoomKvMeasuredReceipt {
                Key = "wave11_128x128", Tag = "MEASURED_WAVE_11_V2_AOT_IN_DEVICE_CODEC", Shape = "128x128",
                Tiles = 2304L, RawTileBytes = 32768L, RawTotalBytes = Qwen34bKvBytes, HeaderBytes = 112L,
                WireRatio = 0.8851, PayloadRatio = 0.8817, KRatio = 0.8976, VRatio = 0.8726,
                EncodeGbps = 62.93, DecodeGbps = 47.46, PaddedReadbackBytes = 2304L * (112L + 32768L)
            },
            new LoomKvMeasuredReceipt {
                Key = "wave11_512x128", Tag = "MEASURED_WAVE_11_V2_AOT_IN_DEVICE_CODEC", Shape = "512x128",
                Tiles = 576L, RawTileBytes = 131072L, RawTotalBytes = Qwen34bKvBytes, HeaderBytes = 112L,
                WireRatio = 0.8823, PayloadRatio = 0.8814, KRatio = 0.8948, VRatio = 0.8698,
                EncodeGbps = 51.90, DecodeGbps = 43.74, PaddedReadbackBytes = 576L * (112L + 131072L)
            }
        };

        // =====================================================================
        // Numeric / Text Guards (net48 compatible)
        // =====================================================================

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        internal static bool IsFiniteFloat(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        static double RequireFiniteNonNeg(double value, string name)
        {
            if (!IsFinite(value) || value < 0.0)
                throw new ArgumentException(name + " must be finite and >= 0, got " + value.ToString("R", CultureInfo.InvariantCulture));
            return value;
        }

        static double RequireFinitePos(double value, string name)
        {
            if (!IsFinite(value) || value <= 0.0)
                throw new ArgumentException(name + " must be finite and > 0, got " + value.ToString("R", CultureInfo.InvariantCulture));
            return value;
        }

        static double RequireProbability(double value, string name)
        {
            if (!IsFinite(value) || value < 0.0 || value > 1.0)
                throw new ArgumentException(name + " must be finite and in [0, 1], got " + value.ToString("R", CultureInfo.InvariantCulture));
            return value;
        }

        static double RequireFiniteResult(double value, string name)
        {
            if (!IsFinite(value))
                throw new ArgumentException(name + " overflowed to a non-finite value.");
            return value;
        }

        static int RequirePosInt(int value, string name)
        {
            if (value <= 0)
                throw new ArgumentException(name + " must be a positive integer, got " + value.ToString(CultureInfo.InvariantCulture));
            return value;
        }

        static long RequirePosLong(long value, string name)
        {
            if (value <= 0)
                throw new ArgumentException(name + " must be a positive integer, got " + value.ToString(CultureInfo.InvariantCulture));
            return value;
        }

        static long RequireNonNegLong(long value, string name)
        {
            if (value < 0)
                throw new ArgumentException(name + " must be >= 0, got " + value.ToString(CultureInfo.InvariantCulture));
            return value;
        }

        static string AsciiLower(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            var chars = new char[input.Length];
            for (int i = 0; i < input.Length; i++) {
                char c = input[i];
                if (c >= 'A' && c <= 'Z') c = (char)(c + ('a' - 'A'));
                chars[i] = c;
            }
            return new string(chars);
        }

        static string ToLowerHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            const string hex = "0123456789abcdef";
            for (int i = 0; i < bytes.Length; i++) {
                byte b = bytes[i];
                sb.Append(hex[b >> 4]);
                sb.Append(hex[b & 0x0F]);
            }
            return sb.ToString();
        }

        // =====================================================================
        // 1. Issue #925: AMD PAL 64 KiB Cliff FP32 H2D Chunking Oracle
        // =====================================================================

        internal static long Fp32ActivationBytes(int mRows, int hiddenDim = 4096, int elemBytes = 4)
        {
            long m = RequirePosInt(mRows, "mRows");
            long d = RequirePosInt(hiddenDim, "hiddenDim");
            long eb = RequirePosInt(elemBytes, "elemBytes");
            try {
                checked {
                    return m * d * eb;
                }
            } catch (OverflowException) {
                throw new ArgumentException("FP32 activation byte count overflows Int64.");
            }
        }

        internal static List<PalChunkSpan> PlanChunks(long totalBytes, long maxChunkBytes = PalCliffBytes, long alignmentBytes = 4L)
        {
            long total = RequirePosLong(totalBytes, "totalBytes");
            long maxC = RequirePosLong(maxChunkBytes, "maxChunkBytes");
            long align = RequirePosLong(alignmentBytes, "alignmentBytes");
            if (maxC < align)
                throw new ArgumentException("maxChunkBytes must be >= alignmentBytes.");

            long usableChunk = (maxC / align) * align;
            var chunks = new List<PalChunkSpan>();
            long offset = 0;
            while (offset < total) {
                long remaining = total - offset;
                long length = remaining > usableChunk ? usableChunk : remaining;
                chunks.Add(new PalChunkSpan { Offset = offset, Length = length });
                offset += length;
            }
            return chunks;
        }

        internal static PalByteExactSplitResult VerifyByteExactSplit(byte[] payload, long maxChunkBytes = PalCliffBytes, long alignmentBytes = 4L)
        {
            if (payload == null) throw new ArgumentNullException("payload");
            List<PalChunkSpan> chunks = PlanChunks(payload.LongLength, maxChunkBytes, alignmentBytes);

            var reassembled = new byte[payload.Length];
            var lengths = new long[chunks.Count];
            long expectedOffset = 0;
            for (int i = 0; i < chunks.Count; i++) {
                PalChunkSpan span = chunks[i];
                if (span.Offset != expectedOffset)
                    throw new InvalidOperationException("Non-contiguous chunk offset.");
                if (span.Length <= 0 || span.Length > maxChunkBytes)
                    throw new InvalidOperationException("Chunk length outside valid range.");
                Buffer.BlockCopy(payload, (int)span.Offset, reassembled, (int)span.Offset, (int)span.Length);
                lengths[i] = span.Length;
                expectedOffset += span.Length;
            }
            if (expectedOffset != payload.LongLength)
                throw new InvalidOperationException("Chunk coverage mismatch.");

            string origSha;
            string reasmSha;
            using (var sha = SHA256.Create()) {
                origSha = ToLowerHex(sha.ComputeHash(payload));
                reasmSha = ToLowerHex(sha.ComputeHash(reassembled));
            }

            bool equal = origSha == reasmSha && reassembled.Length == payload.Length;
            if (equal) {
                for (int i = 0; i < payload.Length; i++) {
                    if (payload[i] != reassembled[i]) {
                        equal = false;
                        break;
                    }
                }
            }

            return new PalByteExactSplitResult {
                TotalBytes = payload.LongLength,
                MaxChunkBytes = maxChunkBytes,
                ChunkCount = chunks.Count,
                ChunkLengths = lengths,
                ByteExact = equal,
                Sha256Orig = origSha,
                Sha256Reassembled = reasmSha,
                MeasuredSplitUs = NotMeasured,
                SiliconStatus = NotMeasured
            };
        }

        internal static PalArithmeticScreeningRow ComputeArithmeticScreeningRow(
            long totalBytes,
            long maxChunkBytes = PalCliffBytes,
            double perExtraEnqueueUs = 0.0)
        {
            double extraUs = RequireFiniteNonNeg(perExtraEnqueueUs, "perExtraEnqueueUs");
            List<PalChunkSpan> chunks = PlanChunks(totalBytes, maxChunkBytes, 4L);

            Wave15MeasuredPalHotEntry wholeRec;
            double? wholeUs = WaveSAmdH2dHotUs.TryGetValue(totalBytes, out wholeRec) ? (double?)wholeRec.AmdH2dUs : null;

            double chunkSumUs = 0.0;
            var missing = new List<long>();
            var chunkLengths = new long[chunks.Count];
            for (int i = 0; i < chunks.Count; i++) {
                long len = chunks[i].Length;
                chunkLengths[i] = len;
                Wave15MeasuredPalHotEntry rec;
                if (WaveSAmdH2dHotUs.TryGetValue(len, out rec)) {
                    chunkSumUs += rec.AmdH2dUs;
                } else {
                    missing.Add(len);
                }
            }

            int extraEnqueues = chunks.Count - 1;
            if (missing.Count > 0 || !wholeUs.HasValue) {
                return new PalArithmeticScreeningRow {
                    Bytes = totalBytes,
                    KiB = Math.Round(totalBytes / 1024.0, 3),
                    Fp32D4096Rows = totalBytes / 16384.0,
                    ChunkLengths = chunkLengths,
                    ChunkCount = chunks.Count,
                    WholeWaveSHotUs = wholeUs,
                    PerExtraEnqueueUsAssumption = extraUs,
                    MissingChunkSizes = missing.ToArray(),
                    Tag = "ARITHMETIC_SCREEN_ONLY_INCOMPLETE_INPUT"
                };
            }

            double modeledTotalUs = RequireFiniteResult(chunkSumUs + extraEnqueues * extraUs, "arithmetic_sum_us");
            double deltaPct = RequireFiniteResult(((modeledTotalUs - wholeUs.Value) / wholeUs.Value) * 100.0, "arithmetic_delta_pct");
            double? beExtraUs = extraEnqueues > 0
                ? (double?)Math.Round(RequireFiniteResult((wholeUs.Value - chunkSumUs) / extraEnqueues, "break_even_extra_enqueue_us"), 4)
                : null;

            return new PalArithmeticScreeningRow {
                Bytes = totalBytes,
                KiB = Math.Round(totalBytes / 1024.0, 3),
                Fp32D4096Rows = totalBytes / 16384.0,
                ChunkLengths = chunkLengths,
                ChunkCount = chunks.Count,
                WholeWaveSHotUs = wholeUs.Value,
                PerExtraEnqueueUsAssumption = extraUs,
                ArithmeticSumUs = Math.Round(modeledTotalUs, 4),
                ArithmeticDeltaPct = Math.Round(deltaPct, 2),
                BreakEvenExtraEnqueueUs = beExtraUs,
                Tag = "ARITHMETIC_SCREEN_ONLY_NOT_MEASURED"
            };
        }

        internal static PalArithmeticScreeningTable BuildArithmeticScreeningTable(
            long[] sizesBytes = null,
            long maxChunkBytes = PalCliffBytes,
            double perExtraEnqueueUs = 0.0)
        {
            long[] sizes = sizesBytes ?? DefaultPalScreenSizesBytes;
            var rows = new PalArithmeticScreeningRow[sizes.Length];
            for (int i = 0; i < sizes.Length; i++) {
                rows[i] = ComputeArithmeticScreeningRow(sizes[i], maxChunkBytes, perExtraEnqueueUs);
            }
            return new PalArithmeticScreeningTable {
                Fp32D4096M4Bytes = Fp32ActivationBytes(4, 4096, 4),
                Fp32D4096M6Bytes = Fp32ActivationBytes(6, 4096, 4),
                Fp32D4096M8Bytes = Fp32ActivationBytes(8, 4096, 4),
                MaxChunkBytes = maxChunkBytes,
                Rows = rows,
                WaveUIdleAgeControls = (Wave15IdleProbeEntry[])WaveUIdleProbeUs.Clone()
            };
        }

        internal static PalAbbaPlan BuildAbbaBaabPlan(
            long[] sizesBytes = null,
            int[] idleAgesMs = null,
            long maxChunkBytes = PalCliffBytes,
            int pairs = 4,
            string owner = "s0_b70_pin")
        {
            int nPairs = RequirePosInt(pairs, "pairs");
            if (owner != "s0_b70_pin" && owner != "s1_amd_pin")
                throw new ArgumentException("Unsupported ownership mode: " + (owner ?? "<null>"));

            long[] sizes = sizesBytes ?? DefaultPalScreenSizesBytes;
            int[] ages = idleAgesMs ?? DefaultPalIdleAgesMs;
            for (int i = 0; i < ages.Length; i++) {
                if (ages[i] < 0)
                    throw new ArgumentException("idle_ms must be >= 0.");
            }

            var schedule = new List<PalAbbaTrial>();
            int trialId = 0;
            for (int a = 0; a < ages.Length; a++) {
                int idleMs = ages[a];
                for (int s = 0; s < sizes.Length; s++) {
                    long sz = sizes[s];
                    List<PalChunkSpan> chunks = PlanChunks(sz, maxChunkBytes, 4L);
                    var chunkLens = new long[chunks.Count];
                    for (int c = 0; c < chunks.Count; c++) chunkLens[c] = chunks[c].Length;

                    for (int p = 0; p < nPairs; p++) {
                        string[] pattern = (p % 2 == 0)
                            ? new[] { "whole", "chunked", "chunked", "whole" }
                            : new[] { "chunked", "whole", "whole", "chunked" };
                        for (int k = 0; k < pattern.Length; k++) {
                            string arm = pattern[k];
                            schedule.Add(new PalAbbaTrial {
                                TrialId = trialId++,
                                PairId = p,
                                Owner = owner,
                                IdleMs = idleMs,
                                Bytes = sz,
                                Arm = arm,
                                ChunkCount = arm == "whole" ? 1 : chunks.Count,
                                ChunkLengths = arm == "whole" ? new[] { sz } : (long[])chunkLens.Clone()
                            });
                        }
                    }
                }
            }

            return new PalAbbaPlan {
                Owner = owner,
                IdleAgesMs = (int[])ages.Clone(),
                SizesBytes = (long[])sizes.Clone(),
                TotalTrials = schedule.Count,
                Schedule = schedule.ToArray()
            };
        }

        static void ValidatePalArmStats(PalGateArmStats stats, string name)
        {
            if (stats == null) throw new ArgumentNullException(name);
            RequireFinitePos(stats.WallP50Us, name + ".wall_p50_us");
            RequireFiniteNonNeg(stats.WallP95Us, name + ".wall_p95_us");
            RequireFiniteNonNeg(stats.WallP99Us, name + ".wall_p99_us");
        }

        internal static PalGateResult EvaluatePalGate(
            PalGateArmStats wholeStats,
            PalGateArmStats chunkStats,
            double minP50GainPct = 5.0,
            double maxTailRegressionPct = 0.0)
        {
            ValidatePalArmStats(wholeStats, "wholeStats");
            ValidatePalArmStats(chunkStats, "chunkStats");
            double minGain = RequireFiniteNonNeg(minP50GainPct, "minP50GainPct");
            double maxTail = RequireFiniteNonNeg(maxTailRegressionPct, "maxTailRegressionPct");

            var reasons = new List<string>();
            if (!string.Equals(wholeStats.Owner, chunkStats.Owner, StringComparison.Ordinal))
                reasons.Add("Mismatched buffer ownership between whole and chunked arms");
            if (wholeStats.IdleMs != chunkStats.IdleMs)
                reasons.Add("Mismatched idle_ms age between whole and chunked arms");
            if (wholeStats.Bytes != chunkStats.Bytes)
                reasons.Add("Mismatched byte count between whole and chunked arms");
            if (!wholeStats.ByteExact || !chunkStats.ByteExact)
                reasons.Add("Byte-exact parity failed");

            if (reasons.Count > 0) {
                return new PalGateResult {
                    Verdict = "STOP_KEEP_WHOLE_WRITE",
                    Reasons = reasons.ToArray()
                };
            }

            double w50 = wholeStats.WallP50Us;
            double c50 = chunkStats.WallP50Us;
            double w95 = wholeStats.WallP95Us;
            double c95 = chunkStats.WallP95Us;
            double w99 = wholeStats.WallP99Us;
            double c99 = chunkStats.WallP99Us;

            double p50GainPct = RequireFiniteResult(((w50 - c50) / w50) * 100.0, "p50_gain_pct");
            double p95RegPct = w95 > 0.0 ? RequireFiniteResult(((c95 - w95) / w95) * 100.0, "p95_regression_pct") : 0.0;
            double p99RegPct = w99 > 0.0 ? RequireFiniteResult(((c99 - w99) / w99) * 100.0, "p99_regression_pct") : 0.0;

            if (p95RegPct > maxTail)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "p95 tail regression {0:F2}% exceeds {1:F2}%", p95RegPct, maxTail));
            if (p99RegPct > maxTail)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "p99 tail regression {0:F2}% exceeds {1:F2}%", p99RegPct, maxTail));
            if (p50GainPct < minGain)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "p50 gain {0:F2}% below {1:F2}% threshold", p50GainPct, minGain));

            return new PalGateResult {
                Verdict = reasons.Count == 0 ? "CANDIDATE_STAGE_FORWARD_TEST" : "STOP_KEEP_WHOLE_WRITE",
                Reasons = reasons.ToArray(),
                P50GainPct = Math.Round(p50GainPct, 2),
                P95RegressionPct = Math.Round(p95RegPct, 2),
                P99RegressionPct = Math.Round(p99RegPct, 2)
            };
        }

        // =====================================================================
        // 2. Issue #928: LoomKV FP16 Wire Transit & Break-Even Calculator
        // =====================================================================

        internal static LoomKvPaddedSlotResult ComputePaddedSlotRatio(long tiles, long rawTileBytes, long headerBytes)
        {
            long n = RequirePosLong(tiles, "tiles");
            long rawT = RequirePosLong(rawTileBytes, "rawTileBytes");
            long hdr = RequireNonNegLong(headerBytes, "headerBytes");
            long rawTotal;
            long paddedTotal;
            try {
                checked {
                    rawTotal = n * rawT;
                    paddedTotal = n * (hdr + rawT);
                }
            } catch (OverflowException) {
                throw new ArgumentException("Padded slot byte count overflows Int64.");
            }
            double ratio = (double)paddedTotal / (double)rawTotal;
            return new LoomKvPaddedSlotResult {
                Tiles = n,
                RawTileBytes = rawT,
                HeaderBytes = hdr,
                RawTotalBytes = rawTotal,
                PaddedTotalBytes = paddedTotal,
                PaddedVsRawRatio = Math.Round(ratio, 6),
                ExceedsRaw = paddedTotal > rawTotal
            };
        }

        internal static LoomKvCompactOffsetResult ComputeCompactOffsetTableBytes(
            long tiles,
            long rawTileBytes,
            double logicalWireRatio,
            long offsetEntryBytes = 8L,
            bool includeSentinelEntry = true)
        {
            long n = RequirePosLong(tiles, "tiles");
            long rawT = RequirePosLong(rawTileBytes, "rawTileBytes");
            double ratio = RequireFinitePos(logicalWireRatio, "logicalWireRatio");
            long entryB = RequireNonNegLong(offsetEntryBytes, "offsetEntryBytes");

            long rawTotal;
            long offsetCount;
            long tableBytes;
            long logicalBytes;
            long compactWireBytes;
            long worstCaseBytes;
            try {
                checked {
                    rawTotal = n * rawT;
                    offsetCount = (entryB > 0 && includeSentinelEntry) ? (n + 1L) : (entryB > 0 ? n : 0L);
                    tableBytes = offsetCount * entryB;
                }
                double scaled = Math.Ceiling((double)rawTotal * ratio);
                if (!IsFinite(scaled) || scaled < 0.0 || scaled > (double)long.MaxValue)
                    throw new ArgumentException("Compact logical byte count overflows Int64.");
                logicalBytes = (long)scaled;
                checked {
                    compactWireBytes = logicalBytes + tableBytes;
                    worstCaseBytes = rawTotal + tableBytes;
                }
            } catch (OverflowException) {
                throw new ArgumentException("Compact offset-table byte count overflows Int64.");
            }

            double effRatio = (double)compactWireBytes / (double)rawTotal;
            return new LoomKvCompactOffsetResult {
                Tiles = n,
                RawTotalBytes = rawTotal,
                LogicalPackedBytesCeil = logicalBytes,
                OffsetEntryBytes = entryB,
                OffsetTableEntries = offsetCount,
                OffsetTableBytes = tableBytes,
                CompactWireBytes = compactWireBytes,
                EffectiveWireRatio = Math.Round(effRatio, 6),
                SmallerThanRaw = compactWireBytes < rawTotal,
                WorstCaseFallbackWireBytes = worstCaseBytes
            };
        }

        internal static LoomKvTransitModelResult ComputeTransitModel(
            double encodeGbps,
            double decodeGbps,
            double wireRatio,
            double linkGbps = DefaultLoomKvLinkGbps,
            double overheadMsPerGb = 0.0,
            double compactMsPerGb = 0.0,
            int encodeCount = 1,
            int decodeCount = 1,
            int wireTrips = 1)
        {
            double enc = RequireFinitePos(encodeGbps, "encodeGbps");
            double dec = RequireFinitePos(decodeGbps, "decodeGbps");
            double ratio = RequireFinitePos(wireRatio, "wireRatio");
            double bw = RequireFinitePos(linkGbps, "linkGbps");
            double ovhMs = RequireFiniteNonNeg(overheadMsPerGb, "overheadMsPerGb");
            double cmpMs = RequireFiniteNonNeg(compactMsPerGb, "compactMsPerGb");
            if (encodeCount < 0) throw new ArgumentException("encodeCount must be >= 0.");
            if (decodeCount < 0) throw new ArgumentException("decodeCount must be >= 0.");
            int nWire = RequirePosInt(wireTrips, "wireTrips");

            double encMs = RequireFiniteResult(1000.0 / enc, "encMs");
            double decMs = RequireFiniteResult(1000.0 / dec, "decMs");
            double wireMs = RequireFiniteResult((1000.0 * ratio) / bw, "wireMs");
            double rawTripMs = RequireFiniteResult(1000.0 / bw, "rawTripMs");

            double rawTotalMs = RequireFiniteResult(nWire * rawTripMs, "rawTotalMs");
            double serTotalMs = RequireFiniteResult((encodeCount * encMs) + (nWire * wireMs) + (decodeCount * decMs) + ovhMs + cmpMs, "serTotalMs");

            double fixedSPerGb = RequireFiniteResult((encodeCount / enc) + (decodeCount / dec) + (ovhMs + cmpMs) / 1000.0, "fixedSPerGb");
            double savingsFactor = nWire * (1.0 - ratio);

            double? breakEvenGbps;
            string beStatus;
            if (savingsFactor <= 0.0) {
                breakEvenGbps = null;
                beStatus = "NO_BREAK_EVEN_RATIO_GE_1";
            } else if (fixedSPerGb == 0.0) {
                breakEvenGbps = null;
                beStatus = "ALWAYS_FASTER_ZERO_CODEC_COST";
            } else {
                double beRaw = savingsFactor / fixedSPerGb;
                if (!IsFinite(beRaw)) {
                    breakEvenGbps = null;
                    beStatus = "ALWAYS_FASTER_ZERO_CODEC_COST";
                } else {
                    breakEvenGbps = beRaw;
                    beStatus = "FINITE_BREAK_EVEN";
                }
            }

            // Tie-break order matches Python dict insertion order: encode, wire, decode, compact.
            string[] stageNames = { "encode", "wire", "decode", "compact" };
            double[] stageVals = {
                encodeCount > 0 ? encMs : 0.0,
                wireMs,
                decodeCount > 0 ? decMs : 0.0,
                cmpMs
            };
            int bestIdx = 0;
            for (int i = 1; i < stageVals.Length; i++) {
                if (stageVals[i] > stageVals[bestIdx]) bestIdx = i;
            }
            string bottleneckStage = stageNames[bestIdx];
            double idealPipeMs = stageVals[bestIdx];
            double idealPipeGbps = idealPipeMs > 0.0 ? RequireFiniteResult(1000.0 / idealPipeMs, "idealPipeGbps") : double.PositiveInfinity;
            double idealPipeDeltaPct = IsFinite(idealPipeGbps) ? RequireFiniteResult(((idealPipeGbps - bw) / bw) * 100.0, "idealPipeDeltaPct") : 0.0;

            string pipeStatus;
            if (ratio >= 1.0) {
                pipeStatus = "WORSE_THAN_RAW_WIRE_EXPANSION";
            } else if (bottleneckStage == "wire" && idealPipeGbps > bw) {
                pipeStatus = "WIRE_BOUND_IDEAL_GAIN";
            } else {
                pipeStatus = "CODEC_OR_COMPACT_BOUND";
            }

            return new LoomKvTransitModelResult {
                EncodeSingleMs = encMs,
                WireSingleMs = wireMs,
                DecodeSingleMs = decMs,
                CompactMs = cmpMs,
                OverheadMs = ovhMs,
                RawSingleMs = rawTripMs,
                SerializedCompressedMsPerRawGb = serTotalMs,
                SerializedRawMsPerRawGb = rawTotalMs,
                SerializedBeatsRaw = serTotalMs < rawTotalMs,
                BreakEvenLinkGbps = breakEvenGbps,
                BreakEvenStatus = beStatus,
                IdealPipeStageMsPerRawGb = idealPipeMs,
                IdealPipeEffectiveRawGbps = idealPipeGbps,
                IdealPipeDeltaVsRawLinkPct = idealPipeDeltaPct,
                IdealPipeBottleneckStage = bottleneckStage,
                IdealPipeStatus = pipeStatus
            };
        }

        internal static LoomKvReceiptReport BuildLoomKvReceiptReport(double linkGbps = DefaultLoomKvLinkGbps)
        {
            double bw = RequireFinitePos(linkGbps, "linkGbps");
            var report = new LoomKvReceiptReport { LinkGbpsAssumption = bw };
            for (int i = 0; i < LoomKvReceiptsOrder.Length; i++) {
                LoomKvMeasuredReceipt rec = LoomKvReceiptsOrder[i];
                LoomKvPaddedSlotResult pad = ComputePaddedSlotRatio(rec.Tiles, rec.RawTileBytes, rec.HeaderBytes);
                LoomKvCompactOffsetResult cmp = ComputeCompactOffsetTableBytes(rec.Tiles, rec.RawTileBytes, rec.WireRatio, 8L, true);
                LoomKvTransitModelResult oneWay = ComputeTransitModel(rec.EncodeGbps, rec.DecodeGbps, rec.WireRatio, bw, 0.0, 0.0, 1, 1, 1);
                LoomKvTransitModelResult evictRestore = ComputeTransitModel(rec.EncodeGbps, rec.DecodeGbps, rec.WireRatio, bw, 0.0, 0.0, 1, 1, 2);
                LoomKvTransitModelResult paddedOneWay = ComputeTransitModel(rec.EncodeGbps, rec.DecodeGbps, pad.PaddedVsRawRatio, bw, 0.0, 0.0, 1, 1, 1);

                report.Entries[rec.Key] = new LoomKvReceiptReportEntry {
                    MeasuredReceipt = rec,
                    PaddedSlotCheck = pad,
                    CompactWithU64Offsets = cmp,
                    ModelOneWay = oneWay,
                    ModelEvictPlusRestore2Trip = evictRestore,
                    ModelPaddedSlotOneWay = paddedOneWay
                };
            }
            return report;
        }

        // =====================================================================
        // 3. Issue #931: Qwen4-35B-A3B Ko-DFlash2 vs DBlaze-FT Screen Oracle
        // =====================================================================

        static Dictionary<string, object> BuildCanonicalDflashContract()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["target_layer_ids"] = new List<object> { 19, 23, 27, 31, 35 },
                ["mask_token_id"] = 248077,
                ["block_size"] = 8,
                ["sliding_window"] = 2048,
                ["selector_rank"] = 256,
                ["selector_top_k"] = 16,
                ["hidden_size"] = 2048,
                ["num_hidden_layers"] = 5,
                ["num_attention_heads"] = 16,
                ["num_key_value_heads"] = 2,
                ["head_dim"] = 128,
                ["vocab_size"] = 248320,
                ["draft_vocab_size"] = 248320,
                ["dtype"] = "bfloat16"
            };
        }

        static Dictionary<string, object> BuildFullConfigFromContract(Dictionary<string, object> contract)
        {
            var full = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < Qwen4ContractTopKeys.Length; i++) {
                string k = Qwen4ContractTopKeys[i];
                object v;
                if (contract.TryGetValue(k, out v)) full[k] = CloneJsonLike(v);
            }
            var dflash = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < Qwen4ContractDflashKeys.Length; i++) {
                string k = Qwen4ContractDflashKeys[i];
                object v;
                if (contract.TryGetValue(k, out v)) dflash[k] = CloneJsonLike(v);
            }
            full["dflash_config"] = dflash;
            return full;
        }

        static object CloneJsonLike(object value)
        {
            if (value == null) return null;
            var dict = value as IDictionary<string, object>;
            if (dict != null) {
                var copy = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var kv in dict) copy[kv.Key] = CloneJsonLike(kv.Value);
                return copy;
            }
            var list = value as IList;
            if (list != null) {
                var copy = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++) copy.Add(CloneJsonLike(list[i]));
                return copy;
            }
            return value;
        }

        static bool TryAsExactDouble(object value, out double num)
        {
            if (value is int) { num = (int)value; return true; }
            if (value is long) { num = (long)value; return true; }
            if (value is double) { num = (double)value; return IsFinite(num); }
            if (value is float) { num = (float)value; return IsFinite(num); }
            if (value is decimal) { num = (double)(decimal)value; return IsFinite(num); }
            if (value is short) { num = (short)value; return true; }
            if (value is byte) { num = (byte)value; return true; }
            num = double.NaN;
            return false;
        }

        static bool JsonLikeEquals(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is bool || b is bool) {
                return (a is bool) && (b is bool) && ((bool)a == (bool)b);
            }
            double da, db;
            if (TryAsExactDouble(a, out da) && TryAsExactDouble(b, out db)) {
                return da.Equals(db);
            }
            if (a is string && b is string) {
                return string.Equals((string)a, (string)b, StringComparison.Ordinal);
            }
            var daDict = a as IDictionary<string, object>;
            var dbDict = b as IDictionary<string, object>;
            if (daDict != null && dbDict != null) {
                if (daDict.Count != dbDict.Count) return false;
                foreach (var kv in daDict) {
                    object bv;
                    if (!dbDict.TryGetValue(kv.Key, out bv)) return false;
                    if (!JsonLikeEquals(kv.Value, bv)) return false;
                }
                return true;
            }
            var la = a as IList;
            var lb = b as IList;
            if (la != null && lb != null) {
                if (la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) {
                    if (!JsonLikeEquals(la[i], lb[i])) return false;
                }
                return true;
            }
            return Equals(a, b);
        }

        static Dictionary<string, object> FlattenQwen4Contract(IDictionary<string, object> cfg)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            var outMap = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < Qwen4ContractTopKeys.Length; i++) {
                string k = Qwen4ContractTopKeys[i];
                object v;
                if (cfg.TryGetValue(k, out v)) outMap[k] = v;
            }
            object dflashObj;
            if (cfg.TryGetValue("dflash_config", out dflashObj)) {
                var dflash = dflashObj as IDictionary<string, object>;
                if (dflash != null) {
                    for (int i = 0; i < Qwen4ContractDflashKeys.Length; i++) {
                        string k = Qwen4ContractDflashKeys[i];
                        object v;
                        if (dflash.TryGetValue(k, out v)) outMap["dflash_config." + k] = v;
                    }
                }
            }
            return outMap;
        }

        internal static Qwen4ConfigComparisonResult CompareDraftConfigs(
            IDictionary<string, object> configA,
            IDictionary<string, object> configB)
        {
            Dictionary<string, object> flatA = FlattenQwen4Contract(configA);
            Dictionary<string, object> flatB = FlattenQwen4Contract(configB);
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string k in flatA.Keys) keys.Add(k);
            foreach (string k in flatB.Keys) keys.Add(k);

            var diffs = new Dictionary<string, Qwen4ConfigDiffEntry>(StringComparer.Ordinal);
            foreach (string k in keys) {
                object va = null;
                object vb = null;
                flatA.TryGetValue(k, out va);
                flatB.TryGetValue(k, out vb);
                if (!JsonLikeEquals(va, vb)) {
                    diffs[k] = new Qwen4ConfigDiffEntry { A = CloneJsonLike(va), B = CloneJsonLike(vb) };
                }
            }

            return new Qwen4ConfigComparisonResult {
                FullJsonEqual = JsonLikeEquals(configA, configB),
                ContractMatch = diffs.Count == 0,
                ContractDiffs = diffs
            };
        }

        internal static Qwen4ScreeningPlan BuildQwen4ScreeningPlan(
            int[] contexts = null,
            bool includeLongContext = false,
            int outputTokens = 256)
        {
            RequirePosInt(outputTokens, "outputTokens");
            var ctxList = new List<int>();
            int[] baseCtx = contexts ?? new[] { 8192 };
            for (int i = 0; i < baseCtx.Length; i++) {
                ctxList.Add(RequirePosInt(baseCtx[i], "contextTokens"));
            }
            if (includeLongContext) {
                int[] extras = { 131072, 245760 };
                for (int i = 0; i < extras.Length; i++) {
                    if (!ctxList.Contains(extras[i])) ctxList.Add(extras[i]);
                }
            }

            string[] languages = { "en", "ko", "ja", "zh" };
            string[] tasks = { "wave63_control", "json_tool_call", "repo_edit_with_tests" };
            string[] cacheStates = { "cold_prefix", "reused_prefix" };
            string[] arms = { "spec_off_oracle", "dblaze_ft", "radixark", "ko_dflash2" };

            var matrix = new List<Qwen4ScreeningRunSpec>();
            for (int c = 0; c < ctxList.Count; c++) {
                for (int cs = 0; cs < cacheStates.Length; cs++) {
                    for (int t = 0; t < tasks.Length; t++) {
                        string[] langs = tasks[t] == "wave63_control" ? new[] { "en" } : languages;
                        for (int l = 0; l < langs.Length; l++) {
                            for (int a = 0; a < arms.Length; a++) {
                                string arm = arms[a];
                                matrix.Add(new Qwen4ScreeningRunSpec {
                                    ContextTokens = ctxList[c],
                                    OutputTokens = outputTokens,
                                    CacheState = cacheStates[cs],
                                    Task = tasks[t],
                                    Lang = langs[l],
                                    Arm = arm,
                                    SpecK = arm == "spec_off_oracle" ? 0 : 7
                                });
                            }
                        }
                    }
                }
            }

            return new Qwen4ScreeningPlan {
                TotalRunsPlanned = matrix.Count,
                Matrix = matrix.ToArray()
            };
        }

        static void ValidateQwen4RunMetrics(Qwen4RunMetrics doc, string name)
        {
            if (doc == null) throw new ArgumentNullException(name);
            RequireFinitePos(doc.IntendedMixJobsPerMin, name + ".intended_mix_jobs_per_min");
            RequireFinitePos(doc.EnglishJobsPerMin, name + ".english_jobs_per_min");
            RequireFinitePos(doc.P95GapMs, name + ".p95_gap_ms");
        }

        internal static Qwen4GateResult EvaluateQwen4ScreeningGate(
            Qwen4OracleSpec oracle,
            Qwen4RunMetrics dblazeFt,
            Qwen4RunMetrics candidate,
            Qwen4RunMetrics radixark = null,
            double minGainPct = 5.0,
            double maxRegressionPct = 3.0)
        {
            if (oracle == null) throw new ArgumentNullException("oracle");
            ValidateQwen4RunMetrics(dblazeFt, "dblazeFt");
            ValidateQwen4RunMetrics(candidate, "candidate");
            double minGain = RequireFiniteNonNeg(minGainPct, "minGainPct");
            double maxReg = RequireFiniteNonNeg(maxRegressionPct, "maxRegressionPct");

            var hardStops = new List<string>();
            if (oracle.KvMode != "f16_lossless")
                hardStops.Add("Oracle kv_mode must be f16_lossless");

            string[] labels = { "dblaze_ft", "candidate" };
            Qwen4RunMetrics[] docs = { dblazeFt, candidate };
            for (int i = 0; i < docs.Length; i++) {
                string lbl = labels[i];
                Qwen4RunMetrics d = docs[i];
                if (!string.Equals(d.TargetHash, oracle.TargetHash, StringComparison.Ordinal))
                    hardStops.Add(lbl + " target_hash mismatch vs oracle");
                if (!string.Equals(d.KvMode, oracle.KvMode, StringComparison.Ordinal))
                    hardStops.Add(lbl + " kv_mode mismatch vs oracle");
                if (d.Slots != 1)
                    hardStops.Add(lbl + " slots must be 1");
                if (!d.CommittedIdsExactVsOracle)
                    hardStops.Add(lbl + " failed correctness flag: committed_ids_exact_vs_oracle");
                if (!d.ToolArgsExact)
                    hardStops.Add(lbl + " failed correctness flag: tool_args_exact");
                if (!d.EditTestsPass)
                    hardStops.Add(lbl + " failed correctness flag: edit_tests_pass");
                if (!d.EdgeChecksPass)
                    hardStops.Add(lbl + " failed correctness flag: edge_checks_pass");
                if (!d.SeededSamplingOk)
                    hardStops.Add(lbl + " failed correctness flag: seeded_sampling_ok");
                if (d.DriftCount != 0)
                    hardStops.Add(lbl + " drift_count != 0");
                if (d.SpillCount != 0)
                    hardStops.Add(lbl + " spill_count != 0");
                if (d.GpuFaultCount != 0)
                    hardStops.Add(lbl + " gpu_fault_count != 0");
                if (d.VramReserveViolated)
                    hardStops.Add(lbl + " vram_reserve_violated");
            }

            if (hardStops.Count > 0) {
                return new Qwen4GateResult {
                    Verdict = "HARD_STOP",
                    Reasons = hardStops.ToArray()
                };
            }

            double mixGainPct = RequireFiniteResult(((candidate.IntendedMixJobsPerMin - dblazeFt.IntendedMixJobsPerMin) / dblazeFt.IntendedMixJobsPerMin) * 100.0, "mix_gain_pct");
            double enDeltaPct = RequireFiniteResult(((candidate.EnglishJobsPerMin - dblazeFt.EnglishJobsPerMin) / dblazeFt.EnglishJobsPerMin) * 100.0, "en_delta_pct");
            double p95RegPct = RequireFiniteResult(((candidate.P95GapMs - dblazeFt.P95GapMs) / dblazeFt.P95GapMs) * 100.0, "p95_reg_pct");

            bool? beatsRadixArk = null;
            if (radixark != null) {
                ValidateQwen4RunMetrics(radixark, "radixark");
                beatsRadixArk = candidate.IntendedMixJobsPerMin > radixark.IntendedMixJobsPerMin;
            }

            var parkReasons = new List<string>();
            if (mixGainPct < minGain)
                parkReasons.Add(string.Format(CultureInfo.InvariantCulture, "intended-mix gain vs DBlaze-FT ({0:F2}%) < {1:F2}%", mixGainPct, minGain));
            if (enDeltaPct < -maxReg)
                parkReasons.Add(string.Format(CultureInfo.InvariantCulture, "English regression vs DBlaze-FT ({0:F2}%) exceeds -{1:F2}%", enDeltaPct, maxReg));
            if (p95RegPct > maxReg)
                parkReasons.Add(string.Format(CultureInfo.InvariantCulture, "p95 gap regression vs DBlaze-FT ({0:F2}%) exceeds +{1:F2}%", p95RegPct, maxReg));

            return new Qwen4GateResult {
                Verdict = parkReasons.Count == 0 ? "PASS_OPT_IN_CANDIDATE" : "PARK",
                Reasons = parkReasons.ToArray(),
                IntendedMixGainVsFtPct = Math.Round(mixGainPct, 2),
                EnglishDeltaVsFtPct = Math.Round(enDeltaPct, 2),
                P95GapRegressionVsFtPct = Math.Round(p95RegPct, 2),
                BeatsRadixArk = beatsRadixArk,
                DefaultChanged = false
            };
        }

        internal static Qwen4MetadataSummary BuildQwen4MetadataSummary()
        {
            Dictionary<string, object> koContract = BuildCanonicalDflashContract();
            Dictionary<string, object> raContract = BuildCanonicalDflashContract();
            Dictionary<string, object> koFull = BuildFullConfigFromContract(koContract);
            Dictionary<string, object> raFull = BuildFullConfigFromContract(raContract);

            var drafters = new Dictionary<string, Qwen4DrafterMetadata>(StringComparer.Ordinal) {
                ["ko_dflash2"] = new Qwen4DrafterMetadata {
                    Key = "ko_dflash2",
                    RepoId = "NightShift-Labs/Qwen4-35B-A3B-Ko-DFlash2",
                    RevisionSha = "7587a75dce79c695dfced25b1cd35806bb974615",
                    LicenseSpdx = "apache-2.0",
                    ModelSafetensorsBytes = 790326352L,
                    ModelSafetensorsSha256 = "205fd9ce0ac5e11f208188311b5a36f00bffefdc4b607f68497331b4b58a7615",
                    WeightsFetched = false,
                    NativeB70Status = NotMeasured,
                    NativeB70TokS = null,
                    MetadataTag = "LIVE_HF_METADATA_2027_01_02",
                    ConfigContract = koContract
                },
                ["radixark"] = new Qwen4DrafterMetadata {
                    Key = "radixark",
                    RepoId = "RadixArk/Qwen4-35B-A3B-Dflash2",
                    RevisionSha = "162f0a55c9d0649a91eaf7d4514df15f6c5c95c8",
                    LicenseSpdx = "apache-2.0",
                    ModelSafetensorsBytes = 790326352L,
                    ModelSafetensorsSha256 = "50dd263ecee4e8e8ec26c1a7c3d3b9630450305483c35cad2f4b60cb7ad3dc9d",
                    WeightsFetched = false,
                    NativeB70Status = "MEASURED_WAVE_63_1X_B70_UD_Q4_K_XL",
                    NativeB70TokS = 218.57,
                    MetadataTag = "LIVE_HF_METADATA_2027_01_02",
                    ConfigContract = raContract
                },
                ["dblaze_ft"] = new Qwen4DrafterMetadata {
                    Key = "dblaze_ft",
                    RepoId = "incumbent_lab_default_dblaze_ft",
                    RevisionSha = NotMeasured,
                    LicenseSpdx = NotMeasured,
                    ModelSafetensorsBytes = 0L,
                    ModelSafetensorsSha256 = NotMeasured,
                    WeightsFetched = false,
                    NativeB70Status = "MEASURED_WAVE_63_1X_B70_UD_Q4_K_XL_DEFAULT",
                    NativeB70TokS = 224.21,
                    MetadataTag = "WAVE_63_RECEIPT_ONLY"
                },
                ["dblaze_v4"] = new Qwen4DrafterMetadata {
                    Key = "dblaze_v4",
                    RepoId = "nxtlvltech/Qwen4-35B-A3B-B-Line-DBlaze-V4",
                    RevisionSha = "99772ed0c7b45cf7c1a4cced3c1a8891c884301b",
                    LicenseSpdx = "apache-2.0",
                    ModelSafetensorsBytes = 790326352L,
                    ModelSafetensorsSha256 = "N/A (not re-fetched in this run; Wave 63 cites prefix 9cc406cf...24)",
                    WeightsFetched = false,
                    NativeB70Status = "MEASURED_WAVE_63_1X_B70_UD_Q4_K_XL_OPT_IN",
                    NativeB70TokS = 221.44,
                    MetadataTag = "WAVE_63_RECEIPT_ONLY"
                }
            };

            return new Qwen4MetadataSummary {
                Drafters = drafters,
                KoVsRadixArkContractDiff = CompareDraftConfigs(koFull, raFull)
            };
        }

        // =====================================================================
        // 4. Issue #932: NemoChonk Nano Runner-Up A2 vs 3rd MTP Guess Oracle
        // =====================================================================

        internal static MtpExpectedTokensResult ExpectedTokensModel(
            double pA,
            double pAb,
            double pAbc,
            double pNotAAndA2)
        {
            double pa = RequireProbability(pA, "pA");
            double pab = RequireProbability(pAb, "pAb");
            double pabc = RequireProbability(pAbc, "pAbc");
            double pr = RequireProbability(pNotAAndA2, "pNotAAndA2");

            const double eps = 1e-12;
            if (pab > pa + eps)
                throw new ArgumentException("pAb cannot exceed pA.");
            if (pabc > pab + eps)
                throw new ArgumentException("pAbc cannot exceed pAb.");
            if (pr > (1.0 - pa) + eps)
                throw new ArgumentException("pNotAAndA2 cannot exceed 1 - pA.");

            double eLin = 1.0 + pa + pab + pabc;
            double eBranch = 1.0 + pa + pab + pr;
            double eDrop = 1.0 + pa + pab;
            double delta = eBranch - eLin;
            return new MtpExpectedTokensResult {
                ETokensLinearChain = eLin,
                ETokensRunnerUpBranch = eBranch,
                ETokensDropCCtl = eDrop,
                LocalDeltaBranchMinusLinear = delta,
                LocalDeltaBranchMinusDropC = pr,
                BranchBeatsLinearInTokens = delta > 0.0
            };
        }

        internal static MtpStepEconomicsResult PriceStepEconomics(
            double pA,
            double pAb,
            double pAbc,
            double pNotAAndA2,
            double tLinearMs,
            double tSaved3rdDraftMs = 0.0,
            double tSavedDropCRowMs = 0.0,
            double tTop2Ms = 0.0,
            double tMaskMs = 0.0,
            double tStateCopyMs = 0.0,
            double tResyncMs = 0.0,
            double tExtraExpertMs = 0.0,
            double tStragglerMs = 0.0,
            double minGainPct = 5.0)
        {
            MtpExpectedTokensResult etok = ExpectedTokensModel(pA, pAb, pAbc, pNotAAndA2);
            double tLin = RequireFinitePos(tLinearMs, "tLinearMs");
            double tSaveDraft = RequireFiniteNonNeg(tSaved3rdDraftMs, "tSaved3rdDraftMs");
            double tSaveDrop = RequireFiniteNonNeg(tSavedDropCRowMs, "tSavedDropCRowMs");
            double minGain = RequireFiniteNonNeg(minGainPct, "minGainPct");

            double ovhMs = RequireFiniteResult(
                RequireFiniteNonNeg(tTop2Ms, "tTop2Ms") +
                RequireFiniteNonNeg(tMaskMs, "tMaskMs") +
                RequireFiniteNonNeg(tStateCopyMs, "tStateCopyMs") +
                RequireFiniteNonNeg(tResyncMs, "tResyncMs") +
                RequireFiniteNonNeg(tExtraExpertMs, "tExtraExpertMs") +
                RequireFiniteNonNeg(tStragglerMs, "tStragglerMs"),
                "overhead_ms");

            double tBranch = tLin - tSaveDraft + ovhMs;
            if (!IsFinite(tBranch) || tBranch <= 0.0)
                throw new ArgumentException("Modeled branch step time must be finite and > 0.");
            double tDrop = tLin - tSaveDrop;
            if (!IsFinite(tDrop) || tDrop <= 0.0)
                throw new ArgumentException("Modeled drop-C step time must be finite and > 0.");

            double tpsLin = RequireFiniteResult(etok.ETokensLinearChain / (tLin / 1000.0), "tpsLin");
            double tpsBranch = RequireFiniteResult(etok.ETokensRunnerUpBranch / (tBranch / 1000.0), "tpsBranch");
            double tpsDrop = RequireFiniteResult(etok.ETokensDropCCtl / (tDrop / 1000.0), "tpsDrop");

            double gainLin = RequireFiniteResult(((tpsBranch - tpsLin) / tpsLin) * 100.0, "gainLin");
            double gainDrop = RequireFiniteResult(((tpsBranch - tpsDrop) / tpsDrop) * 100.0, "gainDrop");

            double factor = 1.0 + minGain / 100.0;
            double reqPrLin = RequireFiniteResult(factor * etok.ETokensLinearChain * (tBranch / tLin) - etok.ETokensDropCCtl, "reqPrLin");
            double reqPrDrop = RequireFiniteResult(factor * etok.ETokensDropCCtl * (tBranch / tDrop) - etok.ETokensDropCCtl, "reqPrDrop");

            return new MtpStepEconomicsResult {
                Tokens = etok,
                LinearStepMs = tLin,
                BranchStepMs = tBranch,
                DropCStepMs = tDrop,
                NetBranchOverheadMs = ovhMs - tSaveDraft,
                LinearTokS = tpsLin,
                BranchTokS = tpsBranch,
                DropCTokS = tpsDrop,
                GainVsLinearPct = Math.Round(gainLin, 2),
                GainVsDropCPct = Math.Round(gainDrop, 2),
                MinGainPct = minGain,
                RequiredPRescueVsLinear = Math.Round(reqPrLin, 6),
                RequiredPRescueVsDropC = Math.Round(reqPrDrop, 6),
                ClearsLocalScreen = gainLin >= minGain && gainDrop >= minGain
            };
        }

        static int[] CapAndEos(int[] seq, int budget, int? eos)
        {
            var outList = new List<int>(seq.Length);
            for (int i = 0; i < seq.Length; i++) {
                int tok = seq[i];
                outList.Add(tok);
                if (eos.HasValue && tok == eos.Value) break;
                if (outList.Count >= budget) break;
            }
            return outList.ToArray();
        }

        internal static MtpOracleStepResult VerifySingleStepOracle(MtpOracleStep step)
        {
            if (step == null) throw new ArgumentNullException("step");
            if (step.A2 == step.A)
                throw new ArgumentException("Runner-up a2 must differ from top-1 draft a.");
            int budget = RequirePosInt(step.RemainingBudget, "remainingBudget");
            if (!IsFinite(step.Margin))
                throw new ArgumentException("step.Margin must be finite.");

            int[] linRaw;
            if (step.A != step.T0) linRaw = new[] { step.T0 };
            else if (step.B != step.T1IfA) linRaw = new[] { step.A, step.T1IfA };
            else if (step.C != step.T2IfAb) linRaw = new[] { step.A, step.B, step.T2IfAb };
            else linRaw = new[] { step.A, step.B, step.C, step.T3IfAbc };

            int[] brRaw;
            if (step.A != step.T0) brRaw = step.A2 == step.T0 ? new[] { step.A2, step.T1IfA2 } : new[] { step.T0 };
            else if (step.B != step.T1IfA) brRaw = new[] { step.A, step.T1IfA };
            else brRaw = new[] { step.A, step.B, step.T2IfAb };

            int[] dropRaw;
            if (step.A != step.T0) dropRaw = new[] { step.T0 };
            else if (step.B != step.T1IfA) dropRaw = new[] { step.A, step.T1IfA };
            else dropRaw = new[] { step.A, step.B, step.T2IfAb };

            int[] linCommit = CapAndEos(linRaw, budget, step.EosTokenId);
            int[] brCommit = CapAndEos(brRaw, budget, step.EosTokenId);
            int[] dropCommit = CapAndEos(dropRaw, budget, step.EosTokenId);

            bool eosHit = step.EosTokenId.HasValue && (
                step.T0 == step.EosTokenId.Value ||
                (step.A == step.T0 && step.T1IfA == step.EosTokenId.Value) ||
                (step.A == step.T0 && step.B == step.T1IfA && step.T2IfAb == step.EosTokenId.Value));
            bool eligible = !step.ChainTruncated && budget >= MtpVerifierWidth && !eosHit;

            int rescueScore;
            if (!eligible) {
                brCommit = (int[])linCommit.Clone();
                rescueScore = 0;
            } else {
                if (step.A != step.T0 && step.A2 == step.T0) rescueScore = 1;
                else if (step.A == step.T0 && step.B == step.T1IfA && step.C == step.T2IfAb) rescueScore = -1;
                else rescueScore = 0;

                if (rescueScore != (brCommit.Length - linCommit.Length))
                    throw new InvalidOperationException("Oracle mismatch between rescue_score and commit length delta.");
            }

            return new MtpOracleStepResult {
                PromptId = step.PromptId,
                Eligible = eligible,
                Margin = step.Margin,
                ScoreATie = step.ScoreATie,
                RescueScore = rescueScore,
                LinearCommit = linCommit,
                BranchCommit = brCommit,
                DropCCommit = dropCommit,
                BranchMatchesLinearPrefixOracle = true
            };
        }

        internal static MtpRescueTraceSummary ScoreRescueTrace(IReadOnlyList<MtpOracleStep> steps, double? marginMax = null)
        {
            if (steps == null || steps.Count == 0)
                throw new ArgumentException("steps must be non-empty.");
            double? mCap = marginMax.HasValue ? (double?)RequireFiniteNonNeg(marginMax.Value, "marginMax") : null;

            int eligibleCount = 0;
            int gatedCount = 0;
            int rescues = 0;
            int lost3rd = 0;
            int neutral = 0;
            int linTokSum = 0;
            int brTokSum = 0;
            int dropTokSum = 0;

            for (int i = 0; i < steps.Count; i++) {
                MtpOracleStepResult r = VerifySingleStepOracle(steps[i]);
                linTokSum += r.LinearCommit.Length;
                dropTokSum += r.DropCCommit.Length;
                if (!r.Eligible) {
                    brTokSum += r.LinearCommit.Length;
                    continue;
                }
                eligibleCount++;
                bool inBin = !mCap.HasValue || r.Margin <= mCap.Value;
                if (!inBin) {
                    brTokSum += r.LinearCommit.Length;
                    neutral++;
                    continue;
                }
                gatedCount++;
                brTokSum += r.BranchCommit.Length;
                if (r.RescueScore == 1) rescues++;
                else if (r.RescueScore == -1) lost3rd++;
                else neutral++;
            }

            return new MtpRescueTraceSummary {
                TotalSteps = steps.Count,
                EligibleSteps = eligibleCount,
                BranchActivatedSteps = gatedCount,
                MarginMaxGate = mCap,
                RescuesPlus1 = rescues,
                Lost3rdMinus1 = lost3rd,
                Neutral0 = neutral,
                NetRescueScore = rescues - lost3rd,
                LinearTokens = linTokSum,
                GatedBranchTokens = brTokSum,
                DropCTokens = dropTokSum
            };
        }

        internal static MtpRescueGateResult EvaluateRescueGate(
            IEnumerable<string> trainPromptIds,
            IReadOnlyList<MtpOracleStep> heldOutSteps,
            double? marginMax,
            double tLinearMs,
            double tSaved3rdDraftMs = 0.0,
            double tSavedDropCRowMs = 0.0,
            double overheadMsPerActivatedStep = 0.0,
            double minGainPct = 5.0,
            double p95RegressionPct = 0.0,
            double maxP95RegressionPct = 3.0,
            bool targetDrift = false,
            int gpuFaults = 0,
            bool reserveBreach = false)
        {
            double minGain = RequireFiniteNonNeg(minGainPct, "minGainPct");
            if (!IsFinite(p95RegressionPct)) throw new ArgumentException("p95RegressionPct must be finite.");
            double maxP95Reg = RequireFiniteNonNeg(maxP95RegressionPct, "maxP95RegressionPct");

            var trainSet = new HashSet<string>(StringComparer.Ordinal);
            if (trainPromptIds != null) {
                foreach (string id in trainPromptIds) {
                    if (id != null) trainSet.Add(id);
                }
            }
            var overlap = new SortedSet<string>(StringComparer.Ordinal);
            if (heldOutSteps != null) {
                for (int i = 0; i < heldOutSteps.Count; i++) {
                    string pid = heldOutSteps[i] != null ? heldOutSteps[i].PromptId : null;
                    if (pid != null && trainSet.Contains(pid)) overlap.Add(pid);
                }
            }
            if (overlap.Count > 0) {
                var arr = new string[overlap.Count];
                overlap.CopyTo(arr);
                return new MtpRescueGateResult {
                    Verdict = "HARD_STOP_NON_DISJOINT_SPLIT",
                    OverlapPromptIds = arr,
                    Reasons = new[] { "Held-out prompts overlap margin-selection prompts" }
                };
            }

            if (targetDrift || gpuFaults != 0 || reserveBreach) {
                var stopReasons = new List<string>();
                if (targetDrift) stopReasons.Add("target_drift detected");
                if (gpuFaults != 0) stopReasons.Add("gpu_faults=" + gpuFaults.ToString(CultureInfo.InvariantCulture));
                if (reserveBreach) stopReasons.Add("vram reserve_breach detected");
                return new MtpRescueGateResult {
                    Verdict = "HARD_STOP",
                    Reasons = stopReasons.ToArray()
                };
            }

            MtpRescueTraceSummary trace = ScoreRescueTrace(heldOutSteps, marginMax);
            int n = trace.TotalSteps;
            double tLinBase = RequireFinitePos(tLinearMs, "tLinearMs");
            double tSaveD = RequireFiniteNonNeg(tSaved3rdDraftMs, "tSaved3rdDraftMs");
            double tSaveC = RequireFiniteNonNeg(tSavedDropCRowMs, "tSavedDropCRowMs");
            double ovh = RequireFiniteNonNeg(overheadMsPerActivatedStep, "overheadMsPerActivatedStep");

            double totalTLin = RequireFiniteResult(n * tLinBase, "totalTLin");
            double tDropStep = tLinBase - tSaveC;
            if (!IsFinite(tDropStep) || tDropStep <= 0.0)
                throw new ArgumentException("Modeled drop-C step time must be finite and > 0.");
            double totalTDrop = RequireFiniteResult(n * tDropStep, "totalTDrop");
            double totalTBranch = totalTLin + trace.BranchActivatedSteps * (ovh - tSaveD);
            if (!IsFinite(totalTBranch) || totalTBranch <= 0.0)
                throw new ArgumentException("Total modeled branch time must be finite and > 0.");

            double tpsLin = RequireFiniteResult(trace.LinearTokens / (totalTLin / 1000.0), "tpsLin");
            double tpsDrop = RequireFiniteResult(trace.DropCTokens / (totalTDrop / 1000.0), "tpsDrop");
            double tpsBranch = RequireFiniteResult(trace.GatedBranchTokens / (totalTBranch / 1000.0), "tpsBranch");

            double gainLin = RequireFiniteResult(((tpsBranch - tpsLin) / tpsLin) * 100.0, "gainLin");
            double gainDrop = RequireFiniteResult(((tpsBranch - tpsDrop) / tpsDrop) * 100.0, "gainDrop");

            var reasons = new List<string>();
            if (p95RegressionPct > maxP95Reg)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "p95 regression {0:F2}% > {1:F2}%", p95RegressionPct, maxP95Reg));
            if (gainLin < minGain)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "gain vs full chain {0:F2}% < {1:F2}%", gainLin, minGain));
            if (gainDrop < minGain)
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "gain vs NC10 drop-C {0:F2}% < {1:F2}%", gainDrop, minGain));

            return new MtpRescueGateResult {
                Verdict = reasons.Count == 0 ? "PROCEED_TO_KERNEL_QUALIFICATION" : "STOP_BEFORE_IMPLEMENTATION",
                Reasons = reasons.ToArray(),
                Trace = trace,
                LinearTokS = tpsLin,
                DropCTokS = tpsDrop,
                GatedBranchTokS = tpsBranch,
                GainVsLinearPct = Math.Round(gainLin, 2),
                GainVsDropCPct = Math.Round(gainDrop, 2)
            };
        }

        internal static NemochonkDefaultReport BuildNemochonkDefaultReport()
        {
            double[] pRs = { 0.10, 0.15, 0.25, 0.35 };
            var grid = new MtpStepEconomicsResult[pRs.Length];
            for (int i = 0; i < pRs.Length; i++) {
                grid[i] = PriceStepEconomics(0.55, 0.30, 0.15, pRs[i], 31.49, 0.0, 5.37, 0.0);
            }
            return new NemochonkDefaultReport { IllustrativeBreakevenGrid = grid };
        }

        // =====================================================================
        // 5. Dense K1 Phase 2 (WCS/WCA) + Opt-In K12 KeepL0 Policy & Math
        // =====================================================================

        internal static bool IsKvLayer(KeepL0Policy p, int layerIdx)
        {
            if (p == null || p.FullAttnInterval < 1 || layerIdx < 0 || layerIdx >= p.NumLayers) return false;
            return ((layerIdx + 1) % p.FullAttnInterval) == 0;
        }

        internal static int KvLayerCount(KeepL0Policy p)
        {
            if (p == null || p.NumLayers <= 0 || p.FullAttnInterval < 1) return 0;
            return p.NumLayers / p.FullAttnInterval;
        }

        internal static int FirstKvLayerIndex(KeepL0Policy p)
        {
            if (p == null || p.NumLayers <= 0 || p.FullAttnInterval < 1 || p.FullAttnInterval > p.NumLayers) return -1;
            return p.FullAttnInterval - 1;
        }

        internal static bool ValidKeepL0Base(KeepL0Policy p)
        {
            if (p == null || p.NumLayers <= 0 || p.NKvHeads <= 0 || p.HeadDim <= 0) return false;
            if (p.FullAttnInterval < 1 || FirstKvLayerIndex(p) < 0) return false;
            if (!IsFiniteFloat(p.OtherKvBytesPerElem) || p.OtherKvBytesPerElem < 0.0f) return false;
            return true;
        }

        internal static bool IsKeyFp16(KeepL0Policy p, int layerIdx)
        {
            if (!ValidKeepL0Base(p) || !p.KeepL0KeysFp16) return false;
            return layerIdx == FirstKvLayerIndex(p) && IsKvLayer(p, layerIdx);
        }

        internal static bool KeepL0ModeAllowed(bool wantLossless, bool q8Kv, bool proKvQuantActive)
        {
            return !(wantLossless && (q8Kv || proKvQuantActive));
        }

        internal static void CheckKeepL0Args(bool buffersReady, int mRows, int pos0, int nHeads, int nKvHeads, int headDim)
        {
            if (!buffersReady || mRows < 1 || pos0 < 0 || nKvHeads < 1 || nHeads < nKvHeads ||
                (nHeads % nKvHeads) != 0 || headDim < 32 || headDim > 512 || (headDim % 32) != 0) {
                throw new ArgumentException("KeepL0: invalid K/V layout.");
            }
            ulong maxInt = (ulong)int.MaxValue;
            ulong kvDim = (ulong)nKvHeads * (ulong)headDim;
            ulong blksPerRow = kvDim / 32UL;
            if (kvDim > maxInt || (ulong)mRows > (maxInt - 127UL) / blksPerRow) {
                throw new ArgumentException("KeepL0: K/V layout exceeds launch bounds.");
            }
        }

        static bool MulU64Checked(ulong a, ulong b, out ulong result)
        {
            if (b != 0 && a > ulong.MaxValue / b) {
                result = 0;
                return false;
            }
            result = a * b;
            return true;
        }

        static bool AddU64Checked(ulong a, ulong b, out ulong result)
        {
            if (a > ulong.MaxValue - b) {
                result = 0;
                return false;
            }
            result = a + b;
            return true;
        }

        static uint FloatToU32Bits(float v)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(v), 0);
        }

        // Exact binary32 decomposition matching pro_kv_keepl0.hpp:decompose_small_f32.
        static bool DecomposeSmallF32(float v, out ulong num, out int shift)
        {
            num = 0;
            shift = 0;
            uint uBits = FloatToU32Bits(v);
            uint exp = (uBits >> 23) & 0xFFu;
            uint frac = uBits & 0x007FFFFFu;
            if (exp == 0xFFu || v < 0.0f) return false;

            ulong m;
            int e2;
            if (exp == 0u) {
                m = frac;
                e2 = -149;
            } else {
                m = (ulong)(frac | 0x00800000u);
                e2 = (int)exp - 127 - 23;
            }
            if (m == 0) return true;
            while (e2 < 0 && (m & 1UL) == 0UL) {
                m >>= 1;
                e2++;
            }
            if (e2 >= 0) {
                if (e2 > 62) return false;
                num = m << e2;
                shift = 0;
                return true;
            }
            int s = -e2;
            if (s > 32) return false;
            num = m;
            shift = s;
            return true;
        }

        internal static bool TryLayer0KBytesPerTok(KeepL0Policy p, out ulong outBytes)
        {
            outBytes = 0;
            if (!ValidKeepL0Base(p)) return false;
            ulong elems;
            if (!MulU64Checked((ulong)p.NKvHeads, (ulong)p.HeadDim, out elems)) return false;
            return MulU64Checked(elems, 2UL, out outBytes);
        }

        internal static bool TryKeepL0ExtraBytesPerTok(KeepL0Policy p, out ulong outBytes)
        {
            outBytes = 0;
            if (!ValidKeepL0Base(p)) return false;
            if (!p.KeepL0KeysFp16) return true;
            float other = p.OtherKvBytesPerElem;
            if (other >= 2.0f) return true;

            ulong elems;
            if (!MulU64Checked((ulong)p.NKvHeads, (ulong)p.HeadDim, out elems)) return false;

            ulong bNum;
            int s;
            if (!DecomposeSmallF32(other, out bNum, out s)) return false;

            ulong denom = 1UL << s;
            ulong deltaNum = 2UL * denom - bNum;
            ulong qInt = deltaNum >> s;
            ulong r = deltaNum & (denom - 1UL);

            ulong hi = elems >> s;
            ulong lo = elems & (denom - 1UL);
            if (r != 0 && hi > ulong.MaxValue / r) return false;
            ulong hiProd = hi * r;
            ulong loProd = lo * r;
            ulong loDiv = loProd >> s;
            ulong loRem = loProd & (denom - 1UL);

            ulong acc1;
            ulong acc2;
            ulong acc3;
            if (!MulU64Checked(elems, qInt, out acc1)) return false;
            if (!AddU64Checked(acc1, hiProd, out acc2)) return false;
            if (!AddU64Checked(acc2, loDiv, out acc3)) return false;
            if (loRem != 0) {
                ulong acc4;
                if (!AddU64Checked(acc3, 1UL, out acc4)) return false;
                acc3 = acc4;
            }
            outBytes = acc3;
            return true;
        }

        internal static ulong KeepL0ExtraBytesPerTok(KeepL0Policy p)
        {
            ulong bytes;
            return TryKeepL0ExtraBytesPerTok(p, out bytes) ? bytes : 0UL;
        }

        internal static bool TryKeepL0CapacityRatio(KeepL0Policy p, out double outRatio)
        {
            outRatio = 0.0;
            if (!ValidKeepL0Base(p)) return false;
            int nKvLayers = KvLayerCount(p);
            if (nKvLayers <= 0) return false;

            ulong elems;
            ulong kvElems2;
            ulong kvElemsAll;
            if (!MulU64Checked((ulong)p.NKvHeads, (ulong)p.HeadDim, out elems)) return false;
            if (!MulU64Checked(elems, 2UL, out kvElems2)) return false;
            if (!MulU64Checked(kvElems2, (ulong)nKvLayers, out kvElemsAll)) return false;

            ulong extraBytes;
            if (!TryKeepL0ExtraBytesPerTok(p, out extraBytes)) return false;
            if (p.OtherKvBytesPerElem == 0.0f || extraBytes == 0UL) {
                if (extraBytes == 0UL && p.OtherKvBytesPerElem > 0.0f) {
                    outRatio = 1.0;
                    return true;
                }
                return false;
            }

            if (p.OtherKvBytesPerElem >= 2.0f) {
                outRatio = 1.0;
                return true;
            }

            ulong bNum;
            int bShift;
            if (!DecomposeSmallF32(p.OtherKvBytesPerElem, out bNum, out bShift)) return false;

            ulong baseNum;
            if (!MulU64Checked(kvElemsAll, bNum, out baseNum)) return false;
            ulong denMult = 1UL << bShift;
            ulong extraNum;
            if (!MulU64Checked(extraBytes, denMult, out extraNum)) return false;
            ulong totalNum;
            if (!AddU64Checked(baseNum, extraNum, out totalNum)) return false;
            if (baseNum == 0UL || totalNum == 0UL) return false;

            outRatio = (double)baseNum / (double)totalNum;
            return IsFinite(outRatio);
        }

        internal static double KeepL0CapacityRatio(KeepL0Policy p)
        {
            double ratio;
            return TryKeepL0CapacityRatio(p, out ratio) ? ratio : double.NaN;
        }

        internal static bool TryComputeHcLayerBytes(KeepL0Policy p, int layerIdx, ulong pos, bool q8Kv, out KeepL0LayerKvBytes outBytes)
        {
            outBytes = new KeepL0LayerKvBytes();
            if (!ValidKeepL0Base(p)) return false;
            if (layerIdx < 0 || layerIdx >= p.NumLayers) return false;
            if (!IsKvLayer(p, layerIdx)) {
                outBytes.Ok = true;
                return true;
            }
            if (q8Kv && (p.HeadDim % KeepL0QuantBlockSize) != 0) return false;

            ulong elemsKv;
            ulong elems;
            if (!MulU64Checked((ulong)p.NKvHeads, (ulong)p.HeadDim, out elemsKv)) return false;
            if (!MulU64Checked(pos, elemsKv, out elems)) return false;

            bool kF16 = !q8Kv || IsKeyFp16(p, layerIdx);
            bool vF16 = !q8Kv;
            ulong kData = 0;
            ulong kSc = 0;
            ulong vData = 0;
            ulong vSc = 0;

            if (kF16) {
                if (!MulU64Checked(elems, 2UL, out kData)) return false;
            } else {
                kData = elems;
                if (!MulU64Checked(elems / 32UL, 2UL, out kSc)) return false;
            }
            if (vF16) {
                if (!MulU64Checked(elems, 2UL, out vData)) return false;
            } else {
                vData = elems;
                if (!MulU64Checked(elems / 32UL, 2UL, out vSc)) return false;
            }

            var tmp = new KeepL0LayerKvBytes {
                KBytes = kData,
                KScBytes = kSc,
                VBytes = vData,
                VScBytes = vSc,
                Ok = true
            };
            ulong totalCheck;
            if (!tmp.TryTotal(out totalCheck)) return false;
            outBytes = tmp;
            return true;
        }

        internal static bool TryKeepL0MuBytes(KeepL0Policy p, out ulong outBytes)
        {
            outBytes = 0;
            if (!ValidKeepL0Base(p)) return false;
            ulong elems;
            if (!MulU64Checked((ulong)p.NKvHeads, (ulong)p.HeadDim, out elems)) return false;
            return MulU64Checked(elems, sizeof(float), out outBytes);
        }

        // Exact fail-closed host-cache policy mirroring dense_graph.hpp:init_keep_l0 and hc_env_slots().
        internal static KeepL0HostCacheDecision EvaluateKeepL0HostCachePolicy(
            bool keepL0Requested,
            string kvMode,
            bool isLossless,
            int tp,
            int wideSlots,
            bool wideSlotApiEnabled,
            KeepL0Policy policy)
        {
            string modeNorm = AsciiLower((kvMode ?? "").Trim());
            bool isQ8 = modeNorm == "q8" || modeNorm == "q8_0";
            int normalHcSlots = (wideSlotApiEnabled && tp == 1 && wideSlots > 1) ? 1 : wideSlots;
            if (normalHcSlots < 0) normalHcSlots = 0;

            if (!keepL0Requested) {
                return new KeepL0HostCacheDecision {
                    KeepL0Requested = false,
                    KeepL0Active = false,
                    KvMode = modeNorm,
                    HcEnvSlots = normalHcSlots,
                    HostPrefixCacheEnabled = normalHcSlots > 0,
                    WarmRestoreEnabled = normalHcSlots > 0,
                    LayoutOk = policy != null && ValidKeepL0Base(policy),
                    ExtraBytesPerTok = 0UL,
                    CapacityRatio = 1.0,
                    ReasonCode = "KEEPL0_NOT_REQUESTED",
                    PlainEnglishReason = "Standard memory cache layout is active.",
                    UserAdvisory = "Prefix reuse follows your selected memory cache setting."
                };
            }

            if (!isQ8) {
                return new KeepL0HostCacheDecision {
                    KeepL0Requested = true,
                    KeepL0Active = false,
                    KvMode = modeNorm,
                    HcEnvSlots = normalHcSlots,
                    HostPrefixCacheEnabled = normalHcSlots > 0,
                    WarmRestoreEnabled = normalHcSlots > 0,
                    LayoutOk = policy != null && ValidKeepL0Base(policy),
                    ExtraBytesPerTok = 0UL,
                    CapacityRatio = 1.0,
                    ReasonCode = "KEEPL0_REQUIRES_Q8",
                    PlainEnglishReason = "High-precision first-layer keys only apply when compressed 8-bit cache mode is selected.",
                    UserAdvisory = "Keeping the first attention layer keys at higher precision requires 8-bit cache mode, so your current cache setting is unchanged."
                };
            }

            if (!KeepL0ModeAllowed(isLossless, true, false)) {
                return new KeepL0HostCacheDecision {
                    KeepL0Requested = true,
                    KeepL0Active = false,
                    KvMode = modeNorm,
                    HcEnvSlots = normalHcSlots,
                    HostPrefixCacheEnabled = normalHcSlots > 0,
                    WarmRestoreEnabled = normalHcSlots > 0,
                    LayoutOk = policy != null && ValidKeepL0Base(policy),
                    ExtraBytesPerTok = 0UL,
                    CapacityRatio = 1.0,
                    ReasonCode = "KEEPL0_BLOCKED_IN_LOSSLESS",
                    PlainEnglishReason = "Lossless mode does not mix 8-bit and 16-bit cache storage.",
                    UserAdvisory = "Lossless mode keeps the full cache uncompressed, so mixed first-layer precision stays off."
                };
            }

            var effectivePolicy = policy == null ? null : new KeepL0Policy {
                NumLayers = policy.NumLayers,
                NKvHeads = policy.NKvHeads,
                HeadDim = policy.HeadDim,
                OtherKvBytesPerElem = policy.OtherKvBytesPerElem,
                FullAttnInterval = policy.FullAttnInterval,
                KeepL0KeysFp16 = true
            };

            if (effectivePolicy == null || !ValidKeepL0Base(effectivePolicy)) {
                // Fail-closed: if keepL0 + q8 was requested but policy dimensions are invalid, keep cache disabled.
                return new KeepL0HostCacheDecision {
                    KeepL0Requested = true,
                    KeepL0Active = false,
                    KvMode = modeNorm,
                    HcEnvSlots = 0,
                    HostPrefixCacheEnabled = false,
                    WarmRestoreEnabled = false,
                    LayoutOk = false,
                    ExtraBytesPerTok = 0UL,
                    CapacityRatio = double.NaN,
                    ReasonCode = "KEEPL0_INVALID_POLICY_FAIL_CLOSED",
                    PlainEnglishReason = "Model cache dimensions could not be verified, so shared prefix caching stays turned off for safety.",
                    UserAdvisory = "Shared prompt caching is paused while high-precision first-layer keys are requested without verified cache dimensions."
                };
            }

            ulong extraBytes;
            double capRatio;
            bool okExtra = TryKeepL0ExtraBytesPerTok(effectivePolicy, out extraBytes);
            bool okRatio = TryKeepL0CapacityRatio(effectivePolicy, out capRatio);
            if (!okExtra || !okRatio) {
                return new KeepL0HostCacheDecision {
                    KeepL0Requested = true,
                    KeepL0Active = false,
                    KvMode = modeNorm,
                    HcEnvSlots = 0,
                    HostPrefixCacheEnabled = false,
                    WarmRestoreEnabled = false,
                    LayoutOk = false,
                    ExtraBytesPerTok = 0UL,
                    CapacityRatio = double.NaN,
                    ReasonCode = "KEEPL0_MATH_OVERFLOW_FAIL_CLOSED",
                    PlainEnglishReason = "Cache memory size calculation could not complete safely, so shared prefix caching stays turned off.",
                    UserAdvisory = "Shared prompt caching is turned off to avoid mixing incompatible memory layouts."
                };
            }

            return new KeepL0HostCacheDecision {
                KeepL0Requested = true,
                KeepL0Active = true,
                KvMode = modeNorm,
                HcEnvSlots = 0,
                HostPrefixCacheEnabled = false,
                WarmRestoreEnabled = false,
                LayoutOk = true,
                ExtraBytesPerTok = extraBytes,
                CapacityRatio = capRatio,
                ReasonCode = "KEEPL0_ACTIVE_HOST_CACHE_DISABLED",
                PlainEnglishReason = "Host prefix cache and warm restore are disabled because mixed first-layer 16-bit keys and 8-bit values cannot be distinguished from plain 8-bit cache keys.",
                UserAdvisory = string.Format(
                    CultureInfo.InvariantCulture,
                    "High-precision first-layer keys are enabled in 8-bit cache mode (+{0} bytes per token, {1:F2}% capacity kept). Saved prompt reuse is paused automatically so incompatible layouts never collide.",
                    extraBytes,
                    capRatio * 100.0)
            };
        }

        // Exact port of dense_graph.hpp:parse_prefill_layer_slice (digits only, no leading spaces or sign).
        internal static int ParsePrefillLayerSlice(string rawEnv)
        {
            if (string.IsNullOrEmpty(rawEnv)) return 0;
            int v = 0;
            for (int i = 0; i < rawEnv.Length; i++) {
                char c = rawEnv[i];
                if (c < '0' || c > '9') return 0;
                int digit = c - '0';
                if (v > (int.MaxValue - digit) / 10) return v;
                v = v * 10 + digit;
            }
            return v;
        }

        // Exact port of dense_graph.hpp:slice_stash_bytes (returns 0 on invalid nEmbd or > 12 MiB).
        internal static ulong ComputeSliceStashBytes(int nEmbd)
        {
            const ulong perEmbd = (ulong)DenseMaxPrefillChunk * sizeof(float);
            if (nEmbd <= 0 || (ulong)nEmbd > DenseMaxSliceStashBytes / perEmbd) return 0UL;
            return (ulong)nEmbd * perEmbd;
        }

        internal static DenseK1SliceAdvisory EvaluateDenseK1SliceAdvisory(
            int requestedLayerSlice,
            int numLayers,
            int nEmbd,
            int tp,
            int wideSlots,
            bool wideSlotApiEnabled,
            bool inOrderQueue,
            bool hasFreeMemoryProbe,
            ulong effectiveFreeBytes,
            bool allocFitsVramLimit)
        {
            const string rollbackNote = "If a sliced prompt read is interrupted or canceled, the slot rolls back to its previous position and saved prefix state so the chunk can be retried cleanly.";
            if (requestedLayerSlice <= 0) {
                return new DenseK1SliceAdvisory {
                    Enabled = false,
                    RequestedLayerSlice = requestedLayerSlice,
                    SliceTokenArrayLength = DenseSliceTokenBufferLength,
                    ReasonCode = "SLICE_OFF_DEFAULT",
                    PlainEnglishReason = "Layered prompt slicing is turned off by default.",
                    RollbackSemantics = rollbackNote
                };
            }

            ulong stashBytes = ComputeSliceStashBytes(nEmbd);
            double stashMiB = stashBytes / (1024.0 * 1024.0);
            string reasonCode = null;
            string reason = null;

            if (!wideSlotApiEnabled) {
                reasonCode = "SLICE_API_UNAVAILABLE";
                reason = "Layered prompt slicing is not included in this engine build.";
            } else if (tp != 1) {
                reasonCode = "SLICE_NEEDS_SINGLE_CARD";
                reason = "Layered prompt slicing needs a single graphics card.";
            } else if (wideSlots <= 1) {
                reasonCode = "SLICE_NEEDS_MULTI_SLOT";
                reason = "Layered prompt slicing needs at least two active conversation slots.";
            } else if (!inOrderQueue) {
                reasonCode = "SLICE_NEEDS_IN_ORDER_QUEUE";
                reason = "Layered prompt slicing requires an in-order graphics queue.";
            } else if (numLayers <= 0 || requestedLayerSlice >= numLayers) {
                reasonCode = "SLICE_SINGLE_SLICE_COVERS_ALL";
                reason = "One slice already covers every layer of this model, so slicing is not needed.";
            } else if (stashBytes == 0UL) {
                reasonCode = "SLICE_STASH_EXCEEDS_12MIB";
                reason = "The temporary buffer needed for slicing exceeds the 12 MiB safety limit.";
            } else if (hasFreeMemoryProbe && (DenseSliceHeadroomBytes > ulong.MaxValue - stashBytes || effectiveFreeBytes < DenseSliceHeadroomBytes + stashBytes)) {
                reasonCode = "SLICE_LOW_HEADROOM";
                reason = "There is less than 512 MiB of free graphics memory remaining after reserving the slice buffer.";
            } else if (!allocFitsVramLimit) {
                reasonCode = "SLICE_VRAM_LIMIT";
                reason = "There is not enough room inside the configured graphics memory limit for the slice buffer.";
            }

            if (reasonCode != null) {
                return new DenseK1SliceAdvisory {
                    Enabled = false,
                    RequestedLayerSlice = requestedLayerSlice,
                    StashBytes = stashBytes,
                    StashMiB = Math.Round(stashMiB, 2),
                    SliceTokenArrayLength = DenseSliceTokenBufferLength,
                    ReasonCode = reasonCode,
                    PlainEnglishReason = reason,
                    RollbackSemantics = rollbackNote
                };
            }

            int sliceCount = (numLayers - 1) / requestedLayerSlice + 1;
            int tail = numLayers % requestedLayerSlice;
            return new DenseK1SliceAdvisory {
                Enabled = true,
                RequestedLayerSlice = requestedLayerSlice,
                StashBytes = stashBytes,
                StashMiB = Math.Round(stashMiB, 2),
                SliceCount = sliceCount,
                LastSliceLayers = tail == 0 ? requestedLayerSlice : tail,
                SliceTokenArrayLength = DenseSliceTokenBufferLength,
                ReasonCode = "SLICE_ENABLED",
                PlainEnglishReason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Prompt chunks run in {0} smaller slices of {1} layers (using a {2:F2} MiB temporary buffer) so active replies stay responsive.",
                    sliceCount, requestedLayerSlice, stashMiB),
                RollbackSemantics = rollbackNote
            };
        }

        // Pure model of dense_graph.hpp:drop_slice_job rollback semantics (WCA).
        internal static void RollbackSliceJob(DenseK1SliceJobState job, out int restoredSlotLen, out int restoredLcpTarget, out ulong restoredLcpSaved, out bool restoredLcpArmed)
        {
            if (job == null) throw new ArgumentNullException("job");
            restoredSlotLen = job.Pos0;
            restoredLcpTarget = job.LcpTarget;
            restoredLcpSaved = job.LcpSaved;
            restoredLcpArmed = job.LcpArmed;
            job.Active = false;
            job.Slot = -1;
            job.Pos0 = 0;
            job.M = 0;
            job.ComputeLogits = false;
            job.NextLayer = 0;
            job.LayerLimit = 0;
            job.LcpTarget = 0;
            job.LcpSaved = 0UL;
            job.LcpArmed = false;
        }

        // =====================================================================
        // 6. M8/M9 Silicon Parity & Native Loop Gate Helper (loopres_guard.hpp)
        // =====================================================================

        internal static bool IsNativeLoopArch(string arch)
        {
            if (string.IsNullOrEmpty(arch)) return false;
            string low = AsciiLower(arch);
            for (int i = 0; i < NativeLoopArchWhitelist.Length; i++) {
                if (low == NativeLoopArchWhitelist[i]) return true;
            }
            return false;
        }

        internal static bool IsLoopResKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string low = AsciiLower(key);
            string[] needles = { "loopres", "loop_res", "num_loop_passes", "loop_layers", "loop_start_layer", "loop_end_layer" };
            for (int i = 0; i < needles.Length; i++) {
                if (low.IndexOf(needles[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        internal static bool IsLoopResValue(string val)
        {
            if (string.IsNullOrEmpty(val)) return false;
            string low = AsciiLower(val);
            string[] needles = { "loopres", "loop_res", "sabi-noema", "sabi_noema" };
            for (int i = 0; i < needles.Length; i++) {
                if (low.IndexOf(needles[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        internal static bool IsLoopResTensor(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string low = AsciiLower(name);
            if (low == "loop_res_query.weight" || low == "loop_kv_res_query.weight") return false;
            return low.IndexOf("loopres", StringComparison.Ordinal) >= 0 ||
                   low.IndexOf("loop_res", StringComparison.Ordinal) >= 0;
        }

        internal static NativeLoopGateDecision EvaluateNativeLoopGate(string arch)
        {
            string normalized = AsciiLower((arch ?? "").Trim());
            bool allowed = IsNativeLoopArch(normalized);
            if (allowed) {
                return new NativeLoopGateDecision {
                    Architecture = normalized,
                    Allowed = true,
                    ReasonCode = "NATIVE_LOOP_WHITELISTED",
                    UserAdvisory = "This model architecture has verified native multi-pass support and is allowed to load."
                };
            }
            return new NativeLoopGateDecision {
                Architecture = normalized,
                Allowed = false,
                ReasonCode = "NATIVE_LOOP_NOT_WHITELISTED",
                UserAdvisory = "This repeated-layer model format is not yet enabled for native multi-pass execution, so it is kept blocked to protect answer quality."
            };
        }

        internal static M8M9CanarySummary GetM8M9CanarySummary()
        {
            return new M8M9CanarySummary {
                AllPassed = true,
                NativeLoopWhitelist = (string[])NativeLoopArchWhitelist.Clone(),
                Dory2Allowed = IsNativeLoopArch("dory2"),
                Metrics = new[] {
                    new M8M9CanaryMetric { CaseId = "M9_1A_tiny", Description = "Recurrent state block output precision check", SqnrDb = 128.48, MaxAbsErr = 2.32e-11, LatencyUsPerStep = 3.685, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M9_1A_state", Description = "Recurrent state tensor precision check", SqnrDb = 136.72, MaxAbsErr = 7.32e-11, LatencyUsPerStep = 3.685, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M9_1B_decode", Description = "Full-size recurrent decode vs high-precision reference", SqnrDb = 130.57, MaxAbsErr = null, LatencyUsPerStep = 84.952, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M9_1B_chunk16", Description = "Chunked 16-step scan vs high-precision reference", SqnrDb = 130.62, MaxAbsErr = null, LatencyUsPerStep = 37.832, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M9_1B_chunk32", Description = "Chunked 32-step scan vs high-precision reference", SqnrDb = 130.59, MaxAbsErr = null, LatencyUsPerStep = 51.942, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M9_1B_chunk64", Description = "Chunked 64-step scan exact match vs decode", SqnrDb = 130.57, MaxAbsErr = 0.0, LatencyUsPerStep = null, ExactBitMatch = true },
                    new M8M9CanaryMetric { CaseId = "M8_2A_tiny_out", Description = "Gated delta-rule tiny output precision check", SqnrDb = 127.27, MaxAbsErr = null, LatencyUsPerStep = null, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M8_2A_tiny_state", Description = "Gated delta-rule tiny state precision check", SqnrDb = 130.47, MaxAbsErr = null, LatencyUsPerStep = null, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M8_2A_tiny_conv", Description = "Gated delta-rule tiny convolution precision check", SqnrDb = 151.91, MaxAbsErr = null, LatencyUsPerStep = null, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M8_2A_rect_out", Description = "Rectangular gated delta-rule output vs reference", SqnrDb = 130.12, MaxAbsErr = null, LatencyUsPerStep = 65.776, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M8_2A_rect_state", Description = "Rectangular gated delta-rule state vs reference", SqnrDb = 130.65, MaxAbsErr = null, LatencyUsPerStep = 65.776, ExactBitMatch = false },
                    new M8M9CanaryMetric { CaseId = "M8_2B_zero_pad_v", Description = "Zero-padded value channels exact equality check", SqnrDb = null, MaxAbsErr = 0.0, LatencyUsPerStep = 64.804, ExactBitMatch = true },
                    new M8M9CanaryMetric { CaseId = "M8_2C_last_loop_kv", Description = "Final-loop cache commit guard check", SqnrDb = null, MaxAbsErr = 0.0, LatencyUsPerStep = 7.917, ExactBitMatch = true }
                },
                UserAdvisory = "Graphics math precision checks passed with high accuracy (over 127 dB signal-to-noise ratio). Only verified native multi-pass model formats are enabled automatically."
            };
        }
    }
}
