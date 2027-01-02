// Pure C# 7.3 port of h4_moe_planner.{h,c} (MIT-0 reference oracle)
// H4 AdaOffload 3-Tier Asymmetric MoE Residency & Activation-Shipping Planner.
// Zero external dependencies, zero unsafe code, bit-level IEEE-754 finiteness checks,
// iterative bottom-up mergesort, fail-closed FP32/FP16 router enforcement.

using System;
using System.Collections.Generic;

namespace ArcaneDesktop
{
    internal enum H4Status
    {
        Ok = 0,
        ErrNullArg = 1,
        ErrInvalidModel = 2,
        ErrInvalidBudget = 3,
        ErrRouterDtypeRejected = 4,
        ErrInvalidDtype = 5,
        ErrDtypeMismatch = 6,
        ErrOverflow = 7,
        ErrBudgetUnderflow = 8,
        ErrExceedsAllTiers = 9,
        ErrBufferTooSmall = 10,
        ErrMisalignedScratch = 11,
        ErrExpertOutOfRange = 12,
        ErrDuplicateExpert = 13,
        ErrMissingExpert = 14,
        ErrInvalidExpertSize = 15,
        ErrInvalidFreq = 16,
        ErrNonFinite = 17,
        ErrConservationViolated = 18,
        ErrInvalidSample = 19,
        ErrSingularX = 20,
        ErrDegenerateFit = 21,
        ErrNegativeSlope = 22,
        ErrInvalidFit = 23,
        ErrNegativePrediction = 24,
        ErrInvalidThreshold = 25,
        ErrInvalidDispatch = 26
    }

    internal enum H4Dtype
    {
        Invalid = 0,
        Fp32 = 1,
        Fp16 = 2,
        Bf16 = 3,
        Q8_0 = 4,
        Q4_K = 5,
        Q4_0 = 6,
        Q6_K = 7,
        Mxfp4 = 8,
        Nvfp4 = 9,
        Mxfp8 = 10,
        Fp8E4m3fn = 11,
        Fp8E4m3fnuz = 12,
        Int8 = 13,
        Int4 = 14,
        Count = 15
    }

    internal enum H4TierId : byte
    {
        Tier0FastGpu = 0,
        Tier1BulkGpu = 1,
        Tier2HostNvme = 2
    }

    internal enum H4DispatchMode
    {
        LocalOnly = 0,
        ActivationShip = 1,
        WeightStream = 2,
        PrefillWeightStream = 3
    }

    internal struct H4ModelSpec
    {
        internal uint NumLayers { get; set; }
        internal uint ExpertsPerLayer { get; set; }
        internal uint TopK { get; set; }
        internal uint HiddenDim { get; set; }
        internal ulong DenseSpineBytes { get; set; }
        internal ulong RouterBytes { get; set; }
        internal ulong HotKvBytes { get; set; }
        internal ulong Tier1KvBytes { get; set; }
        internal H4Dtype RouterDtype { get; set; }
        internal H4Dtype ExpertDtype { get; set; }
        internal H4Dtype ActivationDtype { get; set; }
    }

    internal struct H4BudgetSpec
    {
        internal ulong Tier0TotalBytes { get; set; }
        internal ulong Tier0ReserveBytes { get; set; }
        internal ulong Tier1TotalBytes { get; set; }
        internal ulong Tier1ReserveBytes { get; set; }
        internal ulong Tier2TotalBytes { get; set; }
        internal ulong Tier2ReserveBytes { get; set; }
        internal uint Tier0SupportedDtypesMask { get; set; }
        internal uint Tier1SupportedDtypesMask { get; set; }
        internal uint Tier2SupportedDtypesMask { get; set; }
    }

    internal struct H4ExpertEntry
    {
        internal uint LayerId { get; set; }
        internal uint ExpertId { get; set; }
        internal ulong WeightBytes { get; set; }
        internal double Freq { get; set; }
    }

    internal struct H4Assignment
    {
        internal uint LayerId;
        internal uint ExpertId;
        internal uint Rank;
        internal byte Tier;
        internal ulong WeightBytes;
        internal double Freq;
    }

    internal struct H4PlanSummary
    {
        internal uint TotalExperts;
        internal uint Tier0Experts;
        internal uint Tier1Experts;
        internal uint Tier2Experts;
        internal ulong Tier0FixedBytes;
        internal ulong Tier0RouterBytes;
        internal ulong Tier0ExpertBytes;
        internal ulong Tier0UsedBytes;
        internal ulong Tier0UsableBytes;
        internal ulong Tier0FreeBytes;
        internal ulong Tier1KvBytes;
        internal ulong Tier1ExpertBytes;
        internal ulong Tier1UsedBytes;
        internal ulong Tier1UsableBytes;
        internal ulong Tier1FreeBytes;
        internal ulong Tier2ExpertBytes;
        internal ulong Tier2UsableBytes;
        internal ulong Tier2FreeBytes;
        internal double Tier0FreqShare;
        internal double Tier1FreqShare;
        internal double Tier2FreqShare;
        internal byte RouterTier;
        internal byte RouterDtype;
        internal byte ConservationVerified;
        internal byte DisjointVerified;
    }

    internal struct H4OlsSample
    {
        internal double Bytes { get; set; }
        internal double TimeUs { get; set; }
    }

    internal struct H4OlsFit
    {
        internal double InterceptUs;
        internal double SlopeUsPerByte;
        internal double EffBandwidthGbps;
        internal double RSquared;
        internal double WapePct;
        internal double MaxAbsErrUs;
        internal byte Valid;
    }

    internal struct H4DispatchInput
    {
        internal uint BatchM { get; set; }
        internal uint HiddenDim { get; set; }
        internal uint NumLayerExperts { get; set; }
        internal uint TopK { get; set; }
        internal uint ActiveTier1Experts { get; set; }
        internal uint Tier1RoutedTokens { get; set; }
        internal uint PrefillSwitchM { get; set; }
        internal H4Dtype ActivationDtype { get; set; }
        internal ulong ExpertWeightBytes { get; set; }
        internal H4OlsFit LinkActFit { get; set; }
        internal H4OlsFit LinkWeightFit { get; set; }
        internal H4OlsFit Tier0ExecFit { get; set; }
        internal H4OlsFit Tier1ExecFit { get; set; }
        internal byte UseTokenComputeFits { get; set; }
        internal H4OlsFit Tier0TokExecFit { get; set; }
        internal H4OlsFit Tier1TokExecFit { get; set; }
        internal double Tier0LocalBusyUs { get; set; }
        internal double Tier2FetchUs { get; set; }
        internal double Tier2CpuUs { get; set; }
    }

