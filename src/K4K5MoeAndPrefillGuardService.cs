// Pure C# 7.3 / .NET Framework 4.8 port of Wave 13 K4 & K5 C99 reference oracles:
//   - K4 (k4_moe_streaming.h / k4_moe_streaming.c):
//       12-16 GiB B580/B50 MoE streaming, PR 2901 CPU-resident MoE combine,
//       PCIe byte-accounting & roofline estimator [MODEL_ASSUMPTION],
//       --ctx auto MoE-residency floor calculator, XCPU=0 PCIe-link policy
//       (+ Wave U / V3-GPU narrow-cap, XBUF, PLE_WARM, HostPinBudget),
//       and lazy mmproj (default 1434 MiB) accounting state machine.
//   - K5 (k5_s8x8_guard.h / k5_s8x8_guard.c):
//       Xe2 Battlemage zero-repack s8 x s8 prefill 16r8x1c B-operand and
//       8r16x1c short8 A-operand tile codecs, exact int64/checked-or-saturating
//       int32 -> FP64 dot/DPAS/GEMM oracles, Local=512 (8x4 SGs) tile mapper
//       rejecting Local=256 (Trap #16), Trap #5 GRF=256 && WG>512 (0x78000013)
//       load-crash guard, transient L2 strip planner, and IKCVEC2 CRC-32C verifier.
//
// Honesty & provenance:
//   - Byte-accounting ratios, roofline floors, and unverified SKU entries
//     (bmg_g21 / B65 / B60 / B580 / B50) are model/blueprint assumptions only
//     (no fabricated silicon throughput receipts).
// Strict rules: pure managed C# 7.3, zero unsafe, zero #pragma, zero IsFinite APIs, pure ASCII.

using System;

namespace ArcaneDesktop
{
    // =========================================================================
    // K4 Enums & Structs (k4_moe_streaming.h)
    // =========================================================================

    internal enum K4Status
    {
        Ok = 0,
        ErrNullArg = 1,
        ErrInvalidArg = 2,
        ErrOverflow = 3,
        ErrUnderflow = 4,
        ErrNonFinite = 5,
        ErrInsufficientVram = 6,
        ErrInsufficientRam = 7,
        ErrAlreadyAttached = 8,
        ErrNotAttached = 9,
        ErrInvalidState = 10
    }

    internal enum K4AccumMode
    {
        Fp64Seq = 0,
        Fp64Neumaier = 1
    }

    internal enum K4LinkClass
    {
        Unknown = 0,
        NarrowCapped = 1,
        Slow = 2,
        Fast = 3
    }

    [Flags]
    internal enum K4ReasonFlags : uint
    {
        None = 0u,
        DefaultGpuCopy = 1u << 0,
        UserOverride = 1u << 1,
        LinkUnknown = 1u << 2,
        SlowLinkSpecGate = 1u << 3,
        MeasuredLinkCap = 1u << 4,
        PlatformCapOverride = 1u << 5,
        MassiveHostMoe = 1u << 6,
        SmallExpertSkip = 1u << 7,
        FastGpuSkip = 1u << 8,
        WarnTrap11FastLink = 1u << 9,
        DenseModel = 1u << 10,
        XbufEnabled = 1u << 11,
        PleWarmEnabled = 1u << 12
    }

    internal enum K4MmprojLifecycle
    {
        Disabled = 0,
        Detached = 1,
        Attached = 2
    }

    internal enum K4RequestModality
    {
        TextOnly = 0,
        Image = 1,
        Audio = 2,
        Omni = 3
    }

    internal struct K4CombineOpts
    {
        internal K4AccumMode AccumMode { get; set; }
        internal int RequireNonnegWeights { get; set; }
        internal int CheckWeightSum { get; set; }
        internal double WeightSumTol { get; set; }
    }

    internal struct K4CombineStats
    {
        internal double RouterWeightSum;
        internal double MaxAbsOutput;
        internal uint ZeroWeightSkipped;
    }

    internal struct K4PcieAccountingInput
    {
        internal uint TopK { get; set; }
        internal uint NSharedCpuExperts { get; set; }
        internal uint HiddenDim { get; set; }
        internal uint ActElemBytes { get; set; }
        internal uint ExpertIdBytes { get; set; }
        internal uint RouterWeightBytes { get; set; }
        internal uint NaiveInputCopies { get; set; }
        internal int GpuAppliesWeights { get; set; }
        internal ulong ExpertWeightBytes { get; set; }
        internal uint MissExpertsPerLayer { get; set; }
        internal ulong NTokens { get; set; }
        internal ulong NLayers { get; set; }
    }

    internal struct K4PcieAccountingResult
    {
        internal uint ProvenanceTag;
        internal ulong Pr2901D2hBytesPerTl;
        internal ulong Pr2901H2dBytesPerTl;
        internal ulong Pr2901TotalBytesPerTl;
        internal ulong GpuCombD2hBytesPerTl;
        internal ulong GpuCombH2dBytesPerTl;
        internal ulong GpuCombTotalBytesPerTl;
        internal ulong GpuStreamH2dBytesPerTl;
        internal ulong Pr2901TotalBytes;
        internal ulong GpuCombTotalBytes;
        internal ulong GpuStreamTotalBytes;
        internal ulong H2dReductionPermille;
        internal ulong TotalReductionPermille;
        internal ulong StreamVsPr2901Permille;
    }

    internal struct K4CtxAutoConfig
    {
        internal ulong TotalVramMib { get; set; }
        internal ulong FreeVramMib { get; set; }
        internal int UseWin11Dxgi { get; set; }
        internal ulong DxgiBudgetMib { get; set; }
        internal ulong DxgiCurrentUsageMib { get; set; }
        internal ulong ReserveOverrideMib { get; set; }
        internal ulong DenseWeightsMib { get; set; }
        internal ulong ScratchMib { get; set; }
        internal ulong LmheadMib { get; set; }
        internal ulong MtpOptMib { get; set; }
        internal ulong KvMinMib { get; set; }
        internal ulong AllExpertsMib { get; set; }
        internal uint ExpertFloorPermille { get; set; }
        internal uint ExpertAfterDensePermille { get; set; }
        internal int StrictExpertFloor { get; set; }
        internal ulong BytesPerKvTok { get; set; }
        internal ulong CtxAlign { get; set; }
        internal ulong MinCtxTokens { get; set; }
        internal ulong MaxCtxTokens { get; set; }
        internal ulong MmprojMib { get; set; }
        internal int MmprojActive { get; set; }
    }

    internal struct K4CtxAutoPlan
    {
        internal ulong CardReserveMib;
        internal ulong UsableVramMib;
        internal ulong FixedMib;
        internal ulong AfterDenseMib;
        internal ulong ReservedMoeMib;
        internal ulong KvBudgetMib;
        internal ulong UnallocatedMib;
        internal ulong LazyMmprojSavedMib;
        internal ulong CtxTokens;
        internal uint ExpertResidencyPermille;
        internal int ExpertFloorClamped;
        internal int AllExpertsFit;
    }

    internal struct K4LinkPolicyInput
    {
        internal int LinkBwKnown { get; set; }
        internal ulong H2dBwMbps { get; set; }
        internal ulong D2hBwMbps { get; set; }
        internal uint PcieGen { get; set; }
        internal uint PcieLanes { get; set; }
        internal ulong ExpertBytes { get; set; }
        internal ulong TotalMoeBytes { get; set; }
        internal ulong UsableVramMib { get; set; }
        internal ulong GpuDecodeBwMbps { get; set; }
        internal int ExpertsResidentInRam { get; set; }
        internal ulong FreeRamMib { get; set; }
        internal ulong HostTierMib { get; set; }
        internal ulong PleTableBytes { get; set; }
        internal ulong PcieBwThresholdMbps { get; set; }
        internal ulong NarrowBwMbps { get; set; }
        internal ulong MinExpertBytesForXcpu { get; set; }
        internal ulong MaxGpuBwForXcpuMbps { get; set; }
        internal uint MassiveMoeRatioPermille { get; set; }
        internal int UserXcpuOverride { get; set; }
    }

    internal struct K4LinkPolicyDecision
    {
        internal K4LinkClass LinkClass;
        internal ulong EffectiveBwMbps;
        internal int XcpuMode;
        internal int UsePr2901CpuCombine;
        internal int KeepWcRingOffNarrowLink;
        internal int XbufEnabled;
        internal int PleWarmEnabled;
        internal uint MoeToVramPermille;
        internal K4ReasonFlags ReasonFlags;
    }

    internal struct K4LazyMmproj
    {
        internal ulong MmprojMib;
        internal K4MmprojLifecycle State;
        internal ulong ActiveMultimodalInflight;
        internal ulong AttachCount;
        internal ulong DetachCount;
        internal ulong TextRequestsServed;
        internal ulong MultimodalRequestsServed;
        internal ulong IdleTicksSinceLastMm;
        internal ulong IdleDetachAfterTicks;
    }

    // =========================================================================
    // K5 Enums & Structs (k5_s8x8_guard.h)
    // =========================================================================

    internal enum K5Status
    {
        Ok = 0,
        ErrNullPtr = -1,
        ErrInvalidArg = -2,
        ErrBadTarget = -3,
        ErrBadShape = -4,
        ErrBadStride = -5,
        ErrBadAlign = -6,
        ErrOverflow = -7,
        ErrInt32Overflow = -8,
        ErrNonFinite = -9,
        ErrBufferTooSmall = -10,
        ErrBadGrfSize = -11,
        ErrBadSimdSize = -12,
        ErrBadWgSize = -13,
        ErrXe2Grf256Wg512Crash = -14,
        ErrXe2Grf128Wg1024 = -15,
        ErrBadNumSg = -16,
        ErrLocal256Rejected = -17,
        ErrBadSgLayout = -18,
        ErrSlmForbidden = -19,
        ErrSpillNonZero = -20,
        ErrExtraVramForbidden = -21,
        ErrBadDpasAOperand = -22,
        ErrW4a4Forbidden = -23,
        ErrFp64SpvForbidden = -24,
        ErrL2StripTooLarge = -25,
        ErrOobTile = -26,
        ErrVecBadMagic = -27,
        ErrVecBadCrc = -28,
        ErrVecBadFormat = -29,
        ErrVecMismatch = -30
    }

    internal enum K5TargetSku : uint
    {
        Unknown = 0u,
        BmgG31B70 = 1u,
        BmgG31B65 = 2u,
        BmgG21B60 = 3u,
        BmgG21B580 = 4u,
        BmgG21B50 = 5u
    }

    internal enum K5AlignMode : uint
    {
        Any = 0u,
        Hw2dBlock = 1u,
        HwFullTile = 2u
    }

    internal enum K5AccMode : uint
    {
        FailClosedI32 = 0u,
        SaturateI32 = 1u
    }

    internal enum K5VecOp : uint
    {
        Pack16r8x1c = 1u,
        DotS8S8I32 = 2u,
        GemmS8S8F64 = 3u,
        TileMap = 4u,
        GuardCheck = 5u
    }

    internal struct K5TargetInfo
    {
        internal uint Sku;
        internal uint DieIsG31;
        internal uint XeCoreCount;
        internal uint XmxCount;
        internal uint L2Bytes;
        internal uint L2StripCapBytes;
        internal ulong VramBytes;
        internal uint PinBwGbps;
        internal uint IsSiliconVerified;
    }

    internal struct K5KernelDesc
    {
        internal uint Target;
        internal uint GrfSize;
        internal uint SimdSize;
        internal uint WgSize;
        internal uint NumSg;
        internal uint SgMCount;
        internal uint SgNCount;
        internal uint SlmBytes;
        internal uint SpillBytes;
        internal uint PrivateBytes;
        internal uint ScratchBytes;
        internal ulong ExtraWeightVramBytes;
        internal uint UsesShortAOperand;
        internal uint UsesW4a4;
        internal uint UsesFp64Spv;
    }

    internal struct K5GuardReport
    {
        internal int Status;
        internal uint ZeHazardCode;
        internal uint ThreadsPerXc;
        internal uint WaveSlots;
        internal uint AccGrfsPerSg;
        internal uint HeadroomGrfsPerSg;
        internal uint KFoldSuggested;
    }

    internal struct K5TileMapReq
    {
        internal uint Target;
        internal uint M;
        internal uint N;
        internal uint K;
        internal uint GroupSizeM;
        internal uint SgMCount;
        internal uint SgNCount;
        internal uint WgSize;
        internal uint SimdSize;
        internal uint GrfSize;
        internal uint Pid;
        internal uint SgId;
        internal ulong LdaBytes;
        internal ulong LdbBytes;
        internal ulong LdcElems;
        internal ulong BaseAAddr;
        internal ulong BaseBAddr;
        internal ulong BaseCAddr;
        internal uint AlignMode;
    }

    internal struct K5TileMapOut
    {
        internal uint NumMTiles;
        internal uint NumNTiles;
        internal uint TotalWgs;
        internal uint TileM;
        internal uint TileN;
        internal uint SgM;
        internal uint SgN;
        internal uint M0;
        internal uint N0;
        internal uint ValidM;
        internal uint ValidN;
        internal uint IsTailM;
        internal uint IsTailN;
        internal uint WaveSlots;
        internal uint KFoldSuggested;
        internal uint AccGrfsPerSg;
        internal uint HeadroomGrfsPerSg;
    }

    internal sealed class K5VnniB16r8x1c
    {
        internal const int WordCount = K4K5MoeAndPrefillGuardService.K5Block16r8x1cWords;
        internal uint[] Words { get; } = new uint[WordCount];
    }

    internal sealed class K5VnniA8r16x1c
    {
        internal const int WordCount = K4K5MoeAndPrefillGuardService.K5Block8r16x1cWords;
        internal ushort[] Words { get; } = new ushort[WordCount];
    }

    internal struct K5L2StripPlan
    {
        internal uint NStrip;
        internal uint K;
        internal ulong WeightsI8Bytes;
        internal ulong ScalesF32Bytes;
        internal ulong TotalStripBytes;
        internal ulong PermanentExtraVramBytes;
        internal uint FitsL2Cap;
    }

    internal struct K5GemmStats
    {
        internal ulong SaturatedCells;
        internal long MinAccI64;
        internal long MaxAccI64;
        internal long MaxAbsAccI64;
    }

    internal struct K5VecPackHdr
    {
        internal uint Version;
        internal uint EndianTag;
        internal uint PackId;
        internal uint NumCases;
        internal uint Flags;
        internal uint HeaderCrc32c;
        internal ulong PayloadBytes;
        internal ulong TocOffset;
    }

    internal struct K5VecCaseEntry
    {
        internal uint CaseId;
        internal uint Op;
        internal int ExpectedStatus;
        internal uint ShapeFlags;
        internal ulong DescOffset;
        internal ulong InputOffset;
        internal ulong InputBytes;
        internal ulong GoldenOffset;
        internal ulong GoldenBytes;
        internal uint GoldenCrc32c;
    }

    internal struct K5VecReport
    {
        internal uint CasesTotal;
        internal uint CasesPassed;
        internal uint PositiveCases;
        internal uint NegativeCases;
        internal uint FirstFailedCaseId;
        internal int FirstErrorStatus;
    }

    internal sealed class K4K5MoeAndPrefillGuardService
    {
        // =====================================================================
        // K4 Constants
        // =====================================================================
        internal const uint K4AbiVersion = 1u;
        internal const ulong K4BytesPerKib = 1024UL;
        internal const ulong K4BytesPerMib = 1048576UL;
        internal const ulong K4MibPerGib = 1024UL;
        internal const ulong K4BytesPerMb = 1000000UL;
        internal const ulong K4MbpsPerGbps = 1000UL;
        internal const ulong K4PermilleOne = 1000UL;
        internal const uint K4ProvenanceModelAssumption = 1u;

        internal const ulong K4SmallVramCapMib = 16384UL;
        internal const ulong K4ReserveSmallVramMib = 640UL;
        internal const ulong K4ReserveLargeVramMib = 1536UL;
        internal const ulong K4DefaultCtxAlign = 256UL;
        internal const uint K4DefaultExpertAfterDensePermille = 650u;
        internal const ulong K4DefaultMmprojMib = 1434UL;
        internal const ulong K4DefaultMmprojBytes = K4DefaultMmprojMib * K4BytesPerMib;

        internal const int K4XcpuDefault = 0;
        internal const ulong K4DefaultPcieBwThresholdMbps = 10000UL;
        internal const ulong K4DefaultNarrowBwMbps = 2500UL;
        internal const ulong K4DefaultXcpuMinExpertBytes = 1572864UL;
        internal const ulong K4DefaultXcpuMaxGpuDecodeBwMbps = 480000UL;
        internal const uint K4DefaultMassiveMoeRatioPermille = 4000u;

        internal const ulong K4RefB70NeoH2dMbps = 56970UL;
        internal const ulong K4RefB70NeoD2hMbps = 39410UL;
        internal const ulong K4RefRx9060XtCapH2dMbps = 1730UL;
        internal const ulong K4RefRx9060XtCapD2hMbps = 1600UL;

        internal const ulong K4XbufMinFreeRamMib = 16384UL;
        internal const ulong K4XbufTierHeadroomMib = 8192UL;
        internal const ulong K4PleWarmHeadroomMib = 4096UL;
        internal const ulong K4SmallRamCapMib = 16384UL;
        internal const ulong K4HostPinReserveFloorMib = 12288UL;
        internal const uint K4HostPinReservePermille = 220u;
        internal const ulong K4HostPinCap16GMib = 4096UL;

        // =====================================================================
        // K5 Constants
        // =====================================================================
        internal const uint K5ApiVersionMajor = 1u;
        internal const uint K5ApiVersionMinor = 0u;

