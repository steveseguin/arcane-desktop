// Pure C# 7.3 port of k2_never_oom.{h,c} (MIT-0 reference oracle)
// K2 Never-OOM Split-Axis Pressure Governor & Win11 Commit Oracle.
// Zero external dependencies, zero unsafe code, overflow-checked ulong integer math.
// Includes clean integration helpers for FitCheckerService and ArcaneWorkbenchServices.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ArcaneDesktop
{
    internal enum K2Status
    {
        Ok = 0,
        ErrNullArg = 1,
        ErrInvalidConfig = 2,
        ErrInvalidSample = 3,
        ErrOverflow = 4,
        AdmitRejectTooLarge = 5
    }

    internal enum K2Pressure
    {
        Green = 0,
        Yellow = 1,
        Orange = 2,
        Red = 3
    }

    internal enum K2AxisId
    {
        Vram = 0,
        Ram = 1,
        Commit = 2,
        Count = 3
    }

    internal enum K2AxisStatus
    {
        Voted = 0,
        TelemetryAbsent = 1
    }

    internal enum K2Reason
    {
        None = 0,
        IgpuOrWsl2 = 1,
        VramMissing = 2,
        RamMissing = 3,
        NonWindows = 4,
        CommitMissing = 5,
        PdhMissingPerfInfoUsed = 6,
        AllAxesAbstained = 7
    }

    internal enum K2AdmissionDecision
    {
        Normal = 0,
        NoPrefetch = 1,
        QueueConcurrency = 2,
        SingleClampedCtx = 3,
        SingleAfterShed = 4
    }

    // High-level governor verdict mapped for FitChecker / Workbench consumers.
    internal enum K2GovernorVerdict
    {
        Ok = 0,
        Throttle = 1,
        Evict = 2,
        Refuse = 3
    }

    internal struct K2FreeThresholds
    {
        internal ulong YellowMiB;
        internal ulong OrangeMiB;
        internal ulong RedMiB;
    }

    internal struct K2CommitThresholds
    {
        internal K2FreeThresholds FreeMiB;
        internal uint RatioYellowPermille;
        internal uint RatioOrangePermille;
        internal uint RatioRedPermille;
    }

    internal struct K2Config
    {
        internal uint PollMs;
        internal uint RecoveryCleanPolls;
        internal uint MinGuaranteedCtx;
        internal ulong VramTotalMiB;
        internal ulong RamTotalMiB;
        internal K2FreeThresholds VramThr;
        internal K2FreeThresholds RamThr;
        internal K2CommitThresholds CommitThr;
        internal bool IsWindows;
        internal bool Enabled;
        internal bool ShadowOnly;
    }

    internal struct K2Sample
    {
        internal bool HasVramTotal { get; set; }
        internal ulong VramTotalMiB { get; set; }
        internal bool HasVramFree { get; set; }
        internal ulong VramFreeMiB { get; set; }

        internal bool HasDxgiBudget { get; set; }
        internal ulong DxgiBudgetMiB { get; set; }
        internal bool HasDxgiUsage { get; set; }
        internal ulong DxgiUsageMiB { get; set; }

        // Internal cumulative VRAM ledger (compute-runtime#1047 deferBacking guard).
        internal bool HasLedgerBudget { get; set; }
        internal ulong LedgerBudgetMiB { get; set; }
        internal bool HasLedgerCommitted { get; set; }
        internal ulong LedgerCommittedMiB { get; set; }

        internal bool HasRamTotal { get; set; }
        internal ulong RamTotalMiB { get; set; }
        internal bool HasRamAvail { get; set; }
        internal ulong RamAvailMiB { get; set; }

        internal bool HasCommitLimit { get; set; }
        internal ulong CommitLimitMiB { get; set; }
        internal bool HasCommitTotal { get; set; }
        internal ulong CommitTotalMiB { get; set; }
        internal bool HasPdhGpuCommit { get; set; }
        internal ulong PdhGpuCommitMiB { get; set; }

        internal bool IsWindows { get; set; }
        internal bool IsIgpuOrWsl2 { get; set; }
    }

    internal struct K2AxisVote
    {
        internal K2AxisStatus Status;
        internal K2Pressure Level;
        internal K2Reason Reason;
        internal ulong FreeMiB;
        internal ulong DeficitMiB;
    }

    internal struct K2AxisState
    {
        internal K2Pressure Current;
        internal uint CleanStreak;
        internal K2AxisVote LastVote;
    }

    internal struct K2Governor
    {
        internal K2Config Cfg;
        internal K2AxisState AxisVram;
        internal K2AxisState AxisRam;
        internal K2AxisState AxisCommit;
        internal K2Pressure CurrentState;
        internal uint CleanStreak;
        internal uint ActiveAxes;
        internal uint LastVotingAxes;
        internal ulong TotalPolls;
        internal ulong AbstainedPolls;
        internal ulong Escalations;
        internal ulong Recoveries;
        internal ulong DeadlocksPreventedTotal;
        internal bool Initialized;

        internal K2AxisState GetAxis(int index)
        {
            switch (index) {
                case 0: return AxisVram;
                case 1: return AxisRam;
                case 2: return AxisCommit;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        internal void SetAxis(int index, K2AxisState value)
        {
            switch (index) {
                case 0: AxisVram = value; break;
                case 1: AxisRam = value; break;
                case 2: AxisCommit = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    internal struct K2StepResult
    {
        internal K2Pressure State;
        internal K2Pressure RawState;
        internal K2AxisStatus TelemetryStatus;
        internal uint VotingAxes;
        internal uint ActiveAxes;
        internal uint Actions;
        internal uint CleanStreak;
        internal uint PollMs;
        internal ulong Escalations;
        internal ulong Recoveries;
        internal K2AxisVote VramVote;
        internal K2AxisVote RamVote;
        internal K2AxisVote CommitVote;
    }

    internal struct K2AdmitRequest
    {
        internal uint RunningRequests { get; set; }
        internal uint RequestedCtx { get; set; }
        internal ulong ReqVramMiB { get; set; }
        internal ulong ReqHostMiB { get; set; }
        internal ulong BaseVramUsedMiB { get; set; }
        internal ulong ReclaimablePrefixVramMiB { get; set; }
        internal ulong ReclaimablePoolsVramMiB { get; set; }
        internal ulong BaseHostUsedMiB { get; set; }
        internal ulong ReclaimablePrefixHostMiB { get; set; }
        internal ulong ReclaimablePoolsHostMiB { get; set; }
        internal ulong VramCeilingMiB { get; set; }
        internal ulong HostCeilingMiB { get; set; }
        internal bool RequestNeedsVision { get; set; }
    }

    internal struct K2AdmitPlan
    {
        internal K2AdmissionDecision Decision;
        internal K2Pressure StateAtCheck;
        internal uint AdmittedCtx;
        internal bool CtxClamped;
        internal bool ShedPrefixFirst;
        internal ulong ShedPrefixVramMiB;
        internal ulong ShedPoolsVramMiB;
        internal ulong ShedPrefixHostMiB;
        internal ulong ShedPoolsHostMiB;
        internal bool UnloadIdleMmproj;
        internal bool PausePleAndPrefetch;
        internal bool DeadlockPrevented;
        internal ulong ProjectedFreeVramMiB;
        internal ulong ProjectedFreeHostMiB;
    }

    internal struct K2WddmCommitInput
    {
        internal ulong VramMiB;
        internal ulong VmmReservedVaMiB;
        internal ulong HpcBudgetMiB;
        internal ulong InterceptMiB;
        internal ulong RamTotalMiB;
        internal ulong CommitLimitMiB;
        internal ulong VramOffloadedMiB;
        internal ulong MissingExpertMiB;
        internal uint RingMode;
        internal uint EffectiveCtx;
    }

    internal struct K2WddmCommitReport
    {
        internal ulong PredictedCommitMiB;
        internal ulong PredictedPlusPfStepMiB;
        internal bool PfStepOverflow;
        internal ulong HostPinReserveMiB;
        internal ulong HostPinMaxBudgetMiB;
        internal ulong HostPinClampedBudgetMiB;
        internal uint Warnings;
    }

    internal sealed class K2FitEvaluation
    {
        internal K2Status Status { get; set; }
        internal K2GovernorVerdict Verdict { get; set; }
        internal string FitStatus { get; set; } = "ok"; // "ok" | "warn" | "no_fit"
        internal bool PagefileSystemManaged { get; set; }
        internal K2WddmCommitReport CommitReport { get; set; }
        internal FitAdvisory[] Advisories { get; set; } = Array.Empty<FitAdvisory>();
        internal string Formula { get; set; } = FitCheckerService.DellT2CommitFormula;

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["status"] = K2NeverOomGovernorService.StatusStr(Status),
                ["verdict"] = Verdict.ToString().ToLowerInvariant(),
                ["fit"] = FitStatus,
                ["formula"] = Formula,
                ["pagefile_system_managed"] = PagefileSystemManaged,
                ["predicted_commit_mib"] = CommitReport.PredictedCommitMiB,
                ["predicted_plus_pf_step_mib"] = CommitReport.PredictedPlusPfStepMiB,
                ["pf_step_overflow"] = CommitReport.PfStepOverflow,
                ["host_pin_reserve_mib"] = CommitReport.HostPinReserveMiB,
                ["host_pin_max_budget_mib"] = CommitReport.HostPinMaxBudgetMiB,
                ["host_pin_clamped_budget_mib"] = CommitReport.HostPinClampedBudgetMiB,
                ["warnings_mask"] = CommitReport.Warnings,
                ["advisory_count"] = Advisories == null ? 0 : Advisories.Length
            };
        }
    }

    internal static class K2NeverOomGovernorService
    {
        internal const uint AbiVersion = 1u;

        // Default polling cadence and asymmetric recovery dwell (4 * 250 ms = 1.0 s/step, 3.0 s RED->GREEN).
        internal const uint DefaultPollMs = 250u;
        internal const uint MaxPollMs = 60000u;
        internal const uint DefaultRecoveryCleanPolls = 4u;
        internal const uint DefaultMinGuaranteedCtx = 4096u;

        // VRAM card-class boundary and calibrated headroom thresholds (MiB).
        internal const ulong SmallVramCapMiB = 16384UL; // <= 16 GiB: B580, B50, A770
        internal const ulong VramSmallYellowMiB = 640UL;
        internal const ulong VramSmallOrangeMiB = 384UL;
        internal const ulong VramSmallRedMiB = 192UL;
        internal const ulong VramLargeYellowMiB = 1536UL;
        internal const ulong VramLargeOrangeMiB = 1024UL;
        internal const ulong VramLargeRedMiB = 512UL;

        // Host RAM class boundary and calibrated headroom thresholds (MiB).
        internal const ulong BigRamThresholdMiB = 65536UL; // >= 64 GiB
        internal const ulong RamStdYellowMiB = 4096UL;     // 4.0 GiB
        internal const ulong RamStdOrangeMiB = 2560UL;     // 2.5 GiB
        internal const ulong RamStdRedMiB = 1536UL;        // 1.5 GiB
        internal const ulong RamBigYellowMiB = 5120UL;     // 5.0 GiB
        internal const ulong RamBigOrangeMiB = 3584UL;     // 3.5 GiB
        internal const ulong RamBigRedMiB = 2048UL;        // 2.0 GiB

        // Win11 system commit headroom thresholds (MiB and integer permille = ratio * 1000).
        internal const ulong CommitYellowFreeMiB = 4608UL; // 4.5 GiB
        internal const ulong CommitOrangeFreeMiB = 3072UL; // 3.0 GiB
        internal const ulong CommitRedFreeMiB = 1536UL;    // 1.5 GiB
        internal const uint CommitYellowPermille = 820u;   // ratio >= 0.82
        internal const uint CommitOrangePermille = 900u;   // ratio >= 0.90
        internal const uint CommitRedPermille = 950u;      // ratio >= 0.95

        // Calibrated Win11 WDDM commit predictor constants (Dell T2 Round-6).
        internal const ulong WddmScaleNum = 1011UL;
        internal const ulong WddmScaleDen = 1000UL;
        internal const ulong WddmDefaultInterceptMiB = 1000UL;
        internal const ulong WddmLegacyV1InterceptMiB = 825UL;
        internal const ulong Win11PfSingleStepMaxMiB = 1106UL;
        internal const ulong Win11PfDoubleStepMinMiB = 2060UL;
        internal const ulong Win11PfDoubleStepMiB = 2086UL;
        internal const uint Win11RamWarnPermille = 900u;
        internal const ulong Win11VmmReserveWarnMiB = 2048UL;
        internal const ulong HostPinReserveFloorMiB = 12288UL; // 12 GiB
        internal const uint HostPinReservePermille = 220u;     // 22% of total RAM
        internal const ulong HostPinCap16GMiB = 4096UL;        // <= 4 GiB on <= 16 GiB RAM
        internal const ulong MiBPerGiB = 1024UL;

        // Axis bitmask constants.
        internal const uint AxisBitVram = 1u << 0;
        internal const uint AxisBitRam = 1u << 1;
        internal const uint AxisBitCommit = 1u << 2;

        // Split-axis action bitmask emitted by Step().
        internal const uint ActNone = 0u;
        internal const uint ActPausePleWarm = 1u << 0;
        internal const uint ActStopPrefixPrefetch = 1u << 1;
        internal const uint ActVramEvictColdPrefixL1 = 1u << 2;
        internal const uint ActVramShrinkMoeLru25 = 1u << 3;
        internal const uint ActVramShedAllPrefix = 1u << 4;
        internal const uint ActVramUnloadIdleMmproj = 1u << 5;
        internal const uint ActVramCapBatch = 1u << 6;
        internal const uint ActHostPausePinGrowth = 1u << 7;
        internal const uint ActHostDropPrefixCache = 1u << 8;
        internal const uint ActHostPreferUnbufferedNvme = 1u << 9;
        internal const uint ActHostShedAllReclaimable = 1u << 10;
        internal const uint ActCommitTrimVmmVa = 1u << 11;
        internal const uint ActCommitWarnPagefileGrowth = 1u << 12;
        internal const uint ActThrottleNewConcurrency = 1u << 13;

        // Grouped action masks for split-axis verification.
        internal const uint ActMaskVramAxis =
            ActVramEvictColdPrefixL1 | ActVramShrinkMoeLru25 |
            ActVramShedAllPrefix | ActVramUnloadIdleMmproj |
            ActVramCapBatch;

        internal const uint ActMaskHostAxis =
            ActHostPausePinGrowth | ActHostDropPrefixCache |
            ActHostPreferUnbufferedNvme | ActHostShedAllReclaimable;

        internal const uint ActMaskCommitAxis =
            ActCommitTrimVmmVa | ActCommitWarnPagefileGrowth;

        // Win11 commit advisory warning bitmask.
        internal const uint WarnNone = 0u;
        internal const uint WarnPagefileAutogrow = 1u << 0;
        internal const uint WarnCommitLimitExceededWithStep = 1u << 1;
        internal const uint WarnHostPinCapped4G = 1u << 2;
        internal const uint WarnHostPinClamped = 1u << 3;
        internal const uint WarnRing0CommitPenalty = 1u << 4;

        struct U128
        {
            internal ulong Hi;
            internal ulong Lo;
        }

        // Portable 64x64->128-bit unsigned multiply (mirrors k2g_mul_u64 exactly).
        static U128 MulU64(ulong a, ulong b)
        {
            const ulong mask32 = 0xFFFFFFFFUL;
            ulong a0 = a & mask32;
            ulong a1 = a >> 32;
            ulong b0 = b & mask32;
            ulong b1 = b >> 32;
            ulong p00 = a0 * b0;
            ulong p01 = a0 * b1;
            ulong p10 = a1 * b0;
            ulong p11 = a1 * b1;
            ulong mid = (p00 >> 32) + (p01 & mask32) + (p10 & mask32);
            return new U128 {
                Lo = (p00 & mask32) | (mid << 32),
                Hi = p11 + (p01 >> 32) + (p10 >> 32) + (mid >> 32)
            };
        }

        static bool U128Ge(U128 lhs, U128 rhs)
        {
            return (lhs.Hi > rhs.Hi) || (lhs.Hi == rhs.Hi && lhs.Lo >= rhs.Lo);
        }

        // Exact check: total / limit >= permille / 1000 (requires limit > 0).
        static bool RatioGePermille(ulong total, ulong limit, uint permille)
        {
            return U128Ge(MulU64(total, 1000UL), MulU64(limit, permille));
        }

        static K2Pressure MaxPressure(K2Pressure a, K2Pressure b)
        {
            return (a >= b) ? a : b;
        }

        static ulong SatInc(ulong v)
        {
            return (v < ulong.MaxValue) ? (v + 1UL) : ulong.MaxValue;
        }

        static K2Status ValidateFreeThresholds(in K2FreeThresholds thr)
        {
            if (thr.RedMiB == 0UL ||
                thr.OrangeMiB <= thr.RedMiB ||
                thr.YellowMiB <= thr.OrangeMiB) {
                return K2Status.ErrInvalidConfig;
            }
            return K2Status.Ok;
        }

        static K2Status ValidateCommitThresholds(in K2CommitThresholds thr)
        {
            K2Status st = ValidateFreeThresholds(in thr.FreeMiB);
            if (st != K2Status.Ok) {
                return st;
            }
            if (thr.RatioYellowPermille == 0u ||
                thr.RatioOrangePermille <= thr.RatioYellowPermille ||
                thr.RatioRedPermille <= thr.RatioOrangePermille ||
                thr.RatioRedPermille > 1000u) {
                return K2Status.ErrInvalidConfig;
            }
            return K2Status.Ok;
        }

        static K2Pressure LevelFromFree(in K2FreeThresholds thr, ulong freeMiB)
        {
            if (freeMiB < thr.RedMiB) return K2Pressure.Red;
            if (freeMiB < thr.OrangeMiB) return K2Pressure.Orange;
            if (freeMiB < thr.YellowMiB) return K2Pressure.Yellow;
            return K2Pressure.Green;
        }

        static K2AxisVote MakeAbsentVote(K2Reason reason)
        {
            return new K2AxisVote {
                Status = K2AxisStatus.TelemetryAbsent,
                Level = K2Pressure.Green,
                Reason = reason,
                FreeMiB = 0UL,
                DeficitMiB = 0UL
            };
        }

        static uint AxisActions(K2AxisId axis, K2Pressure lvl)
        {
            uint act = ActNone;
            if (lvl == K2Pressure.Green) {
                return ActNone;
            }
            if (axis == K2AxisId.Vram) {
                act |= ActPausePleWarm | ActStopPrefixPrefetch;
                if (lvl >= K2Pressure.Orange) {
                    act |= ActVramEvictColdPrefixL1 |
                           ActVramShrinkMoeLru25 |
                           ActThrottleNewConcurrency;
                }
                if (lvl == K2Pressure.Red) {
                    act |= ActVramShedAllPrefix |
                           ActVramUnloadIdleMmproj |
                           ActVramCapBatch;
                }
            } else if (axis == K2AxisId.Ram) {
                act |= ActPausePleWarm | ActHostPausePinGrowth;
                if (lvl >= K2Pressure.Orange) {
                    act |= ActHostDropPrefixCache |
                           ActHostPreferUnbufferedNvme |
                           ActThrottleNewConcurrency;
                }
                if (lvl == K2Pressure.Red) {
                    act |= ActHostShedAllReclaimable;
                }
            } else if (axis == K2AxisId.Commit) {
                act |= ActPausePleWarm |
                       ActStopPrefixPrefetch |
                       ActHostPausePinGrowth |
                       ActCommitWarnPagefileGrowth;
                if (lvl >= K2Pressure.Orange) {
                    act |= ActHostDropPrefixCache |
                           ActHostPreferUnbufferedNvme |
                           ActCommitTrimVmmVa |
                           ActThrottleNewConcurrency;
                }
                if (lvl == K2Pressure.Red) {
                    act |= ActHostShedAllReclaimable;
                }
            }
            return act;
        }

        static void ZeroGovernor(ref K2Governor gov)
        {
            gov = new K2Governor();
            var absent = MakeAbsentVote(K2Reason.None);
            gov.AxisVram.LastVote = absent;
            gov.AxisRam.LastVote = absent;
            gov.AxisCommit.LastVote = absent;
        }

        internal static K2Status ThresholdsForVram(ulong vramTotalMiB, ref K2FreeThresholds outThr)
        {
            if (vramTotalMiB == 0UL) {
                return K2Status.ErrInvalidConfig;
            }
            if (vramTotalMiB <= SmallVramCapMiB) {
                outThr = new K2FreeThresholds {
                    YellowMiB = VramSmallYellowMiB,
                    OrangeMiB = VramSmallOrangeMiB,
                    RedMiB = VramSmallRedMiB
                };
            } else {
                outThr = new K2FreeThresholds {
                    YellowMiB = VramLargeYellowMiB,
                    OrangeMiB = VramLargeOrangeMiB,
                    RedMiB = VramLargeRedMiB
                };
            }
            return K2Status.Ok;
        }

        internal static K2Status ThresholdsForRam(ulong ramTotalMiB, ref K2FreeThresholds outThr)
        {
            if (ramTotalMiB == 0UL) {
                return K2Status.ErrInvalidConfig;
            }
            if (ramTotalMiB >= BigRamThresholdMiB) {
                outThr = new K2FreeThresholds {
                    YellowMiB = RamBigYellowMiB,
                    OrangeMiB = RamBigOrangeMiB,
                    RedMiB = RamBigRedMiB
                };
            } else {
                outThr = new K2FreeThresholds {
                    YellowMiB = RamStdYellowMiB,
                    OrangeMiB = RamStdOrangeMiB,
                    RedMiB = RamStdRedMiB
                };
            }
            return K2Status.Ok;
        }

        internal static K2Status CommitThresholdsDefault(ref K2CommitThresholds outThr)
        {
            outThr = new K2CommitThresholds {
                FreeMiB = new K2FreeThresholds {
                    YellowMiB = CommitYellowFreeMiB,
                    OrangeMiB = CommitOrangeFreeMiB,
                    RedMiB = CommitRedFreeMiB
                },
                RatioYellowPermille = CommitYellowPermille,
                RatioOrangePermille = CommitOrangePermille,
                RatioRedPermille = CommitRedPermille
            };
            return K2Status.Ok;
        }

        internal static K2Status ConfigDefaultForCard(
            ulong vramTotalMiB,
            ulong ramTotalMiB,
            bool isWindows,
            ref K2Config outCfg)
        {
            K2FreeThresholds vramThr = default(K2FreeThresholds);
            K2FreeThresholds ramThr = default(K2FreeThresholds);
            K2CommitThresholds commitThr = default(K2CommitThresholds);

            K2Status st = ThresholdsForVram(vramTotalMiB, ref vramThr);
            if (st != K2Status.Ok) return st;

            st = ThresholdsForRam(ramTotalMiB, ref ramThr);
            if (st != K2Status.Ok) return st;

            st = CommitThresholdsDefault(ref commitThr);
            if (st != K2Status.Ok) return st;

            outCfg = new K2Config {
                PollMs = DefaultPollMs,
                RecoveryCleanPolls = DefaultRecoveryCleanPolls,
                MinGuaranteedCtx = DefaultMinGuaranteedCtx,
                VramTotalMiB = vramTotalMiB,
                RamTotalMiB = ramTotalMiB,
                VramThr = vramThr,
                RamThr = ramThr,
                CommitThr = commitThr,
                IsWindows = isWindows,
                Enabled = true,
                ShadowOnly = false
            };
            return K2Status.Ok;
        }

        internal static K2Status ValidateConfig(in K2Config cfg)
        {
            if (cfg.PollMs == 0u || cfg.PollMs > MaxPollMs) return K2Status.ErrInvalidConfig;
            if (cfg.RecoveryCleanPolls == 0u) return K2Status.ErrInvalidConfig;
            if (cfg.MinGuaranteedCtx == 0u) return K2Status.ErrInvalidConfig;
            if (cfg.VramTotalMiB == 0UL || cfg.RamTotalMiB == 0UL) return K2Status.ErrInvalidConfig;

            K2Status st = ValidateFreeThresholds(in cfg.VramThr);
            if (st != K2Status.Ok) return st;
            st = ValidateFreeThresholds(in cfg.RamThr);
            if (st != K2Status.Ok) return st;
            st = ValidateCommitThresholds(in cfg.CommitThr);
            if (st != K2Status.Ok) return st;

            if (cfg.VramThr.YellowMiB >= cfg.VramTotalMiB ||
                cfg.RamThr.YellowMiB >= cfg.RamTotalMiB) {
                return K2Status.ErrInvalidConfig;
            }
            return K2Status.Ok;
        }

        internal static K2Status ClassifyVram(
            in K2FreeThresholds thr,
            in K2Sample sample,
            ref K2AxisVote outVote)
        {
            K2Status st = ValidateFreeThresholds(in thr);
            if (st != K2Status.Ok) return st;

            if (sample.IsIgpuOrWsl2) {
                outVote = MakeAbsentVote(K2Reason.IgpuOrWsl2);
                return K2Status.Ok;
            }
            if (sample.HasVramTotal && sample.HasVramFree &&
                sample.VramTotalMiB > 0UL &&
                sample.VramFreeMiB > sample.VramTotalMiB) {
                return K2Status.ErrInvalidSample;
            }

            bool haveSource = false;
            ulong freeMiB = ulong.MaxValue;
            ulong maxDeficit = 0UL;

            if (sample.HasVramFree) {
                haveSource = true;
                if (sample.VramFreeMiB < freeMiB) {
                    freeMiB = sample.VramFreeMiB;
                }
            }
            if (sample.HasDxgiBudget && sample.HasDxgiUsage) {
                ulong dxgiFree = 0UL;
                ulong dxgiDeficit = 0UL;
                haveSource = true;
                if (sample.DxgiUsageMiB <= sample.DxgiBudgetMiB) {
                    dxgiFree = sample.DxgiBudgetMiB - sample.DxgiUsageMiB;
                } else {
                    dxgiFree = 0UL;
                    dxgiDeficit = sample.DxgiUsageMiB - sample.DxgiBudgetMiB;
                }
                if (dxgiFree < freeMiB) freeMiB = dxgiFree;
                if (dxgiDeficit > maxDeficit) maxDeficit = dxgiDeficit;
            }
            if (sample.HasLedgerBudget && sample.HasLedgerCommitted) {
                ulong ledgerFree = 0UL;
                ulong ledgerDeficit = 0UL;
                haveSource = true;
                if (sample.LedgerCommittedMiB <= sample.LedgerBudgetMiB) {
                    ledgerFree = sample.LedgerBudgetMiB - sample.LedgerCommittedMiB;
                } else {
                    ledgerFree = 0UL;
                    ledgerDeficit = sample.LedgerCommittedMiB - sample.LedgerBudgetMiB;
                }
                if (ledgerFree < freeMiB) freeMiB = ledgerFree;
                if (ledgerDeficit > maxDeficit) maxDeficit = ledgerDeficit;
            }

            if (!haveSource) {
                outVote = MakeAbsentVote(K2Reason.VramMissing);
                return K2Status.Ok;
            }

            outVote = new K2AxisVote {
                Status = K2AxisStatus.Voted,
                Level = (maxDeficit > 0UL) ? K2Pressure.Red : LevelFromFree(in thr, freeMiB),
                Reason = K2Reason.None,
                FreeMiB = freeMiB,
                DeficitMiB = maxDeficit
            };
            return K2Status.Ok;
        }

        internal static K2Status ClassifyRam(
            in K2FreeThresholds thr,
            in K2Sample sample,
            ref K2AxisVote outVote)
        {
            K2Status st = ValidateFreeThresholds(in thr);
            if (st != K2Status.Ok) return st;

            if (!sample.HasRamAvail) {
                outVote = MakeAbsentVote(K2Reason.RamMissing);
                return K2Status.Ok;
            }
            if (sample.HasRamTotal && sample.RamTotalMiB > 0UL &&
                sample.RamAvailMiB > sample.RamTotalMiB) {
                return K2Status.ErrInvalidSample;
            }

            outVote = new K2AxisVote {
                Status = K2AxisStatus.Voted,
                Level = LevelFromFree(in thr, sample.RamAvailMiB),
                Reason = K2Reason.None,
                FreeMiB = sample.RamAvailMiB,
                DeficitMiB = 0UL
            };
            return K2Status.Ok;
        }

        internal static K2Status ClassifyCommit(
            in K2CommitThresholds thr,
            in K2Sample sample,
            ref K2AxisVote outVote)
        {
            K2Status st = ValidateCommitThresholds(in thr);
            if (st != K2Status.Ok) return st;

            if (!sample.IsWindows) {
                outVote = MakeAbsentVote(K2Reason.NonWindows);
                return K2Status.Ok;
            }
            if (!sample.HasCommitLimit || !sample.HasCommitTotal ||
                sample.CommitLimitMiB == 0UL) {
                outVote = MakeAbsentVote(K2Reason.CommitMissing);
                return K2Status.Ok;
            }

            ulong freeC = 0UL;
            ulong deficit = 0UL;
            if (sample.CommitTotalMiB <= sample.CommitLimitMiB) {
                freeC = sample.CommitLimitMiB - sample.CommitTotalMiB;
            } else {
                deficit = sample.CommitTotalMiB - sample.CommitLimitMiB;
            }

            K2Pressure lvlFree = (deficit > 0UL) ? K2Pressure.Red : LevelFromFree(in thr.FreeMiB, freeC);
            K2Pressure lvlRatio;
            if (deficit > 0UL || RatioGePermille(sample.CommitTotalMiB, sample.CommitLimitMiB, thr.RatioRedPermille)) {
                lvlRatio = K2Pressure.Red;
            } else if (RatioGePermille(sample.CommitTotalMiB, sample.CommitLimitMiB, thr.RatioOrangePermille)) {
                lvlRatio = K2Pressure.Orange;
            } else if (RatioGePermille(sample.CommitTotalMiB, sample.CommitLimitMiB, thr.RatioYellowPermille)) {
                lvlRatio = K2Pressure.Yellow;
            } else {
                lvlRatio = K2Pressure.Green;
            }

            outVote = new K2AxisVote {
                Status = K2AxisStatus.Voted,
                Level = MaxPressure(lvlFree, lvlRatio),
                Reason = sample.HasPdhGpuCommit ? K2Reason.None : K2Reason.PdhMissingPerfInfoUsed,
                FreeMiB = freeC,
                DeficitMiB = deficit
            };
            return K2Status.Ok;
        }

        internal static K2Status GovernorInit(ref K2Governor gov, in K2Config cfg)
        {
            K2Status st = ValidateConfig(in cfg);
            if (st != K2Status.Ok) return st;

            ZeroGovernor(ref gov);
            gov.Cfg = cfg;
            gov.Initialized = true;
            return K2Status.Ok;
        }

        internal static K2Status GovernorStep(
            ref K2Governor gov,
            in K2Sample sample,
            ref K2StepResult outResult)
        {
            if (!gov.Initialized) return K2Status.ErrInvalidConfig;

            K2AxisVote vramVote = default(K2AxisVote);
            K2AxisVote ramVote = default(K2AxisVote);
            K2AxisVote commitVote = default(K2AxisVote);

            K2Status st = ClassifyVram(in gov.Cfg.VramThr, in sample, ref vramVote);
            if (st != K2Status.Ok) return st;
            st = ClassifyRam(in gov.Cfg.RamThr, in sample, ref ramVote);
            if (st != K2Status.Ok) return st;
            st = ClassifyCommit(in gov.Cfg.CommitThr, in sample, ref commitVote);
            if (st != K2Status.Ok) return st;

            K2AxisVote[] votes = { vramVote, ramVote, commitVote };
            K2Pressure raw = K2Pressure.Green;
            uint votingAxes = 0u;
            for (int i = 0; i < (int)K2AxisId.Count; i++) {
                if (votes[i].Status == K2AxisStatus.Voted) {
                    raw = MaxPressure(raw, votes[i].Level);
                    votingAxes++;
                }
            }

            K2Pressure prevOverall = gov.CurrentState;
            gov.TotalPolls = SatInc(gov.TotalPolls);
            gov.LastVotingAxes = votingAxes;

            var res = new K2StepResult {
                RawState = raw,
                VotingAxes = votingAxes,
                PollMs = gov.Cfg.PollMs,
                VramVote = vramVote,
                RamVote = ramVote,
                CommitVote = commitVote
            };

            if (!gov.Cfg.Enabled) {
                for (int i = 0; i < (int)K2AxisId.Count; i++) {
                    gov.SetAxis(i, new K2AxisState {
                        Current = K2Pressure.Green,
                        CleanStreak = 0u,
                        LastVote = votes[i]
                    });
                }
                gov.CurrentState = K2Pressure.Green;
                gov.CleanStreak = 0u;
                gov.ActiveAxes = 0u;

                res.State = K2Pressure.Green;
                res.TelemetryStatus = (votingAxes == 0u) ? K2AxisStatus.TelemetryAbsent : K2AxisStatus.Voted;
                res.ActiveAxes = 0u;
                res.Actions = ActNone;
                res.CleanStreak = 0u;
                res.Escalations = gov.Escalations;
                res.Recoveries = gov.Recoveries;
                outResult = res;
                return K2Status.Ok;
            }

            if (votingAxes == 0u) {
                // All telemetry axes abstained: preserve current state without escalating or issuing false eviction actions.
                for (int i = 0; i < (int)K2AxisId.Count; i++) {
                    K2AxisVote v = votes[i];
                    if (v.Reason == K2Reason.None) {
                        v.Reason = K2Reason.AllAxesAbstained;
                    }
                    votes[i] = v;
                    K2AxisState ax = gov.GetAxis(i);
                    ax.LastVote = v;
                    gov.SetAxis(i, ax);
                }
                gov.AbstainedPolls = SatInc(gov.AbstainedPolls);
                res.VramVote = votes[0];
                res.RamVote = votes[1];
                res.CommitVote = votes[2];
                res.State = gov.CurrentState;
                res.RawState = K2Pressure.Green;
                res.TelemetryStatus = K2AxisStatus.TelemetryAbsent;
                res.ActiveAxes = gov.ActiveAxes;
                res.Actions = ActNone;
                res.CleanStreak = gov.CleanStreak;
                res.Escalations = gov.Escalations;
                res.Recoveries = gov.Recoveries;
                outResult = res;
                return K2Status.Ok;
            }

            K2Pressure newOverall = K2Pressure.Green;
            uint actions = ActNone;

            // Per-axis asymmetric hysteresis: instant escalation, dwell-guarded 1-step decay.
            for (int i = 0; i < (int)K2AxisId.Count; i++) {
                K2AxisState ax = gov.GetAxis(i);
                ax.LastVote = votes[i];
                if (votes[i].Status == K2AxisStatus.TelemetryAbsent) {
                    if (ax.Current > newOverall) {
                        newOverall = ax.Current;
                    }
                    gov.SetAxis(i, ax);
                    continue;
                }
                if (votes[i].Level > ax.Current) {
                    ax.Current = votes[i].Level;
                    ax.CleanStreak = 0u;
                } else if (votes[i].Level < ax.Current) {
                    ax.CleanStreak = (ax.CleanStreak < uint.MaxValue) ? (ax.CleanStreak + 1u) : uint.MaxValue;
                    if (ax.CleanStreak >= gov.Cfg.RecoveryCleanPolls) {
                        ax.Current = (K2Pressure)((int)ax.Current - 1);
                        ax.CleanStreak = 0u;
                    }
                } else {
                    ax.CleanStreak = 0u;
                }
                gov.SetAxis(i, ax);
                if (ax.Current > newOverall) {
                    newOverall = ax.Current;
                }
                actions |= AxisActions((K2AxisId)i, ax.Current);
            }

            uint activeAxes = 0u;
            uint minStreak = uint.MaxValue;
            if (newOverall > K2Pressure.Green) {
                for (int i = 0; i < (int)K2AxisId.Count; i++) {
                    K2AxisState ax = gov.GetAxis(i);
                    if (ax.Current == newOverall) {
                        activeAxes |= (1u << i);
                        if (ax.CleanStreak < minStreak) {
                            minStreak = ax.CleanStreak;
                        }
                    }
                }
            }
            if (minStreak == uint.MaxValue) {
                minStreak = 0u;
            }

            if (newOverall > prevOverall) {
                gov.Escalations = SatInc(gov.Escalations);
            } else if (newOverall < prevOverall) {
                gov.Recoveries = SatInc(gov.Recoveries);
            }

            gov.CurrentState = newOverall;
            gov.CleanStreak = minStreak;
            gov.ActiveAxes = activeAxes;

            res.State = newOverall;
            res.TelemetryStatus = K2AxisStatus.Voted;
            res.ActiveAxes = activeAxes;
            res.Actions = actions;
            res.CleanStreak = minStreak;
            res.Escalations = gov.Escalations;
            res.Recoveries = gov.Recoveries;
            outResult = res;
            return K2Status.Ok;
        }

        // Prefix-first shedding without ulong additions.
        static void PlanAxisShed(
            ulong maxRetained,
            ulong prefixMiB,
            ulong poolsMiB,
            out ulong outShedPrefix,
            out ulong outShedPools)
        {
            if (poolsMiB <= maxRetained) {
                ulong prefixCap = maxRetained - poolsMiB;
                outShedPrefix = (prefixMiB > prefixCap) ? (prefixMiB - prefixCap) : 0UL;
                outShedPools = 0UL;
            } else {
                outShedPrefix = prefixMiB;
                outShedPools = poolsMiB - maxRetained;
            }
        }

        internal static K2Status GovernorPlanAdmission(
            ref K2Governor gov,
            in K2AdmitRequest req,
            ref K2AdmitPlan outPlan)
        {
            if (!gov.Initialized) return K2Status.ErrInvalidConfig;
            if (req.VramCeilingMiB == 0UL) return K2Status.ErrInvalidConfig;
            if (req.ReqVramMiB > ulong.MaxValue - req.BaseVramUsedMiB) return K2Status.ErrOverflow;
            if (req.ReqHostMiB > ulong.MaxValue - req.BaseHostUsedMiB) return K2Status.ErrOverflow;

            K2Pressure st = gov.CurrentState;
            K2Pressure vramSt = gov.AxisVram.Current;
            K2Pressure hostSt = MaxPressure(gov.AxisRam.Current, gov.AxisCommit.Current);

            var plan = new K2AdmitPlan {
                Decision = K2AdmissionDecision.Normal,
                StateAtCheck = st,
                AdmittedCtx = req.RequestedCtx
            };

            if (!gov.Cfg.Enabled || gov.Cfg.ShadowOnly) {
                outPlan = plan;
                return K2Status.Ok;
            }

            ulong hardVramRes = gov.Cfg.VramThr.RedMiB;
            if (req.VramCeilingMiB < hardVramRes) {
                return K2Status.AdmitRejectTooLarge;
            }
            ulong usableVram = req.VramCeilingMiB - hardVramRes;
            ulong basePlusReqVram = req.BaseVramUsedMiB + req.ReqVramMiB;

            if (req.RunningRequests > 0u) {
                if (st == K2Pressure.Green) {
                    if (basePlusReqVram > usableVram) {
                        plan.Decision = K2AdmissionDecision.QueueConcurrency;
                    } else {
                        ulong mr = usableVram - basePlusReqVram;
                        if (req.ReclaimablePoolsVramMiB > mr ||
                            req.ReclaimablePrefixVramMiB > mr - req.ReclaimablePoolsVramMiB) {
                            plan.Decision = K2AdmissionDecision.QueueConcurrency;
                        } else {
                            plan.Decision = K2AdmissionDecision.Normal;
                            plan.ProjectedFreeVramMiB =
                                (req.VramCeilingMiB - basePlusReqVram) -
                                req.ReclaimablePrefixVramMiB -
                                req.ReclaimablePoolsVramMiB;
                        }
                    }
                    outPlan = plan;
                    return K2Status.Ok;
                }
                if (st == K2Pressure.Yellow) {
                    plan.Decision = K2AdmissionDecision.NoPrefetch;
                    plan.PausePleAndPrefetch = true;
                    outPlan = plan;
                    return K2Status.Ok;
                }
                plan.Decision = K2AdmissionDecision.QueueConcurrency;
                plan.PausePleAndPrefetch = true;
                outPlan = plan;
                return K2Status.Ok;
            }

            // Deadlock-free running == 0 idle-admission invariant:
            // Fail closed ONLY if request #1 alone exceeds physical ceiling minus hard reserve.
            if (basePlusReqVram > usableVram) {
                return K2Status.AdmitRejectTooLarge;
            }
            ulong maxRetainedVram = usableVram - basePlusReqVram;

            ulong shedPrefVram;
            ulong shedPoolVram;
            PlanAxisShed(
                maxRetainedVram,
                req.ReclaimablePrefixVramMiB,
                req.ReclaimablePoolsVramMiB,
                out shedPrefVram,
                out shedPoolVram);

            ulong shedPrefHost = 0UL;
            ulong shedPoolHost = 0UL;
            if (req.HostCeilingMiB > 0UL) {
                ulong hardHostRes = gov.Cfg.RamThr.RedMiB;
                if (req.HostCeilingMiB < hardHostRes) {
                    return K2Status.AdmitRejectTooLarge;
                }
                ulong usableHost = req.HostCeilingMiB - hardHostRes;
                ulong basePlusReqHost = req.BaseHostUsedMiB + req.ReqHostMiB;
                if (basePlusReqHost > usableHost) {
                    return K2Status.AdmitRejectTooLarge;
                }
                ulong maxRetainedHost = usableHost - basePlusReqHost;
                PlanAxisShed(
                    maxRetainedHost,
                    req.ReclaimablePrefixHostMiB,
                    req.ReclaimablePoolsHostMiB,
                    out shedPrefHost,
                    out shedPoolHost);
            }

            bool pressureNeededShed =
                shedPrefVram > 0UL || shedPoolVram > 0UL ||
                shedPrefHost > 0UL || shedPoolHost > 0UL;

            // Pressure-tier proactive shedding while keeping prefix-first ordering.
            if (vramSt >= K2Pressure.Orange) {
                ulong lruTrim = req.ReclaimablePoolsVramMiB / 4UL;
                if (vramSt == K2Pressure.Red) {
                    shedPrefVram = req.ReclaimablePrefixVramMiB;
                    if (!req.RequestNeedsVision && req.ReclaimablePoolsVramMiB > 0UL) {
                        plan.UnloadIdleMmproj = true;
                    }
                } else if (req.ReclaimablePrefixVramMiB > shedPrefVram) {
                    shedPrefVram = req.ReclaimablePrefixVramMiB;
                }
                if (lruTrim > shedPoolVram) {
                    shedPoolVram = lruTrim;
                }
            }
            if (hostSt >= K2Pressure.Orange) {
                if (hostSt == K2Pressure.Red) {
                    shedPrefHost = req.ReclaimablePrefixHostMiB;
                } else if (req.ReclaimablePrefixHostMiB > shedPrefHost) {
                    shedPrefHost = req.ReclaimablePrefixHostMiB;
                }
            }

            plan.ShedPrefixVramMiB = shedPrefVram;
            plan.ShedPoolsVramMiB = shedPoolVram;
            plan.ShedPrefixHostMiB = shedPrefHost;
            plan.ShedPoolsHostMiB = shedPoolHost;
            plan.ShedPrefixFirst = (shedPrefVram > 0UL || shedPrefHost > 0UL);
            plan.ProjectedFreeVramMiB =
                (req.VramCeilingMiB - basePlusReqVram) -
                (req.ReclaimablePrefixVramMiB - shedPrefVram) -
                (req.ReclaimablePoolsVramMiB - shedPoolVram);

            if (req.HostCeilingMiB > 0UL) {
                ulong basePlusReqHost = req.BaseHostUsedMiB + req.ReqHostMiB;
                plan.ProjectedFreeHostMiB =
                    (req.HostCeilingMiB - basePlusReqHost) -
                    (req.ReclaimablePrefixHostMiB - shedPrefHost) -
                    (req.ReclaimablePoolsHostMiB - shedPoolHost);
            }

            if (st == K2Pressure.Red) {
                plan.PausePleAndPrefetch = true;
                plan.Decision = K2AdmissionDecision.SingleClampedCtx;
                if (req.RequestedCtx > gov.Cfg.MinGuaranteedCtx) {
                    plan.AdmittedCtx = gov.Cfg.MinGuaranteedCtx;
                    plan.CtxClamped = true;
                }
                plan.DeadlockPrevented = true;
            } else if (st == K2Pressure.Orange) {
                plan.PausePleAndPrefetch = true;
                plan.Decision = K2AdmissionDecision.NoPrefetch;
                plan.DeadlockPrevented = true;
            } else if (st == K2Pressure.Yellow) {
                plan.PausePleAndPrefetch = true;
                plan.Decision = pressureNeededShed
                    ? K2AdmissionDecision.SingleAfterShed
                    : K2AdmissionDecision.NoPrefetch;
                plan.DeadlockPrevented = pressureNeededShed;
            } else {
                plan.Decision = pressureNeededShed
                    ? K2AdmissionDecision.SingleAfterShed
                    : K2AdmissionDecision.Normal;
                plan.DeadlockPrevented = pressureNeededShed;
            }

            if (plan.DeadlockPrevented) {
                gov.DeadlocksPreventedTotal = SatInc(gov.DeadlocksPreventedTotal);
            }

            outPlan = plan;
            return K2Status.Ok;
        }

        // Exact integer Win11 WDDM commit predictor:
        //   ceil(1.011 * (vram_mib + vmm_reserved_va_mib)) + hpc_budget_mib + intercept_mib
        // Zero floating-point drift across 0..1,000,000+ MiB.
        internal static K2Status PredictWddmCommitMiB(
            ulong vramMiB,
            ulong vmmReservedVaMiB,
            ulong hpcBudgetMiB,
            ulong interceptMiB,
            ref ulong outMiB)
        {
            if (vmmReservedVaMiB > ulong.MaxValue - vramMiB) {
                return K2Status.ErrOverflow;
            }
            ulong sum = vramMiB + vmmReservedVaMiB;

            if (sum > ulong.MaxValue / WddmScaleNum) {
                return K2Status.ErrOverflow;
            }
            ulong prod = sum * WddmScaleNum;

            if (prod > ulong.MaxValue - (WddmScaleDen - 1UL)) {
                return K2Status.ErrOverflow;
            }
            ulong scaled = (prod + (WddmScaleDen - 1UL)) / WddmScaleDen;

            if (hpcBudgetMiB > ulong.MaxValue - scaled) {
                return K2Status.ErrOverflow;
            }
            ulong total = scaled + hpcBudgetMiB;

            if (interceptMiB > ulong.MaxValue - total) {
                return K2Status.ErrOverflow;
            }
            outMiB = total + interceptMiB;
            return K2Status.Ok;
        }

        // Signed convenience overload: rejects negative inputs fail-closed without wraparound.
        internal static K2Status PredictWddmCommitMiB(
            long vramMiB,
            long vmmReservedVaMiB,
            long hpcBudgetMiB,
            long interceptMiB,
            ref ulong outMiB)
        {
            if (vramMiB < 0 || vmmReservedVaMiB < 0 || hpcBudgetMiB < 0 || interceptMiB < 0) {
                return K2Status.ErrInvalidSample;
            }
            return PredictWddmCommitMiB(
                (ulong)vramMiB,
                (ulong)vmmReservedVaMiB,
                (ulong)hpcBudgetMiB,
                (ulong)interceptMiB,
                ref outMiB);
        }

        internal static K2Status ComputeHostPinBudgetMiB(
            ulong ramTotalMiB,
            ulong missingExpertMiB,
            ref ulong outReserveMiB,
            ref ulong outMaxBudgetMiB,
            ref ulong outClampedMiB,
            ref bool outCapped4G)
        {
            if (ramTotalMiB == 0UL) {
                return K2Status.ErrInvalidConfig;
            }
            if (ramTotalMiB > ulong.MaxValue / HostPinReservePermille) {
                return K2Status.ErrOverflow;
            }
            ulong pctProd = ramTotalMiB * HostPinReservePermille;
            if (pctProd > ulong.MaxValue - 999UL) {
                return K2Status.ErrOverflow;
            }
            ulong pctReserve = (pctProd + 999UL) / 1000UL;
            ulong reserve = (pctReserve > HostPinReserveFloorMiB) ? pctReserve : HostPinReserveFloorMiB;

            ulong maxBudget = 0UL;
            if (ramTotalMiB > reserve) {
                ulong avail = ramTotalMiB - reserve;
                maxBudget = (avail / MiBPerGiB) * MiBPerGiB;
            }
            if (ramTotalMiB <= SmallVramCapMiB && maxBudget > HostPinCap16GMiB) {
                maxBudget = HostPinCap16GMiB;
            }

            bool capped4G = (ramTotalMiB <= SmallVramCapMiB && missingExpertMiB > HostPinCap16GMiB);
            ulong clamped = (missingExpertMiB < maxBudget) ? missingExpertMiB : maxBudget;

            outReserveMiB = reserve;
            outMaxBudgetMiB = maxBudget;
            outClampedMiB = clamped;
            outCapped4G = capped4G;
            return K2Status.Ok;
        }

        internal static K2Status EvaluateWin11Commit(
            in K2WddmCommitInput input,
            ref K2WddmCommitReport outReport)
        {
            ulong predicted = 0UL;
            K2Status st = PredictWddmCommitMiB(
                input.VramMiB,
                input.VmmReservedVaMiB,
                input.HpcBudgetMiB,
                input.InterceptMiB,
                ref predicted);
            if (st != K2Status.Ok) {
                return st;
            }

            var rep = new K2WddmCommitReport {
                PredictedCommitMiB = predicted
            };
            uint warnings = WarnNone;

            if (predicted <= ulong.MaxValue - Win11PfDoubleStepMiB) {
                rep.PredictedPlusPfStepMiB = predicted + Win11PfDoubleStepMiB;
                rep.PfStepOverflow = false;
            } else {
                rep.PredictedPlusPfStepMiB = ulong.MaxValue;
                rep.PfStepOverflow = true;
                warnings |= WarnPagefileAutogrow;
            }

            ulong reserve = 0UL;
            ulong maxBudget = 0UL;
            ulong clamped = 0UL;
            bool capped4G = false;

            if (input.RamTotalMiB > 0UL) {
                st = ComputeHostPinBudgetMiB(
                    input.RamTotalMiB,
                    input.MissingExpertMiB,
                    ref reserve,
                    ref maxBudget,
                    ref clamped,
                    ref capped4G);
                if (st != K2Status.Ok) {
                    return st;
                }
                if (capped4G) {
                    warnings |= WarnHostPinCapped4G;
                }
                if (input.MissingExpertMiB > maxBudget) {
                    warnings |= WarnHostPinClamped;
                }

                if (rep.PfStepOverflow ||
                    rep.PredictedPlusPfStepMiB > input.RamTotalMiB ||
                    RatioGePermille(predicted, input.RamTotalMiB, Win11RamWarnPermille) ||
                    (input.RamTotalMiB <= SmallVramCapMiB &&
                     (input.VramOffloadedMiB > 0UL ||
                      input.VmmReservedVaMiB >= Win11VmmReserveWarnMiB))) {
                    warnings |= WarnPagefileAutogrow;
                }

                if (input.RamTotalMiB <= SmallVramCapMiB &&
                    input.RingMode == 0u &&
                    input.EffectiveCtx >= 32768u) {
                    warnings |= WarnRing0CommitPenalty;
                }
            }

            if (input.CommitLimitMiB > 0UL) {
                if (rep.PfStepOverflow || rep.PredictedPlusPfStepMiB > input.CommitLimitMiB) {
                    warnings |= WarnCommitLimitExceededWithStep;
                }
            }

            rep.HostPinReserveMiB = reserve;
            rep.HostPinMaxBudgetMiB = maxBudget;
            rep.HostPinClampedBudgetMiB = clamped;
            rep.Warnings = warnings;
            outReport = rep;
            return K2Status.Ok;
        }

        // Maps governor pressure and admission decisions into concise high-level verdicts.
        internal static K2GovernorVerdict VerdictForPressure(K2Pressure level)
        {
            switch (level) {
                case K2Pressure.Green: return K2GovernorVerdict.Ok;
                case K2Pressure.Yellow:
                case K2Pressure.Orange: return K2GovernorVerdict.Throttle;
                case K2Pressure.Red: return K2GovernorVerdict.Evict;
                default: return K2GovernorVerdict.Refuse;
            }
        }

        internal static K2GovernorVerdict VerdictForAdmission(K2Status status, in K2AdmitPlan plan)
        {
            if (status != K2Status.Ok) {
                return K2GovernorVerdict.Refuse;
            }
            switch (plan.Decision) {
                case K2AdmissionDecision.Normal: return K2GovernorVerdict.Ok;
                case K2AdmissionDecision.NoPrefetch:
                case K2AdmissionDecision.QueueConcurrency: return K2GovernorVerdict.Throttle;
                case K2AdmissionDecision.SingleAfterShed:
                case K2AdmissionDecision.SingleClampedCtx: return K2GovernorVerdict.Evict;
                default: return K2GovernorVerdict.Refuse;
            }
        }

        // Integration helper for FitCheckerService / ArcaneWorkbenchServices:
        // distinguishes Win11 system-managed pagefile auto-grow (advisory warn) from fixed pagefile limit refusal (no_fit / Refuse).
        internal static K2FitEvaluation EvaluateFitCommit(
            FitCheckRequest request,
            WindowsMemoryCommitSnapshot commitOverride = null,
            ulong vramOffloadedMiB = 0UL,
            ulong missingExpertMiB = 0UL,
            uint ringMode = 1u)
        {
            var eval = new K2FitEvaluation();
            if (request == null) {
                eval.Status = K2Status.ErrNullArg;
                eval.Verdict = K2GovernorVerdict.Refuse;
                eval.FitStatus = "no_fit";
                return eval;
            }

            if (!IsFiniteNonNegative(request.VramMb ?? 0.0) ||
                !IsFiniteNonNegative(request.VmmReservedVaMb) ||
                !IsFiniteNonNegative(request.HpcBudgetMb) ||
                (request.PhysTotalMb.HasValue && !IsFiniteNonNegative(request.PhysTotalMb.Value)) ||
                (request.CommitLimitMb.HasValue && !IsFiniteNonNegative(request.CommitLimitMb.Value))) {
                eval.Status = K2Status.ErrInvalidSample;
                eval.Verdict = K2GovernorVerdict.Refuse;
                eval.FitStatus = "no_fit";
                return eval;
            }

            double vramD = request.VramMb ?? 0.0;
            double vmmD = request.VmmReservedVaMb;
            double hpcD = request.HpcBudgetMb;
            double ramD = request.PhysTotalMb ?? (commitOverride != null ? commitOverride.TotalPhysicalGiB * 1024.0 : 0.0);
            double limitD = request.CommitLimitMb ?? (commitOverride != null ? commitOverride.CommitLimitGiB * 1024.0 : 0.0);
            bool sysManaged = request.PagefileSystemManaged == true;

            if (vramD > ulong.MaxValue || vmmD > ulong.MaxValue || hpcD > ulong.MaxValue ||
                ramD > ulong.MaxValue || limitD > ulong.MaxValue || request.Ctx < 0) {
                eval.Status = K2Status.ErrOverflow;
                eval.Verdict = K2GovernorVerdict.Refuse;
                eval.FitStatus = "no_fit";
                return eval;
            }

            var input = new K2WddmCommitInput {
                VramMiB = (ulong)Math.Ceiling(vramD),
                VmmReservedVaMiB = (ulong)Math.Ceiling(vmmD),
                HpcBudgetMiB = (ulong)Math.Ceiling(hpcD),
                InterceptMiB = WddmDefaultInterceptMiB,
                RamTotalMiB = ramD > 0.0 ? (ulong)Math.Floor(ramD) : 0UL,
                CommitLimitMiB = limitD > 0.0 ? (ulong)Math.Floor(limitD) : 0UL,
                VramOffloadedMiB = vramOffloadedMiB,
                MissingExpertMiB = missingExpertMiB,
                RingMode = ringMode,
                EffectiveCtx = (uint)request.Ctx
            };

            var report = default(K2WddmCommitReport);
            K2Status st = EvaluateWin11Commit(in input, ref report);
            eval.Status = st;
            eval.PagefileSystemManaged = sysManaged;
            eval.CommitReport = report;
            if (st != K2Status.Ok) {
                eval.Verdict = K2GovernorVerdict.Refuse;
                eval.FitStatus = "no_fit";
                return eval;
            }

            var advisories = new List<FitAdvisory>();
            bool hardRefuse = false;
            bool hasWarn = false;

            if (input.CommitLimitMiB > 0UL && report.PredictedCommitMiB > input.CommitLimitMiB) {
                if (sysManaged) {
                    hasWarn = true;
                    advisories.Add(new FitAdvisory {
                        Severity = "warn",
                        Code = "K2_PAGEFILE_AUTOGROW_ALLOW",
                        Message = "Predicted commit " + report.PredictedCommitMiB.ToString(CultureInfo.InvariantCulture) +
                                  " MiB exceeds current limit " + input.CommitLimitMiB.ToString(CultureInfo.InvariantCulture) +
                                  " MiB; Windows system-managed pagefile can auto-grow.",
                        Remediation = "Ensure sufficient free system-drive space or lower --ctx/--vmm-va."
                    });
                } else {
                    hardRefuse = true;
                    advisories.Add(new FitAdvisory {
                        Severity = "critical",
                        Code = "K2_FIXED_PAGEFILE_REFUSE",
                        Message = "Predicted commit " + report.PredictedCommitMiB.ToString(CultureInfo.InvariantCulture) +
                                  " MiB exceeds fixed pagefile commit limit " + input.CommitLimitMiB.ToString(CultureInfo.InvariantCulture) + " MiB.",
                        Remediation = "Switch to a system-managed pagefile, enlarge the fixed pagefile, or reduce model/KV footprint."
                    });
                }
            } else if ((report.Warnings & WarnCommitLimitExceededWithStep) != 0u) {
                if (sysManaged) {
                    hasWarn = true;
                    advisories.Add(new FitAdvisory {
                        Severity = "warn",
                        Code = "K2_PAGEFILE_AUTOGROW_STEP_WARN",
                        Message = "Predicted commit plus 2086 MiB Win11 PF double-step exceeds current commit limit; system-managed pagefile may auto-grow.",
                        Remediation = "Monitor pagefile growth during long-context runs."
                    });
                } else {
                    hasWarn = true;
                    advisories.Add(new FitAdvisory {
                        Severity = "warn",
                        Code = "K2_FIXED_PAGEFILE_HEADROOM_WARN",
                        Message = "Predicted commit plus 2086 MiB Win11 PF double-step exceeds fixed commit limit.",
                        Remediation = "Increase fixed pagefile headroom by at least 2086 MiB."
                    });
                }
            }

            if ((report.Warnings & WarnHostPinCapped4G) != 0u || (report.Warnings & WarnHostPinClamped) != 0u) {
                hasWarn = true;
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "K2_HOST_PIN_CLAMPED",
                    Message = "HostPinBudget clamped missing expert pins to " +
                              report.HostPinClampedBudgetMiB.ToString(CultureInfo.InvariantCulture) +
                              " MiB (max " + report.HostPinMaxBudgetMiB.ToString(CultureInfo.InvariantCulture) + " MiB).",
                    Remediation = "Prefer unbuffered NVMe streaming (FILE_FLAG_NO_BUFFERING) for cold experts."
                });
            }

            if ((report.Warnings & WarnRing0CommitPenalty) != 0u) {
                hasWarn = true;
                advisories.Add(new FitAdvisory {
                    Severity = "warn",
                    Code = "K2_RING0_COMMIT_PENALTY",
                    Message = "Legacy ring=0 incurs +329 MiB Win11 commit penalty at >=32K context on <=16 GiB RAM.",
                    Remediation = "Switch to ring=1."
                });
            }

            eval.Advisories = advisories.ToArray();
            if (hardRefuse) {
                eval.Verdict = K2GovernorVerdict.Refuse;
                eval.FitStatus = "no_fit";
            } else if (hasWarn) {
                eval.Verdict = K2GovernorVerdict.Throttle;
                eval.FitStatus = "warn";
            } else {
                eval.Verdict = K2GovernorVerdict.Ok;
                eval.FitStatus = "ok";
            }
            return eval;
        }

        internal static Dictionary<string, object> BuildWorkbenchTelemetryObject(
            in K2Governor gov,
            in K2StepResult lastStep)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["abi_version"] = AbiVersion,
                ["state"] = PressureStr(lastStep.State),
                ["raw_state"] = PressureStr(lastStep.RawState),
                ["verdict"] = VerdictForPressure(lastStep.State).ToString().ToLowerInvariant(),
                ["telemetry_status"] = lastStep.TelemetryStatus.ToString(),
                ["voting_axes"] = lastStep.VotingAxes,
                ["active_axes"] = lastStep.ActiveAxes,
                ["actions_mask"] = lastStep.Actions,
                ["clean_streak"] = lastStep.CleanStreak,
                ["poll_ms"] = lastStep.PollMs,
                ["escalations"] = gov.Escalations,
                ["recoveries"] = gov.Recoveries,
                ["abstained_polls"] = gov.AbstainedPolls,
                ["deadlocks_prevented_total"] = gov.DeadlocksPreventedTotal
            };
        }

        static bool IsFiniteNonNegative(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0.0;
        }

        // Exact string helpers matching k2_never_oom.c verbatim.
        internal static string StatusStr(K2Status status)
        {
            switch (status) {
                case K2Status.Ok: return "K2G_OK";
                case K2Status.ErrNullArg: return "K2G_ERR_NULL_ARG";
                case K2Status.ErrInvalidConfig: return "K2G_ERR_INVALID_CONFIG";
                case K2Status.ErrInvalidSample: return "K2G_ERR_INVALID_SAMPLE";
                case K2Status.ErrOverflow: return "K2G_ERR_OVERFLOW";
                case K2Status.AdmitRejectTooLarge: return "K2G_ADMIT_REJECT_TOO_LARGE";
                default: return "K2G_STATUS_UNKNOWN";
            }
        }

        internal static string PressureStr(K2Pressure level)
        {
            switch (level) {
                case K2Pressure.Green: return "GREEN";
                case K2Pressure.Yellow: return "YELLOW";
                case K2Pressure.Orange: return "ORANGE";
                case K2Pressure.Red: return "RED";
                default: return "UNKNOWN";
            }
        }

        internal static string DecisionStr(K2AdmissionDecision decision)
        {
            switch (decision) {
                case K2AdmissionDecision.Normal: return "ADMIT_NORMAL";
                case K2AdmissionDecision.NoPrefetch: return "ADMIT_NO_PREFETCH";
                case K2AdmissionDecision.QueueConcurrency: return "QUEUE_CONCURRENCY";
                case K2AdmissionDecision.SingleClampedCtx: return "ADMIT_SINGLE_CLAMPED_CTX";
                case K2AdmissionDecision.SingleAfterShed: return "ADMIT_SINGLE_AFTER_SHED";
                default: return "UNKNOWN";
            }
        }
    }
}