    internal struct H4DispatchPlan
    {
        internal H4DispatchMode Mode;
        internal byte PrefillZoneEntered;
        internal byte ActBytesSmaller;
        internal byte Valid;
        internal ulong ActRowBytes;
        internal ulong ActBytesOneWay;
        internal ulong ActBytesRoundtrip;
        internal ulong WeightBytesTotal;
        internal ulong ActCrossoverTokens;
        internal double ActLinkUs;
        internal double Tier1ComputeUs;
        internal double Tier1TokComputeUs;
        internal double ActBranchUs;
        internal double ActLayerUs;
        internal double WeightLinkUs;
        internal double Tier0ExtraComputeUs;
        internal double Tier0TokComputeUs;
        internal double WeightBranchUs;
        internal double WeightLayerUs;
        internal double SelectedLayerUs;
        internal double SavingsVsAltUs;
        internal double OverlapHiddenUs;
    }

    internal static class H4AsymmetricMoEPlannerService
    {
        internal const uint ApiVersion = 1u;
        internal const uint MaxLayers = 256u;
        internal const uint MaxExpertsPerLayer = 4096u;
        internal const uint MaxTotalExperts = 1048576u;

        // AdaOffload prefill switchover threshold bounds (tokens M in [300, 400]).
        internal const uint PrefillSwitchMinM = 300u;
        internal const uint PrefillSwitchMaxM = 400u;
        internal const uint PrefillSwitchDefM = 350u;

        // 4-point ordinary least-squares profiler sample count.
        internal const int OlsNumPoints = 4;

        const ulong F64ExpMask = 0x7FF0000000000000UL;
        const ulong F64AbsMask = 0x7FFFFFFFFFFFFFFFUL;
        const ulong ScratchAlign = 8UL;
        const double OlsCondEps = 1.0e-14;
        const double R2RoundTol = 1.0e-12;

        internal static uint DtypeBit(H4Dtype dt)
        {
            return 1u << (int)dt;
        }

        // Bit-level IEEE-754 finiteness check (C# 7.3 / .NET Framework 4.x safe — no double.IsFinite).
        static bool IsFinite(double x)
        {
            ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
            return (bits & F64ExpMask) != F64ExpMask;
        }

        static double Dabs(double x)
        {
            ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(x)) & F64AbsMask;
            return BitConverter.Int64BitsToDouble(unchecked((long)bits));
        }

        static double NormZero(double x)
        {
            return (x == 0.0) ? 0.0 : x;
        }

        static double Max2(double a, double b)
        {
            return (a >= b) ? a : b;
        }

        static double Min2(double a, double b)
        {
            return (a <= b) ? a : b;
        }

        static bool AddU64(ulong a, ulong b, out ulong result)
        {
            if (a > ulong.MaxValue - b) {
                result = 0UL;
                return false;
            }
            result = a + b;
            return true;
        }

        static bool MulU64(ulong a, ulong b, out ulong result)
        {
            if (a != 0UL && b > ulong.MaxValue / a) {
                result = 0UL;
                return false;
            }
            result = a * b;
            return true;
        }

        static bool AlignUpU64(ulong value, ulong align, out ulong result)
        {
            ulong rem = value % align;
            if (rem == 0UL) {
                result = value;
                return true;
            }
            return AddU64(value, align - rem, out result);
        }

        internal static string StatusStr(H4Status st)
        {
            switch (st) {
                case H4Status.Ok: return "ok";
                case H4Status.ErrNullArg: return "null argument";
                case H4Status.ErrInvalidModel: return "invalid model specification";
                case H4Status.ErrInvalidBudget: return "invalid budget specification";
                case H4Status.ErrRouterDtypeRejected: return "router dtype rejected (only FP32 or FP16 allowed)";
                case H4Status.ErrInvalidDtype: return "invalid dtype";
                case H4Status.ErrDtypeMismatch: return "dtype unsupported by target tier mask";
                case H4Status.ErrOverflow: return "integer overflow";
                case H4Status.ErrBudgetUnderflow: return "budget underflow after reserve/fixed footprint";
                case H4Status.ErrExceedsAllTiers: return "experts exceed combined tier 0+1+2 capacity";
                case H4Status.ErrBufferTooSmall: return "caller buffer or scratch slab too small";
                case H4Status.ErrMisalignedScratch: return "scratch slab is not 8-byte aligned";
                case H4Status.ErrExpertOutOfRange: return "expert layer_id or expert_id out of range";
                case H4Status.ErrDuplicateExpert: return "duplicate (layer_id, expert_id) entry";
                case H4Status.ErrMissingExpert: return "missing (layer_id, expert_id) entry";
                case H4Status.ErrInvalidExpertSize: return "expert weight_bytes must be > 0";
                case H4Status.ErrInvalidFreq: return "expert frequency must be >= 0.0";
                case H4Status.ErrNonFinite: return "non-finite floating-point value (NaN/Inf)";
                case H4Status.ErrConservationViolated: return "residency conservation or disjointness violated";
                case H4Status.ErrInvalidSample: return "OLS sample bytes and time_us must be >= 0.0";
                case H4Status.ErrSingularX: return "OLS design matrix singular or ill-conditioned";
                case H4Status.ErrDegenerateFit: return "OLS fit degenerate (zero mean latency)";
                case H4Status.ErrNegativeSlope: return "OLS slope negative (non-physical latency model)";
                case H4Status.ErrInvalidFit: return "OLS fit struct invalid or corrupted";
                case H4Status.ErrNegativePrediction: return "OLS predicted latency is negative";
                case H4Status.ErrInvalidThreshold: return "prefill switch threshold outside [300, 400]";
                case H4Status.ErrInvalidDispatch: return "invalid dispatch request geometry";
                default: return "unknown h4m status";
            }
        }

        // Strict Route Flip safety guard: ONLY FP32 or FP16 routers permitted.
        // Quantized routers and BF16 (lacks native Tensor Cores on sm_75) are strictly rejected.
        internal static bool IsRouterDtypeAllowed(H4Dtype dt)
        {
            return dt == H4Dtype.Fp32 || dt == H4Dtype.Fp16;
        }