        internal const uint K5Xe2SimdWidth = 16u;
        internal const uint K5Xe2GrfBytes = 64u;
        internal const uint K5Xe2Grf128 = 128u;
        internal const uint K5Xe2Grf256 = 256u;
        internal const uint K5Xe2Grf128MaxWg = 1024u;
        internal const uint K5Xe2Grf256MaxWg = 512u;
        internal const uint K5Xe2Grf128ThreadsPerXc = 64u;
        internal const uint K5Xe2Grf256ThreadsPerXc = 32u;
        internal const uint K5ZeErrLoad0x78000013 = 0x78000013u;

        internal const uint K5L512SgM = 8u;
        internal const uint K5L512SgN = 4u;
        internal const uint K5L512NumSg = 32u;
        internal const uint K5L512WgSize = 512u;
        internal const uint K5L512SgTileM = 32u;
        internal const uint K5L512SgTileN = 32u;
        internal const uint K5L512WgTileM = 256u;
        internal const uint K5L512WgTileN = 128u;
        internal const uint K5L512DpasTilesM = 4u;
        internal const uint K5L512DpasTilesN = 2u;
        internal const uint K5L512AccGrfs256 = 64u;
        internal const uint K5DefaultGroupSizeM = 8u;
        internal const uint K5MaxGroupSizeM = 64u;

        internal const uint K5L256SgM = 4u;
        internal const uint K5L256SgN = 4u;
        internal const uint K5L256NumSg = 16u;
        internal const uint K5L256WgSize = 256u;
        internal const uint K5L256EquivAccGrfs256 = 128u;

        internal const uint K5DpasM = 8u;
        internal const uint K5DpasN = 16u;
        internal const uint K5DpasKI8 = 32u;

        internal const int K5Block16r8x1cRows = 16;
        internal const int K5Block16r8x1cColsU32 = 8;
        internal const int K5Block16r8x1cKBytes = 32;
        internal const int K5Block16r8x1cWords = 128;
        internal const int K5Block16r8x1cBytes = 512;

        internal const int K5Block8r16x1cRows = 8;
        internal const int K5Block8r16x1cColsU16 = 16;
        internal const int K5Block8r16x1cKBytes = 32;
        internal const int K5Block8r16x1cWords = 128;
        internal const int K5Block8r16x1cBytes = 256;

        internal const uint K5Lsc2dBaseAlign = 64u;
        internal const uint K5Lsc2dPitchAlign = 64u;
        internal const uint K5Lsc2dMinPitch = 64u;
        internal const uint K5Lsc2dKGranI8 = 4u;
        internal const uint K5ScaleAlign = 4u;
        internal const uint K5ScaleF64Align = 8u;

        internal const uint K5BmgG31L2Bytes = 24u * 1024u * 1024u;
        internal const uint K5BmgG31L2StripCapBytes = 8u * 1024u * 1024u;
        internal const uint K5BmgG21L2Bytes = 18u * 1024u * 1024u;
        internal const uint K5BmgG21L2StripCapBytes = 6u * 1024u * 1024u;

        internal const int K5I8MinVal = -128;
        internal const int K5I8MaxVal = 127;
        internal const int K5I8MaxProdAbs = 16384;

        internal const int K5VecMagicBytes = 8;
        internal const uint K5VecVersion = 2u;
        internal const uint K5VecEndianTag = 0x01020304u;
        internal const uint K5VecPackS8x8Prefill = 105u;
        internal const uint K5VecHdrBytes = 64u;
        internal const uint K5VecCaseBytes = 64u;
        internal const uint K5VecAlignBytes = 64u;

        internal const uint K5VecFlagHasSparseInt = 1u << 0;
        internal const uint K5VecFlagHasNegControl = 1u << 1;

        internal const uint K5CaseFlagOddShape = 1u << 0;
        internal const uint K5CaseFlagOverflowOrInf = 1u << 1;
        internal const uint K5CaseFlagSparseExact = 1u << 2;
        internal const uint K5CaseFlagUnaligned = 1u << 3;
        internal const uint K5CaseFlagNegControl = 1u << 4;
        internal const uint K5CaseFlagSaturateI32 = 1u << 5;

        static readonly byte[] K5VecMagic = { (byte)'I', (byte)'K', (byte)'C', (byte)'V', (byte)'E', (byte)'C', (byte)'2', 0 };

        // =====================================================================
        // Shared IEEE-754 / Overflow-Safe Helpers (no IsFinite APIs)
        // =====================================================================

        internal static bool IsFiniteF64(double x)
        {
            ulong u = unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
            return (u & 0x7FF0000000000000UL) != 0x7FF0000000000000UL;
        }

        internal static bool IsFiniteF32(float x)
        {
            uint u = BitConverter.ToUInt32(BitConverter.GetBytes(x), 0);
            return (u & 0x7F800000u) != 0x7F800000u;
        }

        static double AbsF64(double x)
        {
            ulong u = unchecked((ulong)BitConverter.DoubleToInt64Bits(x)) & 0x7FFFFFFFFFFFFFFFUL;
            return BitConverter.Int64BitsToDouble(unchecked((long)u));
        }

        static bool IsBoolFlag(int v)
        {
            return v == 0 || v == 1;
        }

        static K4Status K4AddU64(ulong a, ulong b, out ulong r)
        {
            if (a > ulong.MaxValue - b) {
                r = 0UL;
                return K4Status.ErrOverflow;
            }
            r = a + b;
            return K4Status.Ok;
        }

        static K4Status K4SubU64(ulong a, ulong b, out ulong r)
        {
            if (b > a) {
                r = 0UL;
                return K4Status.ErrUnderflow;
            }
            r = a - b;
            return K4Status.Ok;
        }

        static K4Status K4MulU64(ulong a, ulong b, out ulong r)
        {
            if (a != 0UL && b > ulong.MaxValue / a) {
                r = 0UL;
                return K4Status.ErrOverflow;
            }
            r = a * b;
            return K4Status.Ok;
        }

        static K4Status K4DivCeilU64(ulong num, ulong den, out ulong r)
        {
            if (den == 0UL) {
                r = 0UL;
                return K4Status.ErrInvalidArg;
            }
            ulong q = num / den;
            if ((num % den) != 0UL) {
                if (q == ulong.MaxValue) {
                    r = 0UL;
                    return K4Status.ErrOverflow;
                }
                q += 1UL;
            }
            r = q;
            return K4Status.Ok;
        }

        static K4Status K4QrAdd(ulong aq, ulong ar, ulong bq, ulong br, ulong den, out ulong oq, out ulong orOut)
        {
            ulong carry = 0UL;
            ulong sumR;
            if (ar >= den - br) {
                carry = 1UL;
                sumR = ar - (den - br);
            } else {
                sumR = ar + br;
            }
            if (aq > ulong.MaxValue - bq) {
                oq = 0UL;
                orOut = 0UL;
                return K4Status.ErrOverflow;
            }
            ulong sumQ = aq + bq;
            if (sumQ > ulong.MaxValue - carry) {
                oq = 0UL;
                orOut = 0UL;
                return K4Status.ErrOverflow;
            }
            oq = sumQ + carry;
            orOut = sumR;
            return K4Status.Ok;
        }

        static K4Status K4MulDivU64(ulong num, ulong factor, ulong den, bool roundUp, out ulong r)
        {
            r = 0UL;
            if (den == 0UL) return K4Status.ErrInvalidArg;
            if (num == 0UL || factor == 0UL) return K4Status.Ok;

            ulong accQ = 0UL;
            ulong accR = 0UL;
            ulong powQ = num / den;
            ulong powR = num % den;
            ulong m = factor;

            while (m > 0UL) {
                if ((m & 1UL) != 0UL) {
                    K4Status st = K4QrAdd(accQ, accR, powQ, powR, den, out accQ, out accR);
                    if (st != K4Status.Ok) return st;
                }
                m >>= 1;
                if (m > 0UL) {
                    K4Status st = K4QrAdd(powQ, powR, powQ, powR, den, out powQ, out powR);
                    if (st != K4Status.Ok) return st;
                }
            }

            if (roundUp && accR != 0UL) {
                if (accQ == ulong.MaxValue) return K4Status.ErrOverflow;
                accQ += 1UL;
            }
            r = accQ;
            return K4Status.Ok;
        }

        static K4Status K4MulPermilleFloorU64(ulong val, ulong permille, out ulong r)
        {
            return K4MulDivU64(val, permille, K4PermilleOne, false, out r);
        }

        static K4Status K4MulPermilleCeilU64(ulong val, ulong permille, out ulong r)
        {
            return K4MulDivU64(val, permille, K4PermilleOne, true, out r);
        }

        static ulong AlignDownU64(ulong val, ulong align)
        {
            return (val / align) * align;
        }

        // =====================================================================
        // K4 Status String & Subsystem 1: PR 2901 MoE Combine + PCIe Accounting
        // =====================================================================

        internal static string K4StatusStr(K4Status status)
        {
            switch (status) {
                case K4Status.Ok: return "K4_OK";
                case K4Status.ErrNullArg: return "K4_ERR_NULL_ARG";
                case K4Status.ErrInvalidArg: return "K4_ERR_INVALID_ARG";
                case K4Status.ErrOverflow: return "K4_ERR_OVERFLOW";
                case K4Status.ErrUnderflow: return "K4_ERR_UNDERFLOW";
                case K4Status.ErrNonFinite: return "K4_ERR_NON_FINITE";
                case K4Status.ErrInsufficientVram: return "K4_ERR_INSUFFICIENT_VRAM";
                case K4Status.ErrInsufficientRam: return "K4_ERR_INSUFFICIENT_RAM";
                case K4Status.ErrAlreadyAttached: return "K4_ERR_ALREADY_ATTACHED";
                case K4Status.ErrNotAttached: return "K4_ERR_NOT_ATTACHED";
                case K4Status.ErrInvalidState: return "K4_ERR_INVALID_STATE";
                default: return "K4_ERR_UNKNOWN";
            }
        }

        static K4Status K4AccumStep(K4AccumMode mode, ref double sum, ref double comp, double term)
        {
            if (!IsFiniteF64(term)) return K4Status.ErrNonFinite;
            double t = sum + term;
            if (!IsFiniteF64(t)) return K4Status.ErrNonFinite;
            if (mode == K4AccumMode.Fp64Neumaier) {
                double delta = AbsF64(sum) >= AbsF64(term) ? (sum - t) + term : (term - t) + sum;
                comp += delta;
                if (!IsFiniteF64(comp)) return K4Status.ErrNonFinite;
            }
            sum = t;
            return K4Status.Ok;
        }

        static K4Status K4AccumFinalize(K4AccumMode mode, double sum, double comp, out double total)
        {
            total = mode == K4AccumMode.Fp64Neumaier ? sum + comp : sum;
            if (!IsFiniteF64(total)) return K4Status.ErrNonFinite;
            return K4Status.Ok;
        }

        static K4Status K4ValidateCombineOpts(K4CombineOpts? opts, out K4CombineOpts resolved)
        {
            resolved = default(K4CombineOpts);
            if (!opts.HasValue) {
                resolved.AccumMode = K4AccumMode.Fp64Neumaier;
                return K4Status.Ok;
            }
            K4CombineOpts o = opts.Value;
            if (o.AccumMode != K4AccumMode.Fp64Seq && o.AccumMode != K4AccumMode.Fp64Neumaier)
                return K4Status.ErrInvalidArg;
            if (!IsBoolFlag(o.RequireNonnegWeights) || !IsBoolFlag(o.CheckWeightSum))
                return K4Status.ErrInvalidArg;
            if (o.CheckWeightSum != 0 && (!IsFiniteF64(o.WeightSumTol) || o.WeightSumTol < 0.0))
                return K4Status.ErrInvalidArg;
            resolved = o;
            return K4Status.Ok;
        }

        internal static K4Status K4MoeCombineF64Oracle(
            double[] expertOutputs,
            double[] routerWeights,
            uint activeExperts,
            uint hiddenDim,
            double[] sharedOutput,
            double sharedWeight,
            K4CombineOpts? opts,
            double[] outSum,
            out K4CombineStats outStats)
        {
            outStats = default(K4CombineStats);
            if (expertOutputs == null || routerWeights == null || outSum == null)
                return K4Status.ErrNullArg;
            if (activeExperts == 0u || hiddenDim == 0u)
                return K4Status.ErrInvalidArg;

            ulong totalElems;
            if (K4MulU64(activeExperts, hiddenDim, out totalElems) != K4Status.Ok || totalElems > int.MaxValue)
                return K4Status.ErrOverflow;
            if ((ulong)expertOutputs.Length < totalElems ||
                routerWeights.Length < activeExperts ||
                outSum.Length < hiddenDim ||
                (sharedOutput != null && sharedOutput.Length < hiddenDim))
                return K4Status.ErrInvalidArg;

            K4CombineOpts cfg;
            K4Status st = K4ValidateCombineOpts(opts, out cfg);
            if (st != K4Status.Ok) return st;

            uint zeroSkipped = 0u;
            double wSum = 0.0;
            double wComp = 0.0;
            for (uint k = 0u; k < activeExperts; k++) {
                double w = routerWeights[k];
                if (!IsFiniteF64(w)) return K4Status.ErrNonFinite;
                if (cfg.RequireNonnegWeights != 0 && w < 0.0) return K4Status.ErrInvalidArg;
                if (w == 0.0) zeroSkipped++;
                st = K4AccumStep(cfg.AccumMode, ref wSum, ref wComp, w);
                if (st != K4Status.Ok) return st;
            }
            if (sharedOutput != null) {
                if (!IsFiniteF64(sharedWeight)) return K4Status.ErrNonFinite;
                if (cfg.RequireNonnegWeights != 0 && sharedWeight < 0.0) return K4Status.ErrInvalidArg;
                st = K4AccumStep(cfg.AccumMode, ref wSum, ref wComp, sharedWeight);
                if (st != K4Status.Ok) return st;
            }
            double wTotal;
            st = K4AccumFinalize(cfg.AccumMode, wSum, wComp, out wTotal);
            if (st != K4Status.Ok) return st;
            if (cfg.CheckWeightSum != 0) {
                double err = AbsF64(wTotal - 1.0);
                if (!IsFiniteF64(err) || err > cfg.WeightSumTol) return K4Status.ErrInvalidArg;
            }

            double maxAbs = 0.0;
            for (uint d = 0u; d < hiddenDim; d++) {
                double acc = 0.0;
                double comp = 0.0;
                for (uint k = 0u; k < activeExperts; k++) {
                    int idx = (int)((ulong)k * hiddenDim + d);
                    double x = expertOutputs[idx];
                    double w = routerWeights[k];
                    if (!IsFiniteF64(x)) return K4Status.ErrNonFinite;
                    if (w == 0.0) continue;
                    st = K4AccumStep(cfg.AccumMode, ref acc, ref comp, w * x);
                    if (st != K4Status.Ok) return st;
                }
                if (sharedOutput != null) {
                    double sx = sharedOutput[d];
                    if (!IsFiniteF64(sx)) return K4Status.ErrNonFinite;
                    if (sharedWeight != 0.0) {
                        st = K4AccumStep(cfg.AccumMode, ref acc, ref comp, sharedWeight * sx);
                        if (st != K4Status.Ok) return st;
                    }
                }
                double res;
                st = K4AccumFinalize(cfg.AccumMode, acc, comp, out res);
                if (st != K4Status.Ok) return st;
                outSum[d] = res;
                double absRes = AbsF64(res);
                if (absRes > maxAbs) maxAbs = absRes;
            }

            outStats.RouterWeightSum = wTotal;
            outStats.MaxAbsOutput = maxAbs;
            outStats.ZeroWeightSkipped = zeroSkipped;
            return K4Status.Ok;
        }

