using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ArcaneDesktop
{
    /// <summary>
    /// Constants matching k3_wddm_oracle.h verbatim (ABI v1).
    /// Pure managed C# 7.3 reference oracle for K3 Win11 WDDM regular cmdlist batching,
    /// 8-slot zeFence ring, atomic 309 B CRC-32C native-binary cache manifest/state machine,
    /// calibrated Win11 commit-charge math, HostPinBudget, 2x moe_wave bounce ring sizing,
    /// and Level Zero Traps #6 / #7 / #8 / #10 fail-closed guards.
    /// </summary>
    internal static class K3WddmConstants
    {
        internal const uint AbiVersion = 1u;

        // Common unit constants
        internal const ulong MibPerGib = 1024UL;
        internal const ulong BytesPerKib = 1024UL;
        internal const ulong BytesPerMib = 1048576UL;
        internal const ulong Page4kBytes = 4096UL;

        // Subsystem A: Regular cmdlist batcher & 8-slot zeFence ring
        internal const uint RingSize = 8u;
        internal const uint MinBatchLimit = 1u;
        internal const uint DefaultBatchLimit = 64u;
        internal const uint MaxBatchLimit = 256u;
        internal const uint MaxDeviceEventSlots = 64u;

        internal const ulong DefaultFenceTimeoutNs = 5000000000UL; // 5 s hard hang -> fault latch
        internal const ulong WddmGpuSpinCapNs = 50000000UL;       // strict < 50 ms WDDM TDR guard
        internal const ulong PpMarkIntervalNs = 1000000000UL;      // 1 Hz ARC_PP_MARKS early flush

        internal const uint PollSpinIters = 2000u;
        internal const uint PollPauseStride = 32u;
        internal const uint PollYieldIters = 8u;

        internal const ulong StressMinTotalCmds = 1500000UL;
        internal const uint StressMinCmdsPerSubmit = 40u;

        // Subsystem B: Atomic zeModuleGetNativeBinary cache constants
        internal const uint CacheMagic = 0x4B33434Du; // "K3CM"
        internal const uint CacheSchemaVersion = 1u;
        internal const int CacheDriverVerMax = 32;
        internal const int CacheNeoVerMax = 32;
        internal const int CacheBuildFlagsMax = 128;
        internal const int CacheAotTargetMax = 32;
        internal const int CacheSha256Bytes = 32;
        internal const ulong CacheMaxNativeBinBytes = 256UL * BytesPerMib;
        internal const uint Crc32cInit = 0xFFFFFFFFu;
        internal const uint Crc32cPolyReflected = 0x82F63B78u;
        internal const int CacheManifestCanonBytes = 309;
        internal const int CacheManifestRecordBytes = 313; // 309 B canonical body + 4 B LE manifest_crc32c

        // Subsystem C: Calibrated Win11 commit & HostPinBudget constants
        internal const uint WddmScalePermille = 1011u;          // 1.011
        internal const ulong WddmDefaultInterceptMib = 1000UL;  // Dell T2 Round-6 calibrated intercept
        internal const ulong WddmLegacyInterceptMib = 825UL;
        internal const ulong PfSingleStepMaxMib = 1106UL;
        internal const ulong PfDoubleStepMinMib = 2060UL;
        internal const ulong PfDoubleStepMib = 2086UL;
        internal const uint Win11RamWarnPermille = 900u;        // 0.90 * ram_total_mib
        internal const ulong Win11VmmReserveWarnMib = 2048UL;

        internal const ulong SmallRamCapMib = 16384UL;          // <= 16 GiB RAM
        internal const ulong HostPinReserveFloorMib = 12288UL;  // 12 GiB
        internal const uint HostPinReservePermille = 220u;      // 22% of total RAM
        internal const ulong HostPinCap16gMib = 4096UL;         // <= 4 GiB cap on <= 16 GiB RAM
        internal const ulong MaxStagingSlabMib = 2048UL;        // <= 2 GiB single staging slab (Trap #3)
    }

    [Flags]
    internal enum K3WKeyDiffMask : uint
    {
        None = 0u,
        Schema = 1u << 0,
        VendorId = 1u << 1,
        DeviceId = 1u << 2,
        Stepping = 1u << 3,
        DriverVer = 1u << 4,
        NeoVer = 1u << 5,
        IgcHash = 1u << 6,
        KernelSha256 = 1u << 7,
        BuildFlags = 1u << 8,
        AotTarget = 1u << 9,
        NullArg = 0xFFFFFFFFu
    }

    [Flags]
    internal enum K3WWddmWarnings : uint
    {
        None = 0u,
        HostPinCapped4g = 1u << 0,
        HostPinClamped = 1u << 1,
        PinExceedsBudget = 1u << 2,
        PagefileAutogrow = 1u << 3,
        CommitLimitWithStep = 1u << 4,
        DxgiBudgetExceeded = 1u << 5,
        PdhCommitExceedsPred = 1u << 6,
        VmmReserveHigh = 1u << 7,
        BounceRingExceedsPin = 1u << 8,
        StagingSlabTooLarge = 1u << 9,
        SpinCapExceeded = 1u << 10,
        Win11Unbatched0xD1 = 1u << 11,
        VmmIpcMix = 1u << 12,
        SyclCachePersistentRisk = 1u << 13,
        NeoCacheDirMissing = 1u << 14,
        AspmAc0x2Whea17 = 1u << 15,
        InterceptBelowCalibrated = 1u << 16,
        CommitRatioHigh = 1u << 17,
        PfStepOverflow = 1u << 18
    }

    internal enum K3WStatus
    {
        Ok = 0,
        ErrNullArg = 1,
        ErrInvalidConfig = 2,
        ErrInvalidState = 3,
        ErrInvalidTransition = 4,
        ErrOverflow = 5,
        ErrRingFull = 6,
        ErrDrainRequired = 7,
        ErrFaulted = 8,
        ErrTimeout = 9,
        ErrDeviceLost = 10,
        ErrInvalidSlot = 11,
        ErrHostEventInDevPool = 12,
        ErrHotHostResetForbidden = 13,
        ErrEventBusy = 14,
        ErrInvalidKey = 15,
        ErrCacheBadMagic = 16,
        ErrCacheSchemaMismatch = 17,
        ErrCacheKeyMismatch = 18,
        ErrCacheUnsynced = 19,
        ErrCacheCorruptManifest = 20,
        ErrCacheCorruptPayload = 21,
        ErrCachePartialPayload = 22,
        ErrCacheFsyncFailed = 23,
        ErrCacheRenameFailed = 24,
        ErrCacheDirFsyncFailed = 25,
        ErrCacheSizeInvalid = 26,
        ErrCacheGenerationStale = 27,
        ErrPinBudgetExceeded = 28,
        ErrWddmSpinCapExceeded = 29,
        ErrVmmIpcMixForbidden = 30,
        ErrSyclCachePolicyUnsafe = 31
    }

    internal enum K3WCmdlistMode
    {
        InOrder = 0,
        Unordered = 1
    }

    internal enum K3WSubmitPath
    {
        ExecuteCmdlists = 0,
        ImmAppendExp = 1
    }

    internal enum K3WSlotState
    {
        Idle = 0,
        Recording = 1,
        Submitted = 2
    }

    internal enum K3WDrainState
    {
        Clean = 0,
        Required = 1,
        InProgress = 2
    }

    internal enum K3WDevEvState
    {
        Unallocated = 0,
        Reset = 1,
        SignalPending = 2,
        Signaled = 3,
        WaitPending = 4
    }

    internal enum K3WCmdKind
    {
        Kernel = 0,
        Barrier = 1,
        CopyBcs = 2,
        EventResetGpu = 3,
        EventSignalDev = 4,
        EventWaitDev = 5
    }

    internal enum K3WPollResult
    {
        Ready = 0,
        NotReady = 1,
        Timeout = 2,
        DeviceLost = 3
    }

    internal enum K3WCacheState
    {
        Empty = 0,
        Staging = 1,
        VerifiedFsync = 2,
        AtomicRename = 3,
        Ready = 4,
        Quarantined = 5
    }

    internal delegate K3WPollResult K3WPollSlotCallback(uint slotIndex, ulong submitSeq, bool blocking, ulong timeoutNs);

    internal sealed class K3WBatcherConfig
    {
        internal uint BatchLimit { get; set; }
        internal bool ClampBatchLimit { get; set; }
        internal K3WCmdlistMode Mode { get; set; }
        internal K3WSubmitPath SubmitPath { get; set; }
        internal uint DevEventSlotCount { get; set; }
        internal ulong FenceTimeoutNs { get; set; }
        internal ulong PpMarkIntervalNs { get; set; }
        internal bool PpMarksEnabled { get; set; }
        internal bool IsWindows { get; set; }
        internal ulong GpuSpinCapNs { get; set; }

        internal static K3WBatcherConfig CreateDefault(bool isWindows)
        {
            return new K3WBatcherConfig {
                BatchLimit = K3WddmConstants.DefaultBatchLimit,
                ClampBatchLimit = true,
                Mode = K3WCmdlistMode.InOrder,
                SubmitPath = K3WSubmitPath.ExecuteCmdlists,
                DevEventSlotCount = K3WddmConstants.MaxDeviceEventSlots,
                FenceTimeoutNs = K3WddmConstants.DefaultFenceTimeoutNs,
                PpMarkIntervalNs = K3WddmConstants.PpMarkIntervalNs,
                PpMarksEnabled = true,
                IsWindows = isWindows,
                GpuSpinCapNs = isWindows ? (K3WddmConstants.WddmGpuSpinCapNs - 1UL) : 0UL
            };
        }

        internal K3WBatcherConfig Clone()
        {
            return new K3WBatcherConfig {
                BatchLimit = BatchLimit,
                ClampBatchLimit = ClampBatchLimit,
                Mode = Mode,
                SubmitPath = SubmitPath,
                DevEventSlotCount = DevEventSlotCount,
                FenceTimeoutNs = FenceTimeoutNs,
                PpMarkIntervalNs = PpMarkIntervalNs,
                PpMarksEnabled = PpMarksEnabled,
                IsWindows = IsWindows,
                GpuSpinCapNs = GpuSpinCapNs
            };
        }
    }

    internal sealed class K3WBatchSlot
    {
        internal uint SlotIndex { get; set; }
        internal K3WSlotState State { get; set; }
        internal uint CmdCount { get; set; }
        internal ulong SubmitSeq { get; set; }
        internal ulong SubmittedNs { get; set; }
        internal bool FenceSignaled { get; set; }
        internal bool EarlyFlushed { get; set; }
        internal ulong DevEventMask { get; set; }
    }

    internal sealed class K3WDevEventSlot
    {
        internal K3WDevEvState State { get; set; }
        internal bool IsHostVisible { get; set; }
        internal bool CounterBasedNonImm { get; set; }
        internal ulong LastSubmitSeq { get; set; }
        internal byte PendingRingMask { get; set; }
        internal ulong GpuResets { get; set; }
        internal ulong Signals { get; set; }
        internal ulong Waits { get; set; }
        internal ulong HostResetRejections { get; set; }
    }

    internal sealed class K3WBatcherStats
    {
        internal ulong TotalSubmits { get; set; }
        internal ulong TotalCmds { get; set; }
        internal ulong EarlyFlushes { get; set; }
        internal ulong MaxInFlight { get; set; }
        internal ulong PollSpins { get; set; }
        internal ulong PollYields { get; set; }
        internal ulong PollBlockingWaits { get; set; }
        internal ulong SlotsReclaimed { get; set; }
        internal ulong ImmAppendsAllowed { get; set; }
        internal ulong DrainBeforeImmViolations { get; set; }
        internal ulong DrainCompletions { get; set; }
        internal ulong DevEventHostRejects { get; set; }
        internal ulong HotHostResetRejects { get; set; }
        internal ulong FaultCount { get; set; }
    }

    internal sealed class K3WBatcher
    {
        internal K3WBatcherConfig Config { get; set; } = new K3WBatcherConfig();
        internal K3WBatchSlot[] Slots { get; set; } = new K3WBatchSlot[K3WddmConstants.RingSize];
        internal K3WDevEventSlot[] DevEvents { get; set; } = new K3WDevEventSlot[K3WddmConstants.MaxDeviceEventSlots];
        internal K3WBatcherStats Stats { get; set; } = new K3WBatcherStats();
        internal ulong Head { get; set; }
        internal ulong Tail { get; set; }
        internal ulong InFlight { get; set; }
        internal ulong NextSubmitSeq { get; set; }
        internal ulong LastMarkNs { get; set; }
        internal bool HasRecordingSlot { get; set; }
        internal K3WDrainState DrainState { get; set; }
        internal bool Faulted { get; set; }
        internal K3WStatus FaultReason { get; set; }
        internal bool Initialized { get; set; }

        internal K3WStatus Init(K3WBatcherConfig cfg)
        {
            return K3WddmBatchAndCacheOracleService.BatcherInit(this, cfg);
        }

        internal void ResetStats()
        {
            K3WddmBatchAndCacheOracleService.BatcherResetStats(this);
        }

        internal K3WStatus RegisterDevEvent(uint evIdx, bool isHostVisible, bool counterBasedNonImm)
        {
            return K3WddmBatchAndCacheOracleService.BatcherRegisterDevEvent(this, evIdx, isHostVisible, counterBasedNonImm);
        }

        internal K3WStatus RejectHostResetDevEvent(uint evIdx)
        {
            return K3WddmBatchAndCacheOracleService.BatcherRejectHostResetDevEvent(this, evIdx);
        }

        internal K3WStatus AppendCmd(K3WCmdKind kind, uint devEvIdx, ulong nowNs, out uint slotIdx)
        {
            return K3WddmBatchAndCacheOracleService.BatcherAppendCmd(this, kind, devEvIdx, nowNs, out slotIdx);
        }

        internal K3WStatus AppendDevEventReset(uint devEvIdx, ulong nowNs, out uint slotIdx)
        {
            return K3WddmBatchAndCacheOracleService.BatcherAppendDevEventReset(this, devEvIdx, nowNs, out slotIdx);
        }

        internal K3WStatus Flush(ulong nowNs, bool early)
        {
            return K3WddmBatchAndCacheOracleService.BatcherFlush(this, nowNs, early);
        }

        internal K3WStatus SignalSlot(uint slotIdx)
        {
            return K3WddmBatchAndCacheOracleService.BatcherSignalSlot(this, slotIdx);
        }

        internal K3WStatus ReclaimOldest(K3WPollSlotCallback pollFn = null)
        {
            return K3WddmBatchAndCacheOracleService.BatcherReclaimOldest(this, pollFn);
        }

        internal K3WStatus TryImmAppend()
        {
            return K3WddmBatchAndCacheOracleService.BatcherTryImmAppend(this);
        }

        internal K3WStatus DrainBeforeImmAppend(ulong nowNs, K3WPollSlotCallback pollFn = null)
        {
            return K3WddmBatchAndCacheOracleService.BatcherDrainBeforeImmAppend(this, nowNs, pollFn);
        }

        internal K3WStatus SyncAll(ulong nowNs, K3WPollSlotCallback pollFn = null)
        {
            return K3WddmBatchAndCacheOracleService.BatcherSyncAll(this, nowNs, pollFn);
        }

        internal bool IsDrained()
        {
            return K3WddmBatchAndCacheOracleService.BatcherIsDrained(this);
        }

        internal ulong CmdsPerSubmitPermille()
        {
            return K3WddmBatchAndCacheOracleService.BatcherCmdsPerSubmitPermille(this);
        }

        internal bool MeetsStressGate()
        {
            return K3WddmBatchAndCacheOracleService.BatcherMeetsStressGate(this);
        }
    }

    internal sealed class K3WCacheKey
    {
        internal uint SchemaVersion { get; set; } = K3WddmConstants.CacheSchemaVersion;
        internal uint DeviceVendorId { get; set; }
        internal uint DeviceId { get; set; }
        internal uint DeviceStepping { get; set; }
        internal string DriverVersion { get; set; } = "";
        internal string NeoVersion { get; set; } = "";
        internal ulong IgcBuildHash { get; set; }
        internal byte[] KernelSha256 { get; set; } = new byte[K3WddmConstants.CacheSha256Bytes];
        internal string BuildFlags { get; set; } = "";
        internal string AotTarget { get; set; } = "";

        // Optional fixed-width raw byte buffers (to model un-terminated C char[] buffers in validation tests).
        internal byte[] RawDriverVersionBytes { get; set; }
        internal byte[] RawNeoVersionBytes { get; set; }
        internal byte[] RawBuildFlagsBytes { get; set; }
        internal byte[] RawAotTargetBytes { get; set; }

        internal K3WCacheKey Clone()
        {
            var sha = new byte[K3WddmConstants.CacheSha256Bytes];
            if (KernelSha256 != null) {
                int count = Math.Min(KernelSha256.Length, K3WddmConstants.CacheSha256Bytes);
                Buffer.BlockCopy(KernelSha256, 0, sha, 0, count);
            }
            return new K3WCacheKey {
                SchemaVersion = SchemaVersion,
                DeviceVendorId = DeviceVendorId,
                DeviceId = DeviceId,
                DeviceStepping = DeviceStepping,
                DriverVersion = DriverVersion ?? "",
                NeoVersion = NeoVersion ?? "",
                IgcBuildHash = IgcBuildHash,
                KernelSha256 = sha,
                BuildFlags = BuildFlags ?? "",
                AotTarget = AotTarget ?? "",
                RawDriverVersionBytes = RawDriverVersionBytes != null ? (byte[])RawDriverVersionBytes.Clone() : null,
                RawNeoVersionBytes = RawNeoVersionBytes != null ? (byte[])RawNeoVersionBytes.Clone() : null,
                RawBuildFlagsBytes = RawBuildFlagsBytes != null ? (byte[])RawBuildFlagsBytes.Clone() : null,
                RawAotTargetBytes = RawAotTargetBytes != null ? (byte[])RawAotTargetBytes.Clone() : null
            };
        }
    }

    internal sealed class K3WCacheManifest
    {
        internal uint Magic { get; set; }
        internal uint SchemaVersion { get; set; }
        internal K3WCacheKey Key { get; set; } = new K3WCacheKey();
        internal ulong Generation { get; set; }
        internal ulong PayloadBytes { get; set; }
        internal uint PayloadCrc32c { get; set; }
        internal bool FsyncVerified { get; set; }
        internal uint ManifestCrc32c { get; set; }

        internal K3WCacheManifest Clone()
        {
            return new K3WCacheManifest {
                Magic = Magic,
                SchemaVersion = SchemaVersion,
                Key = Key != null ? Key.Clone() : new K3WCacheKey(),
                Generation = Generation,
                PayloadBytes = PayloadBytes,
                PayloadCrc32c = PayloadCrc32c,
                FsyncVerified = FsyncVerified,
                ManifestCrc32c = ManifestCrc32c
            };
        }
    }

    internal sealed class K3WCacheStateMachine
    {
        internal K3WCacheState State { get; set; }
        internal bool Initialized { get; set; }
        internal bool HasCommittedReady { get; set; }
        internal K3WCacheManifest CommittedManifest { get; set; } = new K3WCacheManifest();
        internal K3WCacheManifest StagingManifest { get; set; } = new K3WCacheManifest();
        internal ulong ExpectedPayloadBytes { get; set; }
        internal ulong StagedBytes { get; set; }
        internal uint RunningCrc32c { get; set; }
        internal ulong LastGeneration { get; set; }
        internal bool TmpFilePresent { get; set; }
        internal bool TmpFileQuarantined { get; set; }
        internal bool RenameCommitted { get; set; }
        internal ulong ReadyCommits { get; set; }
        internal ulong QuarantinedCount { get; set; }
        internal ulong RejectedLoads { get; set; }
        internal ulong InvalidTransitions { get; set; }
        internal K3WKeyDiffMask LastMismatchMask { get; set; }
        internal K3WStatus LastError { get; set; }

        internal void Init()
        {
            K3WddmBatchAndCacheOracleService.CacheSmInit(this);
        }

        internal K3WStatus BeginStaging(K3WCacheKey key, ulong expectedPayloadBytes, ulong generation)
        {
            return K3WddmBatchAndCacheOracleService.CacheBeginStaging(this, key, expectedPayloadBytes, generation);
        }

        internal K3WStatus StageChunk(byte[] data, int offset = 0, int count = -1)
        {
            if (data == null)
                return K3WddmBatchAndCacheOracleService.CacheStageChunk(this, null, count < 0 ? 0 : count);
            int len = count < 0 ? (data.Length - offset) : count;
            if (offset < 0 || len < 0 || offset + len > data.Length)
                return K3WddmBatchAndCacheOracleService.CacheQuarantinePublic(this, K3WStatus.ErrInvalidConfig);
            if (offset == 0 && len == data.Length)
                return K3WddmBatchAndCacheOracleService.CacheStageChunk(this, data, len);
            var slice = new byte[len];
            Buffer.BlockCopy(data, offset, slice, 0, len);
            return K3WddmBatchAndCacheOracleService.CacheStageChunk(this, slice, len);
        }

        internal K3WStatus VerifyAndFsync(bool fsyncOk, ulong readbackBytes, uint readbackCrc32c)
        {
            return K3WddmBatchAndCacheOracleService.CacheVerifyAndFsync(this, fsyncOk, readbackBytes, readbackCrc32c);
        }

        internal K3WStatus AtomicRename(bool renameOk)
        {
            return K3WddmBatchAndCacheOracleService.CacheAtomicRename(this, renameOk);
        }

        internal K3WStatus CommitReady(bool dirFsyncOk)
        {
            return K3WddmBatchAndCacheOracleService.CacheCommitReady(this, dirFsyncOk);
        }

        internal K3WStatus AbortOrCrash()
        {
            return K3WddmBatchAndCacheOracleService.CacheAbortOrCrash(this);
        }

        internal K3WStatus ValidateLoadedManifest(
            K3WCacheManifest manifest,
            K3WCacheKey expectedKey,
            byte[] payload,
            out K3WKeyDiffMask mismatchMask)
        {
            return K3WddmBatchAndCacheOracleService.CacheValidateLoadedManifest(
                this, manifest, expectedKey, payload, payload != null ? payload.Length : 0, out mismatchMask);
        }
    }

    internal sealed class K3WMoeBouncePlan
    {
        internal ulong WaveBytes { get; set; }
        internal ulong RingBytesRaw { get; set; }
        internal ulong RingBytesAligned4k { get; set; }
        internal ulong RingMibCeil { get; set; }
        internal bool FitsPinBudget { get; set; }
        internal bool ExceedsSlabCap2g { get; set; }
    }

    internal sealed class K3WWddmGuardInput
    {
        internal bool IsWindows { get; set; }
        internal ulong VramMib { get; set; }
        internal ulong VmmReservedVaMib { get; set; }
        internal ulong HpcBudgetMib { get; set; }
        internal ulong InterceptMib { get; set; }
        internal ulong RamTotalMib { get; set; }
        internal ulong MissingExpertMib { get; set; }
        internal ulong WddmDesktopCapMib { get; set; }
        internal ulong RequestedPinMib { get; set; }
        internal ulong StagingSlabMib { get; set; }
        internal ulong MaxActiveExpertsPerLayer { get; set; }
        internal ulong MaxExpertBytes { get; set; }
        internal ulong GpuSpinCapNs { get; set; }
        internal uint BatchLimit { get; set; }
        internal bool IsVmmExpandable { get; set; }
        internal bool UsedForIpcAllreduce { get; set; }
        internal bool IsL0V2UrOrReadonlyFs { get; set; }
        internal bool SyclCachePersistent { get; set; }
        internal bool NeoCachePersistent { get; set; }
        internal bool HasNeoCacheDir { get; set; }
        internal bool AspmAc0x2Detected { get; set; }
        internal bool DxgiAvailable { get; set; }
        internal ulong DxgiUsageMib { get; set; }
        internal ulong DxgiBudgetMib { get; set; }
        internal bool PdhAvailable { get; set; }
        internal ulong PdhGpuCommittedMib { get; set; }
        internal bool PerfinfoAvailable { get; set; }
        internal ulong PerfinfoCommitTotalMib { get; set; }
        internal ulong PerfinfoCommitLimitMib { get; set; }
    }

    internal sealed class K3WWddmGuardReport
    {
        internal ulong PredictedCommitMib { get; set; }
        internal ulong PredictedPlusPfStepMib { get; set; }
        internal bool PfStepOverflow { get; set; }
        internal ulong HostPinReserveMib { get; set; }
        internal ulong HostPinRawMib { get; set; }
        internal ulong HostPinMaxBudgetMib { get; set; }
        internal ulong HostPinClampedBudgetMib { get; set; }
        internal bool HostPinCapped4g { get; set; }
        internal K3WMoeBouncePlan BounceRing { get; set; } = new K3WMoeBouncePlan();
        internal K3WWddmWarnings Warnings { get; set; }
    }

    internal sealed class K3WHostPinBudgetResult
    {
        internal K3WStatus Status { get; set; }
        internal ulong ReserveMib { get; set; }
        internal ulong RawMib { get; set; }
        internal ulong MaxBudgetMib { get; set; }
        internal ulong ClampedMib { get; set; }
        internal bool Capped4g { get; set; }
    }

    internal sealed class K3WPolicyEvaluationRequest
    {
        internal K3WWddmGuardInput GuardInput { get; set; }
        internal K3WBatcher Batcher { get; set; }
        internal bool RequireImmAppendGuard { get; set; }
        internal K3WCacheStateMachine CacheStateMachine { get; set; }
        internal K3WCacheManifest CacheManifest { get; set; }
        internal K3WCacheKey ExpectedCacheKey { get; set; }
        internal byte[] CachePayload { get; set; }
        internal bool FailClosedOnWarnings { get; set; }
    }

    internal sealed class K3WPolicyEvaluationResult
    {
        internal bool Accepted { get; set; }
        internal K3WStatus Status { get; set; }
        internal K3WWddmGuardReport GuardReport { get; set; }
        internal bool BatcherChecked { get; set; }
        internal bool BatcherIsDrained { get; set; }
        internal K3WStatus ImmAppendStatus { get; set; }
        internal bool CacheChecked { get; set; }
        internal K3WStatus CacheStatus { get; set; }
        internal K3WKeyDiffMask CacheMismatchMask { get; set; }
        internal K3WCacheState CacheState { get; set; }
        internal string[] RejectionReasons { get; set; } = Array.Empty<string>();
        internal string Summary { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["accepted"] = Accepted,
                ["status"] = K3WddmBatchAndCacheOracleService.StatusStr(Status),
                ["warnings"] = GuardReport != null ? (uint)GuardReport.Warnings : 0u,
                ["predicted_commit_mib"] = GuardReport != null ? GuardReport.PredictedCommitMib : 0UL,
                ["host_pin_max_budget_mib"] = GuardReport != null ? GuardReport.HostPinMaxBudgetMib : 0UL,
                ["batcher_checked"] = BatcherChecked,
                ["batcher_is_drained"] = BatcherIsDrained,
                ["imm_append_status"] = BatcherChecked ? K3WddmBatchAndCacheOracleService.StatusStr(ImmAppendStatus) : null,
                ["cache_checked"] = CacheChecked,
                ["cache_status"] = CacheChecked ? K3WddmBatchAndCacheOracleService.StatusStr(CacheStatus) : null,
                ["cache_mismatch_mask"] = (uint)CacheMismatchMask,
                ["cache_state"] = CacheChecked ? K3WddmBatchAndCacheOracleService.CacheStateStr(CacheState) : null,
                ["rejection_reasons"] = RejectionReasons ?? Array.Empty<string>(),
                ["summary"] = Summary ?? ""
            };
        }
    }

    internal sealed class K3WAtomicFileCommitResult
    {
        internal bool Succeeded { get; set; }
        internal K3WStatus Status { get; set; }
        internal K3WCacheState State { get; set; }
        internal string TargetPath { get; set; } = "";
        internal string TempPath { get; set; } = "";
        internal string QuarantinePath { get; set; }
        internal bool RolledBackToPrevious { get; set; }
        internal K3WCacheManifest CommittedManifest { get; set; }
        internal string ErrorMessage { get; set; }
    }

    internal sealed class K3WddmBatchAndCacheOracleService
    {
        // =====================================================================
        // Pure math, Fibonacci dispatch hash & Castagnoli CRC-32C
        // =====================================================================

        internal static K3WStatus MulPermilleCeilU64(ulong value, uint permille, out ulong outCeil)
        {
            outCeil = 0UL;
            ulong whole = permille / 1000u;
            ulong frac = permille % 1000u;

            if (whole != 0UL && value > ulong.MaxValue / whole)
                return K3WStatus.ErrOverflow;
            ulong wholePart = value * whole;

            ulong q = value / 1000UL;
            ulong r = value % 1000UL;

            if (frac != 0UL && q > ulong.MaxValue / frac)
                return K3WStatus.ErrOverflow;
            ulong qPart = q * frac;

            // r <= 999 and frac <= 999 => r * frac + 999 <= 999000 (cannot overflow).
            ulong rPart = (r * frac + 999UL) / 1000UL;

            if (wholePart > ulong.MaxValue - qPart)
                return K3WStatus.ErrOverflow;
            ulong acc = wholePart + qPart;

            if (acc > ulong.MaxValue - rPart)
                return K3WStatus.ErrOverflow;
            outCeil = acc + rPart;
            return K3WStatus.Ok;
        }

        internal static uint Crc32cUpdate(uint crcState, byte[] data, int offset = 0, int len = -1)
        {
            if (data == null)
                return crcState;
            int actualLen = len < 0 ? (data.Length - offset) : len;
            if (actualLen <= 0 || offset < 0 || offset + actualLen > data.Length)
                return crcState;

            uint crc = crcState;
            int end = offset + actualLen;
            for (int i = offset; i < end; i++) {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++) {
                    uint mask = (crc & 1u) != 0u ? 0xFFFFFFFFu : 0u;
                    crc = (crc >> 1) ^ (K3WddmConstants.Crc32cPolyReflected & mask);
                }
            }
            return crc;
        }

        internal static uint Crc32cFinalize(uint crcState)
        {
            return ~crcState;
        }

        internal static uint Crc32c(byte[] data, int offset = 0, int len = -1)
        {
            return Crc32cFinalize(Crc32cUpdate(K3WddmConstants.Crc32cInit, data, offset, len));
        }

        internal static uint Crc32cAscii(string text)
        {
            if (string.IsNullOrEmpty(text))
                return 0u;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return Crc32c(bytes, 0, bytes.Length);
        }

        internal static uint DispatchCacheSet(ulong key)
        {
            return (uint)(((key * 11400714819323198485UL) >> 58) & 63UL);
        }

        // =====================================================================
        // Subsystem A: Regular cmdlist batcher & 8-slot zeFence ring
        // =====================================================================

        internal static void BatcherResetStats(K3WBatcher b)
        {
            if (b == null) return;
            if (b.Stats == null) b.Stats = new K3WBatcherStats();
            b.Stats.TotalSubmits = 0UL;
            b.Stats.TotalCmds = 0UL;
            b.Stats.EarlyFlushes = 0UL;
            b.Stats.MaxInFlight = 0UL;
            b.Stats.PollSpins = 0UL;
            b.Stats.PollYields = 0UL;
            b.Stats.PollBlockingWaits = 0UL;
            b.Stats.SlotsReclaimed = 0UL;
            b.Stats.ImmAppendsAllowed = 0UL;
            b.Stats.DrainBeforeImmViolations = 0UL;
            b.Stats.DrainCompletions = 0UL;
            b.Stats.DevEventHostRejects = 0UL;
            b.Stats.HotHostResetRejects = 0UL;
            b.Stats.FaultCount = 0UL;
        }

        internal static K3WStatus BatcherInit(K3WBatcher b, K3WBatcherConfig cfg)
        {
            if (b == null || cfg == null)
                return K3WStatus.ErrNullArg;
            if (cfg.Mode != K3WCmdlistMode.InOrder && cfg.Mode != K3WCmdlistMode.Unordered)
                return K3WStatus.ErrInvalidConfig;
            if (cfg.SubmitPath != K3WSubmitPath.ExecuteCmdlists && cfg.SubmitPath != K3WSubmitPath.ImmAppendExp)
                return K3WStatus.ErrInvalidConfig;
            if (cfg.DevEventSlotCount > K3WddmConstants.MaxDeviceEventSlots)
                return K3WStatus.ErrInvalidConfig;

            K3WBatcherConfig eff = cfg.Clone();
            if (eff.BatchLimit == 0u) {
                eff.BatchLimit = K3WddmConstants.DefaultBatchLimit;
            } else if (eff.ClampBatchLimit) {
                if (eff.BatchLimit < K3WddmConstants.MinBatchLimit)
                    eff.BatchLimit = K3WddmConstants.MinBatchLimit;
                else if (eff.BatchLimit > K3WddmConstants.MaxBatchLimit)
                    eff.BatchLimit = K3WddmConstants.MaxBatchLimit;
            } else {
                if (eff.BatchLimit < K3WddmConstants.MinBatchLimit || eff.BatchLimit > K3WddmConstants.MaxBatchLimit)
                    return K3WStatus.ErrInvalidConfig;
            }

            if (eff.FenceTimeoutNs == 0UL)
                eff.FenceTimeoutNs = K3WddmConstants.DefaultFenceTimeoutNs;
            if (eff.PpMarkIntervalNs == 0UL)
                eff.PpMarkIntervalNs = K3WddmConstants.PpMarkIntervalNs;

            K3WStatus st = CheckWddmGpuSpinCapNs(eff.IsWindows, eff.GpuSpinCapNs);
            if (st != K3WStatus.Ok)
                return st;

            b.Config = eff;
            b.Slots = new K3WBatchSlot[K3WddmConstants.RingSize];
            for (uint i = 0u; i < K3WddmConstants.RingSize; i++) {
                b.Slots[i] = new K3WBatchSlot {
                    SlotIndex = i,
                    State = K3WSlotState.Idle,
                    CmdCount = 0u,
                    SubmitSeq = 0UL,
                    SubmittedNs = 0UL,
                    FenceSignaled = false,
                    EarlyFlushed = false,
                    DevEventMask = 0UL
                };
            }
            b.DevEvents = new K3WDevEventSlot[K3WddmConstants.MaxDeviceEventSlots];
            for (uint i = 0u; i < K3WddmConstants.MaxDeviceEventSlots; i++) {
                b.DevEvents[i] = new K3WDevEventSlot {
                    State = K3WDevEvState.Unallocated,
                    IsHostVisible = false,
                    CounterBasedNonImm = false,
                    LastSubmitSeq = 0UL,
                    PendingRingMask = 0,
                    GpuResets = 0UL,
                    Signals = 0UL,
                    Waits = 0UL,
                    HostResetRejections = 0UL
                };
            }
            BatcherResetStats(b);
            b.Head = 0UL;
            b.Tail = 0UL;
            b.InFlight = 0UL;
            b.NextSubmitSeq = 1UL;
            b.LastMarkNs = 0UL;
            b.HasRecordingSlot = false;
            b.DrainState = K3WDrainState.Clean;
            b.Faulted = false;
            b.FaultReason = K3WStatus.Ok;
            b.Initialized = true;
            return K3WStatus.Ok;
        }

        static K3WStatus BatcherLatchFault(K3WBatcher b, K3WStatus reason)
        {
            b.Faulted = true;
            b.FaultReason = reason;
            if (b.Stats.FaultCount < ulong.MaxValue)
                b.Stats.FaultCount++;
            return reason;
        }

        static void BatcherUpdateDrainState(K3WBatcher b)
        {
            if (b.InFlight == 0UL && !b.HasRecordingSlot)
                b.DrainState = K3WDrainState.Clean;
            else if (b.DrainState == K3WDrainState.Clean)
                b.DrainState = K3WDrainState.Required;
        }

        static void BatcherReleaseSlotEvents(K3WBatcher b, K3WBatchSlot slot)
        {
            ulong mask = slot.DevEventMask;
            byte slotBit = (byte)(1u << (int)slot.SlotIndex);
            for (uint i = 0u; i < b.Config.DevEventSlotCount; i++) {
                if ((mask & (1UL << (int)i)) != 0UL) {
                    K3WDevEventSlot ev = b.DevEvents[i];
                    ev.PendingRingMask = (byte)(ev.PendingRingMask & (byte)(~slotBit));
                    if (ev.PendingRingMask == 0) {
                        if (ev.State == K3WDevEvState.SignalPending)
                            ev.State = K3WDevEvState.Signaled;
                        else if (ev.State == K3WDevEvState.WaitPending)
                            ev.State = K3WDevEvState.Reset;
                    }
                }
            }
            slot.DevEventMask = 0UL;
        }

        static void BatcherResetSlotIdle(K3WBatcher b, K3WBatchSlot slot)
        {
            BatcherReleaseSlotEvents(b, slot);
            slot.State = K3WSlotState.Idle;
            slot.CmdCount = 0u;
            slot.SubmitSeq = 0UL;
            slot.SubmittedNs = 0UL;
            slot.FenceSignaled = false;
            slot.EarlyFlushed = false;
            if (b.InFlight > 0UL)
                b.InFlight--;
            b.Tail++;
            if (b.Stats.SlotsReclaimed < ulong.MaxValue)
                b.Stats.SlotsReclaimed++;
            BatcherUpdateDrainState(b);
        }

        static bool CmdUsesDevEvent(K3WCmdKind kind)
        {
            return kind == K3WCmdKind.EventResetGpu ||
                   kind == K3WCmdKind.EventSignalDev ||
                   kind == K3WCmdKind.EventWaitDev;
        }

        internal static K3WStatus BatcherRegisterDevEvent(
            K3WBatcher b,
            uint evIdx,
            bool isHostVisible,
            bool counterBasedNonImm)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;
            if (evIdx >= b.Config.DevEventSlotCount) return K3WStatus.ErrInvalidSlot;
            if (isHostVisible) {
                if (b.Stats.DevEventHostRejects < ulong.MaxValue)
                    b.Stats.DevEventHostRejects++;
                return K3WStatus.ErrHostEventInDevPool;
            }
            K3WDevEventSlot ev = b.DevEvents[evIdx];
            if (ev.PendingRingMask != 0)
                return K3WStatus.ErrEventBusy;
            ev.State = K3WDevEvState.Reset;
            ev.IsHostVisible = false;
            ev.CounterBasedNonImm = counterBasedNonImm;
            ev.LastSubmitSeq = 0UL;
            ev.PendingRingMask = 0;
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherRejectHostResetDevEvent(K3WBatcher b, uint evIdx)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (evIdx >= b.Config.DevEventSlotCount) return K3WStatus.ErrInvalidSlot;
            if (b.DevEvents[evIdx].HostResetRejections < ulong.MaxValue)
                b.DevEvents[evIdx].HostResetRejections++;
            if (b.Stats.HotHostResetRejects < ulong.MaxValue)
                b.Stats.HotHostResetRejects++;
            return K3WStatus.ErrHotHostResetForbidden;
        }

        internal static K3WStatus BatcherReclaimOldest(K3WBatcher b, K3WPollSlotCallback pollFn)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;
            if (b.InFlight == 0UL) return K3WStatus.ErrInvalidState;

            K3WBatchSlot slot = b.Slots[b.Tail % K3WddmConstants.RingSize];
            if (slot.State != K3WSlotState.Submitted)
                return BatcherLatchFault(b, K3WStatus.ErrInvalidState);

            if (pollFn == null) {
                if (!slot.FenceSignaled)
                    return K3WStatus.ErrRingFull;
                BatcherResetSlotIdle(b, slot);
                return K3WStatus.Ok;
            }

            // Phase 1: short spin (caller inserts pause every PollPauseStride polls).
            for (uint it = 0u; it < K3WddmConstants.PollSpinIters; it++) {
                if (b.Stats.PollSpins < ulong.MaxValue)
                    b.Stats.PollSpins++;
                K3WPollResult pr = pollFn(slot.SlotIndex, slot.SubmitSeq, false, 0UL);
                if (pr == K3WPollResult.Ready) {
                    BatcherResetSlotIdle(b, slot);
                    return K3WStatus.Ok;
                }
                if (pr == K3WPollResult.Timeout)
                    return BatcherLatchFault(b, K3WStatus.ErrTimeout);
                if (pr == K3WPollResult.DeviceLost)
                    return BatcherLatchFault(b, K3WStatus.ErrDeviceLost);
                if (pr != K3WPollResult.NotReady)
                    return BatcherLatchFault(b, K3WStatus.ErrDeviceLost);
            }

            // Phase 2: cooperative yield (strictly 1 query per yield).
            for (uint it = 0u; it < K3WddmConstants.PollYieldIters; it++) {
                if (b.Stats.PollYields < ulong.MaxValue)
                    b.Stats.PollYields++;
                K3WPollResult pr = pollFn(slot.SlotIndex, slot.SubmitSeq, false, 0UL);
                if (pr == K3WPollResult.Ready) {
                    BatcherResetSlotIdle(b, slot);
                    return K3WStatus.Ok;
                }
                if (pr == K3WPollResult.Timeout)
                    return BatcherLatchFault(b, K3WStatus.ErrTimeout);
                if (pr == K3WPollResult.DeviceLost)
                    return BatcherLatchFault(b, K3WStatus.ErrDeviceLost);
                if (pr != K3WPollResult.NotReady)
                    return BatcherLatchFault(b, K3WStatus.ErrDeviceLost);
            }

            // Phase 3: bounded OS wait (never infinite hang).
            if (b.Stats.PollBlockingWaits < ulong.MaxValue)
                b.Stats.PollBlockingWaits++;
            K3WPollResult blockPr = pollFn(slot.SlotIndex, slot.SubmitSeq, true, b.Config.FenceTimeoutNs);
            if (blockPr == K3WPollResult.Ready) {
                BatcherResetSlotIdle(b, slot);
                return K3WStatus.Ok;
            }
            if (blockPr == K3WPollResult.Timeout || blockPr == K3WPollResult.NotReady)
                return BatcherLatchFault(b, K3WStatus.ErrTimeout);
            return BatcherLatchFault(b, K3WStatus.ErrDeviceLost);
        }

        static K3WStatus BatcherAcquireRecordingSlot(K3WBatcher b, out K3WBatchSlot outSlot)
        {
            outSlot = null;
            K3WBatchSlot slot = b.Slots[b.Head % K3WddmConstants.RingSize];

            if (slot.State == K3WSlotState.Submitted) {
                if (b.InFlight != K3WddmConstants.RingSize ||
                    (b.Head % K3WddmConstants.RingSize) != (b.Tail % K3WddmConstants.RingSize)) {
                    return BatcherLatchFault(b, K3WStatus.ErrInvalidState);
                }
                if (!slot.FenceSignaled)
                    return K3WStatus.ErrRingFull;
                BatcherResetSlotIdle(b, slot);
            }

            if (slot.State == K3WSlotState.Idle) {
                slot.CmdCount = 0u;
                slot.SubmitSeq = 0UL;
                slot.SubmittedNs = 0UL;
                slot.FenceSignaled = false;
                slot.EarlyFlushed = false;
                slot.DevEventMask = 0UL;
                slot.State = K3WSlotState.Recording;
                b.HasRecordingSlot = true;
                b.DrainState = K3WDrainState.Required;
            }
            outSlot = slot;
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherFlush(K3WBatcher b, ulong nowNs, bool early)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;
            if (!b.HasRecordingSlot) return K3WStatus.Ok;

            K3WBatchSlot slot = b.Slots[b.Head % K3WddmConstants.RingSize];
            if (slot.State != K3WSlotState.Recording)
                return BatcherLatchFault(b, K3WStatus.ErrInvalidState);

            // Empty open recording slot closes cleanly without issuing a dummy submit.
            if (slot.CmdCount == 0u) {
                slot.State = K3WSlotState.Idle;
                slot.DevEventMask = 0UL;
                b.HasRecordingSlot = false;
                BatcherUpdateDrainState(b);
                return K3WStatus.Ok;
            }

            if (b.Head == ulong.MaxValue ||
                b.NextSubmitSeq == ulong.MaxValue ||
                b.Stats.TotalSubmits == ulong.MaxValue ||
                slot.CmdCount > ulong.MaxValue - b.Stats.TotalCmds) {
                return BatcherLatchFault(b, K3WStatus.ErrOverflow);
            }

            slot.SubmitSeq = b.NextSubmitSeq;
            slot.SubmittedNs = nowNs;
            slot.FenceSignaled = false;
            slot.EarlyFlushed = early;
            slot.State = K3WSlotState.Submitted;

            for (uint i = 0u; i < b.Config.DevEventSlotCount; i++) {
                if ((slot.DevEventMask & (1UL << (int)i)) != 0UL)
                    b.DevEvents[i].LastSubmitSeq = slot.SubmitSeq;
            }

            b.NextSubmitSeq++;
            b.Head++;
            b.InFlight++;
            b.HasRecordingSlot = false;
            b.Stats.TotalSubmits++;
            b.Stats.TotalCmds += slot.CmdCount;
            if (early && b.Stats.EarlyFlushes < ulong.MaxValue)
                b.Stats.EarlyFlushes++;
            if (b.InFlight > b.Stats.MaxInFlight)
                b.Stats.MaxInFlight = b.InFlight;
            b.DrainState = K3WDrainState.Required;
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherAppendCmd(
            K3WBatcher b,
            K3WCmdKind kind,
            uint devEvIdx,
            ulong nowNs,
            out uint outSlotIdx)
        {
            outSlotIdx = 0u;
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;
            if (kind < K3WCmdKind.Kernel || kind > K3WCmdKind.EventWaitDev)
                return K3WStatus.ErrInvalidConfig;

            if (CmdUsesDevEvent(kind)) {
                if (devEvIdx >= b.Config.DevEventSlotCount)
                    return K3WStatus.ErrInvalidSlot;
                if (b.DevEvents[devEvIdx].State == K3WDevEvState.Unallocated)
                    return K3WStatus.ErrInvalidState;
                if (b.DevEvents[devEvIdx].IsHostVisible) {
                    if (b.Stats.DevEventHostRejects < ulong.MaxValue)
                        b.Stats.DevEventHostRejects++;
                    return K3WStatus.ErrHostEventInDevPool;
                }
            }

            K3WBatchSlot slot;
            K3WStatus st = BatcherAcquireRecordingSlot(b, out slot);
            if (st != K3WStatus.Ok)
                return st;

            if (slot.CmdCount >= b.Config.BatchLimit) {
                st = BatcherFlush(b, nowNs, false);
                if (st != K3WStatus.Ok)
                    return st;
                st = BatcherAcquireRecordingSlot(b, out slot);
                if (st != K3WStatus.Ok)
                    return st;
            }

            byte slotBit = (byte)(1u << (int)slot.SlotIndex);
            if (CmdUsesDevEvent(kind)) {
                K3WDevEventSlot ev = b.DevEvents[devEvIdx];
                if (kind == K3WCmdKind.EventResetGpu) {
                    if (b.Config.Mode == K3WCmdlistMode.Unordered &&
                        (ev.PendingRingMask & (byte)(~slotBit)) != 0) {
                        return K3WStatus.ErrEventBusy;
                    }
                    ev.State = K3WDevEvState.Reset;
                    if (ev.GpuResets < ulong.MaxValue)
                        ev.GpuResets++;
                } else if (kind == K3WCmdKind.EventSignalDev) {
                    ev.State = K3WDevEvState.SignalPending;
                    if (ev.Signals < ulong.MaxValue)
                        ev.Signals++;
                } else {
                    ev.State = K3WDevEvState.WaitPending;
                    if (ev.Waits < ulong.MaxValue)
                        ev.Waits++;
                }
                ev.PendingRingMask = (byte)(ev.PendingRingMask | slotBit);
                slot.DevEventMask |= (1UL << (int)devEvIdx);
            }

            slot.CmdCount++;
            outSlotIdx = slot.SlotIndex;

            if (b.Config.PpMarksEnabled) {
                if (b.LastMarkNs == 0UL && nowNs > 0UL) {
                    b.LastMarkNs = nowNs;
                } else if (nowNs > b.LastMarkNs &&
                           (nowNs - b.LastMarkNs) >= b.Config.PpMarkIntervalNs) {
                    b.LastMarkNs = nowNs;
                    st = BatcherFlush(b, nowNs, true);
                    if (st != K3WStatus.Ok)
                        return st;
                }
            }
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherAppendDevEventReset(
            K3WBatcher b,
            uint devEvIdx,
            ulong nowNs,
            out uint outSlotIdx)
        {
            return BatcherAppendCmd(b, K3WCmdKind.EventResetGpu, devEvIdx, nowNs, out outSlotIdx);
        }

        internal static K3WStatus BatcherSignalSlot(K3WBatcher b, uint slotIdx)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (slotIdx >= K3WddmConstants.RingSize) return K3WStatus.ErrInvalidSlot;
            if (b.Slots[slotIdx].State != K3WSlotState.Submitted)
                return K3WStatus.ErrInvalidState;
            b.Slots[slotIdx].FenceSignaled = true;
            return K3WStatus.Ok;
        }

        internal static bool BatcherIsDrained(K3WBatcher b)
        {
            if (b == null || !b.Initialized || b.Faulted)
                return false;
            return !b.HasRecordingSlot && b.InFlight == 0UL && b.DrainState == K3WDrainState.Clean;
        }

        internal static K3WStatus BatcherTryImmAppend(K3WBatcher b)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;
            if (b.HasRecordingSlot || b.InFlight != 0UL) {
                b.DrainState = K3WDrainState.Required;
                if (b.Stats.DrainBeforeImmViolations < ulong.MaxValue)
                    b.Stats.DrainBeforeImmViolations++;
                return K3WStatus.ErrDrainRequired;
            }
            b.DrainState = K3WDrainState.Clean;
            if (b.Stats.ImmAppendsAllowed < ulong.MaxValue)
                b.Stats.ImmAppendsAllowed++;
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherDrainBeforeImmAppend(
            K3WBatcher b,
            ulong nowNs,
            K3WPollSlotCallback pollFn = null)
        {
            if (b == null) return K3WStatus.ErrNullArg;
            if (!b.Initialized) return K3WStatus.ErrInvalidState;
            if (b.Faulted) return K3WStatus.ErrFaulted;

            bool didWork = b.HasRecordingSlot || b.InFlight != 0UL;
            if (!didWork) {
                b.DrainState = K3WDrainState.Clean;
                return K3WStatus.Ok;
            }

            b.DrainState = K3WDrainState.InProgress;
            if (b.HasRecordingSlot) {
                K3WStatus st = BatcherFlush(b, nowNs, false);
                if (st != K3WStatus.Ok) {
                    if (!b.Faulted)
                        b.DrainState = K3WDrainState.Required;
                    return st;
                }
            }

            while (b.InFlight > 0UL) {
                K3WStatus st = BatcherReclaimOldest(b, pollFn);
                if (st != K3WStatus.Ok) {
                    if (!b.Faulted)
                        b.DrainState = K3WDrainState.Required;
                    return st;
                }
            }

            b.DrainState = K3WDrainState.Clean;
            if (b.Stats.DrainCompletions < ulong.MaxValue)
                b.Stats.DrainCompletions++;
            return K3WStatus.Ok;
        }

        internal static K3WStatus BatcherSyncAll(
            K3WBatcher b,
            ulong nowNs,
            K3WPollSlotCallback pollFn = null)
        {
            return BatcherDrainBeforeImmAppend(b, nowNs, pollFn);
        }

        internal static ulong BatcherCmdsPerSubmitPermille(K3WBatcher b)
        {
            if (b == null || b.Stats == null || b.Stats.TotalSubmits == 0UL)
                return 0UL;
            ulong q = b.Stats.TotalCmds / b.Stats.TotalSubmits;
            ulong r = b.Stats.TotalCmds % b.Stats.TotalSubmits;
            if (q > ulong.MaxValue / 1000UL)
                return ulong.MaxValue;
            if (r > ulong.MaxValue / 1000UL)
                return q * 1000UL + (r / (b.Stats.TotalSubmits / 1000UL + 1UL));
            return q * 1000UL + (r * 1000UL) / b.Stats.TotalSubmits;
        }

        internal static bool BatcherMeetsStressGate(K3WBatcher b)
        {
            if (b == null || !b.Initialized || b.Faulted || b.Stats == null)
                return false;
            // Issue #936: in-flight or open-recording batches cannot pass the stress gate before zero-fault drain.
            if (!BatcherIsDrained(b))
                return false;
            if (b.Stats.TotalCmds < K3WddmConstants.StressMinTotalCmds)
                return false;
            if (b.Stats.MaxInFlight > K3WddmConstants.RingSize)
                return false;
            if (b.Stats.FaultCount != 0UL)
                return false;
            return BatcherCmdsPerSubmitPermille(b) >= ((ulong)K3WddmConstants.StressMinCmdsPerSubmit * 1000UL);
        }

        // =====================================================================
        // Subsystem B: Atomic zeModuleGetNativeBinary cache & 309 B CRC-32C SM
        // =====================================================================

        static bool TryExtractBoundedFieldBytes(string text, byte[] rawOverride, int cap, out byte[] trimmed)
        {
            trimmed = null;
            if (rawOverride != null) {
                if (rawOverride.Length == 0)
                    return false;
                int limit = Math.Min(rawOverride.Length, cap);
                int nulIdx = -1;
                for (int i = 0; i < limit; i++) {
                    if (rawOverride[i] == 0) {
                        nulIdx = i;
                        break;
                    }
                }
                if (nulIdx < 0)
                    return false; // missing NUL terminator inside fixed C buffer
                trimmed = new byte[nulIdx];
                Buffer.BlockCopy(rawOverride, 0, trimmed, 0, nulIdx);
                return true;
            }

            if (text == null)
                return false;
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            if (utf8.Length >= cap)
                return false; // cannot fit NUL terminator inside fixed buffer
            for (int i = 0; i < utf8.Length; i++) {
                if (utf8[i] == 0) {
                    // C string terminates at first NUL byte.
                    var cut = new byte[i];
                    Buffer.BlockCopy(utf8, 0, cut, 0, i);
                    trimmed = cut;
                    return true;
                }
            }
            trimmed = utf8;
            return true;
        }

        static bool ValidateIdBytes(byte[] bytes, bool allowEmpty)
        {
            if (bytes == null)
                return false;
            if (!allowEmpty && bytes.Length == 0)
                return false;
            for (int i = 0; i < bytes.Length; i++) {
                byte c = bytes[i];
                if (c < 0x20 || c == 0x7F || c == (byte)'/' || c == (byte)'\\')
                    return false;
                if (i + 1 < bytes.Length && c == (byte)'.' && bytes[i + 1] == (byte)'.')
                    return false;
            }
            return true;
        }

        static bool ValidateFlagsBytes(byte[] bytes)
        {
            if (bytes == null)
                return false;
            for (int i = 0; i < bytes.Length; i++) {
                byte c = bytes[i];
                if (c < 0x20 || c == 0x7F)
                    return false;
            }
            return true;
        }

        static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++) {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        static bool Sha256Equal(byte[] a, byte[] b)
        {
            if (a == null || b == null)
                return false;
            if (a.Length != K3WddmConstants.CacheSha256Bytes || b.Length != K3WddmConstants.CacheSha256Bytes)
                return false;
            for (int i = 0; i < K3WddmConstants.CacheSha256Bytes; i++) {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        static void PutLe32(byte[] dst, int pos, uint v)
        {
            dst[pos] = (byte)(v & 0xFFu);
            dst[pos + 1] = (byte)((v >> 8) & 0xFFu);
            dst[pos + 2] = (byte)((v >> 16) & 0xFFu);
            dst[pos + 3] = (byte)((v >> 24) & 0xFFu);
        }

        static void PutLe64(byte[] dst, int pos, ulong v)
        {
            PutLe32(dst, pos, (uint)(v & 0xFFFFFFFFUL));
            PutLe32(dst, pos + 4, (uint)((v >> 32) & 0xFFFFFFFFUL));
        }

        static uint GetLe32(byte[] src, int pos)
        {
            return (uint)src[pos]
                | ((uint)src[pos + 1] << 8)
                | ((uint)src[pos + 2] << 16)
                | ((uint)src[pos + 3] << 24);
        }

        static ulong GetLe64(byte[] src, int pos)
        {
            return (ulong)GetLe32(src, pos) | ((ulong)GetLe32(src, pos + 4) << 32);
        }

        static void AppendCanonBytes(byte[] buf, ref int pos, byte[] field, int cap)
        {
            int copyLen = field != null ? Math.Min(field.Length, cap) : 0;
            if (copyLen > 0)
                Buffer.BlockCopy(field, 0, buf, pos, copyLen);
            pos += cap;
        }

        static string ReadFixedNullTerminatedString(byte[] buf, ref int pos, int cap, out bool hasTerminator)
        {
            int nulIdx = -1;
            for (int i = 0; i < cap; i++) {
                if (buf[pos + i] == 0) {
                    nulIdx = i;
                    break;
                }
            }
            if (nulIdx < 0) {
                hasTerminator = false;
                pos += cap;
                return "";
            }
            hasTerminator = true;
            string s = nulIdx == 0 ? "" : Encoding.UTF8.GetString(buf, pos, nulIdx);
            pos += cap;
            return s;
        }

        internal static void CacheSmInit(K3WCacheStateMachine sm)
        {
            if (sm == null) return;
            sm.State = K3WCacheState.Empty;
            sm.Initialized = true;
            sm.HasCommittedReady = false;
            sm.CommittedManifest = new K3WCacheManifest();
            sm.StagingManifest = new K3WCacheManifest();
            sm.ExpectedPayloadBytes = 0UL;
            sm.StagedBytes = 0UL;
            sm.RunningCrc32c = K3WddmConstants.Crc32cInit;
            sm.LastGeneration = 0UL;
            sm.TmpFilePresent = false;
            sm.TmpFileQuarantined = false;
            sm.RenameCommitted = false;
            sm.ReadyCommits = 0UL;
            sm.QuarantinedCount = 0UL;
            sm.RejectedLoads = 0UL;
            sm.InvalidTransitions = 0UL;
            sm.LastMismatchMask = K3WKeyDiffMask.None;
            sm.LastError = K3WStatus.Ok;
        }

        internal static K3WStatus CacheValidateKey(K3WCacheKey key)
        {
            if (key == null)
                return K3WStatus.ErrNullArg;
            if (key.SchemaVersion != K3WddmConstants.CacheSchemaVersion)
                return K3WStatus.ErrInvalidKey;
            if (key.DeviceId == 0u)
                return K3WStatus.ErrInvalidKey;
            if (key.KernelSha256 == null || key.KernelSha256.Length != K3WddmConstants.CacheSha256Bytes)
                return K3WStatus.ErrInvalidKey;

            byte[] drv, neo, flags, aot;
            if (!TryExtractBoundedFieldBytes(key.DriverVersion, key.RawDriverVersionBytes, K3WddmConstants.CacheDriverVerMax, out drv) ||
                !ValidateIdBytes(drv, false))
                return K3WStatus.ErrInvalidKey;
            if (!TryExtractBoundedFieldBytes(key.NeoVersion, key.RawNeoVersionBytes, K3WddmConstants.CacheNeoVerMax, out neo) ||
                !ValidateIdBytes(neo, false))
                return K3WStatus.ErrInvalidKey;
            if (!TryExtractBoundedFieldBytes(key.BuildFlags, key.RawBuildFlagsBytes, K3WddmConstants.CacheBuildFlagsMax, out flags) ||
                !ValidateFlagsBytes(flags))
                return K3WStatus.ErrInvalidKey;
            if (!TryExtractBoundedFieldBytes(key.AotTarget, key.RawAotTargetBytes, K3WddmConstants.CacheAotTargetMax, out aot) ||
                !ValidateIdBytes(aot, false))
                return K3WStatus.ErrInvalidKey;

            return K3WStatus.Ok;
        }

        internal static K3WKeyDiffMask CacheCompareKeys(K3WCacheKey a, K3WCacheKey b)
        {
            if (a == null || b == null)
                return K3WKeyDiffMask.NullArg;

            K3WKeyDiffMask diff = K3WKeyDiffMask.None;
            if (a.SchemaVersion != b.SchemaVersion) diff |= K3WKeyDiffMask.Schema;
            if (a.DeviceVendorId != b.DeviceVendorId) diff |= K3WKeyDiffMask.VendorId;
            if (a.DeviceId != b.DeviceId) diff |= K3WKeyDiffMask.DeviceId;
            if (a.DeviceStepping != b.DeviceStepping) diff |= K3WKeyDiffMask.Stepping;

            byte[] ad, bd, an, bn, af, bf, aa, ba;
            if (!TryExtractBoundedFieldBytes(a.DriverVersion, a.RawDriverVersionBytes, K3WddmConstants.CacheDriverVerMax, out ad) ||
                !TryExtractBoundedFieldBytes(b.DriverVersion, b.RawDriverVersionBytes, K3WddmConstants.CacheDriverVerMax, out bd) ||
                !BytesEqual(ad, bd))
                diff |= K3WKeyDiffMask.DriverVer;

            if (!TryExtractBoundedFieldBytes(a.NeoVersion, a.RawNeoVersionBytes, K3WddmConstants.CacheNeoVerMax, out an) ||
                !TryExtractBoundedFieldBytes(b.NeoVersion, b.RawNeoVersionBytes, K3WddmConstants.CacheNeoVerMax, out bn) ||
                !BytesEqual(an, bn))
                diff |= K3WKeyDiffMask.NeoVer;

            if (a.IgcBuildHash != b.IgcBuildHash) diff |= K3WKeyDiffMask.IgcHash;
            if (!Sha256Equal(a.KernelSha256, b.KernelSha256)) diff |= K3WKeyDiffMask.KernelSha256;

            if (!TryExtractBoundedFieldBytes(a.BuildFlags, a.RawBuildFlagsBytes, K3WddmConstants.CacheBuildFlagsMax, out af) ||
                !TryExtractBoundedFieldBytes(b.BuildFlags, b.RawBuildFlagsBytes, K3WddmConstants.CacheBuildFlagsMax, out bf) ||
                !BytesEqual(af, bf))
                diff |= K3WKeyDiffMask.BuildFlags;

            if (!TryExtractBoundedFieldBytes(a.AotTarget, a.RawAotTargetBytes, K3WddmConstants.CacheAotTargetMax, out aa) ||
                !TryExtractBoundedFieldBytes(b.AotTarget, b.RawAotTargetBytes, K3WddmConstants.CacheAotTargetMax, out ba) ||
                !BytesEqual(aa, ba))
                diff |= K3WKeyDiffMask.AotTarget;

            return diff;
        }

        internal static K3WStatus SerializeManifestCanon309(K3WCacheManifest m, out byte[] buf)
        {
            buf = null;
            if (m == null || m.Key == null)
                return K3WStatus.ErrNullArg;

            byte[] drv, neo, flags, aot;
            if (!TryExtractBoundedFieldBytes(m.Key.DriverVersion, m.Key.RawDriverVersionBytes, K3WddmConstants.CacheDriverVerMax, out drv) ||
                !TryExtractBoundedFieldBytes(m.Key.NeoVersion, m.Key.RawNeoVersionBytes, K3WddmConstants.CacheNeoVerMax, out neo) ||
                !TryExtractBoundedFieldBytes(m.Key.BuildFlags, m.Key.RawBuildFlagsBytes, K3WddmConstants.CacheBuildFlagsMax, out flags) ||
                !TryExtractBoundedFieldBytes(m.Key.AotTarget, m.Key.RawAotTargetBytes, K3WddmConstants.CacheAotTargetMax, out aot)) {
                return K3WStatus.ErrInvalidKey;
            }

            if (m.Key.KernelSha256 == null || m.Key.KernelSha256.Length != K3WddmConstants.CacheSha256Bytes)
                return K3WStatus.ErrInvalidKey;

            buf = new byte[K3WddmConstants.CacheManifestCanonBytes];
            int pos = 0;

            PutLe32(buf, pos, m.Magic); pos += 4;
            PutLe32(buf, pos, m.SchemaVersion); pos += 4;
            PutLe32(buf, pos, m.Key.SchemaVersion); pos += 4;
            PutLe32(buf, pos, m.Key.DeviceVendorId); pos += 4;
            PutLe32(buf, pos, m.Key.DeviceId); pos += 4;
            PutLe32(buf, pos, m.Key.DeviceStepping); pos += 4;
            AppendCanonBytes(buf, ref pos, drv, K3WddmConstants.CacheDriverVerMax);
            AppendCanonBytes(buf, ref pos, neo, K3WddmConstants.CacheNeoVerMax);
            PutLe64(buf, pos, m.Key.IgcBuildHash); pos += 8;
            Buffer.BlockCopy(m.Key.KernelSha256, 0, buf, pos, K3WddmConstants.CacheSha256Bytes);
            pos += K3WddmConstants.CacheSha256Bytes;
            AppendCanonBytes(buf, ref pos, flags, K3WddmConstants.CacheBuildFlagsMax);
            AppendCanonBytes(buf, ref pos, aot, K3WddmConstants.CacheAotTargetMax);
            PutLe64(buf, pos, m.Generation); pos += 8;
            PutLe64(buf, pos, m.PayloadBytes); pos += 8;
            PutLe32(buf, pos, m.PayloadCrc32c); pos += 4;
            buf[pos] = m.FsyncVerified ? (byte)1 : (byte)0; pos += 1;

            if (pos != K3WddmConstants.CacheManifestCanonBytes) {
                buf = null;
                return K3WStatus.ErrInvalidState;
            }
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheComputeManifestCrc32c(K3WCacheManifest m, out uint outCrc)
        {
            outCrc = 0u;
            if (m == null)
                return K3WStatus.ErrNullArg;
            byte[] buf;
            K3WStatus st = SerializeManifestCanon309(m, out buf);
            if (st != K3WStatus.Ok)
                return st;
            outCrc = Crc32c(buf, 0, buf.Length);
            return K3WStatus.Ok;
        }

        internal static K3WStatus SerializeManifestRecord313(K3WCacheManifest m, out byte[] record)
        {
            record = null;
            byte[] canon;
            K3WStatus st = SerializeManifestCanon309(m, out canon);
            if (st != K3WStatus.Ok)
                return st;
            uint crc = Crc32c(canon, 0, canon.Length);
            record = new byte[K3WddmConstants.CacheManifestRecordBytes];
            Buffer.BlockCopy(canon, 0, record, 0, K3WddmConstants.CacheManifestCanonBytes);
            PutLe32(record, K3WddmConstants.CacheManifestCanonBytes, crc);
            return K3WStatus.Ok;
        }

        internal static K3WStatus DeserializeManifestCanon309(byte[] canon, out K3WCacheManifest manifest)
        {
            manifest = null;
            if (canon == null)
                return K3WStatus.ErrNullArg;
            if (canon.Length != K3WddmConstants.CacheManifestCanonBytes)
                return K3WStatus.ErrCacheCorruptManifest;

            int pos = 0;
            uint magic = GetLe32(canon, pos); pos += 4;
            uint schema = GetLe32(canon, pos); pos += 4;
            uint keySchema = GetLe32(canon, pos); pos += 4;
            uint vendorId = GetLe32(canon, pos); pos += 4;
            uint deviceId = GetLe32(canon, pos); pos += 4;
            uint stepping = GetLe32(canon, pos); pos += 4;

            bool drvOk, neoOk, flagsOk, aotOk;
            string drv = ReadFixedNullTerminatedString(canon, ref pos, K3WddmConstants.CacheDriverVerMax, out drvOk);
            string neo = ReadFixedNullTerminatedString(canon, ref pos, K3WddmConstants.CacheNeoVerMax, out neoOk);
            ulong igc = GetLe64(canon, pos); pos += 8;
            var sha = new byte[K3WddmConstants.CacheSha256Bytes];
            Buffer.BlockCopy(canon, pos, sha, 0, K3WddmConstants.CacheSha256Bytes);
            pos += K3WddmConstants.CacheSha256Bytes;
            string flags = ReadFixedNullTerminatedString(canon, ref pos, K3WddmConstants.CacheBuildFlagsMax, out flagsOk);
            string aot = ReadFixedNullTerminatedString(canon, ref pos, K3WddmConstants.CacheAotTargetMax, out aotOk);
            ulong gen = GetLe64(canon, pos); pos += 8;
            ulong payloadBytes = GetLe64(canon, pos); pos += 8;
            uint payloadCrc = GetLe32(canon, pos); pos += 4;
            byte fsyncByte = canon[pos]; pos += 1;

            if (!drvOk || !neoOk || !flagsOk || !aotOk || (fsyncByte != 0 && fsyncByte != 1))
                return K3WStatus.ErrCacheCorruptManifest;

            manifest = new K3WCacheManifest {
                Magic = magic,
                SchemaVersion = schema,
                Key = new K3WCacheKey {
                    SchemaVersion = keySchema,
                    DeviceVendorId = vendorId,
                    DeviceId = deviceId,
                    DeviceStepping = stepping,
                    DriverVersion = drv,
                    NeoVersion = neo,
                    IgcBuildHash = igc,
                    KernelSha256 = sha,
                    BuildFlags = flags,
                    AotTarget = aot
                },
                Generation = gen,
                PayloadBytes = payloadBytes,
                PayloadCrc32c = payloadCrc,
                FsyncVerified = fsyncByte == 1,
                ManifestCrc32c = Crc32c(canon, 0, canon.Length)
            };
            return K3WStatus.Ok;
        }

        internal static K3WStatus DeserializeManifestRecord313(byte[] record, out K3WCacheManifest manifest)
        {
            manifest = null;
            if (record == null)
                return K3WStatus.ErrNullArg;
            if (record.Length != K3WddmConstants.CacheManifestRecordBytes)
                return K3WStatus.ErrCacheCorruptManifest;

            var canon = new byte[K3WddmConstants.CacheManifestCanonBytes];
            Buffer.BlockCopy(record, 0, canon, 0, K3WddmConstants.CacheManifestCanonBytes);
            uint storedCrc = GetLe32(record, K3WddmConstants.CacheManifestCanonBytes);
            uint actualCrc = Crc32c(canon, 0, canon.Length);
            if (storedCrc != actualCrc)
                return K3WStatus.ErrCacheCorruptManifest;

            K3WStatus st = DeserializeManifestCanon309(canon, out manifest);
            if (st != K3WStatus.Ok)
                return st;
            manifest.ManifestCrc32c = storedCrc;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheQuarantinePublic(K3WCacheStateMachine sm, K3WStatus err)
        {
            return CacheQuarantine(sm, err, K3WKeyDiffMask.None, false);
        }

        static K3WStatus CacheQuarantine(
            K3WCacheStateMachine sm,
            K3WStatus err,
            K3WKeyDiffMask mismatchMask,
            bool countRejectedLoad)
        {
            sm.State = K3WCacheState.Quarantined;
            sm.TmpFileQuarantined = true;
            sm.ExpectedPayloadBytes = 0UL;
            sm.StagedBytes = 0UL;
            sm.RunningCrc32c = K3WddmConstants.Crc32cInit;
            sm.RenameCommitted = false;
            sm.LastMismatchMask = mismatchMask;
            sm.LastError = err;
            if (sm.QuarantinedCount < ulong.MaxValue)
                sm.QuarantinedCount++;
            if (countRejectedLoad && sm.RejectedLoads < ulong.MaxValue)
                sm.RejectedLoads++;
            return err;
        }

        internal static K3WStatus CacheBeginStaging(
            K3WCacheStateMachine sm,
            K3WCacheKey key,
            ulong expectedPayloadBytes,
            ulong generation)
        {
            if (sm == null || key == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State != K3WCacheState.Empty &&
                sm.State != K3WCacheState.Ready &&
                sm.State != K3WCacheState.Quarantined) {
                if (sm.InvalidTransitions < ulong.MaxValue)
                    sm.InvalidTransitions++;
                return K3WStatus.ErrInvalidTransition;
            }
            K3WStatus st = CacheValidateKey(key);
            if (st != K3WStatus.Ok) {
                sm.LastError = st;
                return st;
            }
            if (expectedPayloadBytes == 0UL || expectedPayloadBytes > K3WddmConstants.CacheMaxNativeBinBytes) {
                sm.LastError = K3WStatus.ErrCacheSizeInvalid;
                return K3WStatus.ErrCacheSizeInvalid;
            }
            if (generation <= sm.LastGeneration) {
                sm.LastError = K3WStatus.ErrCacheGenerationStale;
                return K3WStatus.ErrCacheGenerationStale;
            }

            sm.StagingManifest = new K3WCacheManifest {
                Magic = K3WddmConstants.CacheMagic,
                SchemaVersion = K3WddmConstants.CacheSchemaVersion,
                Key = key.Clone(),
                Generation = generation,
                PayloadBytes = expectedPayloadBytes,
                FsyncVerified = false,
                PayloadCrc32c = 0u,
                ManifestCrc32c = 0u
            };
            sm.ExpectedPayloadBytes = expectedPayloadBytes;
            sm.StagedBytes = 0UL;
            sm.RunningCrc32c = K3WddmConstants.Crc32cInit;
            sm.LastGeneration = generation;
            sm.TmpFilePresent = true;
            sm.RenameCommitted = false;
            sm.LastMismatchMask = K3WKeyDiffMask.None;
            sm.LastError = K3WStatus.Ok;
            sm.State = K3WCacheState.Staging;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheStageChunk(K3WCacheStateMachine sm, byte[] data, int len)
        {
            if (sm == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State != K3WCacheState.Staging) {
                if (sm.InvalidTransitions < ulong.MaxValue)
                    sm.InvalidTransitions++;
                return K3WStatus.ErrInvalidTransition;
            }
            if (len < 0)
                return CacheQuarantine(sm, K3WStatus.ErrCacheSizeInvalid, K3WKeyDiffMask.None, false);
            if (len > 0 && (data == null || data.Length < len))
                return CacheQuarantine(sm, K3WStatus.ErrNullArg, K3WKeyDiffMask.None, false);
            ulong lenU64 = (ulong)len;
            if (lenU64 > ulong.MaxValue - sm.StagedBytes)
                return CacheQuarantine(sm, K3WStatus.ErrOverflow, K3WKeyDiffMask.None, false);
            if (sm.StagedBytes + lenU64 > sm.ExpectedPayloadBytes)
                return CacheQuarantine(sm, K3WStatus.ErrCacheSizeInvalid, K3WKeyDiffMask.None, false);
            if (len > 0) {
                sm.RunningCrc32c = Crc32cUpdate(sm.RunningCrc32c, data, 0, len);
                sm.StagedBytes += lenU64;
            }
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheVerifyAndFsync(
            K3WCacheStateMachine sm,
            bool fsyncOk,
            ulong readbackBytes,
            uint readbackCrc32c)
        {
            if (sm == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State != K3WCacheState.Staging) {
                if (sm.InvalidTransitions < ulong.MaxValue)
                    sm.InvalidTransitions++;
                return K3WStatus.ErrInvalidTransition;
            }
            if (sm.StagedBytes != sm.ExpectedPayloadBytes)
                return CacheQuarantine(sm, K3WStatus.ErrCachePartialPayload, K3WKeyDiffMask.None, false);
            if (!fsyncOk)
                return CacheQuarantine(sm, K3WStatus.ErrCacheFsyncFailed, K3WKeyDiffMask.None, false);
            if (readbackBytes != sm.ExpectedPayloadBytes)
                return CacheQuarantine(sm, K3WStatus.ErrCachePartialPayload, K3WKeyDiffMask.None, false);

            uint stagedCrc = Crc32cFinalize(sm.RunningCrc32c);
            if (readbackCrc32c != stagedCrc)
                return CacheQuarantine(sm, K3WStatus.ErrCacheCorruptPayload, K3WKeyDiffMask.None, false);

            sm.StagingManifest.PayloadCrc32c = stagedCrc;
            sm.StagingManifest.FsyncVerified = true;
            uint manCrc;
            K3WStatus st = CacheComputeManifestCrc32c(sm.StagingManifest, out manCrc);
            if (st != K3WStatus.Ok)
                return CacheQuarantine(sm, st, K3WKeyDiffMask.None, false);
            sm.StagingManifest.ManifestCrc32c = manCrc;
            sm.State = K3WCacheState.VerifiedFsync;
            sm.LastError = K3WStatus.Ok;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheAtomicRename(K3WCacheStateMachine sm, bool renameOk)
        {
            if (sm == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State != K3WCacheState.VerifiedFsync) {
                if (sm.InvalidTransitions < ulong.MaxValue)
                    sm.InvalidTransitions++;
                return K3WStatus.ErrInvalidTransition;
            }
            if (!renameOk)
                return CacheQuarantine(sm, K3WStatus.ErrCacheRenameFailed, K3WKeyDiffMask.None, false);
            sm.RenameCommitted = true;
            sm.TmpFilePresent = false;
            sm.State = K3WCacheState.AtomicRename;
            sm.LastError = K3WStatus.Ok;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheCommitReady(K3WCacheStateMachine sm, bool dirFsyncOk)
        {
            if (sm == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State != K3WCacheState.AtomicRename) {
                if (sm.InvalidTransitions < ulong.MaxValue)
                    sm.InvalidTransitions++;
                return K3WStatus.ErrInvalidTransition;
            }
            if (!dirFsyncOk)
                return CacheQuarantine(sm, K3WStatus.ErrCacheDirFsyncFailed, K3WKeyDiffMask.None, false);
            sm.CommittedManifest = sm.StagingManifest.Clone();
            sm.HasCommittedReady = true;
            sm.TmpFilePresent = false;
            sm.RenameCommitted = true;
            sm.State = K3WCacheState.Ready;
            sm.LastError = K3WStatus.Ok;
            if (sm.ReadyCommits < ulong.MaxValue)
                sm.ReadyCommits++;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CacheAbortOrCrash(K3WCacheStateMachine sm)
        {
            if (sm == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;
            if (sm.State == K3WCacheState.Empty || sm.State == K3WCacheState.Ready)
                return K3WStatus.Ok;
            return CacheQuarantine(sm, K3WStatus.ErrCachePartialPayload, K3WKeyDiffMask.None, false);
        }

        internal static K3WStatus CacheValidateLoadedManifest(
            K3WCacheStateMachine sm,
            K3WCacheManifest manifest,
            K3WCacheKey expectedKey,
            byte[] payload,
            int payloadLen,
            out K3WKeyDiffMask outMismatchMask)
        {
            outMismatchMask = K3WKeyDiffMask.None;
            if (sm == null || manifest == null || expectedKey == null)
                return K3WStatus.ErrNullArg;
            if (!sm.Initialized)
                return K3WStatus.ErrInvalidState;

            K3WStatus st = CacheValidateKey(expectedKey);
            if (st != K3WStatus.Ok) {
                sm.LastError = st;
                return st;
            }
            if (manifest.Magic != K3WddmConstants.CacheMagic)
                return CacheQuarantine(sm, K3WStatus.ErrCacheBadMagic, K3WKeyDiffMask.None, true);
            if (manifest.SchemaVersion != K3WddmConstants.CacheSchemaVersion) {
                outMismatchMask = K3WKeyDiffMask.Schema;
                return CacheQuarantine(sm, K3WStatus.ErrCacheSchemaMismatch, K3WKeyDiffMask.Schema, true);
            }
            if (!manifest.FsyncVerified)
                return CacheQuarantine(sm, K3WStatus.ErrCacheUnsynced, K3WKeyDiffMask.None, true);

            uint calcManCrc;
            st = CacheComputeManifestCrc32c(manifest, out calcManCrc);
            if (st != K3WStatus.Ok || calcManCrc != manifest.ManifestCrc32c)
                return CacheQuarantine(sm, K3WStatus.ErrCacheCorruptManifest, K3WKeyDiffMask.None, true);
            if (CacheValidateKey(manifest.Key) != K3WStatus.Ok)
                return CacheQuarantine(sm, K3WStatus.ErrCacheCorruptManifest, K3WKeyDiffMask.None, true);

            K3WKeyDiffMask diff = CacheCompareKeys(manifest.Key, expectedKey);
            if (diff != K3WKeyDiffMask.None) {
                outMismatchMask = diff;
                return CacheQuarantine(sm, K3WStatus.ErrCacheKeyMismatch, diff, true);
            }
            if (manifest.PayloadBytes == 0UL || manifest.PayloadBytes > K3WddmConstants.CacheMaxNativeBinBytes)
                return CacheQuarantine(sm, K3WStatus.ErrCacheSizeInvalid, K3WKeyDiffMask.None, true);
            if (payloadLen < 0 || (ulong)payloadLen != manifest.PayloadBytes || payload == null || payload.Length < payloadLen)
                return CacheQuarantine(sm, K3WStatus.ErrCachePartialPayload, K3WKeyDiffMask.None, true);
            if (Crc32c(payload, 0, payloadLen) != manifest.PayloadCrc32c)
                return CacheQuarantine(sm, K3WStatus.ErrCacheCorruptPayload, K3WKeyDiffMask.None, true);

            sm.LastMismatchMask = K3WKeyDiffMask.None;
            sm.LastError = K3WStatus.Ok;
            return K3WStatus.Ok;
        }

        /// <summary>
        /// Performs atomic staging, readback CRC-32C verification, flush-to-disk, atomic replace/rename,
        /// and rollback/quarantine on failure while preserving any previously committed cache file.
        /// </summary>
        internal static K3WAtomicFileCommitResult AtomicWriteCacheBundle(
            K3WCacheStateMachine sm,
            string cacheDirectory,
            string entryFileName,
            K3WCacheKey key,
            byte[] payload,
            ulong generation)
        {
            var result = new K3WAtomicFileCommitResult {
                Succeeded = false,
                Status = K3WStatus.ErrInvalidConfig,
                State = sm != null ? sm.State : K3WCacheState.Empty
            };

            if (sm == null || key == null || payload == null || string.IsNullOrWhiteSpace(cacheDirectory) || string.IsNullOrWhiteSpace(entryFileName)) {
                result.Status = K3WStatus.ErrNullArg;
                result.ErrorMessage = "Missing required atomic cache write argument.";
                return result;
            }
            if (entryFileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || entryFileName.Contains("..")) {
                result.Status = K3WStatus.ErrInvalidKey;
                result.ErrorMessage = "Unsafe cache entry file name.";
                return result;
            }

            string fullDir;
            string targetPath;
            string tempPath;
            try {
                fullDir = Path.GetFullPath(cacheDirectory);
                Directory.CreateDirectory(fullDir);
                targetPath = Path.Combine(fullDir, entryFileName);
                tempPath = targetPath + ".tmp." + generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
            } catch (Exception ex) {
                result.Status = K3WStatus.ErrInvalidConfig;
                result.ErrorMessage = ex.Message;
                return result;
            }

            result.TargetPath = targetPath;
            result.TempPath = tempPath;
            bool hadPrevious = File.Exists(targetPath) && sm.HasCommittedReady;

            K3WStatus st = CacheBeginStaging(sm, key, (ulong)payload.Length, generation);
            if (st != K3WStatus.Ok) {
                result.Status = st;
                result.State = sm.State;
                result.ErrorMessage = StatusStr(st);
                return result;
            }

            st = CacheStageChunk(sm, payload, payload.Length);
            if (st != K3WStatus.Ok) {
                result.Status = st;
                result.State = sm.State;
                result.RolledBackToPrevious = hadPrevious;
                result.ErrorMessage = StatusStr(st);
                return result;
            }

            try {
                // Build manifest record with finalized payload CRC for write-after-fsync verification.
                uint stagedPayloadCrc = Crc32cFinalize(sm.RunningCrc32c);
                K3WCacheManifest preview = sm.StagingManifest.Clone();
                preview.PayloadCrc32c = stagedPayloadCrc;
                preview.FsyncVerified = true;
                byte[] header313;
                st = SerializeManifestRecord313(preview, out header313);
                if (st != K3WStatus.Ok) {
                    CacheQuarantine(sm, st, K3WKeyDiffMask.None, false);
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious;
                    return result;
                }

                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                    fs.Write(header313, 0, header313.Length);
                    fs.Write(payload, 0, payload.Length);
                    fs.Flush(true);
                }

                // Readback verify header + payload CRC-32C before atomic rename.
                byte[] readbackBytes = File.ReadAllBytes(tempPath);
                if (readbackBytes.Length != K3WddmConstants.CacheManifestRecordBytes + payload.Length) {
                    st = CacheVerifyAndFsync(sm, true, (ulong)Math.Max(0, readbackBytes.Length - K3WddmConstants.CacheManifestRecordBytes), 0u);
                    QuarantineTempFile(tempPath, fullDir, entryFileName, generation, result);
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious;
                    return result;
                }

                var readHeader = new byte[K3WddmConstants.CacheManifestRecordBytes];
                Buffer.BlockCopy(readbackBytes, 0, readHeader, 0, readHeader.Length);
                K3WCacheManifest verifiedHeader;
                K3WStatus hdrSt = DeserializeManifestRecord313(readHeader, out verifiedHeader);
                uint readCrc = Crc32c(readbackBytes, K3WddmConstants.CacheManifestRecordBytes, payload.Length);
                if (hdrSt != K3WStatus.Ok || readCrc != stagedPayloadCrc) {
                    st = CacheVerifyAndFsync(sm, true, (ulong)payload.Length, readCrc ^ (hdrSt != K3WStatus.Ok ? 1u : 0u));
                    QuarantineTempFile(tempPath, fullDir, entryFileName, generation, result);
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious;
                    return result;
                }

                st = CacheVerifyAndFsync(sm, true, (ulong)payload.Length, readCrc);
                if (st != K3WStatus.Ok) {
                    QuarantineTempFile(tempPath, fullDir, entryFileName, generation, result);
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious;
                    return result;
                }

                // Atomic replace / move with rollback preservation of previous committed file.
                try {
                    if (File.Exists(targetPath))
                        File.Replace(tempPath, targetPath, null, true);
                    else
                        File.Move(tempPath, targetPath);
                } catch (Exception rex) {
                    st = CacheAtomicRename(sm, false);
                    QuarantineTempFile(tempPath, fullDir, entryFileName, generation, result);
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious && File.Exists(targetPath);
                    result.ErrorMessage = rex.Message;
                    return result;
                }

                st = CacheAtomicRename(sm, true);
                if (st != K3WStatus.Ok) {
                    result.Status = st;
                    result.State = sm.State;
                    result.RolledBackToPrevious = hadPrevious;
                    return result;
                }

                st = CacheCommitReady(sm, true);
                result.Succeeded = st == K3WStatus.Ok;
                result.Status = st;
                result.State = sm.State;
                result.CommittedManifest = sm.CommittedManifest.Clone();
                return result;
            } catch (Exception ex) {
                CacheQuarantine(sm, K3WStatus.ErrCacheFsyncFailed, K3WKeyDiffMask.None, false);
                QuarantineTempFile(tempPath, fullDir, entryFileName, generation, result);
                result.Status = K3WStatus.ErrCacheFsyncFailed;
                result.State = sm.State;
                result.RolledBackToPrevious = hadPrevious && File.Exists(targetPath);
                result.ErrorMessage = ex.Message;
                return result;
            }
        }

        static void QuarantineTempFile(
            string tempPath,
            string fullDir,
            string entryFileName,
            ulong generation,
            K3WAtomicFileCommitResult result)
        {
            try {
                if (File.Exists(tempPath)) {
                    string qPath = Path.Combine(
                        fullDir,
                        entryFileName + ".quarantine." + generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (File.Exists(qPath))
                        File.Delete(qPath);
                    File.Move(tempPath, qPath);
                    result.QuarantinePath = qPath;
                }
            } catch {
                // Best-effort quarantine cleanup.
            }
        }

        // =====================================================================
        // Subsystem C: Win11 commit-charge, HostPinBudget & hygiene guards
        // =====================================================================

        internal static K3WStatus PredictWddmCommitMib(
            ulong vramMib,
            ulong vmmReservedVaMib,
            ulong hpcBudgetMib,
            ulong interceptMib,
            out ulong outCommitMib)
        {
            outCommitMib = 0UL;
            if (vmmReservedVaMib > ulong.MaxValue - vramMib)
                return K3WStatus.ErrOverflow;
            ulong sum = vramMib + vmmReservedVaMib;

            ulong scaled;
            K3WStatus st = MulPermilleCeilU64(sum, K3WddmConstants.WddmScalePermille, out scaled);
            if (st != K3WStatus.Ok)
                return st;
            if (hpcBudgetMib > ulong.MaxValue - scaled)
                return K3WStatus.ErrOverflow;
            ulong total = scaled + hpcBudgetMib;

            if (interceptMib > ulong.MaxValue - total)
                return K3WStatus.ErrOverflow;
            outCommitMib = total + interceptMib;
            return K3WStatus.Ok;
        }

        internal static K3WHostPinBudgetResult ComputeHostPinBudgetMib(
            ulong ramTotalMib,
            ulong missingExpertMib,
            ulong wddmDesktopCapMib)
        {
            if (ramTotalMib == 0UL)
                return new K3WHostPinBudgetResult { Status = K3WStatus.ErrInvalidConfig };

            ulong pctReserve;
            K3WStatus st = MulPermilleCeilU64(ramTotalMib, K3WddmConstants.HostPinReservePermille, out pctReserve);
            if (st != K3WStatus.Ok)
                return new K3WHostPinBudgetResult { Status = st };

            ulong reserve = pctReserve > K3WddmConstants.HostPinReserveFloorMib
                ? pctReserve
                : K3WddmConstants.HostPinReserveFloorMib;

            ulong rawBudget = 0UL;
            if (ramTotalMib > reserve) {
                ulong avail = ramTotalMib - reserve;
                rawBudget = (avail / K3WddmConstants.MibPerGib) * K3WddmConstants.MibPerGib;
            }

            ulong maxBudget = rawBudget;
            if (ramTotalMib <= K3WddmConstants.SmallRamCapMib && maxBudget > K3WddmConstants.HostPinCap16gMib)
                maxBudget = K3WddmConstants.HostPinCap16gMib;
            if (wddmDesktopCapMib > 0UL && maxBudget > wddmDesktopCapMib)
                maxBudget = wddmDesktopCapMib;

            bool capped4g = ramTotalMib <= K3WddmConstants.SmallRamCapMib &&
                            missingExpertMib > K3WddmConstants.HostPinCap16gMib;
            ulong clamped = missingExpertMib < maxBudget ? missingExpertMib : maxBudget;

            return new K3WHostPinBudgetResult {
                Status = K3WStatus.Ok,
                ReserveMib = reserve,
                RawMib = rawBudget,
                MaxBudgetMib = maxBudget,
                ClampedMib = clamped,
                Capped4g = capped4g
            };
        }

        internal static K3WStatus CheckHostPinRequestMib(
            ulong ramTotalMib,
            ulong wddmDesktopCapMib,
            ulong requestedPinMib)
        {
            K3WHostPinBudgetResult res = ComputeHostPinBudgetMib(ramTotalMib, requestedPinMib, wddmDesktopCapMib);
            if (res.Status != K3WStatus.Ok)
                return res.Status;
            if (requestedPinMib > res.MaxBudgetMib)
                return K3WStatus.ErrPinBudgetExceeded;
            return K3WStatus.Ok;
        }

        internal static K3WStatus ComputeMoeBounceRing(
            ulong maxActiveExpertsPerLayer,
            ulong maxExpertBytes,
            ulong hostPinBudgetMib,
            out K3WMoeBouncePlan outPlan)
        {
            outPlan = new K3WMoeBouncePlan();
            if (maxActiveExpertsPerLayer > 0UL && maxExpertBytes > ulong.MaxValue / maxActiveExpertsPerLayer)
                return K3WStatus.ErrOverflow;
            ulong waveBytes = maxActiveExpertsPerLayer * maxExpertBytes;

            if (waveBytes > ulong.MaxValue / 2UL)
                return K3WStatus.ErrOverflow;
            ulong ringBytes = waveBytes * 2UL;

            if (ringBytes > ulong.MaxValue - (K3WddmConstants.Page4kBytes - 1UL))
                return K3WStatus.ErrOverflow;
            ulong aligned = ((ringBytes + (K3WddmConstants.Page4kBytes - 1UL)) / K3WddmConstants.Page4kBytes) *
                            K3WddmConstants.Page4kBytes;

            if (aligned > ulong.MaxValue - (K3WddmConstants.BytesPerMib - 1UL))
                return K3WStatus.ErrOverflow;
            ulong ringMib = (aligned + (K3WddmConstants.BytesPerMib - 1UL)) / K3WddmConstants.BytesPerMib;

            outPlan.WaveBytes = waveBytes;
            outPlan.RingBytesRaw = ringBytes;
            outPlan.RingBytesAligned4k = aligned;
            outPlan.RingMibCeil = ringMib;
            outPlan.FitsPinBudget = ringMib <= hostPinBudgetMib;
            outPlan.ExceedsSlabCap2g = ringMib > K3WddmConstants.MaxStagingSlabMib;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CheckWddmGpuSpinCapNs(bool isWindows, ulong spinCapNs)
        {
            if (!isWindows)
                return K3WStatus.Ok;
            if (spinCapNs == 0UL || spinCapNs >= K3WddmConstants.WddmGpuSpinCapNs)
                return K3WStatus.ErrWddmSpinCapExceeded;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CheckVmmIpcMix(bool isVmmExpandable, bool usedForIpcAllreduce)
        {
            if (isVmmExpandable && usedForIpcAllreduce)
                return K3WStatus.ErrVmmIpcMixForbidden;
            return K3WStatus.Ok;
        }

        internal static K3WStatus CheckCacheEnvPolicy(
            bool isL0V2UrOrReadonlyFs,
            bool syclCachePersistent,
            bool neoCachePersistent,
            bool hasNeoCacheDir)
        {
            if (isL0V2UrOrReadonlyFs && syclCachePersistent)
                return K3WStatus.ErrSyclCachePolicyUnsafe;
            if (neoCachePersistent && !hasNeoCacheDir)
                return K3WStatus.ErrInvalidConfig;
            return K3WStatus.Ok;
        }

        static bool RatioGePermille(ulong num, ulong den, uint permille)
        {
            if (den == 0UL)
                return false;
            ulong threshold;
            if (MulPermilleCeilU64(den, permille, out threshold) != K3WStatus.Ok)
                return false;
            return num >= threshold;
        }

        internal static K3WStatus EvaluateWddmGuard(K3WWddmGuardInput input, out K3WWddmGuardReport output)
        {
            output = null;
            if (input == null)
                return K3WStatus.ErrNullArg;

            var rep = new K3WWddmGuardReport {
                BounceRing = new K3WMoeBouncePlan {
                    FitsPinBudget = true,
                    ExceedsSlabCap2g = false
                },
                Warnings = K3WWddmWarnings.None
            };

            K3WWddmWarnings warnings = K3WWddmWarnings.None;
            ulong effIntercept = input.InterceptMib == 0UL
                ? K3WddmConstants.WddmDefaultInterceptMib
                : input.InterceptMib;
            if (effIntercept < K3WddmConstants.WddmDefaultInterceptMib)
                warnings |= K3WWddmWarnings.InterceptBelowCalibrated;

            ulong predictedCommit;
            K3WStatus st = PredictWddmCommitMib(
                input.VramMib,
                input.VmmReservedVaMib,
                input.HpcBudgetMib,
                effIntercept,
                out predictedCommit);
            if (st != K3WStatus.Ok)
                return st;
            rep.PredictedCommitMib = predictedCommit;

            if (rep.PredictedCommitMib <= ulong.MaxValue - K3WddmConstants.PfDoubleStepMib) {
                rep.PredictedPlusPfStepMib = rep.PredictedCommitMib + K3WddmConstants.PfDoubleStepMib;
                rep.PfStepOverflow = false;
            } else {
                rep.PredictedPlusPfStepMib = ulong.MaxValue;
                rep.PfStepOverflow = true;
                warnings |= K3WWddmWarnings.PfStepOverflow | K3WWddmWarnings.PagefileAutogrow;
            }

            if (input.VmmReservedVaMib >= K3WddmConstants.Win11VmmReserveWarnMib)
                warnings |= K3WWddmWarnings.VmmReserveHigh;

            if (input.RamTotalMib > 0UL) {
                K3WHostPinBudgetResult pin = ComputeHostPinBudgetMib(
                    input.RamTotalMib,
                    input.MissingExpertMib,
                    input.WddmDesktopCapMib);
                if (pin.Status != K3WStatus.Ok)
                    return pin.Status;

                rep.HostPinReserveMib = pin.ReserveMib;
                rep.HostPinRawMib = pin.RawMib;
                rep.HostPinMaxBudgetMib = pin.MaxBudgetMib;
                rep.HostPinClampedBudgetMib = pin.ClampedMib;
                rep.HostPinCapped4g = pin.Capped4g;

                if (rep.HostPinCapped4g)
                    warnings |= K3WWddmWarnings.HostPinCapped4g;
                if (input.MissingExpertMib > rep.HostPinMaxBudgetMib)
                    warnings |= K3WWddmWarnings.HostPinClamped;
                if (input.RequestedPinMib > rep.HostPinMaxBudgetMib)
                    warnings |= K3WWddmWarnings.PinExceedsBudget;
                if (input.IsWindows) {
                    if (rep.PfStepOverflow ||
                        rep.PredictedPlusPfStepMib > input.RamTotalMib ||
                        RatioGePermille(rep.PredictedCommitMib, input.RamTotalMib, K3WddmConstants.Win11RamWarnPermille) ||
                        (input.RamTotalMib <= K3WddmConstants.SmallRamCapMib &&
                         input.VmmReservedVaMib >= K3WddmConstants.Win11VmmReserveWarnMib)) {
                        warnings |= K3WWddmWarnings.PagefileAutogrow;
                    }
                }
            }

            if (input.MaxActiveExpertsPerLayer > 0UL && input.MaxExpertBytes > 0UL) {
                ulong pinCapForRing = input.RamTotalMib > 0UL ? rep.HostPinMaxBudgetMib : ulong.MaxValue;
                K3WMoeBouncePlan bounce;
                st = ComputeMoeBounceRing(input.MaxActiveExpertsPerLayer, input.MaxExpertBytes, pinCapForRing, out bounce);
                if (st != K3WStatus.Ok)
                    return st;
                rep.BounceRing = bounce;
                if (!bounce.FitsPinBudget)
                    warnings |= K3WWddmWarnings.BounceRingExceedsPin;
                if (bounce.ExceedsSlabCap2g)
                    warnings |= K3WWddmWarnings.StagingSlabTooLarge;
            }

            if (input.StagingSlabMib > K3WddmConstants.MaxStagingSlabMib)
                warnings |= K3WWddmWarnings.StagingSlabTooLarge;

            if (CheckWddmGpuSpinCapNs(input.IsWindows, input.GpuSpinCapNs) != K3WStatus.Ok)
                warnings |= K3WWddmWarnings.SpinCapExceeded;
            if (input.IsWindows && input.BatchLimit <= 1u)
                warnings |= K3WWddmWarnings.Win11Unbatched0xD1;
            if (CheckVmmIpcMix(input.IsVmmExpandable, input.UsedForIpcAllreduce) != K3WStatus.Ok)
                warnings |= K3WWddmWarnings.VmmIpcMix;
            if (input.IsL0V2UrOrReadonlyFs && input.SyclCachePersistent)
                warnings |= K3WWddmWarnings.SyclCachePersistentRisk;
            if (input.NeoCachePersistent && !input.HasNeoCacheDir)
                warnings |= K3WWddmWarnings.NeoCacheDirMissing;
            if (input.IsWindows && input.AspmAc0x2Detected)
                warnings |= K3WWddmWarnings.AspmAc0x2Whea17;

            if (input.DxgiAvailable && input.DxgiBudgetMib > 0UL && input.DxgiUsageMib > input.DxgiBudgetMib)
                warnings |= K3WWddmWarnings.DxgiBudgetExceeded;
            if (input.PdhAvailable && input.PdhGpuCommittedMib > rep.PredictedCommitMib)
                warnings |= K3WWddmWarnings.PdhCommitExceedsPred;
            if (input.PerfinfoAvailable && input.PerfinfoCommitLimitMib > 0UL) {
                if (rep.PfStepOverflow || rep.PredictedPlusPfStepMib > input.PerfinfoCommitLimitMib)
                    warnings |= K3WWddmWarnings.CommitLimitWithStep;
                if (RatioGePermille(input.PerfinfoCommitTotalMib, input.PerfinfoCommitLimitMib, K3WddmConstants.Win11RamWarnPermille))
                    warnings |= K3WWddmWarnings.CommitRatioHigh;
            }

            rep.Warnings = warnings;
            output = rep;
            return K3WStatus.Ok;
        }

        // =====================================================================
        // Unified fail-closed policy evaluator (ArcaneWorkbenchServices facade)
        // =====================================================================

        internal K3WPolicyEvaluationResult EvaluatePolicy(K3WPolicyEvaluationRequest request)
        {
            var result = new K3WPolicyEvaluationResult {
                Accepted = true,
                Status = K3WStatus.Ok,
                ImmAppendStatus = K3WStatus.Ok,
                CacheStatus = K3WStatus.Ok,
                CacheMismatchMask = K3WKeyDiffMask.None,
                CacheState = K3WCacheState.Empty
            };

            if (request == null) {
                result.Accepted = false;
                result.Status = K3WStatus.ErrNullArg;
                result.RejectionReasons = new[] { StatusStr(K3WStatus.ErrNullArg) };
                result.Summary = "Rejected: null K3 policy evaluation request.";
                return result;
            }

            var reasons = new List<string>();
            K3WStatus firstFail = K3WStatus.Ok;

            if (request.GuardInput != null) {
                K3WWddmGuardReport report;
                K3WStatus gst = EvaluateWddmGuard(request.GuardInput, out report);
                result.GuardReport = report;
                if (gst != K3WStatus.Ok) {
                    if (firstFail == K3WStatus.Ok) firstFail = gst;
                    reasons.Add("guard:" + StatusStr(gst));
                } else if (report != null) {
                    // Fail closed on hard Level Zero Traps #6 / #7 / #8 / spin cap / pin overflow.
                    if ((report.Warnings & K3WWddmWarnings.VmmIpcMix) != 0) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrVmmIpcMixForbidden;
                        reasons.Add("trap6:VMM_IPC_MIX_FORBIDDEN");
                    }
                    if ((report.Warnings & K3WWddmWarnings.SyclCachePersistentRisk) != 0) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrSyclCachePolicyUnsafe;
                        reasons.Add("trap7:SYCL_CACHE_PERSISTENT_UNSAFE");
                    }
                    if ((report.Warnings & K3WWddmWarnings.NeoCacheDirMissing) != 0) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrInvalidConfig;
                        reasons.Add("trap7:NEO_CACHE_DIR_MISSING");
                    }
                    if ((report.Warnings & K3WWddmWarnings.SpinCapExceeded) != 0) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrWddmSpinCapExceeded;
                        reasons.Add("wddm:GPU_SPIN_CAP_EXCEEDED");
                    }
                    if ((report.Warnings & K3WWddmWarnings.PinExceedsBudget) != 0) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrPinBudgetExceeded;
                        reasons.Add("wddm:PIN_BUDGET_EXCEEDED");
                    }
                    if (request.FailClosedOnWarnings && report.Warnings != K3WWddmWarnings.None) {
                        if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrInvalidConfig;
                        reasons.Add("warnings:0x" + ((uint)report.Warnings).ToString("X"));
                    }
                }
            }

            if (request.Batcher != null) {
                result.BatcherChecked = true;
                result.BatcherIsDrained = BatcherIsDrained(request.Batcher);
                if (request.Batcher.Faulted) {
                    result.ImmAppendStatus = K3WStatus.ErrFaulted;
                    if (firstFail == K3WStatus.Ok) firstFail = K3WStatus.ErrFaulted;
                    reasons.Add("batcher:FAULTED:" + StatusStr(request.Batcher.FaultReason));
                } else if (request.RequireImmAppendGuard) {
                    K3WStatus ist = BatcherTryImmAppend(request.Batcher);
                    result.ImmAppendStatus = ist;
                    if (ist != K3WStatus.Ok) {
                        if (firstFail == K3WStatus.Ok) firstFail = ist;
                        reasons.Add("batcher:" + StatusStr(ist));
                    }
                }
            }

            if (request.CacheManifest != null || request.ExpectedCacheKey != null || request.CacheStateMachine != null) {
                result.CacheChecked = true;
                K3WCacheStateMachine sm = request.CacheStateMachine;
                if (sm == null) {
                    sm = new K3WCacheStateMachine();
                    sm.Init();
                }
                if (request.CacheManifest != null && request.ExpectedCacheKey != null) {
                    K3WKeyDiffMask mask;
                    K3WStatus cst = CacheValidateLoadedManifest(
                        sm,
                        request.CacheManifest,
                        request.ExpectedCacheKey,
                        request.CachePayload,
                        request.CachePayload != null ? request.CachePayload.Length : 0,
                        out mask);
                    result.CacheStatus = cst;
                    result.CacheMismatchMask = mask;
                    result.CacheState = sm.State;
                    if (cst != K3WStatus.Ok) {
                        if (firstFail == K3WStatus.Ok) firstFail = cst;
                        reasons.Add("cache:" + StatusStr(cst));
                    }
                } else if (request.CacheManifest == null && request.ExpectedCacheKey != null) {
                    K3WStatus cst = CacheValidateKey(request.ExpectedCacheKey);
                    result.CacheStatus = cst;
                    result.CacheState = sm.State;
                    if (cst != K3WStatus.Ok) {
                        if (firstFail == K3WStatus.Ok) firstFail = cst;
                        reasons.Add("cache:" + StatusStr(cst));
                    }
                } else {
                    result.CacheState = sm.State;
                    if (sm.State == K3WCacheState.Quarantined) {
                        result.CacheStatus = sm.LastError != K3WStatus.Ok ? sm.LastError : K3WStatus.ErrInvalidState;
                        if (firstFail == K3WStatus.Ok) firstFail = result.CacheStatus;
                        reasons.Add("cache:QUARANTINED");
                    }
                }
            }

            result.Accepted = reasons.Count == 0;
            result.Status = firstFail;
            result.RejectionReasons = reasons.ToArray();
            result.Summary = result.Accepted
                ? "K3 WDDM batch/cache policy accepted."
                : "K3 WDDM batch/cache policy rejected: " + string.Join(", ", reasons.ToArray());
            return result;
        }

        // =====================================================================
        // String helpers matching k3_wddm_oracle.c verbatim
        // =====================================================================

        internal static string StatusStr(K3WStatus status)
        {
            switch (status) {
                case K3WStatus.Ok: return "K3W_OK";
                case K3WStatus.ErrNullArg: return "K3W_ERR_NULL_ARG";
                case K3WStatus.ErrInvalidConfig: return "K3W_ERR_INVALID_CONFIG";
                case K3WStatus.ErrInvalidState: return "K3W_ERR_INVALID_STATE";
                case K3WStatus.ErrInvalidTransition: return "K3W_ERR_INVALID_TRANSITION";
                case K3WStatus.ErrOverflow: return "K3W_ERR_OVERFLOW";
                case K3WStatus.ErrRingFull: return "K3W_ERR_RING_FULL";
                case K3WStatus.ErrDrainRequired: return "K3W_ERR_DRAIN_REQUIRED";
                case K3WStatus.ErrFaulted: return "K3W_ERR_FAULTED";
                case K3WStatus.ErrTimeout: return "K3W_ERR_TIMEOUT";
                case K3WStatus.ErrDeviceLost: return "K3W_ERR_DEVICE_LOST";
                case K3WStatus.ErrInvalidSlot: return "K3W_ERR_INVALID_SLOT";
                case K3WStatus.ErrHostEventInDevPool: return "K3W_ERR_HOST_EVENT_IN_DEV_POOL";
                case K3WStatus.ErrHotHostResetForbidden: return "K3W_ERR_HOT_HOST_RESET_FORBIDDEN";
                case K3WStatus.ErrEventBusy: return "K3W_ERR_EVENT_BUSY";
                case K3WStatus.ErrInvalidKey: return "K3W_ERR_INVALID_KEY";
                case K3WStatus.ErrCacheBadMagic: return "K3W_ERR_CACHE_BAD_MAGIC";
                case K3WStatus.ErrCacheSchemaMismatch: return "K3W_ERR_CACHE_SCHEMA_MISMATCH";
                case K3WStatus.ErrCacheKeyMismatch: return "K3W_ERR_CACHE_KEY_MISMATCH";
                case K3WStatus.ErrCacheUnsynced: return "K3W_ERR_CACHE_UNFSYNCED";
                case K3WStatus.ErrCacheCorruptManifest: return "K3W_ERR_CACHE_CORRUPT_MANIFEST";
                case K3WStatus.ErrCacheCorruptPayload: return "K3W_ERR_CACHE_CORRUPT_PAYLOAD";
                case K3WStatus.ErrCachePartialPayload: return "K3W_ERR_CACHE_PARTIAL_PAYLOAD";
                case K3WStatus.ErrCacheFsyncFailed: return "K3W_ERR_CACHE_FSYNC_FAILED";
                case K3WStatus.ErrCacheRenameFailed: return "K3W_ERR_CACHE_RENAME_FAILED";
                case K3WStatus.ErrCacheDirFsyncFailed: return "K3W_ERR_CACHE_DIR_FSYNC_FAILED";
                case K3WStatus.ErrCacheSizeInvalid: return "K3W_ERR_CACHE_SIZE_INVALID";
                case K3WStatus.ErrCacheGenerationStale: return "K3W_ERR_CACHE_GENERATION_STALE";
                case K3WStatus.ErrPinBudgetExceeded: return "K3W_ERR_PIN_BUDGET_EXCEEDED";
                case K3WStatus.ErrWddmSpinCapExceeded: return "K3W_ERR_WDDM_SPIN_CAP_EXCEEDED";
                case K3WStatus.ErrVmmIpcMixForbidden: return "K3W_ERR_VMM_IPC_MIX_FORBIDDEN";
                case K3WStatus.ErrSyclCachePolicyUnsafe: return "K3W_ERR_SYCL_CACHE_POLICY_UNSAFE";
                default: return "K3W_UNKNOWN_STATUS";
            }
        }

        internal static string CacheStateStr(K3WCacheState state)
        {
            switch (state) {
                case K3WCacheState.Empty: return "EMPTY";
                case K3WCacheState.Staging: return "STAGING";
                case K3WCacheState.VerifiedFsync: return "VERIFIED_FSYNC";
                case K3WCacheState.AtomicRename: return "ATOMIC_RENAME";
                case K3WCacheState.Ready: return "READY";
                case K3WCacheState.Quarantined: return "QUARANTINED";
                default: return "UNKNOWN";
            }
        }

        internal static string SlotStateStr(K3WSlotState state)
        {
            switch (state) {
                case K3WSlotState.Idle: return "IDLE";
                case K3WSlotState.Recording: return "RECORDING";
                case K3WSlotState.Submitted: return "SUBMITTED";
                default: return "UNKNOWN";
            }
        }
    }
}