        static bool IsValidDtype(H4Dtype dt)
        {
            return dt > H4Dtype.Invalid && dt < H4Dtype.Count;
        }

        internal static H4Status ActivationRowBytes(
            uint hiddenDim,
            H4Dtype actDtype,
            ref ulong outBytes)
        {
            if (hiddenDim == 0u) return H4Status.ErrInvalidModel;

            ulong row;
            switch (actDtype) {
                case H4Dtype.Fp32:
                    if (!MulU64(hiddenDim, 4UL, out row)) return H4Status.ErrOverflow;
                    break;
                case H4Dtype.Fp16:
                case H4Dtype.Bf16:
                    if (!MulU64(hiddenDim, 2UL, out row)) return H4Status.ErrOverflow;
                    break;
                case H4Dtype.Q8_0:
                    if ((hiddenDim % 32u) != 0u) return H4Status.ErrInvalidModel;
                    if (!MulU64(hiddenDim / 32u, 34UL, out row)) return H4Status.ErrOverflow;
                    break;
                default:
                    return H4Status.ErrInvalidDtype;
            }

            outBytes = row;
            return H4Status.Ok;
        }

        internal static H4Status ActivationTensorBytes(
            uint nTokens,
            uint hiddenDim,
            H4Dtype actDtype,
            ref ulong outBytes)
        {
            ulong row = 0UL;
            H4Status st = ActivationRowBytes(hiddenDim, actDtype, ref row);
            if (st != H4Status.Ok) return st;

            ulong total;
            if (!MulU64(nTokens, row, out total)) return H4Status.ErrOverflow;
            outBytes = total;
            return H4Status.Ok;
        }

        internal static H4Status PlanScratchBytes(uint totalExperts, ref ulong outBytes)
        {
            if (totalExperts == 0u || totalExperts > MaxTotalExperts) {
                return H4Status.ErrInvalidModel;
            }
            ulong n = totalExperts;
            ulong u32Bytes;
            ulong u32Aligned;
            ulong u8Aligned;
            if (!MulU64(n, 4UL, out u32Bytes) ||
                !AlignUpU64(u32Bytes, ScratchAlign, out u32Aligned) ||
                !AlignUpU64(n, ScratchAlign, out u8Aligned)) {
                return H4Status.ErrOverflow;
            }
            ulong total = 0UL;
            // 4 x uint32 arrays (order, tmp, canonToInput, canonRank) + 3 x byte arrays (seen, plannedTier, auditSeen).
            if (!AddU64(total, u32Aligned, out total) ||
                !AddU64(total, u32Aligned, out total) ||
                !AddU64(total, u32Aligned, out total) ||
                !AddU64(total, u32Aligned, out total) ||
                !AddU64(total, u8Aligned, out total) ||
                !AddU64(total, u8Aligned, out total) ||
                !AddU64(total, u8Aligned, out total)) {
                return H4Status.ErrOverflow;
            }
            outBytes = total;
            return H4Status.Ok;
        }

        internal static H4Status VerifyScratchBytes(uint totalExperts, ref ulong outBytes)
        {
            if (totalExperts == 0u || totalExperts > MaxTotalExperts) {
                return H4Status.ErrInvalidModel;
            }
            outBytes = totalExperts;
            return H4Status.Ok;
        }

        struct DerivedBudgets
        {
            internal uint TotalExperts;
            internal ulong Tier0FixedBytes;
            internal ulong Tier0UsableBytes;
            internal ulong Tier0ExpertBudget;
            internal ulong Tier1UsableBytes;
            internal ulong Tier1ExpertBudget;
            internal ulong Tier2UsableBytes;
        }

        static H4Status ValidateModelAndBudget(
            in H4ModelSpec model,
            in H4BudgetSpec budget,
            bool checkCapacityDtypeMasks,
            out DerivedBudgets db)
        {
            db = default(DerivedBudgets);

            if (model.NumLayers == 0u || model.NumLayers > MaxLayers) {
                return H4Status.ErrInvalidModel;
            }
            if (model.ExpertsPerLayer == 0u || model.ExpertsPerLayer > MaxExpertsPerLayer) {
                return H4Status.ErrInvalidModel;
            }
            ulong totalU64;
            if (!MulU64(model.NumLayers, model.ExpertsPerLayer, out totalU64)) {
                return H4Status.ErrOverflow;
            }
            if (totalU64 == 0UL || totalU64 > MaxTotalExperts) {
                return H4Status.ErrInvalidModel;
            }
            if (model.TopK == 0u || model.TopK > model.ExpertsPerLayer) {
                return H4Status.ErrInvalidModel;
            }
            if (model.HiddenDim == 0u || model.RouterBytes == 0UL) {
                return H4Status.ErrInvalidModel;
            }

            // Fail-closed Route Flip guard: router MUST be FP32 or FP16.
            if (!IsRouterDtypeAllowed(model.RouterDtype)) {
                return H4Status.ErrRouterDtypeRejected;
            }
            if (!IsValidDtype(model.ExpertDtype)) {
                return H4Status.ErrInvalidDtype;
            }
            ulong actRow = 0UL;
            H4Status st = ActivationRowBytes(model.HiddenDim, model.ActivationDtype, ref actRow);
            if (st != H4Status.Ok) {
                return st;
            }

            // Explicit dtype tag check on Tier 0 router.
            if (budget.Tier0SupportedDtypesMask != 0u &&
                (budget.Tier0SupportedDtypesMask & DtypeBit(model.RouterDtype)) == 0u) {
                return H4Status.ErrDtypeMismatch;
            }

            // Checked reserve subtractions.
            if (budget.Tier0ReserveBytes > budget.Tier0TotalBytes ||
                budget.Tier1ReserveBytes > budget.Tier1TotalBytes ||
                budget.Tier2ReserveBytes > budget.Tier2TotalBytes) {
                return H4Status.ErrBudgetUnderflow;
            }

            ulong t0Usable = budget.Tier0TotalBytes - budget.Tier0ReserveBytes;
            ulong t1Usable = budget.Tier1TotalBytes - budget.Tier1ReserveBytes;
            ulong t2Usable = budget.Tier2TotalBytes - budget.Tier2ReserveBytes;

            ulong t0Fixed;
            if (!AddU64(model.DenseSpineBytes, model.RouterBytes, out t0Fixed) ||
                !AddU64(t0Fixed, model.HotKvBytes, out t0Fixed)) {
                return H4Status.ErrOverflow;
            }
            if (t0Fixed > t0Usable) {
                return H4Status.ErrBudgetUnderflow;
            }
            if (model.Tier1KvBytes > t1Usable) {
                return H4Status.ErrBudgetUnderflow;
            }

            ulong t0ExpertBudget = t0Usable - t0Fixed;
            ulong t1ExpertBudget = t1Usable - model.Tier1KvBytes;

            if (checkCapacityDtypeMasks) {
                uint expertBit = DtypeBit(model.ExpertDtype);
                if (t0ExpertBudget > 0UL &&
                    budget.Tier0SupportedDtypesMask != 0u &&
                    (budget.Tier0SupportedDtypesMask & expertBit) == 0u) {
                    return H4Status.ErrDtypeMismatch;
                }
                if (t1ExpertBudget > 0UL &&
                    budget.Tier1SupportedDtypesMask != 0u &&
                    (budget.Tier1SupportedDtypesMask & expertBit) == 0u) {
                    return H4Status.ErrDtypeMismatch;
                }
                if (t2Usable > 0UL &&
                    budget.Tier2SupportedDtypesMask != 0u &&
                    (budget.Tier2SupportedDtypesMask & expertBit) == 0u) {
                    return H4Status.ErrDtypeMismatch;
                }
            }

            db = new DerivedBudgets {
                TotalExperts = (uint)totalU64,
                Tier0FixedBytes = t0Fixed,
                Tier0UsableBytes = t0Usable,
                Tier0ExpertBudget = t0ExpertBudget,
                Tier1UsableBytes = t1Usable,
                Tier1ExpertBudget = t1ExpertBudget,
                Tier2UsableBytes = t2Usable
            };
            return H4Status.Ok;
        }