        internal static K4Status K4MoeCombineF32ToF64Oracle(
            float[] expertOutputs,
            float[] routerWeights,
            uint activeExperts,
            uint hiddenDim,
            float[] sharedOutput,
            float sharedWeight,
            K4CombineOpts? opts,
            double[] outSum,
            out K4CombineStats outStats)
        {
            outStats = default(K4CombineStats);
            if (expertOutputs == null || routerWeights == null || outSum == null)
                return K4Status.ErrNullArg;
            if (activeExperts == 0u || hiddenDim == 0u)
                return K4Status.ErrInvalidArg;

            ulong totalElems;
            if (K4MulU64(activeExperts, hiddenDim, out totalElems) != K4Status.Ok || totalElems > int.MaxValue)
                return K4Status.ErrOverflow;
            if ((ulong)expertOutputs.Length < totalElems ||
                routerWeights.Length < activeExperts ||
                outSum.Length < hiddenDim ||
                (sharedOutput != null && sharedOutput.Length < hiddenDim))
                return K4Status.ErrInvalidArg;

            K4CombineOpts cfg;
            K4Status st = K4ValidateCombineOpts(opts, out cfg);
            if (st != K4Status.Ok) return st;

            uint zeroSkipped = 0u;
            double wSum = 0.0;
            double wComp = 0.0;
            for (uint k = 0u; k < activeExperts; k++) {
                float wf = routerWeights[k];
                if (!IsFiniteF32(wf)) return K4Status.ErrNonFinite;
                double w = wf;
                if (cfg.RequireNonnegWeights != 0 && w < 0.0) return K4Status.ErrInvalidArg;
                if (w == 0.0) zeroSkipped++;
                st = K4AccumStep(cfg.AccumMode, ref wSum, ref wComp, w);
                if (st != K4Status.Ok) return st;
            }
            if (sharedOutput != null) {
                if (!IsFiniteF32(sharedWeight)) return K4Status.ErrNonFinite;
                double sw = sharedWeight;
                if (cfg.RequireNonnegWeights != 0 && sw < 0.0) return K4Status.ErrInvalidArg;
                st = K4AccumStep(cfg.AccumMode, ref wSum, ref wComp, sw);
                if (st != K4Status.Ok) return st;
            }
            double wTotal;
            st = K4AccumFinalize(cfg.AccumMode, wSum, wComp, out wTotal);
            if (st != K4Status.Ok) return st;
            if (cfg.CheckWeightSum != 0) {
                double err = AbsF64(wTotal - 1.0);
                if (!IsFiniteF64(err) || err > cfg.WeightSumTol) return K4Status.ErrInvalidArg;
            }

            double maxAbs = 0.0;
            for (uint d = 0u; d < hiddenDim; d++) {
                double acc = 0.0;
                double comp = 0.0;
                for (uint k = 0u; k < activeExperts; k++) {
                    int idx = (int)((ulong)k * hiddenDim + d);
                    float xf = expertOutputs[idx];
                    double w = routerWeights[k];
                    if (!IsFiniteF32(xf)) return K4Status.ErrNonFinite;
                    if (w == 0.0) continue;
                    st = K4AccumStep(cfg.AccumMode, ref acc, ref comp, w * (double)xf);
                    if (st != K4Status.Ok) return st;
                }
                if (sharedOutput != null) {
                    float sxf = sharedOutput[d];
                    double sw = sharedWeight;
                    if (!IsFiniteF32(sxf)) return K4Status.ErrNonFinite;
                    if (sw != 0.0) {
                        st = K4AccumStep(cfg.AccumMode, ref acc, ref comp, sw * (double)sxf);
                        if (st != K4Status.Ok) return st;
                    }
                }
                double res;
                st = K4AccumFinalize(cfg.AccumMode, acc, comp, out res);
                if (st != K4Status.Ok) return st;
                outSum[d] = res;
                double absRes = AbsF64(res);
                if (absRes > maxAbs) maxAbs = absRes;
            }

            outStats.RouterWeightSum = wTotal;
            outStats.MaxAbsOutput = maxAbs;
            outStats.ZeroWeightSkipped = zeroSkipped;
            return K4Status.Ok;
        }

        internal static K4Status K4MoeCompareF64(double[] refVec, double[] candVec, uint len, out double maxAbsErr, out double maxRelErr)
        {
            maxAbsErr = 0.0;
            maxRelErr = 0.0;
            if (refVec == null || candVec == null) return K4Status.ErrNullArg;
            if (len == 0u) return K4Status.ErrInvalidArg;
            if (refVec.Length < len || candVec.Length < len) return K4Status.ErrInvalidArg;

            double maxAbs = 0.0;
            double maxRel = 0.0;
            for (uint i = 0u; i < len; i++) {
                double r = refVec[i];
                double c = candVec[i];
                if (!IsFiniteF64(r) || !IsFiniteF64(c)) return K4Status.ErrNonFinite;
                double diff = AbsF64(c - r);
                if (!IsFiniteF64(diff)) return K4Status.ErrNonFinite;
                double denom = AbsF64(r);
                double rel = denom > 0.0 ? diff / denom : diff;
                if (!IsFiniteF64(rel)) return K4Status.ErrNonFinite;
                if (diff > maxAbs) maxAbs = diff;
                if (rel > maxRel) maxRel = rel;
            }
            maxAbsErr = maxAbs;
            maxRelErr = maxRel;
            return K4Status.Ok;
        }

        internal static K4Status K4PcieCalcMoeBytes(K4PcieAccountingInput input, out K4PcieAccountingResult result)
        {
            result = default(K4PcieAccountingResult);
            result.ProvenanceTag = K4ProvenanceModelAssumption;

            if (input.TopK == 0u ||
                input.HiddenDim == 0u ||
                input.ActElemBytes == 0u ||
                input.NTokens == 0UL ||
                input.NLayers == 0UL ||
                input.NaiveInputCopies == 0u ||
                input.NaiveInputCopies > input.TopK ||
                input.MissExpertsPerLayer > input.TopK ||
                !IsBoolFlag(input.GpuAppliesWeights))
                return K4Status.ErrInvalidArg;

            ulong vecBytes, routeElemBytes, routeMetaBytes, weightMetaBytes = 0UL;
            ulong totalActiveOut, prD2h, prH2d, prTot;
            ulong gcD2hVecs, gcD2h, gcH2dVecs, gcH2d, gcTot;
            ulong gsH2d, tlCount, prAll, gcAll, gsAll;
            ulong h2dRatio, totRatio, streamRatio = 0UL;
            K4Status st;

            if ((st = K4MulU64(input.HiddenDim, input.ActElemBytes, out vecBytes)) != K4Status.Ok) return st;
            if ((st = K4AddU64(input.ExpertIdBytes, input.RouterWeightBytes, out routeElemBytes)) != K4Status.Ok) return st;
            if ((st = K4MulU64(input.TopK, routeElemBytes, out routeMetaBytes)) != K4Status.Ok) return st;
            if (input.GpuAppliesWeights != 0) {
                if ((st = K4MulU64(input.TopK, input.RouterWeightBytes, out weightMetaBytes)) != K4Status.Ok) return st;
            }
            if ((st = K4AddU64(input.TopK, input.NSharedCpuExperts, out totalActiveOut)) != K4Status.Ok) return st;

            prH2d = vecBytes;
            if ((st = K4AddU64(vecBytes, routeMetaBytes, out prD2h)) != K4Status.Ok) return st;
            if ((st = K4AddU64(prD2h, prH2d, out prTot)) != K4Status.Ok) return st;

            if ((st = K4MulU64(input.NaiveInputCopies, vecBytes, out gcD2hVecs)) != K4Status.Ok) return st;
            if ((st = K4AddU64(gcD2hVecs, routeMetaBytes, out gcD2h)) != K4Status.Ok) return st;
            if ((st = K4MulU64(totalActiveOut, vecBytes, out gcH2dVecs)) != K4Status.Ok) return st;
            if ((st = K4AddU64(gcH2dVecs, weightMetaBytes, out gcH2d)) != K4Status.Ok) return st;
            if ((st = K4AddU64(gcD2h, gcH2d, out gcTot)) != K4Status.Ok) return st;

            if ((st = K4MulU64(input.MissExpertsPerLayer, input.ExpertWeightBytes, out gsH2d)) != K4Status.Ok) return st;
            if ((st = K4MulU64(input.NTokens, input.NLayers, out tlCount)) != K4Status.Ok) return st;
            if ((st = K4MulU64(prTot, tlCount, out prAll)) != K4Status.Ok) return st;
            if ((st = K4MulU64(gcTot, tlCount, out gcAll)) != K4Status.Ok) return st;
            if ((st = K4MulU64(gsH2d, tlCount, out gsAll)) != K4Status.Ok) return st;

            if ((st = K4MulDivU64(gcH2d, K4PermilleOne, prH2d, false, out h2dRatio)) != K4Status.Ok) return st;
            if ((st = K4MulDivU64(gcTot, K4PermilleOne, prTot, false, out totRatio)) != K4Status.Ok) return st;
            if (gsH2d > 0UL) {
                if ((st = K4MulDivU64(gsH2d, K4PermilleOne, prTot, false, out streamRatio)) != K4Status.Ok) return st;
            }

            result.ProvenanceTag = K4ProvenanceModelAssumption;
            result.Pr2901D2hBytesPerTl = prD2h;
            result.Pr2901H2dBytesPerTl = prH2d;
            result.Pr2901TotalBytesPerTl = prTot;
            result.GpuCombD2hBytesPerTl = gcD2h;
            result.GpuCombH2dBytesPerTl = gcH2d;
            result.GpuCombTotalBytesPerTl = gcTot;
            result.GpuStreamH2dBytesPerTl = gsH2d;
            result.Pr2901TotalBytes = prAll;
            result.GpuCombTotalBytes = gcAll;
            result.GpuStreamTotalBytes = gsAll;
            result.H2dReductionPermille = h2dRatio;
            result.TotalReductionPermille = totRatio;
            result.StreamVsPr2901Permille = streamRatio;
            return K4Status.Ok;
        }

        internal static K4Status K4PcieRooflineNs(ulong bytes, ulong bwMbps, out ulong outNs)
        {
            outNs = 0UL;
            if (bwMbps == 0UL) return K4Status.ErrInvalidArg;
            return K4MulDivU64(bytes, 1000UL, bwMbps, true, out outNs);
        }

        // =====================================================================
        // K4 Subsystem 2: --ctx auto MoE-Residency Floor Calculator
        // =====================================================================

        internal static ulong K4CardReserveMib(ulong totalVramMib)
        {
            return totalVramMib <= K4SmallVramCapMib ? K4ReserveSmallVramMib : K4ReserveLargeVramMib;
        }

        internal static K4Status K4ComputeCtxAutoPlan(K4CtxAutoConfig cfg, out K4CtxAutoPlan plan)
        {
            plan = default(K4CtxAutoPlan);
            if (cfg.TotalVramMib == 0UL ||
                cfg.BytesPerKvTok == 0UL ||
                cfg.ExpertFloorPermille > (uint)K4PermilleOne ||
                cfg.ExpertAfterDensePermille > (uint)K4PermilleOne ||
                !IsBoolFlag(cfg.UseWin11Dxgi) ||
                !IsBoolFlag(cfg.StrictExpertFloor) ||
                !IsBoolFlag(cfg.MmprojActive))
                return K4Status.ErrInvalidArg;

            ulong check;
            K4Status st;
            if ((st = K4MulU64(cfg.TotalVramMib, K4BytesPerMib, out check)) != K4Status.Ok) return st;
            if ((st = K4MulU64(cfg.MmprojMib, K4BytesPerMib, out check)) != K4Status.Ok) return st;
            if (cfg.FreeVramMib > cfg.TotalVramMib) return K4Status.ErrInvalidArg;

            ulong effectiveFreeMib = cfg.FreeVramMib;
            if (cfg.UseWin11Dxgi != 0) {
                ulong dxgiRem;
                if ((st = K4SubU64(cfg.DxgiBudgetMib, cfg.DxgiCurrentUsageMib, out dxgiRem)) != K4Status.Ok) return st;
                effectiveFreeMib = Math.Min(dxgiRem, cfg.FreeVramMib);
            }

            ulong reserveMib = cfg.ReserveOverrideMib > 0UL ? cfg.ReserveOverrideMib : K4CardReserveMib(cfg.TotalVramMib);
            if (reserveMib > cfg.TotalVramMib) return K4Status.ErrInvalidArg;

            ulong mmprojActiveMib = cfg.MmprojActive != 0 ? cfg.MmprojMib : 0UL;
            ulong mmprojSavedMib = cfg.MmprojActive != 0 ? 0UL : cfg.MmprojMib;

            ulong tmp;
            if ((st = K4AddU64(reserveMib, mmprojActiveMib, out tmp)) != K4Status.Ok) return st;
            if (effectiveFreeMib < tmp) return K4Status.ErrInsufficientVram;
            ulong usableMib = effectiveFreeMib - tmp;

            ulong fixedMib;
            if ((st = K4AddU64(cfg.DenseWeightsMib, cfg.ScratchMib, out fixedMib)) != K4Status.Ok) return st;
            if ((st = K4AddU64(fixedMib, cfg.LmheadMib, out fixedMib)) != K4Status.Ok) return st;
            if ((st = K4AddU64(fixedMib, cfg.MtpOptMib, out fixedMib)) != K4Status.Ok) return st;

            ulong fixedPlusKvMin;
            if ((st = K4AddU64(fixedMib, cfg.KvMinMib, out fixedPlusKvMin)) != K4Status.Ok) return st;
            if (usableMib < fixedPlusKvMin) return K4Status.ErrInsufficientVram;
            ulong afterDenseMib = usableMib - fixedPlusKvMin;

            uint afterDensePermille = cfg.ExpertAfterDensePermille > 0u
                ? cfg.ExpertAfterDensePermille
                : K4DefaultExpertAfterDensePermille;

            ulong reservedMoeMib = 0UL;
            int clamped = 0;
            if (cfg.AllExpertsMib > 0UL) {
                ulong floorFracMib;
                ulong shareMib;
                if ((st = K4MulPermilleCeilU64(cfg.AllExpertsMib, cfg.ExpertFloorPermille, out floorFracMib)) != K4Status.Ok) return st;
                floorFracMib = Math.Min(cfg.AllExpertsMib, floorFracMib);
                if ((st = K4MulPermilleFloorU64(afterDenseMib, afterDensePermille, out shareMib)) != K4Status.Ok) return st;
                ulong rawExpertFloor = Math.Min(cfg.AllExpertsMib, Math.Max(floorFracMib, shareMib));
                if (rawExpertFloor > afterDenseMib) {
                    if (cfg.StrictExpertFloor != 0) return K4Status.ErrInsufficientVram;
                    reservedMoeMib = afterDenseMib;
                    clamped = 1;
                } else {
                    reservedMoeMib = rawExpertFloor;
                }
            }

            ulong extraKvMib = afterDenseMib - reservedMoeMib;
            ulong kvBudgetMib;
            if ((st = K4AddU64(cfg.KvMinMib, extraKvMib, out kvBudgetMib)) != K4Status.Ok) return st;

            ulong ctxAlign = cfg.CtxAlign > 0UL ? cfg.CtxAlign : K4DefaultCtxAlign;
            ulong kvBudgetBytes;
            if ((st = K4MulU64(kvBudgetMib, K4BytesPerMib, out kvBudgetBytes)) != K4Status.Ok) return st;
            ulong ctxRaw = kvBudgetBytes / cfg.BytesPerKvTok;
            ulong unallocatedMib = 0UL;
            ulong ctxTokens;

            if (cfg.MaxCtxTokens > 0UL && ctxRaw > cfg.MaxCtxTokens) {
                ctxRaw = cfg.MaxCtxTokens;
                ctxTokens = AlignDownU64(ctxRaw, ctxAlign);
                ulong cappedBytes, cappedKvMib;
                if ((st = K4MulU64(ctxTokens, cfg.BytesPerKvTok, out cappedBytes)) != K4Status.Ok) return st;
                if ((st = K4DivCeilU64(cappedBytes, K4BytesPerMib, out cappedKvMib)) != K4Status.Ok) return st;
                if (cappedKvMib < kvBudgetMib) {
                    unallocatedMib = kvBudgetMib - cappedKvMib;
                    kvBudgetMib = cappedKvMib;
                }
            } else {
                ctxTokens = AlignDownU64(ctxRaw, ctxAlign);
            }

            if (ctxTokens == 0UL || (cfg.MinCtxTokens > 0UL && ctxTokens < cfg.MinCtxTokens))
                return K4Status.ErrInsufficientVram;

            ulong residencyPm = K4PermilleOne;
            if (cfg.AllExpertsMib > 0UL) {
                if ((st = K4MulDivU64(reservedMoeMib, K4PermilleOne, cfg.AllExpertsMib, false, out residencyPm)) != K4Status.Ok) return st;
            }

            plan.CardReserveMib = reserveMib;
            plan.UsableVramMib = usableMib;
            plan.FixedMib = fixedMib;
            plan.AfterDenseMib = afterDenseMib;
            plan.ReservedMoeMib = reservedMoeMib;
            plan.KvBudgetMib = kvBudgetMib;
            plan.UnallocatedMib = unallocatedMib;
            plan.LazyMmprojSavedMib = mmprojSavedMib;
            plan.CtxTokens = ctxTokens;
            plan.ExpertResidencyPermille = (uint)residencyPm;
            plan.ExpertFloorClamped = clamped;
            plan.AllExpertsFit = reservedMoeMib == cfg.AllExpertsMib ? 1 : 0;
            return K4Status.Ok;
        }

        // =====================================================================
        // K4 Subsystem 3: XCPU=0 PCIe-Link Decision Policy & HostPinBudget
        // =====================================================================

