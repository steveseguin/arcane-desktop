using ArcaneDesktop;
using System;
using System.Collections.Generic;

internal static partial class Smoke
{
    static void CheckTrackU1Backend()
    {
        CheckTrackU1K2ConfigAndValidation();
        CheckTrackU1K2ProfilesAndHysteresis();
        CheckTrackU1K2SawtoothAndSplitAxis();
        CheckTrackU1K2TelemetryAbstainAndAdmission();
        CheckTrackU1K2Win11CommitParityAndPinBudget();
        CheckTrackU1K2ShadowStringsAndEdgeCases();
        CheckTrackU1K2FitCheckerAndWorkbenchIntegration();

        CheckTrackU1H4RouterDtypeAndMasks();
        CheckTrackU1H4ThreeTierRigsAndConservation();
        CheckTrackU1H4DeterminismAndHeterogeneous();
        CheckTrackU1H4OlsFit4PtAndGuards();
        CheckTrackU1H4DispatchCrossoverAndSweep();
        CheckTrackU1H4NegativeGuardsAndSentinels();
    }

    static double U1F64Bits(ulong bits) => BitConverter.Int64BitsToDouble(unchecked((long)bits));
    static double U1Nan() => U1F64Bits(0x7FF8000000000000UL);
    static double U1PInf() => U1F64Bits(0x7FF0000000000000UL);
    static double U1NInf() => U1F64Bits(0xFFF0000000000000UL);

    static K2Sample U1HealthySample(ulong vramTotal, ulong vramFree, ulong ramTotal, ulong ramAvail, bool isWindows)
    {
        var s = new K2Sample {
            HasVramTotal = true,
            VramTotalMiB = vramTotal,
            HasVramFree = true,
            VramFreeMiB = vramFree,
            HasRamTotal = true,
            RamTotalMiB = ramTotal,
            HasRamAvail = true,
            RamAvailMiB = ramAvail,
            IsWindows = isWindows
        };
        if (isWindows) {
            s.HasCommitLimit = true;
            s.CommitLimitMiB = ramTotal + 8192UL;
            s.HasCommitTotal = true;
            s.CommitTotalMiB = ramTotal / 2UL;
            s.HasPdhGpuCommit = true;
            s.PdhGpuCommitMiB = 1024UL;
        }
        return s;
    }

    static K2Config U1SentinelConfig()
    {
        return new K2Config {
            PollMs = 0xA5A5A5A5u,
            RecoveryCleanPolls = 0xA5A5A5A5u,
            MinGuaranteedCtx = 0xA5A5A5A5u,
            VramTotalMiB = 0xA5A5A5A5A5A5A5A5UL,
            RamTotalMiB = 0xA5A5A5A5A5A5A5A5UL
        };
    }

    static K2StepResult U1SentinelStepResult()
    {
        return new K2StepResult {
            State = (K2Pressure)0x5A,
            RawState = (K2Pressure)0x5A,
            VotingAxes = 0x5A5A5A5Au,
            Actions = 0x5A5A5A5Au,
            CleanStreak = 0x5A5A5A5Au,
            PollMs = 0x5A5A5A5Au
        };
    }

    static K2AdmitPlan U1SentinelAdmitPlan()
    {
        return new K2AdmitPlan {
            Decision = (K2AdmissionDecision)0xCC,
            StateAtCheck = (K2Pressure)0xCC,
            AdmittedCtx = 0xCCCCCCCCu,
            ProjectedFreeVramMiB = 0xCCCCCCCCCCCCCCCCUL,
            ProjectedFreeHostMiB = 0xCCCCCCCCCCCCCCCCUL
        };
    }

    static K2WddmCommitReport U1SentinelCommitReport()
    {
        return new K2WddmCommitReport {
            PredictedCommitMiB = 0x3333333333333333UL,
            PredictedPlusPfStepMiB = 0x3333333333333333UL,
            HostPinReserveMiB = 0x3333333333333333UL,
            HostPinMaxBudgetMiB = 0x3333333333333333UL,
            HostPinClampedBudgetMiB = 0x3333333333333333UL,
            Warnings = 0x33333333u
        };
    }

    static void CheckTrackU1K2ConfigAndValidation()
    {
        var sentinel = U1SentinelConfig();
        var cfg = sentinel;
        Check(K2NeverOomGovernorService.ConfigDefaultForCard(0UL, 16384UL, false, ref cfg) == K2Status.ErrInvalidConfig &&
              cfg.Equals(sentinel),
              "U1 K2 zero VRAM total fails closed and preserves config sentinel");
        Check(K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 0UL, false, ref cfg) == K2Status.ErrInvalidConfig &&
              cfg.Equals(sentinel),
              "U1 K2 zero RAM total fails closed and preserves config sentinel");

