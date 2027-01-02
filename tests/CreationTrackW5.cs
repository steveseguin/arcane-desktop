using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW5Backend()
    {
        // Part 1: K3 Win11 WDDM Batch & Native Binary Cache Oracle
        CheckTrackW5K3Crc32cAndDispatch();
        CheckTrackW5K3BatcherRingAndWraparound();
        CheckTrackW5K3DrainBeforeImmAndEvents();
        CheckTrackW5K3CacheManifestAndStateMachine();
        CheckTrackW5K3AtomicDiskCommitAndRollback();
        CheckTrackW5K3CommitFormulaAndOverflow();
        CheckTrackW5K3HostPinBounceAndTraps();
        CheckTrackW5K3NullAndUninitGuards();

        // Part 2: M1/M11/M13/M10 Live Catalog & Watchlist Policy Oracle
        CheckTrackW5M1PinnedManifestAndNegativeSuite();
        CheckTrackW5M1RegionalAndCommercialLicenses();
        CheckTrackW5M1QuantMtpAndReasoningEffort();
        CheckTrackW5M1ArchKeysAndRuntimePatches();
        CheckTrackW5M1ParakeetByteCollisionGuard();
        CheckTrackW5M1RepoTypoNormalizationAndDrift();

        // Part 3: ArcaneWorkbenchServices Unified Facade & Dispose Guards
        CheckTrackW5WorkbenchFacadeIntegration();
    }

    static bool W5Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static string W5NewTempDir(string tag)
    {
        string dir = Path.Combine(Path.GetTempPath(), "arcane-w5-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void W5SafeDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    static K3WCacheKey W5MakeValidCacheKey()
    {
        var sha = new byte[K3WddmConstants.CacheSha256Bytes];
        for (int i = 0; i < sha.Length; i++)
            sha[i] = (byte)(i * 7 + 3);
        return new K3WCacheKey {
            SchemaVersion = K3WddmConstants.CacheSchemaVersion,
            DeviceVendorId = 0x8086u,
            DeviceId = 0xE211u,
            DeviceStepping = 0x04u,
            DriverVersion = "32.0.101.9261",
            NeoVersion = "26.44.40734.8",
            IgcBuildHash = 0xA1B2C3D4E5F60718UL,
            KernelSha256 = sha,
            BuildFlags = "-cl-std=CL2.0 -ze-opt-large-register-file",
            AotTarget = "bmg_g31"
        };
    }

    // =========================================================================
    // Part 1 — K3 WDDM Batch & Native Binary Cache Oracle
    // =========================================================================

    static void CheckTrackW5K3Crc32cAndDispatch()
    {
        byte[] z32 = new byte[32];
        byte[] ff32 = Enumerable.Repeat((byte)0xFF, 32).ToArray();
        byte[] inc32 = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

        Check(K3WddmBatchAndCacheOracleService.Crc32c(new byte[0]) == 0x00000000u, "W5 K3 CRC32C empty vector");
        Check(K3WddmBatchAndCacheOracleService.Crc32cAscii("123456789") == 0xE3069283u, "W5 K3 CRC32C RFC3720 123456789");
        Check(K3WddmBatchAndCacheOracleService.Crc32c(z32) == 0x8A9136AAu, "W5 K3 CRC32C 32 zero bytes");
        Check(K3WddmBatchAndCacheOracleService.Crc32c(ff32) == 0x62A8AB43u, "W5 K3 CRC32C 32 0xFF bytes");
        Check(K3WddmBatchAndCacheOracleService.Crc32c(inc32) == 0x46DD794Eu, "W5 K3 CRC32C 0..31 ascending bytes");

        uint st = K3WddmConstants.Crc32cInit;
        st = K3WddmBatchAndCacheOracleService.Crc32cUpdate(st, Encoding.ASCII.GetBytes("1234"));
        st = K3WddmBatchAndCacheOracleService.Crc32cUpdate(st, Encoding.ASCII.GetBytes("56789"));
        Check(K3WddmBatchAndCacheOracleService.Crc32cFinalize(st) == 0xE3069283u, "W5 K3 CRC32C streaming matches single-shot");
        Check(K3WddmBatchAndCacheOracleService.Crc32cUpdate(st, null) == st, "W5 K3 CRC32C null update no-op");
        Check(K3WddmBatchAndCacheOracleService.DispatchCacheSet(0x123456789ABCDEF0UL) < 64u, "W5 K3 Fibonacci dispatch cache set < 64");
        Check(K3WddmBatchAndCacheOracleService.DispatchCacheSet(0UL) == 0u, "W5 K3 Fibonacci dispatch hash of 0 == 0");
    }

    static void CheckTrackW5K3BatcherRingAndWraparound()
    {
        var b = new K3WBatcher();
        K3WBatcherConfig cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.ClampBatchLimit = false;
        cfg.BatchLimit = 512u;
        Check(b.Init(cfg) == K3WStatus.ErrInvalidConfig, "W5 K3 batcher rejects batch_limit=512 when clamp disabled");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.GpuSpinCapNs = K3WddmConstants.WddmGpuSpinCapNs;
        Check(b.Init(cfg) == K3WStatus.ErrWddmSpinCapExceeded, "W5 K3 batcher rejects spin_cap == 50ms on Win11");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.GpuSpinCapNs = 0UL;
        Check(b.Init(cfg) == K3WStatus.ErrWddmSpinCapExceeded, "W5 K3 batcher rejects spin_cap == 0 on Win11");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.DevEventSlotCount = K3WddmConstants.MaxDeviceEventSlots + 1u;
        Check(b.Init(cfg) == K3WStatus.ErrInvalidConfig, "W5 K3 batcher rejects dev_event_slot_count > 64");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.BatchLimit = 999u;
        cfg.ClampBatchLimit = true;
        Check(b.Init(cfg) == K3WStatus.Ok && b.Config.BatchLimit == K3WddmConstants.MaxBatchLimit,
            "W5 K3 batcher clamps batch_limit=999 to 256");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.BatchLimit = 0u;
        Check(b.Init(cfg) == K3WStatus.Ok && b.Config.BatchLimit == 64u,
            "W5 K3 batcher defaults batch_limit=0 to 64");

        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.PpMarksEnabled = false;
        Check(b.Init(cfg) == K3WStatus.Ok && b.IsDrained(), "W5 K3 fresh batcher starts drained");

        // Rollback batch=1 support
        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.BatchLimit = 1u;
        cfg.PpMarksEnabled = false;
        Check(b.Init(cfg) == K3WStatus.Ok && b.Config.BatchLimit == 1u, "W5 K3 batcher supports rollback batch=1");

        // Default batch=64 fill all 8 ring slots (512 cmds)
        cfg = K3WBatcherConfig.CreateDefault(true);
        cfg.PpMarksEnabled = false;
        Check(b.Init(cfg) == K3WStatus.Ok, "W5 K3 batcher init batch=64");

        uint slot;
        ulong tNs = 1000000UL;
        bool allFillOk = true;
        for (uint batch = 0u; batch < K3WddmConstants.RingSize; batch++) {
            for (uint i = 0u; i < 64u; i++) {
                if (b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) != K3WStatus.Ok || slot != batch)
                    allFillOk = false;
                tNs += 1000UL;
            }
            if (b.TryImmAppend() != K3WStatus.ErrDrainRequired)
                allFillOk = false;
        }
        Check(allFillOk, "W5 K3 8-slot ring fills 512 cmds and blocks imm append while recording");
        Check(b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) == K3WStatus.ErrRingFull,
            "W5 K3 513th append flushes slot 7 and returns RING_FULL");
        Check(b.InFlight == K3WddmConstants.RingSize && b.Stats.TotalSubmits == 8UL &&
            b.Stats.TotalCmds == 512UL && b.Stats.MaxInFlight == K3WddmConstants.RingSize,
            "W5 K3 ring-full stats exact (8 submits, 512 cmds, max_in_flight=8)");

        // Out-of-order signal must not bypass oldest slot 0
        Check(b.SignalSlot(1u) == K3WStatus.Ok, "W5 K3 signal slot 1 out of order accepted");
        Check(b.ReclaimOldest(null) == K3WStatus.ErrRingFull, "W5 K3 reclaim oldest stays blocked on unsignaled slot 0");
        Check(b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) == K3WStatus.ErrRingFull,
            "W5 K3 append stays blocked until slot 0 signaled");

        // Signal slot 0 -> reclaim and reuse slot 0
        Check(b.SignalSlot(0u) == K3WStatus.Ok, "W5 K3 signal slot 0");
        Check(b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) == K3WStatus.Ok && slot == 0u,
            "W5 K3 next append reclaims and reuses slot 0");
        Check(b.Stats.SlotsReclaimed == 1UL && b.InFlight == 7UL,
            "W5 K3 reclaim decrements in_flight to 7 while slot 0 records");

        // Complete 3 more full ring revolutions (24 batches)
        bool wrapOk = true;
        for (uint batch = 0u; batch < 24u; batch++) {
            uint expSlot = batch % K3WddmConstants.RingSize;
            uint startI = batch == 0u ? 1u : 0u;
            if (batch == 0u) {
                for (uint i = startI; i < 64u; i++) {
                    if (b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) != K3WStatus.Ok || slot != 0u)
                        wrapOk = false;
                }
                if (b.Flush(tNs, false) != K3WStatus.Ok) wrapOk = false;
                continue;
            }
            if (b.Slots[expSlot].State == K3WSlotState.Submitted) {
                if (b.SignalSlot(expSlot) != K3WStatus.Ok) wrapOk = false;
            }
            for (uint i = 0u; i < 64u; i++) {
                if (b.AppendCmd(K3WCmdKind.Kernel, 0u, tNs, out slot) != K3WStatus.Ok || slot != expSlot)
                    wrapOk = false;
            }
            if (b.Flush(tNs, false) != K3WStatus.Ok) wrapOk = false;
        }
        Check(wrapOk, "W5 K3 3 full 8-slot ring wraparounds preserve FIFO slot reuse");

        for (uint i = 0u; i < K3WddmConstants.RingSize; i++) {
            if (b.Slots[i].State == K3WSlotState.Submitted)
                b.SignalSlot(i);
        }
        Check(b.SyncAll(tNs, null) == K3WStatus.Ok && b.IsDrained() && b.InFlight == 0UL,
            "W5 K3 SyncAll drains ring completely");
        Check(b.Stats.MaxInFlight == 8UL && b.CmdsPerSubmitPermille() == 64000UL,
            "W5 K3 exact cmds/submit == 64.000 and max_in_flight == 8");

        // Flush empty recording slot does not issue dummy submit
        Check(b.Flush(tNs, false) == K3WStatus.Ok && b.Stats.TotalSubmits == 32UL,
            "W5 K3 empty flush does not increment submit count");
    }

    static void CheckTrackW5K3DrainBeforeImmAndEvents()
    {
        var b = new K3WBatcher();
        Check(b.Init(K3WBatcherConfig.CreateDefault(true)) == K3WStatus.Ok, "W5 K3 init default Win11 batcher");
        Check(b.TryImmAppend() == K3WStatus.Ok && b.Stats.ImmAppendsAllowed == 1UL,
            "W5 K3 drained batcher permits immediate append");

        // DeviceOnly event pool guards
        Check(b.RegisterDevEvent(0u, true, true) == K3WStatus.ErrHostEventInDevPool && b.Stats.DevEventHostRejects == 1UL,
            "W5 K3 rejects host-visible event in DeviceOnly pool");
        Check(b.RegisterDevEvent(0u, false, true) == K3WStatus.Ok, "W5 K3 registers valid DeviceOnly event slot 0");
        Check(b.RegisterDevEvent(K3WddmConstants.MaxDeviceEventSlots, false, false) == K3WStatus.ErrInvalidSlot,
            "W5 K3 rejects out-of-range DeviceOnly event slot");
        Check(b.RejectHostResetDevEvent(0u) == K3WStatus.ErrHotHostResetForbidden &&
            b.Stats.HotHostResetRejects == 1UL && b.DevEvents[0].HostResetRejections == 1UL,
            "W5 K3 forbids hot-loop host reset on DeviceOnly event");

        // Unallocated event slot rejected on append
        uint slot;
        Check(b.AppendCmd(K3WCmdKind.EventSignalDev, 5u, 1000UL, out slot) == K3WStatus.ErrInvalidState,
            "W5 K3 rejects signal on unallocated DeviceOnly event");

        // GPU reset + signal while recording
        Check(b.AppendDevEventReset(0u, 1000000UL, out slot) == K3WStatus.Ok && b.DevEvents[0].GpuResets == 1UL,
            "W5 K3 records GPU-side event reset");
        Check(b.AppendCmd(K3WCmdKind.EventSignalDev, 0u, 1001000UL, out slot) == K3WStatus.Ok &&
            b.DevEvents[0].State == K3WDevEvState.SignalPending,
            "W5 K3 transitions DeviceOnly event to SignalPending");

        // Immediate append MUST fail closed while RECORDING
        Check(b.TryImmAppend() == K3WStatus.ErrDrainRequired && b.Stats.DrainBeforeImmViolations == 1UL,
            "W5 K3 try_imm_append fails closed while regular cmdlist RECORDING");

        // 1 Hz ARC_PP_MARKS early flush
        Check(b.AppendCmd(K3WCmdKind.CopyBcs, 0u, 1000000UL + K3WddmConstants.PpMarkIntervalNs, out slot) == K3WStatus.Ok,
            "W5 K3 1 Hz mark triggers append + early flush");
        Check(b.Stats.EarlyFlushes == 1UL && b.InFlight == 1UL && !b.HasRecordingSlot,
            "W5 K3 early flush submits open slot cleanly");

        // Immediate append MUST fail closed while SUBMITTED
        Check(b.TryImmAppend() == K3WStatus.ErrDrainRequired && b.Stats.DrainBeforeImmViolations == 2UL,
            "W5 K3 try_imm_append fails closed while regular cmdlist SUBMITTED");

        // Callback-free drain fails closed if fence unsignaled
        Check(b.DrainBeforeImmAppend(2000000000UL, null) == K3WStatus.ErrRingFull &&
            b.DrainState == K3WDrainState.Required,
            "W5 K3 callback-free drain fails closed when fence unsignaled");

        // 3-phase adaptive polling succeeding in yield phase (poll 2004)
        uint pollCalls = 0u;
        uint blockCalls = 0u;
        K3WPollSlotCallback yieldPoll = (idx, seq, blocking, timeoutNs) => {
            if (blocking) {
                blockCalls++;
                return K3WPollResult.Ready;
            }
            pollCalls++;
            return pollCalls > K3WddmConstants.PollSpinIters + 3u ? K3WPollResult.Ready : K3WPollResult.NotReady;
        };
        Check(b.DrainBeforeImmAppend(2000000000UL, yieldPoll) == K3WStatus.Ok,
            "W5 K3 DrainBeforeImmAppend completes via 3-phase adaptive poll");
        Check(b.Stats.PollSpins == K3WddmConstants.PollSpinIters && b.Stats.PollYields == 4UL &&
            b.Stats.PollBlockingWaits == 0UL && blockCalls == 0u && b.Stats.DrainCompletions == 1UL,
            "W5 K3 adaptive poll counts exact (2000 spin, 4 yield, 0 block)");
        Check(b.DevEvents[0].State == K3WDevEvState.Signaled && b.DevEvents[0].PendingRingMask == 0 && b.IsDrained(),
            "W5 K3 event slot transitions to Signaled and clears ring mask on drain");
        Check(b.TryImmAppend() == K3WStatus.Ok && b.Stats.ImmAppendsAllowed == 2UL,
            "W5 K3 immediate append allowed after DrainBeforeImmAppend");

        // UNORDERED mode rejects GPU reset while event pending in another ring slot
        K3WBatcherConfig ucfg = K3WBatcherConfig.CreateDefault(true);
        ucfg.Mode = K3WCmdlistMode.Unordered;
        ucfg.PpMarksEnabled = false;
        Check(b.Init(ucfg) == K3WStatus.Ok, "W5 K3 init unordered batcher");
        Check(b.RegisterDevEvent(1u, false, true) == K3WStatus.Ok, "W5 K3 register event slot 1");
        Check(b.AppendCmd(K3WCmdKind.EventSignalDev, 1u, 100UL, out slot) == K3WStatus.Ok, "W5 K3 signal ev1 in slot 0");
        Check(b.Flush(200UL, false) == K3WStatus.Ok, "W5 K3 flush slot 0 with pending ev1");
        Check(b.AppendDevEventReset(1u, 300UL, out slot) == K3WStatus.ErrEventBusy,
            "W5 K3 UNORDERED rejects cross-slot GPU reset on busy event");

        // Timeout latches sticky fault
        uint tBlock = 0u;
        K3WPollSlotCallback timeoutPoll = (idx, seq, blocking, timeoutNs) => {
            if (blocking) { tBlock++; return K3WPollResult.Timeout; }
            return K3WPollResult.NotReady;
        };
        Check(b.ReclaimOldest(timeoutPoll) == K3WStatus.ErrTimeout && tBlock == 1u,
            "W5 K3 reclaim escalates to blocking wait and returns TIMEOUT");
        Check(b.Faulted && b.FaultReason == K3WStatus.ErrTimeout && b.Stats.FaultCount == 1UL,
            "W5 K3 timeout latches sticky fault");
        Check(b.AppendCmd(K3WCmdKind.Kernel, 0u, 400UL, out slot) == K3WStatus.ErrFaulted &&
            b.TryImmAppend() == K3WStatus.ErrFaulted &&
            b.Flush(400UL, false) == K3WStatus.ErrFaulted,
            "W5 K3 sticky fault blocks subsequent append/imm/flush");

        // DEVICE_LOST latches sticky fault
        K3WBatcherConfig dlCfg = K3WBatcherConfig.CreateDefault(true);
        dlCfg.PpMarksEnabled = false;
        Check(b.Init(dlCfg) == K3WStatus.Ok, "W5 K3 re-init clears fault latch");
        Check(b.AppendCmd(K3WCmdKind.Kernel, 0u, 100UL, out slot) == K3WStatus.Ok && b.Flush(200UL, false) == K3WStatus.Ok,
            "W5 K3 submit 1 slot for DEVICE_LOST test");
        K3WPollSlotCallback devLostPoll = (idx, seq, blocking, timeoutNs) => blocking ? K3WPollResult.DeviceLost : K3WPollResult.NotReady;
        Check(b.ReclaimOldest(devLostPoll) == K3WStatus.ErrDeviceLost && b.Faulted,
            "W5 K3 DEVICE_LOST latches sticky fault");

        // Stress gate: 23,438 * 64 = 1,500,032 cmds, max_in_flight <= 8, cmds/submit >= 40, fault_count == 0
        K3WBatcherConfig sCfg = K3WBatcherConfig.CreateDefault(true);
        sCfg.PpMarksEnabled = false;
        Check(b.Init(sCfg) == K3WStatus.Ok, "W5 K3 stress gate init");
        bool stressOk = true;
        for (uint i = 0u; i < 23438u; i++) {
            uint target = i % K3WddmConstants.RingSize;
            if (b.Slots[target].State == K3WSlotState.Submitted)
                b.SignalSlot(target);
            for (uint j = 0u; j < 64u; j++) {
                if (b.AppendCmd(K3WCmdKind.Kernel, 0u, i, out slot) != K3WStatus.Ok) {
                    stressOk = false;
                    break;
                }
            }
            if (!stressOk || b.Flush(i, false) != K3WStatus.Ok) {
                stressOk = false;
                break;
            }
        }
        for (uint i = 0u; i < K3WddmConstants.RingSize; i++) {
            if (b.Slots[i].State == K3WSlotState.Submitted)
                b.SignalSlot(i);
        }
        Check(stressOk && b.SyncAll(30000UL, null) == K3WStatus.Ok, "W5 K3 stress loop completed cleanly");
        Check(b.MeetsStressGate() && b.Stats.TotalCmds == 1500032UL && b.Stats.MaxInFlight == 8UL,
            "W5 K3 meets stress gate (>=1.5M cmds, >=40 cmds/submit, max_in_flight=8, 0 faults)");
    }

    static void CheckTrackW5K3CacheManifestAndStateMachine()
    {
        var sm = new K3WCacheStateMachine();
        sm.Init();
        K3WCacheKey key = W5MakeValidCacheKey();
        byte[] payload = new byte[64];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i ^ 0xA5);
        uint payloadCrc = K3WddmBatchAndCacheOracleService.Crc32c(payload);

        Check(sm.State == K3WCacheState.Empty && K3WddmBatchAndCacheOracleService.CacheStateStr(sm.State) == "EMPTY",
            "W5 K3 cache SM starts in EMPTY");

        // Illegal transitions from EMPTY fail closed
        Check(sm.StageChunk(payload, 0, 16) == K3WStatus.ErrInvalidTransition, "W5 K3 illegal StageChunk from EMPTY");
        Check(sm.VerifyAndFsync(true, 64UL, payloadCrc) == K3WStatus.ErrInvalidTransition, "W5 K3 illegal VerifyAndFsync from EMPTY");
        Check(sm.AtomicRename(true) == K3WStatus.ErrInvalidTransition, "W5 K3 illegal AtomicRename from EMPTY");
        Check(sm.CommitReady(true) == K3WStatus.ErrInvalidTransition, "W5 K3 illegal CommitReady from EMPTY");
        Check(sm.InvalidTransitions == 4UL, "W5 K3 invalid transition counter == 4");

        // Key validation catches bad device_id, path traversal, separator, non-NUL, control char, bad schema
        K3WCacheKey badKey = key.Clone(); badKey.DeviceId = 0u;
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects device_id=0");
        badKey = key.Clone(); badKey.DriverVersion = "../evil";
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects '../' traversal");
        badKey = key.Clone(); badKey.AotTarget = "bmg/g31";
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects '/' separator");
        badKey = key.Clone(); badKey.NeoVersion = "26\\44";
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects '\\\\' separator");
        badKey = key.Clone(); badKey.RawNeoVersionBytes = Enumerable.Repeat((byte)'A', K3WddmConstants.CacheNeoVerMax).ToArray();
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects non-NUL-terminated 32B NEO buffer");
        badKey = key.Clone(); badKey.BuildFlags = "\n-O2";
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects control char in build_flags");
        badKey = key.Clone(); badKey.SchemaVersion = 99u;
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(badKey) == K3WStatus.ErrInvalidKey, "W5 K3 key rejects schema_version != 1");

        // Size & generation guards
        Check(sm.BeginStaging(key, 0UL, 1UL) == K3WStatus.ErrCacheSizeInvalid, "W5 K3 cache rejects 0-byte payload");
        Check(sm.BeginStaging(key, K3WddmConstants.CacheMaxNativeBinBytes + 1UL, 1UL) == K3WStatus.ErrCacheSizeInvalid,
            "W5 K3 cache rejects >256 MiB payload");
        Check(sm.BeginStaging(key, 64UL, 0UL) == K3WStatus.ErrCacheGenerationStale,
            "W5 K3 cache rejects generation 0");

        // Happy path + exact 309 B LE serialization + 313 B record round-trip
        Check(sm.BeginStaging(key, (ulong)payload.Length, 1UL) == K3WStatus.Ok && sm.State == K3WCacheState.Staging,
            "W5 K3 cache enters STAGING");
        Check(sm.StageChunk(payload, 0, 20) == K3WStatus.Ok && sm.StageChunk(payload, 20, 44) == K3WStatus.Ok,
            "W5 K3 cache stages split payload chunks");
        Check(sm.AtomicRename(true) == K3WStatus.ErrInvalidTransition, "W5 K3 cache rejects rename before verify/fsync");
        Check(sm.VerifyAndFsync(true, (ulong)payload.Length, payloadCrc) == K3WStatus.Ok && sm.State == K3WCacheState.VerifiedFsync,
            "W5 K3 cache enters VERIFIED_FSYNC");
        Check(sm.CommitReady(true) == K3WStatus.ErrInvalidTransition, "W5 K3 cache rejects commit before atomic rename");
        Check(sm.AtomicRename(true) == K3WStatus.Ok && sm.State == K3WCacheState.AtomicRename,
            "W5 K3 cache enters ATOMIC_RENAME");
        Check(sm.CommitReady(true) == K3WStatus.Ok && sm.State == K3WCacheState.Ready && sm.HasCommittedReady && sm.ReadyCommits == 1UL,
            "W5 K3 cache commits READY gen 1");
        K3WCacheManifest good = sm.CommittedManifest.Clone();

        // Exact 309 B canonical LE layout check
        byte[] canon309;
        Check(K3WddmBatchAndCacheOracleService.SerializeManifestCanon309(good, out canon309) == K3WStatus.Ok &&
            canon309.Length == 309,
            "W5 K3 canonical manifest is exact 309 bytes");
        Check(canon309[0] == 0x4D && canon309[1] == 0x43 && canon309[2] == 0x33 && canon309[3] == 0x4B,
            "W5 K3 canonical manifest LE magic == 'K3CM' (0x4B33434D)");
        Check(canon309[308] == 1, "W5 K3 canonical manifest byte 308 == fsync_verified(1)");
        Check(K3WddmBatchAndCacheOracleService.Crc32c(canon309) == good.ManifestCrc32c,
            "W5 K3 CRC32C over 309 B matches manifest_crc32c");

        byte[] rec313;
        K3WCacheManifest decoded;
        Check(K3WddmBatchAndCacheOracleService.SerializeManifestRecord313(good, out rec313) == K3WStatus.Ok &&
            rec313.Length == 313 &&
            K3WddmBatchAndCacheOracleService.DeserializeManifestRecord313(rec313, out decoded) == K3WStatus.Ok &&
            decoded.Generation == 1UL && decoded.Key.AotTarget == "bmg_g31" && decoded.ManifestCrc32c == good.ManifestCrc32c,
            "W5 K3 313 B header record round-trips cleanly");
        byte[] tampered313 = (byte[])rec313.Clone();
        tampered313[120] ^= 0x01;
        Check(K3WddmBatchAndCacheOracleService.DeserializeManifestRecord313(tampered313, out decoded) == K3WStatus.ErrCacheCorruptManifest,
            "W5 K3 313 B header rejects 1-bit tamper");

        // Valid load passes
        K3WKeyDiffMask diff;
        Check(sm.ValidateLoadedManifest(good, key, payload, out diff) == K3WStatus.Ok && diff == K3WKeyDiffMask.None,
            "W5 K3 ValidateLoadedManifest accepts exact match");

        // Stale gen + 7 quarantine scenarios preserving last-good manifest (gen 1)
        Check(sm.BeginStaging(key, 64UL, 1UL) == K3WStatus.ErrCacheGenerationStale, "W5 K3 rejects duplicate gen 1");
        Check(sm.BeginStaging(key, 64UL, 2UL) == K3WStatus.Ok && sm.StageChunk(payload, 0, 32) == K3WStatus.Ok &&
            sm.VerifyAndFsync(true, 32UL, payloadCrc) == K3WStatus.ErrCachePartialPayload &&
            sm.State == K3WCacheState.Quarantined && sm.HasCommittedReady && sm.CommittedManifest.Generation == 1UL,
            "W5 K3 partial write quarantines while preserving gen 1");

        Check(sm.BeginStaging(key, 10UL, 3UL) == K3WStatus.Ok &&
            sm.StageChunk(payload, 0, 11) == K3WStatus.ErrCacheSizeInvalid && sm.State == K3WCacheState.Quarantined,
            "W5 K3 chunk overflow quarantines");

        Check(sm.BeginStaging(key, 64UL, 4UL) == K3WStatus.Ok && sm.StageChunk(payload) == K3WStatus.Ok &&
            sm.VerifyAndFsync(false, 64UL, payloadCrc) == K3WStatus.ErrCacheFsyncFailed && sm.State == K3WCacheState.Quarantined,
            "W5 K3 fsync failure quarantines");

        Check(sm.BeginStaging(key, 64UL, 5UL) == K3WStatus.Ok && sm.StageChunk(payload) == K3WStatus.Ok &&
            sm.VerifyAndFsync(true, 64UL, payloadCrc ^ 1u) == K3WStatus.ErrCacheCorruptPayload && sm.State == K3WCacheState.Quarantined,
            "W5 K3 readback CRC mismatch quarantines");

        Check(sm.BeginStaging(key, 64UL, 6UL) == K3WStatus.Ok && sm.StageChunk(payload) == K3WStatus.Ok &&
            sm.VerifyAndFsync(true, 64UL, payloadCrc) == K3WStatus.Ok &&
            sm.AtomicRename(false) == K3WStatus.ErrCacheRenameFailed && sm.State == K3WCacheState.Quarantined,
            "W5 K3 rename failure quarantines");

        Check(sm.BeginStaging(key, 64UL, 7UL) == K3WStatus.Ok && sm.StageChunk(payload) == K3WStatus.Ok &&
            sm.VerifyAndFsync(true, 64UL, payloadCrc) == K3WStatus.Ok && sm.AtomicRename(true) == K3WStatus.Ok &&
            sm.CommitReady(false) == K3WStatus.ErrCacheDirFsyncFailed && sm.State == K3WCacheState.Quarantined,
            "W5 K3 dir-fsync failure quarantines");

        Check(sm.BeginStaging(key, 64UL, 8UL) == K3WStatus.Ok && sm.StageChunk(payload, 0, 12) == K3WStatus.Ok &&
            sm.AbortOrCrash() == K3WStatus.ErrCachePartialPayload && sm.State == K3WCacheState.Quarantined &&
            sm.QuarantinedCount == 7UL,
            "W5 K3 mid-staging crash quarantines (count=7)");

        // All 9 key mismatch bits + magic/schema/unfsynced/corrupt manifest/partial/corrupt payload (15 rejected loads)
        Action<Action<K3WCacheKey>, K3WKeyDiffMask, string> checkMismatch = (mut, expectedMask, label) => {
            K3WCacheKey mk = key.Clone();
            mut(mk);
            K3WKeyDiffMask dm;
            K3WStatus st = sm.ValidateLoadedManifest(good, mk, payload, out dm);
            Check(st == K3WStatus.ErrCacheKeyMismatch && dm == expectedMask, "W5 K3 cache key mismatch: " + label);
        };
        checkMismatch(k => k.DriverVersion = "32.0.101.9999", K3WKeyDiffMask.DriverVer, "driver_version");
        checkMismatch(k => k.NeoVersion = "26.45.00000.1", K3WKeyDiffMask.NeoVer, "neo_version");
        checkMismatch(k => k.DeviceId = 0xE20Bu, K3WKeyDiffMask.DeviceId, "device_id");
        checkMismatch(k => k.DeviceVendorId = 0x10DEu, K3WKeyDiffMask.VendorId, "vendor_id");
        checkMismatch(k => k.DeviceStepping = 0x05u, K3WKeyDiffMask.Stepping, "stepping");
        checkMismatch(k => k.IgcBuildHash ^= 1UL, K3WKeyDiffMask.IgcHash, "igc_build_hash");
        checkMismatch(k => k.KernelSha256[31] ^= 0x80, K3WKeyDiffMask.KernelSha256, "kernel_sha256");
        checkMismatch(k => k.BuildFlags = "-cl-std=CL3.0", K3WKeyDiffMask.BuildFlags, "build_flags");
        checkMismatch(k => k.AotTarget = "bmg_g21", K3WKeyDiffMask.AotTarget, "aot_target");

        K3WCacheManifest bm = good.Clone(); bm.Magic ^= 1u;
        Check(sm.ValidateLoadedManifest(bm, key, payload, out diff) == K3WStatus.ErrCacheBadMagic, "W5 K3 rejects bad magic");
        bm = good.Clone(); bm.SchemaVersion = 2u;
        Check(sm.ValidateLoadedManifest(bm, key, payload, out diff) == K3WStatus.ErrCacheSchemaMismatch && diff == K3WKeyDiffMask.Schema,
            "W5 K3 rejects schema mismatch");
        bm = good.Clone(); bm.FsyncVerified = false;
        Check(sm.ValidateLoadedManifest(bm, key, payload, out diff) == K3WStatus.ErrCacheUnsynced, "W5 K3 rejects unfsynced manifest");
        bm = good.Clone(); bm.Generation += 1UL;
        Check(sm.ValidateLoadedManifest(bm, key, payload, out diff) == K3WStatus.ErrCacheCorruptManifest, "W5 K3 rejects corrupt manifest CRC");
        byte[] shortPayload = payload.Take(payload.Length - 1).ToArray();
        Check(sm.ValidateLoadedManifest(good, key, shortPayload, out diff) == K3WStatus.ErrCachePartialPayload, "W5 K3 rejects partial payload");
        byte[] flipped = (byte[])payload.Clone(); flipped[17] ^= 0x04;
        Check(sm.ValidateLoadedManifest(good, key, flipped, out diff) == K3WStatus.ErrCacheCorruptPayload, "W5 K3 rejects corrupt payload");
        Check(sm.RejectedLoads == 15UL, "W5 K3 rejected_loads == 15");

        // Re-stage with strictly higher generation 9 commits READY
        Check(sm.BeginStaging(key, 64UL, 9UL) == K3WStatus.Ok && sm.StageChunk(payload) == K3WStatus.Ok &&
            sm.VerifyAndFsync(true, 64UL, payloadCrc) == K3WStatus.Ok && sm.AtomicRename(true) == K3WStatus.Ok &&
            sm.CommitReady(true) == K3WStatus.Ok && sm.State == K3WCacheState.Ready &&
            sm.ReadyCommits == 2UL && sm.CommittedManifest.Generation == 9UL && sm.QuarantinedCount == 22UL,
            "W5 K3 re-stage gen 9 recovers from quarantine to READY (quarantined=22)");
    }

    static void CheckTrackW5K3AtomicDiskCommitAndRollback()
    {
        string tmp = W5NewTempDir("cache-atomic");
        try {
            var sm = new K3WCacheStateMachine();
            sm.Init();
            K3WCacheKey key = W5MakeValidCacheKey();
            byte[] v1 = Encoding.UTF8.GetBytes("native-binary-v1-bmg-g31");
            byte[] v2 = Encoding.UTF8.GetBytes("native-binary-v2-bmg-g31-updated");

            K3WAtomicFileCommitResult r1 = K3WddmBatchAndCacheOracleService.AtomicWriteCacheBundle(sm, tmp, "k3_kernel.bin", key, v1, 1UL);
            Check(r1.Succeeded && r1.Status == K3WStatus.Ok && r1.State == K3WCacheState.Ready && File.Exists(r1.TargetPath) && !File.Exists(r1.TempPath),
                "W5 K3 atomic disk commit gen 1 writes target and removes temp file");

            byte[] onDisk = File.ReadAllBytes(r1.TargetPath);
            Check(onDisk.Length == 313 + v1.Length, "W5 K3 atomic disk file size == 313 + payload");

            // Stale generation fails without clobbering gen 1 on disk
            K3WAtomicFileCommitResult rBad = K3WddmBatchAndCacheOracleService.AtomicWriteCacheBundle(sm, tmp, "k3_kernel.bin", key, v2, 1UL);
            Check(!rBad.Succeeded && rBad.Status == K3WStatus.ErrCacheGenerationStale && File.ReadAllBytes(r1.TargetPath).Length == onDisk.Length,
                "W5 K3 stale atomic write preserves gen 1 file intact");

            // Unsafe entry name rejected fail-closed
            K3WAtomicFileCommitResult rUnsafe = K3WddmBatchAndCacheOracleService.AtomicWriteCacheBundle(sm, tmp, "../escape.bin", key, v2, 2UL);
            Check(!rUnsafe.Succeeded && rUnsafe.Status == K3WStatus.ErrInvalidKey,
                "W5 K3 atomic write rejects path-traversal filename");

            // Valid gen 2 atomically replaces gen 1
            K3WAtomicFileCommitResult r2 = K3WddmBatchAndCacheOracleService.AtomicWriteCacheBundle(sm, tmp, "k3_kernel.bin", key, v2, 2UL);
            Check(r2.Succeeded && r2.CommittedManifest.Generation == 2UL &&
                File.ReadAllBytes(r2.TargetPath).Length == 313 + v2.Length,
                "W5 K3 atomic disk commit gen 2 replaces target atomically");
        } finally {
            W5SafeDeleteDir(tmp);
        }
    }

    static void CheckTrackW5K3CommitFormulaAndOverflow()
    {
        ulong outVal;
        bool sweepOk = true;
        for (ulong s = 0UL; s <= 10000UL; s++) {
            if (K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(s, 0UL, 0UL, K3WddmConstants.WddmDefaultInterceptMib, out outVal) != K3WStatus.Ok) {
                sweepOk = false;
                break;
            }
            ulong exp = (ulong)Math.Ceiling(1.011 * (double)s) + 1000UL;
            if (outVal != exp) {
                sweepOk = false;
                break;
            }
        }
        Check(sweepOk, "W5 K3 commit formula exact match vs ceil(1.011*s)+1000 across [0..10000]");

        bool stepOk = true;
        for (ulong s = 0UL; s <= 5000000UL; s += 10000UL) {
            ulong vram = s / 2UL;
            ulong vmm = s - vram;
            ulong hpc = (s / 1000UL) % 4096UL;
            if (K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(vram, vmm, hpc, 1000UL, out outVal) != K3WStatus.Ok) {
                stepOk = false;
                break;
            }
            ulong exp = (ulong)Math.Ceiling(1.011 * (double)(vram + vmm)) + hpc + 1000UL;
            if (outVal != exp) {
                stepOk = false;
                break;
            }
        }
        Check(stepOk, "W5 K3 commit formula exact match up to 5M MiB with VMM+HPC");

        bool pow2Ok = true;
        for (int p = 0; p <= 44; p++) {
            ulong v = 1UL << p;
            if (K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(v, 0UL, 512UL, 1000UL, out outVal) != K3WStatus.Ok) {
                pow2Ok = false;
                break;
            }
            ulong exp = (ulong)Math.Ceiling(1.011 * (double)v) + 512UL + 1000UL;
            if (outVal != exp) {
                pow2Ok = false;
                break;
            }
        }
        Check(pow2Ok, "W5 K3 commit formula exact match for powers of two 2^0..2^44 MiB");

        // Dell T2 Round-6 case: 12288 + 2048 = 14336 -> ceil(14493.696) = 14494 + 512 + 1000 = 16006
        Check(K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(12288UL, 2048UL, 512UL, 1000UL, out outVal) == K3WStatus.Ok && outVal == 16006UL,
            "W5 K3 Dell T2 Round-6 calibrated commit == 16006 MiB");

        // Overflow guards
        Check(K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(ulong.MaxValue, 1UL, 0UL, 1000UL, out outVal) == K3WStatus.ErrOverflow,
            "W5 K3 commit overflow guard on vram+vmm");
        Check(K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(ulong.MaxValue, 0UL, 0UL, 1000UL, out outVal) == K3WStatus.ErrOverflow,
            "W5 K3 commit overflow guard on scale");
        Check(K3WddmBatchAndCacheOracleService.PredictWddmCommitMib(100UL, 0UL, ulong.MaxValue - 100UL, 1UL, out outVal) == K3WStatus.ErrOverflow,
            "W5 K3 commit overflow guard on +intercept");
        Check(K3WddmBatchAndCacheOracleService.MulPermilleCeilU64(ulong.MaxValue, 1011u, out outVal) == K3WStatus.ErrOverflow,
            "W5 K3 MulPermilleCeilU64 overflow at 1011 permille");
        Check(K3WddmBatchAndCacheOracleService.MulPermilleCeilU64(ulong.MaxValue, 220u, out outVal) == K3WStatus.Ok &&
            outVal == 4058283696216101356UL,
            "W5 K3 MulPermilleCeilU64 exact 128-bit-free value at ulong.MaxValue * 220 permille");
    }

    static void CheckTrackW5K3HostPinBounceAndTraps()
    {
        K3WHostPinBudgetResult p16 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(16384UL, 10240UL, 0UL);
        Check(p16.Status == K3WStatus.Ok && p16.ReserveMib == 12288UL && p16.RawMib == 4096UL &&
            p16.MaxBudgetMib == 4096UL && p16.ClampedMib == 4096UL && p16.Capped4g,
            "W5 K3 16 GiB RAM HostPinBudget capped at 4096 MiB");
        Check(K3WddmBatchAndCacheOracleService.CheckHostPinRequestMib(16384UL, 0UL, 4096UL) == K3WStatus.Ok &&
            K3WddmBatchAndCacheOracleService.CheckHostPinRequestMib(16384UL, 0UL, 4097UL) == K3WStatus.ErrPinBudgetExceeded,
            "W5 K3 16 GiB RAM allows 4096 MiB and rejects 4097 MiB");

        K3WHostPinBudgetResult p155 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(15872UL, 8192UL, 0UL);
        Check(p155.MaxBudgetMib == 3072UL && p155.ClampedMib == 3072UL && p155.Capped4g,
            "W5 K3 15.5 GiB RAM (Dell T2) HostPinBudget == 3072 MiB");

        K3WHostPinBudgetResult p12 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(12288UL, 2048UL, 0UL);
        Check(p12.MaxBudgetMib == 0UL && p12.ClampedMib == 0UL, "W5 K3 12 GiB RAM HostPinBudget == 0 MiB");

        K3WHostPinBudgetResult p32 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(32768UL, 65536UL, 16384UL);
        Check(p32.ReserveMib == 12288UL && p32.RawMib == 20480UL && p32.MaxBudgetMib == 16384UL && !p32.Capped4g,
            "W5 K3 32 GiB RAM respects desktop cap 16384 MiB");

        K3WHostPinBudgetResult p64 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(65536UL, 65536UL, 0UL);
        Check(p64.RawMib == 50176UL, "W5 K3 64 GiB RAM raw HostPinBudget == 50176 MiB");

        K3WHostPinBudgetResult p128 = K3WddmBatchAndCacheOracleService.ComputeHostPinBudgetMib(131072UL, 131072UL, 0UL);
        Check(p128.RawMib == 101376UL, "W5 K3 128 GiB RAM raw HostPinBudget == 101376 MiB");

        // 2x moe_wave bounce ring sizing
        K3WMoeBouncePlan bounce;
        Check(K3WddmBatchAndCacheOracleService.ComputeMoeBounceRing(8UL, 16UL * K3WddmConstants.BytesPerMib, 4096UL, out bounce) == K3WStatus.Ok &&
            bounce.WaveBytes == 128UL * K3WddmConstants.BytesPerMib &&
            bounce.RingBytesAligned4k == 256UL * K3WddmConstants.BytesPerMib &&
            bounce.RingMibCeil == 256UL && bounce.FitsPinBudget && !bounce.ExceedsSlabCap2g,
            "W5 K3 2x moe_wave bounce ring sizing exact (256 MiB, 4K aligned)");
        Check(K3WddmBatchAndCacheOracleService.ComputeMoeBounceRing(8UL, 1025UL, 4096UL, out bounce) == K3WStatus.Ok &&
            (bounce.RingBytesAligned4k % 4096UL) == 0UL && bounce.RingBytesAligned4k == 20480UL,
            "W5 K3 2x moe_wave bounce ring rounds up to 4 KiB page boundary");
        Check(K3WddmBatchAndCacheOracleService.ComputeMoeBounceRing(128UL, 16UL * K3WddmConstants.BytesPerMib, 1024UL, out bounce) == K3WStatus.Ok &&
            !bounce.FitsPinBudget && bounce.ExceedsSlabCap2g,
            "W5 K3 oversized 2x moe_wave bounce ring flags pin budget + 2 GiB slab cap");
        Check(K3WddmBatchAndCacheOracleService.ComputeMoeBounceRing(ulong.MaxValue, 2UL, 4096UL, out bounce) == K3WStatus.ErrOverflow,
            "W5 K3 bounce ring rejects wave multiplication overflow");

        // Traps #6, #7, #8, #10 & spin cap helpers
        Check(K3WddmBatchAndCacheOracleService.CheckWddmGpuSpinCapNs(true, 49999999UL) == K3WStatus.Ok &&
            K3WddmBatchAndCacheOracleService.CheckWddmGpuSpinCapNs(true, 50000000UL) == K3WStatus.ErrWddmSpinCapExceeded &&
            K3WddmBatchAndCacheOracleService.CheckWddmGpuSpinCapNs(true, 0UL) == K3WStatus.ErrWddmSpinCapExceeded &&
            K3WddmBatchAndCacheOracleService.CheckWddmGpuSpinCapNs(false, 100000000UL) == K3WStatus.Ok,
            "W5 K3 WDDM <50ms GPU spin cap enforced strictly on Windows");
        Check(K3WddmBatchAndCacheOracleService.CheckVmmIpcMix(true, true) == K3WStatus.ErrVmmIpcMixForbidden &&
            K3WddmBatchAndCacheOracleService.CheckVmmIpcMix(true, false) == K3WStatus.Ok,
            "W5 K3 Trap #6 rejects VMM expandable + IPC AllReduce mix");
        Check(K3WddmBatchAndCacheOracleService.CheckCacheEnvPolicy(true, true, true, true) == K3WStatus.ErrSyclCachePolicyUnsafe &&
            K3WddmBatchAndCacheOracleService.CheckCacheEnvPolicy(false, false, true, false) == K3WStatus.ErrInvalidConfig &&
            K3WddmBatchAndCacheOracleService.CheckCacheEnvPolicy(true, false, true, true) == K3WStatus.Ok,
            "W5 K3 Trap #7 SYCL_CACHE_PERSISTENT & NEO_CACHE_DIR policy checks");

        // Full guard report triggering all expected warning flags
        var dirty = new K3WWddmGuardInput {
            IsWindows = true,
            VramMib = 12288UL,
            VmmReservedVaMib = 2048UL,
            HpcBudgetMib = 512UL,
            InterceptMib = K3WddmConstants.WddmLegacyInterceptMib,
            RamTotalMib = 15872UL,
            MissingExpertMib = 8192UL,
            RequestedPinMib = 4096UL,
            StagingSlabMib = 3072UL,
            MaxActiveExpertsPerLayer = 8UL,
            MaxExpertBytes = 16UL * K3WddmConstants.BytesPerMib,
            GpuSpinCapNs = 60000000UL,
            BatchLimit = 1u,
            IsVmmExpandable = true,
            UsedForIpcAllreduce = true,
            IsL0V2UrOrReadonlyFs = true,
            SyclCachePersistent = true,
            NeoCachePersistent = true,
            HasNeoCacheDir = false,
            AspmAc0x2Detected = true,
            DxgiAvailable = true,
            DxgiUsageMib = 11500UL,
            DxgiBudgetMib = 11000UL,
            PdhAvailable = true,
            PdhGpuCommittedMib = 17000UL,
            PerfinfoAvailable = true,
            PerfinfoCommitTotalMib = 19000UL,
            PerfinfoCommitLimitMib = 20000UL
        };
        K3WWddmGuardReport rep;
        Check(K3WddmBatchAndCacheOracleService.EvaluateWddmGuard(dirty, out rep) == K3WStatus.Ok,
            "W5 K3 EvaluateWddmGuard succeeds on dirty input");
        Check((rep.Warnings & K3WWddmWarnings.InterceptBelowCalibrated) != 0 &&
            (rep.Warnings & K3WWddmWarnings.VmmReserveHigh) != 0 &&
            (rep.Warnings & K3WWddmWarnings.HostPinCapped4g) != 0 &&
            (rep.Warnings & K3WWddmWarnings.PinExceedsBudget) != 0 &&
            (rep.Warnings & K3WWddmWarnings.PagefileAutogrow) != 0 &&
            (rep.Warnings & K3WWddmWarnings.StagingSlabTooLarge) != 0 &&
            (rep.Warnings & K3WWddmWarnings.SpinCapExceeded) != 0 &&
            (rep.Warnings & K3WWddmWarnings.Win11Unbatched0xD1) != 0 &&
            (rep.Warnings & K3WWddmWarnings.VmmIpcMix) != 0 &&
            (rep.Warnings & K3WWddmWarnings.SyclCachePersistentRisk) != 0 &&
            (rep.Warnings & K3WWddmWarnings.NeoCacheDirMissing) != 0 &&
            (rep.Warnings & K3WWddmWarnings.AspmAc0x2Whea17) != 0 &&
            (rep.Warnings & K3WWddmWarnings.DxgiBudgetExceeded) != 0 &&
            (rep.Warnings & K3WWddmWarnings.PdhCommitExceedsPred) != 0 &&
            (rep.Warnings & K3WWddmWarnings.CommitRatioHigh) != 0 &&
            (rep.Warnings & K3WWddmWarnings.CommitLimitWithStep) == 0,
            "W5 K3 EvaluateWddmGuard sets exact warning mask incl. Traps #6/#7/#8/#10");

        // Clean Win11 32 GiB desktop profile -> zero warnings
        var clean = new K3WWddmGuardInput {
            IsWindows = true,
            VramMib = 12288UL,
            VmmReservedVaMib = 512UL,
            HpcBudgetMib = 256UL,
            InterceptMib = 0UL,
            RamTotalMib = 32768UL,
            MissingExpertMib = 8192UL,
            WddmDesktopCapMib = 14336UL,
            RequestedPinMib = 4096UL,
            StagingSlabMib = 256UL,
            MaxActiveExpertsPerLayer = 8UL,
            MaxExpertBytes = 8UL * K3WddmConstants.BytesPerMib,
            GpuSpinCapNs = 40000000UL,
            BatchLimit = 64u,
            NeoCachePersistent = true,
            HasNeoCacheDir = true
        };
        Check(K3WddmBatchAndCacheOracleService.EvaluateWddmGuard(clean, out rep) == K3WStatus.Ok &&
            rep.Warnings == K3WWddmWarnings.None && rep.PredictedCommitMib == 14197UL,
            "W5 K3 clean 32 GiB Win11 profile produces zero warnings and 14197 MiB commit");

        // PF step overflow saturation
        var pfOvf = new K3WWddmGuardInput {
            IsWindows = true,
            VramMib = 1000UL,
            InterceptMib = ulong.MaxValue - 1500UL,
            PerfinfoAvailable = true,
            PerfinfoCommitLimitMib = 100000UL
        };
        Check(K3WddmBatchAndCacheOracleService.EvaluateWddmGuard(pfOvf, out rep) == K3WStatus.Ok &&
            rep.PfStepOverflow && rep.PredictedPlusPfStepMib == ulong.MaxValue &&
            (rep.Warnings & K3WWddmWarnings.PfStepOverflow) != 0 &&
            (rep.Warnings & K3WWddmWarnings.CommitLimitWithStep) != 0,
            "W5 K3 PF double-step overflow saturates cleanly and warns");
    }

    static void CheckTrackW5K3NullAndUninitGuards()
    {
        var uninitB = new K3WBatcher();
        var uninitSm = new K3WCacheStateMachine();
        uint slot;
        ulong outU64;
        uint outU32;
        K3WWddmGuardReport outRep;

        Check(K3WddmBatchAndCacheOracleService.BatcherInit(null, null) == K3WStatus.ErrNullArg, "W5 K3 null batcher init");
        Check(uninitB.AppendCmd(K3WCmdKind.Kernel, 0u, 0UL, out slot) == K3WStatus.ErrInvalidState, "W5 K3 uninit batcher append");
        Check(uninitB.TryImmAppend() == K3WStatus.ErrInvalidState, "W5 K3 uninit batcher try_imm");
        Check(uninitB.DrainBeforeImmAppend(0UL, null) == K3WStatus.ErrInvalidState, "W5 K3 uninit batcher drain");
        Check(uninitB.Flush(0UL, false) == K3WStatus.ErrInvalidState && !uninitB.IsDrained(), "W5 K3 uninit batcher flush/isDrained");
        Check(K3WddmBatchAndCacheOracleService.BatcherCmdsPerSubmitPermille(null) == 0UL, "W5 K3 null cmds/submit == 0");

        Check(uninitSm.BeginStaging(W5MakeValidCacheKey(), 16UL, 1UL) == K3WStatus.ErrInvalidState, "W5 K3 uninit cache SM begin");
        Check(K3WddmBatchAndCacheOracleService.CacheValidateKey(null) == K3WStatus.ErrNullArg, "W5 K3 null cache key");
        Check(K3WddmBatchAndCacheOracleService.CacheComputeManifestCrc32c(null, out outU32) == K3WStatus.ErrNullArg, "W5 K3 null manifest CRC");
        Check(K3WddmBatchAndCacheOracleService.EvaluateWddmGuard(null, out outRep) == K3WStatus.ErrNullArg, "W5 K3 null guard input");
        Check(K3WddmBatchAndCacheOracleService.MulPermilleCeilU64(1UL, 1000u, out outU64) == K3WStatus.Ok && outU64 == 1UL, "W5 K3 1 * 1.000 == 1");
        Check(K3WddmBatchAndCacheOracleService.StatusStr(K3WStatus.Ok) == "K3W_OK" &&
            K3WddmBatchAndCacheOracleService.SlotStateStr(K3WSlotState.Submitted) == "SUBMITTED",
            "W5 K3 status/slot string helpers exact");
    }

    // =========================================================================
    // Part 2 — M1/M11/M13/M10 Live Catalog & Watchlist Policy Oracle
    // =========================================================================

    static void CheckTrackW5M1PinnedManifestAndNegativeSuite()
    {
        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistManifest manifest = M1WatchlistCatalogOracleService.GetPinnedManifest();
        Check(manifest.Repos.Length == 34 && manifest.GithubRepos.Length == 1,
            "W5 M1 pinned manifest contains exact 34 HF repos + 1 GH repo");

        M1WatchlistManifestValidationResult mv = svc.ValidateManifest(manifest);
        Check(mv.Valid && mv.Errors.Length == 0,
            "W5 M1 full 34+1 pinned manifest validates with 0 errors: " + string.Join("; ", mv.Errors));

        // 8 negative tests matching validate_model_watchlist.py
        M1WatchlistEntry baseEntry = manifest.Repos[0];
        Action<string, Action<M1WatchlistEntry>> expectFail = (name, mutate) => {
            M1WatchlistEntry sample = baseEntry.Clone();
            mutate(sample);
            M1WatchlistValidationResult vr = svc.ValidateEntry(sample);
            Check(!vr.Valid && vr.Errors.Length > 0, "W5 M1 negative test caught: " + name);
        };

        expectFail("nc_marked_commercial_ok", e => { e.EffectiveLicense = "webAI Non-Commercial 1.0"; e.CommercialOk = true; });
        expectFail("lco_marked_ready", e => { e.RepoId = "openbmb/Foo-Q4_K_M-LCO-GGUF"; e.PresetStatus = "READY_UD35_PINNED"; });
        expectFail("us_excluded_without_regional_gate", e => { e.ExcludedTerritories = new[] { "US" }; e.PresetStatus = "LICENSE_PASS_MIT"; });
        expectFail("patched_runtime_marked_ready", e => { e.RequiresRuntimePatch = "foo.patch"; e.PresetStatus = "READY_UD35_PINNED"; });
        expectFail("bad_reasoning_default", e => { e.ReasoningEffortEnum = new[] { "xhigh", "medium", "low" }; e.ReasoningEffortDefault = "high"; });
        expectFail("bad_sha256", e => { e.Files[0].Sha256 = "deadbeef"; });
        expectFail("bad_gib_math", e => { e.Files[0].Gib = 9.9999; });
        expectFail("gguf_arch_drift", e => { e.ExpectedGgufArch = "minicpm5"; e.GgufArch = "minicpm5_moe"; });

        // Additional manifest-level negative checks: duplicate repo_id, wrong schema, swapped Qwen enums
        var dupManifest = M1WatchlistCatalogOracleService.GetPinnedManifest();
        dupManifest.Repos = dupManifest.Repos.Concat(new[] { dupManifest.Repos[0].Clone() }).ToArray();
        Check(!svc.ValidateManifest(dupManifest).Valid, "W5 M1 manifest rejects duplicate repo_id");

        var badSchema = M1WatchlistCatalogOracleService.GetPinnedManifest();
        badSchema.SchemaVersion = "bad.v0";
        Check(!svc.ValidateManifest(badSchema).Valid, "W5 M1 manifest rejects unexpected schema_version");

        var badQwen38 = M1WatchlistCatalogOracleService.GetPinnedManifest();
        badQwen38.Repos.First(r => r.RepoId == M1WatchlistConstants.Qwen38RepoId).ReasoningEffortEnum = new[] { "xhigh", "high", "low" };
        Check(!svc.ValidateManifest(badQwen38).Valid, "W5 M1 manifest rejects Qwen3.8 listing 'high'");

        var badQwen4 = M1WatchlistCatalogOracleService.GetPinnedManifest();
        badQwen4.Repos.First(r => r.RepoId == M1WatchlistConstants.Qwen4RepoId).ReasoningEffortEnum = new[] { "xhigh", "medium", "low", "off" };
        Check(!svc.ValidateManifest(badQwen4).Valid, "W5 M1 manifest rejects Qwen4 listing 'medium'");
    }

    static void CheckTrackW5M1RegionalAndCommercialLicenses()
    {
        // MiniMax-H3 blocked in US/EU/UK/KR, allowed in JP <= $20M
        foreach (string terr in new[] { "US", "EU", "UK", "KR" }) {
            M1LicenseComplianceResult h3 = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
                M1WatchlistConstants.MiniMaxH3RepoId, terr, true, 5000000L);
            Check(!h3.Allowed && h3.RegionalBlocked, "W5 M1 MiniMax-H3 blocked in " + terr);

            M1LicenseComplianceResult h3i = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
                M1WatchlistConstants.MiniMaxH3ImageRepoId, terr, false, 0L);
            Check(!h3i.Allowed && h3i.RegionalBlocked, "W5 M1 MiniMax-H3-Image blocked in " + terr);
        }

        M1LicenseComplianceResult h3JpOk = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.MiniMaxH3RepoId, "JP", true, 20000000L);
        Check(h3JpOk.Allowed && !h3JpOk.RegionalBlocked && h3JpOk.RequiredNotices.Contains("MiniMax H3"),
            "W5 M1 MiniMax-H3 allowed in JP <= $20M with UI notice");

        M1LicenseComplianceResult h3JpOver = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.MiniMaxH3RepoId, "JP", true, 20000001L);
        Check(!h3JpOver.Allowed && h3JpOver.RequiresWrittenAuth,
            "W5 M1 MiniMax-H3 > $20M requires written auth");

        // MiniMax-H3-Image stricter $1M + hosted service rule
        M1LicenseComplianceResult h3iHosted = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.MiniMaxH3ImageRepoId, "JP", true, 100000L, isMaasOrHosted: true);
        Check(!h3iHosted.Allowed && h3iHosted.RequiresWrittenAuth,
            "W5 M1 MiniMax-H3-Image blocks 3rd-party Hosted Service without written auth");
        M1LicenseComplianceResult h3iOver1m = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.MiniMaxH3ImageRepoId, "JP", true, 1500000L);
        Check(!h3iOver1m.Allowed && h3iOver1m.RequiresWrittenAuth,
            "W5 M1 MiniMax-H3-Image requires written auth > $1M/yr");

        // CRITICAL CATCH #1: MiniMax-M3.1-Flash has NO US/EU/UK/KR ban!
        foreach (string terr in new[] { "US", "EU", "UK", "KR", "JP" }) {
            M1LicenseComplianceResult m31 = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
                M1WatchlistConstants.MiniMaxM31FlashRepoId, terr, true, 5000000L);
            Check(m31.Allowed && !m31.RegionalBlocked && m31.RequiresEmailNotice &&
                m31.RequiredNotices.Contains(M1WatchlistConstants.MiniMaxM31Notice) &&
                m31.RequiredNotices.Any(n => n.Contains(M1WatchlistConstants.MiniMaxM31NoticeEmail)),
                "W5 M1 MiniMax-M3.1-Flash ALLOWED in " + terr + " <= $20M with UI notice + email notice");
        }
        M1LicenseComplianceResult m31Over = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.MiniMaxM31FlashRepoId, "US", true, 25000000L);
        Check(!m31Over.Allowed && !m31Over.RegionalBlocked && m31Over.RequiresWrittenAuth,
            "W5 M1 MiniMax-M3.1-Flash > $20M requires written auth (still not regional blocked)");

        // NemoChonk $1B / MaaS, Hy4.1-Flash $50M / 100M MAU, LTX-2.5 gated=auto / $10M ARR / OFAC / competing product
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.NemoChonkNanoGgufRepoId, "US", true, 500000000L, isMaasOrHosted: true).Allowed,
            "W5 M1 NemoChonk-Nano MaaS requires commercial license");
        Check(M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.NemoChonkFlashGgufRepoId, "US", true, 900000000L, isMaasOrHosted: false).Allowed,
            "W5 M1 NemoChonk-Flash non-MaaS <= $1B allowed");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.NemoChonkFlashGgufRepoId, "US", true, 1500000000L, isMaasOrHosted: false).Allowed,
            "W5 M1 NemoChonk-Flash > $1B requires commercial license");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Hy41FlashRepoId, "US", true, 60000000L, isMaasOrHosted: true).Allowed &&
            M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
                M1WatchlistConstants.Hy41FlashRepoId, "US", true, 60000000L, isMaasOrHosted: false).Allowed,
            "W5 M1 Hy4.1-Flash MaaS >$50M gated while internal exempt");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Hy41FlashRepoId, "US", true, 1000000L, isMaasOrHosted: true, monthlyActiveUsers: 120000000L).Allowed,
            "W5 M1 Hy4.1-Flash MaaS >100M MAU gated");

        M1LicenseComplianceResult ltxOk = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Ltx25RepoId, "US", true, 5000000L);
        Check(ltxOk.Allowed && ltxOk.GatedAutoAuthRequired, "W5 M1 LTX-2.5 <$10M allowed with gated=auto warning");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Ltx25RepoId, "US", true, 10000000L).Allowed, "W5 M1 LTX-2.5 >=$10M blocked without paid agreement");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Ltx25RepoId, "OFAC_SANCTIONED", false, 0L).Allowed, "W5 M1 LTX-2.5 blocks OFAC_SANCTIONED");
        Check(!M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Ltx25RepoId, "US", true, 1000L, isCompetingProduct: true).Allowed, "W5 M1 LTX-2.5 blocks competing product");

        // Parakeet-Air NC block vs CC-BY-4.0 alternative
        M1LicenseComplianceResult airComm = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.ParakeetAirRepoId, "US", true, 0L);
        Check(!airComm.Allowed && airComm.NonCommercialBlocked && airComm.RecommendedAlternativeRepoId == M1WatchlistConstants.ParakeetTdtRepoId,
            "W5 M1 Parakeet-Air blocked for commercial use and recommends parakeet-tdt-0.6b-v3-gguf");
        M1LicenseComplianceResult airNonComm = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.ParakeetAirRepoId, "US", false, 0L);
        Check(airNonComm.Allowed && airNonComm.NonCommercialBlocked,
            "W5 M1 Parakeet-Air flags NonCommercialBlocked even for non-commercial query");

        // Entry validation rejects MiniMax-M3.1-Flash if mistakenly tagged with US exclusion
        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistEntry badM31 = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.MiniMaxM31FlashRepoId).Clone();
        badM31.ExcludedTerritories = new[] { "US", "EU", "UK", "KR" };
        badM31.PresetStatus = "REGIONAL_GATE_EU_UK_KR_US";
        Check(!svc.ValidateEntry(badM31).Valid, "W5 M1 ValidateEntry rejects bogus US/EU/UK/KR block on MiniMax-M3.1-Flash");

        M1WatchlistEntry badM31Notice = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.MiniMaxM31FlashRepoId).Clone();
        badM31Notice.MandatoryUiNotice = "";
        Check(!svc.ValidateEntry(badM31Notice).Valid, "W5 M1 ValidateEntry rejects MiniMax-M3.1-Flash missing UI credit notice");
    }

    static void CheckTrackW5M1QuantMtpAndReasoningEffort()
    {
        // Catch #2: UD3.5 only on Qwen4-35B-A3B, NOT Qwen3.8-27B
        Check(M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen4RepoId, "UD3.5", null, null, null, null).Valid,
            "W5 M1 Qwen4-35B-A3B accepts UD3.5");
        Check(!M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen4RepoId, "UD3.1", null, null, null, null).Valid,
            "W5 M1 Qwen4-35B-A3B rejects stale UD3.1");
        Check(M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen38RepoId, "UD3.1", null, null, null, null).Valid,
            "W5 M1 Qwen3.8-27B accepts UD3.1");
        Check(!M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen38RepoId, "UD3.5", null, null, null, null).Valid,
            "W5 M1 Qwen3.8-27B rejects premature UD3.5 claim");

        // MTP Q4_0 exact size: 1,369,590,656 B (1.2755 GiB / 1.3696 GB), NOT 0.682 GB
        M1QuantPinCheckResult mtpOk = M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen38RepoId, "UD3.1", M1WatchlistConstants.Qwen38MtpFileName,
            M1WatchlistConstants.Qwen38MtpBytes, M1WatchlistConstants.Qwen38MtpGib, M1WatchlistConstants.Qwen38MtpGbSi);
        Check(mtpOk.Valid, "W5 M1 Qwen3.8 MTP Q4_0 accepts exact 1,369,590,656 B / 1.2755 GiB / 1.3696 GB");

        M1QuantPinCheckResult mtpStale = M1WatchlistCatalogOracleService.EvaluateQuantAndMtpMetadata(
            M1WatchlistConstants.Qwen38RepoId, "UD3.1", M1WatchlistConstants.Qwen38MtpFileName,
            682000000L, 0.6352, 0.682);
        Check(!mtpStale.Valid && mtpStale.Errors.Any(e => e.Contains("0.682")),
            "W5 M1 Qwen3.8 MTP Q4_0 rejects stale 0.682 GB pin");

        // Shared Engram PLE shard 2 check across Qwen4 UD-IQ2_XS / UD-IQ3_S / UD-Q4_K_XL
        M1WatchlistEntry q4 = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.Qwen4RepoId);
        int sharedCount = q4.Files.Count(f => f.Bytes == M1WatchlistConstants.Qwen4SharedPleShard2Bytes &&
            f.Sha256 == M1WatchlistConstants.Qwen4SharedPleShard2Sha256);
        Check(sharedCount == 3, "W5 M1 Qwen4 pins byte-identical shared Engram PLE shard 2 across 3 quants");

        // Catch #3: Exact reasoning_effort enums
        foreach (string eff in new[] { "xhigh", "medium", "low" }) {
            Check(M1WatchlistCatalogOracleService.ValidateReasoningEffort(M1WatchlistConstants.Qwen38RepoId, eff).Allowed,
                "W5 M1 Qwen3.8 allows reasoning_effort=" + eff);
        }
        Check(!M1WatchlistCatalogOracleService.ValidateReasoningEffort(M1WatchlistConstants.Qwen38RepoId, "high").Allowed &&
            !M1WatchlistCatalogOracleService.ValidateReasoningEffort(M1WatchlistConstants.Qwen38RepoId, "off").Allowed,
            "W5 M1 Qwen3.8 rejects 'high' and 'off'");

        foreach (string eff in new[] { "xhigh", "high", "low", "off" }) {
            Check(M1WatchlistCatalogOracleService.ValidateReasoningEffort(M1WatchlistConstants.Qwen4RepoId, eff).Allowed,
                "W5 M1 Qwen4 allows reasoning_effort=" + eff);
        }
        Check(!M1WatchlistCatalogOracleService.ValidateReasoningEffort(M1WatchlistConstants.Qwen4RepoId, "medium").Allowed,
            "W5 M1 Qwen4 rejects 'medium'");

        // Entry option enforces RequestedReasoningEffort
        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistEntry q38 = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.Qwen38RepoId);
        Check(!svc.ValidateEntry(q38, new M1WatchlistValidationOptions { RequestedReasoningEffort = "high" }).Valid,
            "W5 M1 ValidateEntry rejects RequestedReasoningEffort='high' on Qwen3.8-27B");
        Check(!svc.ValidateEntry(q4, new M1WatchlistValidationOptions { RequestedReasoningEffort = "medium" }).Valid,
            "W5 M1 ValidateEntry rejects RequestedReasoningEffort='medium' on Qwen4-35B-A3B");
        Check(svc.ValidateEntry(q4, new M1WatchlistValidationOptions { RequestedReasoningEffort = "off" }).Valid,
            "W5 M1 ValidateEntry allows RequestedReasoningEffort='off' on Qwen4-35B-A3B");
    }

    static void CheckTrackW5M1ArchKeysAndRuntimePatches()
    {
        // MiniCPM5-15B-A2.5B -> minicpm5_moe (NOT minicpm5!)
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey("openbmb/MiniCPM5-15B-A2.5B-GGUF", "minicpm5_moe").Valid &&
            M1WatchlistCatalogOracleService.ValidateArchitectureKey("OpenBMB/MiniCPM5-15B-A2.5B-GGUF", "minicpm5_moe").RepoId == "openbmb/MiniCPM5-15B-A2.5B-GGUF",
            "W5 M1 MiniCPM5 accepts minicpm5_moe and normalizes org casing");
        M1ArchCheckResult badCpm = M1WatchlistCatalogOracleService.ValidateArchitectureKey("openbmb/MiniCPM5-15B-A2.5B-GGUF", "minicpm5");
        Check(!badCpm.Valid && badCpm.ErrorMessage.Contains("minicpm5_moe"),
            "W5 M1 MiniCPM5 rejects stale 'minicpm5' arch key");
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey(M1WatchlistConstants.MiniCpm5DsparkRepoId, "dflash").Valid &&
            !M1WatchlistCatalogOracleService.ValidateArchitectureKey(M1WatchlistConstants.MiniCpm5DsparkRepoId, "minicpm5_moe").Valid,
            "W5 M1 MiniCPM5 DSpark requires 'dflash' arch key");

        // Cohere Transcribe 2.0: 3 distinct incompatible arch keys
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey("handy-computer/cohere-transcribe-2.0-gguf", "cohere_v2").Valid &&
            !M1WatchlistCatalogOracleService.ValidateArchitectureKey("handy-computer/cohere-transcribe-2.0-gguf", "cohere_asr_v2").Valid,
            "W5 M1 handy-computer Cohere requires cohere_v2 only");
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey("ggml-org/cohere-transcribe-2.0-GGUF", "cohere_asr_v2").Valid &&
            !M1WatchlistCatalogOracleService.ValidateArchitectureKey("ggml-org/cohere-transcribe-2.0-GGUF", "cohere_v2").Valid,
            "W5 M1 ggml-org Cohere requires cohere_asr_v2 only");
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey("cstr/cohere-transcribe-2.0-nano-GGUF", "cohere-transcribe-v2").Valid &&
            !M1WatchlistCatalogOracleService.ValidateArchitectureKey("cstr/cohere-transcribe-2.0-nano-GGUF", "cohere_v2").Valid,
            "W5 M1 cstr Cohere nano requires cohere-transcribe-v2 only");

        // LoyalAI/loyal-6gb explicit-post Hadamard patch requirement
        M1ArchCheckResult loyal = M1WatchlistCatalogOracleService.ValidateArchitectureKey(M1WatchlistConstants.Loyal6gbRepoId, "qwen35");
        Check(loyal.Valid && loyal.RequiresRuntimePatch && loyal.RuntimeNote.Contains("explicit-post"),
            "W5 M1 loyal-6gb flags explicit-post Hadamard patch requirement");

        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistEntry loyalReady = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.Loyal6gbRepoId).Clone();
        loyalReady.PresetStatus = "READY_STOCK";
        Check(!svc.ValidateEntry(loyalReady).Valid, "W5 M1 loyal-6gb cannot be marked READY_*");
        M1WatchlistEntry loyalNoPatch = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.Loyal6gbRepoId).Clone();
        loyalNoPatch.RequiresRuntimePatch = null;
        Check(!svc.ValidateEntry(loyalNoPatch).Valid, "W5 M1 loyal-6gb fails closed if RequiresRuntimePatch stripped");

        // LLaDA3.0-Live-GUFF & GLM-5.3-Flash arch keys
        M1ArchCheckResult lladaArch = M1WatchlistCatalogOracleService.ValidateArchitectureKey(M1WatchlistConstants.LladaLiveTypoRepoId, "bailingmoe3");
        Check(lladaArch.Valid && lladaArch.RuntimeNote.Contains("llada3_live_audio") && lladaArch.RuntimeNote.Contains("llada3_live_talker"),
            "W5 M1 LLaDA3.0-Live-GUFF expects bailingmoe3 and notes custom speech graphs");
        Check(M1WatchlistCatalogOracleService.ValidateArchitectureKey("unsloth/GLM-5.3-Flash-GGUF", "glm5-next").Valid &&
            !M1WatchlistCatalogOracleService.ValidateArchitectureKey("unsloth/GLM-5.3-Flash-GGUF", "glm5_next").Valid,
            "W5 M1 GLM-5.3-Flash GGUF expects hyphenated 'glm5-next'");
    }

    static void CheckTrackW5M1ParakeetByteCollisionGuard()
    {
        // Exact collision byte size: 485,425,504 B shared by NC Parakeet-Air and CC-BY-4.0 parakeet-tdt-0.6b-v3-gguf
        M1ByteCollisionDisambiguationResult air = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes,
            M1WatchlistConstants.ParakeetAirSha256,
            M1WatchlistConstants.ParakeetAirRepoId,
            "webAI Non-Commercial License ver. 1.0");
        Check(air.Resolved && !air.AllowedCommercial && air.IsCollisionByteSize &&
            air.ErrorCode == "BLOCKED_NON_COMMERCIAL" &&
            air.RecommendedAlternativeRepoId == M1WatchlistConstants.ParakeetTdtRepoId,
            "W5 M1 485,425,504 B + Parakeet-Air SHA resolves as BLOCKED_NON_COMMERCIAL");

        M1ByteCollisionDisambiguationResult tdt = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes,
            M1WatchlistConstants.ParakeetTdtQ4Sha256,
            M1WatchlistConstants.ParakeetTdtRepoId,
            "CC-BY-4.0");
        Check(tdt.Resolved && tdt.AllowedCommercial && tdt.IsCollisionByteSize && tdt.ResolvedLicense == "CC-BY-4.0",
            "W5 M1 485,425,504 B + TDT v3 SHA resolves as CC-BY-4.0 allowed");

        // Never allow byte size alone!
        M1ByteCollisionDisambiguationResult noSha = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes, null, M1WatchlistConstants.ParakeetTdtRepoId, "CC-BY-4.0");
        Check(!noSha.Resolved && !noSha.AllowedCommercial && noSha.ErrorCode == "SHA256_REQUIRED_FOR_BYTE_COLLISION",
            "W5 M1 485,425,504 B without SHA-256 fails closed");

        // Catch spoofing: claiming CC-BY-4.0 repo while supplying NC Parakeet-Air SHA-256!
        M1ByteCollisionDisambiguationResult spoof = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes,
            M1WatchlistConstants.ParakeetAirSha256,
            M1WatchlistConstants.ParakeetTdtRepoId,
            "CC-BY-4.0");
        Check(!spoof.Resolved && !spoof.AllowedCommercial && spoof.ErrorCode == "SHA256_REPO_SPOOF_NC",
            "W5 M1 catches repo spoof when NC Parakeet-Air SHA presented as TDT v3");

        // Catch license mismatch on TDT v3 SHA
        M1ByteCollisionDisambiguationResult licMis = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes,
            M1WatchlistConstants.ParakeetTdtQ4Sha256,
            M1WatchlistConstants.ParakeetTdtRepoId,
            "Non-Commercial 1.0");
        Check(!licMis.Resolved && licMis.ErrorCode == "SHA256_LICENSE_MISMATCH",
            "W5 M1 catches license mismatch on TDT v3 SHA-256");

        // Unknown SHA at collision size fails closed
        M1ByteCollisionDisambiguationResult unk = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes,
            new string('a', 64),
            M1WatchlistConstants.ParakeetTdtRepoId,
            "CC-BY-4.0");
        Check(!unk.Resolved && !unk.AllowedCommercial && unk.ErrorCode == "UNKNOWN_SHA256_AT_COLLISION_SIZE",
            "W5 M1 unknown SHA-256 at 485,425,504 B fails closed");

        // Conflicting repo vs license without SHA
        M1ByteCollisionDisambiguationResult conflict = M1WatchlistCatalogOracleService.DisambiguateByIdentity(
            M1WatchlistConstants.ParakeetCollisionBytes, null, M1WatchlistConstants.ParakeetTdtRepoId, "webAI Non-Commercial 1.0");
        Check(!conflict.Resolved && conflict.ErrorCode == "AMBIGUOUS_COLLISION_CONFLICT",
            "W5 M1 conflicting identity fields at collision size fail closed");

        // Non-collision size still requires valid SHA-256
        Check(!M1WatchlistCatalogOracleService.DisambiguateByIdentity(123456L, "", "foo/bar", "MIT").Resolved,
            "W5 M1 non-collision artifact still requires valid SHA-256");

        // ValidateEntry also catches spoofed Parakeet-Air SHA under TDT v3 entry
        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistEntry spoofEntry = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.ParakeetTdtRepoId).Clone();
        spoofEntry.Files[0].Sha256 = M1WatchlistConstants.ParakeetAirSha256;
        Check(!svc.ValidateEntry(spoofEntry).Valid, "W5 M1 ValidateEntry rejects spoofed Parakeet-Air SHA inside TDT v3 entry");
    }

    static void CheckTrackW5M1RepoTypoNormalizationAndDrift()
    {
        M1RepoNormalizationResult lladaWrong = M1WatchlistCatalogOracleService.NormalizeAndDetectRepoTypo(M1WatchlistConstants.LladaLiveWrongRepoId);
        Check(lladaWrong.IsKnownTypoOrWrongRepo && lladaWrong.NormalizedRepoId == M1WatchlistConstants.LladaLiveTypoRepoId &&
            lladaWrong.MissingLicenseTagWarning,
            "W5 M1 detects LLaDA3.0-Live-GGUF typo and maps to live -GUFF with license warning");

        M1RepoNormalizationResult lladaRight = M1WatchlistCatalogOracleService.NormalizeAndDetectRepoTypo(M1WatchlistConstants.LladaLiveTypoRepoId);
        Check(!lladaRight.IsKnownTypoOrWrongRepo && lladaRight.MissingLicenseTagWarning &&
            lladaRight.NormalizedRepoId == M1WatchlistConstants.LladaLiveTypoRepoId,
            "W5 M1 accepts live LLaDA3.0-Live-GUFF while flagging missing card_license tag");

        M1RepoNormalizationResult m31Wrong = M1WatchlistCatalogOracleService.NormalizeAndDetectRepoTypo(M1WatchlistConstants.MiniMaxM31WrongRepoId);
        Check(m31Wrong.IsKnownTypoOrWrongRepo && m31Wrong.NormalizedRepoId == M1WatchlistConstants.MiniMaxM31FlashRepoId,
            "W5 M1 detects MiniMax-M3.1 alias and maps to -M3.1-Flash");

        M1RepoNormalizationResult nemoWrong = M1WatchlistCatalogOracleService.NormalizeAndDetectRepoTypo(M1WatchlistConstants.NemoChonkFlashUnslothWrongRepoId);
        Check(nemoWrong.IsKnownTypoOrWrongRepo && nemoWrong.NormalizedRepoId == M1WatchlistConstants.NemoChonkFlashGgufRepoId,
            "W5 M1 detects unsloth NemoChonk-Flash 401 and maps to ggml-org/");

        M1RepoNormalizationResult q38Wrong = M1WatchlistCatalogOracleService.NormalizeAndDetectRepoTypo(M1WatchlistConstants.Qwen38Ud35WrongRepoId);
        Check(q38Wrong.IsKnownTypoOrWrongRepo && q38Wrong.NormalizedRepoId == M1WatchlistConstants.Qwen38RepoId,
            "W5 M1 detects Qwen3.8-27B-UD3.5-GGUF 401 repo");

        // ValidateEntry rejects LLaDA3.0-Live-GGUF typo directly
        var svc = new M1WatchlistCatalogOracleService();
        M1WatchlistEntry badLlada = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
            .First(r => r.RepoId == M1WatchlistConstants.LladaLiveTypoRepoId).Clone();
        badLlada.RepoId = M1WatchlistConstants.LladaLiveWrongRepoId;
        Check(!svc.ValidateEntry(badLlada).Valid, "W5 M1 ValidateEntry rejects LLaDA3.0-Live-GGUF typo");

        // Drift notes on Devstral-Small-2 & Qwen3.8-Flash-Next
        M1LicenseComplianceResult devstral = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.DevstralSmall2RepoId, "US", true, 0L);
        Check(devstral.Allowed && devstral.FrontmatterDriftDetected && devstral.EffectiveLicense.Contains("Apache-2.0"),
            "W5 M1 Devstral-Small-2 flags YAML 'other' drift while confirming Apache-2.0");

        M1LicenseComplianceResult fn = M1WatchlistCatalogOracleService.EvaluateRegionalAndCommercialLicense(
            M1WatchlistConstants.Qwen38FlashNextRepoId, "US", true, 0L);
        Check(fn.Allowed && fn.EffectiveLicense.Contains("qwen-community-1.0") && fn.Warnings.Any(w => w.Contains("NOT Apache-2.0")),
            "W5 M1 Qwen3.8-Flash-Next flags qwen-community-1.0 (NOT Apache-2.0)");
    }

    // =========================================================================
    // Part 3 — ArcaneWorkbenchServices Unified Facade & Dispose Guards
    // =========================================================================

    static void CheckTrackW5WorkbenchFacadeIntegration()
    {
        string ws = W5NewTempDir("facade");
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(ws)) {
                Check(svc.WddmOracle != null && svc.WatchlistOracle != null,
                    "W5 Facade exposes WddmOracle and WatchlistOracle instances");

                // Clean K3 policy evaluation (guard + drained batcher + READY cache manifest)
                var batcher = new K3WBatcher();
                batcher.Init(K3WBatcherConfig.CreateDefault(true));
                var sm = new K3WCacheStateMachine();
                sm.Init();
                K3WCacheKey key = W5MakeValidCacheKey();
                byte[] payload = Encoding.UTF8.GetBytes("facade-test-kernel");
                uint pCrc = K3WddmBatchAndCacheOracleService.Crc32c(payload);
                sm.BeginStaging(key, (ulong)payload.Length, 1UL);
                sm.StageChunk(payload);
                sm.VerifyAndFsync(true, (ulong)payload.Length, pCrc);
                sm.AtomicRename(true);
                sm.CommitReady(true);

                K3WPolicyEvaluationResult okPol = svc.EvaluateWddmBatchAndCachePolicy(new K3WPolicyEvaluationRequest {
                    GuardInput = new K3WWddmGuardInput {
                        IsWindows = true, VramMib = 12288UL, VmmReservedVaMib = 512UL, HpcBudgetMib = 256UL,
                        RamTotalMib = 32768UL, RequestedPinMib = 4096UL, StagingSlabMib = 256UL,
                        GpuSpinCapNs = 40000000UL, BatchLimit = 64u, NeoCachePersistent = true, HasNeoCacheDir = true
                    },
                    Batcher = batcher,
                    RequireImmAppendGuard = true,
                    CacheStateMachine = sm,
                    CacheManifest = sm.CommittedManifest,
                    ExpectedCacheKey = key,
                    CachePayload = payload,
                    FailClosedOnWarnings = true
                });
                Check(okPol.Accepted && okPol.Status == K3WStatus.Ok && okPol.BatcherIsDrained &&
                    okPol.CacheStatus == K3WStatus.Ok && okPol.ToPublicJsonObject() != null,
                    "W5 Facade EvaluateWddmBatchAndCachePolicy accepts clean K3 configuration");

                // Dirty K3 policy: open recording batch + Trap #6 VMM/IPC mix -> fail closed
                uint slot;
                batcher.AppendCmd(K3WCmdKind.Kernel, 0u, 1000UL, out slot);
                K3WPolicyEvaluationResult badPol = svc.EvaluateWddmBatchAndCachePolicy(new K3WPolicyEvaluationRequest {
                    GuardInput = new K3WWddmGuardInput {
                        IsWindows = true, VramMib = 12288UL, RamTotalMib = 16384UL,
                        GpuSpinCapNs = 40000000UL, BatchLimit = 64u,
                        IsVmmExpandable = true, UsedForIpcAllreduce = true
                    },
                    Batcher = batcher,
                    RequireImmAppendGuard = true
                });
                Check(!badPol.Accepted && badPol.ImmAppendStatus == K3WStatus.ErrDrainRequired &&
                    badPol.RejectionReasons.Any(r => r.Contains("trap6:VMM_IPC_MIX_FORBIDDEN")) &&
                    badPol.RejectionReasons.Any(r => r.Contains("K3W_ERR_DRAIN_REQUIRED")),
                    "W5 Facade EvaluateWddmBatchAndCachePolicy fails closed on Trap #6 + un-drained imm append");

                // Redaction check on cache key failure / facade summary
                K3WPolicyEvaluationResult nullPol = svc.EvaluateWddmBatchAndCachePolicy(null);
                Check(!nullPol.Accepted && nullPol.Status == K3WStatus.ErrNullArg,
                    "W5 Facade EvaluateWddmBatchAndCachePolicy rejects null request fail-closed");

                // Watchlist facade: MiniMax-M3.1-Flash allowed in US with notice; MiniMax-H3 blocked in US
                M1WatchlistEntry m31 = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
                    .First(r => r.RepoId == M1WatchlistConstants.MiniMaxM31FlashRepoId);
                M1WatchlistValidationResult m31Res = svc.ValidateWatchlistCatalogEntry(m31, new M1WatchlistValidationOptions {
                    TerritoryIso2 = "US", IsCommercialUse = true, AnnualRevenueUsd = 1000000L
                });
                Check(m31Res.Valid && m31Res.CommercialAllowedInRegion && !m31Res.RegionalGateTriggered &&
                    m31Res.RequiredNotices.Contains(M1WatchlistConstants.MiniMaxM31Notice) &&
                    m31Res.ToPublicJsonObject() != null,
                    "W5 Facade ValidateWatchlistCatalogEntry allows MiniMax-M3.1-Flash in US with notice");

                M1WatchlistEntry h3 = M1WatchlistCatalogOracleService.GetPinnedManifest().Repos
                    .First(r => r.RepoId == M1WatchlistConstants.MiniMaxH3RepoId);
                M1WatchlistValidationResult h3Res = svc.ValidateWatchlistCatalogEntry(h3, new M1WatchlistValidationOptions {
                    TerritoryIso2 = "US", IsCommercialUse = true, AnnualRevenueUsd = 1000000L
                });
                Check(!h3Res.Valid && !h3Res.CommercialAllowedInRegion && h3Res.RegionalGateTriggered,
                    "W5 Facade ValidateWatchlistCatalogEntry blocks MiniMax-H3 in US");

                // Secret redaction sanity inside facade error output
                string rawSecret = "sk-test-secret-0123456789abcdef0123456789abcdef";
                M1WatchlistEntry secretEntry = h3.Clone();
                secretEntry.RepoId = "evil/" + rawSecret;
                secretEntry.CanonicalId = "";
                M1WatchlistValidationResult redRes = svc.ValidateWatchlistCatalogEntry(secretEntry);
                Check(!redRes.Valid && redRes.Errors.All(e => !e.Contains(rawSecret)),
                    "W5 Facade ValidateWatchlistCatalogEntry scrubs secrets via RedactSafe");
            }

            // Dispose guards
            Check(W5Throws<ObjectDisposedException>(() => svc.EvaluateWddmBatchAndCachePolicy(new K3WPolicyEvaluationRequest())),
                "W5 Facade EvaluateWddmBatchAndCachePolicy throws ObjectDisposedException after Dispose");
            Check(W5Throws<ObjectDisposedException>(() => svc.ValidateWatchlistCatalogEntry(new M1WatchlistEntry())),
                "W5 Facade ValidateWatchlistCatalogEntry throws ObjectDisposedException after Dispose");
        } finally {
            W5SafeDeleteDir(ws);
        }
    }
}