        internal static K4Status K4XcpuLinkPolicyEval(K4LinkPolicyInput input, out K4LinkPolicyDecision decision)
        {
            decision = default(K4LinkPolicyDecision);
            if (!IsBoolFlag(input.LinkBwKnown) ||
                !IsBoolFlag(input.ExpertsResidentInRam) ||
                input.UserXcpuOverride < -1 || input.UserXcpuOverride > 1)
                return K4Status.ErrInvalidArg;
            if (input.LinkBwKnown != 0 && (input.H2dBwMbps == 0UL || input.D2hBwMbps == 0UL))
                return K4Status.ErrInvalidArg;

            ulong bwThresh = input.PcieBwThresholdMbps > 0UL ? input.PcieBwThresholdMbps : K4DefaultPcieBwThresholdMbps;
            ulong narrowBw = input.NarrowBwMbps > 0UL ? input.NarrowBwMbps : K4DefaultNarrowBwMbps;
            if (narrowBw >= bwThresh) return K4Status.ErrInvalidArg;

            ulong minExpBytes = input.MinExpertBytesForXcpu > 0UL ? input.MinExpertBytesForXcpu : K4DefaultXcpuMinExpertBytes;
            ulong maxGpuBw = input.MaxGpuBwForXcpuMbps > 0UL ? input.MaxGpuBwForXcpuMbps : K4DefaultXcpuMaxGpuDecodeBwMbps;
            uint massiveRatioPm = input.MassiveMoeRatioPermille > 0u ? input.MassiveMoeRatioPermille : K4DefaultMassiveMoeRatioPermille;

            ulong effBw = 0UL;
            K4LinkClass lclass = K4LinkClass.Unknown;
            K4ReasonFlags flags = K4ReasonFlags.None;

            if (input.LinkBwKnown != 0) {
                effBw = Math.Min(input.H2dBwMbps, input.D2hBwMbps);
                if (effBw <= narrowBw) {
                    lclass = K4LinkClass.NarrowCapped;
                    flags |= K4ReasonFlags.MeasuredLinkCap;
                    decision.KeepWcRingOffNarrowLink = 1;
                    if (input.PcieGen >= 4u && input.PcieLanes >= 8u)
                        flags |= K4ReasonFlags.PlatformCapOverride;
                } else if (effBw < bwThresh) {
                    lclass = K4LinkClass.Slow;
                } else {
                    lclass = K4LinkClass.Fast;
                }
            } else {
                flags |= K4ReasonFlags.LinkUnknown;
            }

            ulong moeRatioPm = 0UL;
            bool isMassiveHostMoe = false;
            if (input.TotalMoeBytes > 0UL && input.UsableVramMib > 0UL) {
                ulong usableBytes;
                K4Status st = K4MulU64(input.UsableVramMib, K4BytesPerMib, out usableBytes);
                if (st != K4Status.Ok) return st;
                st = K4MulDivU64(input.TotalMoeBytes, K4PermilleOne, usableBytes, false, out moeRatioPm);
                if (st == K4Status.ErrOverflow) moeRatioPm = uint.MaxValue;
                else if (st != K4Status.Ok) return st;
                if (moeRatioPm >= massiveRatioPm && input.ExpertsResidentInRam != 0)
                    isMassiveHostMoe = true;
            }

            int xcpu;
            if (input.UserXcpuOverride == 0) {
                xcpu = 0;
                flags |= K4ReasonFlags.UserOverride;
            } else if (input.UserXcpuOverride == 1) {
                xcpu = 1;
                flags |= K4ReasonFlags.UserOverride;
                if (lclass == K4LinkClass.Fast)
                    flags |= K4ReasonFlags.WarnTrap11FastLink;
            } else if (input.ExpertBytes == 0UL && input.TotalMoeBytes == 0UL) {
                xcpu = 0;
                flags |= K4ReasonFlags.DenseModel;
            } else if (lclass == K4LinkClass.NarrowCapped) {
                xcpu = 1;
            } else if (isMassiveHostMoe && input.ExpertBytes >= minExpBytes) {
                xcpu = 1;
                flags |= K4ReasonFlags.MassiveHostMoe;
            } else if (lclass == K4LinkClass.Slow) {
                bool expOk = input.ExpertBytes >= minExpBytes;
                bool gpuOk = input.GpuDecodeBwMbps <= maxGpuBw;
                if (!expOk) flags |= K4ReasonFlags.SmallExpertSkip;
                if (!gpuOk) flags |= K4ReasonFlags.FastGpuSkip;
                if (expOk && gpuOk) {
                    xcpu = 1;
                    flags |= K4ReasonFlags.SlowLinkSpecGate;
                } else {
                    xcpu = 0;
                    flags |= K4ReasonFlags.DefaultGpuCopy;
                }
            } else {
                xcpu = 0;
                flags |= K4ReasonFlags.DefaultGpuCopy;
            }

            ulong xbufReqTier;
            if (K4AddU64(input.HostTierMib, K4XbufTierHeadroomMib, out xbufReqTier) == K4Status.Ok) {
                ulong xbufReqRam = Math.Max(K4XbufMinFreeRamMib, xbufReqTier);
                if (input.FreeRamMib >= xbufReqRam) {
                    decision.XbufEnabled = 1;
                    flags |= K4ReasonFlags.XbufEnabled;
                }
            }

            if (input.PleTableBytes > 0UL) {
                ulong tableMib, pleReqRam;
                if (K4DivCeilU64(input.PleTableBytes, K4BytesPerMib, out tableMib) == K4Status.Ok &&
                    K4AddU64(tableMib, K4PleWarmHeadroomMib, out pleReqRam) == K4Status.Ok &&
                    input.FreeRamMib >= pleReqRam) {
                    decision.PleWarmEnabled = 1;
                    flags |= K4ReasonFlags.PleWarmEnabled;
                }
            }

            decision.LinkClass = lclass;
            decision.EffectiveBwMbps = effBw;
            decision.XcpuMode = xcpu;
            decision.UsePr2901CpuCombine = (xcpu == 1 && input.ExpertsResidentInRam != 0) ? 1 : 0;
            decision.MoeToVramPermille = moeRatioPm > uint.MaxValue ? uint.MaxValue : (uint)moeRatioPm;
            decision.ReasonFlags = flags;
            return K4Status.Ok;
        }

        internal static K4Status K4ComputeHostPinBudgetMib(
            ulong ramTotalMib,
            ulong missingExpertMib,
            ulong wddmDesktopCapMib,
            out ulong reserveMib,
            out ulong budgetMib)
        {
            reserveMib = 0UL;
            budgetMib = 0UL;
            if (ramTotalMib == 0UL) return K4Status.ErrInvalidArg;

            ulong pctReserve;
            K4Status st = K4MulPermilleCeilU64(ramTotalMib, K4HostPinReservePermille, out pctReserve);
            if (st != K4Status.Ok) return st;
            ulong res = Math.Max(K4HostPinReserveFloorMib, pctReserve);
            ulong rawMib = ramTotalMib > res ? AlignDownU64(ramTotalMib - res, K4MibPerGib) : 0UL;
            ulong budget = Math.Min(missingExpertMib, rawMib);
            if (ramTotalMib <= K4SmallRamCapMib)
                budget = Math.Min(budget, K4HostPinCap16GMib);
            if (wddmDesktopCapMib > 0UL)
                budget = Math.Min(budget, wddmDesktopCapMib);

            reserveMib = res;
            budgetMib = budget;
            return K4Status.Ok;
        }

        // =====================================================================
        // K4 Subsystem 4: Lazy mmproj Accounting State Machine
        // =====================================================================

        internal static K4Status K4LazyMmprojInit(out K4LazyMmproj m, ulong mmprojMib, ulong idleDetachAfterTicks)
        {
            m = default(K4LazyMmproj);
            ulong bytesCheck;
            K4Status st = K4MulU64(mmprojMib, K4BytesPerMib, out bytesCheck);
            if (st != K4Status.Ok) return st;

            m.MmprojMib = mmprojMib;
            m.State = mmprojMib == 0UL ? K4MmprojLifecycle.Disabled : K4MmprojLifecycle.Detached;
            m.IdleDetachAfterTicks = idleDetachAfterTicks;
            return K4Status.Ok;
        }

        internal static ulong K4LazyMmprojActiveVramMib(K4LazyMmproj m)
        {
            return m.State == K4MmprojLifecycle.Attached ? m.MmprojMib : 0UL;
        }

        internal static ulong K4LazyMmprojSavedVramMib(K4LazyMmproj m)
        {
            return m.State == K4MmprojLifecycle.Detached ? m.MmprojMib : 0UL;
        }

        static bool IsValidModality(K4RequestModality mod)
        {
            return mod == K4RequestModality.TextOnly ||
                   mod == K4RequestModality.Image ||
                   mod == K4RequestModality.Audio ||
                   mod == K4RequestModality.Omni;
        }

        internal static K4Status K4LazyMmprojOnRequestBegin(
            ref K4LazyMmproj m,
            K4RequestModality modality,
            ulong availableVramMib,
            out int didAttach)
        {
            didAttach = 0;
            if (!IsValidModality(modality)) return K4Status.ErrInvalidArg;
            if (modality == K4RequestModality.TextOnly) {
                if (m.TextRequestsServed == ulong.MaxValue) return K4Status.ErrOverflow;
                m.TextRequestsServed += 1UL;
                return K4Status.Ok;
            }
            if (m.State == K4MmprojLifecycle.Disabled) return K4Status.ErrInvalidState;
            if (m.ActiveMultimodalInflight == ulong.MaxValue || m.MultimodalRequestsServed == ulong.MaxValue)
                return K4Status.ErrOverflow;

            int attachedNow = 0;
            if (m.State == K4MmprojLifecycle.Detached) {
                if (availableVramMib < m.MmprojMib) return K4Status.ErrInsufficientVram;
                if (m.AttachCount == ulong.MaxValue) return K4Status.ErrOverflow;
                m.State = K4MmprojLifecycle.Attached;
                m.AttachCount += 1UL;
                attachedNow = 1;
            }

            m.ActiveMultimodalInflight += 1UL;
            m.MultimodalRequestsServed += 1UL;
            m.IdleTicksSinceLastMm = 0UL;
            didAttach = attachedNow;
            return K4Status.Ok;
        }

        internal static K4Status K4LazyMmprojOnRequestEnd(ref K4LazyMmproj m, K4RequestModality modality)
        {
            if (!IsValidModality(modality)) return K4Status.ErrInvalidArg;
            if (modality == K4RequestModality.TextOnly) return K4Status.Ok;
            if (m.State != K4MmprojLifecycle.Attached) return K4Status.ErrInvalidState;
            if (m.ActiveMultimodalInflight == 0UL) return K4Status.ErrUnderflow;
            m.ActiveMultimodalInflight -= 1UL;
            return K4Status.Ok;
        }

        internal static K4Status K4LazyMmprojTryDetach(ref K4LazyMmproj m)
        {
            if (m.State == K4MmprojLifecycle.Disabled || m.ActiveMultimodalInflight > 0UL)
                return K4Status.ErrInvalidState;
            if (m.State == K4MmprojLifecycle.Detached)
                return K4Status.ErrNotAttached;
            if (m.DetachCount == ulong.MaxValue)
                return K4Status.ErrOverflow;
            m.State = K4MmprojLifecycle.Detached;
            m.DetachCount += 1UL;
            m.IdleTicksSinceLastMm = 0UL;
            return K4Status.Ok;
        }

        internal static K4Status K4LazyMmprojOnIdleTick(
            ref K4LazyMmproj m,
            ulong deltaTicks,
            int forcePressureDetach,
            out int didDetach)
        {
            didDetach = 0;
            if (!IsBoolFlag(forcePressureDetach)) return K4Status.ErrInvalidArg;
            if (m.State != K4MmprojLifecycle.Attached) return K4Status.Ok;
            if (m.ActiveMultimodalInflight > 0UL) {
                m.IdleTicksSinceLastMm = 0UL;
                return K4Status.Ok;
            }
            ulong newIdle;
            K4Status st = K4AddU64(m.IdleTicksSinceLastMm, deltaTicks, out newIdle);
            if (st != K4Status.Ok) return st;
            m.IdleTicksSinceLastMm = newIdle;

            if (forcePressureDetach != 0 ||
                (m.IdleDetachAfterTicks > 0UL && m.IdleTicksSinceLastMm >= m.IdleDetachAfterTicks)) {
                st = K4LazyMmprojTryDetach(ref m);
                if (st != K4Status.Ok) return st;
                didDetach = 1;
            }
            return K4Status.Ok;
        }

        internal static K4Status K4ComputeCtxAutoPlanWithMmproj(K4CtxAutoConfig cfg, K4LazyMmproj mmproj, out K4CtxAutoPlan plan)
        {
            plan = default(K4CtxAutoPlan);
            if (mmproj.State != K4MmprojLifecycle.Disabled &&
                mmproj.State != K4MmprojLifecycle.Detached &&
                mmproj.State != K4MmprojLifecycle.Attached)
                return K4Status.ErrInvalidState;
            K4CtxAutoConfig local = cfg;
            local.MmprojMib = mmproj.MmprojMib;
            local.MmprojActive = mmproj.State == K4MmprojLifecycle.Attached ? 1 : 0;
            return K4ComputeCtxAutoPlan(local, out plan);
        }

        // =====================================================================
        // K5 Helpers, Status Strings & Target SKU Table
        // =====================================================================

        static bool K5MulU64Ovf(ulong a, ulong b, out ulong r)
        {
            if (a == 0UL || b == 0UL) { r = 0UL; return false; }
            if (a > ulong.MaxValue / b) { r = 0UL; return true; }
            r = a * b;
            return false;
        }

        static bool K5AddU64Ovf(ulong a, ulong b, out ulong r)
        {
            if (a > ulong.MaxValue - b) { r = 0UL; return true; }
            r = a + b;
            return false;
        }

        static bool K5MulU32Ovf(uint a, uint b, out uint r)
        {
            if (a == 0u || b == 0u) { r = 0u; return false; }
            if (a > uint.MaxValue / b) { r = 0u; return true; }
            r = a * b;
            return false;
        }

        static bool K5AlignUpU64(ulong val, ulong align, out ulong r)
        {
            if (align == 0UL) { r = 0UL; return true; }
            ulong rem = val % align;
            if (rem == 0UL) { r = val; return false; }
            return K5AddU64Ovf(val, align - rem, out r);
        }

        static uint K5DivCeilU32(uint num, uint den)
        {
            uint q = num / den;
            return (num % den) != 0u ? q + 1u : q;
        }

        static bool K5CheckRangeU64(ulong total, ulong off, ulong len)
        {
            ulong end;
            if (K5AddU64Ovf(off, len, out end)) return false;
            return end <= total;
        }

        static bool K5Check2dAlignAndStride(
            uint rows,
            uint k,
            ulong pitchBytes,
            ulong baseAddr,
            uint alignMode,
            uint rowTileAlign,
            uint kTileAlign,
            out K5Status err)
        {
            if (rows == 0u || k == 0u) { err = K5Status.ErrBadShape; return false; }
            if (pitchBytes < k) { err = K5Status.ErrBadStride; return false; }
            if (alignMode != (uint)K5AlignMode.Any &&
                alignMode != (uint)K5AlignMode.Hw2dBlock &&
                alignMode != (uint)K5AlignMode.HwFullTile) {
                err = K5Status.ErrInvalidArg;
                return false;
            }
            if (alignMode == (uint)K5AlignMode.Hw2dBlock || alignMode == (uint)K5AlignMode.HwFullTile) {
                if ((baseAddr % K5Lsc2dBaseAlign) != 0UL) { err = K5Status.ErrBadAlign; return false; }
                if (pitchBytes < K5Lsc2dMinPitch || (pitchBytes % K5Lsc2dPitchAlign) != 0UL) {
                    err = K5Status.ErrBadAlign;
                    return false;
                }
                if ((k % K5Lsc2dKGranI8) != 0u) { err = K5Status.ErrBadShape; return false; }
            }
            if (alignMode == (uint)K5AlignMode.HwFullTile) {
                if ((rows % rowTileAlign) != 0u || (k % kTileAlign) != 0u) {
                    err = K5Status.ErrBadShape;
                    return false;
                }
            }
            err = K5Status.Ok;
            return true;
        }

        internal static string K5StatusStr(K5Status st)
        {
            switch (st) {
                case K5Status.Ok: return "K5_OK";
                case K5Status.ErrNullPtr: return "K5_ERR_NULL_PTR";
                case K5Status.ErrInvalidArg: return "K5_ERR_INVALID_ARG";
                case K5Status.ErrBadTarget: return "K5_ERR_BAD_TARGET";
                case K5Status.ErrBadShape: return "K5_ERR_BAD_SHAPE";
                case K5Status.ErrBadStride: return "K5_ERR_BAD_STRIDE";
                case K5Status.ErrBadAlign: return "K5_ERR_BAD_ALIGN";
                case K5Status.ErrOverflow: return "K5_ERR_OVERFLOW";
                case K5Status.ErrInt32Overflow: return "K5_ERR_INT32_OVERFLOW";
                case K5Status.ErrNonFinite: return "K5_ERR_NONFINITE";
                case K5Status.ErrBufferTooSmall: return "K5_ERR_BUFFER_TOO_SMALL";
                case K5Status.ErrBadGrfSize: return "K5_ERR_BAD_GRF_SIZE";
                case K5Status.ErrBadSimdSize: return "K5_ERR_BAD_SIMD_SIZE";
                case K5Status.ErrBadWgSize: return "K5_ERR_BAD_WG_SIZE";
                case K5Status.ErrXe2Grf256Wg512Crash: return "K5_ERR_XE2_GRF256_WG512_CRASH";
                case K5Status.ErrXe2Grf128Wg1024: return "K5_ERR_XE2_GRF128_WG1024";
                case K5Status.ErrBadNumSg: return "K5_ERR_BAD_NUM_SG";
                case K5Status.ErrLocal256Rejected: return "K5_ERR_LOCAL256_REJECTED";
                case K5Status.ErrBadSgLayout: return "K5_ERR_BAD_SG_LAYOUT";
                case K5Status.ErrSlmForbidden: return "K5_ERR_SLM_FORBIDDEN";
                case K5Status.ErrSpillNonZero: return "K5_ERR_SPILL_NONZERO";
                case K5Status.ErrExtraVramForbidden: return "K5_ERR_EXTRA_VRAM_FORBIDDEN";
                case K5Status.ErrBadDpasAOperand: return "K5_ERR_BAD_DPAS_A_OPERAND";
                case K5Status.ErrW4a4Forbidden: return "K5_ERR_W4A4_FORBIDDEN";
                case K5Status.ErrFp64SpvForbidden: return "K5_ERR_FP64_SPV_FORBIDDEN";
                case K5Status.ErrL2StripTooLarge: return "K5_ERR_L2_STRIP_TOO_LARGE";
                case K5Status.ErrOobTile: return "K5_ERR_OOB_TILE";
                case K5Status.ErrVecBadMagic: return "K5_ERR_VEC_BAD_MAGIC";
                case K5Status.ErrVecBadCrc: return "K5_ERR_VEC_BAD_CRC";
                case K5Status.ErrVecBadFormat: return "K5_ERR_VEC_BAD_FORMAT";
                case K5Status.ErrVecMismatch: return "K5_ERR_VEC_MISMATCH";
                default: return "K5_ERR_UNKNOWN";
            }
        }