        // Descending freq, tie-broken ascending (layer_id, expert_id).
        static bool ExpertPrecedes(in H4ExpertEntry a, in H4ExpertEntry b)
        {
            if (a.Freq > b.Freq) return true;
            if (a.Freq < b.Freq) return false;
            if (a.LayerId < b.LayerId) return true;
            if (a.LayerId > b.LayerId) return false;
            return a.ExpertId <= b.ExpertId;
        }

        // Deterministic iterative bottom-up mergesort (O(N log N), zero recursion).
        static void SortExpertsDescFreq(H4ExpertEntry[] experts, uint n, uint[] order, uint[] tmp)
        {
            uint[] src = order;
            uint[] dst = tmp;
            for (uint width = 1u; width < n; width = (width > n / 2u) ? n : (width * 2u)) {
                uint left = 0u;
                while (left < n) {
                    uint mid = (n - left > width) ? (left + width) : n;
                    uint right = (n - mid > width) ? (mid + width) : n;
                    uint i = left;
                    uint j = mid;
                    uint k = left;

                    while (i < mid && j < right) {
                        if (ExpertPrecedes(in experts[src[i]], in experts[src[j]])) {
                            dst[k++] = src[i++];
                        } else {
                            dst[k++] = src[j++];
                        }
                    }
                    while (i < mid) dst[k++] = src[i++];
                    while (j < right) dst[k++] = src[j++];
                    left = right;
                }
                uint[] swap = src;
                src = dst;
                dst = swap;
            }
            if (!ReferenceEquals(src, order)) {
                Array.Copy(src, 0, order, 0, (int)n);
            }
        }