        var thr = default(K2FreeThresholds);
        Check(K2NeverOomGovernorService.ThresholdsForVram(12288UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 640UL && thr.OrangeMiB == 384UL && thr.RedMiB == 192UL,
              "U1 K2 B580 12 GiB VRAM thresholds are 640/384/192 MiB");
        Check(K2NeverOomGovernorService.ThresholdsForVram(16384UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 640UL && thr.OrangeMiB == 384UL && thr.RedMiB == 192UL,
              "U1 K2 B50/A770 16 GiB VRAM thresholds are 640/384/192 MiB");
        Check(K2NeverOomGovernorService.ThresholdsForVram(24576UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 1536UL && thr.OrangeMiB == 1024UL && thr.RedMiB == 512UL,
              "U1 K2 B60 24 GiB VRAM thresholds are 1536/1024/512 MiB");
        Check(K2NeverOomGovernorService.ThresholdsForVram(32768UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 1536UL && thr.OrangeMiB == 1024UL && thr.RedMiB == 512UL,
              "U1 K2 B70 32 GiB VRAM thresholds are 1536/1024/512 MiB");

        Check(K2NeverOomGovernorService.ThresholdsForRam(16384UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 4096UL && thr.OrangeMiB == 2560UL && thr.RedMiB == 1536UL,
              "U1 K2 <64 GiB RAM thresholds are 4096/2560/1536 MiB");
        Check(K2NeverOomGovernorService.ThresholdsForRam(65536UL, ref thr) == K2Status.Ok &&
              thr.YellowMiB == 5120UL && thr.OrangeMiB == 3584UL && thr.RedMiB == 2048UL,
              "U1 K2 >=64 GiB RAM thresholds are 5120/3584/2048 MiB");

        var cthr = default(K2CommitThresholds);
        Check(K2NeverOomGovernorService.CommitThresholdsDefault(ref cthr) == K2Status.Ok &&
              cthr.FreeMiB.YellowMiB == 4608UL && cthr.FreeMiB.OrangeMiB == 3072UL && cthr.FreeMiB.RedMiB == 1536UL &&
              cthr.RatioYellowPermille == 820u && cthr.RatioOrangePermille == 900u && cthr.RatioRedPermille == 950u,
              "U1 K2 default Win11 commit thresholds match calibrated spec");

        Check(K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 32768UL, false, ref cfg) == K2Status.Ok &&
              cfg.PollMs == 250u && cfg.RecoveryCleanPolls == 4u &&
              K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.Ok,
              "U1 K2 default card config sets 250 ms polling and 4-poll recovery dwell");

        cfg.PollMs = 0u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects poll_ms == 0");
        cfg.PollMs = 60001u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects poll_ms > 60000");
        cfg.PollMs = 250u;

        cfg.RecoveryCleanPolls = 0u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects recovery_clean_polls == 0");
        cfg.RecoveryCleanPolls = 4u;

        cfg.MinGuaranteedCtx = 0u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects min_guaranteed_ctx == 0");
        cfg.MinGuaranteedCtx = 4096u;

        cfg.VramThr.RedMiB = 0UL;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects zero red threshold");
        cfg.VramThr.RedMiB = 384UL;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects non-monotonic red==orange threshold");
        cfg.VramThr.RedMiB = 192UL;
        cfg.VramThr.YellowMiB = 12288UL;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects yellow threshold >= total VRAM");
        cfg.VramThr.YellowMiB = 640UL;

        cfg.CommitThr.RatioRedPermille = 1001u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects commit ratio > 1000 permille");
        cfg.CommitThr.RatioRedPermille = 950u;
        cfg.CommitThr.RatioOrangePermille = 820u;
        Check(K2NeverOomGovernorService.ValidateConfig(in cfg) == K2Status.ErrInvalidConfig,
              "U1 K2 ValidateConfig rejects non-monotonic commit ratio thresholds");

        var gov = default(K2Governor);
        Check(K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 32768UL, false, ref cfg) == K2Status.Ok &&
              K2NeverOomGovernorService.GovernorInit(ref gov, in cfg) == K2Status.Ok,
              "U1 K2 governor initializes cleanly for B580 12 GiB");

        var resSentinel = U1SentinelStepResult();
        var res = resSentinel;
        var badVram = U1HealthySample(12288UL, 12289UL, 32768UL, 16384UL, false);
        Check(K2NeverOomGovernorService.GovernorStep(ref gov, in badVram, ref res) == K2Status.ErrInvalidSample &&
              res.Equals(resSentinel),
              "U1 K2 invalid VRAM sample (>total) fails closed and preserves step sentinel");

        var badRam = U1HealthySample(12288UL, 4096UL, 32768UL, 32769UL, false);
        Check(K2NeverOomGovernorService.GovernorStep(ref gov, in badRam, ref res) == K2Status.ErrInvalidSample &&
              res.Equals(resSentinel),
              "U1 K2 invalid RAM sample (>total) fails closed and preserves step sentinel");

        var uninit = default(K2Governor);
        Check(K2NeverOomGovernorService.GovernorStep(ref uninit, in badVram, ref res) == K2Status.ErrInvalidConfig,
              "U1 K2 stepping uninitialized governor fails closed with ErrInvalidConfig");
    }

    static void CheckTrackU1K2ProfilesAndHysteresis()
    {
        var profiles = new[] {
            new { Vram = 12288UL, Yellow = 640UL, Orange = 384UL, Red = 192UL },
            new { Vram = 16384UL, Yellow = 640UL, Orange = 384UL, Red = 192UL },
            new { Vram = 24576UL, Yellow = 1536UL, Orange = 1024UL, Red = 512UL },
            new { Vram = 32768UL, Yellow = 1536UL, Orange = 1024UL, Red = 512UL }
        };

        foreach (var p in profiles) {
            var cfg = default(K2Config);
            var gov = default(K2Governor);
            var r = default(K2StepResult);
            K2NeverOomGovernorService.ConfigDefaultForCard(p.Vram, 32768UL, false, ref cfg);
            K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);

            var s = U1HealthySample(p.Vram, p.Yellow, 32768UL, 16384UL, false);
            bool escOk = K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r) == K2Status.Ok && r.State == K2Pressure.Green;
            s.VramFreeMiB = p.Yellow - 1UL;
            escOk &= K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r) == K2Status.Ok &&
                     r.State == K2Pressure.Yellow && r.ActiveAxes == K2NeverOomGovernorService.AxisBitVram;
            s.VramFreeMiB = p.Orange - 1UL;
            escOk &= K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r) == K2Status.Ok && r.State == K2Pressure.Orange;
            s.VramFreeMiB = p.Red - 1UL;
            escOk &= K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r) == K2Status.Ok &&
                     r.State == K2Pressure.Red && r.Escalations == 3UL;
            Check(escOk, "U1 K2 " + (p.Vram / 1024UL) + " GiB profile escalates instantly across GREEN->YELLOW->ORANGE->RED");

            s.VramFreeMiB = p.Yellow + 500UL;
            bool recOk = true;
            for (uint tick = 1u; tick <= 12u; tick++) {
                recOk &= K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r) == K2Status.Ok;
                if (tick < 4u) recOk &= r.State == K2Pressure.Red && r.CleanStreak == tick;
                else if (tick < 8u) recOk &= r.State == K2Pressure.Orange && r.CleanStreak == tick - 4u;
                else if (tick < 12u) recOk &= r.State == K2Pressure.Yellow && r.CleanStreak == tick - 8u;
                else recOk &= r.State == K2Pressure.Green && r.CleanStreak == 0u;
            }
            Check(recOk && r.Recoveries == 3UL,
                  "U1 K2 " + (p.Vram / 1024UL) + " GiB profile unwinds RED->ORANGE->YELLOW->GREEN in exact 12 dwell ticks");
        }
    }

    static void CheckTrackU1K2SawtoothAndSplitAxis()
    {
        var cfg = default(K2Config);
        var gov = default(K2Governor);
        var r = default(K2StepResult);
        K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);

        ulong transitions = 0UL;
        K2Pressure prev = K2Pressure.Green;
        bool stayedYellow = true;
        for (uint tick = 0u; tick < 40u; tick++) {
            ulong phase = tick % 4u;
            ulong freeVram = phase == 0u ? 639UL : (640UL + phase);
            var s = U1HealthySample(12288UL, freeVram, 32768UL, 16384UL, false);
            K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r);
            stayedYellow &= r.State == K2Pressure.Yellow;
            if (r.State != prev) { transitions++; prev = r.State; }
        }
        Check(stayedYellow && transitions == 1UL && gov.Escalations == 1UL && gov.Recoveries == 0UL,
              "U1 K2 40-tick YELLOW sawtooth escalates once with zero flapping");

        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        transitions = 0UL;
        prev = K2Pressure.Green;
        bool stayedOrange = true;
        for (uint tick = 0u; tick < 40u; tick++) {
            ulong freeVram = (tick % 2u == 0u) ? 383UL : 385UL;
            var s = U1HealthySample(12288UL, freeVram, 32768UL, 16384UL, false);
            K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref r);
            stayedOrange &= r.State == K2Pressure.Orange;
            if (r.State != prev) { transitions++; prev = r.State; }
        }
        Check(stayedOrange && transitions == 1UL && gov.Escalations == 1UL && gov.Recoveries == 0UL,
              "U1 K2 40-tick ORANGE sawtooth escalates once with zero flapping");

        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var redSample = U1HealthySample(12288UL, 100UL, 32768UL, 16384UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in redSample, ref r);
        bool heldRed = r.State == K2Pressure.Red;
        redSample.VramFreeMiB = 5000UL;
        for (uint tick = 0u; tick < 3u; tick++) {
            K2NeverOomGovernorService.GovernorStep(ref gov, in redSample, ref r);
            heldRed &= r.State == K2Pressure.Red;
        }
        redSample.VramFreeMiB = 180UL;
        K2NeverOomGovernorService.GovernorStep(ref gov, in redSample, ref r);
        Check(heldRed && r.State == K2Pressure.Red && r.CleanStreak == 0u,
              "U1 K2 direct GREEN->RED jump resets clean streak on renewed RED spike");

        K2NeverOomGovernorService.ConfigDefaultForCard(32768UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var caseA = U1HealthySample(32768UL, 12000UL, 32768UL, 1024UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in caseA, ref r);
        Check(r.TelemetryStatus == K2AxisStatus.Voted && r.VotingAxes == 2u &&
              r.VramVote.Level == K2Pressure.Green && r.RamVote.Level == K2Pressure.Red &&
              r.CommitVote.Status == K2AxisStatus.TelemetryAbsent &&
              r.State == K2Pressure.Red && r.ActiveAxes == K2NeverOomGovernorService.AxisBitRam &&
              (r.Actions & K2NeverOomGovernorService.ActHostShedAllReclaimable) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActHostDropPrefixCache) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActThrottleNewConcurrency) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActMaskVramAxis) == 0u &&
              (r.Actions & K2NeverOomGovernorService.ActMaskCommitAxis) == 0u,
              "U1 K2 split-axis RAM RED emits host actions only and preserves healthy VRAM");

        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var caseB = U1HealthySample(32768UL, 900UL, 32768UL, 16000UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in caseB, ref r);
        Check(r.VramVote.Level == K2Pressure.Orange && r.RamVote.Level == K2Pressure.Green &&
              r.State == K2Pressure.Orange && r.ActiveAxes == K2NeverOomGovernorService.AxisBitVram &&
              (r.Actions & K2NeverOomGovernorService.ActVramEvictColdPrefixL1) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActVramShrinkMoeLru25) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActVramShedAllPrefix) == 0u &&
              (r.Actions & K2NeverOomGovernorService.ActMaskHostAxis) == 0u,
              "U1 K2 split-axis VRAM ORANGE emits VRAM actions only and preserves healthy host RAM");

        K2NeverOomGovernorService.ConfigDefaultForCard(16384UL, 15872UL, true, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var caseC = U1HealthySample(16384UL, 6000UL, 15872UL, 8000UL, true);
        caseC.CommitLimitMiB = 40000UL;
        caseC.CommitTotalMiB = 36000UL;
        caseC.HasPdhGpuCommit = false;
        K2NeverOomGovernorService.GovernorStep(ref gov, in caseC, ref r);
        Check(r.VotingAxes == 3u && r.CommitVote.Status == K2AxisStatus.Voted &&
              r.CommitVote.Reason == K2Reason.PdhMissingPerfInfoUsed &&
              r.CommitVote.Level == K2Pressure.Orange &&
              r.State == K2Pressure.Orange && r.ActiveAxes == K2NeverOomGovernorService.AxisBitCommit &&
              (r.Actions & K2NeverOomGovernorService.ActCommitTrimVmmVa) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActCommitWarnPagefileGrowth) != 0u &&
              (r.Actions & K2NeverOomGovernorService.ActMaskVramAxis) == 0u,
              "U1 K2 Win11 commit ratio 0.90 triggers ORANGE with PDH fallback reason and commit actions only");

        K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var dxgi = U1HealthySample(12288UL, 5000UL, 32768UL, 16000UL, false);
        dxgi.HasDxgiBudget = true; dxgi.DxgiBudgetMiB = 8000UL;
        dxgi.HasDxgiUsage = true; dxgi.DxgiUsageMiB = 8250UL;
        K2NeverOomGovernorService.GovernorStep(ref gov, in dxgi, ref r);
        Check(r.VramVote.Level == K2Pressure.Red && r.VramVote.FreeMiB == 0UL && r.VramVote.DeficitMiB == 250UL,
              "U1 K2 DXGI over-budget deficit triggers RED with exact 250 MiB deficit");

        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var ledger = U1HealthySample(12288UL, 8000UL, 32768UL, 16000UL, false);
        ledger.HasLedgerBudget = true; ledger.LedgerBudgetMiB = 12000UL;
        ledger.HasLedgerCommitted = true; ledger.LedgerCommittedMiB = 11700UL;
        K2NeverOomGovernorService.GovernorStep(ref gov, in ledger, ref r);
        Check(r.VramVote.Level == K2Pressure.Orange && r.VramVote.FreeMiB == 300UL,
              "U1 K2 compute-runtime#1047 cumulative ledger catches 300 MiB headroom behind optimistic driver free");
    }

    static void CheckTrackU1K2TelemetryAbstainAndAdmission()
    {
        var cfg = default(K2Config);
        var gov = default(K2Governor);
        var r = default(K2StepResult);
        K2NeverOomGovernorService.ConfigDefaultForCard(16384UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);

        var igpu = new K2Sample {
            IsIgpuOrWsl2 = true,
            HasVramFree = true,
            VramFreeMiB = 10UL,
            HasRamAvail = true,
            RamAvailMiB = 16000UL
        };
        K2NeverOomGovernorService.GovernorStep(ref gov, in igpu, ref r);
        Check(r.VramVote.Status == K2AxisStatus.TelemetryAbsent && r.VramVote.Reason == K2Reason.IgpuOrWsl2 &&
              r.RamVote.Status == K2AxisStatus.Voted && r.State == K2Pressure.Green && r.Actions == K2NeverOomGovernorService.ActNone,
              "U1 K2 WSL2/iGPU abstains bogus VRAM reading while keeping healthy RAM vote");

        var allMissing = new K2Sample { IsIgpuOrWsl2 = true };
        K2NeverOomGovernorService.GovernorStep(ref gov, in allMissing, ref r);
        Check(r.TelemetryStatus == K2AxisStatus.TelemetryAbsent && r.VotingAxes == 0u &&
              r.State == K2Pressure.Green && r.Actions == K2NeverOomGovernorService.ActNone && gov.AbstainedPolls == 1UL,
              "U1 K2 all-axes-absent abstains cleanly without false RED eviction");

        var zeroLimit = new K2Sample {
            IsWindows = true,
            HasCommitLimit = true,
            CommitLimitMiB = 0UL,
            HasCommitTotal = true,
            CommitTotalMiB = 1234UL
        };
        K2NeverOomGovernorService.GovernorStep(ref gov, in zeroLimit, ref r);
        Check(r.TelemetryStatus == K2AxisStatus.TelemetryAbsent &&
              r.CommitVote.Status == K2AxisStatus.TelemetryAbsent &&
              r.CommitVote.Reason == K2Reason.CommitMissing && r.Actions == K2NeverOomGovernorService.ActNone,
              "U1 K2 Windows commit_limit_mib==0 abstains cleanly with zero divide-by-zero");

        K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 16384UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var plan = default(K2AdmitPlan);
        var req = new K2AdmitRequest {
            RunningRequests = 0u,
            RequestedCtx = 4096u,
            VramCeilingMiB = 12288UL,
            BaseVramUsedMiB = 8000UL,
            ReclaimablePrefixVramMiB = 2000UL,
            ReclaimablePoolsVramMiB = 1000UL,
            ReqVramMiB = 2096UL
        };
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.SingleAfterShed &&
              plan.ShedPrefixFirst && plan.ShedPrefixVramMiB == 1000UL && plan.ShedPoolsVramMiB == 0UL &&
              plan.DeadlockPrevented && plan.ProjectedFreeVramMiB == 192UL,
              "U1 K2 idle admission sheds prefix cache FIRST and preserves reclaimable pools");

        req.ReclaimablePrefixVramMiB = 600UL;
        req.ReclaimablePoolsVramMiB = 2400UL;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.SingleAfterShed &&
              plan.ShedPrefixVramMiB == 600UL && plan.ShedPoolsVramMiB == 400UL &&
              plan.ProjectedFreeVramMiB == 192UL,
              "U1 K2 idle admission spills excess shed from prefix into pools in exact order");

        var redSample = U1HealthySample(12288UL, 100UL, 16384UL, 8000UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in redSample, ref r);
        req.RunningRequests = 2u;
        req.RequestedCtx = 32768u;
        Check(r.State == K2Pressure.Red &&
              K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.QueueConcurrency &&
              K2NeverOomGovernorService.VerdictForAdmission(K2Status.Ok, in plan) == K2GovernorVerdict.Throttle,
              "U1 K2 RED with running>0 queues additional concurrency");

        req.RunningRequests = 0u;
        req.RequestNeedsVision = false;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.SingleClampedCtx &&
              plan.CtxClamped && plan.AdmittedCtx == 4096u &&
              plan.ShedPrefixVramMiB == 600UL && plan.ShedPoolsVramMiB == 600UL &&
              plan.UnloadIdleMmproj && plan.DeadlockPrevented && gov.DeadlocksPreventedTotal == 3UL &&
              K2NeverOomGovernorService.VerdictForAdmission(K2Status.Ok, in plan) == K2GovernorVerdict.Evict,
              "U1 K2 RED with running==0 sheds, unloads idle mmproj, clamps ctx, and admits request #1");

        var sentinelPlan = U1SentinelAdmitPlan();
        plan = sentinelPlan;
        req.ReqVramMiB = 4097UL;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.AdmitRejectTooLarge &&
              plan.Equals(sentinelPlan) && gov.DeadlocksPreventedTotal == 3UL &&
              K2NeverOomGovernorService.VerdictForAdmission(K2Status.AdmitRejectTooLarge, in plan) == K2GovernorVerdict.Refuse,
              "U1 K2 oversized req #1 VRAM alone rejects with AdmitRejectTooLarge and preserves sentinel");

        req.ReqVramMiB = 1000UL;
        req.HostCeilingMiB = 16384UL;
        req.BaseHostUsedMiB = 10000UL;
        req.ReqHostMiB = 4849UL;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.AdmitRejectTooLarge &&
              plan.Equals(sentinelPlan),
              "U1 K2 oversized req #1 host RAM alone rejects cleanly with sentinel untouched");

        req.ReqHostMiB = 4848UL;
        req.ReclaimablePrefixHostMiB = 512UL;
        req.ReclaimablePoolsHostMiB = 256UL;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.ShedPrefixHostMiB == 512UL && plan.ShedPoolsHostMiB == 256UL &&
              plan.ProjectedFreeHostMiB == 1536UL,
              "U1 K2 exact fit at ceiling minus hard reserve succeeds");

        plan = sentinelPlan;
        req.ReqVramMiB = ulong.MaxValue;
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.ErrOverflow &&
              plan.Equals(sentinelPlan),
              "U1 K2 base+req overflow fails closed leaving sentinel untouched");
    }

    static void CheckTrackU1K2Win11CommitParityAndPinBudget()
    {
        ulong outMiB = 0UL;
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(11736UL, 2048UL, 0UL, 1000UL, ref outMiB) == K2Status.Ok &&
              outMiB == 14936UL,
              "U1 K2 Dell T2 Round-6 commit point predicts exact 14936 MiB");
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(11736UL, 2048UL, 1024UL, 1000UL, ref outMiB) == K2Status.Ok &&
              outMiB == 15960UL,
              "U1 K2 commit formula with HPC=1024 predicts exact 15960 MiB");

        ulong diffs = 0UL;
        ulong firstDiffAt = 0UL;
        for (ulong sum = 0UL; sum <= 1000000UL; sum++) {
            ulong got = 0UL;
            ulong fpExpected = (ulong)Math.Ceiling(1.011 * (double)sum) + 1000UL;
            K2Status st = K2NeverOomGovernorService.PredictWddmCommitMiB(sum, 0UL, 0UL, 1000UL, ref got);
            if (st != K2Status.Ok || got != fpExpected) {
                diffs++;
                firstDiffAt = sum;
                break;
            }
        }
        Check(diffs == 0UL, "U1 K2 exact integer commit formula has 0 diffs vs FP64 ceil across 0..1,000,000 MiB (first=" + firstDiffAt + ")");

        ulong[] edges = {
            0UL, 1UL, 999UL, 1000UL, 1001UL, 8192UL, 12288UL,
            16384UL, 24576UL, 32768UL, 65536UL, 262144UL, 1048576UL
        };
        bool edgesOk = true;
        foreach (ulong e in edges) {
            ulong got = 0UL;
            ulong fpExpected = (ulong)Math.Ceiling(1.011 * (double)e) + 512UL + 1000UL;
            edgesOk &= K2NeverOomGovernorService.PredictWddmCommitMiB(e, 0UL, 512UL, 1000UL, ref got) == K2Status.Ok &&
                       got == fpExpected;
        }
        Check(edgesOk, "U1 K2 high-magnitude commit edges up to 1 TiB match FP64 ceil exactly");

        const ulong magic = 0xDEADBEEFCAFEBABEUL;
        outMiB = magic;
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(ulong.MaxValue, 1UL, 0UL, 1000UL, ref outMiB) == K2Status.ErrOverflow &&
              outMiB == magic,
              "U1 K2 commit predictor rejects vram+vmm overflow preserving sentinel");
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB((ulong.MaxValue / 1011UL) + 1UL, 0UL, 0UL, 0UL, ref outMiB) == K2Status.ErrOverflow &&
              outMiB == magic,
              "U1 K2 commit predictor rejects scale multiply overflow preserving sentinel");
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(0UL, 0UL, ulong.MaxValue, 1UL, ref outMiB) == K2Status.ErrOverflow &&
              outMiB == magic,
              "U1 K2 commit predictor rejects hpc+scaled overflow preserving sentinel");
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(0UL, 0UL, 10UL, ulong.MaxValue - 5UL, ref outMiB) == K2Status.ErrOverflow &&
              outMiB == magic,
              "U1 K2 commit predictor rejects intercept overflow preserving sentinel");
        Check(K2NeverOomGovernorService.PredictWddmCommitMiB(-1L, 0L, 0L, 0L, ref outMiB) == K2Status.ErrInvalidSample &&
              outMiB == magic,
              "U1 K2 signed commit predictor rejects negative inputs fail-closed preserving sentinel");

        ulong reserve = 0UL, maxB = 0UL, clamped = 0UL;
        bool capped = false;
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(16384UL, 8192UL, ref reserve, ref maxB, ref clamped, ref capped) == K2Status.Ok &&
              reserve == 12288UL && maxB == 4096UL && clamped == 4096UL && capped,
              "U1 K2 HostPinBudget caps 16 GiB RAM at <= 4096 MiB");
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(15872UL, 8192UL, ref reserve, ref maxB, ref clamped, ref capped) == K2Status.Ok &&
              reserve == 12288UL && maxB == 3072UL && clamped == 3072UL && capped,
              "U1 K2 HostPinBudget clamps 15.5 GiB Win11 Home to 3072 MiB");
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(12288UL, 2048UL, ref reserve, ref maxB, ref clamped, ref capped) == K2Status.Ok &&
              reserve == 12288UL && maxB == 0UL && clamped == 0UL && !capped,
              "U1 K2 HostPinBudget returns 0 budget on 12 GiB RAM (floor reserve)");
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(32768UL, 30000UL, ref reserve, ref maxB, ref clamped, ref capped) == K2Status.Ok &&
              reserve == 12288UL && maxB == 20480UL && clamped == 20480UL && !capped,
              "U1 K2 HostPinBudget allocates 20 GiB on 32 GiB RAM");
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(65536UL, 60000UL, ref reserve, ref maxB, ref clamped, ref capped) == K2Status.Ok &&
              reserve == 14418UL && maxB == 50176UL && clamped == 50176UL && !capped,
              "U1 K2 HostPinBudget applies 22% ceil reserve on 64 GiB RAM");

        var input = new K2WddmCommitInput {
            VramMiB = 11736UL,
            VmmReservedVaMiB = 2048UL,
            HpcBudgetMiB = 0UL,
            InterceptMiB = K2NeverOomGovernorService.WddmDefaultInterceptMiB,
            RamTotalMiB = 15872UL,
            CommitLimitMiB = 16500UL,
            MissingExpertMiB = 6144UL,
            RingMode = 0u,
            EffectiveCtx = 32768u
        };
        var rep = default(K2WddmCommitReport);
        Check(K2NeverOomGovernorService.EvaluateWin11Commit(in input, ref rep) == K2Status.Ok &&
              rep.PredictedCommitMiB == 14936UL && rep.PredictedPlusPfStepMiB == 17022UL &&
              !rep.PfStepOverflow &&
              rep.HostPinMaxBudgetMiB == 3072UL && rep.HostPinClampedBudgetMiB == 3072UL &&
              (rep.Warnings & K2NeverOomGovernorService.WarnPagefileAutogrow) != 0u &&
              (rep.Warnings & K2NeverOomGovernorService.WarnCommitLimitExceededWithStep) != 0u &&
              (rep.Warnings & K2NeverOomGovernorService.WarnHostPinCapped4G) != 0u &&
              (rep.Warnings & K2NeverOomGovernorService.WarnHostPinClamped) != 0u &&
              (rep.Warnings & K2NeverOomGovernorService.WarnRing0CommitPenalty) != 0u,
              "U1 K2 EvaluateWin11Commit flags PF double-step, commit limit, 4 GiB pin cap, clamp, and ring=0 penalty");

        var sentinelRep = U1SentinelCommitReport();
        rep = sentinelRep;
        input.VramMiB = ulong.MaxValue;
        Check(K2NeverOomGovernorService.EvaluateWin11Commit(in input, ref rep) == K2Status.ErrOverflow &&
              rep.Equals(sentinelRep),
              "U1 K2 EvaluateWin11Commit overflow leaves report sentinel untouched");
    }

    static void CheckTrackU1K2ShadowStringsAndEdgeCases()
    {
        var cfg = default(K2Config);
        var gov = default(K2Governor);
        var r = default(K2StepResult);
        var plan = default(K2AdmitPlan);
        K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 16384UL, false, ref cfg);
        cfg.ShadowOnly = true;
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var hot = U1HealthySample(12288UL, 100UL, 16384UL, 1000UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in hot, ref r);
        var req = new K2AdmitRequest { RunningRequests = 4u, VramCeilingMiB = 12288UL };
        Check(r.State == K2Pressure.Red &&
              K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in req, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.Normal,
              "U1 K2 shadow_only reports RED state without blocking admission");

        cfg.ShadowOnly = false;
        cfg.Enabled = false;
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        K2NeverOomGovernorService.GovernorStep(ref gov, in hot, ref r);
        Check(r.State == K2Pressure.Green && r.Actions == K2NeverOomGovernorService.ActNone,
              "U1 K2 disabled governor stays GREEN with zero actions");

        Check(K2NeverOomGovernorService.StatusStr(K2Status.AdmitRejectTooLarge) == "K2G_ADMIT_REJECT_TOO_LARGE" &&
              K2NeverOomGovernorService.PressureStr(K2Pressure.Red) == "RED" &&
              K2NeverOomGovernorService.DecisionStr(K2AdmissionDecision.SingleClampedCtx) == "ADMIT_SINGLE_CLAMPED_CTX",
              "U1 K2 string helpers match C99 reference strings verbatim");

        K2NeverOomGovernorService.ConfigDefaultForCard(12288UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var vramRed = U1HealthySample(12288UL, 100UL, 32768UL, 16000UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in vramRed, ref r);
        vramRed.VramFreeMiB = 6000UL;
        K2NeverOomGovernorService.GovernorStep(ref gov, in vramRed, ref r);
        K2NeverOomGovernorService.GovernorStep(ref gov, in vramRed, ref r);
        bool midOk = r.State == K2Pressure.Red && r.CleanStreak == 2u;
        vramRed.RamAvailMiB = 1000UL;
        K2NeverOomGovernorService.GovernorStep(ref gov, in vramRed, ref r);
        midOk &= r.State == K2Pressure.Red &&
                 r.ActiveAxes == (K2NeverOomGovernorService.AxisBitVram | K2NeverOomGovernorService.AxisBitRam) &&
                 r.CleanStreak == 0u;
        var vanish = new K2Sample { IsIgpuOrWsl2 = true };
        K2NeverOomGovernorService.GovernorStep(ref gov, in vanish, ref r);
        midOk &= r.TelemetryStatus == K2AxisStatus.TelemetryAbsent &&
                 r.State == K2Pressure.Red && r.Actions == K2NeverOomGovernorService.ActNone;
        var clean = U1HealthySample(12288UL, 6000UL, 32768UL, 16000UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in clean, ref r);
        midOk &= r.State == K2Pressure.Red && r.ActiveAxes == K2NeverOomGovernorService.AxisBitRam;
        for (uint t = 2u; t <= 3u; t++) {
            K2NeverOomGovernorService.GovernorStep(ref gov, in clean, ref r);
            midOk &= r.State == K2Pressure.Red && r.CleanStreak == t;
        }
        K2NeverOomGovernorService.GovernorStep(ref gov, in clean, ref r);
        Check(midOk && r.State == K2Pressure.Orange,
              "U1 K2 per-axis dwell preserves RED through mid-RED abstain and independent RAM unwind");

        var cthr = default(K2CommitThresholds);
        K2NeverOomGovernorService.CommitThresholdsDefault(ref cthr);
        var cs = new K2Sample { IsWindows = true, HasCommitLimit = true, HasCommitTotal = true, CommitLimitMiB = 100000UL };
        var v = default(K2AxisVote);
        cs.CommitTotalMiB = 81999UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Green, "U1 K2 commit 819.99 permille is GREEN");
        cs.CommitTotalMiB = 82000UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Yellow, "U1 K2 commit 820 permille is YELLOW");
        cs.CommitTotalMiB = 89999UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Yellow, "U1 K2 commit 899.99 permille is YELLOW");
        cs.CommitTotalMiB = 90000UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Orange, "U1 K2 commit 900 permille is ORANGE");
        cs.CommitTotalMiB = 94999UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Orange, "U1 K2 commit 949.99 permille is ORANGE");
        cs.CommitTotalMiB = 95000UL; Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Red, "U1 K2 commit 950 permille is RED");
        cs.CommitLimitMiB = 10000UL; cs.CommitTotalMiB = 8465UL;
        Check(K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Red,
              "U1 K2 commit free 1535 MiB < 1536 triggers RED even below 0.90 ratio");
        cs.CommitLimitMiB = ulong.MaxValue - 100UL;
        cs.CommitTotalMiB = (ulong.MaxValue / 100UL) * 95UL - 100UL;
        bool u128Ok = K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Orange;
        cs.CommitTotalMiB = (ulong.MaxValue / 100UL) * 95UL;
        u128Ok &= K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Red;
        cs.CommitTotalMiB = ulong.MaxValue - 101UL;
        u128Ok &= K2NeverOomGovernorService.ClassifyCommit(in cthr, in cs, ref v) == K2Status.Ok && v.Level == K2Pressure.Red;
        Check(u128Ok, "U1 K2 portable 128-bit ratio compare stays overflow-free near uint64.MaxValue");

        ulong resv = 0x1111UL, maxB = 0x2222UL, clmp = 0x3333UL;
        bool cap = true;
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(0UL, 100UL, ref resv, ref maxB, ref clmp, ref cap) == K2Status.ErrInvalidConfig &&
              K2NeverOomGovernorService.ComputeHostPinBudgetMiB(ulong.MaxValue, 100UL, ref resv, ref maxB, ref clmp, ref cap) == K2Status.ErrOverflow &&
              resv == 0x1111UL && maxB == 0x2222UL && clmp == 0x3333UL && cap,
              "U1 K2 HostPinBudget preserves sentinels on invalid and overflow errors");
        Check(K2NeverOomGovernorService.ComputeHostPinBudgetMiB(15872UL, 2048UL, ref resv, ref maxB, ref clmp, ref cap) == K2Status.Ok &&
              resv == 12288UL && maxB == 3072UL && clmp == 2048UL && !cap,
              "U1 K2 HostPinBudget leaves 2048 MiB pin request unclamped on 15.5 GiB RAM");

        var ovfIn = new K2WddmCommitInput { HpcBudgetMiB = ulong.MaxValue - 100UL };
        var ovfRep = default(K2WddmCommitReport);
        Check(K2NeverOomGovernorService.EvaluateWin11Commit(in ovfIn, ref ovfRep) == K2Status.Ok &&
              ovfRep.PredictedCommitMiB == ulong.MaxValue - 100UL &&
              ovfRep.PfStepOverflow && ovfRep.PredictedPlusPfStepMiB == ulong.MaxValue &&
              (ovfRep.Warnings & K2NeverOomGovernorService.WarnPagefileAutogrow) != 0u,
              "U1 K2 PfStepOverflow saturates PredictedPlusPfStepMiB cleanly to ulong.MaxValue");

        K2NeverOomGovernorService.ConfigDefaultForCard(32768UL, 32768UL, false, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var ramRed = U1HealthySample(32768UL, 16000UL, 32768UL, 1024UL, false);
        K2NeverOomGovernorService.GovernorStep(ref gov, in ramRed, ref r);
        var splitReq = new K2AdmitRequest {
            RunningRequests = 0u,
            RequestedCtx = 8192u,
            VramCeilingMiB = 32768UL,
            BaseVramUsedMiB = 12000UL,
            ReqVramMiB = 2000UL,
            ReclaimablePrefixVramMiB = 4096UL,
            ReclaimablePoolsVramMiB = 2048UL,
            HostCeilingMiB = 32768UL,
            BaseHostUsedMiB = 10000UL,
            ReqHostMiB = 1024UL,
            ReclaimablePrefixHostMiB = 3072UL,
            ReclaimablePoolsHostMiB = 1024UL
        };
        Check(K2NeverOomGovernorService.GovernorPlanAdmission(ref gov, in splitReq, ref plan) == K2Status.Ok &&
              plan.Decision == K2AdmissionDecision.SingleClampedCtx &&
              plan.ShedPrefixVramMiB == 0UL && plan.ShedPoolsVramMiB == 0UL && !plan.UnloadIdleMmproj &&
              plan.ShedPrefixHostMiB == 3072UL && plan.DeadlockPrevented,
              "U1 K2 split-axis admission sheds host prefix only under RAM RED while keeping VRAM prefix intact");
    }

    static void CheckTrackU1K2FitCheckerAndWorkbenchIntegration()
    {
        var fixedReq = new FitCheckRequest {
            VramMb = 11736,
            VmmReservedVaMb = 2048,
            HpcBudgetMb = 0,
            PhysTotalMb = 15872,
            CommitLimitMb = 14000,
            PagefileSystemManaged = false,
            Ctx = 32768
        };
        var fixedEval = K2NeverOomGovernorService.EvaluateFitCommit(fixedReq, ringMode: 0u);
        Check(fixedEval.Status == K2Status.Ok &&
              fixedEval.Verdict == K2GovernorVerdict.Refuse &&
              fixedEval.FitStatus == "no_fit" &&
              fixedEval.CommitReport.PredictedCommitMiB == 14936UL &&
              Array.Exists(fixedEval.Advisories, a => a.Code == "K2_FIXED_PAGEFILE_REFUSE") &&
              Array.Exists(fixedEval.Advisories, a => a.Code == "K2_RING0_COMMIT_PENALTY"),
              "U1 K2 FitChecker integration refuses fixed pagefile below predicted Win11 commit");

        var sysManagedReq = new FitCheckRequest {
            VramMb = 11736,
            VmmReservedVaMb = 2048,
            HpcBudgetMb = 0,
            PhysTotalMb = 15872,
            CommitLimitMb = 14000,
            PagefileSystemManaged = true,
            Ctx = 32768
        };
        var sysEval = K2NeverOomGovernorService.EvaluateFitCommit(sysManagedReq, missingExpertMiB: 6144UL, ringMode: 1u);
        Check(sysEval.Status == K2Status.Ok &&
              sysEval.Verdict == K2GovernorVerdict.Throttle &&
              sysEval.FitStatus == "warn" &&
              Array.Exists(sysEval.Advisories, a => a.Code == "K2_PAGEFILE_AUTOGROW_ALLOW") &&
              Array.Exists(sysEval.Advisories, a => a.Code == "K2_HOST_PIN_CLAMPED"),
              "U1 K2 FitChecker integration treats system-managed pagefile auto-grow as warn/allow");

        var okReq = new FitCheckRequest {
            VramMb = 8192,
            VmmReservedVaMb = 512,
            HpcBudgetMb = 512,
            PhysTotalMb = 65536,
            CommitLimitMb = 80000,
            PagefileSystemManaged = false,
            Ctx = 8192
        };
        var okEval = K2NeverOomGovernorService.EvaluateFitCommit(okReq);
        Check(okEval.Status == K2Status.Ok && okEval.Verdict == K2GovernorVerdict.Ok && okEval.FitStatus == "ok" &&
              okEval.Advisories.Length == 0,
              "U1 K2 FitChecker integration allows healthy headroom with zero advisories");

        var badEval = K2NeverOomGovernorService.EvaluateFitCommit(new FitCheckRequest { VramMb = U1Nan(), PhysTotalMb = 32768 });
        Check(badEval.Status == K2Status.ErrInvalidSample && badEval.Verdict == K2GovernorVerdict.Refuse,
              "U1 K2 FitChecker integration rejects NaN VRAM fail-closed");

        var nullEval = K2NeverOomGovernorService.EvaluateFitCommit(null);
        Check(nullEval.Status == K2Status.ErrNullArg && nullEval.Verdict == K2GovernorVerdict.Refuse,
              "U1 K2 FitChecker integration rejects null FitCheckRequest fail-closed");

        var cfg = default(K2Config);
        var gov = default(K2Governor);
        var sr = default(K2StepResult);
        K2NeverOomGovernorService.ConfigDefaultForCard(32768UL, 65536UL, true, ref cfg);
        K2NeverOomGovernorService.GovernorInit(ref gov, in cfg);
        var s = U1HealthySample(32768UL, 16000UL, 65536UL, 32000UL, true);
        K2NeverOomGovernorService.GovernorStep(ref gov, in s, ref sr);
        var tele = K2NeverOomGovernorService.BuildWorkbenchTelemetryObject(in gov, in sr);
        Check(tele.ContainsKey("abi_version") && tele["state"].Equals("GREEN") && tele["verdict"].Equals("ok") &&
              Convert.ToUInt32(tele["voting_axes"]) == 3u && Convert.ToUInt32(tele["poll_ms"]) == 250u,
              "U1 K2 Workbench telemetry object exports exact schema fields");

        var pub = sysEval.ToPublicJsonObject() as Dictionary<string, object>;
        Check(pub != null && pub["fit"].Equals("warn") && (bool)pub["pagefile_system_managed"] &&
              Convert.ToUInt64(pub["predicted_commit_mib"]) == 14936UL,
              "U1 K2 K2FitEvaluation.ToPublicJsonObject exports calibrated Win11 commit fields");
    }

    // ========================== H4 Asymmetric MoE Planner ==========================

    const ulong U1GiB = 1073741824UL;
    const ulong U1MiB = 1048576UL;
    const ulong U1KiB = 1024UL;

    static uint U1LcgNext(ref uint state)
    {
        state = unchecked(state * 1664525u + 1013904223u);
        return state;
    }

    static H4ExpertEntry[] U1BuildSyntheticExperts(in H4ModelSpec model, ulong expertWeightBytes, uint seed)
    {
        uint n = model.NumLayers * model.ExpertsPerLayer;
        var list = new H4ExpertEntry[n];
        uint rng = seed;
        for (uint i = 0u; i < n; i++) {
            uint l = i / model.ExpertsPerLayer;
            uint e = i % model.ExpertsPerLayer;
            uint jitter = U1LcgNext(ref rng) % 100u;
            double rankLike = ((e + (l % 7u) * 3u) % model.ExpertsPerLayer) + 1.0;
            list[i] = new H4ExpertEntry {
                LayerId = l,
                ExpertId = e,
                WeightBytes = expertWeightBytes,
                Freq = 1.0 / (rankLike + 0.01 * jitter)
            };
        }
        for (uint i = n; i > 1u; i--) {
            uint j = U1LcgNext(ref rng) % i;
            var tmp = list[i - 1u];
            list[i - 1u] = list[j];
            list[j] = tmp;
        }
        return list;
    }

    static H4ModelSpec U1SmallModel(H4Dtype routerDtype)
    {
        return new H4ModelSpec {
            NumLayers = 2u,
            ExpertsPerLayer = 4u,
            TopK = 2u,
            HiddenDim = 2048u,
            DenseSpineBytes = 1024UL * U1KiB,
            RouterBytes = 64UL * U1KiB,
            HotKvBytes = 128UL * U1KiB,
            Tier1KvBytes = 64UL * U1KiB,
            RouterDtype = routerDtype,
            ExpertDtype = H4Dtype.Q4_K,
            ActivationDtype = H4Dtype.Fp16
        };
    }

    static H4BudgetSpec U1SmallBudget()
    {
        return new H4BudgetSpec {
            Tier0TotalBytes = 2UL * U1MiB,
            Tier0ReserveBytes = 256UL * U1KiB,
            Tier1TotalBytes = 2UL * U1MiB,
            Tier1ReserveBytes = 256UL * U1KiB,
            Tier2TotalBytes = 4UL * U1MiB,
            Tier2ReserveBytes = 256UL * U1KiB
        };
    }

    static H4Assignment[] U1SentinelAssignments(int count)
    {
        var arr = new H4Assignment[count];
        for (int i = 0; i < count; i++) {
            arr[i] = new H4Assignment {
                LayerId = 0xA5A5A5A5u,
                ExpertId = 0xA5A5A5A5u,
                Rank = 0xA5A5A5A5u,
                Tier = 0xA5,
                WeightBytes = 0xA5A5A5A5A5A5A5A5UL,
                Freq = -999.0
            };
        }
        return arr;
    }

    static bool U1IsAllSentinel(H4Assignment[] arr)
    {
        for (int i = 0; i < arr.Length; i++) {
            if (arr[i].LayerId != 0xA5A5A5A5u || arr[i].ExpertId != 0xA5A5A5A5u ||
                arr[i].Rank != 0xA5A5A5A5u || arr[i].Tier != 0xA5 ||
                arr[i].WeightBytes != 0xA5A5A5A5A5A5A5A5UL || arr[i].Freq != -999.0) {
                return false;
            }
        }
        return true;
    }

    static H4PlanSummary U1SentinelSummary()
    {
        return new H4PlanSummary {
            TotalExperts = 0xA5A5A5A5u,
            Tier0Experts = 0xA5A5A5A5u,
            RouterTier = 0xA5,
            RouterDtype = 0xA5,
            ConservationVerified = 0xA5,
            DisjointVerified = 0xA5
        };
    }

    static H4OlsFit U1MakeLineFit(double interceptUs, double bwGbps)
    {
        double slope = (bwGbps > 0.0) ? (1.0 / (bwGbps * 1000.0)) : 0.0;
        var s = new[] {
            new H4OlsSample { Bytes = 4096.0, TimeUs = interceptUs + slope * 4096.0 },
            new H4OlsSample { Bytes = 65536.0, TimeUs = interceptUs + slope * 65536.0 },
            new H4OlsSample { Bytes = 1048576.0, TimeUs = interceptUs + slope * 1048576.0 },
            new H4OlsSample { Bytes = 8388608.0, TimeUs = interceptUs + slope * 8388608.0 }
        };
        var f = default(H4OlsFit);
        H4AsymmetricMoEPlannerService.OlsFit4Pt(s, ref f);
        return f;
    }

    static void CheckTrackU1H4RouterDtypeAndMasks()
    {
        H4Dtype[] rejected = {
            H4Dtype.Invalid, H4Dtype.Bf16, H4Dtype.Q8_0, H4Dtype.Q4_K,
            H4Dtype.Q4_0, H4Dtype.Q6_K, H4Dtype.Mxfp4, H4Dtype.Nvfp4,
            H4Dtype.Mxfp8, H4Dtype.Fp8E4m3fn, H4Dtype.Fp8E4m3fnuz,
            H4Dtype.Int8, H4Dtype.Int4, (H4Dtype)99
        };
        var b = U1SmallBudget();
        foreach (var dt in rejected) {
            var m = U1SmallModel(dt);
            var experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 17u);
            var assigns = U1SentinelAssignments(8);
            var summary = U1SentinelSummary();
            Check(!H4AsymmetricMoEPlannerService.IsRouterDtypeAllowed(dt) &&
                  H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref summary) == H4Status.ErrRouterDtypeRejected &&
                  U1IsAllSentinel(assigns) && summary.Equals(U1SentinelSummary()),
                  "U1 H4 rejects router dtype " + dt + " fail-closed with sentinel preserved");
        }

        foreach (var dt in new[] { H4Dtype.Fp16, H4Dtype.Fp32 }) {
            var m = U1SmallModel(dt);
            var experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 17u);
            var assigns = U1SentinelAssignments(8);
            var summary = U1SentinelSummary();
            Check(H4AsymmetricMoEPlannerService.IsRouterDtypeAllowed(dt) &&
                  H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref summary) == H4Status.Ok &&
                  summary.RouterTier == (byte)H4TierId.Tier0FastGpu &&
                  summary.RouterDtype == (byte)dt &&
                  summary.ConservationVerified == 1 && summary.DisjointVerified == 1 &&
                  summary.Tier0Experts + summary.Tier1Experts + summary.Tier2Experts == 8u,
                  "U1 H4 allows " + dt + " router pinned strictly to Tier 0");
        }

        var mm = U1SmallModel(H4Dtype.Fp16);
        var bm = U1SmallBudget();
        mm.ExpertDtype = H4Dtype.Fp8E4m3fn;
        bm.Tier0SupportedDtypesMask = H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp16) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp32) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Q4_K);
        var ex = U1BuildSyntheticExperts(in mm, 256UL * U1KiB, 19u);
        var asg = U1SentinelAssignments(8);
        var sum = U1SentinelSummary();
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in mm, in bm, ex, 8u, asg, 8u, ref sum) == H4Status.ErrDtypeMismatch &&
              U1IsAllSentinel(asg) && sum.Equals(U1SentinelSummary()),
              "U1 H4 rejects FP8 experts on sm_75 mask");

        mm.ExpertDtype = H4Dtype.Fp8E4m3fnuz;
        bm.Tier0SupportedDtypesMask = H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp16) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp8E4m3fn);
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in mm, in bm, ex, 8u, asg, 8u, ref sum) == H4Status.ErrDtypeMismatch &&
              U1IsAllSentinel(asg),
              "U1 H4 refuses conflating FP8_E4M3FNUZ with FP8_E4M3FN");

        mm.ExpertDtype = H4Dtype.Nvfp4;
        bm.Tier0SupportedDtypesMask = H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp16) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Mxfp4);
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in mm, in bm, ex, 8u, asg, 8u, ref sum) == H4Status.ErrDtypeMismatch &&
              U1IsAllSentinel(asg),
              "U1 H4 refuses conflating NVFP4 with MXFP4");
    }

    static bool RunU1RigScenario(
        in H4ModelSpec model,
        in H4BudgetSpec budget,
        ulong expertWeightBytes,
        uint seed,
        bool expectT0,
        bool expectT1,
        bool expectT2)
    {
        uint n = model.NumLayers * model.ExpertsPerLayer;
        var experts = U1BuildSyntheticExperts(in model, expertWeightBytes, seed);
        var assigns = U1SentinelAssignments((int)n);
        var summary = U1SentinelSummary();

        if (H4AsymmetricMoEPlannerService.PlanResidency(in model, in budget, experts, n, assigns, n, ref summary) != H4Status.Ok) return false;
        if (H4AsymmetricMoEPlannerService.VerifyResidency(in model, in budget, assigns, n) != H4Status.Ok) return false;
        if (summary.TotalExperts != n) return false;
        if (summary.Tier0Experts + summary.Tier1Experts + summary.Tier2Experts != n) return false;
        if (expectT0 && summary.Tier0Experts == 0u) return false;
        if (expectT1 && summary.Tier1Experts == 0u) return false;
        if (expectT2 ? (summary.Tier2Experts == 0u) : (summary.Tier2Experts != 0u)) return false;
        if (summary.Tier0UsedBytes + summary.Tier0FreeBytes != summary.Tier0UsableBytes) return false;
        if (summary.Tier1UsedBytes + summary.Tier1FreeBytes != summary.Tier1UsableBytes) return false;
        if (summary.Tier2ExpertBytes + summary.Tier2FreeBytes != summary.Tier2UsableBytes) return false;

        double[] minF = { 1e300, 1e300, 1e300 };
        double[] maxF = { -1.0, -1.0, -1.0 };
        uint[] cnt = new uint[3];
        for (uint i = 0u; i < n; i++) {
            if (assigns[i].LayerId != i / model.ExpertsPerLayer || assigns[i].ExpertId != i % model.ExpertsPerLayer) return false;
            byte t = assigns[i].Tier;
            if (t > 2) return false;
            if (assigns[i].Freq < minF[t]) minF[t] = assigns[i].Freq;
            if (assigns[i].Freq > maxF[t]) maxF[t] = assigns[i].Freq;
            cnt[t]++;
        }
        if (cnt[0] != summary.Tier0Experts || cnt[1] != summary.Tier1Experts || cnt[2] != summary.Tier2Experts) return false;
        if (cnt[0] > 0u && cnt[1] > 0u && minF[0] < maxF[1]) return false;
        if (cnt[1] > 0u && cnt[2] > 0u && minF[1] < maxF[2]) return false;
        if (Math.Abs((summary.Tier0FreqShare + summary.Tier1FreqShare + summary.Tier2FreqShare) - 1.0) > 1e-12) return false;

        assigns[0].Tier = 3;
        if (H4AsymmetricMoEPlannerService.VerifyResidency(in model, in budget, assigns, n) != H4Status.ErrConservationViolated) return false;
        assigns[0].Tier = 0;

        assigns[1].LayerId = assigns[0].LayerId;
        assigns[1].ExpertId = assigns[0].ExpertId;
        if (H4AsymmetricMoEPlannerService.VerifyResidency(in model, in budget, assigns, n) != H4Status.ErrDuplicateExpert) return false;
        assigns[1].LayerId = 1u / model.ExpertsPerLayer;
        assigns[1].ExpertId = 1u % model.ExpertsPerLayer;

        if (H4AsymmetricMoEPlannerService.VerifyResidency(in model, in budget, assigns, n - 1u) != H4Status.ErrConservationViolated) return false;

        assigns[0].WeightBytes = budget.Tier0TotalBytes + 1UL;
        if (H4AsymmetricMoEPlannerService.VerifyResidency(in model, in budget, assigns, n) != H4Status.ErrConservationViolated) return false;
        return true;
    }

    static void CheckTrackU1H4ThreeTierRigsAndConservation()
    {
        var mistral = new H4ModelSpec {
            NumLayers = 40u,
            ExpertsPerLayer = 128u,
            TopK = 4u,
            HiddenDim = 4096u,
            DenseSpineBytes = 4UL * U1GiB,
            RouterBytes = 40UL * 128UL * 4096UL * 2UL,
            HotKvBytes = 4UL * U1GiB,
            Tier1KvBytes = 1UL * U1GiB,
            RouterDtype = H4Dtype.Fp16,
            ExpertDtype = H4Dtype.Mxfp4,
            ActivationDtype = H4Dtype.Bf16
        };
        var qwenTitan = new H4ModelSpec {
            NumLayers = 48u,
            ExpertsPerLayer = 128u,
            TopK = 8u,
            HiddenDim = 2048u,
            DenseSpineBytes = 3435973836UL,
            RouterBytes = 48UL * 128UL * 2048UL * 4UL,
            HotKvBytes = 12UL * U1GiB,
            Tier1KvBytes = 2UL * U1GiB,
            RouterDtype = H4Dtype.Fp32,
            ExpertDtype = H4Dtype.Q4_K,
            ActivationDtype = H4Dtype.Fp16
        };
        var qwen5090 = qwenTitan;
        qwen5090.HotKvBytes = 20UL * U1GiB;

        var titanB70 = new H4BudgetSpec {
            Tier0TotalBytes = 24UL * U1GiB,
            Tier0ReserveBytes = 2UL * U1GiB,
            Tier1TotalBytes = 32UL * U1GiB,
            Tier1ReserveBytes = 2UL * U1GiB,
            Tier2TotalBytes = 64UL * U1GiB,
            Tier2ReserveBytes = 4UL * U1GiB,
            Tier0SupportedDtypesMask = H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp32) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Fp16) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Q4_K) |
                                       H4AsymmetricMoEPlannerService.DtypeBit(H4Dtype.Mxfp4)
        };
        var r5090B70 = new H4BudgetSpec {
            Tier0TotalBytes = 32UL * U1GiB,
            Tier0ReserveBytes = 2UL * U1GiB,
            Tier1TotalBytes = 32UL * U1GiB,
            Tier1ReserveBytes = 2UL * U1GiB,
            Tier2TotalBytes = 64UL * U1GiB,
            Tier2ReserveBytes = 4UL * U1GiB
        };
        var b70Rx9060Ram = new H4BudgetSpec {
            Tier0TotalBytes = 32UL * U1GiB,
            Tier0ReserveBytes = 2UL * U1GiB,
            Tier1TotalBytes = 16UL * U1GiB,
            Tier1ReserveBytes = 2UL * U1GiB,
            Tier2TotalBytes = 64UL * U1GiB,
            Tier2ReserveBytes = 4UL * U1GiB
        };

        Check(RunU1RigScenario(in mistral, in titanB70, 9728000UL, 101u, true, true, true),
              "U1 H4 Mistral5Nano-95B-like on TITAN-RTX-24G+B70-32G+RAM passes conservation & tamper audits");
        Check(RunU1RigScenario(in mistral, in r5090B70, 9728000UL, 101u, true, true, false),
              "U1 H4 Mistral5Nano-95B-like on RTX5090-32G+B70-32G fits all experts in VRAM (T2=0)");
        Check(RunU1RigScenario(in qwenTitan, in titanB70, 1730304UL, 202u, true, true, false),
              "U1 H4 Qwen3-30B-A3B-like (12G KV) on TITAN-RTX-24G+B70-32G fits in VRAM");
        Check(RunU1RigScenario(in qwen5090, in r5090B70, 1730304UL, 202u, true, true, false),
              "U1 H4 Qwen3-30B-A3B-like (20G KV) on RTX5090-32G+B70-32G fits in VRAM");
        Check(RunU1RigScenario(in mistral, in b70Rx9060Ram, 9728000UL, 303u, true, true, true),
              "U1 H4 Mistral5Nano-95B-like on B70-32G+RX9060XT-16G+RAM-64G places disjoint 3-tier experts cleanly");
    }

    static void CheckTrackU1H4DeterminismAndHeterogeneous()
    {
        var m = U1SmallModel(H4Dtype.Fp32);
        var b = U1SmallBudget();
        var fwd = new H4ExpertEntry[8];
        var rev = new H4ExpertEntry[8];
        for (uint i = 0u; i < 8u; i++) {
            fwd[i] = new H4ExpertEntry { LayerId = i / 4u, ExpertId = i % 4u, WeightBytes = 256UL * U1KiB, Freq = 0.0 };
            rev[7u - i] = fwd[i];
        }
        var a1 = new H4Assignment[8];
        var a2 = new H4Assignment[8];
        var s1 = default(H4PlanSummary);
        var s2 = default(H4PlanSummary);
        bool ok = H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, fwd, 8u, a1, 8u, ref s1) == H4Status.Ok &&
                  H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, rev, 8u, a2, 8u, ref s2) == H4Status.Ok &&
                  s1.Equals(s2) && s1.Tier0FreqShare == 0.0 && s1.Tier1FreqShare == 0.0 && s1.Tier2FreqShare == 0.0;
        for (uint i = 0u; i < 8u; i++) ok &= a1[i].Equals(a2[i]) && a1[i].Rank == i;
        Check(ok, "U1 H4 zero-freq cold-start is permutation-invariant with ascending (layer, expert) tie-break");

        for (uint i = 0u; i < 8u; i++) {
            fwd[i] = new H4ExpertEntry {
                LayerId = i / 4u,
                ExpertId = i % 4u,
                WeightBytes = (i == 1u) ? (512UL * U1KiB) : (256UL * U1KiB),
                Freq = 8u - i
            };
        }
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, fwd, 8u, a1, 8u, ref s1) == H4Status.Ok &&
              a1[0].Tier == 0 && a1[1].Tier == 1 && a1[2].Tier == 1 &&
              H4AsymmetricMoEPlannerService.VerifyResidency(in m, in b, a1, 8u) == H4Status.Ok,
              "U1 H4 heterogeneous expert sizes preserve strict monotonic tier packing");
    }

    static void CheckTrackU1H4OlsFit4PtAndGuards()
    {
        var exact = new[] {
            new H4OlsSample { Bytes = 4096.0, TimeUs = 14.2 + 2.0e-5 * 4096.0 },
            new H4OlsSample { Bytes = 65536.0, TimeUs = 14.2 + 2.0e-5 * 65536.0 },
            new H4OlsSample { Bytes = 1048576.0, TimeUs = 14.2 + 2.0e-5 * 1048576.0 },
            new H4OlsSample { Bytes = 4194304.0, TimeUs = 14.2 + 2.0e-5 * 4194304.0 }
        };
        var fit = default(H4OlsFit);
        double pred = 0.0;
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(exact, ref fit) == H4Status.Ok &&
              fit.Valid == 1 && Math.Abs(fit.InterceptUs - 14.2) < 1e-10 &&
              Math.Abs(fit.SlopeUsPerByte - 2.0e-5) < 1e-15 &&
              Math.Abs(fit.EffBandwidthGbps - 50.0) < 1e-10 &&
              Math.Abs(fit.RSquared - 1.0) < 1e-12 && fit.WapePct < 1e-12 &&
              H4AsymmetricMoEPlannerService.OlsPredictUs(in fit, 1048576.0, ref pred) == H4Status.Ok &&
              Math.Abs(pred - (14.2 + 2.0e-5 * 1048576.0)) < 1e-10,
              "U1 H4 4-pt OLS recovers exact 50.0 GB/s line with R2=1 and WAPE=0");

        var flat = new[] {
            new H4OlsSample { Bytes = 4096.0, TimeUs = 15.0 },
            new H4OlsSample { Bytes = 8192.0, TimeUs = 15.0 },
            new H4OlsSample { Bytes = 16384.0, TimeUs = 15.0 },
            new H4OlsSample { Bytes = 32768.0, TimeUs = 15.0 }
        };
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(flat, ref fit) == H4Status.Ok &&
              fit.SlopeUsPerByte == 0.0 && fit.EffBandwidthGbps == 0.0 &&
              Math.Abs(fit.InterceptUs - 15.0) < 1e-12 && Math.Abs(fit.RSquared - 1.0) < 1e-12,
              "U1 H4 4-pt OLS handles flat constant zero-slope line cleanly");

        var noisy = new[] {
            new H4OlsSample { Bytes = 100000.0, TimeUs = 15.0 + 100000.0 / 608000.0 + 0.25 },
            new H4OlsSample { Bytes = 500000.0, TimeUs = 15.0 + 500000.0 / 608000.0 - 0.18 },
            new H4OlsSample { Bytes = 2000000.0, TimeUs = 15.0 + 2000000.0 / 608000.0 + 0.30 },
            new H4OlsSample { Bytes = 8000000.0, TimeUs = 15.0 + 8000000.0 / 608000.0 - 0.22 }
        };
        double sx = 0.0, sy = 0.0, sxx = 0.0, sxy = 0.0;
        for (int i = 0; i < 4; i++) { sx += noisy[i].Bytes; sy += noisy[i].TimeUs; }
        for (int i = 0; i < 4; i++) {
            double dx = noisy[i].Bytes - sx * 0.25;
            double dy = noisy[i].TimeUs - sy * 0.25;
            sxx += dx * dx; sxy += dx * dy;
        }
        double refSlope = sxy / sxx;
        double refInt = (sy * 0.25) - refSlope * (sx * 0.25);
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(noisy, ref fit) == H4Status.Ok &&
              Math.Abs(fit.SlopeUsPerByte - refSlope) < 1e-16 &&
              Math.Abs(fit.InterceptUs - refInt) < 1e-11 &&
              fit.WapePct < 2.0 && fit.RSquared > 0.99,
              "U1 H4 noisy 608 GB/s 4-pt OLS matches textbook formula with WAPE < 2% and R2 > 0.99");

        var shifted = new[] {
            new H4OlsSample { Bytes = 1000000.0, TimeUs = 10.0 + 1.0e-5 * 1000000.0 },
            new H4OlsSample { Bytes = 1004096.0, TimeUs = 10.0 + 1.0e-5 * 1004096.0 },
            new H4OlsSample { Bytes = 1016384.0, TimeUs = 10.0 + 1.0e-5 * 1016384.0 },
            new H4OlsSample { Bytes = 1065536.0, TimeUs = 10.0 + 1.0e-5 * 1065536.0 }
        };
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(shifted, ref fit) == H4Status.Ok &&
              Math.Abs(fit.InterceptUs - 10.0) < 1e-9 &&
              Math.Abs(fit.SlopeUsPerByte - 1.0e-5) < 1e-14,
              "U1 H4 centered 4-pt OLS stays accurate on shifted large-X inputs");

        var fitSentinel = new H4OlsFit { InterceptUs = -777.0, SlopeUsPerByte = -888.0, Valid = 0xA5 };
        fit = fitSentinel;
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(null, ref fit) == H4Status.ErrNullArg && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects null samples preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 4096.0, TimeUs = 10.0 }, new H4OlsSample { Bytes = 4096.0, TimeUs = 12.0 },
            new H4OlsSample { Bytes = 4096.0, TimeUs = 11.0 }, new H4OlsSample { Bytes = 4096.0, TimeUs = 13.0 }
        }, ref fit) == H4Status.ErrSingularX && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects identical X (singular) preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 1e8, TimeUs = 10.0 }, new H4OlsSample { Bytes = 1e8 + 1.0, TimeUs = 11.0 },
            new H4OlsSample { Bytes = 1e8 + 2.0, TimeUs = 12.0 }, new H4OlsSample { Bytes = 1e8 + 3.0, TimeUs = 13.0 }
        }, ref fit) == H4Status.ErrSingularX && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects ill-conditioned X preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = U1Nan(), TimeUs = 1.0 }, new H4OlsSample { Bytes = 2.0, TimeUs = 2.0 },
            new H4OlsSample { Bytes = 3.0, TimeUs = 3.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 4.0 }
        }, ref fit) == H4Status.ErrNonFinite && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects NaN bytes preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 1.0, TimeUs = 1.0 }, new H4OlsSample { Bytes = 2.0, TimeUs = U1PInf() },
            new H4OlsSample { Bytes = 3.0, TimeUs = 3.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 4.0 }
        }, ref fit) == H4Status.ErrNonFinite && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects +Infinity time preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = U1NInf(), TimeUs = 1.0 }, new H4OlsSample { Bytes = 2.0, TimeUs = 2.0 },
            new H4OlsSample { Bytes = 3.0, TimeUs = 3.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 4.0 }
        }, ref fit) == H4Status.ErrNonFinite && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects -Infinity bytes preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = -1.0, TimeUs = 1.0 }, new H4OlsSample { Bytes = 2.0, TimeUs = 2.0 },
            new H4OlsSample { Bytes = 3.0, TimeUs = 3.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 4.0 }
        }, ref fit) == H4Status.ErrInvalidSample && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects negative bytes preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 1.0, TimeUs = -0.5 }, new H4OlsSample { Bytes = 2.0, TimeUs = 2.0 },
            new H4OlsSample { Bytes = 3.0, TimeUs = 3.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 4.0 }
        }, ref fit) == H4Status.ErrInvalidSample && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects negative time preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 1.0, TimeUs = 0.0 }, new H4OlsSample { Bytes = 2.0, TimeUs = 0.0 },
            new H4OlsSample { Bytes = 3.0, TimeUs = 0.0 }, new H4OlsSample { Bytes = 4.0, TimeUs = 0.0 }
        }, ref fit) == H4Status.ErrDegenerateFit && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects zero mean latency preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsFit4Pt(new[] {
            new H4OlsSample { Bytes = 4096.0, TimeUs = 50.0 }, new H4OlsSample { Bytes = 8192.0, TimeUs = 40.0 },
            new H4OlsSample { Bytes = 16384.0, TimeUs = 30.0 }, new H4OlsSample { Bytes = 32768.0, TimeUs = 20.0 }
        }, ref fit) == H4Status.ErrNegativeSlope && fit.Equals(fitSentinel),
              "U1 H4 OLS rejects negative slope preserving sentinel");

        const double predSentinel = -12345.0;
        pred = predSentinel;
        var badFit = new H4OlsFit();
        Check(H4AsymmetricMoEPlannerService.OlsPredictUs(in badFit, 1024.0, ref pred) == H4Status.ErrInvalidFit && pred == predSentinel,
              "U1 H4 OlsPredictUs rejects invalid fit preserving sentinel");
        badFit.Valid = 1; badFit.InterceptUs = -5.0; badFit.SlopeUsPerByte = 0.001;
        Check(H4AsymmetricMoEPlannerService.OlsPredictUs(in badFit, 10.0, ref pred) == H4Status.ErrNegativePrediction && pred == predSentinel,
              "U1 H4 OlsPredictUs rejects negative predicted latency preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.OlsPredictUs(in badFit, -1.0, ref pred) == H4Status.ErrInvalidSample &&
              H4AsymmetricMoEPlannerService.OlsPredictUs(in badFit, U1Nan(), ref pred) == H4Status.ErrNonFinite &&
              pred == predSentinel,
              "U1 H4 OlsPredictUs rejects negative and NaN bytes preserving sentinel");
        badFit.SlopeUsPerByte = -1.0;
        Check(H4AsymmetricMoEPlannerService.OlsPredictUs(in badFit, 10.0, ref pred) == H4Status.ErrNegativeSlope && pred == predSentinel,
              "U1 H4 OlsPredictUs rejects negative slope preserving sentinel");
    }

    static void CheckTrackU1H4DispatchCrossoverAndSweep()
    {
        ulong row = 0UL, tbytes = 0UL;
        Check(H4AsymmetricMoEPlannerService.ActivationRowBytes(2048u, H4Dtype.Fp16, ref row) == H4Status.Ok && row == 4096UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(4096u, H4Dtype.Bf16, ref row) == H4Status.Ok && row == 8192UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(5120u, H4Dtype.Fp16, ref row) == H4Status.Ok && row == 10240UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(4096u, H4Dtype.Fp32, ref row) == H4Status.Ok && row == 16384UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(4096u, H4Dtype.Q8_0, ref row) == H4Status.Ok && row == 4352UL &&
              H4AsymmetricMoEPlannerService.ActivationTensorBytes(4u, 4096u, H4Dtype.Bf16, ref tbytes) == H4Status.Ok && tbytes == 32768UL,
              "U1 H4 activation row/tensor byte helpers match FP16/BF16/FP32/Q8_0 exactly");

        row = 0xA5A5UL; tbytes = 0xA5A5UL;
        Check(H4AsymmetricMoEPlannerService.ActivationRowBytes(4097u, H4Dtype.Q8_0, ref row) == H4Status.ErrInvalidModel && row == 0xA5A5UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(0u, H4Dtype.Fp16, ref row) == H4Status.ErrInvalidModel && row == 0xA5A5UL &&
              H4AsymmetricMoEPlannerService.ActivationRowBytes(4096u, H4Dtype.Fp8E4m3fn, ref row) == H4Status.ErrInvalidDtype && row == 0xA5A5UL &&
              H4AsymmetricMoEPlannerService.ActivationTensorBytes(uint.MaxValue, uint.MaxValue, H4Dtype.Fp32, ref tbytes) == H4Status.ErrOverflow && tbytes == 0xA5A5UL,
              "U1 H4 activation helpers reject misaligned Q8_0, zero hidden dim, FP8, and overflow");

        const ulong expertBytes = 1730304UL;
        var input = new H4DispatchInput {
            BatchM = 1u,
            HiddenDim = 4096u,
            NumLayerExperts = 128u,
            TopK = 8u,
            ActiveTier1Experts = 1u,
            Tier1RoutedTokens = 1u,
            PrefillSwitchM = 350u,
            ActivationDtype = H4Dtype.Bf16,
            ExpertWeightBytes = expertBytes,
            LinkActFit = U1MakeLineFit(15.0, 30.0),
            LinkWeightFit = U1MakeLineFit(20.0, 50.0),
            Tier0ExecFit = U1MakeLineFit(2.0, 1350.0),
            Tier1ExecFit = U1MakeLineFit(5.0, 450.0),
            UseTokenComputeFits = 1,
            Tier0TokExecFit = U1MakeLineFit(0.0, 25.0),
            Tier1TokExecFit = U1MakeLineFit(0.0, 6.25),
            Tier0LocalBusyUs = 45.0
        };
        var plan = default(H4DispatchPlan);
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok &&
              plan.ActRowBytes == 8192UL && plan.ActBytesRoundtrip == 16384UL &&
              plan.WeightBytesTotal == expertBytes && plan.ActCrossoverTokens == 105UL &&
              plan.ActBytesSmaller == 1 && plan.Mode == H4DispatchMode.ActivationShip &&
              plan.PrefillZoneEntered == 0 && plan.OverlapHiddenUs > 0.0,
              "U1 H4 single-expert dispatch crossover lands at 105 tokens with overlap hiding");

        input.BatchM = 106u; input.ActiveTier1Experts = 1u; input.Tier1RoutedTokens = 106u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok && plan.ActBytesSmaller == 0,
              "U1 H4 byte comparison flips strictly at n_e = 106 tokens");

        input.BatchM = 1u; input.ActiveTier1Experts = 0u; input.Tier1RoutedTokens = 0u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok &&
              plan.Mode == H4DispatchMode.LocalOnly && Math.Abs(plan.SelectedLayerUs - 45.0) < 1e-12,
              "U1 H4 zero Tier-1 hits selects LocalOnly");

        uint[] sweep = { 1u, 8u, 64u, 299u, 300u, 350u, 400u, 1024u };
        bool sweepOk = true;
        foreach (uint m in sweep) {
            uint l1 = m * 4u;
            uint u1 = l1 < 64u ? l1 : 64u;
            input.BatchM = m; input.ActiveTier1Experts = u1; input.Tier1RoutedTokens = l1;
            input.Tier0LocalBusyUs = 45.0 + 0.15 * m;
            sweepOk &= H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok;
            if (m < 350u) sweepOk &= plan.PrefillZoneEntered == 0 && plan.Mode == H4DispatchMode.ActivationShip;
            else sweepOk &= plan.PrefillZoneEntered == 1 && plan.Mode == H4DispatchMode.PrefillWeightStream && plan.WeightLayerUs <= plan.ActLayerUs;
        }
        Check(sweepOk, "U1 H4 AdaOffload M=1..1024 sweep switches cleanly at switch_m=350");

        input.BatchM = 300u; input.ActiveTier1Experts = 64u; input.Tier1RoutedTokens = 1200u; input.PrefillSwitchM = 300u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok &&
              plan.PrefillZoneEntered == 1 && plan.Mode == H4DispatchMode.ActivationShip,
              "U1 H4 switch_m=300 cost-aware guard keeps ActivationShip when still cheaper");

        input.BatchM = 400u; input.Tier1RoutedTokens = 1600u; input.PrefillSwitchM = 400u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok &&
              plan.PrefillZoneEntered == 1 && plan.Mode == H4DispatchMode.PrefillWeightStream,
              "U1 H4 switch_m=400 switches to PrefillWeightStream when cheaper");

        var sentinelPlan = new H4DispatchPlan { Mode = (H4DispatchMode)0xA5, Valid = 0xA5, ActRowBytes = 0xA5A5UL };
        plan = sentinelPlan;
        input.PrefillSwitchM = 299u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.ErrInvalidThreshold && plan.Equals(sentinelPlan),
              "U1 H4 prefill_switch_m == 299 rejected fail-closed");
        input.PrefillSwitchM = 401u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.ErrInvalidThreshold && plan.Equals(sentinelPlan),
              "U1 H4 prefill_switch_m == 401 rejected fail-closed");

        input.PrefillSwitchM = 350u; input.BatchM = 1u; input.ActiveTier1Experts = 4u; input.Tier1RoutedTokens = 4u; input.Tier2CpuUs = 9999.0;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in input, ref plan) == H4Status.Ok &&
              Math.Abs(plan.ActLayerUs - 9999.0) < 1e-12 &&
              Math.Abs(plan.WeightLayerUs - 9999.0) < 1e-12 &&
              Math.Abs(plan.SelectedLayerUs - 9999.0) < 1e-12,
              "U1 H4 3-branch AdaOffload max equation reflects dominant Tier-2 CPU latency");
    }

    static void CheckTrackU1H4NegativeGuardsAndSentinels()
    {
        var m = U1SmallModel(H4Dtype.Fp16);
        var b = U1SmallBudget();
        var experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 303u);
        var assigns = U1SentinelAssignments(8);
        var sum = U1SentinelSummary();
        var sentSum = U1SentinelSummary();

        ulong scratchSz = 0UL;
        H4AsymmetricMoEPlannerService.PlanScratchBytes(8u, ref scratchSz);
        var scratch = new byte[2048];

        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, null, 8u, assigns, 8u, ref sum) == H4Status.ErrNullArg &&
              U1IsAllSentinel(assigns) && sum.Equals(sentSum) &&
              H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, null, 8u, ref sum) == H4Status.ErrNullArg,
              "U1 H4 PlanResidency rejects null experts/output buffers preserving sentinel");
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, scratch, scratchSz, 0, assigns, 7u, ref sum) == H4Status.ErrBufferTooSmall &&
              H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, scratch, scratchSz - 1UL, 0, assigns, 8u, ref sum) == H4Status.ErrBufferTooSmall &&
              H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, scratch, scratchSz, 1, assigns, 8u, ref sum) == H4Status.ErrMisalignedScratch &&
              U1IsAllSentinel(assigns),
              "U1 H4 PlanResidency enforces truncation, scratch size, and 8-byte alignment guards");

        ulong szOut = 0xA5A5A5A5UL;
        var mo = m; mo.NumLayers = 0x10000000u; mo.ExpertsPerLayer = 0x10000000u;
        Check(H4AsymmetricMoEPlannerService.PlanScratchBytes(uint.MaxValue, ref szOut) == H4Status.ErrInvalidModel && szOut == 0xA5A5A5A5UL &&
              H4AsymmetricMoEPlannerService.PlanResidency(in mo, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrInvalidModel,
              "U1 H4 rejects huge layer*expert geometry overflow");

        mo = m; mo.DenseSpineBytes = ulong.MaxValue - 10UL; mo.RouterBytes = 100UL;
        var bo = b; bo.Tier0TotalBytes = ulong.MaxValue; bo.Tier0ReserveBytes = 0UL;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in mo, in bo, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrOverflow,
              "U1 H4 rejects Tier-0 fixed footprint uint64 overflow");

        experts[0].WeightBytes = (ulong.MaxValue / 2UL) + 1UL;
        experts[1].WeightBytes = (ulong.MaxValue / 2UL) + 1UL;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrOverflow &&
              U1IsAllSentinel(assigns),
              "U1 H4 rejects summed expert weight_bytes overflow preserving sentinel");

        experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 303u);
        var bu = b; bu.Tier0ReserveBytes = bu.Tier0TotalBytes + 1UL;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in bu, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrBudgetUnderflow,
              "U1 H4 rejects Tier-0 reserve > total");
        bu = b; bu.Tier0TotalBytes = 512UL * U1KiB;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in bu, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrBudgetUnderflow,
              "U1 H4 rejects Tier-0 insufficient for spine + router + hot KV");
        bu = b; bu.Tier1ReserveBytes = bu.Tier1TotalBytes;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in bu, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrBudgetUnderflow,
              "U1 H4 rejects Tier-1 insufficient for tier1 KV reserve");
        bu = b; bu.Tier2TotalBytes = 0UL; bu.Tier2ReserveBytes = 0UL; bu.Tier0TotalBytes = 1536UL * U1KiB; bu.Tier1TotalBytes = 512UL * U1KiB;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in bu, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrExceedsAllTiers &&
              U1IsAllSentinel(assigns),
              "U1 H4 rejects models exceeding combined Tier 0+1+2 capacity");

        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 7u, assigns, 8u, ref sum) == H4Status.ErrMissingExpert &&
              H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 9u, assigns, 8u, ref sum) == H4Status.ErrInvalidModel,
              "U1 H4 rejects missing and extra expert counts");
        experts[1].LayerId = experts[0].LayerId; experts[1].ExpertId = experts[0].ExpertId;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrDuplicateExpert,
              "U1 H4 rejects duplicate (layer_id, expert_id) entry");
        experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 303u); experts[2].LayerId = m.NumLayers;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrExpertOutOfRange,
              "U1 H4 rejects out-of-range layer_id");
        experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 303u); experts[3].WeightBytes = 0UL;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrInvalidExpertSize,
              "U1 H4 rejects zero expert weight_bytes");
        experts = U1BuildSyntheticExperts(in m, 256UL * U1KiB, 303u); experts[4].Freq = U1Nan();
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrNonFinite,
              "U1 H4 rejects NaN expert frequency");
        experts[4].Freq = U1PInf();
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrNonFinite,
              "U1 H4 rejects +Infinity expert frequency");
        experts[4].Freq = -0.01;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrInvalidFreq,
              "U1 H4 rejects negative expert frequency");
        experts[4].Freq = 1.0e308; experts[5].Freq = 1.0e308;
        Check(H4AsymmetricMoEPlannerService.PlanResidency(in m, in b, experts, 8u, assigns, 8u, ref sum) == H4Status.ErrNonFinite &&
              U1IsAllSentinel(assigns),
              "U1 H4 rejects overflowing summed expert frequencies preserving sentinel");

        var din = new H4DispatchInput {
            BatchM = 4u,
            HiddenDim = 4096u,
            NumLayerExperts = 128u,
            TopK = 8u,
            ActiveTier1Experts = 4u,
            Tier1RoutedTokens = 3u,
            PrefillSwitchM = 350u,
            ActivationDtype = H4Dtype.Bf16,
            ExpertWeightBytes = 1730304UL,
            LinkActFit = U1MakeLineFit(15.0, 30.0),
            LinkWeightFit = U1MakeLineFit(20.0, 50.0),
            Tier0ExecFit = U1MakeLineFit(2.0, 1350.0),
            Tier1ExecFit = U1MakeLineFit(5.0, 450.0)
        };
        var dSent = new H4DispatchPlan { Mode = (H4DispatchMode)0xA5, Valid = 0xA5 };
        var dplan = dSent;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidDispatch && dplan.Equals(dSent),
              "U1 H4 PlanDispatch rejects L1 < U1 preserving sentinel");
        din.Tier1RoutedTokens = 33u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidDispatch,
              "U1 H4 PlanDispatch rejects L1 > M * top_k");
        din.Tier1RoutedTokens = 4u; din.ExpertWeightBytes = ulong.MaxValue;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrOverflow,
              "U1 H4 PlanDispatch rejects U1 * weight_bytes overflow");
        din.ExpertWeightBytes = 1730304UL; din.Tier2CpuUs = -1.0;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidSample,
              "U1 H4 PlanDispatch rejects negative Tier-2 CPU time");
        din.Tier2CpuUs = 0.0; din.Tier0LocalBusyUs = U1Nan();
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrNonFinite,
              "U1 H4 PlanDispatch rejects NaN Tier-0 busy time");
        din.Tier0LocalBusyUs = 0.0; din.UseTokenComputeFits = 1;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidFit,
              "U1 H4 PlanDispatch rejects uninitialized token compute fits");
        din.UseTokenComputeFits = 2;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidDispatch,
              "U1 H4 PlanDispatch rejects invalid UseTokenComputeFits flag");
        din.UseTokenComputeFits = 0; din.ActiveTier1Experts = 0u; din.Tier1RoutedTokens = 1u;
        Check(H4AsymmetricMoEPlannerService.PlanDispatch(in din, ref dplan) == H4Status.ErrInvalidDispatch &&
              H4AsymmetricMoEPlannerService.StatusStr(H4Status.Ok) == "ok" &&
              H4AsymmetricMoEPlannerService.StatusStr((H4Status)999) != null &&
              dplan.Equals(dSent),
              "U1 H4 PlanDispatch rejects U1==0 with L1>0 and status strings are non-null");
    }
}