        internal static K5Status K5TargetGetInfo(uint targetSku, out K5TargetInfo outInfo)
        {
            const ulong gib = 1024UL * 1024UL * 1024UL;
            outInfo = default(K5TargetInfo);
            switch ((K5TargetSku)targetSku) {
                case K5TargetSku.BmgG31B70:
                    outInfo = new K5TargetInfo {
                        Sku = (uint)K5TargetSku.BmgG31B70, DieIsG31 = 1u, XeCoreCount = 32u, XmxCount = 256u,
                        L2Bytes = K5BmgG31L2Bytes, L2StripCapBytes = K5BmgG31L2StripCapBytes,
                        VramBytes = 32UL * gib, PinBwGbps = 608u, IsSiliconVerified = 1u
                    };
                    return K5Status.Ok;
                case K5TargetSku.BmgG31B65:
                    outInfo = new K5TargetInfo {
                        Sku = (uint)K5TargetSku.BmgG31B65, DieIsG31 = 1u, XeCoreCount = 20u, XmxCount = 160u,
                        L2Bytes = K5BmgG31L2Bytes, L2StripCapBytes = K5BmgG31L2StripCapBytes,
                        VramBytes = 32UL * gib, PinBwGbps = 608u, IsSiliconVerified = 0u
                    };
                    return K5Status.Ok;
                case K5TargetSku.BmgG21B60:
                    outInfo = new K5TargetInfo {
                        Sku = (uint)K5TargetSku.BmgG21B60, DieIsG31 = 0u, XeCoreCount = 20u, XmxCount = 160u,
                        L2Bytes = K5BmgG21L2Bytes, L2StripCapBytes = K5BmgG21L2StripCapBytes,
                        VramBytes = 24UL * gib, PinBwGbps = 456u, IsSiliconVerified = 0u
                    };
                    return K5Status.Ok;
                case K5TargetSku.BmgG21B580:
                    outInfo = new K5TargetInfo {
                        Sku = (uint)K5TargetSku.BmgG21B580, DieIsG31 = 0u, XeCoreCount = 20u, XmxCount = 160u,
                        L2Bytes = K5BmgG21L2Bytes, L2StripCapBytes = K5BmgG21L2StripCapBytes,
                        VramBytes = 12UL * gib, PinBwGbps = 456u, IsSiliconVerified = 0u
                    };
                    return K5Status.Ok;
                case K5TargetSku.BmgG21B50:
                    outInfo = new K5TargetInfo {
                        Sku = (uint)K5TargetSku.BmgG21B50, DieIsG31 = 0u, XeCoreCount = 16u, XmxCount = 128u,
                        L2Bytes = K5BmgG21L2Bytes, L2StripCapBytes = K5BmgG21L2StripCapBytes,
                        VramBytes = 16UL * gib, PinBwGbps = 224u, IsSiliconVerified = 0u
                    };
                    return K5Status.Ok;
                default:
                    return K5Status.ErrBadTarget;
            }
        }

        // =====================================================================
        // K5 Little-Endian Codecs, CRC-32C & Saturating Conversion
        // =====================================================================

        internal static uint K5RdU32Le(byte[] p, int off)
        {
            return (uint)p[off] | ((uint)p[off + 1] << 8) | ((uint)p[off + 2] << 16) | ((uint)p[off + 3] << 24);
        }

        internal static int K5RdI32Le(byte[] p, int off)
        {
            return unchecked((int)K5RdU32Le(p, off));
        }

        internal static ulong K5RdU64Le(byte[] p, int off)
        {
            return (ulong)K5RdU32Le(p, off) | ((ulong)K5RdU32Le(p, off + 4) << 32);
        }