        internal static H4Status PlanResidency(
            in H4ModelSpec model,
            in H4BudgetSpec budget,
            H4ExpertEntry[] experts,
            uint numExperts,
            H4Assignment[] outAssignments,
            uint outAssignmentsCap,
            ref H4PlanSummary outSummary)
        {
            if (experts == null || outAssignments == null) {
                return H4Status.ErrNullArg;
            }
            DerivedBudgets db;
            H4Status st = ValidateModelAndBudget(in model, in budget, true, out db);
            if (st != H4Status.Ok) return st;

            uint n = db.TotalExperts;
            if (numExperts < n) return H4Status.ErrMissingExpert;
            if (numExperts > n) return H4Status.ErrInvalidModel;
            if ((ulong)experts.Length < numExperts) return H4Status.ErrMissingExpert;
            if (outAssignmentsCap < n || (ulong)outAssignments.Length < outAssignmentsCap) {
                return H4Status.ErrBufferTooSmall;
            }

            ulong scratchReq = 0UL;
            st = PlanScratchBytes(n, ref scratchReq);
            if (st != H4Status.Ok) return st;

            var order = new uint[n];
            var tmp = new uint[n];
            var canonToInput = new uint[n];
            var canonRank = new uint[n];
            var seen = new byte[n];
            var plannedTier = new byte[n];
            var auditSeen = new byte[n];

            // Validate every expert entry (bounds, uniqueness, size, freq, overflow).
            uint seenCount = 0u;
            ulong totalWeightCheck = 0UL;
            double totalFreq = 0.0;
            for (uint i = 0u; i < n; i++) {
                H4ExpertEntry e = experts[i];
                if (e.LayerId >= model.NumLayers || e.ExpertId >= model.ExpertsPerLayer) {
                    return H4Status.ErrExpertOutOfRange;
                }
                if (e.WeightBytes == 0UL) {
                    return H4Status.ErrInvalidExpertSize;
                }
                if (!IsFinite(e.Freq)) {
                    return H4Status.ErrNonFinite;
                }
                if (e.Freq < 0.0) {
                    return H4Status.ErrInvalidFreq;
                }
                if (!AddU64(totalWeightCheck, e.WeightBytes, out totalWeightCheck)) {
                    return H4Status.ErrOverflow;
                }
                totalFreq += e.Freq;
                if (!IsFinite(totalFreq)) {
                    return H4Status.ErrNonFinite;
                }

                uint flatId = (uint)((ulong)e.LayerId * model.ExpertsPerLayer + e.ExpertId);
                if (seen[flatId] != 0) {
                    return H4Status.ErrDuplicateExpert;
                }
                seen[flatId] = 1;
                seenCount++;
                canonToInput[flatId] = i;
                order[i] = i;
            }
            if (seenCount != n) {
                return H4Status.ErrMissingExpert;
            }

            SortExpertsDescFreq(experts, n, order, tmp);

            // Monotonic frequency-prefix greedy packing: Tier 0 -> Tier 1 -> Tier 2.
            byte currentTier = (byte)H4TierId.Tier0FastGpu;
            ulong[] tierExpertUsed = new ulong[3];
            uint[] tierExpertCnt = new uint[3];
            double[] tierFreqSum = new double[3];

            for (uint i = 0u; i < n; i++) {
                H4ExpertEntry e = experts[order[i]];
                uint flatId = e.LayerId * model.ExpertsPerLayer + e.ExpertId;
                ulong nextUsed;
                bool placed = false;

                if (currentTier == (byte)H4TierId.Tier0FastGpu) {
                    if (AddU64(tierExpertUsed[0], e.WeightBytes, out nextUsed) &&
                        nextUsed <= db.Tier0ExpertBudget) {
                        tierExpertUsed[0] = nextUsed;
                        placed = true;
                    } else {
                        currentTier = (byte)H4TierId.Tier1BulkGpu;
                    }
                }
                if (!placed && currentTier == (byte)H4TierId.Tier1BulkGpu) {
                    if (AddU64(tierExpertUsed[1], e.WeightBytes, out nextUsed) &&
                        nextUsed <= db.Tier1ExpertBudget) {
                        tierExpertUsed[1] = nextUsed;
                        placed = true;
                    } else {
                        currentTier = (byte)H4TierId.Tier2HostNvme;
                    }
                }
                if (!placed && currentTier == (byte)H4TierId.Tier2HostNvme) {
                    if (AddU64(tierExpertUsed[2], e.WeightBytes, out nextUsed) &&
                        nextUsed <= db.Tier2UsableBytes) {
                        tierExpertUsed[2] = nextUsed;
                        placed = true;
                    }
                }
                if (!placed) {
                    return H4Status.ErrExceedsAllTiers;
                }

                plannedTier[flatId] = currentTier;
                canonRank[flatId] = i;
                tierExpertCnt[currentTier]++;
                tierFreqSum[currentTier] += e.Freq;
                if (!IsFinite(tierFreqSum[currentTier])) {
                    return H4Status.ErrNonFinite;
                }
            }

            // Internal fail-closed conservation, disjointness, monotonicity & budget audit.
            ulong[] auditWeightUsed = new ulong[3];
            uint[] auditCnt = new uint[3];
            uint auditTotalSeen = 0u;
            byte prevTier = 0;

            for (uint i = 0u; i < n; i++) {
                H4ExpertEntry e = experts[order[i]];
                uint flatId = e.LayerId * model.ExpertsPerLayer + e.ExpertId;
                byte t = plannedTier[flatId];

                if (t > (byte)H4TierId.Tier2HostNvme) return H4Status.ErrConservationViolated;
                if (t < prevTier) return H4Status.ErrConservationViolated;
                prevTier = t;
                if (auditSeen[flatId] != 0) return H4Status.ErrConservationViolated;
                auditSeen[flatId] = 1;
                auditTotalSeen++;

                ulong nextW;
                if (!AddU64(auditWeightUsed[t], e.WeightBytes, out nextW)) {
                    return H4Status.ErrOverflow;
                }
                auditWeightUsed[t] = nextW;
                auditCnt[t]++;
            }

            if (auditTotalSeen != n ||
                (ulong)auditCnt[0] + auditCnt[1] + auditCnt[2] != n ||
                auditWeightUsed[0] > db.Tier0ExpertBudget ||
                auditWeightUsed[1] > db.Tier1ExpertBudget ||
                auditWeightUsed[2] > db.Tier2UsableBytes ||
                auditCnt[0] != tierExpertCnt[0] ||
                auditCnt[1] != tierExpertCnt[1] ||
                auditCnt[2] != tierExpertCnt[2] ||
                auditWeightUsed[0] != tierExpertUsed[0] ||
                auditWeightUsed[1] != tierExpertUsed[1] ||
                auditWeightUsed[2] != tierExpertUsed[2]) {
                return H4Status.ErrConservationViolated;
            }

            var summary = new H4PlanSummary {
                TotalExperts = n,
                Tier0Experts = tierExpertCnt[0],
                Tier1Experts = tierExpertCnt[1],
                Tier2Experts = tierExpertCnt[2],
                Tier0FixedBytes = db.Tier0FixedBytes,
                Tier0RouterBytes = model.RouterBytes,
                Tier0ExpertBytes = tierExpertUsed[0],
                Tier0UsedBytes = db.Tier0FixedBytes + tierExpertUsed[0],
                Tier0UsableBytes = db.Tier0UsableBytes,
                Tier0FreeBytes = db.Tier0UsableBytes - (db.Tier0FixedBytes + tierExpertUsed[0]),
                Tier1KvBytes = model.Tier1KvBytes,
                Tier1ExpertBytes = tierExpertUsed[1],
                Tier1UsedBytes = model.Tier1KvBytes + tierExpertUsed[1],
                Tier1UsableBytes = db.Tier1UsableBytes,
                Tier1FreeBytes = db.Tier1UsableBytes - (model.Tier1KvBytes + tierExpertUsed[1]),
                Tier2ExpertBytes = tierExpertUsed[2],
                Tier2UsableBytes = db.Tier2UsableBytes,
                Tier2FreeBytes = db.Tier2UsableBytes - tierExpertUsed[2],
                RouterTier = (byte)H4TierId.Tier0FastGpu,
                RouterDtype = (byte)model.RouterDtype,
                ConservationVerified = 1,
                DisjointVerified = 1
            };

            if (totalFreq > 0.0) {
                summary.Tier0FreqShare = NormZero(tierFreqSum[0] / totalFreq);
                summary.Tier1FreqShare = NormZero(tierFreqSum[1] / totalFreq);
                summary.Tier2FreqShare = NormZero(tierFreqSum[2] / totalFreq);
            }

            // Commit canonical (layer_id, expert_id) ascending outputs only after audit succeeds.
            for (uint i = 0u; i < n; i++) {
                H4ExpertEntry e = experts[canonToInput[i]];
                outAssignments[i] = new H4Assignment {
                    LayerId = e.LayerId,
                    ExpertId = e.ExpertId,
                    Rank = canonRank[i],
                    Tier = plannedTier[i],
                    WeightBytes = e.WeightBytes,
                    Freq = NormZero(e.Freq)
                };
            }
            outSummary = summary;
            return H4Status.Ok;
        }

        // Overload mirroring C99 explicit scratch size/alignment guardrails.
        internal static H4Status PlanResidency(
            in H4ModelSpec model,
            in H4BudgetSpec budget,
            H4ExpertEntry[] experts,
            uint numExperts,
            byte[] scratch,
            ulong scratchBytes,
            int scratchOffset,
            H4Assignment[] outAssignments,
            uint outAssignmentsCap,
            ref H4PlanSummary outSummary)
        {
            if (experts == null || scratch == null || outAssignments == null) {
                return H4Status.ErrNullArg;
            }
            DerivedBudgets db;
            H4Status st = ValidateModelAndBudget(in model, in budget, true, out db);
            if (st != H4Status.Ok) return st;

            if (numExperts < db.TotalExperts) return H4Status.ErrMissingExpert;
            if (numExperts > db.TotalExperts) return H4Status.ErrInvalidModel;
            if (outAssignmentsCap < db.TotalExperts || (ulong)outAssignments.Length < outAssignmentsCap) {
                return H4Status.ErrBufferTooSmall;
            }
            if (scratchOffset < 0 || (scratchOffset % (int)ScratchAlign) != 0) {
                return H4Status.ErrMisalignedScratch;
            }
            ulong reqScratch = 0UL;
            st = PlanScratchBytes(db.TotalExperts, ref reqScratch);
            if (st != H4Status.Ok) return st;
            if (scratchBytes < reqScratch || (ulong)(scratch.Length - scratchOffset) < reqScratch) {
                return H4Status.ErrBufferTooSmall;
            }

            return PlanResidency(in model, in budget, experts, numExperts, outAssignments, outAssignmentsCap, ref outSummary);
        }

        // Standalone conservation, disjointness, and budget verifier.
        internal static H4Status VerifyResidency(
            in H4ModelSpec model,
            in H4BudgetSpec budget,
            H4Assignment[] assignments,
            uint numAssignments)
        {
            if (assignments == null) return H4Status.ErrNullArg;
            DerivedBudgets db;
            H4Status st = ValidateModelAndBudget(in model, in budget, false, out db);
            if (st != H4Status.Ok) return st;

            uint n = db.TotalExperts;
            if (numAssignments != n || (ulong)assignments.Length < n) {
                return H4Status.ErrConservationViolated;
            }

            var seen = new byte[n];
            uint[] cnt = new uint[3];
            ulong[] used = new ulong[3];
            uint expertBit = DtypeBit(model.ExpertDtype);

            for (uint i = 0u; i < n; i++) {
                H4Assignment a = assignments[i];
                if (a.LayerId >= model.NumLayers || a.ExpertId >= model.ExpertsPerLayer) {
                    return H4Status.ErrExpertOutOfRange;
                }
                if (a.Tier > (byte)H4TierId.Tier2HostNvme) {
                    return H4Status.ErrConservationViolated;
                }
                if (a.WeightBytes == 0UL) {
                    return H4Status.ErrInvalidExpertSize;
                }
                if (!IsFinite(a.Freq)) {
                    return H4Status.ErrNonFinite;
                }
                if (a.Freq < 0.0) {
                    return H4Status.ErrInvalidFreq;
                }

                uint flatId = a.LayerId * model.ExpertsPerLayer + a.ExpertId;
                if (seen[flatId] != 0) {
                    return H4Status.ErrDuplicateExpert;
                }
                seen[flatId] = 1;

                ulong nextUsed;
                if (!AddU64(used[a.Tier], a.WeightBytes, out nextUsed)) {
                    return H4Status.ErrOverflow;
                }
                used[a.Tier] = nextUsed;
                cnt[a.Tier]++;
            }

            for (uint i = 0u; i < n; i++) {
                if (seen[i] == 0) return H4Status.ErrMissingExpert;
            }
            if ((ulong)cnt[0] + cnt[1] + cnt[2] != n) {
                return H4Status.ErrConservationViolated;
            }
            if (used[0] > db.Tier0ExpertBudget ||
                used[1] > db.Tier1ExpertBudget ||
                used[2] > db.Tier2UsableBytes) {
                return H4Status.ErrConservationViolated;
            }
            if ((cnt[0] > 0u && budget.Tier0SupportedDtypesMask != 0u &&
                 (budget.Tier0SupportedDtypesMask & expertBit) == 0u) ||
                (cnt[1] > 0u && budget.Tier1SupportedDtypesMask != 0u &&
                 (budget.Tier1SupportedDtypesMask & expertBit) == 0u) ||
                (cnt[2] > 0u && budget.Tier2SupportedDtypesMask != 0u &&
                 (budget.Tier2SupportedDtypesMask & expertBit) == 0u)) {
                return H4Status.ErrDtypeMismatch;
            }

            return H4Status.Ok;
        }