        internal static double K5RdF64Le(byte[] p, int off)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)K5RdU64Le(p, off)));
        }

        internal static void K5WrU32Le(byte[] p, int off, uint v)
        {
            p[off] = (byte)(v & 0xFFu);
            p[off + 1] = (byte)((v >> 8) & 0xFFu);
            p[off + 2] = (byte)((v >> 16) & 0xFFu);
            p[off + 3] = (byte)((v >> 24) & 0xFFu);
        }

        internal static void K5WrI32Le(byte[] p, int off, int v)
        {
            K5WrU32Le(p, off, unchecked((uint)v));
        }

        internal static void K5WrU64Le(byte[] p, int off, ulong v)
        {
            K5WrU32Le(p, off, (uint)(v & 0xFFFFFFFFUL));
            K5WrU32Le(p, off + 4, (uint)(v >> 32));
        }

        internal static void K5WrF64Le(byte[] p, int off, double v)
        {
            K5WrU64Le(p, off, unchecked((ulong)BitConverter.DoubleToInt64Bits(v)));
        }

        internal static uint K5Crc32c(uint seed, byte[] data, int offset, int len)
        {
            if (data == null && len != 0) return seed;
            uint crc = seed ^ 0xFFFFFFFFu;
            for (int i = 0; i < len; i++) {
                crc ^= data[offset + i];
                for (int b = 0; b < 8; b++) {
                    uint mask = unchecked(0u - (crc & 1u));
                    crc = (crc >> 1) ^ (0x82F63B78u & mask);
                }
            }
            return crc ^ 0xFFFFFFFFu;
        }

        internal static int K5I64ToI32Sat(long acc, out uint didSat)
        {
            if (acc > int.MaxValue) { didSat = 1u; return int.MaxValue; }
            if (acc < int.MinValue) { didSat = 1u; return int.MinValue; }
            didSat = 0u;
            return (int)acc;
        }

        // =====================================================================
        // K5 Runtime Guards, Wave-Slot Folding, L2 Strip & Tile Mapper
        // =====================================================================

        internal static K5Status K5ValidateGrfWg(uint grfSize, uint simdSize, uint wgSize, out uint zeHazard)
        {
            zeHazard = 0u;
            if (grfSize != K5Xe2Grf128 && grfSize != K5Xe2Grf256) return K5Status.ErrBadGrfSize;
            if (simdSize != K5Xe2SimdWidth) return K5Status.ErrBadSimdSize;
            if (wgSize == 0u || (wgSize % simdSize) != 0u) return K5Status.ErrBadWgSize;
            if (grfSize == K5Xe2Grf256 && wgSize > K5Xe2Grf256MaxWg) {
                zeHazard = K5ZeErrLoad0x78000013;
                return K5Status.ErrXe2Grf256Wg512Crash;
            }
            if (grfSize == K5Xe2Grf128 && wgSize > K5Xe2Grf128MaxWg)
                return K5Status.ErrXe2Grf128Wg1024;
            return K5Status.Ok;
        }

        internal static K5Status K5ComputeWaveSlots(
            uint targetSku,
            uint grfSize,
            uint simdSize,
            uint wgSize,
            uint launchWgs,
            out uint waveSlots,
            out uint kFold)
        {
            waveSlots = 0u;
            kFold = 1u;
            K5TargetInfo info;
            K5Status st = K5TargetGetInfo(targetSku, out info);
            if (st != K5Status.Ok) return st;
            uint hz;
            st = K5ValidateGrfWg(grfSize, simdSize, wgSize, out hz);
            if (st != K5Status.Ok) return st;

            uint threadsPerXc = grfSize == K5Xe2Grf256 ? K5Xe2Grf256ThreadsPerXc : K5Xe2Grf128ThreadsPerXc;
            uint sgsPerWg = wgSize / simdSize;
            uint totalHwThreads;
            if (K5MulU32Ovf(info.XeCoreCount, threadsPerXc, out totalHwThreads)) return K5Status.ErrOverflow;
            if (sgsPerWg == 0u || sgsPerWg > threadsPerXc) return K5Status.ErrBadNumSg;
            uint ws = totalHwThreads / sgsPerWg;
            if (ws == 0u) return K5Status.ErrBadWgSize;

            uint kf = 1u;
            if (launchWgs > ws) {
                uint threeWs;
                if (K5MulU32Ovf(ws, 3u, out threeWs)) return K5Status.ErrOverflow;
                if (launchWgs <= (threeWs / 2u)) kf = 2u;
            }
            waveSlots = ws;
            kFold = kf;
            return K5Status.Ok;
        }

        internal static K5Status K5ValidateKernelDesc(K5KernelDesc desc, uint launchWgs, out K5GuardReport report)
        {
            report = default(K5GuardReport);
            K5TargetInfo info;
            K5Status st = K5TargetGetInfo(desc.Target, out info);
            if (st != K5Status.Ok) { report.Status = (int)st; return st; }

            st = K5ValidateGrfWg(desc.GrfSize, desc.SimdSize, desc.WgSize, out report.ZeHazardCode);
            if (st != K5Status.Ok) { report.Status = (int)st; return st; }

            report.ThreadsPerXc = desc.GrfSize == K5Xe2Grf256 ? K5Xe2Grf256ThreadsPerXc : K5Xe2Grf128ThreadsPerXc;

            uint sgProd, wgCalc;
            if (K5MulU32Ovf(desc.SgMCount, desc.SgNCount, out sgProd) || desc.NumSg == 0u || sgProd != desc.NumSg) {
                report.Status = (int)K5Status.ErrBadNumSg;
                return K5Status.ErrBadNumSg;
            }
            if (K5MulU32Ovf(desc.NumSg, desc.SimdSize, out wgCalc) || wgCalc != desc.WgSize) {
                report.Status = (int)K5Status.ErrBadNumSg;
                return K5Status.ErrBadNumSg;
            }

            if (desc.WgSize == K5L256WgSize && desc.SgMCount == K5L256SgM && desc.SgNCount == K5L256SgN) {
                report.Status = (int)K5Status.ErrLocal256Rejected;
                return K5Status.ErrLocal256Rejected;
            }
            if (desc.GrfSize != K5Xe2Grf256) {
                report.Status = (int)K5Status.ErrBadGrfSize;
                return K5Status.ErrBadGrfSize;
            }
            if (desc.SgMCount != K5L512SgM || desc.SgNCount != K5L512SgN ||
                desc.NumSg != K5L512NumSg || desc.WgSize != K5L512WgSize) {
                report.Status = (int)K5Status.ErrBadSgLayout;
                return K5Status.ErrBadSgLayout;
            }
            if (desc.SlmBytes != 0u) { report.Status = (int)K5Status.ErrSlmForbidden; return K5Status.ErrSlmForbidden; }
            if (desc.SpillBytes != 0u || desc.PrivateBytes != 0u || desc.ScratchBytes != 0u) {
                report.Status = (int)K5Status.ErrSpillNonZero;
                return K5Status.ErrSpillNonZero;
            }
            if (desc.ExtraWeightVramBytes != 0UL) {
                report.Status = (int)K5Status.ErrExtraVramForbidden;
                return K5Status.ErrExtraVramForbidden;
            }
            if (desc.UsesShortAOperand != 1u) {
                report.Status = (int)K5Status.ErrBadDpasAOperand;
                return K5Status.ErrBadDpasAOperand;
            }
            if (desc.UsesW4a4 != 0u) {
                report.Status = (int)K5Status.ErrW4a4Forbidden;
                return K5Status.ErrW4a4Forbidden;
            }
            if (desc.UsesFp64Spv != 0u) {
                report.Status = (int)K5Status.ErrFp64SpvForbidden;
                return K5Status.ErrFp64SpvForbidden;
            }

            uint ws, kf;
            st = K5ComputeWaveSlots(desc.Target, desc.GrfSize, desc.SimdSize, desc.WgSize, launchWgs, out ws, out kf);
            if (st != K5Status.Ok) { report.Status = (int)st; return st; }

            report.Status = (int)K5Status.Ok;
            report.WaveSlots = ws;
            report.AccGrfsPerSg = K5L512AccGrfs256;
            report.HeadroomGrfsPerSg = K5Xe2Grf256 - K5L512AccGrfs256;
            report.KFoldSuggested = kf;
            return K5Status.Ok;
        }

        internal static K5Status K5PlanL2Strip(uint targetSku, uint nStrip, uint k, out K5L2StripPlan plan)
        {
            plan = default(K5L2StripPlan);
            K5TargetInfo info;
            K5Status st = K5TargetGetInfo(targetSku, out info);
            if (st != K5Status.Ok) return st;
            if (nStrip == 0u || k == 0u) return K5Status.ErrBadShape;

            ulong rawW, rawS, wAl, sAl, total;
            if (K5MulU64Ovf(nStrip, k, out rawW) ||
                K5MulU64Ovf(nStrip, 4UL, out rawS) ||
                K5AlignUpU64(rawW, 64UL, out wAl) ||
                K5AlignUpU64(rawS, 64UL, out sAl) ||
                K5AddU64Ovf(wAl, sAl, out total))
                return K5Status.ErrOverflow;
            if (total > info.L2StripCapBytes) return K5Status.ErrL2StripTooLarge;

            plan.NStrip = nStrip;
            plan.K = k;
            plan.WeightsI8Bytes = wAl;
            plan.ScalesF32Bytes = sAl;
            plan.TotalStripBytes = total;
            plan.PermanentExtraVramBytes = 0UL;
            plan.FitsL2Cap = 1u;
            return K5Status.Ok;
        }

        internal static K5Status K5TileMap(K5TileMapReq req, out K5TileMapOut outMap)
        {
            outMap = default(K5TileMapOut);
            K5TargetInfo info;
            K5Status st = K5TargetGetInfo(req.Target, out info);
            if (st != K5Status.Ok) return st;
            uint hz;
            st = K5ValidateGrfWg(req.GrfSize, req.SimdSize, req.WgSize, out hz);
            if (st != K5Status.Ok) return st;

            ulong sgProd = (ulong)req.SgMCount * req.SgNCount;
            if (sgProd == 0UL || sgProd != (ulong)(req.WgSize / req.SimdSize)) return K5Status.ErrBadNumSg;
            if (req.WgSize == K5L256WgSize && req.SgMCount == K5L256SgM && req.SgNCount == K5L256SgN)
                return K5Status.ErrLocal256Rejected;
            if (req.GrfSize != K5Xe2Grf256) return K5Status.ErrBadGrfSize;
            if (req.WgSize != K5L512WgSize || req.SgMCount != K5L512SgM || req.SgNCount != K5L512SgN)
                return K5Status.ErrBadSgLayout;

            if (!K5Check2dAlignAndStride(req.M, req.K, req.LdaBytes, req.BaseAAddr, req.AlignMode, K5L512WgTileM, K5DpasKI8, out st))
                return st;
            if (!K5Check2dAlignAndStride(req.N, req.K, req.LdbBytes, req.BaseBAddr, req.AlignMode, K5L512WgTileN, K5DpasKI8, out st))
                return st;
            if (req.LdcElems < req.N) return K5Status.ErrBadStride;
            if (req.AlignMode == (uint)K5AlignMode.Hw2dBlock || req.AlignMode == (uint)K5AlignMode.HwFullTile) {
                if ((req.BaseCAddr % K5ScaleAlign) != 0UL) return K5Status.ErrBadAlign;
                ulong minLdcBytes;
                if (K5MulU64Ovf(req.LdcElems, 4UL, out minLdcBytes)) return K5Status.ErrOverflow;
                if ((minLdcBytes % K5ScaleAlign) != 0UL) return K5Status.ErrBadAlign;
            }

            uint groupM = req.GroupSizeM == 0u ? K5DefaultGroupSizeM : req.GroupSizeM;
            if (groupM > K5MaxGroupSizeM) return K5Status.ErrInvalidArg;

            uint numMTiles = K5DivCeilU32(req.M, K5L512WgTileM);
            uint numNTiles = K5DivCeilU32(req.N, K5L512WgTileN);
            uint totalWgs;
            if (K5MulU32Ovf(numMTiles, numNTiles, out totalWgs)) return K5Status.ErrOverflow;
            if (req.Pid >= totalWgs || req.SgId >= K5L512NumSg) return K5Status.ErrOobTile;

            uint groupWgs;
            if (K5MulU32Ovf(groupM, numNTiles, out groupWgs)) return K5Status.ErrOverflow;
            uint groupId = req.Pid / groupWgs;
            uint firstM = groupId * groupM;
            uint remM = numMTiles - firstM;
            uint curGm = remM < groupM ? remM : groupM;
            uint inGroup = req.Pid % groupWgs;
            uint tileM = firstM + (inGroup % curGm);
            uint tileN = inGroup / curGm;

            uint sgM = req.SgId >> 2;
            uint sgN = req.SgId & 3u;
            uint m0, n0;
            if (K5MulU32Ovf(tileM, K5L512WgTileM, out m0) || m0 > uint.MaxValue - sgM * K5L512SgTileM)
                return K5Status.ErrOverflow;
            m0 += sgM * K5L512SgTileM;
            if (K5MulU32Ovf(tileN, K5L512WgTileN, out n0) || n0 > uint.MaxValue - sgN * K5L512SgTileN)
                return K5Status.ErrOverflow;
            n0 += sgN * K5L512SgTileN;

            uint validM = m0 >= req.M ? 0u : ((req.M - m0) < K5L512SgTileM ? req.M - m0 : K5L512SgTileM);
            uint validN = n0 >= req.N ? 0u : ((req.N - n0) < K5L512SgTileN ? req.N - n0 : K5L512SgTileN);

            uint ws, kf;
            st = K5ComputeWaveSlots(req.Target, req.GrfSize, req.SimdSize, req.WgSize, totalWgs, out ws, out kf);
            if (st != K5Status.Ok) return st;

            outMap = new K5TileMapOut {
                NumMTiles = numMTiles,
                NumNTiles = numNTiles,
                TotalWgs = totalWgs,
                TileM = tileM,
                TileN = tileN,
                SgM = sgM,
                SgN = sgN,
                M0 = m0,
                N0 = n0,
                ValidM = validM,
                ValidN = validN,
                IsTailM = validM < K5L512SgTileM ? 1u : 0u,
                IsTailN = validN < K5L512SgTileN ? 1u : 0u,
                WaveSlots = ws,
                KFoldSuggested = kf,
                AccGrfsPerSg = K5L512AccGrfs256,
                HeadroomGrfsPerSg = K5Xe2Grf256 - K5L512AccGrfs256
            };
            return K5Status.Ok;
        }

        // =====================================================================
        // K5 16r8x1c B-Operand & 8r16x1c A-Operand Tile Codecs
        // =====================================================================

        internal static K5Status K5BPack16r8x1cTile(
            sbyte[] bI8,
            uint n,
            uint k,
            int ldbBytes,
            uint n0,
            uint k0,
            uint alignMode,
            ulong baseBAddr,
            K5VnniB16r8x1c outTile)
        {
            if (bI8 == null || outTile == null) return K5Status.ErrNullPtr;
            if (ldbBytes < 0) return K5Status.ErrBadStride;
            K5Status st;
            if (!K5Check2dAlignAndStride(n, k, (ulong)ldbBytes, baseBAddr, alignMode, (uint)K5Block16r8x1cRows, (uint)K5Block16r8x1cKBytes, out st))
                return st;
            if (n0 >= n || k0 >= k) return K5Status.ErrOobTile;
            if (alignMode != (uint)K5AlignMode.Any && (k0 % K5Lsc2dKGranI8) != 0u) return K5Status.ErrBadAlign;
            ulong total;
            if (K5MulU64Ovf(n, (ulong)ldbBytes, out total) || total > (ulong)bI8.Length) return K5Status.ErrOverflow;

            var tmp = new uint[K5Block16r8x1cWords];
            for (int kGroup = 0; kGroup < K5Block16r8x1cColsU32; kGroup++) {
                uint baseKOff = (uint)(kGroup * 4);
                for (int nLocal = 0; nLocal < K5Block16r8x1cRows; nLocal++) {
                    uint word = 0u;
                    if ((uint)nLocal < n - n0) {
                        int rowOff = (int)((ulong)(n0 + (uint)nLocal) * (ulong)ldbBytes);
                        for (int b = 0; b < 4; b++) {
                            uint kOff = baseKOff + (uint)b;
                            if (kOff < k - k0) {
                                byte bv = unchecked((byte)bI8[rowOff + (int)(k0 + kOff)]);
                                word |= (uint)bv << (b * 8);
                            }
                        }
                    }
                    tmp[kGroup * K5Block16r8x1cRows + nLocal] = word;
                }
            }
            Array.Copy(tmp, outTile.Words, K5Block16r8x1cWords);
            return K5Status.Ok;
        }

        internal static K5Status K5BUnpack16r8x1cTile(
            K5VnniB16r8x1c tile,
            sbyte[] bOut,
            uint n,
            uint k,
            int ldbBytes,
            uint n0,
            uint k0)
        {
            if (tile == null || bOut == null) return K5Status.ErrNullPtr;
            if (n == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldbBytes < 0 || (ulong)ldbBytes < k) return K5Status.ErrBadStride;
            if (n0 >= n || k0 >= k) return K5Status.ErrOobTile;
            ulong total;
            if (K5MulU64Ovf(n, (ulong)ldbBytes, out total) || total > (ulong)bOut.Length) return K5Status.ErrOverflow;

            for (int nLocal = 0; nLocal < K5Block16r8x1cRows; nLocal++) {
                if ((uint)nLocal >= n - n0) break;
                int rowOff = (int)((ulong)(n0 + (uint)nLocal) * (ulong)ldbBytes);
                for (int kGroup = 0; kGroup < K5Block16r8x1cColsU32; kGroup++) {
                    uint word = tile.Words[kGroup * K5Block16r8x1cRows + nLocal];
                    uint baseKOff = (uint)(kGroup * 4);
                    for (int b = 0; b < 4; b++) {
                        uint kOff = baseKOff + (uint)b;
                        if (kOff < k - k0) {
                            byte bv = (byte)((word >> (b * 8)) & 0xFFu);
                            bOut[rowOff + (int)(k0 + kOff)] = unchecked((sbyte)bv);
                        }
                    }
                }
            }
            return K5Status.Ok;
        }

        internal static K5Status K5BExtractI816r8x1c(K5VnniB16r8x1c tile, uint nLocal, uint kLocal, out sbyte outVal)
        {
            outVal = 0;
            if (tile == null) return K5Status.ErrNullPtr;
            if (nLocal >= K5Block16r8x1cRows || kLocal >= K5Block16r8x1cKBytes) return K5Status.ErrOobTile;
            uint kGroup = kLocal >> 2;
            int byteIdx = (int)(kLocal & 3u);
            uint word = tile.Words[(int)kGroup * K5Block16r8x1cRows + (int)nLocal];
            outVal = unchecked((sbyte)((word >> (byteIdx * 8)) & 0xFFu));
            return K5Status.Ok;
        }

        internal static K5Status K5BPack16r8x1cMatrix(
            sbyte[] bI8,
            uint n,
            uint k,
            int ldbBytes,
            K5VnniB16r8x1c[] outTiles,
            out int outNumTiles)
        {
            outNumTiles = 0;
            if (bI8 == null || outTiles == null) return K5Status.ErrNullPtr;
            if (n == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldbBytes < 0 || (ulong)ldbBytes < k) return K5Status.ErrBadStride;
            uint nTiles = K5DivCeilU32(n, (uint)K5Block16r8x1cRows);
            uint kTiles = K5DivCeilU32(k, (uint)K5Block16r8x1cKBytes);
            ulong need;
            if (K5MulU64Ovf(nTiles, kTiles, out need) || need > int.MaxValue) return K5Status.ErrOverflow;
            if ((ulong)outTiles.Length < need) return K5Status.ErrBufferTooSmall;

            int idx = 0;
            for (uint tn = 0u; tn < nTiles; tn++) {
                for (uint tk = 0u; tk < kTiles; tk++) {
                    if (outTiles[idx] == null) outTiles[idx] = new K5VnniB16r8x1c();
                    K5Status st = K5BPack16r8x1cTile(bI8, n, k, ldbBytes, tn * (uint)K5Block16r8x1cRows, tk * (uint)K5Block16r8x1cKBytes, (uint)K5AlignMode.Any, 0UL, outTiles[idx]);
                    if (st != K5Status.Ok) return st;
                    idx++;
                }
            }
            outNumTiles = (int)need;
            return K5Status.Ok;
        }

        internal static K5Status K5BUnpack16r8x1cMatrix(
            K5VnniB16r8x1c[] tiles,
            int numTiles,
            sbyte[] bOut,
            uint n,
            uint k,
            int ldbBytes)
        {
            if (tiles == null || bOut == null) return K5Status.ErrNullPtr;
            if (n == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldbBytes < 0 || (ulong)ldbBytes < k) return K5Status.ErrBadStride;
            uint nTiles = K5DivCeilU32(n, (uint)K5Block16r8x1cRows);
            uint kTiles = K5DivCeilU32(k, (uint)K5Block16r8x1cKBytes);
            ulong need;
            if (K5MulU64Ovf(nTiles, kTiles, out need) || need > int.MaxValue) return K5Status.ErrOverflow;
            if (numTiles < 0 || (ulong)numTiles < need || tiles.Length < (int)need) return K5Status.ErrBufferTooSmall;

            int idx = 0;
            for (uint tn = 0u; tn < nTiles; tn++) {
                for (uint tk = 0u; tk < kTiles; tk++) {
                    K5Status st = K5BUnpack16r8x1cTile(tiles[idx], bOut, n, k, ldbBytes, tn * (uint)K5Block16r8x1cRows, tk * (uint)K5Block16r8x1cKBytes);
                    if (st != K5Status.Ok) return st;
                    idx++;
                }
            }
            return K5Status.Ok;
        }

        internal static K5Status K5APack8r16x1cTile(
            sbyte[] aI8,
            uint m,
            uint k,
            int ldaBytes,
            uint m0,
            uint k0,
            uint alignMode,
            ulong baseAAddr,
            K5VnniA8r16x1c outTile)
        {
            if (aI8 == null || outTile == null) return K5Status.ErrNullPtr;
            if (ldaBytes < 0) return K5Status.ErrBadStride;
            K5Status st;
            if (!K5Check2dAlignAndStride(m, k, (ulong)ldaBytes, baseAAddr, alignMode, (uint)K5Block8r16x1cRows, (uint)K5Block8r16x1cKBytes, out st))
                return st;
            if (m0 >= m || k0 >= k) return K5Status.ErrOobTile;
            if (alignMode != (uint)K5AlignMode.Any && (k0 % 2u) != 0u) return K5Status.ErrBadAlign;
            ulong total;
            if (K5MulU64Ovf(m, (ulong)ldaBytes, out total) || total > (ulong)aI8.Length) return K5Status.ErrOverflow;

            var tmp = new ushort[K5Block8r16x1cWords];
            for (int mLocal = 0; mLocal < K5Block8r16x1cRows; mLocal++) {
                for (int kPair = 0; kPair < K5Block8r16x1cColsU16; kPair++) {
                    ushort word = 0;
                    if ((uint)mLocal < m - m0) {
                        int rowOff = (int)((ulong)(m0 + (uint)mLocal) * (ulong)ldaBytes);
                        uint kOff0 = (uint)(kPair * 2);
                        uint kOff1 = kOff0 + 1u;
                        if (kOff0 < k - k0) word |= unchecked((byte)aI8[rowOff + (int)(k0 + kOff0)]);
                        if (kOff1 < k - k0) word |= (ushort)((uint)unchecked((byte)aI8[rowOff + (int)(k0 + kOff1)]) << 8);
                    }
                    tmp[mLocal * K5Block8r16x1cColsU16 + kPair] = word;
                }
            }
            Array.Copy(tmp, outTile.Words, K5Block8r16x1cWords);
            return K5Status.Ok;
        }

        internal static K5Status K5AUnpack8r16x1cTile(
            K5VnniA8r16x1c tile,
            sbyte[] aOut,
            uint m,
            uint k,
            int ldaBytes,
            uint m0,
            uint k0)
        {
            if (tile == null || aOut == null) return K5Status.ErrNullPtr;
            if (m == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldaBytes < 0 || (ulong)ldaBytes < k) return K5Status.ErrBadStride;
            if (m0 >= m || k0 >= k) return K5Status.ErrOobTile;
            ulong total;
            if (K5MulU64Ovf(m, (ulong)ldaBytes, out total) || total > (ulong)aOut.Length) return K5Status.ErrOverflow;

            for (int mLocal = 0; mLocal < K5Block8r16x1cRows; mLocal++) {
                if ((uint)mLocal >= m - m0) break;
                int rowOff = (int)((ulong)(m0 + (uint)mLocal) * (ulong)ldaBytes);
                for (int kPair = 0; kPair < K5Block8r16x1cColsU16; kPair++) {
                    ushort word = tile.Words[mLocal * K5Block8r16x1cColsU16 + kPair];
                    uint kOff0 = (uint)(kPair * 2);
                    uint kOff1 = kOff0 + 1u;
                    if (kOff0 < k - k0) aOut[rowOff + (int)(k0 + kOff0)] = unchecked((sbyte)(word & 0xFFu));
                    if (kOff1 < k - k0) aOut[rowOff + (int)(k0 + kOff1)] = unchecked((sbyte)((word >> 8) & 0xFFu));
                }
            }
            return K5Status.Ok;
        }

        // =====================================================================
        // K5 Quantization, Dot, DPAS 8x8 & Fail-Closed GEMM Oracles
        // =====================================================================

        internal static K5Status K5QuantRowsSymI8F64(
            double[] src,
            uint rows,
            uint k,
            int ldSrcElems,
            sbyte[] dstI8,
            int ldDstBytes,
            double[] outScales)
        {
            if (src == null || dstI8 == null || outScales == null) return K5Status.ErrNullPtr;
            if (rows == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldSrcElems < 0 || ldDstBytes < 0 || (ulong)ldSrcElems < k || (ulong)ldDstBytes < k)
                return K5Status.ErrBadStride;
            ulong sCheck, dCheck;
            if (K5MulU64Ovf(rows, (ulong)ldSrcElems, out sCheck) || sCheck > (ulong)src.Length ||
                K5MulU64Ovf(rows, (ulong)ldDstBytes, out dCheck) || dCheck > (ulong)dstI8.Length ||
                outScales.Length < rows)
                return K5Status.ErrOverflow;

            for (uint r = 0u; r < rows; r++) {
                int rOff = (int)((ulong)r * (ulong)ldSrcElems);
                for (uint c = 0u; c < k; c++) {
                    if (!IsFiniteF64(src[rOff + (int)c])) return K5Status.ErrNonFinite;
                }
            }

            for (uint r = 0u; r < rows; r++) {
                int sOff = (int)((ulong)r * (ulong)ldSrcElems);
                int dOff = (int)((ulong)r * (ulong)ldDstBytes);
                double absmax = 0.0;
                for (uint c = 0u; c < k; c++) {
                    double av = AbsF64(src[sOff + (int)c]);
                    if (av > absmax) absmax = av;
                }
                double scale = absmax / 127.0;
                if (absmax == 0.0 || scale == 0.0 || !IsFiniteF64(scale)) {
                    outScales[r] = 1.0;
                    for (uint c = 0u; c < k; c++) dstI8[dOff + (int)c] = 0;
                    continue;
                }
                outScales[r] = scale;
                for (uint c = 0u; c < k; c++) {
                    double scaled = src[sOff + (int)c] / scale;
                    if (scaled > 127.0) scaled = 127.0;
                    else if (scaled < -127.0) scaled = -127.0;
                    int q = scaled >= 0.0 ? (int)(scaled + 0.5) : -(int)((-scaled) + 0.5);
                    if (q > 127) q = 127;
                    else if (q < -127) q = -127;
                    dstI8[dOff + (int)c] = (sbyte)q;
                }
            }
            return K5Status.Ok;
        }

        internal static K5Status K5DotS8S8I64(sbyte[] a, int aOff, sbyte[] b, int bOff, uint k, out long outAccI64)
        {
            outAccI64 = 0L;
            if (a == null || b == null) return K5Status.ErrNullPtr;
            if (aOff < 0 || bOff < 0 || (ulong)(a.Length - aOff) < k || (ulong)(b.Length - bOff) < k)
                return K5Status.ErrOverflow;
            long acc = 0L;
            for (uint i = 0u; i < k; i++) {
                int av = a[aOff + (int)i];
                int bv = b[bOff + (int)i];
                acc += (long)(av * bv);
            }
            outAccI64 = acc;
            return K5Status.Ok;
        }

        internal static K5Status K5DotS8S8I32(sbyte[] a, int aOff, sbyte[] b, int bOff, uint k, uint accMode, out int outAccI32, out uint didSat)
        {
            outAccI32 = 0;
            didSat = 0u;
            if (a == null || b == null) return K5Status.ErrNullPtr;
            if (accMode != (uint)K5AccMode.FailClosedI32 && accMode != (uint)K5AccMode.SaturateI32)
                return K5Status.ErrInvalidArg;
            long acc;
            K5Status st = K5DotS8S8I64(a, aOff, b, bOff, k, out acc);
            if (st != K5Status.Ok) return st;
            int val = K5I64ToI32Sat(acc, out didSat);
            if (didSat != 0u && accMode == (uint)K5AccMode.FailClosedI32)
                return K5Status.ErrInt32Overflow;
            outAccI32 = val;
            return K5Status.Ok;
        }

        internal static K5Status K5Dpas8x8S8S8TileI32(
            K5VnniA8r16x1c aTile,
            K5VnniB16r8x1c bTile,
            long[] accInI64,
            uint accMode,
            long[] accOutI64,
            int[] accOutI32,
            out uint satCount)
        {
            satCount = 0u;
            if (aTile == null || bTile == null || accOutI64 == null) return K5Status.ErrNullPtr;
            if (accMode != (uint)K5AccMode.FailClosedI32 && accMode != (uint)K5AccMode.SaturateI32)
                return K5Status.ErrInvalidArg;
            const int cells = (int)(K5DpasM * K5DpasN);
            if (accOutI64.Length < cells || (accInI64 != null && accInI64.Length < cells) || (accOutI32 != null && accOutI32.Length < cells))
                return K5Status.ErrBufferTooSmall;

            var tmp64 = new long[cells];
            var tmp32 = new int[cells];
            uint sats = 0u;
            for (int mLocal = 0; mLocal < (int)K5DpasM; mLocal++) {
                for (int nLocal = 0; nLocal < (int)K5DpasN; nLocal++) {
                    int cell = mLocal * (int)K5DpasN + nLocal;
                    long acc = accInI64 != null ? accInI64[cell] : 0L;
                    long delta = 0L;
                    for (int kGroup = 0; kGroup < K5Block16r8x1cColsU32; kGroup++) {
                        uint bWord = bTile.Words[kGroup * K5Block16r8x1cRows + nLocal];
                        ushort aPair0 = aTile.Words[mLocal * K5Block8r16x1cColsU16 + kGroup * 2];
                        ushort aPair1 = aTile.Words[mLocal * K5Block8r16x1cColsU16 + kGroup * 2 + 1];
                        int a0 = unchecked((sbyte)(aPair0 & 0xFFu));
                        int a1 = unchecked((sbyte)((aPair0 >> 8) & 0xFFu));
                        int a2 = unchecked((sbyte)(aPair1 & 0xFFu));
                        int a3 = unchecked((sbyte)((aPair1 >> 8) & 0xFFu));
                        int b0 = unchecked((sbyte)(bWord & 0xFFu));
                        int b1 = unchecked((sbyte)((bWord >> 8) & 0xFFu));
                        int b2 = unchecked((sbyte)((bWord >> 16) & 0xFFu));
                        int b3 = unchecked((sbyte)((bWord >> 24) & 0xFFu));
                        delta += (long)(a0 * b0 + a1 * b1 + a2 * b2 + a3 * b3);
                    }
                    if (delta > 0L && acc > long.MaxValue - delta) return K5Status.ErrOverflow;
                    if (delta < 0L && acc < long.MinValue - delta) return K5Status.ErrOverflow;
                    acc += delta;
                    tmp64[cell] = acc;
                    uint didSat;
                    tmp32[cell] = K5I64ToI32Sat(acc, out didSat);
                    if (didSat != 0u) {
                        if (accMode == (uint)K5AccMode.FailClosedI32) return K5Status.ErrInt32Overflow;
                        sats++;
                    }
                }
            }
            Array.Copy(tmp64, accOutI64, cells);
            if (accOutI32 != null) Array.Copy(tmp32, accOutI32, cells);
            satCount = sats;
            return K5Status.Ok;
        }

        static long K5I64AbsClamped(long v)
        {
            if (v == long.MinValue) return long.MaxValue;
            return v < 0L ? -v : v;
        }

        internal static K5Status K5GemmS8S8RefF64(
            sbyte[] aI8,
            sbyte[] bI8,
            double[] aScale,
            double[] bScale,
            uint m,
            uint n,
            uint k,
            int ldaBytes,
            int ldbBytes,
            int ldcElems,
            uint accMode,
            double[] cOut,
            int cOff,
            out K5GemmStats stats)
        {
            stats = default(K5GemmStats);
            if (aI8 == null || bI8 == null || aScale == null || bScale == null || cOut == null)
                return K5Status.ErrNullPtr;
            if (m == 0u || n == 0u || k == 0u) return K5Status.ErrBadShape;
            if (ldaBytes < 0 || ldbBytes < 0 || ldcElems < 0 || cOff < 0 ||
                (ulong)ldaBytes < k || (ulong)ldbBytes < k || (ulong)ldcElems < n)
                return K5Status.ErrBadStride;
            if (accMode != (uint)K5AccMode.FailClosedI32 && accMode != (uint)K5AccMode.SaturateI32)
                return K5Status.ErrInvalidArg;
            ulong check;
            if (K5MulU64Ovf(m, (ulong)ldaBytes, out check) || check > (ulong)aI8.Length ||
                K5MulU64Ovf(n, (ulong)ldbBytes, out check) || check > (ulong)bI8.Length ||
                K5MulU64Ovf(m, (ulong)ldcElems, out check) || check > (ulong)(cOut.Length - cOff) ||
                aScale.Length < m || bScale.Length < n)
                return K5Status.ErrOverflow;

            for (uint r = 0u; r < m; r++) if (!IsFiniteF64(aScale[r])) return K5Status.ErrNonFinite;
            for (uint c = 0u; c < n; c++) if (!IsFiniteF64(bScale[c])) return K5Status.ErrNonFinite;

            ulong satCells = 0UL;
            long minAcc = 0L, maxAcc = 0L, maxAbs = 0L;
            bool first = true;
            for (uint r = 0u; r < m; r++) {
                int rOff = (int)((ulong)r * (ulong)ldaBytes);
                double asv = aScale[r];
                for (uint c = 0u; c < n; c++) {
                    int bOff = (int)((ulong)c * (ulong)ldbBytes);
                    long acc;
                    K5DotS8S8I64(aI8, rOff, bI8, bOff, k, out acc);
                    uint didSat;
                    int acc32 = K5I64ToI32Sat(acc, out didSat);
                    if (didSat != 0u && accMode == (uint)K5AccMode.FailClosedI32)
                        return K5Status.ErrInt32Overflow;
                    double val = ((double)acc32 * asv) * bScale[c];
                    if (!IsFiniteF64(val)) return K5Status.ErrNonFinite;
                    if (didSat != 0u) satCells++;
                    long av = K5I64AbsClamped(acc);
                    if (first) { minAcc = acc; maxAcc = acc; maxAbs = av; first = false; }
                    else {
                        if (acc < minAcc) minAcc = acc;
                        if (acc > maxAcc) maxAcc = acc;
                        if (av > maxAbs) maxAbs = av;
                    }
                }
            }

            for (uint r = 0u; r < m; r++) {
                int rOff = (int)((ulong)r * (ulong)ldaBytes);
                int outRow = cOff + (int)((ulong)r * (ulong)ldcElems);
                double asv = aScale[r];
                for (uint c = 0u; c < n; c++) {
                    int bOff = (int)((ulong)c * (ulong)ldbBytes);
                    long acc;
                    K5DotS8S8I64(aI8, rOff, bI8, bOff, k, out acc);
                    uint unusedSat;
                    int acc32 = K5I64ToI32Sat(acc, out unusedSat);
                    cOut[outRow + (int)c] = ((double)acc32 * asv) * bScale[c];
                }
            }
            stats.SaturatedCells = satCells;
            stats.MinAccI64 = minAcc;
            stats.MaxAccI64 = maxAcc;
            stats.MaxAbsAccI64 = maxAbs;
            return K5Status.Ok;
        }

        static K5Status K5Gemm16r8x1cPass(
            sbyte[] aI8,
            sbyte[] bI8,
            double[] aScale,
            double[] bScale,
            uint m,
            uint n,
            uint k,
            int ldaBytes,
            int ldbBytes,
            int ldcElems,
            uint alignMode,
            ulong baseAAddr,
            ulong baseBAddr,
            uint accMode,
            bool writeOut,
            double[] cOut,
            int cOff,
            ref K5GemmStats stats)
        {
            ulong satCells = 0UL;
            long minAcc = 0L, maxAcc = 0L, maxAbs = 0L;
            bool first = true;
            var accTile = new long[K5DpasM * K5DpasN];
            var aTile = new K5VnniA8r16x1c();
            var bTile = new K5VnniB16r8x1c();

            for (uint m0 = 0u; m0 < m; m0 += K5DpasM) {
                for (uint n0 = 0u; n0 < n; n0 += K5DpasN) {
                    Array.Clear(accTile, 0, accTile.Length);
                    for (uint k0 = 0u; k0 < k; k0 += K5DpasKI8) {
                        K5Status st = K5BPack16r8x1cTile(bI8, n, k, ldbBytes, n0, k0, alignMode, baseBAddr, bTile);
                        if (st != K5Status.Ok) return st;
                        st = K5APack8r16x1cTile(aI8, m, k, ldaBytes, m0, k0, alignMode, baseAAddr, aTile);
                        if (st != K5Status.Ok) return st;
                        uint unusedSat;
                        st = K5Dpas8x8S8S8TileI32(aTile, bTile, accTile, (uint)K5AccMode.SaturateI32, accTile, null, out unusedSat);
                        if (st != K5Status.Ok) return st;
                    }
                    for (uint ml = 0u; ml < K5DpasM && ml < m - m0; ml++) {
                        uint gm = m0 + ml;
                        double asv = aScale[gm];
                        int outRow = cOff + (int)((ulong)gm * (ulong)ldcElems);
                        for (uint nl = 0u; nl < K5DpasN && nl < n - n0; nl++) {
                            uint gn = n0 + nl;
                            long acc = accTile[ml * K5DpasN + nl];
                            uint didSat;
                            int acc32 = K5I64ToI32Sat(acc, out didSat);
                            if (didSat != 0u && accMode == (uint)K5AccMode.FailClosedI32)
                                return K5Status.ErrInt32Overflow;
                            double val = ((double)acc32 * asv) * bScale[gn];
                            if (!IsFiniteF64(val)) return K5Status.ErrNonFinite;
                            if (writeOut) {
                                cOut[outRow + (int)gn] = val;
                            } else {
                                long av = K5I64AbsClamped(acc);
                                if (didSat != 0u) satCells++;
                                if (first) { minAcc = acc; maxAcc = acc; maxAbs = av; first = false; }
                                else {
                                    if (acc < minAcc) minAcc = acc;
                                    if (acc > maxAcc) maxAcc = acc;
                                    if (av > maxAbs) maxAbs = av;
                                }
                            }
                        }
                    }
                }
            }
            if (!writeOut) {
                stats.SaturatedCells = satCells;
                stats.MinAccI64 = minAcc;
                stats.MaxAccI64 = maxAcc;
                stats.MaxAbsAccI64 = maxAbs;
            }
            return K5Status.Ok;
        }

        internal static K5Status K5GemmS8S816r8x1cF64(
            sbyte[] aI8,
            sbyte[] bI8,
            double[] aScale,
            double[] bScale,
            uint m,
            uint n,
            uint k,
            int ldaBytes,
            int ldbBytes,
            int ldcElems,
            uint alignMode,
            ulong baseAAddr,
            ulong baseBAddr,
            uint accMode,
            double[] cOut,
            int cOff,
            out K5GemmStats stats)
        {
            stats = default(K5GemmStats);
            if (aI8 == null || bI8 == null || aScale == null || bScale == null || cOut == null)
                return K5Status.ErrNullPtr;
            if (ldaBytes < 0 || ldbBytes < 0 || ldcElems < 0 || cOff < 0) return K5Status.ErrBadStride;
            K5Status st;
            if (!K5Check2dAlignAndStride(m, k, (ulong)ldaBytes, baseAAddr, alignMode, K5L512WgTileM, K5DpasKI8, out st))
                return st;
            if (!K5Check2dAlignAndStride(n, k, (ulong)ldbBytes, baseBAddr, alignMode, K5L512WgTileN, K5DpasKI8, out st))
                return st;
            if ((ulong)ldcElems < n) return K5Status.ErrBadStride;
            if (accMode != (uint)K5AccMode.FailClosedI32 && accMode != (uint)K5AccMode.SaturateI32)
                return K5Status.ErrInvalidArg;
            ulong check;
            if (K5MulU64Ovf(m, (ulong)ldaBytes, out check) || check > (ulong)aI8.Length ||
                K5MulU64Ovf(n, (ulong)ldbBytes, out check) || check > (ulong)bI8.Length ||
                K5MulU64Ovf(m, (ulong)ldcElems, out check) || check > (ulong)(cOut.Length - cOff) ||
                aScale.Length < m || bScale.Length < n)
                return K5Status.ErrOverflow;

            for (uint r = 0u; r < m; r++) if (!IsFiniteF64(aScale[r])) return K5Status.ErrNonFinite;
            for (uint c = 0u; c < n; c++) if (!IsFiniteF64(bScale[c])) return K5Status.ErrNonFinite;

            K5GemmStats passStats = default(K5GemmStats);
            st = K5Gemm16r8x1cPass(aI8, bI8, aScale, bScale, m, n, k, ldaBytes, ldbBytes, ldcElems, alignMode, baseAAddr, baseBAddr, accMode, false, cOut, cOff, ref passStats);
            if (st != K5Status.Ok) return st;
            st = K5Gemm16r8x1cPass(aI8, bI8, aScale, bScale, m, n, k, ldaBytes, ldbBytes, ldcElems, alignMode, baseAAddr, baseBAddr, accMode, true, cOut, cOff, ref passStats);
            if (st != K5Status.Ok) return st;
            stats = passStats;
            return K5Status.Ok;
        }

        // =====================================================================
        // K5 IKCVEC2 Binary Vector Pack Parser & Verifier
        // =====================================================================

        internal static K5Status K5VecParseHeader(byte[] blob, uint expectedPackId, out K5VecPackHdr outHdr)
        {
            outHdr = default(K5VecPackHdr);
            if (blob == null) return K5Status.ErrNullPtr;
            if ((ulong)blob.Length < K5VecHdrBytes) return K5Status.ErrVecBadFormat;
            for (int i = 0; i < K5VecMagicBytes; i++) {
                if (blob[i] != K5VecMagic[i]) return K5Status.ErrVecBadMagic;
            }
            var tmp = new byte[K5VecHdrBytes];
            Buffer.BlockCopy(blob, 0, tmp, 0, (int)K5VecHdrBytes);
            uint gotCrc = K5RdU32Le(tmp, 28);
            K5WrU32Le(tmp, 28, 0u);
            uint calcCrc = K5Crc32c(0u, tmp, 0, (int)K5VecHdrBytes);
            if (calcCrc != gotCrc) return K5Status.ErrVecBadCrc;

            uint version = K5RdU32Le(blob, 8);
            uint endianTag = K5RdU32Le(blob, 12);
            uint packId = K5RdU32Le(blob, 16);
            uint numCases = K5RdU32Le(blob, 20);
            uint flags = K5RdU32Le(blob, 24);
            ulong payloadBytes = K5RdU64Le(blob, 32);
            ulong tocOffset = K5RdU64Le(blob, 40);

            if (version != K5VecVersion || endianTag != K5VecEndianTag) return K5Status.ErrVecBadFormat;
            if (expectedPackId != 0u && packId != expectedPackId) return K5Status.ErrVecBadFormat;
            for (int i = 48; i < (int)K5VecHdrBytes; i++) {
                if (blob[i] != 0) return K5Status.ErrVecBadFormat;
            }
            ulong totalCheck;
            if (K5AddU64Ovf(K5VecHdrBytes, payloadBytes, out totalCheck) || totalCheck != (ulong)blob.Length)
                return K5Status.ErrVecBadFormat;
            if ((tocOffset % K5VecAlignBytes) != 0UL || tocOffset < K5VecHdrBytes)
                return K5Status.ErrVecBadFormat;
            ulong tocBytes;
            if (K5MulU64Ovf(numCases, K5VecCaseBytes, out tocBytes) || !K5CheckRangeU64((ulong)blob.Length, tocOffset, tocBytes))
                return K5Status.ErrVecBadFormat;

            outHdr = new K5VecPackHdr {
                Version = version,
                EndianTag = endianTag,
                PackId = packId,
                NumCases = numCases,
                Flags = flags,
                HeaderCrc32c = gotCrc,
                PayloadBytes = payloadBytes,
                TocOffset = tocOffset
            };
            return K5Status.Ok;
        }

        internal static K5Status K5VecParseCase(byte[] blob, K5VecPackHdr hdr, uint caseIdx, out K5VecCaseEntry outCase)
        {
            outCase = default(K5VecCaseEntry);
            if (blob == null) return K5Status.ErrNullPtr;
            if (caseIdx >= hdr.NumCases) return K5Status.ErrOobTile;
            ulong entryOff;
            if (K5AddU64Ovf(hdr.TocOffset, (ulong)caseIdx * K5VecCaseBytes, out entryOff) ||
                !K5CheckRangeU64((ulong)blob.Length, entryOff, K5VecCaseBytes))
                return K5Status.ErrVecBadFormat;

            int o = (int)entryOff;
            var c = new K5VecCaseEntry {
                CaseId = K5RdU32Le(blob, o + 0),
                Op = K5RdU32Le(blob, o + 4),
                ExpectedStatus = K5RdI32Le(blob, o + 8),
                ShapeFlags = K5RdU32Le(blob, o + 12),
                DescOffset = K5RdU64Le(blob, o + 16),
                InputOffset = K5RdU64Le(blob, o + 24),
                InputBytes = K5RdU64Le(blob, o + 32),
                GoldenOffset = K5RdU64Le(blob, o + 40),
                GoldenBytes = K5RdU64Le(blob, o + 48),
                GoldenCrc32c = K5RdU32Le(blob, o + 56)
            };
            uint reserved = K5RdU32Le(blob, o + 60);
            if (reserved != 0u) return K5Status.ErrVecBadFormat;
            if ((c.DescOffset % K5VecAlignBytes) != 0UL ||
                (c.InputOffset % K5VecAlignBytes) != 0UL ||
                (c.GoldenOffset % K5VecAlignBytes) != 0UL)
                return K5Status.ErrVecBadFormat;
            if (!K5CheckRangeU64((ulong)blob.Length, c.InputOffset, c.InputBytes) ||
                !K5CheckRangeU64((ulong)blob.Length, c.GoldenOffset, c.GoldenBytes))
                return K5Status.ErrVecBadFormat;
            if (c.GoldenBytes > 0UL) {
                uint gCrc = K5Crc32c(0u, blob, (int)c.GoldenOffset, (int)c.GoldenBytes);
                if (gCrc != c.GoldenCrc32c) return K5Status.ErrVecBadCrc;
            } else if (c.GoldenCrc32c != 0u) {
                return K5Status.ErrVecBadCrc;
            }
            outCase = c;
            return K5Status.Ok;
        }

        static K5Status K5VecRunPack16r8x1c(byte[] blob, K5VecCaseEntry c, sbyte[] scratchI8)
        {
            if (!K5CheckRangeU64((ulong)blob.Length, c.DescOffset, 64UL)) return K5Status.ErrVecBadFormat;
            int d = (int)c.DescOffset;
            uint n = K5RdU32Le(blob, d + 0);
            uint k = K5RdU32Le(blob, d + 4);
            uint n0 = K5RdU32Le(blob, d + 8);
            uint k0 = K5RdU32Le(blob, d + 12);
            uint alignMode = K5RdU32Le(blob, d + 16);
            ulong ldbBytes = K5RdU64Le(blob, d + 24);
            ulong baseBAddr = K5RdU64Le(blob, d + 32);

            ulong needIn = 0UL;
            if (c.ExpectedStatus == (int)K5Status.Ok) {
                if (K5MulU64Ovf(n, ldbBytes, out needIn) || c.InputBytes < needIn) return K5Status.ErrVecBadFormat;
                if (c.GoldenBytes != K5Block16r8x1cBytes) return K5Status.ErrVecBadFormat;
            }
            var inp = new sbyte[(int)c.InputBytes];
            for (int i = 0; i < inp.Length; i++) inp[i] = unchecked((sbyte)blob[(int)c.InputOffset + i]);
            var tile = new K5VnniB16r8x1c();
            K5Status st = K5BPack16r8x1cTile(inp, n, k, ldbBytes > int.MaxValue ? -1 : (int)ldbBytes, n0, k0, alignMode, baseBAddr, tile);
            if ((int)st != c.ExpectedStatus) return K5Status.ErrVecMismatch;
            if (st != K5Status.Ok) return K5Status.Ok;

            for (int i = 0; i < K5Block16r8x1cWords; i++) {
                uint expW = K5RdU32Le(blob, (int)c.GoldenOffset + i * 4);
                if (tile.Words[i] != expW) return K5Status.ErrVecMismatch;
            }
            if ((ulong)scratchI8.Length < needIn) return K5Status.ErrBufferTooSmall;
            Array.Clear(scratchI8, 0, (int)needIn);
            st = K5BUnpack16r8x1cTile(tile, scratchI8, n, k, (int)ldbBytes, n0, k0);
            if (st != K5Status.Ok) return st;
            for (uint nl = 0u; nl < K5Block16r8x1cRows && nl < n - n0; nl++) {
                int rowOff = (int)((ulong)(n0 + nl) * ldbBytes);
                for (uint kl = 0u; kl < K5Block16r8x1cKBytes && kl < k - k0; kl++) {
                    sbyte orig = inp[rowOff + (int)(k0 + kl)];
                    sbyte got = scratchI8[rowOff + (int)(k0 + kl)];
                    sbyte ext;
                    if (got != orig || K5BExtractI816r8x1c(tile, nl, kl, out ext) != K5Status.Ok || ext != orig)
                        return K5Status.ErrVecMismatch;
                }
            }
            return K5Status.Ok;
        }

        static K5Status K5VecRunDot(byte[] blob, K5VecCaseEntry c)
        {
            if (!K5CheckRangeU64((ulong)blob.Length, c.DescOffset, 64UL)) return K5Status.ErrVecBadFormat;
            int d = (int)c.DescOffset;
            uint k = K5RdU32Le(blob, d + 0);
            uint accMode = K5RdU32Le(blob, d + 4);
            ulong needIn;
            if (K5MulU64Ovf(k, 2UL, out needIn) || c.InputBytes != needIn) return K5Status.ErrVecBadFormat;
            var a = new sbyte[(int)k];
            var b = new sbyte[(int)k];
            for (int i = 0; i < (int)k; i++) {
                a[i] = unchecked((sbyte)blob[(int)c.InputOffset + i]);
                b[i] = unchecked((sbyte)blob[(int)c.InputOffset + (int)k + i]);
            }
            int accI32;
            uint didSat;
            K5Status st = K5DotS8S8I32(a, 0, b, 0, k, accMode, out accI32, out didSat);
            if ((int)st != c.ExpectedStatus) return K5Status.ErrVecMismatch;
            if (st != K5Status.Ok) return K5Status.Ok;
            if (c.GoldenBytes != 16UL) return K5Status.ErrVecBadFormat;
            long accI64;
            if (K5DotS8S8I64(a, 0, b, 0, k, out accI64) != K5Status.Ok) return K5Status.ErrVecMismatch;
            int g = (int)c.GoldenOffset;
            if (accI32 != K5RdI32Le(blob, g) || didSat != K5RdU32Le(blob, g + 4) || unchecked((ulong)accI64) != K5RdU64Le(blob, g + 8))
                return K5Status.ErrVecMismatch;
            return K5Status.Ok;
        }

        static K5Status K5VecRunGemm(byte[] blob, K5VecCaseEntry c, double[] scratchF64)
        {
            if (!K5CheckRangeU64((ulong)blob.Length, c.DescOffset, 64UL)) return K5Status.ErrVecBadFormat;
            int d = (int)c.DescOffset;
            uint m = K5RdU32Le(blob, d + 0);
            uint n = K5RdU32Le(blob, d + 4);
            uint k = K5RdU32Le(blob, d + 8);
            uint alignMode = K5RdU32Le(blob, d + 12);
            uint accMode = K5RdU32Le(blob, d + 16);
            ulong ldaBytes = K5RdU64Le(blob, d + 24);
            ulong ldbBytes = K5RdU64Le(blob, d + 32);
            ulong ldcElems = K5RdU64Le(blob, d + 40);
            ulong baseAAddr = K5RdU64Le(blob, d + 48);
            ulong baseBAddr = K5RdU64Le(blob, d + 56);

            ulong aRaw, aAl, bRaw, bAl, asBytes, bsBytes, offAs, offBs, needIn, outCells, needTotal;
            if (K5MulU64Ovf(m, ldaBytes, out aRaw) ||
                K5AlignUpU64(aRaw, 8UL, out aAl) ||
                K5MulU64Ovf(n, ldbBytes, out bRaw) ||
                K5AlignUpU64(bRaw, 8UL, out bAl) ||
                K5MulU64Ovf(m, 8UL, out asBytes) ||
                K5MulU64Ovf(n, 8UL, out bsBytes) ||
                K5AddU64Ovf(aAl, bAl, out offAs) ||
                K5AddU64Ovf(offAs, asBytes, out offBs) ||
                K5AddU64Ovf(offBs, bsBytes, out needIn))
                return K5Status.ErrOverflow;
            if (c.InputBytes < needIn) return K5Status.ErrVecBadFormat;
            if (K5MulU64Ovf(m, ldcElems, out outCells) ||
                K5AddU64Ovf(outCells, (ulong)m + n, out needTotal) ||
                needTotal > (ulong)scratchF64.Length)
                return K5Status.ErrBufferTooSmall;

            int inOff = (int)c.InputOffset;
            var aI8 = new sbyte[(int)aRaw];
            var bI8 = new sbyte[(int)bRaw];
            for (int i = 0; i < aI8.Length; i++) aI8[i] = unchecked((sbyte)blob[inOff + i]);
            for (int i = 0; i < bI8.Length; i++) bI8[i] = unchecked((sbyte)blob[inOff + (int)aAl + i]);
            var aSc = new double[(int)m];
            var bSc = new double[(int)n];
            for (int i = 0; i < (int)m; i++) aSc[i] = K5RdF64Le(blob, inOff + (int)offAs + i * 8);
            for (int i = 0; i < (int)n; i++) bSc[i] = K5RdF64Le(blob, inOff + (int)offBs + i * 8);

            K5GemmStats stats;
            K5Status stTile = K5GemmS8S816r8x1cF64(aI8, bI8, aSc, bSc, m, n, k, (int)ldaBytes, (int)ldbBytes, (int)ldcElems, alignMode, baseAAddr, baseBAddr, accMode, scratchF64, 0, out stats);
            if ((int)stTile != c.ExpectedStatus) return K5Status.ErrVecMismatch;
            if (stTile != K5Status.Ok) return K5Status.Ok;
            if (c.GoldenBytes != (ulong)m * n * 8UL) return K5Status.ErrVecBadFormat;

            for (uint r = 0u; r < m; r++) {
                for (uint col = 0u; col < n; col++) {
                    ulong gotBits = unchecked((ulong)BitConverter.DoubleToInt64Bits(scratchF64[(int)(r * ldcElems + col)]));
                    ulong expBits = K5RdU64Le(blob, (int)c.GoldenOffset + (int)((r * n + col) * 8UL));
                    if (gotBits != expBits) return K5Status.ErrVecMismatch;
                }
            }
            K5Status stRef = K5GemmS8S8RefF64(aI8, bI8, aSc, bSc, m, n, k, (int)ldaBytes, (int)ldbBytes, (int)ldcElems, accMode, scratchF64, 0, out stats);
            if (stRef != K5Status.Ok) return K5Status.ErrVecMismatch;
            for (uint r = 0u; r < m; r++) {
                for (uint col = 0u; col < n; col++) {
                    ulong gotBits = unchecked((ulong)BitConverter.DoubleToInt64Bits(scratchF64[(int)(r * ldcElems + col)]));
                    ulong expBits = K5RdU64Le(blob, (int)c.GoldenOffset + (int)((r * n + col) * 8UL));
                    if (gotBits != expBits) return K5Status.ErrVecMismatch;
                }
            }
            return K5Status.Ok;
        }

        static K5Status K5VecRunTileMap(byte[] blob, K5VecCaseEntry c)
        {
            if (!K5CheckRangeU64((ulong)blob.Length, c.DescOffset, 128UL)) return K5Status.ErrVecBadFormat;
            int d = (int)c.DescOffset;
            var req = new K5TileMapReq {
                Target = K5RdU32Le(blob, d + 0),
                M = K5RdU32Le(blob, d + 4),
                N = K5RdU32Le(blob, d + 8),
                K = K5RdU32Le(blob, d + 12),
                GroupSizeM = K5RdU32Le(blob, d + 16),
                SgMCount = K5RdU32Le(blob, d + 20),
                SgNCount = K5RdU32Le(blob, d + 24),
                WgSize = K5RdU32Le(blob, d + 28),
                SimdSize = K5RdU32Le(blob, d + 32),
                GrfSize = K5RdU32Le(blob, d + 36),
                Pid = K5RdU32Le(blob, d + 40),
                SgId = K5RdU32Le(blob, d + 44),
                AlignMode = K5RdU32Le(blob, d + 48),
                LdaBytes = K5RdU64Le(blob, d + 56),
                LdbBytes = K5RdU64Le(blob, d + 64),
                LdcElems = K5RdU64Le(blob, d + 72),
                BaseAAddr = K5RdU64Le(blob, d + 80),
                BaseBAddr = K5RdU64Le(blob, d + 88),
                BaseCAddr = K5RdU64Le(blob, d + 96)
            };
            K5TileMapOut o;
            K5Status st = K5TileMap(req, out o);
            if ((int)st != c.ExpectedStatus) return K5Status.ErrVecMismatch;
            if (st != K5Status.Ok) return K5Status.Ok;
            if (c.GoldenBytes != 68UL) return K5Status.ErrVecBadFormat;
            uint[] vals = {
                o.NumMTiles, o.NumNTiles, o.TotalWgs, o.TileM, o.TileN,
                o.SgM, o.SgN, o.M0, o.N0, o.ValidM, o.ValidN,
                o.IsTailM, o.IsTailN, o.WaveSlots, o.KFoldSuggested, o.AccGrfsPerSg, o.HeadroomGrfsPerSg
            };
            for (int i = 0; i < vals.Length; i++) {
                if (vals[i] != K5RdU32Le(blob, (int)c.GoldenOffset + i * 4)) return K5Status.ErrVecMismatch;
            }
            return K5Status.Ok;
        }

        static K5Status K5VecRunGuardCheck(byte[] blob, K5VecCaseEntry c)
        {
            if (!K5CheckRangeU64((ulong)blob.Length, c.DescOffset, 128UL)) return K5Status.ErrVecBadFormat;
            int d = (int)c.DescOffset;
            var desc = new K5KernelDesc {
                Target = K5RdU32Le(blob, d + 0),
                GrfSize = K5RdU32Le(blob, d + 4),
                SimdSize = K5RdU32Le(blob, d + 8),
                WgSize = K5RdU32Le(blob, d + 12),
                NumSg = K5RdU32Le(blob, d + 16),
                SgMCount = K5RdU32Le(blob, d + 20),
                SgNCount = K5RdU32Le(blob, d + 24),
                SlmBytes = K5RdU32Le(blob, d + 28),
                SpillBytes = K5RdU32Le(blob, d + 32),
                PrivateBytes = K5RdU32Le(blob, d + 36),
                ScratchBytes = K5RdU32Le(blob, d + 40),
                ExtraWeightVramBytes = K5RdU64Le(blob, d + 48),
                UsesShortAOperand = K5RdU32Le(blob, d + 56),
                UsesW4a4 = K5RdU32Le(blob, d + 60),
                UsesFp64Spv = K5RdU32Le(blob, d + 64)
            };
            uint launchWgs = K5RdU32Le(blob, d + 44);
            K5GuardReport rep;
            K5Status st = K5ValidateKernelDesc(desc, launchWgs, out rep);
            if ((int)st != c.ExpectedStatus || rep.Status != c.ExpectedStatus) return K5Status.ErrVecMismatch;
            if (c.GoldenBytes != 28UL) return K5Status.ErrVecBadFormat;
            int g = (int)c.GoldenOffset;
            if (rep.Status != K5RdI32Le(blob, g + 0) ||
                rep.ZeHazardCode != K5RdU32Le(blob, g + 4) ||
                rep.ThreadsPerXc != K5RdU32Le(blob, g + 8) ||
                rep.WaveSlots != K5RdU32Le(blob, g + 12) ||
                rep.AccGrfsPerSg != K5RdU32Le(blob, g + 16) ||
                rep.HeadroomGrfsPerSg != K5RdU32Le(blob, g + 20) ||
                rep.KFoldSuggested != K5RdU32Le(blob, g + 24))
                return K5Status.ErrVecMismatch;
            return K5Status.Ok;
        }

        internal static K5Status K5VecVerifyPack(
            byte[] blob,
            uint expectedPackId,
            double[] scratchF64,
            sbyte[] scratchI8,
            out K5VecReport outReport)
        {
            outReport = default(K5VecReport);
            if (blob == null) return K5Status.ErrNullPtr;
            K5VecPackHdr hdr;
            K5Status st = K5VecParseHeader(blob, expectedPackId, out hdr);
            if (st != K5Status.Ok) {
                outReport.FirstErrorStatus = (int)st;
                return st;
            }
            outReport.CasesTotal = hdr.NumCases;
            double[] sf = scratchF64 ?? Array.Empty<double>();
            sbyte[] si = scratchI8 ?? Array.Empty<sbyte>();

            for (uint i = 0u; i < hdr.NumCases; i++) {
                K5VecCaseEntry c;
                st = K5VecParseCase(blob, hdr, i, out c);
                uint failCaseId = i;
                if (st == K5Status.Ok) {
                    failCaseId = c.CaseId;
                    if (c.ExpectedStatus == (int)K5Status.Ok) outReport.PositiveCases++;
                    else outReport.NegativeCases++;
                    switch ((K5VecOp)c.Op) {
                        case K5VecOp.Pack16r8x1c: st = K5VecRunPack16r8x1c(blob, c, si); break;
                        case K5VecOp.DotS8S8I32: st = K5VecRunDot(blob, c); break;
                        case K5VecOp.GemmS8S8F64: st = K5VecRunGemm(blob, c, sf); break;
                        case K5VecOp.TileMap: st = K5VecRunTileMap(blob, c); break;
                        case K5VecOp.GuardCheck: st = K5VecRunGuardCheck(blob, c); break;
                        default: st = K5Status.ErrVecBadFormat; break;
                    }
                }
                if (st == K5Status.Ok) {
                    outReport.CasesPassed++;
                } else if (outReport.FirstErrorStatus == (int)K5Status.Ok) {
                    outReport.FirstFailedCaseId = failCaseId;
                    outReport.FirstErrorStatus = (int)st;
                }
            }
            return outReport.FirstErrorStatus == (int)K5Status.Ok ? K5Status.Ok : (K5Status)outReport.FirstErrorStatus;
        }

        // =====================================================================
        // Instance Facade Methods (for ArcaneWorkbenchServices wiring)
        // =====================================================================

        internal K4Status ComputeCtxAutoPlan(K4CtxAutoConfig cfg, out K4CtxAutoPlan plan)
        {
            return K4ComputeCtxAutoPlan(cfg, out plan);
        }

        internal K4Status EvaluateXcpuLinkPolicy(K4LinkPolicyInput input, out K4LinkPolicyDecision decision)
        {
            return K4XcpuLinkPolicyEval(input, out decision);
        }

        internal K4Status ComputeHostPinBudgetMib(ulong ramTotalMib, ulong missingExpertMib, ulong wddmDesktopCapMib, out ulong reserveMib, out ulong budgetMib)
        {
            return K4ComputeHostPinBudgetMib(ramTotalMib, missingExpertMib, wddmDesktopCapMib, out reserveMib, out budgetMib);
        }

        internal K4Status CalcMoePcieBytes(K4PcieAccountingInput input, out K4PcieAccountingResult result)
        {
            return K4PcieCalcMoeBytes(input, out result);
        }

        internal K5Status ValidatePrefillKernel(K5KernelDesc desc, uint launchWgs, out K5GuardReport report)
        {
            return K5ValidateKernelDesc(desc, launchWgs, out report);
        }

        internal K5Status PlanL2Strip(uint targetSku, uint nStrip, uint k, out K5L2StripPlan plan)
        {
            return K5PlanL2Strip(targetSku, nStrip, k, out plan);
        }

        internal K5Status MapPrefillTile(K5TileMapReq req, out K5TileMapOut outMap)
        {
            return K5TileMap(req, out outMap);
        }

        internal K5Status VerifyPrefillVectorPack(byte[] blob, uint expectedPackId, double[] scratchF64, sbyte[] scratchI8, out K5VecReport report)
        {
            return K5VecVerifyPack(blob, expectedPackId, scratchF64, scratchI8, out report);
        }
    }
}