        // 4-point centered ordinary least-squares latency fitter (fail-closed).
        internal static H4Status OlsFit4Pt(H4OlsSample[] samples, ref H4OlsFit outFit)
        {
            if (samples == null) return H4Status.ErrNullArg;
            if (samples.Length < OlsNumPoints) return H4Status.ErrInvalidSample;

            double xBar = 0.0;
            double yBar = 0.0;
            double xMaxAbs = 0.0;

            for (int i = 0; i < OlsNumPoints; i++) {
                double xi = samples[i].Bytes;
                double yi = samples[i].TimeUs;
                if (!IsFinite(xi) || !IsFinite(yi)) return H4Status.ErrNonFinite;
                if (xi < 0.0 || yi < 0.0) return H4Status.ErrInvalidSample;
                double ax = Dabs(xi);
                if (ax > xMaxAbs) xMaxAbs = ax;
                xBar += 0.25 * xi;
                yBar += 0.25 * yi;
            }
            if (!IsFinite(xBar) || !IsFinite(yBar)) return H4Status.ErrNonFinite;
            if (yBar <= 0.0) return H4Status.ErrDegenerateFit;

            double sxx = 0.0;
            double sxy = 0.0;
            double syy = 0.0;
            for (int i = 0; i < OlsNumPoints; i++) {
                double dx = samples[i].Bytes - xBar;
                double dy = samples[i].TimeUs - yBar;
                sxx += dx * dx;
                sxy += dx * dy;
                syy += dy * dy;
            }
            if (!IsFinite(sxx) || !IsFinite(sxy) || !IsFinite(syy)) return H4Status.ErrNonFinite;

            if (sxx <= 0.0 || (xMaxAbs > 0.0 && sxx <= OlsCondEps * xMaxAbs * xMaxAbs)) {
                return H4Status.ErrSingularX;
            }

            double slope = sxy / sxx;
            if (!IsFinite(slope)) return H4Status.ErrNonFinite;
            if (slope < 0.0) return H4Status.ErrNegativeSlope;
            slope = NormZero(slope);

            double intercept = yBar - slope * xBar;
            if (!IsFinite(intercept)) return H4Status.ErrNonFinite;
            intercept = NormZero(intercept);

            double ssRes = 0.0;
            double absErrSum = 0.0;
            double maxAbsErr = 0.0;
            for (int i = 0; i < OlsNumPoints; i++) {
                double yhat = intercept + slope * samples[i].Bytes;
                if (!IsFinite(yhat)) return H4Status.ErrNonFinite;
                double err = samples[i].TimeUs - yhat;
                double aerr = Dabs(err);
                ssRes += err * err;
                absErrSum += aerr;
                if (aerr > maxAbsErr) maxAbsErr = aerr;
            }
            if (!IsFinite(ssRes) || !IsFinite(absErrSum) || !IsFinite(maxAbsErr)) {
                return H4Status.ErrNonFinite;
            }

            double wapePct = (25.0 * absErrSum) / yBar;
            if (!IsFinite(wapePct)) return H4Status.ErrNonFinite;
            wapePct = NormZero(wapePct);

            double r2;
            if (syy == 0.0) {
                r2 = (ssRes == 0.0) ? 1.0 : 0.0;
            } else {
                r2 = 1.0 - (ssRes / syy);
                if (!IsFinite(r2)) return H4Status.ErrNonFinite;
                if (r2 > 1.0 && r2 <= 1.0 + R2RoundTol) r2 = 1.0;
                else if (r2 < 0.0 && r2 >= -R2RoundTol) r2 = 0.0;
            }
            r2 = NormZero(r2);

            double effBw = 0.0;
            if (slope > 0.0) {
                effBw = 1.0 / (slope * 1000.0);
                if (!IsFinite(effBw)) return H4Status.ErrNonFinite;
            }

            outFit = new H4OlsFit {
                InterceptUs = intercept,
                SlopeUsPerByte = slope,
                EffBandwidthGbps = effBw,
                RSquared = r2,
                WapePct = wapePct,
                MaxAbsErrUs = NormZero(maxAbsErr),
                Valid = 1
            };
            return H4Status.Ok;
        }

        static H4Status ValidateFit(in H4OlsFit fit)
        {
            if (fit.Valid != 1) return H4Status.ErrInvalidFit;
            if (!IsFinite(fit.InterceptUs) || !IsFinite(fit.SlopeUsPerByte)) {
                return H4Status.ErrNonFinite;
            }
            if (fit.SlopeUsPerByte < 0.0) return H4Status.ErrNegativeSlope;
            return H4Status.Ok;
        }

        internal static H4Status OlsPredictUs(in H4OlsFit fit, double bytes, ref double outTimeUs)
        {
            H4Status st = ValidateFit(in fit);
            if (st != H4Status.Ok) return st;
            if (!IsFinite(bytes)) return H4Status.ErrNonFinite;
            if (bytes < 0.0) return H4Status.ErrInvalidSample;

            double pred = fit.InterceptUs + fit.SlopeUsPerByte * bytes;
            if (!IsFinite(pred)) return H4Status.ErrNonFinite;
            if (pred < 0.0) return H4Status.ErrNegativePrediction;

            outTimeUs = NormZero(pred);
            return H4Status.Ok;
        }

        // Activation-shipping vs weight-streaming planner with M >= 300..400 prefill switchover gate.
        internal static H4Status PlanDispatch(in H4DispatchInput input, ref H4DispatchPlan outPlan)
        {
            if (input.BatchM == 0u || input.HiddenDim == 0u || input.NumLayerExperts == 0u) {
                return H4Status.ErrInvalidDispatch;
            }
            if (input.TopK == 0u || input.TopK > input.NumLayerExperts) {
                return H4Status.ErrInvalidDispatch;
            }
            if (input.ActiveTier1Experts > input.NumLayerExperts) {
                return H4Status.ErrInvalidDispatch;
            }
            ulong maxRouted;
            if (!MulU64(input.BatchM, input.TopK, out maxRouted)) {
                return H4Status.ErrOverflow;
            }
            if (input.ActiveTier1Experts == 0u) {
                if (input.Tier1RoutedTokens != 0u) return H4Status.ErrInvalidDispatch;
            } else {
                if (input.Tier1RoutedTokens < input.ActiveTier1Experts ||
                    input.Tier1RoutedTokens > maxRouted) {
                    return H4Status.ErrInvalidDispatch;
                }
            }
            if (input.PrefillSwitchM < PrefillSwitchMinM || input.PrefillSwitchM > PrefillSwitchMaxM) {
                return H4Status.ErrInvalidThreshold;
            }
            if (input.ExpertWeightBytes == 0UL) {
                return H4Status.ErrInvalidExpertSize;
            }
            if (input.UseTokenComputeFits > 1) {
                return H4Status.ErrInvalidDispatch;
            }
            if (!IsFinite(input.Tier0LocalBusyUs) ||
                !IsFinite(input.Tier2FetchUs) ||
                !IsFinite(input.Tier2CpuUs)) {
                return H4Status.ErrNonFinite;
            }
            if (input.Tier0LocalBusyUs < 0.0 ||
                input.Tier2FetchUs < 0.0 ||
                input.Tier2CpuUs < 0.0) {
                return H4Status.ErrInvalidSample;
            }

            ulong actRow = 0UL;
            H4Status st = ActivationRowBytes(input.HiddenDim, input.ActivationDtype, ref actRow);
            if (st != H4Status.Ok) return st;

            ulong twoRow;
            ulong actOneWay;
            ulong actRt;
            ulong weightTotal;
            if (!MulU64(actRow, 2UL, out twoRow) ||
                !MulU64(input.Tier1RoutedTokens, actRow, out actOneWay) ||
                !MulU64(actOneWay, 2UL, out actRt) ||
                !MulU64(input.ActiveTier1Experts, input.ExpertWeightBytes, out weightTotal)) {
                return H4Status.ErrOverflow;
            }

            H4OlsFit linkActFit = input.LinkActFit;
            H4OlsFit linkWeightFit = input.LinkWeightFit;
            H4OlsFit tier0ExecFit = input.Tier0ExecFit;
            H4OlsFit tier1ExecFit = input.Tier1ExecFit;
            H4OlsFit tier0TokExecFit = input.Tier0TokExecFit;
            H4OlsFit tier1TokExecFit = input.Tier1TokExecFit;

            st = ValidateFit(in linkActFit);
            if (st != H4Status.Ok) return st;
            st = ValidateFit(in linkWeightFit);
            if (st != H4Status.Ok) return st;
            st = ValidateFit(in tier0ExecFit);
            if (st != H4Status.Ok) return st;
            st = ValidateFit(in tier1ExecFit);
            if (st != H4Status.Ok) return st;
            if (input.UseTokenComputeFits == 1) {
                st = ValidateFit(in tier0TokExecFit);
                if (st != H4Status.Ok) return st;
                st = ValidateFit(in tier1TokExecFit);
                if (st != H4Status.Ok) return st;
            }

            byte prefillZone = (input.BatchM >= input.PrefillSwitchM) ? (byte)1 : (byte)0;
            var plan = new H4DispatchPlan {
                PrefillZoneEntered = prefillZone,
                ActRowBytes = actRow,
                ActBytesOneWay = actOneWay,
                ActBytesRoundtrip = actRt,
                WeightBytesTotal = weightTotal,
                ActCrossoverTokens = (input.ExpertWeightBytes - 1UL) / twoRow,
                ActBytesSmaller = (actRt < weightTotal) ? (byte)1 : (byte)0
            };

            if (input.ActiveTier1Experts == 0u) {
                double localT = NormZero(Max2(input.Tier0LocalBusyUs, input.Tier2CpuUs));
                plan.Mode = H4DispatchMode.LocalOnly;
                plan.ActLayerUs = localT;
                plan.WeightLayerUs = localT;
                plan.SelectedLayerUs = localT;
                plan.Valid = 1;
                outPlan = plan;
                return H4Status.Ok;
            }

            double actLinkUs = 0.0;
            double t1CompUs = 0.0;
            double t1TokUs = 0.0;
            double wLinkUs = 0.0;
            double t0ExtraUs = 0.0;
            double t0TokUs = 0.0;

            st = OlsPredictUs(in linkActFit, actRt, ref actLinkUs);
            if (st != H4Status.Ok) return st;
            st = OlsPredictUs(in tier1ExecFit, weightTotal, ref t1CompUs);
            if (st != H4Status.Ok) return st;
            st = OlsPredictUs(in linkWeightFit, weightTotal, ref wLinkUs);
            if (st != H4Status.Ok) return st;
            st = OlsPredictUs(in tier0ExecFit, weightTotal, ref t0ExtraUs);
            if (st != H4Status.Ok) return st;
            if (input.UseTokenComputeFits == 1) {
                st = OlsPredictUs(in tier1TokExecFit, actOneWay, ref t1TokUs);
                if (st != H4Status.Ok) return st;
                st = OlsPredictUs(in tier0TokExecFit, actOneWay, ref t0TokUs);
                if (st != H4Status.Ok) return st;
            }

            t1CompUs += t1TokUs;
            t0ExtraUs += t0TokUs;
            if (!IsFinite(t1CompUs) || !IsFinite(t0ExtraUs)) return H4Status.ErrNonFinite;

            // AdaOffload heterogeneous 3-branch overlapped layer cost equation.
            double actBranch = actLinkUs + t1CompUs + input.Tier2FetchUs;
            double actLayer = Max2(input.Tier0LocalBusyUs, Max2(actBranch, input.Tier2CpuUs));

            double wLinkTotal = wLinkUs + input.Tier2FetchUs;
            double wBranch = Max2(input.Tier0LocalBusyUs, wLinkTotal) + t0ExtraUs;
            double wLayer = Max2(wBranch, input.Tier2CpuUs);

            if (!IsFinite(actBranch) || !IsFinite(actLayer) ||
                !IsFinite(wLinkTotal) || !IsFinite(wBranch) ||
                !IsFinite(wLayer)) {
                return H4Status.ErrNonFinite;
            }

            plan.ActLinkUs = NormZero(actLinkUs);
            plan.Tier1ComputeUs = NormZero(t1CompUs);
            plan.Tier1TokComputeUs = NormZero(t1TokUs);
            plan.ActBranchUs = NormZero(actBranch);
            plan.ActLayerUs = NormZero(actLayer);
            plan.WeightLinkUs = NormZero(wLinkUs);
            plan.Tier0ExtraComputeUs = NormZero(t0ExtraUs);
            plan.Tier0TokComputeUs = NormZero(t0TokUs);
            plan.WeightBranchUs = NormZero(wBranch);
            plan.WeightLayerUs = NormZero(wLayer);

            if (prefillZone != 0) {
                if (wLayer <= actLayer) {
                    plan.Mode = H4DispatchMode.PrefillWeightStream;
                    plan.SelectedLayerUs = NormZero(wLayer);
                    plan.SavingsVsAltUs = NormZero(actLayer - wLayer);
                    plan.OverlapHiddenUs = 0.0;
                } else {
                    plan.Mode = H4DispatchMode.ActivationShip;
                    plan.SelectedLayerUs = NormZero(actLayer);
                    plan.SavingsVsAltUs = NormZero(wLayer - actLayer);
                    plan.OverlapHiddenUs = NormZero(Min2(input.Tier0LocalBusyUs, actBranch));
                }
            } else {
                if (actLayer <= wLayer) {
                    plan.Mode = H4DispatchMode.ActivationShip;
                    plan.SelectedLayerUs = NormZero(actLayer);
                    plan.SavingsVsAltUs = NormZero(wLayer - actLayer);
                    plan.OverlapHiddenUs = NormZero(Min2(input.Tier0LocalBusyUs, actBranch));
                } else {
                    plan.Mode = H4DispatchMode.WeightStream;
                    plan.SelectedLayerUs = NormZero(wLayer);
                    plan.SavingsVsAltUs = NormZero(actLayer - wLayer);
                    plan.OverlapHiddenUs = 0.0;
                }
            }

            plan.Valid = 1;
            outPlan = plan;
            return H4Status.Ok;
        }
    }
}
