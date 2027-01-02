// Pure C# 7.3 / .NET Framework 4.8 port of Wave 13 IKC C99 reference oracles:
//   - I4 (ikc_flagship_ops.h / ikc_flagship_ops.c - header ticket I6):
//       IKC-GDN, IKC-MLA (absorbed/materialized, block-4 top-512, paged guard),
//       IKC-GEMMA4-SWA-PLE, IKC-LORA-GGUF (preserve_flash_attn == 1),
//       IKC-LOOPED-CDB (bit-exact sequential vs compact-delta batched),
//       plus freestanding FP64 math, poison guards, and .ikcvec v2 helpers.
//   - I5 (ikc_exl3_verify.h / ikc_exl3_verify.c):
//       WHT128, EXL3 (mul1) 2..8 / 1.50..8.00 bpw 16x16 trellis pack/decode
//       & fused slices, MoE MUL_MAT_ID src[2] & dst-row guards, K8V4/KRQ1 KV page
//       descriptor + DFlash-2/DBlaze 4-tap draft ABI (LE + CRC32C), and
//       row=1 vs row=M speculative-verify argmax-flip checker.
//   - I6 (ikc_legacy_ocpmx.h / ikc_legacy_ocpmx.c - header ticket I4):
//       GGUF legacy (Q4_K, Q5_0, Q5_1, Q6_K, Q8_0, Q8_1) & IQ4_NL decoders,
//       Q4_K -> MLX affine transform, planar soatile16 pack/unpack/dequant,
//       explicit FP8 dialects (E4M3FN / E4M3FNUZ / E5M2), E2M1, UE8M0,
//       MXFP4 / MXFP8 / NVFP4 decoders, 128x4 swizzled scale interleave &
//       batched/shuffle/verify/MoE-K-pad, and IKCVEC2 validator.
//
// Honesty & provenance:
//   - Tolerance envelopes and synthetic EXL3 demo constants are explicitly
//     tagged model assumptions (no fabricated vendor silicon receipts).
// Strict rules: pure managed C# 7.3, zero unsafe, zero #pragma, zero IsFinite APIs, pure ASCII.

using System;

namespace ArcaneDesktop
{
    // =========================================================================
    // I4 Types (ikc_flagship_ops.h)
    // =========================================================================

    internal enum IkcFopStatus
    {
        Ok = 0,
        ErrNullPtr = -1,
        ErrInvalidArg = -2,
        ErrBadShape = -3,
        ErrBadAlign = -4,
        ErrOverflow = -5,
        ErrBufferTooSmall = -6,
        ErrNonFinite = -7,
        ErrPoisonLeak = -8,
        ErrOobIndex = -9,
        ErrCrcMismatch = -10,
        ErrTolerance = -11,
        ErrContractViolation = -12,
        ErrBadMagic = -13,
        ErrBadVersion = -14,
        ErrBadDtype = -15,
        ErrCkptMismatch = -16,
        ErrAliasing = -17
    }

    internal struct IkcFopCmpMetrics
    {
        internal double MaxAbs;
        internal double MaxRel;
        internal double RmsErr;
        internal double RmsRef;
        internal double RelRms;
        internal double SqnrDb;
        internal ulong MaxUlp;
        internal int FirstBadIdx;
        internal uint BadCount;
        internal byte BitExact;
        internal byte Passed;
    }

    internal sealed class IkcFopVecHdr
    {
        internal byte[] Magic { get; } = new byte[8];
        internal uint Version { get; set; }
        internal uint EndianTag { get; set; }
        internal uint PackId { get; set; }
        internal uint NumCases { get; set; }
        internal uint Flags { get; set; }
        internal uint HeaderCrc32c { get; set; }
        internal ulong PayloadBytes { get; set; }
        internal ulong TocOffset { get; set; }
        internal byte[] Reserved { get; } = new byte[16];
    }

    internal struct IkcFopVecCase
    {
        internal uint CaseId;
        internal uint Op;
        internal int ExpectedStatus;
        internal uint ShapeFlags;
        internal ulong DescOffset;
        internal ulong InputOffset;
        internal ulong InputBytes;
        internal ulong GoldenF64Offset;
        internal ulong GoldenF64Bytes;
        internal uint GoldenCrc32c;
        internal uint Reserved;
    }

    internal struct IkcFopGdnParams
    {
        internal uint SeqLen { get; set; }
        internal uint NumKHeads { get; set; }
        internal uint NumVHeads { get; set; }
        internal uint HeadDimK { get; set; }
        internal uint HeadDimV { get; set; }
        internal uint ConvKernel { get; set; }
        internal uint ChunkSize { get; set; }
        internal double Eps { get; set; }
        internal byte VHeadTiled { get; set; }
        internal byte UseRawGates { get; set; }
        internal byte ApplyQScale { get; set; }
        internal byte Reserved { get; set; }
    }

    internal struct IkcFopMlaParams
    {
        internal uint NumHeads { get; set; }
        internal uint KvLoraRank { get; set; }
        internal uint QkNopeDim { get; set; }
        internal uint QkRopeDim { get; set; }
        internal uint VHeadDim { get; set; }
        internal uint SeqLen { get; set; }
        internal double Scale { get; set; }
    }

    internal struct IkcFopMlaPagedParams
    {
        internal IkcFopMlaParams Base { get; set; }
        internal uint PageSize { get; set; }
        internal uint NumLogicalPages { get; set; }
        internal uint NumPhysPages { get; set; }
        internal byte EnforceTailMask { get; set; }
        internal byte Reserved0 { get; set; }
        internal byte Reserved1 { get; set; }
        internal byte Reserved2 { get; set; }
    }

    internal struct IkcFopGemma4AttnParams
    {
        internal uint LayerIdx { get; set; }
        internal uint SharedKvSrcLayer { get; set; }
        internal uint NumQHeads { get; set; }
        internal uint NumKvHeads { get; set; }
        internal uint HeadDim { get; set; }
        internal uint SwaWindow { get; set; }
        internal uint KvCapacity { get; set; }
        internal double AttnScale { get; set; }
        internal double RopeTheta { get; set; }
        internal double RopePartialFactor { get; set; }
        internal byte IsSwa { get; set; }
        internal byte ApplyRope { get; set; }
        internal byte Reserved0 { get; set; }
        internal byte Reserved1 { get; set; }
    }

    internal sealed class IkcFopGemma4KvCache
    {
        internal uint HeadDim { get; set; }
        internal uint NumKvHeads { get; set; }
        internal uint Capacity { get; set; }
        internal uint SwaWindow { get; set; }
        internal uint TotalTokens { get; set; }
        internal uint Count { get; set; }
        internal uint Head { get; set; }
        internal uint SharedKvSrcLayer { get; set; }
        internal byte IsSwa { get; set; }
        internal double[] KBuf { get; set; }
        internal double[] VBuf { get; set; }
        internal int[] PosBuf { get; set; }
    }

    internal sealed class IkcFopGemma4Ckpt
    {
        internal uint Magic { get; set; }
        internal uint HeadDim { get; set; }
        internal uint NumKvHeads { get; set; }
        internal uint Capacity { get; set; }
        internal uint SwaWindow { get; set; }
        internal uint TotalTokens { get; set; }
        internal uint Count { get; set; }
        internal uint Head { get; set; }
        internal uint SharedKvSrcLayer { get; set; }
        internal uint DataCrc32c { get; set; }
        internal byte IsSwa { get; set; }
        internal double[] KSnap { get; set; }
        internal double[] VSnap { get; set; }
        internal int[] PosSnap { get; set; }
    }

    internal struct IkcFopGemma4PleParams
    {
        internal uint HiddenDim { get; set; }
        internal uint PleDim { get; set; }
        internal double RmsEps { get; set; }
        internal byte IncludeHiddenResidual { get; set; }
        internal byte IsPleHostMapped { get; set; }
        internal byte Reserved0 { get; set; }
        internal byte Reserved1 { get; set; }
    }

    internal sealed class IkcFopLoraParams
    {
        internal uint BatchM { get; set; }
        internal uint InK { get; set; }
        internal uint Rank { get; set; }
        internal double Alpha { get; set; }
        internal uint NumAdapters { get; set; }
        internal uint NumSlices { get; set; }
        internal uint[] SliceN { get; } = new uint[I4I5I6IkcOraclesService.FopLoraMaxSlices];
        internal byte BaseIsQ4k { get; set; }
        internal byte PreserveFlashAttn { get; set; }
        internal byte Reserved0 { get; set; }
        internal byte Reserved1 { get; set; }
    }

    internal sealed class IkcFopLoopParams
    {
        internal uint NumTokens { get; set; }
        internal uint HiddenDim { get; set; }
        internal uint FfnDim { get; set; }
        internal uint NumLoops { get; set; }
        internal uint[] ReuseKvFromLoop { get; } = new uint[I4I5I6IkcOraclesService.FopLoopMaxDepth];
        internal uint[] ReuseSparseFromLoop { get; } = new uint[I4I5I6IkcOraclesService.FopLoopMaxDepth];

        internal IkcFopLoopParams()
        {
            for (int i = 0; i < ReuseKvFromLoop.Length; i++) {
                ReuseKvFromLoop[i] = I4I5I6IkcOraclesService.FopLoopNoReuse;
                ReuseSparseFromLoop[i] = I4I5I6IkcOraclesService.FopLoopNoReuse;
            }
        }
    }

    // =========================================================================
    // I5 Types (ikc_exl3_verify.h)
    // =========================================================================

    internal enum Ikc5Status
    {
        Ok = 0,
        ErrNull = -1,
        ErrInvalidArg = -2,
        ErrUnsupportedCodebook = -3,
        ErrBadBpw = -4,
        ErrBadAlign = -5,
        ErrBufferTooSmall = -6,
        ErrOverflow = -7,
        ErrOobExpert = -8,
        ErrNegExpert = -9,
        ErrDupTokenExpert = -10,
        ErrBadMagic = -11,
        ErrBadVersion = -12,
        ErrBadFormat = -13,
        ErrCrcMismatch = -14,
        ErrLayoutOverlap = -15,
        ErrNonFinite = -16,
        ErrBadFusedSlices = -17,
        ErrDstCollision = -18
    }

    internal enum Ikc5Exl3Codebook : uint
    {
        Mul1 = 0u,
        Mcg = 1u,
        ThreeInst = 2u
    }

    internal struct Ikc5Exl3Mul1Cfg
    {
        internal uint CodebookId;
        internal uint MulConst;
        internal uint StateBits;
        internal uint OutMantBits;
        internal double Scale;
        internal uint IsSyntheticDemo;
    }

    internal sealed class Ikc5Exl3FusedDesc
    {
        internal uint NumSlices { get; set; }
        internal uint TotalN { get; set; }
        internal uint AlignN { get; set; }
        internal uint[] SliceN { get; } = new uint[I4I5I6IkcOraclesService.Ikc5Exl3MaxFusedSlices];
    }

    internal sealed class Ikc5Exl3FusedLayout
    {
        internal uint[] SvhOffset { get; } = new uint[I4I5I6IkcOraclesService.Ikc5Exl3MaxFusedSlices];
        internal uint[] TileColOffset { get; } = new uint[I4I5I6IkcOraclesService.Ikc5Exl3MaxFusedSlices];
    }

    internal struct Ikc5MulMatIdDesc
    {
        internal uint NumTokens { get; set; }
        internal uint TopK { get; set; }
        internal uint NumExperts { get; set; }
        internal uint HiddenK { get; set; }
        internal uint OutN { get; set; }
        internal uint AlignK { get; set; }
        internal uint AlignN { get; set; }
        internal ulong Src2ElemStride { get; set; }
        internal ulong Src2RowStrideBytes { get; set; }
        internal ulong WeightRowStrideBytes { get; set; }
        internal ulong WeightExpertStrideBytes { get; set; }
        internal uint WeightAlignBytes { get; set; }
        internal ulong MinRowBytes { get; set; }
        internal ulong MinExpertBytes { get; set; }
        internal ulong Src2TotalBytes { get; set; }
        internal ulong WeightsTotalBytes { get; set; }
        internal byte RejectDuplicates { get; set; }
        internal byte AllowNeg1Sentinel { get; set; }
    }

    internal struct Ikc5MulMatIdReport
    {
        internal Ikc5Status Status;
        internal uint BadToken;
        internal uint BadSlot;
        internal int BadExpertId;
        internal uint DuplicateCount;
        internal uint MaskedCount;
        internal uint ActivePairs;
        internal uint UniqueExpertsUsed;
        internal ulong RequiredSrc2Bytes;
        internal ulong RequiredWeightsBytes;
    }

    internal enum Ikc5KvFormat : uint
    {
        Fp16 = 1u,
        K8v4 = 2u,
        Krq1 = 3u,
        Int4Rot = 4u
    }

    internal struct Ikc5KvPageDesc
    {
        internal uint Version;
        internal uint Format;
        internal uint Flags;
        internal uint LayerId;
        internal uint PageId;
        internal uint NumKvHeads;
        internal uint HeadDim;
        internal uint PageTokens;
        internal uint GroupSize;
        internal uint ValidTokens;
        internal uint KBits;
        internal uint VBits;
        internal uint ScaleElemBytes;
        internal uint KDataOffset;
        internal uint KScaleOffset;
        internal uint KZeroOffset;
        internal uint VDataOffset;
        internal uint VScaleOffset;
        internal uint VZeroOffset;
        internal uint PageTotalBytes;
        internal uint Reserved;
        internal uint Crc32c;
    }

    internal enum Ikc5DrafterKind : uint
    {
        DFlash2 = 1u,
        DBlaze = 2u,
        DBlazeP8 = 3u,
        Generic4Tap = 4u
    }

    internal sealed class Ikc5Draft4TapDesc
    {
        internal uint Version { get; set; }
        internal uint DrafterKind { get; set; }
        internal uint Flags { get; set; }
        internal uint TargetNumLayers { get; set; }
        internal uint[] TapLayers { get; } = new uint[4];
        internal uint HiddenDim { get; set; }
        internal uint DraftBlockSize { get; set; }
        internal uint MaxBatchGate { get; set; }
        internal uint TapDtype { get; set; }
        internal uint TapStrideBytes { get; set; }
        internal uint LmHeadVocab { get; set; }
        internal uint Lm4PleActive { get; set; }
        internal uint ConfGateX1000 { get; set; }
        internal uint Reserved { get; set; }
        internal uint Crc32c { get; set; }
    }

    internal enum Ikc5FlipClass
    {
        NoneStable = 0,
        NearTieStable = 1,
        NearTieExact = 2,
        NearTiePrecision = 3,
        QuantCollapse = 4,
        HardDivergence = 5,
        NonFinite = 6
    }

    internal struct Ikc5VerifyParityCfg
    {
        internal double AbsMarginTol { get; set; }
        internal double RelUlpMult { get; set; }
        internal uint VerifyDtype { get; set; }
        internal byte FailOnNearTieStable { get; set; }
        internal byte FailOnAnyFlip { get; set; }
    }

    internal struct Ikc5VerifyParityReport
    {
        internal Ikc5FlipClass FlipClass;
        internal byte Passed;
        internal byte ArgmaxMatch;
        internal byte Fp16CastWouldFlipOrTie;
        internal byte Bf16CastWouldFlipOrTie;
        internal uint VocabSize;
        internal uint Top1IdxRow1;
        internal uint Top2IdxRow1;
        internal uint Top1IdxRowm;
        internal uint Top2IdxRowm;
        internal double Top1ValRow1;
        internal double Top2ValRow1;
        internal double Top1ValRowm;
        internal double Top2ValRowm;
        internal double MarginRow1;
        internal double MarginRowm;
        internal double RowmGapOnRow1Top1;
        internal double PrecisionBound;
        internal double MaxAbsLogitDiff;
        internal double Top1Row1Delta;
        internal double Top1RowmDelta;
    }

    internal struct Ikc5VerifyBatchSummary
    {
        internal uint NumRows;
        internal uint FlipCount;
        internal uint NearTieCount;
        internal uint FirstFlipRow;
        internal Ikc5FlipClass WorstClass;
        internal double MinMarginRow1;
        internal double MaxAbsLogitDiff;
        internal byte Passed;
    }

    // =========================================================================
    // I6 Types (ikc_legacy_ocpmx.h)
    // =========================================================================

    internal enum IkcLoStatus
    {
        Ok = 0,
        ErrInvalidArg = -1,
        ErrUnsupported = -2,
        ErrBadAlign = -3,
        ErrBadDtype = -4,
        ErrBufferTooSmall = -5,
        ErrNanPoison = -6,
        ErrOobWrite = -7,
        ErrCrcMismatch = -8,
        ErrTolerance = -9,
        ErrOverflow = -10,
        ErrAliasing = -11,
        ErrBadPad = -12,
        ErrLayoutMismatch = -13,
        ErrBadHeader = -14,
        ErrBadMagic = -15,
        ErrBadVersion = -16,
        ErrTruncated = -17
    }

    internal enum IkcLoDtype
    {
        F32 = 0,
        F16 = 1,
        Bf16 = 2,
        F64 = 3,
        I8 = 4,
        I32 = 5,
        Fp8E4m3fn = 10,
        Fp8E4m3fnuz = 11,
        Fp8E5m2 = 12,
        Q4K = 20,
        Q50 = 21,
        Q51 = 22,
        Q6K = 23,
        Q80 = 24,
        Q81 = 25,
        Iq4Xs = 26,
        Iq4Nl = 27,
        OcpMxfp4 = 30,
        OcpMxfp8 = 31,
        Nvfp4 = 32,
        Ue8m0 = 34
    }

    internal enum IkcLoLayout
    {
        RowMajor = 0,
        ColMajor = 1,
        GgmlRaw = 2,
        SoaTile16Planar = 3,
        MxInterleave128x4 = 4
    }

    internal enum IkcLoOp
    {
        Dequant = 1,
        ScaleMinK4 = 20,
        Q4kToMlxAffine = 21,
        SoaTile16Repack = 22,
        MxInterleave128x4 = 30,
        MxDeinterleave128x4 = 31,
        MxRowShuffle128x4 = 32,
        MxPadMoeK = 33,
        MxBatched128x4 = 34
    }

    internal enum IkcLoTolProfile
    {
        ExactIntNoFma = 0,
        MlxAffineF16 = 1,
        OcpMxCpuRef = 2
    }

    internal struct IkcLoTolEnvelope
    {
        internal IkcLoTolProfile Profile;
        internal string Name;
        internal ulong MaxUlp;
        internal double MaxAbsErr;
        internal double MaxRelRms;
        internal double MinSqnrDb;
        internal byte IsModelAssumption;
    }

    internal sealed class IkcQ4kMlxAffine
    {
        internal double[] ScaleF64 { get; } = new double[8];
        internal double[] BiasF64 { get; } = new double[8];
        internal ushort[] ScaleF16 { get; } = new ushort[8];
        internal ushort[] BiasF16 { get; } = new ushort[8];
        internal byte[] Q { get; } = new byte[256];
    }

    internal sealed class IkcLoVecPackHdr
    {
        internal byte[] Magic { get; } = new byte[8];
        internal uint Version { get; set; }
        internal uint EndianTag { get; set; }
        internal uint PackId { get; set; }
        internal uint NumCases { get; set; }
        internal uint Flags { get; set; }
        internal uint HeaderCrc32c { get; set; }
        internal ulong PayloadBytes { get; set; }
        internal ulong TocOffset { get; set; }
        internal byte[] Reserved { get; } = new byte[16];
    }

    internal struct IkcLoVecCaseEntry
    {
        internal uint CaseId;
        internal uint Op;
        internal int ExpectedStatus;
        internal uint ShapeFlags;
        internal ulong DescOffset;
        internal ulong InputOffset;
        internal ulong InputBytes;
        internal ulong GoldenF64Offset;
        internal ulong GoldenF64Bytes;
        internal uint GoldenCrc32c;
        internal uint Reserved;
    }

    internal sealed class I4I5I6IkcOraclesService
    {
        // =====================================================================
        // I4 Constants (ikc_flagship_ops.h)
        // =====================================================================
        internal const uint FopPoisonU32 = 0x7FC01234u;
        internal const uint FopDirtyU32 = 0xA5A55A5Au;
        internal const int FopVecMagicBytes = 8;
        internal const uint FopVecVersion = 2u;
        internal const uint FopVecEndianTag = 0x01020304u;
        internal const uint FopVecHdrBytes = 64u;
        internal const uint FopVecCaseBytes = 64u;
        internal const uint FopVecAlignBytes = 64u;

        internal const uint FopPackGdn = 4u;
        internal const uint FopPackGemma4 = 5u;
        internal const uint FopPackLora = 6u;
        internal const uint FopPackMla = 7u;
        internal const uint FopPackLoopedCdb = 8u;

        internal const uint FopGdnVheadBlock = 128u;
        internal const uint FopMlaBlockSize = 4u;
        internal const uint FopMlaTopTokens512 = 512u;
        internal const uint FopMlaTopBlocks512 = FopMlaTopTokens512 / FopMlaBlockSize;
        internal const uint FopGemma4HdSwa = 256u;
        internal const uint FopGemma4HdGlobal = 512u;
        internal const uint FopGemma4Unshared = 0xFFFFFFFFu;
        internal const uint FopG4CkptMagic = 0x4734434Bu;
        internal const uint FopLoraNoAdapter = 0xFFFFFFFFu;
        internal const int FopLoraMaxSlices = 3;
        internal const uint FopLoopNoReuse = 0xFFFFFFFFu;
        internal const int FopLoopMaxDepth = 16;
        internal const int FopQ4kSuperblockElems = 256;
        internal const int FopQ4kSuperblockBytes = 144;

        // =====================================================================
        // I5 Constants (ikc_exl3_verify.h)
        // =====================================================================
        internal const int Ikc5WhtN = 128;
        internal const uint Ikc5WhtStages = 7u;
        internal const ulong Ikc5InvSqrt128Bits = 0x3fb6a09e667f3bccUL;

        internal const uint Ikc5Exl3TileSide = 16u;
        internal const int Ikc5Exl3TileElems = 256;
        internal const uint Ikc5Exl3MinIntBpw = 2u;
        internal const uint Ikc5Exl3MaxIntBpw = 8u;
        internal const uint Ikc5Exl3MinBpwX100 = 150u;
        internal const uint Ikc5Exl3MaxBpwX100 = 800u;
        internal const int Ikc5Exl3MaxFusedSlices = 3;

        internal const uint Ikc5Exl3SynthMul1Const = 0x9E3779B1u;
        internal const uint Ikc5Exl3SynthStateBits = 16u;
        internal const uint Ikc5Exl3SynthMantBits = 12u;
        internal const ulong Ikc5Exl3SynthScaleBits = 0x3f40000000000000UL;

        internal const int Ikc5KvPageWireBytes = 96;
        internal const uint Ikc5KvPageVersion = 1u;
        internal const int Ikc5Draft4TapWireBytes = 80;
        internal const uint Ikc5Draft4TapVersion = 1u;

        internal const uint Ikc5DtypeFp16 = 1u;
        internal const uint Ikc5DtypeBf16 = 2u;
        internal const uint Ikc5DtypeFp32 = 3u;

        internal const uint Ikc5KvMaxHeadDim = 2048u;
        internal const uint Ikc5KvMaxPageTokens = 4096u;
        internal const uint Ikc5KvMaxHeads = 512u;
        internal const uint Ikc5DraftMaxBlockSize = 16u;
        internal const uint Ikc5DraftMaxBatchGate = 64u;
        internal const uint Ikc5DraftMaxLayers = 1024u;

        internal const uint Ikc5KvFlagKScales = 1u << 0;
        internal const uint Ikc5KvFlagKZeros = 1u << 1;
        internal const uint Ikc5KvFlagVScales = 1u << 2;
        internal const uint Ikc5KvFlagVZeros = 1u << 3;
        internal const uint Ikc5KvFlagHadamardRot = 1u << 4;
        internal const uint Ikc5KvFlagPreRopeMean = 1u << 5;
        internal const uint Ikc5KvFlagKeepL0Fp16 = 1u << 6;
        internal const uint Ikc5KvFlagCowPrefix = 1u << 7;
        internal const uint Ikc5KvFlagKnownMask = 0xFFu;

        internal const uint Ikc5DraftFlagOwnLmHead = 1u << 0;
        internal const uint Ikc5DraftFlagSharedKvBorrow = 1u << 1;
        internal const uint Ikc5DraftFlagSharedIdxBorrow = 1u << 2;
        internal const uint Ikc5DraftFlagMoeTarget = 1u << 3;
        internal const uint Ikc5DraftFlagConfHead = 1u << 4;
        internal const uint Ikc5DraftFlagKnownMask = 0x1Fu;

        internal const uint Ikc5DraftWarnLm4PleDflash2 = 1u << 0;
        internal const uint Ikc5DraftWarnMoeTreeFanout = 1u << 1;
        internal const uint Ikc5DraftWarnHighBatchGate = 1u << 2;

        // =====================================================================
        // I6 Constants (ikc_legacy_ocpmx.h)
        // =====================================================================
        internal const int LoVecMagicBytes = 8;
        internal const uint LoVecVersion = 2u;
        internal const uint LoVecEndianTag = 0x01020304u;
        internal const uint LoVecHdrBytes = 64u;
        internal const uint LoVecEntryBytes = 64u;
        internal const uint LoPackIdQGgufLegacy = 2u;
        internal const uint LoPackIdOcpMx = 3u;

        internal const uint LoQ4kBlockElems = 256u;
        internal const uint LoQ4kBlockBytes = 144u;
        internal const uint LoQ50BlockElems = 32u;
        internal const uint LoQ50BlockBytes = 22u;
        internal const uint LoQ51BlockElems = 32u;
        internal const uint LoQ51BlockBytes = 24u;
        internal const uint LoQ6kBlockElems = 256u;
        internal const uint LoQ6kBlockBytes = 210u;
        internal const uint LoQ80BlockElems = 32u;
        internal const uint LoQ80BlockBytes = 34u;
        internal const uint LoQ81BlockElems = 32u;
        internal const uint LoQ81BlockBytes = 36u;
        internal const uint LoIq4nlBlockElems = 32u;
        internal const uint LoIq4nlBlockBytes = 18u;

        internal const uint LoSoaTile16Rows = 16u;
        internal const uint LoMxBlockElems = 32u;
        internal const uint LoMxfp4PackedBytes = 16u;
        internal const uint LoMxfp4BlockBytes = 17u;
        internal const uint LoMxfp8BlockBytes = 33u;
        internal const uint LoNvfp4GroupElems = 16u;
        internal const uint LoNvfp4PackedBytes = 8u;
        internal const uint LoNvfp4BlockBytes = 9u;

        internal const uint LoMxTileM = 128u;
        internal const uint LoMxTileK = 4u;
        internal const uint LoMxAtomOuterM = 32u;
        internal const uint LoMxAtomInnerM = 4u;
        internal const uint LoMxAtomInnerK = 4u;
        internal const uint LoMxTileBytes = 512u;

        internal const int LoUe8m0Bias = 127;
        internal const byte LoUe8m0Nan = 0xFF;

        internal const uint LoSoaTileFlagStrictZeroPad = 1u << 0;
        internal const uint LoMxFlagRequireAlignedRows = 1u << 0;
        internal const uint LoMxFlagRequireAlignedK4 = 1u << 1;
        internal const uint LoMxFlagAllowNanScale = 1u << 2;
        internal const uint LoMxFlagStrictZeroPad = 1u << 3;
        internal const uint LoMxFlagAllowNonFiniteOut = 1u << 4;
        internal const uint LoMxFlagUseUe8m0Domain = 1u << 5;
        internal const uint LoMxFlagUseE4m3fnDomain = 1u << 6;

        internal static readonly sbyte[] KvaluesIq4nl = {
            -127, -104, -83, -65, -49, -35, -22, -10,
               1,   13,  25,  38,  53,  69,  89, 113
        };

        static readonly byte[] VecMagic = { (byte)'I', (byte)'K', (byte)'C', (byte)'V', (byte)'E', (byte)'C', (byte)'2', 0 };
        static readonly byte[] KvPageMagic = { (byte)'I', (byte)'K', (byte)'C', (byte)'K', (byte)'V', (byte)'P', (byte)'1', 0 };
        static readonly byte[] Draft4TapMagic = { (byte)'I', (byte)'K', (byte)'C', (byte)'D', (byte)'4', (byte)'T', (byte)'1', 0 };

        static readonly ulong[] E2m1F64Bits = {
            0x0000000000000000UL, 0x3FE0000000000000UL, 0x3FF0000000000000UL, 0x3FF8000000000000UL,
            0x4000000000000000UL, 0x4008000000000000UL, 0x4010000000000000UL, 0x4018000000000000UL,
            0x8000000000000000UL, 0xBFE0000000000000UL, 0xBFF0000000000000UL, 0xBFF8000000000000UL,
            0xC000000000000000UL, 0xC008000000000000UL, 0xC010000000000000UL, 0xC018000000000000UL
        };

        static readonly uint[] E2m1F32Bits = {
            0x00000000u, 0x3F000000u, 0x3F800000u, 0x3FC00000u,
            0x40000000u, 0x40400000u, 0x40800000u, 0x40C00000u,
            0x80000000u, 0xBF000000u, 0xBF800000u, 0xBFC00000u,
            0xC0000000u, 0xC0400000u, 0xC0800000u, 0xC0C00000u
        };

        // =====================================================================
        // Shared Bit, Math, LE & CRC-32C Helpers
        // =====================================================================

        internal static ulong F64ToU64(double x)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
        }

        internal static double U64ToF64(ulong u)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)u));
        }

        internal static uint F32ToU32(float x)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(x), 0);
        }

        internal static float U32ToF32(uint u)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(u), 0);
        }

        internal static bool IsFiniteF64(double x)
        {
            return (F64ToU64(x) & 0x7FF0000000000000UL) != 0x7FF0000000000000UL;
        }

        internal static bool IsFiniteF32(float x)
        {
            return (F32ToU32(x) & 0x7F800000u) != 0x7F800000u;
        }

        internal static double AbsF64(double x)
        {
            return U64ToF64(F64ToU64(x) & 0x7FFFFFFFFFFFFFFFUL);
        }

        internal static double MacF64(double acc, double a, double b)
        {
            double prod = a * b;
            return acc + prod;
        }

        static double QnanF64() { return U64ToF64(0x7FF8000000000000UL); }
        static double PinfF64() { return U64ToF64(0x7FF0000000000000UL); }

        static double LdexpPow2F64(double x, int k)
        {
            double res = x;
            int rem = k;
            while (rem > 1000) {
                res *= U64ToF64(((ulong)(1023 + 1000)) << 52);
                rem -= 1000;
            }
            while (rem < -1000) {
                res *= U64ToF64(((ulong)(1023 - 1000)) << 52);
                rem += 1000;
            }
            if (rem >= -1022 && rem <= 1023) {
                res *= U64ToF64(((ulong)(1023 + rem)) << 52);
            } else {
                int half = rem / 2;
                res *= U64ToF64(((ulong)(1023 + half)) << 52);
                res *= U64ToF64(((ulong)(1023 + (rem - half))) << 52);
            }
            return res;
        }

        static double FloorF64(double x)
        {
            if (!IsFiniteF64(x)) return x;
            if (x >= 4503599627370496.0 || x <= -4503599627370496.0) return x;
            long i = (long)x;
            if ((double)i > x) i -= 1;
            return (double)i;
        }

        internal static double SqrtF64(double x)
        {
            ulong ix = F64ToU64(x);
            ulong sign = ix >> 63;
            int expRaw = (int)((ix >> 52) & 0x7FFu);
            ulong sig = ix & 0x000FFFFFFFFFFFFFUL;

            if (expRaw == 0x7FF) {
                if (sig != 0UL) return QnanF64();
                return sign != 0UL ? QnanF64() : x;
            }
            if (expRaw == 0 && sig == 0UL) return x;
            if (sign != 0UL) return QnanF64();

            int e;
            if (expRaw == 0) {
                e = -1022;
                while ((sig & 0x0010000000000000UL) == 0UL) { sig <<= 1; e--; }
            } else {
                e = expRaw - 1023;
                sig |= 0x0010000000000000UL;
            }
            if ((e & 1) != 0) { sig <<= 1; e--; }
            int outExp = (e / 2) + 1023;

            ulong q = 0UL, s = 0UL, r = 0x0020000000000000UL;
            ulong rem = sig << 1;
            while (r != 0UL) {
                ulong t = s + r;
                if (t <= rem) { s = t + r; rem -= t; q += r; }
                rem <<= 1;
                r >>= 1;
            }
            ulong mant = q >> 1;
            if ((q & 1UL) != 0UL && (rem != 0UL || (mant & 1UL) != 0UL)) mant++;
            if (mant == 0x0020000000000000UL) { mant = 0x0010000000000000UL; outExp++; }
            return U64ToF64(((ulong)outExp << 52) | (mant & 0x000FFFFFFFFFFFFFUL));
        }

        internal static double ExpF64(double x)
        {
            const double invLn2 = 1.44269504088896340736;
            const double ln2Hi = 0.69314718036912381649;
            const double ln2Lo = 1.90821492927058770002e-10;
            if (!IsFiniteF64(x)) {
                if (F64ToU64(x) == 0xFFF0000000000000UL) return 0.0;
                return x;
            }
            if (x > 709.78271289338397) return PinfF64();
            if (x < -745.13321910194122) return 0.0;
            double kf = FloorF64(x * invLn2 + 0.5);
            int k = (int)kf;
            double r = (x - kf * ln2Hi) - kf * ln2Lo;
            double p = 1.0;
            for (int n = 14; n >= 1; n--) p = 1.0 + p * (r / n);
            return LdexpPow2F64(p, k);
        }

        internal static double LnF64(double x)
        {
            const double ln2Hi = 0.69314718036912381649;
            const double ln2Lo = 1.90821492927058770002e-10;
            const double sqrt2 = 1.41421356237309504880;
            ulong ix = F64ToU64(x);
            ulong sign = ix >> 63;
            int expRaw = (int)((ix >> 52) & 0x7FFu);
            ulong sig = ix & 0x000FFFFFFFFFFFFFUL;
            if (expRaw == 0x7FF) {
                if (sig != 0UL) return QnanF64();
                return sign != 0UL ? QnanF64() : x;
            }
            if (expRaw == 0 && sig == 0UL) return U64ToF64(0xFFF0000000000000UL);
            if (sign != 0UL) return QnanF64();

            int e;
            if (expRaw == 0) {
                e = -1022;
                while ((sig & 0x0010000000000000UL) == 0UL) { sig <<= 1; e--; }
            } else {
                e = expRaw - 1023;
                sig |= 0x0010000000000000UL;
            }
            double m = U64ToF64((1023UL << 52) | (sig & 0x000FFFFFFFFFFFFFUL));
            if (m > sqrt2) { m *= 0.5; e++; }
            double t = (m - 1.0) / (m + 1.0);
            double t2 = t * t;
            double term = 1.0, sum = 1.0;
            for (int k = 1; k <= 12; k++) { term *= t2; sum += term / (2 * k + 1); }
            return (e * ln2Hi) + (e * ln2Lo + 2.0 * t * sum);
        }

        static void SinCosReduced(double x, out double outSin, out double outCos)
        {
            const double invPio2 = 0.63661977236758134308;
            const double pio21 = 1.57079632673412561417;
            const double pio22 = 6.07710050630396597660e-11;
            const double pio23 = 2.02226624879595063154e-21;
            if (!IsFiniteF64(x) || AbsF64(x) > 1.0e9) {
                outSin = QnanF64();
                outCos = QnanF64();
                return;
            }
            double qf = FloorF64(x * invPio2 + 0.5);
            long q = (long)qf;
            double r = ((x - qf * pio21) - qf * pio22) - qf * pio23;
            double r2 = r * r;
            double s = 1.0;
            s = 1.0 - r2 * s / (16.0 * 17.0);
            s = 1.0 - r2 * s / (14.0 * 15.0);
            s = 1.0 - r2 * s / (12.0 * 13.0);
            s = 1.0 - r2 * s / (10.0 * 11.0);
            s = 1.0 - r2 * s / (8.0 * 9.0);
            s = 1.0 - r2 * s / (6.0 * 7.0);
            s = 1.0 - r2 * s / (4.0 * 5.0);
            s = 1.0 - r2 * s / (2.0 * 3.0);
            s *= r;
            double c = 1.0;
            c = 1.0 - r2 * c / (15.0 * 16.0);
            c = 1.0 - r2 * c / (13.0 * 14.0);
            c = 1.0 - r2 * c / (11.0 * 12.0);
            c = 1.0 - r2 * c / (9.0 * 10.0);
            c = 1.0 - r2 * c / (7.0 * 8.0);
            c = 1.0 - r2 * c / (5.0 * 6.0);
            c = 1.0 - r2 * c / (3.0 * 4.0);
            c = 1.0 - r2 * c / (1.0 * 2.0);
            switch ((int)(q & 3)) {
                case 0: outSin = s; outCos = c; break;
                case 1: outSin = c; outCos = -s; break;
                case 2: outSin = -s; outCos = -c; break;
                default: outSin = -c; outCos = s; break;
            }
        }

        internal static double SinF64(double x) { double s, c; SinCosReduced(x, out s, out c); return s; }
        internal static double CosF64(double x) { double s, c; SinCosReduced(x, out s, out c); return c; }

        internal static double SigmoidF64(double x)
        {
            if (!IsFiniteF64(x)) return QnanF64();
            if (x >= 40.0) return 1.0;
            if (x <= -745.0) return 0.0;
            if (x >= 0.0) return 1.0 / (1.0 + ExpF64(-x));
            double e = ExpF64(x);
            return e / (1.0 + e);
        }

        internal static double SiluF64(double x)
        {
            if (!IsFiniteF64(x)) return QnanF64();
            if (x >= 40.0) return x;
            if (x <= -745.0) return 0.0;
            return x * SigmoidF64(x);
        }

        internal static uint Crc32c(uint seed, byte[] data, int offset, int length)
        {
            if (data == null && length > 0) return seed;
            uint crc = ~seed;
            for (int i = 0; i < length; i++) {
                crc ^= data[offset + i];
                for (int b = 0; b < 8; b++) {
                    uint mask = unchecked(0u - (crc & 1u));
                    crc = (crc >> 1) ^ (0x82F63B78u & mask);
                }
            }
            return ~crc;
        }

        static uint Crc32cDoubles(uint seed, double[] data, int count)
        {
            var buf = new byte[count * 8];
            Buffer.BlockCopy(data, 0, buf, 0, buf.Length);
            return Crc32c(seed, buf, 0, buf.Length);
        }

        static uint Crc32cInts(uint seed, int[] data, int count)
        {
            var buf = new byte[count * 4];
            Buffer.BlockCopy(data, 0, buf, 0, buf.Length);
            return Crc32c(seed, buf, 0, buf.Length);
        }

        static ushort RdU16Le(byte[] p, int off) { return (ushort)(p[off] | (p[off + 1] << 8)); }
        static uint RdU32Le(byte[] p, int off) { return (uint)p[off] | ((uint)p[off + 1] << 8) | ((uint)p[off + 2] << 16) | ((uint)p[off + 3] << 24); }
        static int RdI32Le(byte[] p, int off) { return unchecked((int)RdU32Le(p, off)); }
        static ulong RdU64Le(byte[] p, int off) { return (ulong)RdU32Le(p, off) | ((ulong)RdU32Le(p, off + 4) << 32); }

        static void WrU16Le(byte[] p, int off, ushort v) { p[off] = (byte)(v & 0xFFu); p[off + 1] = (byte)((v >> 8) & 0xFFu); }
        static void WrU32Le(byte[] p, int off, uint v) { p[off] = (byte)(v & 0xFFu); p[off + 1] = (byte)((v >> 8) & 0xFFu); p[off + 2] = (byte)((v >> 16) & 0xFFu); p[off + 3] = (byte)((v >> 24) & 0xFFu); }
        static void WrI32Le(byte[] p, int off, int v) { WrU32Le(p, off, unchecked((uint)v)); }
        static void WrU64Le(byte[] p, int off, ulong v) { WrU32Le(p, off, (uint)(v & 0xFFFFFFFFUL)); WrU32Le(p, off + 4, (uint)(v >> 32)); }

        static bool MulU64Ovf(ulong a, ulong b, out ulong r)
        {
            if (a == 0UL || b == 0UL) { r = 0UL; return false; }
            if (a > ulong.MaxValue / b) { r = 0UL; return true; }
            r = a * b;
            return false;
        }

        static bool AddU64Ovf(ulong a, ulong b, out ulong r)
        {
            if (b > ulong.MaxValue - a) { r = 0UL; return true; }
            r = a + b;
            return false;
        }

        static bool CheckFiniteF64(double[] arr, int count)
        {
            if (arr == null || arr.Length < count) return false;
            for (int i = 0; i < count; i++) if (!IsFiniteF64(arr[i])) return false;
            return true;
        }

        static bool IsPow2U32(uint v) { return v != 0u && (v & (v - 1u)) == 0u; }

        static uint Popcount32(uint x)
        {
            uint c = 0u;
            while (x != 0u) { x &= x - 1u; c++; }
            return c;
        }

        static bool MagicEq8(byte[] a, byte[] b)
        {
            for (int i = 0; i < 8; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Exact IEEE-754 binary16 / BF16 codecs
        internal static bool Fp16IsFinite(ushort h) { return (h & 0x7C00u) != 0x7C00u; }

        internal static double Fp16ToF64(ushort h)
        {
            ulong sign = (ulong)(h & 0x8000u) << 48;
            uint exp = ((uint)h >> 10) & 0x1Fu;
            uint mant = (uint)h & 0x03FFu;
            if (exp == 0u) {
                if (mant == 0u) return U64ToF64(sign);
                ulong e = 1009UL;
                while ((mant & 0x0400u) == 0u) { mant <<= 1; e--; }
                mant &= 0x03FFu;
                return U64ToF64(sign | (e << 52) | ((ulong)mant << 42));
            }
            if (exp == 31u) {
                if (mant == 0u) return U64ToF64(sign | 0x7FF0000000000000UL);
                return U64ToF64(sign | 0x7FF8000000000000UL | ((ulong)mant << 42));
            }
            return U64ToF64(sign | ((ulong)(exp + 1008u) << 52) | ((ulong)mant << 42));
        }

        internal static float Fp16ToF32(ushort h)
        {
            uint sign = (uint)(h & 0x8000u) << 16;
            uint exp = ((uint)h >> 10) & 0x1Fu;
            uint mant = (uint)h & 0x03FFu;
            if (exp == 0u) {
                if (mant == 0u) return U32ToF32(sign);
                uint e = 113u;
                while ((mant & 0x0400u) == 0u) { mant <<= 1; e--; }
                mant &= 0x03FFu;
                return U32ToF32(sign | (e << 23) | (mant << 13));
            }
            if (exp == 31u) {
                if (mant == 0u) return U32ToF32(sign | 0x7F800000u);
                return U32ToF32(sign | 0x7FC00000u | (mant << 13));
            }
            return U32ToF32(sign | ((exp + 112u) << 23) | (mant << 13));
        }

        internal static ushort F32ToFp16Rne(float f)
        {
            uint u = F32ToU32(f);
            ushort sign = (ushort)((u >> 16) & 0x8000u);
            uint exp = (u >> 23) & 0xFFu;
            uint mant = u & 0x007FFFFFu;
            if (exp == 255u) return (ushort)(sign | (mant != 0u ? 0x7E00u : 0x7C00u));
            if (exp == 0u) return sign;
            int e16 = (int)exp - 127 + 15;
            if (e16 >= 31) return (ushort)(sign | 0x7C00u);
            if (e16 <= 0) {
                if (e16 < -10) return sign;
                uint sig = mant | 0x00800000u;
                int shift = 14 - e16;
                uint q = sig >> shift;
                uint rem = sig & ((1u << shift) - 1u);
                uint half = 1u << (shift - 1);
                if (rem > half || (rem == half && (q & 1u) != 0u)) q++;
                return (ushort)(sign | (ushort)q);
            }
            uint qn = mant >> 13;
            uint remn = mant & 0x1FFFu;
            if (remn > 0x1000u || (remn == 0x1000u && (qn & 1u) != 0u)) {
                qn++;
                if (qn == 0x0400u) {
                    qn = 0u;
                    e16++;
                    if (e16 >= 31) return (ushort)(sign | 0x7C00u);
                }
            }
            return (ushort)(sign | ((ushort)e16 << 10) | (ushort)qn);
        }

        internal static ushort F64ToFp16Rne(double d)
        {
            ulong u = F64ToU64(d);
            ushort sign = (ushort)((u >> 48) & 0x8000u);
            ulong exp = (u >> 52) & 0x7FFUL;
            ulong mant = u & 0x000FFFFFFFFFFFFFUL;
            if (exp == 2047UL) return (ushort)(sign | (mant != 0UL ? 0x7E00u : 0x7C00u));
            if (exp == 0UL) return sign;
            long e16 = (long)exp - 1023 + 15;
            if (e16 >= 31) return (ushort)(sign | 0x7C00u);
            if (e16 <= 0) {
                if (e16 < -10) return sign;
                ulong sig = mant | 0x0010000000000000UL;
                int shift = (int)(43 - e16);
                ulong q = sig >> shift;
                ulong rem = sig & ((1UL << shift) - 1UL);
                ulong half = 1UL << (shift - 1);
                if (rem > half || (rem == half && (q & 1UL) != 0UL)) q++;
                return (ushort)(sign | (ushort)q);
            }
            ulong qn = mant >> 42;
            ulong remn = mant & 0x000003FFFFFFFFFFUL;
            const ulong halfn = 0x0000020000000000UL;
            if (remn > halfn || (remn == halfn && (qn & 1UL) != 0UL)) {
                qn++;
                if (qn == 0x0400UL) {
                    qn = 0UL;
                    e16++;
                    if (e16 >= 31) return (ushort)(sign | 0x7C00u);
                }
            }
            return (ushort)(sign | ((ushort)e16 << 10) | (ushort)qn);
        }

        internal static ushort F32ToBf16RneBits(float v, out byte outGt32768)
        {
            uint bits = F32ToU32(v);
            uint absBits = bits & 0x7FFFFFFFu;
            bool isNanOrInf = (absBits & 0x7F800000u) == 0x7F800000u;
            outGt32768 = (!isNanOrInf && absBits > 0x47000000u) ? (byte)1 : (byte)0;
            if (isNanOrInf && (absBits & 0x007FFFFFu) != 0u) return (ushort)((bits >> 16) | 0x0040u);
            uint roundBias = 0x7FFFu + ((bits >> 16) & 1u);
            return (ushort)((bits + roundBias) >> 16);
        }

        internal static double Bf16BitsToF64(ushort b)
        {
            return U32ToF32((uint)b << 16);
        }

        // =====================================================================
        // I4: Flagship Ops (ikc_flagship_ops.c)
        // =====================================================================

        internal static string FopStatusStr(IkcFopStatus st)
        {
            switch (st) {
                case IkcFopStatus.Ok: return "IKC_FOP_OK";
                case IkcFopStatus.ErrNullPtr: return "IKC_FOP_ERR_NULL_PTR";
                case IkcFopStatus.ErrInvalidArg: return "IKC_FOP_ERR_INVALID_ARG";
                case IkcFopStatus.ErrBadShape: return "IKC_FOP_ERR_BAD_SHAPE";
                case IkcFopStatus.ErrBadAlign: return "IKC_FOP_ERR_BAD_ALIGN";
                case IkcFopStatus.ErrOverflow: return "IKC_FOP_ERR_OVERFLOW";
                case IkcFopStatus.ErrBufferTooSmall: return "IKC_FOP_ERR_BUFFER_TOO_SMALL";
                case IkcFopStatus.ErrNonFinite: return "IKC_FOP_ERR_NONFINITE";
                case IkcFopStatus.ErrPoisonLeak: return "IKC_FOP_ERR_POISON_LEAK";
                case IkcFopStatus.ErrOobIndex: return "IKC_FOP_ERR_OOB_INDEX";
                case IkcFopStatus.ErrCrcMismatch: return "IKC_FOP_ERR_CRC_MISMATCH";
                case IkcFopStatus.ErrTolerance: return "IKC_FOP_ERR_TOLERANCE";
                case IkcFopStatus.ErrContractViolation: return "IKC_FOP_ERR_CONTRACT_VIOLATION";
                case IkcFopStatus.ErrBadMagic: return "IKC_FOP_ERR_BAD_MAGIC";
                case IkcFopStatus.ErrBadVersion: return "IKC_FOP_ERR_BAD_VERSION";
                case IkcFopStatus.ErrBadDtype: return "IKC_FOP_ERR_BAD_DTYPE";
                case IkcFopStatus.ErrCkptMismatch: return "IKC_FOP_ERR_CKPT_MISMATCH";
                case IkcFopStatus.ErrAliasing: return "IKC_FOP_ERR_ALIASING";
                default: return "IKC_FOP_ERR_UNKNOWN";
            }
        }

        static ulong UlpDiffF64(double a, double b)
        {
            ulong ua = F64ToU64(a);
            ulong ub = F64ToU64(b);
            if ((ua & 0x7FFFFFFFFFFFFFFFUL) == 0UL && (ub & 0x7FFFFFFFFFFFFFFFUL) == 0UL) return 0UL;
            ulong oa = (ua & 0x8000000000000000UL) != 0UL ? ~ua : (ua | 0x8000000000000000UL);
            ulong ob = (ub & 0x8000000000000000UL) != 0UL ? ~ub : (ub | 0x8000000000000000UL);
            return oa >= ob ? oa - ob : ob - oa;
        }

        static ulong UlpDiffF32(float a, float b)
        {
            uint ua = F32ToU32(a);
            uint ub = F32ToU32(b);
            if ((ua & 0x7FFFFFFFu) == 0u && (ub & 0x7FFFFFFFu) == 0u) return 0UL;
            uint oa = (ua & 0x80000000u) != 0u ? ~ua : (ua | 0x80000000u);
            uint ob = (ub & 0x80000000u) != 0u ? ~ub : (ub | 0x80000000u);
            return oa >= ob ? (ulong)(oa - ob) : (ulong)(ob - oa);
        }

        static double ComputeSqnrDb(double sumRef2, double sumErr2)
        {
            const double ln10 = 2.30258509299404568402;
            if (sumErr2 == 0.0) return 300.0;
            if (sumRef2 == 0.0) return -300.0;
            return 10.0 * (LnF64(sumRef2 / sumErr2) / ln10);
        }

        internal static IkcFopStatus FopCompareF64VsF64(double[] refF64, double[] candF64, int n, double maxAbsTol, double maxRelRmsTol, out IkcFopCmpMetrics metrics)
        {
            metrics = default(IkcFopCmpMetrics);
            if (refF64 == null || candF64 == null) return IkcFopStatus.ErrNullPtr;
            if (n <= 0 || refF64.Length < n || candF64.Length < n || !IsFiniteF64(maxAbsTol) || maxAbsTol < 0.0 || !IsFiniteF64(maxRelRmsTol) || maxRelRmsTol < 0.0)
                return IkcFopStatus.ErrInvalidArg;
            double maxAbs = 0.0, maxRel = 0.0, sumErr2 = 0.0, sumRef2 = 0.0;
            ulong maxUlp = 0UL;
            int firstBad = int.MaxValue;
            uint badCount = 0u;
            byte bitExact = 1;
            for (int i = 0; i < n; i++) {
                double r = refF64[i], c = candF64[i];
                if (!IsFiniteF64(r) || !IsFiniteF64(c)) return IkcFopStatus.ErrNonFinite;
                if (F64ToU64(r) != F64ToU64(c)) bitExact = 0;
                double diff = AbsF64(c - r);
                ulong ulp = UlpDiffF64(r, c);
                if (ulp > maxUlp) maxUlp = ulp;
                if (diff > maxAbs) maxAbs = diff;
                if (diff > maxAbsTol) { if (firstBad == int.MaxValue) firstBad = i; badCount++; }
                double rel = AbsF64(r) > 0.0 ? diff / AbsF64(r) : diff;
                if (rel > maxRel) maxRel = rel;
                sumErr2 = MacF64(sumErr2, diff, diff);
                sumRef2 = MacF64(sumRef2, r, r);
            }
            double rmsErr = SqrtF64(sumErr2 / n);
            double rmsRef = SqrtF64(sumRef2 / n);
            double relRms = rmsRef > 1.0e-30 ? rmsErr / rmsRef : rmsErr;
            bool pass = badCount == 0u && relRms <= maxRelRmsTol;
            metrics = new IkcFopCmpMetrics {
                MaxAbs = maxAbs, MaxRel = maxRel, RmsErr = rmsErr, RmsRef = rmsRef, RelRms = relRms,
                SqnrDb = ComputeSqnrDb(sumRef2, sumErr2), MaxUlp = maxUlp,
                FirstBadIdx = firstBad, BadCount = badCount, BitExact = bitExact, Passed = pass ? (byte)1 : (byte)0
            };
            return pass ? IkcFopStatus.Ok : IkcFopStatus.ErrTolerance;
        }

        internal static IkcFopStatus FopCompareExactBitF64(double[] refF64, double[] candF64, int n, out IkcFopCmpMetrics metrics)
        {
            IkcFopStatus st = FopCompareF64VsF64(refF64, candF64, n, 0.0, 0.0, out metrics);
            if (st != IkcFopStatus.Ok) return st;
            if (metrics.BitExact == 0) {
                metrics.Passed = 0;
                for (int i = 0; i < n; i++) {
                    if (F64ToU64(refF64[i]) != F64ToU64(candF64[i])) {
                        if (metrics.FirstBadIdx == int.MaxValue) metrics.FirstBadIdx = i;
                        metrics.BadCount++;
                    }
                }
                return IkcFopStatus.ErrTolerance;
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus FopCompareF32VsF64(double[] refF64, float[] candF32, int n, ulong maxUlpTol, double maxAbsTol, double maxRelRmsTol, double minSqnrDb, out IkcFopCmpMetrics metrics)
        {
            metrics = default(IkcFopCmpMetrics);
            if (refF64 == null || candF32 == null) return IkcFopStatus.ErrNullPtr;
            if (n <= 0 || refF64.Length < n || candF32.Length < n || !IsFiniteF64(maxAbsTol) || maxAbsTol < 0.0 || !IsFiniteF64(maxRelRmsTol) || maxRelRmsTol < 0.0 || !IsFiniteF64(minSqnrDb))
                return IkcFopStatus.ErrInvalidArg;
            double maxAbs = 0.0, maxRel = 0.0, sumErr2 = 0.0, sumRef2 = 0.0;
            ulong maxUlp = 0UL;
            int firstBad = int.MaxValue;
            uint badCount = 0u;
            byte bitExact = 1;
            for (int i = 0; i < n; i++) {
                double r = refF64[i];
                float rf = (float)r;
                float cf = candF32[i];
                if (!IsFiniteF64(r) || !IsFiniteF32(cf)) return IkcFopStatus.ErrNonFinite;
                ulong ulp = UlpDiffF32(rf, cf);
                if (F32ToU32(rf) != F32ToU32(cf)) bitExact = 0;
                if (ulp > maxUlp) maxUlp = ulp;
                double diff = AbsF64((double)cf - r);
                if (diff > maxAbs) maxAbs = diff;
                if (ulp > maxUlpTol || diff > maxAbsTol) { if (firstBad == int.MaxValue) firstBad = i; badCount++; }
                double rel = AbsF64(r) > 0.0 ? diff / AbsF64(r) : diff;
                if (rel > maxRel) maxRel = rel;
                sumErr2 = MacF64(sumErr2, diff, diff);
                sumRef2 = MacF64(sumRef2, r, r);
            }
            double rmsErr = SqrtF64(sumErr2 / n);
            double rmsRef = SqrtF64(sumRef2 / n);
            double relRms = rmsRef > 1.0e-30 ? rmsErr / rmsRef : rmsErr;
            double sqnr = ComputeSqnrDb(sumRef2, sumErr2);
            bool pass = badCount == 0u && relRms <= maxRelRmsTol && (rmsRef <= 1.0e-12 || sqnr >= minSqnrDb);
            metrics = new IkcFopCmpMetrics {
                MaxAbs = maxAbs, MaxRel = maxRel, RmsErr = rmsErr, RmsRef = rmsRef, RelRms = relRms,
                SqnrDb = sqnr, MaxUlp = maxUlp, FirstBadIdx = firstBad, BadCount = badCount,
                BitExact = bitExact, Passed = pass ? (byte)1 : (byte)0
            };
            return pass ? IkcFopStatus.Ok : IkcFopStatus.ErrTolerance;
        }

        internal static void FopPoisonFillU32(byte[] buf, uint sentinelU32)
        {
            if (buf == null) return;
            for (int i = 0; i < buf.Length; i++) buf[i] = (byte)((sentinelU32 >> ((i & 3) * 8)) & 0xFFu);
        }

        internal static IkcFopStatus FopPoisonCheckWords(uint[] words, int count, uint sentinelU32, out int corruptedIdx)
        {
            corruptedIdx = -1;
            if (words == null) return IkcFopStatus.ErrNullPtr;
            for (int i = 0; i < count; i++) {
                if (words[i] != sentinelU32) { corruptedIdx = i; return IkcFopStatus.ErrPoisonLeak; }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus FopVecEncodeHdr(IkcFopVecHdr hdr, byte[] out64)
        {
            if (hdr == null || out64 == null || out64.Length < (int)FopVecHdrBytes) return IkcFopStatus.ErrNullPtr;
            Buffer.BlockCopy(VecMagic, 0, out64, 0, 8);
            WrU32Le(out64, 8, FopVecVersion);
            WrU32Le(out64, 12, FopVecEndianTag);
            WrU32Le(out64, 16, hdr.PackId);
            WrU32Le(out64, 20, hdr.NumCases);
            WrU32Le(out64, 24, hdr.Flags);
            WrU32Le(out64, 28, 0u);
            WrU64Le(out64, 32, hdr.PayloadBytes);
            WrU64Le(out64, 40, hdr.TocOffset);
            Array.Clear(out64, 48, 16);
            uint crc = Crc32c(0u, out64, 0, (int)FopVecHdrBytes);
            WrU32Le(out64, 28, crc);
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus FopVecEncodeCase(IkcFopVecCase entry, byte[] out64)
        {
            if (out64 == null || out64.Length < (int)FopVecCaseBytes) return IkcFopStatus.ErrNullPtr;
            WrU32Le(out64, 0, entry.CaseId);
            WrU32Le(out64, 4, entry.Op);
            WrI32Le(out64, 8, entry.ExpectedStatus);
            WrU32Le(out64, 12, entry.ShapeFlags);
            WrU64Le(out64, 16, entry.DescOffset);
            WrU64Le(out64, 24, entry.InputOffset);
            WrU64Le(out64, 32, entry.InputBytes);
            WrU64Le(out64, 40, entry.GoldenF64Offset);
            WrU64Le(out64, 48, entry.GoldenF64Bytes);
            WrU32Le(out64, 56, entry.GoldenCrc32c);
            WrU32Le(out64, 60, 0u);
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus FopVecParseHdr(byte[] blob, uint expectedPackId, out IkcFopVecHdr outHdr)
        {
            outHdr = null;
            if (blob == null) return IkcFopStatus.ErrNullPtr;
            if ((ulong)blob.Length < FopVecHdrBytes) return IkcFopStatus.ErrBufferTooSmall;
            for (int i = 0; i < 8; i++) if (blob[i] != VecMagic[i]) return IkcFopStatus.ErrBadMagic;
            uint ver = RdU32Le(blob, 8);
            if (ver != FopVecVersion) return IkcFopStatus.ErrBadVersion;
            uint end = RdU32Le(blob, 12);
            if (end != FopVecEndianTag) return IkcFopStatus.ErrInvalidArg;
            uint pid = RdU32Le(blob, 16);
            if (expectedPackId != 0u && pid != expectedPackId) return IkcFopStatus.ErrBadDtype;
            uint numCases = RdU32Le(blob, 20);
            uint flags = RdU32Le(blob, 24);
            uint gotCrc = RdU32Le(blob, 28);
            ulong payload = RdU64Le(blob, 32);
            ulong tocOff = RdU64Le(blob, 40);
            for (int i = 48; i < 64; i++) if (blob[i] != 0) return IkcFopStatus.ErrInvalidArg;
            var tmp = new byte[FopVecHdrBytes];
            Buffer.BlockCopy(blob, 0, tmp, 0, (int)FopVecHdrBytes);
            WrU32Le(tmp, 28, 0u);
            if (Crc32c(0u, tmp, 0, (int)FopVecHdrBytes) != gotCrc) return IkcFopStatus.ErrCrcMismatch;
            if (payload != (ulong)blob.Length - FopVecHdrBytes) return IkcFopStatus.ErrBadShape;
            if (tocOff < FopVecHdrBytes || (tocOff % 8UL) != 0UL) return IkcFopStatus.ErrBadAlign;
            ulong tocEnd;
            if (AddU64Ovf(tocOff, (ulong)numCases * FopVecCaseBytes, out tocEnd) || tocEnd > (ulong)blob.Length)
                return IkcFopStatus.ErrOobIndex;
            var h = new IkcFopVecHdr {
                Version = ver, EndianTag = end, PackId = pid, NumCases = numCases,
                Flags = flags, HeaderCrc32c = gotCrc, PayloadBytes = payload, TocOffset = tocOff
            };
            Buffer.BlockCopy(blob, 0, h.Magic, 0, 8);
            outHdr = h;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus FopVecGetCase(byte[] blob, IkcFopVecHdr hdr, uint caseIndex, out IkcFopVecCase outCase)
        {
            outCase = default(IkcFopVecCase);
            if (blob == null || hdr == null) return IkcFopStatus.ErrNullPtr;
            if (caseIndex >= hdr.NumCases) return IkcFopStatus.ErrOobIndex;
            ulong entryOff = hdr.TocOffset + (ulong)caseIndex * FopVecCaseBytes;
            ulong entryEnd;
            if (AddU64Ovf(entryOff, FopVecCaseBytes, out entryEnd) || entryEnd > (ulong)blob.Length)
                return IkcFopStatus.ErrOobIndex;
            int o = (int)entryOff;
            var c = new IkcFopVecCase {
                CaseId = RdU32Le(blob, o + 0),
                Op = RdU32Le(blob, o + 4),
                ExpectedStatus = RdI32Le(blob, o + 8),
                ShapeFlags = RdU32Le(blob, o + 12),
                DescOffset = RdU64Le(blob, o + 16),
                InputOffset = RdU64Le(blob, o + 24),
                InputBytes = RdU64Le(blob, o + 32),
                GoldenF64Offset = RdU64Le(blob, o + 40),
                GoldenF64Bytes = RdU64Le(blob, o + 48),
                GoldenCrc32c = RdU32Le(blob, o + 56),
                Reserved = RdU32Le(blob, o + 60)
            };
            if (c.Reserved != 0u) return IkcFopStatus.ErrInvalidArg;
            if (c.DescOffset < FopVecHdrBytes || c.DescOffset > (ulong)blob.Length) return IkcFopStatus.ErrOobIndex;
            ulong endCheck;
            if (c.InputOffset < FopVecHdrBytes || AddU64Ovf(c.InputOffset, c.InputBytes, out endCheck) || endCheck > (ulong)blob.Length)
                return IkcFopStatus.ErrOobIndex;
            if (c.GoldenF64Offset < FopVecHdrBytes || AddU64Ovf(c.GoldenF64Offset, c.GoldenF64Bytes, out endCheck) || endCheck > (ulong)blob.Length)
                return IkcFopStatus.ErrOobIndex;
            if (c.GoldenF64Bytes > 0UL && Crc32c(0u, blob, (int)c.GoldenF64Offset, (int)c.GoldenF64Bytes) != c.GoldenCrc32c)
                return IkcFopStatus.ErrCrcMismatch;
            outCase = c;
            return IkcFopStatus.Ok;
        }

        // --- I4 Op 1: IKC-GDN ---

        static uint GdnMapVToK(uint hv, uint hkCount, uint hvCount, byte vHeadTiled)
        {
            uint g = hvCount / hkCount;
            return vHeadTiled != 0 ? (hv % hkCount) : (hv / g);
        }

        internal static IkcFopStatus GdnValidate(IkcFopGdnParams p)
        {
            if (p.SeqLen == 0u || p.NumKHeads == 0u || p.NumVHeads == 0u || p.HeadDimK == 0u || p.HeadDimV == 0u || p.ChunkSize == 0u)
                return IkcFopStatus.ErrBadShape;
            if (p.NumVHeads < p.NumKHeads || (p.NumVHeads % p.NumKHeads) != 0u)
                return IkcFopStatus.ErrBadShape;
            if (p.ConvKernel > 8u || p.ChunkSize > 256u) return IkcFopStatus.ErrBadShape;
            if (!IsFiniteF64(p.Eps) || p.Eps <= 0.0) return IkcFopStatus.ErrInvalidArg;
            if (p.VHeadTiled > 1 || p.UseRawGates > 1 || p.ApplyQScale > 1 || p.Reserved != 0)
                return IkcFopStatus.ErrInvalidArg;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnWyScratchBytes(IkcFopGdnParams p, out ulong outBytes)
        {
            outBytes = 0UL;
            IkcFopStatus st = GdnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            ulong c = p.ChunkSize, cSq, cDk, cDv, tot = 0UL, tmp;
            if (MulU64Ovf(c, c, out cSq) || MulU64Ovf(c, p.HeadDimK, out cDk) || MulU64Ovf(c, p.HeadDimV, out cDv))
                return IkcFopStatus.ErrOverflow;
            if (AddU64Ovf(tot, cDk, out tot) || AddU64Ovf(tot, cDk, out tot) || AddU64Ovf(tot, cDv, out tot) ||
                AddU64Ovf(tot, c, out tot) || AddU64Ovf(tot, c, out tot) || AddU64Ovf(tot, cSq, out tot) ||
                AddU64Ovf(tot, cDv, out tot) || AddU64Ovf(tot, cDk, out tot) || AddU64Ovf(tot, cDv, out tot) ||
                AddU64Ovf(tot, cDv, out tot) || MulU64Ovf(tot, 8UL, out tmp) || AddU64Ovf(tmp, 64UL, out tot))
                return IkcFopStatus.ErrOverflow;
            outBytes = tot;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnTreeScratchBytes(IkcFopGdnParams p, uint treeNodes, out ulong outBytes)
        {
            outBytes = 0UL;
            IkcFopStatus st = GdnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (treeNodes == 0u) return IkcFopStatus.ErrBadShape;
            ulong sElems, vElems, cElems = 0UL, perNode, allElems, tot;
            if (MulU64Ovf(p.NumVHeads, p.HeadDimK, out sElems) || MulU64Ovf(sElems, p.HeadDimV, out sElems) ||
                MulU64Ovf(p.NumVHeads, p.HeadDimV, out vElems))
                return IkcFopStatus.ErrOverflow;
            if (p.ConvKernel > 1u && MulU64Ovf(vElems, p.ConvKernel - 1u, out cElems))
                return IkcFopStatus.ErrOverflow;
            if (AddU64Ovf(sElems, cElems, out perNode) || MulU64Ovf(perNode, treeNodes, out allElems) ||
                AddU64Ovf(allElems, vElems, out allElems) || MulU64Ovf(allElems, 8UL, out tot) ||
                AddU64Ovf(tot, 64UL, out tot))
                return IkcFopStatus.ErrOverflow;
            outBytes = tot;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnConv1dSiluF64(uint seqLen, uint channels, uint convKernel, double[] x, double[] convW, double[] convBiasOpt, double[] ioConvState, double[] output)
        {
            if (x == null || convW == null || output == null) return IkcFopStatus.ErrNullPtr;
            if (seqLen == 0u || channels == 0u || convKernel == 0u || convKernel > 8u) return IkcFopStatus.ErrBadShape;
            if (convKernel > 1u && ioConvState == null) return IkcFopStatus.ErrNullPtr;
            ulong xElemsU, wElemsU, stElemsU = 0UL;
            if (MulU64Ovf(seqLen, channels, out xElemsU) || xElemsU > int.MaxValue ||
                MulU64Ovf(channels, convKernel, out wElemsU) || wElemsU > int.MaxValue ||
                (convKernel > 1u && (MulU64Ovf(channels, convKernel - 1u, out stElemsU) || stElemsU > int.MaxValue)) ||
                channels > int.MaxValue)
                return IkcFopStatus.ErrOverflow;
            int xElems = (int)xElemsU;
            int wElems = (int)wElemsU;
            int stElems = (int)stElemsU;
            if (ReferenceEquals(x, output)) return IkcFopStatus.ErrAliasing;
            if (x.Length < xElems || convW.Length < wElems || output.Length < xElems ||
                (convBiasOpt != null && convBiasOpt.Length < (int)channels) ||
                (convKernel > 1u && ioConvState.Length < stElems))
                return IkcFopStatus.ErrBadShape;
            if (!CheckFiniteF64(x, xElems) || !CheckFiniteF64(convW, wElems) ||
                (convBiasOpt != null && !CheckFiniteF64(convBiasOpt, (int)channels)) ||
                (convKernel > 1u && !CheckFiniteF64(ioConvState, stElems)))
                return IkcFopStatus.ErrNonFinite;

            for (uint t = 0u; t < seqLen; t++) {
                for (uint c = 0u; c < channels; c++) {
                    double acc = convBiasOpt != null ? convBiasOpt[c] : 0.0;
                    int wOff = (int)(c * convKernel);
                    int sOff = (int)(c * (convKernel > 1u ? convKernel - 1u : 0u));
                    double xCur = x[t * channels + c];
                    for (uint kk = 0u; kk + 1u < convKernel; kk++)
                        acc = MacF64(acc, ioConvState[sOff + (int)kk], convW[wOff + (int)kk]);
                    acc = MacF64(acc, xCur, convW[wOff + (int)(convKernel - 1u)]);
                    double y = SiluF64(acc);
                    if (!IsFiniteF64(y)) return IkcFopStatus.ErrNonFinite;
                    output[t * channels + c] = y;
                    if (convKernel > 1u) {
                        for (uint kk = 0u; kk + 2u < convKernel; kk++)
                            ioConvState[sOff + (int)kk] = ioConvState[sOff + (int)kk + 1];
                        ioConvState[sOff + (int)(convKernel - 2u)] = xCur;
                    }
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnPermuteVHeadsF64(uint numKHeads, uint numVHeads, uint blockDim, byte requireBlock128, byte toTiled, double[] input, double[] output)
        {
            if (input == null || output == null) return IkcFopStatus.ErrNullPtr;
            if (numKHeads == 0u || numVHeads == 0u || blockDim == 0u || numVHeads < numKHeads || (numVHeads % numKHeads) != 0u)
                return IkcFopStatus.ErrBadShape;
            if (requireBlock128 > 1 || toTiled > 1) return IkcFopStatus.ErrInvalidArg;
            if (requireBlock128 != 0 && blockDim != FopGdnVheadBlock) return IkcFopStatus.ErrBadAlign;
            int elems = (int)(numVHeads * blockDim);
            if (ReferenceEquals(input, output)) return IkcFopStatus.ErrAliasing;
            if (output.Length < elems || !CheckFiniteF64(input, elems)) return IkcFopStatus.ErrNonFinite;
            uint group = numVHeads / numKHeads;
            for (uint hk = 0u; hk < numKHeads; hk++) {
                for (uint g = 0u; g < group; g++) {
                    uint hvGrouped = hk * group + g;
                    uint hvTiled = g * numKHeads + hk;
                    uint srcHv = toTiled != 0 ? hvGrouped : hvTiled;
                    uint dstHv = toTiled != 0 ? hvTiled : hvGrouped;
                    Array.Copy(input, (int)(srcHv * blockDim), output, (int)(dstHv * blockDim), (int)blockDim);
                }
            }
            return IkcFopStatus.Ok;
        }

        static IkcFopStatus GdnResolveGates(IkcFopGdnParams p, double gRaw, double bRaw, out double alpha, out double beta)
        {
            alpha = 0.0;
            beta = 0.0;
            if (!IsFiniteF64(gRaw) || !IsFiniteF64(bRaw)) return IkcFopStatus.ErrNonFinite;
            if (p.UseRawGates != 0) {
                if (gRaw > 0.0) return IkcFopStatus.ErrInvalidArg;
                alpha = ExpF64(gRaw);
                beta = SigmoidF64(bRaw);
            } else {
                if (gRaw <= 0.0 || gRaw > 1.0 || bRaw < 0.0 || bRaw > 1.0) return IkcFopStatus.ErrInvalidArg;
                alpha = gRaw;
                beta = bRaw;
            }
            if (!IsFiniteF64(alpha) || !IsFiniteF64(beta)) return IkcFopStatus.ErrNonFinite;
            return IkcFopStatus.Ok;
        }

        static IkcFopStatus GdnValidateArrays(IkcFopGdnParams p, double[] q, int qOff, double[] k, int kOff, double[] v, int vOff, double[] gIn, int gOff, double[] bIn, int bOff, double[] sState, double[] outF64, int outOff)
        {
            if (q == null || k == null || v == null || gIn == null || bIn == null || sState == null || outF64 == null)
                return IkcFopStatus.ErrNullPtr;
            int qElems = (int)(p.SeqLen * p.NumKHeads * p.HeadDimK);
            int vElems = (int)(p.SeqLen * p.NumVHeads * p.HeadDimV);
            int gElems = (int)(p.SeqLen * p.NumVHeads);
            int sElems = (int)(p.NumVHeads * p.HeadDimK * p.HeadDimV);
            if (ReferenceEquals(sState, outF64)) return IkcFopStatus.ErrAliasing;
            if (q.Length - qOff < qElems || k.Length - kOff < qElems || v.Length - vOff < vElems ||
                gIn.Length - gOff < gElems || bIn.Length - bOff < gElems || sState.Length < sElems || outF64.Length - outOff < vElems)
                return IkcFopStatus.ErrBufferTooSmall;
            for (int i = 0; i < qElems; i++) if (!IsFiniteF64(q[qOff + i]) || !IsFiniteF64(k[kOff + i])) return IkcFopStatus.ErrNonFinite;
            for (int i = 0; i < vElems; i++) if (!IsFiniteF64(v[vOff + i])) return IkcFopStatus.ErrNonFinite;
            for (int i = 0; i < sElems; i++) if (!IsFiniteF64(sState[i])) return IkcFopStatus.ErrNonFinite;
            for (int i = 0; i < gElems; i++) {
                double a, b;
                IkcFopStatus st = GdnResolveGates(p, gIn[gOff + i], bIn[bOff + i], out a, out b);
                if (st != IkcFopStatus.Ok) return st;
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnSequentialF64(IkcFopGdnParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] ioSState, double[] outF64)
        {
            return GdnSequentialSliceF64(p, q, 0, k, 0, v, 0, gIn, 0, betaIn, 0, ioSState, outF64, 0);
        }

        static IkcFopStatus GdnSequentialSliceF64(IkcFopGdnParams p, double[] q, int qOff, double[] k, int kOff, double[] v, int vOff, double[] gIn, int gOff, double[] betaIn, int bOff, double[] ioSState, double[] outF64, int outOff)
        {
            IkcFopStatus st = GdnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            st = GdnValidateArrays(p, q, qOff, k, kOff, v, vOff, gIn, gOff, betaIn, bOff, ioSState, outF64, outOff);
            if (st != IkcFopStatus.Ok) return st;

            double qScale = p.ApplyQScale != 0 ? (1.0 / SqrtF64(p.HeadDimK)) : 1.0;
            int dkSz = (int)p.HeadDimK;
            int dvSz = (int)p.HeadDimV;

            for (uint t = 0u; t < p.SeqLen; t++) {
                for (uint hv = 0u; hv < p.NumVHeads; hv++) {
                    uint hk = GdnMapVToK(hv, p.NumKHeads, p.NumVHeads, p.VHeadTiled);
                    int qBase = qOff + (int)((t * p.NumKHeads + hk) * p.HeadDimK);
                    int kBase = kOff + (int)((t * p.NumKHeads + hk) * p.HeadDimK);
                    int vBase = vOff + (int)((t * p.NumVHeads + hv) * p.HeadDimV);
                    int sBase = (int)hv * dkSz * dvSz;
                    int oBase = outOff + (int)((t * p.NumVHeads + hv) * p.HeadDimV);

                    double alpha, beta;
                    GdnResolveGates(p, gIn[gOff + (int)(t * p.NumVHeads + hv)], betaIn[bOff + (int)(t * p.NumVHeads + hv)], out alpha, out beta);

                    double qSs = 0.0, kSs = 0.0;
                    for (int dk = 0; dk < dkSz; dk++) {
                        qSs = MacF64(qSs, q[qBase + dk], q[qBase + dk]);
                        kSs = MacF64(kSs, k[kBase + dk], k[kBase + dk]);
                    }
                    double qInv = qScale / SqrtF64(qSs + p.Eps);
                    double kInv = 1.0 / SqrtF64(kSs + p.Eps);

                    for (int dv = 0; dv < dvSz; dv++) {
                        double pred = 0.0, oVal = 0.0;
                        for (int dk = 0; dk < dkSz; dk++) {
                            int idx = sBase + dk * dvSz + dv;
                            double sDec = alpha * ioSState[idx];
                            ioSState[idx] = sDec;
                            pred = MacF64(pred, sDec, k[kBase + dk] * kInv);
                        }
                        double delta = beta * (v[vBase + dv] - pred);
                        for (int dk = 0; dk < dkSz; dk++) {
                            int idx = sBase + dk * dvSz + dv;
                            double sNew = MacF64(ioSState[idx], k[kBase + dk] * kInv, delta);
                            ioSState[idx] = sNew;
                            oVal = MacF64(oVal, sNew, q[qBase + dk] * qInv);
                        }
                        outF64[oBase + dv] = oVal;
                    }
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnChunkWyF64(IkcFopGdnParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] ioSState, double[] outF64, double[] scratch)
        {
            IkcFopStatus st = GdnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            st = GdnValidateArrays(p, q, 0, k, 0, v, 0, gIn, 0, betaIn, 0, ioSState, outF64, 0);
            if (st != IkcFopStatus.Ok) return st;
            if (scratch == null) return IkcFopStatus.ErrNullPtr;
            ulong needBytes;
            st = GdnWyScratchBytes(p, out needBytes);
            if (st != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < needBytes) return IkcFopStatus.ErrBufferTooSmall;

            int cMax = (int)p.ChunkSize;
            int dkSz = (int)p.HeadDimK;
            int dvSz = (int)p.HeadDimV;
            int pQ = 0;
            int pK = pQ + cMax * dkSz;
            int pV = pK + cMax * dkSz;
            int pBeta = pV + cMax * dvSz;
            int pGamma = pBeta + cMax;
            int pT = pGamma + cMax;
            int pU = pT + cMax * cMax;
            int pW = pU + cMax * dvSz;
            int pH = pW + cMax * dkSz;
            int pSproj = pH + cMax * dvSz;

            double qScale = p.ApplyQScale != 0 ? (1.0 / SqrtF64(p.HeadDimK)) : 1.0;

            for (uint hv = 0u; hv < p.NumVHeads; hv++) {
                uint hk = GdnMapVToK(hv, p.NumKHeads, p.NumVHeads, p.VHeadTiled);
                int sBase = (int)hv * dkSz * dvSz;
                uint start = 0u;
                while (start < p.SeqLen) {
                    int clen = (int)Math.Min(p.SeqLen - start, p.ChunkSize);
                    double cumG = 0.0;
                    for (int i = 0; i < clen; i++) {
                        uint tok = start + (uint)i;
                        double gVal = gIn[(int)(tok * p.NumVHeads + hv)];
                        double bVal = betaIn[(int)(tok * p.NumVHeads + hv)];
                        double alpha, beta;
                        GdnResolveGates(p, gVal, bVal, out alpha, out beta);
                        cumG += p.UseRawGates != 0 ? gVal : LnF64(alpha);
                        scratch[pGamma + i] = cumG;
                        scratch[pBeta + i] = beta;

                        int qRaw = (int)((tok * p.NumKHeads + hk) * p.HeadDimK);
                        int kRaw = qRaw;
                        int vRaw = (int)((tok * p.NumVHeads + hv) * p.HeadDimV);
                        double qSs = 0.0, kSs = 0.0;
                        for (int dk = 0; dk < dkSz; dk++) {
                            qSs = MacF64(qSs, q[qRaw + dk], q[qRaw + dk]);
                            kSs = MacF64(kSs, k[kRaw + dk], k[kRaw + dk]);
                        }
                        double qInv = qScale / SqrtF64(qSs + p.Eps);
                        double kInv = 1.0 / SqrtF64(kSs + p.Eps);
                        for (int dk = 0; dk < dkSz; dk++) {
                            scratch[pQ + i * dkSz + dk] = q[qRaw + dk] * qInv;
                            scratch[pK + i * dkSz + dk] = k[kRaw + dk] * kInv;
                        }
                        for (int dv = 0; dv < dvSz; dv++) scratch[pV + i * dvSz + dv] = v[vRaw + dv];
                    }

                    for (int i = 0; i < clen; i++)
                        for (int j = 0; j < clen; j++)
                            scratch[pT + i * cMax + j] = i == j ? 1.0 : 0.0;

                    for (int i = 1; i < clen; i++) {
                        for (int j = 0; j < i; j++) {
                            double kk = 0.0;
                            for (int dk = 0; dk < dkSz; dk++)
                                kk = MacF64(kk, scratch[pK + i * dkSz + dk], scratch[pK + j * dkSz + dk]);
                            scratch[pT + i * cMax + j] = scratch[pBeta + i] * ExpF64(scratch[pGamma + i] - scratch[pGamma + j]) * kk;
                        }
                    }
                    for (int i = 1; i < clen; i++) {
                        for (int l = 0; l < i; l++) scratch[pSproj + l] = scratch[pT + i * cMax + l];
                        for (int j = 0; j < i; j++) {
                            double acc = 0.0;
                            for (int l = j; l < i; l++) {
                                double tlj = l == j ? 1.0 : scratch[pT + l * cMax + j];
                                acc = MacF64(acc, -scratch[pSproj + l], tlj);
                            }
                            scratch[pT + i * cMax + j] = acc;
                        }
                    }
                    for (int i = 0; i < clen; i++) {
                        for (int dv = 0; dv < dvSz; dv++) {
                            double acc = 0.0;
                            for (int j = 0; j <= i; j++)
                                acc = MacF64(acc, scratch[pT + i * cMax + j], scratch[pBeta + j] * scratch[pV + j * dvSz + dv]);
                            scratch[pU + i * dvSz + dv] = acc;
                        }
                        for (int dk = 0; dk < dkSz; dk++) {
                            double acc = 0.0;
                            for (int j = 0; j <= i; j++) {
                                double bg = scratch[pBeta + j] * ExpF64(scratch[pGamma + j]);
                                acc = MacF64(acc, scratch[pT + i * cMax + j], bg * scratch[pK + j * dkSz + dk]);
                            }
                            scratch[pW + i * dkSz + dk] = acc;
                        }
                    }
                    for (int i = 0; i < clen; i++) {
                        for (int dv = 0; dv < dvSz; dv++) {
                            double ws = 0.0;
                            for (int dk = 0; dk < dkSz; dk++)
                                ws = MacF64(ws, scratch[pW + i * dkSz + dk], ioSState[sBase + dk * dvSz + dv]);
                            scratch[pH + i * dvSz + dv] = scratch[pU + i * dvSz + dv] - ws;
                        }
                    }
                    for (int i = 0; i < clen; i++) {
                        double gi = ExpF64(scratch[pGamma + i]);
                        int oRow = (int)(((start + (uint)i) * p.NumVHeads + hv) * p.HeadDimV);
                        for (int dv = 0; dv < dvSz; dv++) {
                            double qs = 0.0;
                            for (int dk = 0; dk < dkSz; dk++)
                                qs = MacF64(qs, scratch[pQ + i * dkSz + dk], ioSState[sBase + dk * dvSz + dv]);
                            scratch[pSproj + i * dvSz + dv] = gi * qs;
                        }
                        for (int dv = 0; dv < dvSz; dv++) {
                            double acc = scratch[pSproj + i * dvSz + dv];
                            for (int j = 0; j <= i; j++) {
                                double qk = 0.0;
                                for (int dk = 0; dk < dkSz; dk++)
                                    qk = MacF64(qk, scratch[pQ + i * dkSz + dk], scratch[pK + j * dkSz + dk]);
                                double wij = ExpF64(scratch[pGamma + i] - scratch[pGamma + j]) * qk;
                                acc = MacF64(acc, wij, scratch[pH + j * dvSz + dv]);
                            }
                            outF64[oRow + dv] = acc;
                        }
                    }
                    double gLast = scratch[pGamma + clen - 1];
                    double decAll = ExpF64(gLast);
                    for (int dk = 0; dk < dkSz; dk++) {
                        for (int dv = 0; dv < dvSz; dv++) {
                            double acc = decAll * ioSState[sBase + dk * dvSz + dv];
                            for (int j = 0; j < clen; j++) {
                                double grj = ExpF64(gLast - scratch[pGamma + j]);
                                acc = MacF64(acc, grj * scratch[pK + j * dkSz + dk], scratch[pH + j * dvSz + dv]);
                            }
                            ioSState[sBase + dk * dvSz + dv] = acc;
                        }
                    }
                    start += (uint)clen;
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnStateSnapshot(double[] srcState, int stateElems, double[] dstSnap, out uint outCrc32c)
        {
            outCrc32c = 0u;
            if (srcState == null || dstSnap == null) return IkcFopStatus.ErrNullPtr;
            if (stateElems <= 0) return IkcFopStatus.ErrBadShape;
            if (srcState.Length < stateElems || dstSnap.Length < stateElems) return IkcFopStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcState, dstSnap)) return IkcFopStatus.ErrAliasing;
            Array.Copy(srcState, dstSnap, stateElems);
            outCrc32c = Crc32cDoubles(0u, dstSnap, stateElems);
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnStateRestore(double[] srcSnap, int stateElems, uint expectedCrc32c, double[] dstState)
        {
            if (srcSnap == null || dstState == null) return IkcFopStatus.ErrNullPtr;
            if (stateElems <= 0) return IkcFopStatus.ErrBadShape;
            if (srcSnap.Length < stateElems || dstState.Length < stateElems) return IkcFopStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcSnap, dstState)) return IkcFopStatus.ErrAliasing;
            if (Crc32cDoubles(0u, srcSnap, stateElems) != expectedCrc32c) return IkcFopStatus.ErrCrcMismatch;
            Array.Copy(srcSnap, dstState, stateElems);
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus GdnTreeVerifyRollbackF64(
            IkcFopGdnParams p,
            uint treeNodes,
            int[] treeParent,
            uint[] acceptPath,
            uint acceptLen,
            double[] q,
            double[] k,
            double[] v,
            double[] gIn,
            double[] betaIn,
            double[] convWOpt,
            double[] convBiasOpt,
            double[] ioConvStateOpt,
            double[] ioSState,
            double[] outAllNodesF64,
            double[] scratch)
        {
            IkcFopStatus st = GdnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (treeParent == null || acceptPath == null || q == null || k == null || v == null ||
                gIn == null || betaIn == null || ioSState == null || outAllNodesF64 == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            if (treeNodes == 0u || acceptLen == 0u || acceptLen > treeNodes) return IkcFopStatus.ErrBadShape;
            if (p.ConvKernel > 0u && convWOpt == null) return IkcFopStatus.ErrNullPtr;
            if (p.ConvKernel > 1u && ioConvStateOpt == null) return IkcFopStatus.ErrNullPtr;
            if (treeParent.Length < treeNodes || acceptPath.Length < acceptLen) return IkcFopStatus.ErrBufferTooSmall;
            if (treeParent[0] != -1) return IkcFopStatus.ErrOobIndex;
            for (uint u = 1u; u < treeNodes; u++) {
                if (treeParent[u] < 0 || (uint)treeParent[u] >= u) return IkcFopStatus.ErrOobIndex;
            }
            if (acceptPath[0] != 0u) return IkcFopStatus.ErrOobIndex;
            for (uint i = 1u; i < acceptLen; i++) {
                if (acceptPath[i] >= treeNodes || treeParent[acceptPath[i]] != (int)acceptPath[i - 1u])
                    return IkcFopStatus.ErrOobIndex;
            }

            IkcFopGdnParams stepP = p;
            stepP.SeqLen = treeNodes;
            st = GdnValidateArrays(stepP, q, 0, k, 0, v, 0, gIn, 0, betaIn, 0, ioSState, outAllNodesF64, 0);
            if (st != IkcFopStatus.Ok) return st;
            ulong needBytes;
            st = GdnTreeScratchBytes(p, treeNodes, out needBytes);
            if (st != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < needBytes) return IkcFopStatus.ErrBufferTooSmall;

            int sElems = (int)(p.NumVHeads * p.HeadDimK * p.HeadDimV);
            int vElems = (int)(p.NumVHeads * p.HeadDimV);
            int cElems = p.ConvKernel > 1u ? vElems * (int)(p.ConvKernel - 1u) : 0;
            if (cElems > 0 && !CheckFiniteF64(ioConvStateOpt, cElems)) return IkcFopStatus.ErrNonFinite;
            if (p.ConvKernel > 0u) {
                if (!CheckFiniteF64(convWOpt, vElems * (int)p.ConvKernel)) return IkcFopStatus.ErrNonFinite;
                if (convBiasOpt != null && !CheckFiniteF64(convBiasOpt, vElems)) return IkcFopStatus.ErrNonFinite;
            }

            var nodeS = new double[treeNodes][];
            var nodeC = cElems > 0 ? new double[treeNodes][] : null;
            var vEff = new double[vElems];
            var vNode = new double[vElems];
            stepP.SeqLen = 1u;
            for (uint u = 0u; u < treeNodes; u++) {
                nodeS[u] = new double[sElems];
                double[] parS = u == 0u ? ioSState : nodeS[treeParent[u]];
                Array.Copy(parS, nodeS[u], sElems);
                Array.Copy(v, (int)u * vElems, vNode, 0, vElems);
                double[] vStep = vNode;
                if (p.ConvKernel > 0u) {
                    double[] curC = null;
                    if (cElems > 0) {
                        nodeC[u] = new double[cElems];
                        Array.Copy(u == 0u ? ioConvStateOpt : nodeC[treeParent[u]], nodeC[u], cElems);
                        curC = nodeC[u];
                    }
                    st = GdnConv1dSiluF64(1u, (uint)vElems, p.ConvKernel, vNode, convWOpt, convBiasOpt, curC, vEff);
                    if (st != IkcFopStatus.Ok) return st;
                    vStep = vEff;
                }
                st = GdnSequentialSliceF64(
                    stepP,
                    q, (int)(u * p.NumKHeads * p.HeadDimK),
                    k, (int)(u * p.NumKHeads * p.HeadDimK),
                    vStep, 0,
                    gIn, (int)(u * p.NumVHeads),
                    betaIn, (int)(u * p.NumVHeads),
                    nodeS[u],
                    outAllNodesF64, (int)u * vElems);
                if (st != IkcFopStatus.Ok) return st;
            }
            uint tail = acceptPath[acceptLen - 1u];
            Array.Copy(nodeS[tail], ioSState, sElems);
            if (cElems > 0) Array.Copy(nodeC[tail], ioConvStateOpt, cElems);
            return IkcFopStatus.Ok;
        }

        // --- I4 Op 2: IKC-MLA ---

        internal static IkcFopStatus MlaValidate(IkcFopMlaParams p)
        {
            if (p.NumHeads == 0u || p.KvLoraRank == 0u || p.QkNopeDim == 0u || p.QkRopeDim == 0u || p.VHeadDim == 0u || p.SeqLen == 0u)
                return IkcFopStatus.ErrBadShape;
            if (!IsFiniteF64(p.Scale) || p.Scale < 0.0) return IkcFopStatus.ErrInvalidArg;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaScratchBytes(IkcFopMlaParams p, out ulong outBytes)
        {
            outBytes = 0UL;
            IkcFopStatus st = MlaValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            ulong maxD = Math.Max(p.KvLoraRank, Math.Max(p.QkNopeDim, p.VHeadDim));
            ulong elems = (ulong)p.SeqLen * 2UL + maxD * 3UL;
            ulong tot;
            if (MulU64Ovf(elems, 8UL, out tot) || AddU64Ovf(tot, 64UL, out tot)) return IkcFopStatus.ErrOverflow;
            outBytes = tot;
            return IkcFopStatus.Ok;
        }

        static IkcFopStatus MlaSoftmax(double[] scores, int len, double[] probs)
        {
            double m = scores[0];
            for (int t = 1; t < len; t++) if (scores[t] > m) m = scores[t];
            if (!IsFiniteF64(m)) return IkcFopStatus.ErrNonFinite;
            double denom = 0.0;
            for (int t = 0; t < len; t++) { double e = ExpF64(scores[t] - m); probs[t] = e; denom += e; }
            if (!IsFiniteF64(denom) || denom <= 0.0) return IkcFopStatus.ErrNonFinite;
            for (int t = 0; t < len; t++) probs[t] /= denom;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaMaterializedF64(IkcFopMlaParams p, double[] qNope, double[] qRope, double[] cKv, double[] kPe, double[] wUk, double[] wUv, double[] outF64, double[] scratch)
        {
            IkcFopStatus st = MlaValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (qNope == null || qRope == null || cKv == null || kPe == null || wUk == null || wUv == null || outF64 == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            ulong need;
            if ((st = MlaScratchBytes(p, out need)) != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < need) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(qNope, (int)(p.NumHeads * p.QkNopeDim)) ||
                !CheckFiniteF64(qRope, (int)(p.NumHeads * p.QkRopeDim)) ||
                !CheckFiniteF64(cKv, (int)(p.SeqLen * p.KvLoraRank)) ||
                !CheckFiniteF64(kPe, (int)(p.SeqLen * p.QkRopeDim)) ||
                !CheckFiniteF64(wUk, (int)(p.NumHeads * p.QkNopeDim * p.KvLoraRank)) ||
                !CheckFiniteF64(wUv, (int)(p.NumHeads * p.VHeadDim * p.KvLoraRank)))
                return IkcFopStatus.ErrNonFinite;

            double scale = p.Scale > 0.0 ? p.Scale : (1.0 / SqrtF64(p.QkNopeDim + p.QkRopeDim));
            var scores = new double[p.SeqLen];
            var probs = new double[p.SeqLen];
            var kNope = new double[p.QkNopeDim];
            var vTmp = new double[p.VHeadDim];
            var accO = new double[p.VHeadDim];

            for (uint h = 0u; h < p.NumHeads; h++) {
                int qnOff = (int)(h * p.QkNopeDim);
                int qrOff = (int)(h * p.QkRopeDim);
                int ukOff = (int)(h * p.QkNopeDim * p.KvLoraRank);
                int uvOff = (int)(h * p.VHeadDim * p.KvLoraRank);
                for (uint t = 0u; t < p.SeqLen; t++) {
                    int ctOff = (int)(t * p.KvLoraRank);
                    int ktOff = (int)(t * p.QkRopeDim);
                    double dotN = 0.0, dotR = 0.0;
                    for (uint dn = 0u; dn < p.QkNopeDim; dn++) {
                        double val = 0.0;
                        for (uint r = 0u; r < p.KvLoraRank; r++)
                            val = MacF64(val, wUk[ukOff + (int)(dn * p.KvLoraRank + r)], cKv[ctOff + (int)r]);
                        kNope[dn] = val;
                        dotN = MacF64(dotN, qNope[qnOff + (int)dn], val);
                    }
                    for (uint dr = 0u; dr < p.QkRopeDim; dr++)
                        dotR = MacF64(dotR, qRope[qrOff + (int)dr], kPe[ktOff + (int)dr]);
                    scores[t] = (dotN + dotR) * scale;
                }
                if ((st = MlaSoftmax(scores, (int)p.SeqLen, probs)) != IkcFopStatus.Ok) return st;
                Array.Clear(accO, 0, accO.Length);
                for (uint t = 0u; t < p.SeqLen; t++) {
                    int ctOff = (int)(t * p.KvLoraRank);
                    for (uint dv = 0u; dv < p.VHeadDim; dv++) {
                        double vt = 0.0;
                        for (uint r = 0u; r < p.KvLoraRank; r++)
                            vt = MacF64(vt, wUv[uvOff + (int)(dv * p.KvLoraRank + r)], cKv[ctOff + (int)r]);
                        vTmp[dv] = vt;
                        accO[dv] = MacF64(accO[dv], probs[t], vTmp[dv]);
                    }
                }
                Array.Copy(accO, 0, outF64, (int)(h * p.VHeadDim), (int)p.VHeadDim);
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaAbsorbedF64(IkcFopMlaParams p, double[] qNope, double[] qRope, double[] cKv, double[] kPe, double[] wUk, double[] wUv, double[] outF64, double[] scratch)
        {
            IkcFopStatus st = MlaValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (qNope == null || qRope == null || cKv == null || kPe == null || wUk == null || wUv == null || outF64 == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            ulong need;
            if ((st = MlaScratchBytes(p, out need)) != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < need) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(qNope, (int)(p.NumHeads * p.QkNopeDim)) ||
                !CheckFiniteF64(qRope, (int)(p.NumHeads * p.QkRopeDim)) ||
                !CheckFiniteF64(cKv, (int)(p.SeqLen * p.KvLoraRank)) ||
                !CheckFiniteF64(kPe, (int)(p.SeqLen * p.QkRopeDim)) ||
                !CheckFiniteF64(wUk, (int)(p.NumHeads * p.QkNopeDim * p.KvLoraRank)) ||
                !CheckFiniteF64(wUv, (int)(p.NumHeads * p.VHeadDim * p.KvLoraRank)))
                return IkcFopStatus.ErrNonFinite;

            double scale = p.Scale > 0.0 ? p.Scale : (1.0 / SqrtF64(p.QkNopeDim + p.QkRopeDim));
            var scores = new double[p.SeqLen];
            var probs = new double[p.SeqLen];
            var qAbs = new double[p.KvLoraRank];
            var oLat = new double[p.KvLoraRank];

            for (uint h = 0u; h < p.NumHeads; h++) {
                int qnOff = (int)(h * p.QkNopeDim);
                int qrOff = (int)(h * p.QkRopeDim);
                int ukOff = (int)(h * p.QkNopeDim * p.KvLoraRank);
                int uvOff = (int)(h * p.VHeadDim * p.KvLoraRank);
                for (uint r = 0u; r < p.KvLoraRank; r++) {
                    double acc = 0.0;
                    for (uint dn = 0u; dn < p.QkNopeDim; dn++)
                        acc = MacF64(acc, qNope[qnOff + (int)dn], wUk[ukOff + (int)(dn * p.KvLoraRank + r)]);
                    qAbs[r] = acc;
                }
                for (uint t = 0u; t < p.SeqLen; t++) {
                    int ctOff = (int)(t * p.KvLoraRank);
                    int ktOff = (int)(t * p.QkRopeDim);
                    double dotN = 0.0, dotR = 0.0;
                    for (uint r = 0u; r < p.KvLoraRank; r++) dotN = MacF64(dotN, qAbs[r], cKv[ctOff + (int)r]);
                    for (uint dr = 0u; dr < p.QkRopeDim; dr++) dotR = MacF64(dotR, qRope[qrOff + (int)dr], kPe[ktOff + (int)dr]);
                    scores[t] = (dotN + dotR) * scale;
                }
                if ((st = MlaSoftmax(scores, (int)p.SeqLen, probs)) != IkcFopStatus.Ok) return st;
                for (uint r = 0u; r < p.KvLoraRank; r++) {
                    double acc = 0.0;
                    for (uint t = 0u; t < p.SeqLen; t++) acc = MacF64(acc, probs[t], cKv[(int)(t * p.KvLoraRank + r)]);
                    oLat[r] = acc;
                }
                for (uint dv = 0u; dv < p.VHeadDim; dv++) {
                    double acc = 0.0;
                    for (uint r = 0u; r < p.KvLoraRank; r++) acc = MacF64(acc, wUv[uvOff + (int)(dv * p.KvLoraRank + r)], oLat[r]);
                    outF64[(int)(h * p.VHeadDim + dv)] = acc;
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaScoreBlocks4F64(double[] tokenScores, uint numTokens, double[] outBlockScores, uint maxBlocks, out uint outNumBlocks)
        {
            outNumBlocks = 0u;
            if (tokenScores == null || outBlockScores == null) return IkcFopStatus.ErrNullPtr;
            if (numTokens == 0u) return IkcFopStatus.ErrBadShape;
            if (!CheckFiniteF64(tokenScores, (int)numTokens)) return IkcFopStatus.ErrNonFinite;
            uint numBlocks = (numTokens + (FopMlaBlockSize - 1u)) / FopMlaBlockSize;
            if (maxBlocks < numBlocks || outBlockScores.Length < numBlocks) return IkcFopStatus.ErrBufferTooSmall;
            for (uint b = 0u; b < numBlocks; b++) {
                uint baseIdx = b * FopMlaBlockSize;
                uint end = Math.Min(baseIdx + FopMlaBlockSize, numTokens);
                double mx = tokenScores[baseIdx];
                for (uint t = baseIdx + 1u; t < end; t++) if (tokenScores[t] > mx) mx = tokenScores[t];
                outBlockScores[b] = mx;
            }
            outNumBlocks = numBlocks;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaSelectBlock4TopK(double[] blockScores, uint numBlocks, uint topKTokens, uint[] outBlockIndices, out uint outSelectedBlocks)
        {
            outSelectedBlocks = 0u;
            if (blockScores == null || outBlockIndices == null) return IkcFopStatus.ErrNullPtr;
            if (numBlocks == 0u || topKTokens == 0u) return IkcFopStatus.ErrBadShape;
            if ((topKTokens % FopMlaBlockSize) != 0u) return IkcFopStatus.ErrBadAlign;
            if (!CheckFiniteF64(blockScores, (int)numBlocks)) return IkcFopStatus.ErrNonFinite;
            uint want = topKTokens / FopMlaBlockSize;
            uint sel = Math.Min(numBlocks, want);
            if (outBlockIndices.Length < sel) return IkcFopStatus.ErrBufferTooSmall;
            for (uint s = 0u; s < sel; s++) {
                uint bestIdx = 0u;
                bool haveBest = false;
                double bestScore = 0.0;
                for (uint b = 0u; b < numBlocks; b++) {
                    bool already = false;
                    for (uint k = 0u; k < s; k++) if (outBlockIndices[k] == b) { already = true; break; }
                    if (already) continue;
                    if (!haveBest || blockScores[b] > bestScore || (blockScores[b] == bestScore && b < bestIdx)) {
                        haveBest = true; bestIdx = b; bestScore = blockScores[b];
                    }
                }
                outBlockIndices[s] = bestIdx;
            }
            outSelectedBlocks = sel;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaValidatePageTable(int[] pageTable, uint numLogicalPages, uint numPhysPages, uint validLen, uint pageSize)
        {
            if (pageTable == null) return IkcFopStatus.ErrNullPtr;
            if (numLogicalPages == 0u || numPhysPages == 0u || pageSize == 0u || validLen == 0u) return IkcFopStatus.ErrBadShape;
            if (pageTable.Length < numLogicalPages) return IkcFopStatus.ErrBufferTooSmall;
            if (validLen > (ulong)numLogicalPages * pageSize) return IkcFopStatus.ErrOobIndex;
            for (uint lp = 0u; lp < numLogicalPages; lp++) {
                if (pageTable[lp] < 0 || (uint)pageTable[lp] >= numPhysPages) return IkcFopStatus.ErrOobIndex;
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaPoisonTailPagesF32(float[] physCKv, float[] physKPe, IkcFopMlaPagedParams pp, int[] pageTable, uint sentinelU32)
        {
            if (physCKv == null || physKPe == null || pageTable == null) return IkcFopStatus.ErrNullPtr;
            IkcFopStatus st = MlaValidate(pp.Base);
            if (st != IkcFopStatus.Ok) return st;
            st = MlaValidatePageTable(pageTable, pp.NumLogicalPages, pp.NumPhysPages, pp.Base.SeqLen, pp.PageSize);
            if (st != IkcFopStatus.Ok) return st;
            uint logicalCap = pp.NumLogicalPages * pp.PageSize;
            float sf = U32ToF32(sentinelU32);
            for (uint t = pp.Base.SeqLen; t < logicalCap; t++) {
                uint lp = t / pp.PageSize;
                uint off = t % pp.PageSize;
                uint phys = (uint)pageTable[lp];
                int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
                int kBase = (int)((phys * pp.PageSize + off) * pp.Base.QkRopeDim);
                for (uint r = 0u; r < pp.Base.KvLoraRank; r++) physCKv[cBase + (int)r] = sf;
                for (uint dr = 0u; dr < pp.Base.QkRopeDim; dr++) physKPe[kBase + (int)dr] = sf;
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus MlaPagedAbsorbedF64(IkcFopMlaPagedParams pp, double[] qNope, double[] qRope, float[] physCKv, float[] physKPe, int[] pageTable, double[] wUk, double[] wUv, double[] outF64, double[] scratch)
        {
            if (qNope == null || qRope == null || physCKv == null || physKPe == null || pageTable == null || wUk == null || wUv == null || outF64 == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            if (pp.EnforceTailMask > 1 || pp.Reserved0 != 0 || pp.Reserved1 != 0 || pp.Reserved2 != 0)
                return IkcFopStatus.ErrInvalidArg;
            IkcFopStatus st = MlaValidate(pp.Base);
            if (st != IkcFopStatus.Ok) return st;
            st = MlaValidatePageTable(pageTable, pp.NumLogicalPages, pp.NumPhysPages, pp.Base.SeqLen, pp.PageSize);
            if (st != IkcFopStatus.Ok) return st;
            ulong cap64 = (ulong)pp.NumLogicalPages * pp.PageSize;
            if (cap64 > uint.MaxValue) return IkcFopStatus.ErrOverflow;
            uint iterLen = pp.EnforceTailMask != 0 ? pp.Base.SeqLen : (uint)cap64;
            ulong maxD = Math.Max(pp.Base.KvLoraRank, Math.Max(pp.Base.QkNopeDim, pp.Base.VHeadDim));
            ulong need = ((ulong)iterLen * 2UL + maxD * 2UL) * 8UL + 64UL;
            if ((ulong)scratch.Length * 8UL < need) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(qNope, (int)(pp.Base.NumHeads * pp.Base.QkNopeDim)) ||
                !CheckFiniteF64(qRope, (int)(pp.Base.NumHeads * pp.Base.QkRopeDim)) ||
                !CheckFiniteF64(wUk, (int)(pp.Base.NumHeads * pp.Base.QkNopeDim * pp.Base.KvLoraRank)) ||
                !CheckFiniteF64(wUv, (int)(pp.Base.NumHeads * pp.Base.VHeadDim * pp.Base.KvLoraRank)))
                return IkcFopStatus.ErrNonFinite;

            for (uint t = 0u; t < iterLen; t++) {
                uint lp = t / pp.PageSize;
                uint off = t % pp.PageSize;
                uint phys = (uint)pageTable[lp];
                int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
                int kBase = (int)((phys * pp.PageSize + off) * pp.Base.QkRopeDim);
                for (uint r = 0u; r < pp.Base.KvLoraRank; r++) {
                    float val = physCKv[cBase + (int)r];
                    if (!IsFiniteF32(val) || F32ToU32(val) == FopPoisonU32)
                        return t >= pp.Base.SeqLen ? IkcFopStatus.ErrPoisonLeak : IkcFopStatus.ErrNonFinite;
                }
                for (uint dr = 0u; dr < pp.Base.QkRopeDim; dr++) {
                    float val = physKPe[kBase + (int)dr];
                    if (!IsFiniteF32(val) || F32ToU32(val) == FopPoisonU32)
                        return t >= pp.Base.SeqLen ? IkcFopStatus.ErrPoisonLeak : IkcFopStatus.ErrNonFinite;
                }
            }

            double scale = pp.Base.Scale > 0.0 ? pp.Base.Scale : (1.0 / SqrtF64(pp.Base.QkNopeDim + pp.Base.QkRopeDim));
            var scores = new double[iterLen];
            var probs = new double[iterLen];
            var qAbs = new double[pp.Base.KvLoraRank];
            var oLat = new double[pp.Base.KvLoraRank];

            for (uint h = 0u; h < pp.Base.NumHeads; h++) {
                int qnOff = (int)(h * pp.Base.QkNopeDim);
                int qrOff = (int)(h * pp.Base.QkRopeDim);
                int ukOff = (int)(h * pp.Base.QkNopeDim * pp.Base.KvLoraRank);
                int uvOff = (int)(h * pp.Base.VHeadDim * pp.Base.KvLoraRank);
                for (uint r = 0u; r < pp.Base.KvLoraRank; r++) {
                    double acc = 0.0;
                    for (uint dn = 0u; dn < pp.Base.QkNopeDim; dn++)
                        acc = MacF64(acc, qNope[qnOff + (int)dn], wUk[ukOff + (int)(dn * pp.Base.KvLoraRank + r)]);
                    qAbs[r] = acc;
                }
                for (uint t = 0u; t < iterLen; t++) {
                    uint phys = (uint)pageTable[t / pp.PageSize];
                    uint off = t % pp.PageSize;
                    int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
                    int kBase = (int)((phys * pp.PageSize + off) * pp.Base.QkRopeDim);
                    double dotN = 0.0, dotR = 0.0;
                    for (uint r = 0u; r < pp.Base.KvLoraRank; r++) dotN = MacF64(dotN, qAbs[r], physCKv[cBase + (int)r]);
                    for (uint dr = 0u; dr < pp.Base.QkRopeDim; dr++) dotR = MacF64(dotR, qRope[qrOff + (int)dr], physKPe[kBase + (int)dr]);
                    scores[t] = (dotN + dotR) * scale;
                }
                if ((st = MlaSoftmax(scores, (int)iterLen, probs)) != IkcFopStatus.Ok) return st;
                for (uint r = 0u; r < pp.Base.KvLoraRank; r++) {
                    double acc = 0.0;
                    for (uint t = 0u; t < iterLen; t++) {
                        uint phys = (uint)pageTable[t / pp.PageSize];
                        uint off = t % pp.PageSize;
                        int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
                        acc = MacF64(acc, probs[t], physCKv[cBase + (int)r]);
                    }
                    oLat[r] = acc;
                }
                for (uint dv = 0u; dv < pp.Base.VHeadDim; dv++) {
                    double acc = 0.0;
                    for (uint r = 0u; r < pp.Base.KvLoraRank; r++) acc = MacF64(acc, wUv[uvOff + (int)(dv * pp.Base.KvLoraRank + r)], oLat[r]);
                    outF64[(int)(h * pp.Base.VHeadDim + dv)] = acc;
                }
            }
            return IkcFopStatus.Ok;
        }

        // --- I4 Op 3: IKC-GEMMA4-SWA-PLE ---

        static double PowF64(double b, double e) { return ExpF64(e * LnF64(b)); }

        internal static IkcFopStatus Gemma4AttnValidate(IkcFopGemma4AttnParams p)
        {
            if (p.HeadDim != FopGemma4HdSwa && p.HeadDim != FopGemma4HdGlobal) return IkcFopStatus.ErrBadShape;
            if (p.NumQHeads == 0u || p.NumKvHeads == 0u || p.NumQHeads < p.NumKvHeads || (p.NumQHeads % p.NumKvHeads) != 0u)
                return IkcFopStatus.ErrBadShape;
            if (p.IsSwa > 1 || p.ApplyRope > 1 || p.Reserved0 != 0 || p.Reserved1 != 0)
                return IkcFopStatus.ErrInvalidArg;
            if (p.IsSwa != 0) {
                if (p.SwaWindow == 0u || p.KvCapacity < p.SwaWindow) return IkcFopStatus.ErrBadShape;
            } else {
                if (p.SwaWindow != 0u || p.KvCapacity == 0u) return IkcFopStatus.ErrBadShape;
            }
            if (p.SharedKvSrcLayer != FopGemma4Unshared && p.SharedKvSrcLayer >= p.LayerIdx)
                return IkcFopStatus.ErrContractViolation;
            if (!IsFiniteF64(p.AttnScale) || p.AttnScale < 0.0 ||
                !IsFiniteF64(p.RopeTheta) || p.RopeTheta <= 0.0 ||
                !IsFiniteF64(p.RopePartialFactor) || p.RopePartialFactor <= 0.0 || p.RopePartialFactor > 1.0)
                return IkcFopStatus.ErrInvalidArg;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4CacheInit(IkcFopGemma4AttnParams p, double[] kBuf, double[] vBuf, int[] posBuf, out IkcFopGemma4KvCache outCache)
        {
            outCache = null;
            IkcFopStatus st = Gemma4AttnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (kBuf == null || vBuf == null || posBuf == null) return IkcFopStatus.ErrNullPtr;
            int needKv = (int)(p.KvCapacity * p.NumKvHeads * p.HeadDim);
            if (kBuf.Length < needKv || vBuf.Length < needKv || posBuf.Length < p.KvCapacity)
                return IkcFopStatus.ErrBufferTooSmall;
            Array.Clear(kBuf, 0, needKv);
            Array.Clear(vBuf, 0, needKv);
            Array.Clear(posBuf, 0, (int)p.KvCapacity);
            outCache = new IkcFopGemma4KvCache {
                HeadDim = p.HeadDim, NumKvHeads = p.NumKvHeads, Capacity = p.KvCapacity,
                SwaWindow = p.SwaWindow, SharedKvSrcLayer = p.SharedKvSrcLayer, IsSwa = p.IsSwa,
                KBuf = kBuf, VBuf = vBuf, PosBuf = posBuf
            };
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4ApplyRopeF64(double[] input, int inOff, uint headDim, int position, double ropeTheta, double partialFactor, double[] output, int outOff)
        {
            if (input == null || output == null) return IkcFopStatus.ErrNullPtr;
            if (headDim == 0u || (headDim % 2u) != 0u) return IkcFopStatus.ErrBadShape;
            if (position < 0 || !IsFiniteF64(ropeTheta) || ropeTheta <= 0.0 || !IsFiniteF64(partialFactor) || partialFactor <= 0.0 || partialFactor > 1.0)
                return IkcFopStatus.ErrInvalidArg;
            for (int i = 0; i < (int)headDim; i++) if (!IsFiniteF64(input[inOff + i])) return IkcFopStatus.ErrNonFinite;
            uint rotDim = ((uint)(headDim * partialFactor)) & ~1u;
            uint halfRot = rotDim / 2u;
            for (uint i = 0u; i < halfRot; i++) {
                double exponent = (2.0 * i) / (rotDim > 0u ? rotDim : 1u);
                double invFreq = 1.0 / PowF64(ropeTheta, exponent);
                double angle = position * invFreq;
                double s, c;
                SinCosReduced(angle, out s, out c);
                double x0 = input[inOff + (int)i];
                double x1 = input[inOff + (int)(i + halfRot)];
                output[outOff + (int)i] = MacF64(x0 * c, -x1, s);
                output[outOff + (int)(i + halfRot)] = MacF64(x0 * s, x1, c);
            }
            for (uint i = rotDim; i < headDim; i++) output[outOff + (int)i] = input[inOff + (int)i];
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4CacheAppendF64(IkcFopGemma4AttnParams p, IkcFopGemma4KvCache cache, double[] kTok, double[] vTok, int pos)
        {
            IkcFopStatus st = Gemma4AttnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (cache == null || kTok == null || vTok == null || cache.KBuf == null || cache.VBuf == null || cache.PosBuf == null)
                return IkcFopStatus.ErrNullPtr;
            if (cache.HeadDim != p.HeadDim || cache.NumKvHeads != p.NumKvHeads || cache.IsSwa != p.IsSwa || cache.Capacity != p.KvCapacity)
                return IkcFopStatus.ErrCkptMismatch;
            if (pos < 0) return IkcFopStatus.ErrInvalidArg;
            if (p.IsSwa == 0 && cache.Count >= cache.Capacity) return IkcFopStatus.ErrBufferTooSmall;
            int tokElems = (int)(p.NumKvHeads * p.HeadDim);
            if (!CheckFiniteF64(kTok, tokElems) || !CheckFiniteF64(vTok, tokElems)) return IkcFopStatus.ErrNonFinite;

            uint slot = cache.Head;
            for (uint h = 0u; h < p.NumKvHeads; h++) {
                int sOff = (int)(h * p.HeadDim);
                int dOff = (int)((slot * p.NumKvHeads + h) * p.HeadDim);
                if (p.ApplyRope != 0) {
                    st = Gemma4ApplyRopeF64(kTok, sOff, p.HeadDim, pos, p.RopeTheta, p.RopePartialFactor, cache.KBuf, dOff);
                    if (st != IkcFopStatus.Ok) return st;
                } else {
                    Array.Copy(kTok, sOff, cache.KBuf, dOff, (int)p.HeadDim);
                }
                Array.Copy(vTok, sOff, cache.VBuf, dOff, (int)p.HeadDim);
            }
            cache.PosBuf[slot] = pos;
            cache.Head = (cache.Head + 1u) % cache.Capacity;
            if (cache.Count < cache.Capacity) cache.Count++;
            cache.TotalTokens++;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4AttendTokenF64(IkcFopGemma4AttnParams p, IkcFopGemma4KvCache cache, double[] qTok, int queryPos, double[] outF64)
        {
            IkcFopStatus st = Gemma4AttnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (cache == null || qTok == null || outF64 == null || cache.KBuf == null || cache.VBuf == null || cache.PosBuf == null)
                return IkcFopStatus.ErrNullPtr;
            if (cache.HeadDim != p.HeadDim || cache.NumKvHeads != p.NumKvHeads || cache.IsSwa != p.IsSwa || cache.Capacity != p.KvCapacity)
                return IkcFopStatus.ErrCkptMismatch;
            if (cache.Count == 0u || queryPos < 0) return IkcFopStatus.ErrBadShape;
            if (!CheckFiniteF64(qTok, (int)(p.NumQHeads * p.HeadDim))) return IkcFopStatus.ErrNonFinite;

            uint group = p.NumQHeads / p.NumKvHeads;
            double scale = p.AttnScale > 0.0 ? p.AttnScale : (1.0 / SqrtF64(p.HeadDim));
            var qRot = new double[FopGemma4HdGlobal];
            for (uint qh = 0u; qh < p.NumQHeads; qh++) {
                uint kvh = qh / group;
                int qOff = (int)(qh * p.HeadDim);
                double[] qUse = qTok;
                int qUseOff = qOff;
                if (p.ApplyRope != 0) {
                    st = Gemma4ApplyRopeF64(qTok, qOff, p.HeadDim, queryPos, p.RopeTheta, p.RopePartialFactor, qRot, 0);
                    if (st != IkcFopStatus.Ok) return st;
                    qUse = qRot;
                    qUseOff = 0;
                }
                int oOff = (int)(qh * p.HeadDim);
                Array.Clear(outF64, oOff, (int)p.HeadDim);
                double m = 0.0, denom = 0.0;
                bool haveAny = false;
                uint oldest = cache.Count == cache.Capacity ? cache.Head : 0u;
                for (uint i = 0u; i < cache.Count; i++) {
                    uint slot = (oldest + i) % cache.Capacity;
                    int kpos = cache.PosBuf[slot];
                    if (kpos > queryPos) continue;
                    if (p.IsSwa != 0 && (uint)(queryPos - kpos) >= p.SwaWindow) continue;
                    int kvOff = (int)((slot * p.NumKvHeads + kvh) * p.HeadDim);
                    double score = 0.0;
                    for (int d = 0; d < (int)p.HeadDim; d++) score = MacF64(score, qUse[qUseOff + d], cache.KBuf[kvOff + d]);
                    score *= scale;
                    if (!haveAny) {
                        m = score; denom = 1.0;
                        for (int d = 0; d < (int)p.HeadDim; d++) outF64[oOff + d] = cache.VBuf[kvOff + d];
                        haveAny = true;
                    } else if (score > m) {
                        double corr = ExpF64(m - score);
                        denom = denom * corr + 1.0;
                        for (int d = 0; d < (int)p.HeadDim; d++) outF64[oOff + d] = outF64[oOff + d] * corr + cache.VBuf[kvOff + d];
                        m = score;
                    } else {
                        double wt = ExpF64(score - m);
                        denom += wt;
                        for (int d = 0; d < (int)p.HeadDim; d++) outF64[oOff + d] = MacF64(outF64[oOff + d], wt, cache.VBuf[kvOff + d]);
                    }
                }
                if (!haveAny || !IsFiniteF64(denom) || denom <= 0.0) return IkcFopStatus.ErrBadShape;
                for (int d = 0; d < (int)p.HeadDim; d++) outF64[oOff + d] /= denom;
            }
            return IkcFopStatus.Ok;
        }

        static uint Gemma4Crc(double[] kBuf, double[] vBuf, int[] posBuf, int kvElems, int cap)
        {
            uint crc = 0u;
            crc = Crc32cDoubles(crc, kBuf, kvElems);
            crc = Crc32cDoubles(crc, vBuf, kvElems);
            crc = Crc32cInts(crc, posBuf, cap);
            return crc;
        }

        internal static IkcFopStatus Gemma4CkptSave(IkcFopGemma4KvCache cache, double[] kSnap, double[] vSnap, int[] posSnap, out IkcFopGemma4Ckpt outCkpt)
        {
            outCkpt = null;
            if (cache == null || kSnap == null || vSnap == null || posSnap == null || cache.KBuf == null || cache.VBuf == null || cache.PosBuf == null)
                return IkcFopStatus.ErrNullPtr;
            int kvElems = (int)(cache.Capacity * cache.NumKvHeads * cache.HeadDim);
            if (kSnap.Length < kvElems || vSnap.Length < kvElems || posSnap.Length < cache.Capacity)
                return IkcFopStatus.ErrBufferTooSmall;
            Array.Copy(cache.KBuf, kSnap, kvElems);
            Array.Copy(cache.VBuf, vSnap, kvElems);
            Array.Copy(cache.PosBuf, posSnap, (int)cache.Capacity);
            outCkpt = new IkcFopGemma4Ckpt {
                Magic = FopG4CkptMagic, HeadDim = cache.HeadDim, NumKvHeads = cache.NumKvHeads,
                Capacity = cache.Capacity, SwaWindow = cache.SwaWindow, TotalTokens = cache.TotalTokens,
                Count = cache.Count, Head = cache.Head, SharedKvSrcLayer = cache.SharedKvSrcLayer,
                DataCrc32c = Gemma4Crc(kSnap, vSnap, posSnap, kvElems, (int)cache.Capacity),
                IsSwa = cache.IsSwa, KSnap = kSnap, VSnap = vSnap, PosSnap = posSnap
            };
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4CkptRestore(IkcFopGemma4AttnParams p, IkcFopGemma4Ckpt ckpt, IkcFopGemma4KvCache dstCache)
        {
            IkcFopStatus st = Gemma4AttnValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (ckpt == null || dstCache == null || ckpt.KSnap == null || ckpt.VSnap == null || ckpt.PosSnap == null ||
                dstCache.KBuf == null || dstCache.VBuf == null || dstCache.PosBuf == null)
                return IkcFopStatus.ErrNullPtr;
            if (ckpt.Magic != FopG4CkptMagic) return IkcFopStatus.ErrBadMagic;
            if (ckpt.HeadDim != p.HeadDim || ckpt.NumKvHeads != p.NumKvHeads || ckpt.IsSwa != p.IsSwa ||
                ckpt.SwaWindow != p.SwaWindow || ckpt.Capacity != p.KvCapacity || ckpt.SharedKvSrcLayer != p.SharedKvSrcLayer ||
                dstCache.HeadDim != p.HeadDim || dstCache.Capacity != p.KvCapacity)
                return IkcFopStatus.ErrCkptMismatch;
            if (ckpt.Count > ckpt.Capacity || ckpt.Head >= ckpt.Capacity) return IkcFopStatus.ErrOobIndex;
            int kvElems = (int)(ckpt.Capacity * ckpt.NumKvHeads * ckpt.HeadDim);
            if (Gemma4Crc(ckpt.KSnap, ckpt.VSnap, ckpt.PosSnap, kvElems, (int)ckpt.Capacity) != ckpt.DataCrc32c)
                return IkcFopStatus.ErrCrcMismatch;
            Array.Copy(ckpt.KSnap, dstCache.KBuf, kvElems);
            Array.Copy(ckpt.VSnap, dstCache.VBuf, kvElems);
            Array.Copy(ckpt.PosSnap, dstCache.PosBuf, (int)ckpt.Capacity);
            dstCache.TotalTokens = ckpt.TotalTokens;
            dstCache.Count = ckpt.Count;
            dstCache.Head = ckpt.Head;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus Gemma4PleF64(IkcFopGemma4PleParams p, double[] hiddenIn, double[] pleEmbed, double[] pleProjW, double[] rmsW, double[] outF64, double[] scratchProj)
        {
            if (hiddenIn == null || pleEmbed == null || pleProjW == null || rmsW == null || outF64 == null || scratchProj == null)
                return IkcFopStatus.ErrNullPtr;
            if (p.HiddenDim == 0u || p.PleDim == 0u) return IkcFopStatus.ErrBadShape;
            if (p.IncludeHiddenResidual > 1 || p.IsPleHostMapped > 1 || p.Reserved0 != 0 || p.Reserved1 != 0)
                return IkcFopStatus.ErrInvalidArg;
            if (p.IncludeHiddenResidual != 0 && p.PleDim != p.HiddenDim) return IkcFopStatus.ErrBadShape;
            if (!IsFiniteF64(p.RmsEps) || p.RmsEps <= 0.0) return IkcFopStatus.ErrInvalidArg;
            if (scratchProj.Length < p.PleDim || outF64.Length < p.PleDim) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(hiddenIn, (int)p.HiddenDim) || !CheckFiniteF64(pleEmbed, (int)p.PleDim) ||
                !CheckFiniteF64(pleProjW, (int)(p.PleDim * p.HiddenDim)) || !CheckFiniteF64(rmsW, (int)p.PleDim))
                return IkcFopStatus.ErrNonFinite;

            double meanSq = 0.0;
            for (uint i = 0u; i < p.PleDim; i++) {
                double acc = 0.0;
                int rOff = (int)(i * p.HiddenDim);
                for (uint j = 0u; j < p.HiddenDim; j++) acc = MacF64(acc, pleProjW[rOff + (int)j], hiddenIn[j]);
                scratchProj[i] = acc;
                meanSq = MacF64(meanSq, acc, acc);
            }
            meanSq /= p.PleDim;
            double invRms = 1.0 / SqrtF64(meanSq + p.RmsEps);
            double invSqrtH = 1.0 / SqrtF64(p.HiddenDim);
            double invSqrt2 = 1.0 / SqrtF64(2.0);
            for (uint i = 0u; i < p.PleDim; i++) {
                double normed = (scratchProj[i] * invRms) * rmsW[i] * invSqrtH;
                double sum = normed + pleEmbed[i];
                if (p.IncludeHiddenResidual != 0) sum = hiddenIn[i] + sum;
                outF64[i] = sum * invSqrt2;
            }
            return IkcFopStatus.Ok;
        }

        // --- I4 Op 4: IKC-LORA-GGUF ---

        internal static IkcFopStatus LoraValidate(IkcFopLoraParams p)
        {
            if (p == null) return IkcFopStatus.ErrNullPtr;
            if (p.PreserveFlashAttn != 1) return IkcFopStatus.ErrContractViolation;
            if (p.BatchM == 0u || p.InK == 0u || p.Rank == 0u || p.NumAdapters == 0u || p.NumSlices == 0u || p.NumSlices > FopLoraMaxSlices)
                return IkcFopStatus.ErrBadShape;
            if (p.BaseIsQ4k > 1 || p.Reserved0 != 0 || p.Reserved1 != 0) return IkcFopStatus.ErrInvalidArg;
            if (p.BaseIsQ4k != 0 && (p.InK % FopQ4kSuperblockElems) != 0u) return IkcFopStatus.ErrBadAlign;
            if (!IsFiniteF64(p.Alpha)) return IkcFopStatus.ErrNonFinite;
            for (uint s = 0u; s < p.NumSlices; s++) if (p.SliceN[s] == 0u) return IkcFopStatus.ErrBadShape;
            return IkcFopStatus.Ok;
        }

        static IkcFopStatus FopQ4kDequantBlockF64(byte[] block, int off, double[] dst256)
        {
            ushort dBits = RdU16Le(block, off);
            ushort dmBits = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dBits) || !Fp16IsFinite(dmBits)) return IkcFopStatus.ErrNonFinite;
            double d = Fp16ToF64(dBits);
            double dmin = Fp16ToF64(dmBits);
            var sc = new byte[8];
            var mn = new byte[8];
            for (int j = 0; j < 4; j++) {
                sc[j] = (byte)(block[off + 4 + j] & 63u);
                mn[j] = (byte)(block[off + 8 + j] & 63u);
            }
            for (int j = 4; j < 8; j++) {
                sc[j] = (byte)((block[off + 4 + j + 4] & 0x0Fu) | (((uint)block[off + 4 + j - 4] >> 6) << 4));
                mn[j] = (byte)(((uint)block[off + 4 + j + 4] >> 4) | (((uint)block[off + 4 + j] >> 6) << 4));
            }
            int isIdx = 0;
            for (int group = 0; group < 4; group++) {
                double d1 = d * sc[isIdx], m1 = dmin * mn[isIdx];
                double d2 = d * sc[isIdx + 1], m2 = dmin * mn[isIdx + 1];
                int qOff = off + 16 + group * 32;
                int oOff = group * 64;
                for (int l = 0; l < 32; l++) {
                    dst256[oOff + l] = MacF64(-m1, d1, block[qOff + l] & 0x0Fu);
                    dst256[oOff + l + 32] = MacF64(-m2, d2, block[qOff + l] >> 4);
                }
                isIdx += 2;
            }
            return IkcFopStatus.Ok;
        }

        static IkcFopStatus LoraDotWRow(object wBase, uint rowIdx, uint inK, byte baseIsQ4k, double[] x, int xOff, out double outDot)
        {
            outDot = 0.0;
            double acc = 0.0;
            if (baseIsQ4k == 0) {
                var wf = wBase as double[];
                if (wf == null) return IkcFopStatus.ErrBadDtype;
                int rOff = (int)(rowIdx * inK);
                for (uint k = 0u; k < inK; k++) {
                    double wv = wf[rOff + (int)k];
                    if (!IsFiniteF64(wv)) return IkcFopStatus.ErrNonFinite;
                    acc = MacF64(acc, wv, x[xOff + (int)k]);
                }
            } else {
                var wb = wBase as byte[];
                if (wb == null) return IkcFopStatus.ErrBadDtype;
                uint nblk = inK / FopQ4kSuperblockElems;
                int rOff = (int)(rowIdx * nblk * FopQ4kSuperblockBytes);
                var dq = new double[FopQ4kSuperblockElems];
                for (uint b = 0u; b < nblk; b++) {
                    IkcFopStatus st = FopQ4kDequantBlockF64(wb, rOff + (int)(b * FopQ4kSuperblockBytes), dq);
                    if (st != IkcFopStatus.Ok) return st;
                    for (int i = 0; i < FopQ4kSuperblockElems; i++)
                        acc = MacF64(acc, dq[i], x[xOff + (int)b * FopQ4kSuperblockElems + i]);
                }
            }
            outDot = acc;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoraSeparateF64(IkcFopLoraParams p, double[] x, object[] wSlices, double[][] loraASlices, double[][] loraBSlices, uint[] reqAdapterIdxOpt, double[] outF64, double[] scratchZ)
        {
            IkcFopStatus st = LoraValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (x == null || wSlices == null || loraASlices == null || loraBSlices == null || outF64 == null || scratchZ == null)
                return IkcFopStatus.ErrNullPtr;
            if (scratchZ.Length < p.Rank) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(x, (int)(p.BatchM * p.InK))) return IkcFopStatus.ErrNonFinite;
            uint totalN = 0u;
            for (uint s = 0u; s < p.NumSlices; s++) {
                if (wSlices[s] == null || loraASlices[s] == null || loraBSlices[s] == null) return IkcFopStatus.ErrNullPtr;
                if (!CheckFiniteF64(loraASlices[s], (int)(p.NumAdapters * p.Rank * p.InK)) ||
                    !CheckFiniteF64(loraBSlices[s], (int)(p.NumAdapters * p.SliceN[s] * p.Rank)))
                    return IkcFopStatus.ErrNonFinite;
                totalN += p.SliceN[s];
            }
            if (reqAdapterIdxOpt != null) {
                for (uint m = 0u; m < p.BatchM; m++) {
                    uint aid = reqAdapterIdxOpt[m];
                    if (aid != FopLoraNoAdapter && aid >= p.NumAdapters) return IkcFopStatus.ErrOobIndex;
                }
            }
            double scale = p.Alpha / p.Rank;
            for (uint m = 0u; m < p.BatchM; m++) {
                uint aid = reqAdapterIdxOpt != null ? reqAdapterIdxOpt[m] : 0u;
                int xOff = (int)(m * p.InK);
                uint nOff = 0u;
                for (uint s = 0u; s < p.NumSlices; s++) {
                    uint ns = p.SliceN[s];
                    if (aid != FopLoraNoAdapter) {
                        int aBase = (int)(aid * p.Rank * p.InK);
                        for (uint r = 0u; r < p.Rank; r++) {
                            double z = 0.0;
                            for (uint k = 0u; k < p.InK; k++) z = MacF64(z, loraASlices[s][aBase + (int)(r * p.InK + k)], x[xOff + (int)k]);
                            scratchZ[r] = z;
                        }
                    }
                    for (uint n = 0u; n < ns; n++) {
                        double baseVal;
                        if ((st = LoraDotWRow(wSlices[s], n, p.InK, p.BaseIsQ4k, x, xOff, out baseVal)) != IkcFopStatus.Ok) return st;
                        double delta = 0.0;
                        if (aid != FopLoraNoAdapter) {
                            int bOff = (int)((aid * ns + n) * p.Rank);
                            for (uint r = 0u; r < p.Rank; r++) delta = MacF64(delta, loraBSlices[s][bOff + (int)r], scratchZ[r]);
                            delta *= scale;
                        }
                        outF64[(int)(m * totalN + nOff + n)] = baseVal + delta;
                    }
                    nOff += ns;
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoraSharedMergeF64(IkcFopLoraParams p, double[] x, object wMerged, double[] loraAShared, double[] loraBMerged, uint[] reqAdapterIdxOpt, double[] outF64, double[] scratchZ)
        {
            IkcFopStatus st = LoraValidate(p);
            if (st != IkcFopStatus.Ok) return st;
            if (x == null || wMerged == null || loraAShared == null || loraBMerged == null || outF64 == null || scratchZ == null)
                return IkcFopStatus.ErrNullPtr;
            if (scratchZ.Length < p.Rank) return IkcFopStatus.ErrBufferTooSmall;
            uint totalN = 0u;
            for (uint s = 0u; s < p.NumSlices; s++) totalN += p.SliceN[s];
            if (!CheckFiniteF64(x, (int)(p.BatchM * p.InK)) ||
                !CheckFiniteF64(loraAShared, (int)(p.NumAdapters * p.Rank * p.InK)) ||
                !CheckFiniteF64(loraBMerged, (int)(p.NumAdapters * totalN * p.Rank)))
                return IkcFopStatus.ErrNonFinite;
            if (reqAdapterIdxOpt != null) {
                for (uint m = 0u; m < p.BatchM; m++) {
                    uint aid = reqAdapterIdxOpt[m];
                    if (aid != FopLoraNoAdapter && aid >= p.NumAdapters) return IkcFopStatus.ErrOobIndex;
                }
            }
            double scale = p.Alpha / p.Rank;
            for (uint m = 0u; m < p.BatchM; m++) {
                uint aid = reqAdapterIdxOpt != null ? reqAdapterIdxOpt[m] : 0u;
                int xOff = (int)(m * p.InK);
                if (aid != FopLoraNoAdapter) {
                    int aBase = (int)(aid * p.Rank * p.InK);
                    for (uint r = 0u; r < p.Rank; r++) {
                        double z = 0.0;
                        for (uint k = 0u; k < p.InK; k++) z = MacF64(z, loraAShared[aBase + (int)(r * p.InK + k)], x[xOff + (int)k]);
                        scratchZ[r] = z;
                    }
                }
                for (uint n = 0u; n < totalN; n++) {
                    double baseVal;
                    if ((st = LoraDotWRow(wMerged, n, p.InK, p.BaseIsQ4k, x, xOff, out baseVal)) != IkcFopStatus.Ok) return st;
                    double delta = 0.0;
                    if (aid != FopLoraNoAdapter) {
                        int bOff = (int)((aid * totalN + n) * p.Rank);
                        for (uint r = 0u; r < p.Rank; r++) delta = MacF64(delta, loraBMerged[bOff + (int)r], scratchZ[r]);
                        delta *= scale;
                    }
                    outF64[(int)(m * totalN + n)] = baseVal + delta;
                }
            }
            return IkcFopStatus.Ok;
        }

        // --- I4 Op 5: IKC-LOOPED-CDB ---

        internal static IkcFopStatus LoopValidate(IkcFopLoopParams p, uint[] startLoop, uint[] endLoop)
        {
            if (p == null || startLoop == null || endLoop == null) return IkcFopStatus.ErrNullPtr;
            if (p.NumTokens == 0u || p.HiddenDim == 0u || p.FfnDim == 0u || p.NumLoops == 0u || p.NumLoops > FopLoopMaxDepth)
                return IkcFopStatus.ErrBadShape;
            for (uint r = 0u; r < p.NumLoops; r++) {
                if (p.ReuseKvFromLoop[r] != FopLoopNoReuse && p.ReuseKvFromLoop[r] >= r) return IkcFopStatus.ErrContractViolation;
                if (p.ReuseSparseFromLoop[r] != FopLoopNoReuse && p.ReuseSparseFromLoop[r] >= r) return IkcFopStatus.ErrContractViolation;
            }
            if (startLoop.Length < p.NumTokens || endLoop.Length < p.NumTokens) return IkcFopStatus.ErrBufferTooSmall;
            for (uint i = 0u; i < p.NumTokens; i++) {
                if (startLoop[i] > endLoop[i] || endLoop[i] > p.NumLoops) return IkcFopStatus.ErrOobIndex;
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoopScratchBytes(IkcFopLoopParams p, out ulong outBytes)
        {
            outBytes = 0UL;
            if (p == null) return IkcFopStatus.ErrNullPtr;
            if (p.NumTokens == 0u || p.HiddenDim == 0u || p.FfnDim == 0u || p.NumLoops == 0u || p.NumLoops > FopLoopMaxDepth)
                return IkcFopStatus.ErrBadShape;
            ulong bf = (ulong)p.NumTokens * p.FfnDim;
            ulong bh = (ulong)p.NumTokens * p.HiddenDim;
            ulong idsBytes = ((ulong)p.NumTokens * 4UL + 7UL) & ~7UL;
            outBytes = (bf + bh + p.NumTokens) * 8UL + idsBytes + 64UL;
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoopSequentialF64(IkcFopLoopParams p, uint[] startLoop, uint[] endLoop, double[] hInit, double[] wIn, double[] bIn, double[] wOut, double[] wGate, double[] bGate, double[] hOut, double[] scratch)
        {
            IkcFopStatus st = LoopValidate(p, startLoop, endLoop);
            if (st != IkcFopStatus.Ok) return st;
            if (hInit == null || wIn == null || bIn == null || wOut == null || wGate == null || bGate == null || hOut == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            ulong need;
            if ((st = LoopScratchBytes(p, out need)) != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < need) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(hInit, (int)(p.NumTokens * p.HiddenDim)) || !CheckFiniteF64(wIn, (int)(p.FfnDim * p.HiddenDim)) ||
                !CheckFiniteF64(bIn, (int)p.FfnDim) || !CheckFiniteF64(wOut, (int)(p.HiddenDim * p.FfnDim)) ||
                !CheckFiniteF64(wGate, (int)(p.NumLoops * p.HiddenDim)) || !CheckFiniteF64(bGate, (int)p.NumLoops))
                return IkcFopStatus.ErrNonFinite;

            int hDim = (int)p.HiddenDim, fDim = (int)p.FfnDim;
            var actTmp = new double[fDim];
            var deltaTmp = new double[hDim];
            for (uint i = 0u; i < p.NumTokens; i++) {
                int hOff = (int)i * hDim;
                Array.Copy(hInit, hOff, hOut, hOff, hDim);
                for (uint r = startLoop[i]; r < endLoop[i]; r++) {
                    int wgOff = (int)r * hDim;
                    for (int d = 0; d < fDim; d++) {
                        double acc = bIn[d];
                        int rOff = d * hDim;
                        for (int k = 0; k < hDim; k++) acc = MacF64(acc, wIn[rOff + k], hOut[hOff + k]);
                        actTmp[d] = SiluF64(acc);
                    }
                    double gLin = bGate[r];
                    for (int k = 0; k < hDim; k++) gLin = MacF64(gLin, wGate[wgOff + k], hOut[hOff + k]);
                    double gVal = SigmoidF64(gLin);
                    for (int k = 0; k < hDim; k++) {
                        double fv = 0.0;
                        int rOff = k * fDim;
                        for (int d = 0; d < fDim; d++) fv = MacF64(fv, wOut[rOff + d], actTmp[d]);
                        deltaTmp[k] = gVal * fv;
                    }
                    for (int k = 0; k < hDim; k++) hOut[hOff + k] += deltaTmp[k];
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoopCdbF64(IkcFopLoopParams p, uint[] startLoop, uint[] endLoop, double[] hInit, double[] wIn, double[] bIn, double[] wOut, double[] wGate, double[] bGate, double[] hOut, double[] outDeltasOpt, double[] scratch)
        {
            IkcFopStatus st = LoopValidate(p, startLoop, endLoop);
            if (st != IkcFopStatus.Ok) return st;
            if (hInit == null || wIn == null || bIn == null || wOut == null || wGate == null || bGate == null || hOut == null || scratch == null)
                return IkcFopStatus.ErrNullPtr;
            ulong need;
            if ((st = LoopScratchBytes(p, out need)) != IkcFopStatus.Ok) return st;
            if ((ulong)scratch.Length * 8UL < need) return IkcFopStatus.ErrBufferTooSmall;
            if (!CheckFiniteF64(hInit, (int)(p.NumTokens * p.HiddenDim)) || !CheckFiniteF64(wIn, (int)(p.FfnDim * p.HiddenDim)) ||
                !CheckFiniteF64(bIn, (int)p.FfnDim) || !CheckFiniteF64(wOut, (int)(p.HiddenDim * p.FfnDim)) ||
                !CheckFiniteF64(wGate, (int)(p.NumLoops * p.HiddenDim)) || !CheckFiniteF64(bGate, (int)p.NumLoops))
                return IkcFopStatus.ErrNonFinite;

            int hDim = (int)p.HiddenDim, fDim = (int)p.FfnDim, nTok = (int)p.NumTokens;
            var actBatch = new double[nTok * fDim];
            var deltaBatch = new double[nTok * hDim];
            var gateBatch = new double[nTok];
            var activeIds = new uint[nTok];

            Array.Copy(hInit, hOut, nTok * hDim);
            if (outDeltasOpt != null) Array.Clear(outDeltasOpt, 0, (int)(p.NumTokens * p.NumLoops * p.HiddenDim));

            for (uint wave = 0u; wave < p.NumLoops; wave++) {
                int nAct = 0;
                for (uint i = 0u; i < p.NumTokens; i++) {
                    if (startLoop[i] + wave < endLoop[i]) activeIds[nAct++] = i;
                }
                if (nAct == 0) break;

                for (int a = 0; a < nAct; a++) {
                    int hOff = (int)activeIds[a] * hDim;
                    int actOff = a * fDim;
                    for (int d = 0; d < fDim; d++) {
                        double acc = bIn[d];
                        int rOff = d * hDim;
                        for (int k = 0; k < hDim; k++) acc = MacF64(acc, wIn[rOff + k], hOut[hOff + k]);
                        actBatch[actOff + d] = SiluF64(acc);
                    }
                }
                for (int a = 0; a < nAct; a++) {
                    uint tid = activeIds[a];
                    uint r = startLoop[tid] + wave;
                    int hOff = (int)tid * hDim;
                    int wgOff = (int)r * hDim;
                    double gLin = bGate[r];
                    for (int k = 0; k < hDim; k++) gLin = MacF64(gLin, wGate[wgOff + k], hOut[hOff + k]);
                    gateBatch[a] = SigmoidF64(gLin);
                }
                for (int a = 0; a < nAct; a++) {
                    double gv = gateBatch[a];
                    int actOff = a * fDim;
                    int dOff = a * hDim;
                    for (int k = 0; k < hDim; k++) {
                        double fv = 0.0;
                        int rOff = k * fDim;
                        for (int d = 0; d < fDim; d++) fv = MacF64(fv, wOut[rOff + d], actBatch[actOff + d]);
                        deltaBatch[dOff + k] = gv * fv;
                    }
                }
                for (int a = 0; a < nAct; a++) {
                    uint tid = activeIds[a];
                    uint r = startLoop[tid] + wave;
                    int hOff = (int)tid * hDim;
                    int dOff = a * hDim;
                    for (int k = 0; k < hDim; k++) hOut[hOff + k] += deltaBatch[dOff + k];
                    if (outDeltasOpt != null) {
                        Array.Copy(deltaBatch, dOff, outDeltasOpt, (int)((tid * p.NumLoops + r) * p.HiddenDim), hDim);
                    }
                }
            }
            return IkcFopStatus.Ok;
        }

        internal static IkcFopStatus LoopReplayDeltasF64(IkcFopLoopParams p, uint[] startLoop, uint[] endLoop, double[] hCkpt, double[] deltas, double[] hOut)
        {
            IkcFopStatus st = LoopValidate(p, startLoop, endLoop);
            if (st != IkcFopStatus.Ok) return st;
            if (hCkpt == null || deltas == null || hOut == null) return IkcFopStatus.ErrNullPtr;
            int hDim = (int)p.HiddenDim;
            if (!CheckFiniteF64(hCkpt, (int)(p.NumTokens * p.HiddenDim)) || !CheckFiniteF64(deltas, (int)(p.NumTokens * p.NumLoops * p.HiddenDim)))
                return IkcFopStatus.ErrNonFinite;
            for (uint i = 0u; i < p.NumTokens; i++) {
                int hOff = (int)i * hDim;
                Array.Copy(hCkpt, hOff, hOut, hOff, hDim);
                for (uint r = startLoop[i]; r < endLoop[i]; r++) {
                    int dOff = (int)((i * p.NumLoops + r) * p.HiddenDim);
                    for (int k = 0; k < hDim; k++) hOut[hOff + k] += deltas[dOff + k];
                }
            }
            return IkcFopStatus.Ok;
        }

        // =====================================================================
        // I5: EXL3 (mul1), WHT128, MUL_MAT_ID, KV Page, 4-Tap Draft, Verify Parity
        // =====================================================================

        internal static string Ikc5StatusStr(Ikc5Status st)
        {
            switch (st) {
                case Ikc5Status.Ok: return "OK";
                case Ikc5Status.ErrNull: return "ERR_NULL";
                case Ikc5Status.ErrInvalidArg: return "ERR_INVALID_ARG";
                case Ikc5Status.ErrUnsupportedCodebook: return "ERR_UNSUPPORTED_CODEBOOK";
                case Ikc5Status.ErrBadBpw: return "ERR_BAD_BPW";
                case Ikc5Status.ErrBadAlign: return "ERR_BAD_ALIGN";
                case Ikc5Status.ErrBufferTooSmall: return "ERR_BUFFER_TOO_SMALL";
                case Ikc5Status.ErrOverflow: return "ERR_OVERFLOW";
                case Ikc5Status.ErrOobExpert: return "ERR_OOB_EXPERT";
                case Ikc5Status.ErrNegExpert: return "ERR_NEG_EXPERT";
                case Ikc5Status.ErrDupTokenExpert: return "ERR_DUP_TOKEN_EXPERT";
                case Ikc5Status.ErrBadMagic: return "ERR_BAD_MAGIC";
                case Ikc5Status.ErrBadVersion: return "ERR_BAD_VERSION";
                case Ikc5Status.ErrBadFormat: return "ERR_BAD_FORMAT";
                case Ikc5Status.ErrCrcMismatch: return "ERR_CRC_MISMATCH";
                case Ikc5Status.ErrLayoutOverlap: return "ERR_LAYOUT_OVERLAP";
                case Ikc5Status.ErrNonFinite: return "ERR_NON_FINITE";
                case Ikc5Status.ErrBadFusedSlices: return "ERR_BAD_FUSED_SLICES";
                case Ikc5Status.ErrDstCollision: return "ERR_DST_COLLISION";
                default: return "ERR_UNKNOWN";
            }
        }

        internal static string Ikc5FlipClassStr(Ikc5FlipClass fc)
        {
            switch (fc) {
                case Ikc5FlipClass.NoneStable: return "NONE_STABLE";
                case Ikc5FlipClass.NearTieStable: return "NEAR_TIE_STABLE";
                case Ikc5FlipClass.NearTieExact: return "NEAR_TIE_EXACT";
                case Ikc5FlipClass.NearTiePrecision: return "NEAR_TIE_PRECISION";
                case Ikc5FlipClass.QuantCollapse: return "QUANT_COLLAPSE";
                case Ikc5FlipClass.HardDivergence: return "HARD_DIVERGENCE";
                case Ikc5FlipClass.NonFinite: return "NON_FINITE";
                default: return "UNKNOWN";
            }
        }

        internal static double Ikc5LocalUlpF64(double x, uint dtype)
        {
            if (!IsFiniteF64(x)) return 0.0;
            int minExp, mantBits;
            switch (dtype) {
                case Ikc5DtypeFp16: minExp = -14; mantBits = 10; break;
                case Ikc5DtypeBf16: minExp = -126; mantBits = 7; break;
                case Ikc5DtypeFp32: minExp = -126; mantBits = 23; break;
                default: return 0.0;
            }
            ulong bits = F64ToU64(AbsF64(x));
            uint bexp = (uint)((bits >> 52) & 0x7FFu);
            if (bexp == 0u) return Pow2NormalF64(minExp - mantBits);
            int exp2 = (int)bexp - 1023;
            if (exp2 < minExp) return Pow2NormalF64(minExp - mantBits);
            if (exp2 > 1023) exp2 = 1023;
            return Pow2NormalF64(exp2 - mantBits);
        }

        static double Pow2NormalF64(int exp2)
        {
            if (exp2 < -1022 || exp2 > 1023) return 0.0;
            return U64ToF64((ulong)(exp2 + 1023) << 52);
        }

        static uint BitReadLsb(byte[] buf, uint bitPos, uint width)
        {
            uint val = 0u;
            for (uint k = 0u; k < width; k++) {
                uint bp = bitPos + k;
                uint bit = ((uint)buf[bp >> 3] >> (int)(bp & 7u)) & 1u;
                val |= bit << (int)k;
            }
            return val;
        }

        static void BitWriteLsb(byte[] buf, uint bitPos, uint width, uint val)
        {
            for (uint k = 0u; k < width; k++) {
                uint bp = bitPos + k;
                if (((val >> (int)k) & 1u) != 0u)
                    buf[bp >> 3] = (byte)(buf[bp >> 3] | (byte)(1u << (int)(bp & 7u)));
            }
        }

        internal static Ikc5Status Wht128ButterflyF64(double[] input, double[] output, bool normalize)
        {
            if (input == null || output == null) return Ikc5Status.ErrNull;
            if (!CheckFiniteF64(input, Ikc5WhtN) || output.Length < Ikc5WhtN) return input.Length < Ikc5WhtN || output.Length < Ikc5WhtN ? Ikc5Status.ErrBufferTooSmall : Ikc5Status.ErrNonFinite;
            var buf = new double[Ikc5WhtN];
            Array.Copy(input, buf, Ikc5WhtN);
            for (int step = 1; step < Ikc5WhtN; step <<= 1) {
                int span = step << 1;
                for (int baseIdx = 0; baseIdx < Ikc5WhtN; baseIdx += span) {
                    for (int j = 0; j < step; j++) {
                        double a = buf[baseIdx + j];
                        double b = buf[baseIdx + j + step];
                        buf[baseIdx + j] = a + b;
                        buf[baseIdx + j + step] = a - b;
                    }
                }
            }
            if (normalize) {
                double s = U64ToF64(Ikc5InvSqrt128Bits);
                for (int i = 0; i < Ikc5WhtN; i++) buf[i] *= s;
            }
            Array.Copy(buf, output, Ikc5WhtN);
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Wht128NaiveRefF64(double[] input, double[] output, bool normalize)
        {
            if (input == null || output == null) return Ikc5Status.ErrNull;
            if (input.Length < Ikc5WhtN || output.Length < Ikc5WhtN) return Ikc5Status.ErrBufferTooSmall;
            if (!CheckFiniteF64(input, Ikc5WhtN)) return Ikc5Status.ErrNonFinite;
            double scale = normalize ? U64ToF64(Ikc5InvSqrt128Bits) : 1.0;
            var tmp = new double[Ikc5WhtN];
            for (uint r = 0u; r < Ikc5WhtN; r++) {
                double acc = 0.0;
                for (uint c = 0u; c < Ikc5WhtN; c++) {
                    acc = (Popcount32(r & c) & 1u) == 0u ? acc + input[c] : acc - input[c];
                }
                tmp[r] = acc * scale;
            }
            Array.Copy(tmp, output, Ikc5WhtN);
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Wht128UnpackSignBits(uint[] packedBits, sbyte[] outSignPm1)
        {
            if (packedBits == null || outSignPm1 == null) return Ikc5Status.ErrNull;
            if (packedBits.Length < 4 || outSignPm1.Length < Ikc5WhtN) return Ikc5Status.ErrBufferTooSmall;
            for (int w = 0; w < 4; w++) {
                uint word = packedBits[w];
                for (int b = 0; b < 32; b++)
                    outSignPm1[(w << 5) + b] = ((word >> b) & 1u) != 0u ? (sbyte)-1 : (sbyte)1;
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Wht128ApplySignedF64(double[] input, sbyte[] signPm1, bool preSign, double[] output, bool normalize)
        {
            if (input == null || signPm1 == null || output == null) return Ikc5Status.ErrNull;
            if (input.Length < Ikc5WhtN || signPm1.Length < Ikc5WhtN || output.Length < Ikc5WhtN) return Ikc5Status.ErrBufferTooSmall;
            for (int i = 0; i < Ikc5WhtN; i++) {
                if (signPm1[i] != 1 && signPm1[i] != -1) return Ikc5Status.ErrInvalidArg;
                if (!IsFiniteF64(input[i])) return Ikc5Status.ErrNonFinite;
            }
            var tmp = new double[Ikc5WhtN];
            if (preSign) {
                for (int i = 0; i < Ikc5WhtN; i++) tmp[i] = signPm1[i] > 0 ? input[i] : -input[i];
                return Wht128ButterflyF64(tmp, output, normalize);
            }
            Ikc5Status st = Wht128ButterflyF64(input, tmp, normalize);
            if (st != Ikc5Status.Ok) return st;
            for (int i = 0; i < Ikc5WhtN; i++) output[i] = signPm1[i] > 0 ? tmp[i] : -tmp[i];
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Wht128CheckInvolutionF64(double[] input, out double maxAbsErr)
        {
            maxAbsErr = 0.0;
            if (input == null) return Ikc5Status.ErrNull;
            var s1 = new double[Ikc5WhtN];
            var s2 = new double[Ikc5WhtN];
            Ikc5Status st = Wht128ButterflyF64(input, s1, false);
            if (st != Ikc5Status.Ok) return st;
            st = Wht128ButterflyF64(s1, s2, false);
            if (st != Ikc5Status.Ok) return st;
            double mx = 0.0;
            for (int i = 0; i < Ikc5WhtN; i++) {
                double e = AbsF64(s2[i] - 128.0 * input[i]);
                if (e > mx) mx = e;
            }
            maxAbsErr = mx;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Exl3Mul1Cfg Exl3InitSynthMul1Cfg()
        {
            return new Ikc5Exl3Mul1Cfg {
                CodebookId = (uint)Ikc5Exl3Codebook.Mul1,
                MulConst = Ikc5Exl3SynthMul1Const,
                StateBits = Ikc5Exl3SynthStateBits,
                OutMantBits = Ikc5Exl3SynthMantBits,
                Scale = U64ToF64(Ikc5Exl3SynthScaleBits),
                IsSyntheticDemo = 1u
            };
        }

        internal static Ikc5Status Exl3ValidateCfg(Ikc5Exl3Mul1Cfg cfg)
        {
            if (cfg.CodebookId != (uint)Ikc5Exl3Codebook.Mul1) return Ikc5Status.ErrUnsupportedCodebook;
            if ((cfg.MulConst & 1u) == 0u) return Ikc5Status.ErrInvalidArg;
            if (cfg.StateBits < 8u || cfg.StateBits > 16u) return Ikc5Status.ErrInvalidArg;
            if (cfg.OutMantBits < 1u || cfg.OutMantBits > 16u) return Ikc5Status.ErrInvalidArg;
            if (!IsFiniteF64(cfg.Scale) || cfg.Scale <= 0.0) return Ikc5Status.ErrInvalidArg;
            if (cfg.IsSyntheticDemo > 1u) return Ikc5Status.ErrInvalidArg;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3TileBitsAndBytes(uint bpwX100, out uint totalBits, out int outBytes)
        {
            totalBits = 0u;
            outBytes = 0;
            if (bpwX100 < Ikc5Exl3MinBpwX100 || bpwX100 > Ikc5Exl3MaxBpwX100) return Ikc5Status.ErrBadBpw;
            totalBits = ((uint)Ikc5Exl3TileElems * bpwX100 + 99u) / 100u;
            outBytes = (int)((totalBits + 7u) / 8u);
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3PackTile16x16U8(uint bpw, byte[] syms, byte[] outTile)
        {
            if (syms == null || outTile == null) return Ikc5Status.ErrNull;
            if (bpw < Ikc5Exl3MinIntBpw || bpw > Ikc5Exl3MaxIntBpw) return Ikc5Status.ErrBadBpw;
            int req = (int)bpw * 32;
            if (syms.Length < Ikc5Exl3TileElems || outTile.Length < req) return Ikc5Status.ErrBufferTooSmall;
            uint maxSym = (1u << (int)bpw) - 1u;
            for (int i = 0; i < Ikc5Exl3TileElems; i++) if (syms[i] > maxSym) return Ikc5Status.ErrInvalidArg;
            Array.Clear(outTile, 0, req);
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) BitWriteLsb(outTile, i * bpw, bpw, syms[i]);
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3UnpackTile16x16U8(uint bpw, byte[] tile, byte[] outSyms)
        {
            if (tile == null || outSyms == null) return Ikc5Status.ErrNull;
            if (bpw < Ikc5Exl3MinIntBpw || bpw > Ikc5Exl3MaxIntBpw) return Ikc5Status.ErrBadBpw;
            int req = (int)bpw * 32;
            if (tile.Length < req || outSyms.Length < Ikc5Exl3TileElems) return Ikc5Status.ErrBufferTooSmall;
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) outSyms[i] = (byte)BitReadLsb(tile, i * bpw, bpw);
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3PackTile16x16Frac(uint bpwX100, ushort[] syms, byte[] outTile)
        {
            if (syms == null || outTile == null) return Ikc5Status.ErrNull;
            uint totalBits;
            int reqBytes;
            Ikc5Status st = Exl3TileBitsAndBytes(bpwX100, out totalBits, out reqBytes);
            if (st != Ikc5Status.Ok) return st;
            if (syms.Length < Ikc5Exl3TileElems || outTile.Length < reqBytes) return Ikc5Status.ErrBufferTooSmall;
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) {
                uint b0 = (i * totalBits) / (uint)Ikc5Exl3TileElems;
                uint b1 = ((i + 1u) * totalBits) / (uint)Ikc5Exl3TileElems;
                uint maxSym = (1u << (int)(b1 - b0)) - 1u;
                if (syms[i] > maxSym) return Ikc5Status.ErrInvalidArg;
            }
            Array.Clear(outTile, 0, reqBytes);
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) {
                uint b0 = (i * totalBits) / (uint)Ikc5Exl3TileElems;
                uint b1 = ((i + 1u) * totalBits) / (uint)Ikc5Exl3TileElems;
                BitWriteLsb(outTile, b0, b1 - b0, syms[i]);
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3UnpackTile16x16Frac(uint bpwX100, byte[] tile, ushort[] outSyms)
        {
            if (tile == null || outSyms == null) return Ikc5Status.ErrNull;
            uint totalBits;
            int reqBytes;
            Ikc5Status st = Exl3TileBitsAndBytes(bpwX100, out totalBits, out reqBytes);
            if (st != Ikc5Status.Ok) return st;
            if (tile.Length < reqBytes || outSyms.Length < Ikc5Exl3TileElems) return Ikc5Status.ErrBufferTooSmall;
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) {
                uint b0 = (i * totalBits) / (uint)Ikc5Exl3TileElems;
                uint b1 = ((i + 1u) * totalBits) / (uint)Ikc5Exl3TileElems;
                outSyms[i] = (ushort)BitReadLsb(tile, b0, b1 - b0);
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3Mul1DecodeSymF64(Ikc5Exl3Mul1Cfg cfg, uint trellisState, out double outVal)
        {
            outVal = 0.0;
            Ikc5Status st = Exl3ValidateCfg(cfg);
            if (st != Ikc5Status.Ok) return st;
            uint stateMask = (1u << (int)cfg.StateBits) - 1u;
            uint masked = trellisState & stateMask;
            uint h = unchecked(masked * cfg.MulConst);
            uint top = h >> (int)(32u - cfg.OutMantBits);
            uint signBit = 1u << (int)(cfg.OutMantBits - 1u);
            int signedQ = (int)top - (int)(top & signBit) - (int)(top & signBit);
            outVal = signedQ * cfg.Scale;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3Mul1DecodeTile16x16F64(Ikc5Exl3Mul1Cfg cfg, uint bpwX100, byte[] tileBytes, uint initialState, double[] out16x16)
        {
            if (tileBytes == null || out16x16 == null) return Ikc5Status.ErrNull;
            Ikc5Status st = Exl3ValidateCfg(cfg);
            if (st != Ikc5Status.Ok) return st;
            uint totalBits;
            int reqBytes;
            if ((st = Exl3TileBitsAndBytes(bpwX100, out totalBits, out reqBytes)) != Ikc5Status.Ok) return st;
            if (tileBytes.Length < reqBytes || out16x16.Length < Ikc5Exl3TileElems) return Ikc5Status.ErrBufferTooSmall;
            uint stateMask = (1u << (int)cfg.StateBits) - 1u;
            uint state = initialState & stateMask;
            for (uint i = 0u; i < Ikc5Exl3TileElems; i++) {
                uint b0 = (i * totalBits) / (uint)Ikc5Exl3TileElems;
                uint b1 = ((i + 1u) * totalBits) / (uint)Ikc5Exl3TileElems;
                uint w = b1 - b0;
                uint sym = BitReadLsb(tileBytes, b0, w);
                state = ((state << (int)w) | sym) & stateMask;
                double dec;
                st = Exl3Mul1DecodeSymF64(cfg, state, out dec);
                if (st != Ikc5Status.Ok) return st;
                out16x16[i] = dec;
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3ValidateFusedSlices(Ikc5Exl3FusedDesc desc, out Ikc5Exl3FusedLayout outLayout)
        {
            outLayout = null;
            if (desc == null) return Ikc5Status.ErrNull;
            if (desc.NumSlices < 1u || desc.NumSlices > Ikc5Exl3MaxFusedSlices) return Ikc5Status.ErrBadFusedSlices;
            if (desc.AlignN == 0u || (desc.AlignN % Ikc5Exl3TileSide) != 0u) return Ikc5Status.ErrBadAlign;
            var lo = new Ikc5Exl3FusedLayout();
            ulong sum = 0UL;
            for (uint s = 0u; s < desc.NumSlices; s++) {
                uint sn = desc.SliceN[s];
                if (sn == 0u) return Ikc5Status.ErrBadFusedSlices;
                if ((sn % desc.AlignN) != 0u) return Ikc5Status.ErrBadAlign;
                if (sum > uint.MaxValue) return Ikc5Status.ErrOverflow;
                lo.SvhOffset[s] = (uint)sum;
                lo.TileColOffset[s] = (uint)(sum / Ikc5Exl3TileSide);
                if (AddU64Ovf(sum, sn, out sum)) return Ikc5Status.ErrOverflow;
            }
            for (uint s = desc.NumSlices; s < Ikc5Exl3MaxFusedSlices; s++) {
                if (desc.SliceN[s] != 0u) return Ikc5Status.ErrBadFusedSlices;
            }
            if (sum != desc.TotalN) return Ikc5Status.ErrBadFusedSlices;
            outLayout = lo;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Exl3Tile16x16GemmF64(uint mRows, double[] aMx16, double[] w16x16, double[] cMx16)
        {
            if (aMx16 == null || w16x16 == null || cMx16 == null) return Ikc5Status.ErrNull;
            if (mRows == 0u) return Ikc5Status.ErrInvalidArg;
            if (w16x16.Length < Ikc5Exl3TileElems || aMx16.Length < mRows * 16u || cMx16.Length < mRows * 16u)
                return Ikc5Status.ErrBufferTooSmall;
            if (!CheckFiniteF64(w16x16, Ikc5Exl3TileElems) || !CheckFiniteF64(aMx16, (int)(mRows * 16u)))
                return Ikc5Status.ErrNonFinite;
            for (uint m = 0u; m < mRows; m++) {
                int rOff = (int)(m * 16u);
                for (int n = 0; n < 16; n++) {
                    double acc = 0.0;
                    for (int k = 0; k < 16; k++) acc += aMx16[rOff + k] * w16x16[k * 16 + n];
                    cMx16[rOff + n] = acc;
                }
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status ValidateMulMatIdSrc2(Ikc5MulMatIdDesc desc, byte[] src2Bytes, byte[] seenScratch, out Ikc5MulMatIdReport report)
        {
            report = default(Ikc5MulMatIdReport);
            if (src2Bytes == null) return Ikc5Status.ErrNull;
            if (desc.NumTokens == 0u || desc.TopK == 0u || desc.NumExperts == 0u ||
                desc.HiddenK == 0u || desc.OutN == 0u || desc.AlignK == 0u || desc.AlignN == 0u ||
                desc.Src2ElemStride == 0UL || desc.RejectDuplicates > 1 || desc.AllowNeg1Sentinel > 1 ||
                desc.TopK > desc.NumExperts)
                return Ikc5Status.ErrInvalidArg;
            ulong totalPairs;
            if (MulU64Ovf(desc.NumTokens, desc.TopK, out totalPairs) || totalPairs > uint.MaxValue) return Ikc5Status.ErrOverflow;
            if ((desc.HiddenK % desc.AlignK) != 0u || (desc.OutN % desc.AlignN) != 0u) return Ikc5Status.ErrBadAlign;
            if (!IsPow2U32(desc.WeightAlignBytes)) return Ikc5Status.ErrBadAlign;
            if (desc.Src2RowStrideBytes == 0UL || (desc.Src2RowStrideBytes % 4UL) != 0UL) return Ikc5Status.ErrBadAlign;

            ulong offLast, rowSpan, lastRowOff, reqSrc2, reqWRows, reqWeights;
            if (MulU64Ovf(desc.TopK - 1u, desc.Src2ElemStride, out offLast) ||
                MulU64Ovf(offLast, 4UL, out offLast) || AddU64Ovf(offLast, 4UL, out rowSpan))
                return Ikc5Status.ErrOverflow;
            if (desc.Src2RowStrideBytes < rowSpan) return Ikc5Status.ErrBadAlign;
            if (MulU64Ovf(desc.NumTokens - 1u, desc.Src2RowStrideBytes, out lastRowOff) ||
                AddU64Ovf(lastRowOff, rowSpan, out reqSrc2))
                return Ikc5Status.ErrOverflow;
            if (desc.WeightRowStrideBytes < desc.MinRowBytes || desc.WeightRowStrideBytes == 0UL) return Ikc5Status.ErrBufferTooSmall;
            if ((desc.WeightRowStrideBytes % desc.WeightAlignBytes) != 0UL || (desc.WeightExpertStrideBytes % desc.WeightAlignBytes) != 0UL)
                return Ikc5Status.ErrBadAlign;
            if (MulU64Ovf(desc.OutN, desc.WeightRowStrideBytes, out reqWRows)) return Ikc5Status.ErrOverflow;
            ulong minExpSlab = Math.Max(reqWRows, desc.MinExpertBytes);
            if (desc.WeightExpertStrideBytes < minExpSlab) return Ikc5Status.ErrBufferTooSmall;
            if (MulU64Ovf(desc.NumExperts - 1u, desc.WeightExpertStrideBytes, out reqWeights) ||
                AddU64Ovf(reqWeights, minExpSlab, out reqWeights))
                return Ikc5Status.ErrOverflow;

            int bitsetBytes = (int)((desc.NumExperts - 1u) >> 3) + 1;
            if (seenScratch != null) {
                if (seenScratch.Length < bitsetBytes) return Ikc5Status.ErrBufferTooSmall;
                Array.Clear(seenScratch, 0, seenScratch.Length);
            }
            report.Status = Ikc5Status.Ok;
            report.RequiredSrc2Bytes = reqSrc2;
            report.RequiredWeightsBytes = reqWeights;
            if (desc.Src2TotalBytes < reqSrc2 || desc.WeightsTotalBytes < reqWeights || (ulong)src2Bytes.Length < reqSrc2) {
                report.Status = Ikc5Status.ErrBufferTooSmall;
                return Ikc5Status.ErrBufferTooSmall;
            }

            bool fastRowBitset = seenScratch != null && seenScratch.Length >= bitsetBytes * 2;
            uint dupCount = 0u, maskedCount = 0u, activePairs = 0u, uniqueExperts = 0u;
            for (uint tok = 0u; tok < desc.NumTokens; tok++) {
                int rowOff = (int)((ulong)tok * desc.Src2RowStrideBytes);
                if (fastRowBitset) Array.Clear(seenScratch, bitsetBytes, bitsetBytes);
                for (uint slot = 0u; slot < desc.TopK; slot++) {
                    int elemOff = rowOff + (int)((ulong)slot * desc.Src2ElemStride * 4UL);
                    int eid = RdI32Le(src2Bytes, elemOff);
                    if (eid < 0) {
                        if (desc.AllowNeg1Sentinel != 0 && eid == -1) { maskedCount++; continue; }
                        report.Status = Ikc5Status.ErrNegExpert;
                        report.BadToken = tok; report.BadSlot = slot; report.BadExpertId = eid;
                        return Ikc5Status.ErrNegExpert;
                    }
                    if ((uint)eid >= desc.NumExperts) {
                        report.Status = Ikc5Status.ErrOobExpert;
                        report.BadToken = tok; report.BadSlot = slot; report.BadExpertId = eid;
                        return Ikc5Status.ErrOobExpert;
                    }
                    bool isDup = false;
                    if (fastRowBitset) {
                        int bi = bitsetBytes + (eid >> 3);
                        byte mask = (byte)(1u << (eid & 7));
                        if ((seenScratch[bi] & mask) != 0) isDup = true;
                        else seenScratch[bi] = (byte)(seenScratch[bi] | mask);
                    } else {
                        for (uint prev = 0u; prev < slot; prev++) {
                            int prevOff = rowOff + (int)((ulong)prev * desc.Src2ElemStride * 4UL);
                            if (RdI32Le(src2Bytes, prevOff) == eid) { isDup = true; break; }
                        }
                    }
                    if (isDup) {
                        dupCount++;
                        if (desc.RejectDuplicates != 0) {
                            report.Status = Ikc5Status.ErrDupTokenExpert;
                            report.BadToken = tok; report.BadSlot = slot; report.BadExpertId = eid;
                            report.DuplicateCount = dupCount; report.MaskedCount = maskedCount; report.ActivePairs = activePairs;
                            return Ikc5Status.ErrDupTokenExpert;
                        }
                    }
                    if (seenScratch != null) {
                        int bi = eid >> 3;
                        byte mask = (byte)(1u << (eid & 7));
                        if ((seenScratch[bi] & mask) == 0) {
                            seenScratch[bi] = (byte)(seenScratch[bi] | mask);
                            uniqueExperts++;
                        }
                    }
                    activePairs++;
                }
            }
            report.DuplicateCount = dupCount;
            report.MaskedCount = maskedCount;
            report.ActivePairs = activePairs;
            report.UniqueExpertsUsed = uniqueExperts;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status ValidateMulMatIdDstMap(uint numTokens, uint topK, uint dstRows, int[] dstRowMap, byte allowNeg1Sentinel, byte[] seenDstScratch, out uint outBadPairIdx)
        {
            outBadPairIdx = 0u;
            if (dstRowMap == null || seenDstScratch == null) return Ikc5Status.ErrNull;
            if (numTokens == 0u || topK == 0u || dstRows == 0u || allowNeg1Sentinel > 1) return Ikc5Status.ErrInvalidArg;
            ulong totalPairs;
            if (MulU64Ovf(numTokens, topK, out totalPairs) || totalPairs > uint.MaxValue) return Ikc5Status.ErrOverflow;
            int reqBytes = (int)((dstRows - 1u) >> 3) + 1;
            if (seenDstScratch.Length < reqBytes || (ulong)dstRowMap.Length < totalPairs) return Ikc5Status.ErrBufferTooSmall;
            Array.Clear(seenDstScratch, 0, reqBytes);
            for (uint i = 0u; i < (uint)totalPairs; i++) {
                int row = dstRowMap[i];
                if (row < 0) {
                    if (allowNeg1Sentinel != 0 && row == -1) continue;
                    outBadPairIdx = i; return Ikc5Status.ErrNegExpert;
                }
                if ((uint)row >= dstRows) { outBadPairIdx = i; return Ikc5Status.ErrOobExpert; }
                int bi = row >> 3;
                byte mask = (byte)(1u << (row & 7));
                if ((seenDstScratch[bi] & mask) != 0) { outBadPairIdx = i; return Ikc5Status.ErrDstCollision; }
                seenDstScratch[bi] = (byte)(seenDstScratch[bi] | mask);
            }
            return Ikc5Status.Ok;
        }

        struct Region { internal ulong Start; internal ulong End; }

        static Ikc5Status KvComputeRegions(Ikc5KvPageDesc desc, out ulong activeBytes)
        {
            activeBytes = 0UL;
            bool hasKs = (desc.Flags & Ikc5KvFlagKScales) != 0u;
            bool hasKz = (desc.Flags & Ikc5KvFlagKZeros) != 0u;
            bool hasVs = (desc.Flags & Ikc5KvFlagVScales) != 0u;
            bool hasVz = (desc.Flags & Ikc5KvFlagVZeros) != 0u;
            bool anyAux = hasKs || hasKz || hasVs || hasVz;

            if (desc.Version != Ikc5KvPageVersion) return Ikc5Status.ErrBadVersion;
            if ((desc.Flags & ~Ikc5KvFlagKnownMask) != 0u || desc.Reserved != 0u) return Ikc5Status.ErrInvalidArg;
            if (desc.NumKvHeads == 0u || desc.NumKvHeads > Ikc5KvMaxHeads ||
                desc.HeadDim < 16u || desc.HeadDim > Ikc5KvMaxHeadDim ||
                desc.PageTokens == 0u || desc.PageTokens > Ikc5KvMaxPageTokens ||
                desc.ValidTokens > desc.PageTokens)
                return Ikc5Status.ErrInvalidArg;

            switch ((Ikc5KvFormat)desc.Format) {
                case Ikc5KvFormat.Fp16:
                    if (desc.KBits != 16u || desc.VBits != 16u || desc.GroupSize != 0u || anyAux) return Ikc5Status.ErrBadFormat;
                    if ((desc.HeadDim % 16u) != 0u) return Ikc5Status.ErrBadAlign;
                    break;
                case Ikc5KvFormat.K8v4:
                    if (desc.KBits != 8u || desc.VBits != 4u) return Ikc5Status.ErrBadFormat;
                    if ((desc.HeadDim % 32u) != 0u) return Ikc5Status.ErrBadAlign;
                    break;
                case Ikc5KvFormat.Krq1:
                    if (desc.KBits < 2u || desc.KBits > 8u || desc.VBits < 2u || desc.VBits > 8u) return Ikc5Status.ErrBadFormat;
                    if ((desc.HeadDim % 32u) != 0u) return Ikc5Status.ErrBadAlign;
                    break;
                case Ikc5KvFormat.Int4Rot:
                    if (desc.KBits != 4u || desc.VBits != 4u) return Ikc5Status.ErrBadFormat;
                    if ((desc.HeadDim % 32u) != 0u) return Ikc5Status.ErrBadAlign;
                    break;
                default:
                    return Ikc5Status.ErrBadFormat;
            }
            if (anyAux) {
                if (desc.GroupSize != 16u && desc.GroupSize != 32u && desc.GroupSize != 64u && desc.GroupSize != 128u)
                    return Ikc5Status.ErrInvalidArg;
                if ((desc.HeadDim % desc.GroupSize) != 0u) return Ikc5Status.ErrBadAlign;
                if (desc.ScaleElemBytes != 1u && desc.ScaleElemBytes != 2u && desc.ScaleElemBytes != 4u)
                    return Ikc5Status.ErrInvalidArg;
            } else {
                if (desc.ScaleElemBytes != 0u) return Ikc5Status.ErrInvalidArg;
                if ((Ikc5KvFormat)desc.Format != Ikc5KvFormat.Fp16 && desc.GroupSize != 0u &&
                    desc.GroupSize != 16u && desc.GroupSize != 32u && desc.GroupSize != 64u && desc.GroupSize != 128u)
                    return Ikc5Status.ErrInvalidArg;
            }

            ulong elems, kTotalBits, vTotalBits, scaleBytes = 0UL;
            if (MulU64Ovf(desc.NumKvHeads, desc.PageTokens, out elems) || MulU64Ovf(elems, desc.HeadDim, out elems) ||
                MulU64Ovf(elems, desc.KBits, out kTotalBits) || MulU64Ovf(elems, desc.VBits, out vTotalBits))
                return Ikc5Status.ErrOverflow;
            if ((kTotalBits & 7UL) != 0UL || (vTotalBits & 7UL) != 0UL) return Ikc5Status.ErrBadAlign;
            ulong kBytes = kTotalBits >> 3;
            ulong vBytes = vTotalBits >> 3;
            if (anyAux && MulU64Ovf(elems / desc.GroupSize, desc.ScaleElemBytes, out scaleBytes)) return Ikc5Status.ErrOverflow;

            if ((desc.KDataOffset % 16u) != 0u || (desc.VDataOffset % 16u) != 0u) return Ikc5Status.ErrBadAlign;
            if (!hasKs && desc.KScaleOffset != 0u) return Ikc5Status.ErrInvalidArg;
            if (!hasKz && desc.KZeroOffset != 0u) return Ikc5Status.ErrInvalidArg;
            if (!hasVs && desc.VScaleOffset != 0u) return Ikc5Status.ErrInvalidArg;
            if (!hasVz && desc.VZeroOffset != 0u) return Ikc5Status.ErrInvalidArg;

            var regs = new Region[6];
            int count = 0;
            ulong end;
            if (AddU64Ovf(desc.KDataOffset, kBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
            regs[count++] = new Region { Start = desc.KDataOffset, End = end }; activeBytes += kBytes;
            if (AddU64Ovf(desc.VDataOffset, vBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
            regs[count++] = new Region { Start = desc.VDataOffset, End = end }; activeBytes += vBytes;

            if (hasKs) {
                if ((desc.KScaleOffset % desc.ScaleElemBytes) != 0u) return Ikc5Status.ErrBadAlign;
                if (AddU64Ovf(desc.KScaleOffset, scaleBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
                regs[count++] = new Region { Start = desc.KScaleOffset, End = end }; activeBytes += scaleBytes;
            }
            if (hasKz) {
                if ((desc.KZeroOffset % desc.ScaleElemBytes) != 0u) return Ikc5Status.ErrBadAlign;
                if (AddU64Ovf(desc.KZeroOffset, scaleBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
                regs[count++] = new Region { Start = desc.KZeroOffset, End = end }; activeBytes += scaleBytes;
            }
            if (hasVs) {
                if ((desc.VScaleOffset % desc.ScaleElemBytes) != 0u) return Ikc5Status.ErrBadAlign;
                if (AddU64Ovf(desc.VScaleOffset, scaleBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
                regs[count++] = new Region { Start = desc.VScaleOffset, End = end }; activeBytes += scaleBytes;
            }
            if (hasVz) {
                if ((desc.VZeroOffset % desc.ScaleElemBytes) != 0u) return Ikc5Status.ErrBadAlign;
                if (AddU64Ovf(desc.VZeroOffset, scaleBytes, out end) || end > desc.PageTotalBytes) return Ikc5Status.ErrBufferTooSmall;
                regs[count++] = new Region { Start = desc.VZeroOffset, End = end }; activeBytes += scaleBytes;
            }
            for (int i = 0; i < count; i++) {
                for (int j = i + 1; j < count; j++) {
                    if (!(regs[i].End <= regs[j].Start || regs[j].End <= regs[i].Start))
                        return Ikc5Status.ErrLayoutOverlap;
                }
            }
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status KvPageValidate(Ikc5KvPageDesc desc)
        {
            ulong active;
            return KvComputeRegions(desc, out active);
        }

        internal static Ikc5Status KvPageSerializeLe(Ikc5KvPageDesc desc, byte[] outWire, out uint outCrc32c)
        {
            outCrc32c = 0u;
            if (outWire == null) return Ikc5Status.ErrNull;
            if (outWire.Length < Ikc5KvPageWireBytes) return Ikc5Status.ErrBufferTooSmall;
            Ikc5Status st = KvPageValidate(desc);
            if (st != Ikc5Status.Ok) return st;
            Buffer.BlockCopy(KvPageMagic, 0, outWire, 0, 8);
            WrU32Le(outWire, 8, desc.Version);
            WrU32Le(outWire, 12, desc.Format);
            WrU32Le(outWire, 16, desc.Flags);
            WrU32Le(outWire, 20, desc.LayerId);
            WrU32Le(outWire, 24, desc.PageId);
            WrU32Le(outWire, 28, desc.NumKvHeads);
            WrU32Le(outWire, 32, desc.HeadDim);
            WrU32Le(outWire, 36, desc.PageTokens);
            WrU32Le(outWire, 40, desc.GroupSize);
            WrU32Le(outWire, 44, desc.ValidTokens);
            WrU32Le(outWire, 48, desc.KBits);
            WrU32Le(outWire, 52, desc.VBits);
            WrU32Le(outWire, 56, desc.ScaleElemBytes);
            WrU32Le(outWire, 60, desc.KDataOffset);
            WrU32Le(outWire, 64, desc.KScaleOffset);
            WrU32Le(outWire, 68, desc.KZeroOffset);
            WrU32Le(outWire, 72, desc.VDataOffset);
            WrU32Le(outWire, 76, desc.VScaleOffset);
            WrU32Le(outWire, 80, desc.VZeroOffset);
            WrU32Le(outWire, 84, desc.PageTotalBytes);
            WrU32Le(outWire, 88, desc.Reserved);
            uint crc = Crc32c(0u, outWire, 0, 92);
            WrU32Le(outWire, 92, crc);
            outCrc32c = crc;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status KvPageDeserializeLe(byte[] wire, out Ikc5KvPageDesc outDesc)
        {
            outDesc = default(Ikc5KvPageDesc);
            if (wire == null) return Ikc5Status.ErrNull;
            if (wire.Length < Ikc5KvPageWireBytes) return Ikc5Status.ErrBufferTooSmall;
            if (!MagicEq8(wire, KvPageMagic)) return Ikc5Status.ErrBadMagic;
            uint expCrc = RdU32Le(wire, 92);
            if (expCrc != Crc32c(0u, wire, 0, 92)) return Ikc5Status.ErrCrcMismatch;
            var tmp = new Ikc5KvPageDesc {
                Version = RdU32Le(wire, 8), Format = RdU32Le(wire, 12), Flags = RdU32Le(wire, 16),
                LayerId = RdU32Le(wire, 20), PageId = RdU32Le(wire, 24), NumKvHeads = RdU32Le(wire, 28),
                HeadDim = RdU32Le(wire, 32), PageTokens = RdU32Le(wire, 36), GroupSize = RdU32Le(wire, 40),
                ValidTokens = RdU32Le(wire, 44), KBits = RdU32Le(wire, 48), VBits = RdU32Le(wire, 52),
                ScaleElemBytes = RdU32Le(wire, 56), KDataOffset = RdU32Le(wire, 60), KScaleOffset = RdU32Le(wire, 64),
                KZeroOffset = RdU32Le(wire, 68), VDataOffset = RdU32Le(wire, 72), VScaleOffset = RdU32Le(wire, 76),
                VZeroOffset = RdU32Le(wire, 80), PageTotalBytes = RdU32Le(wire, 84), Reserved = RdU32Le(wire, 88),
                Crc32c = expCrc
            };
            Ikc5Status st = KvPageValidate(tmp);
            if (st != Ikc5Status.Ok) return st;
            outDesc = tmp;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status KvPageMetrics(Ikc5KvPageDesc desc, out ulong activeBytes, out double bytesPerToken, out double ratioVsFp16)
        {
            activeBytes = 0UL; bytesPerToken = 0.0; ratioVsFp16 = 0.0;
            Ikc5Status st = KvComputeRegions(desc, out activeBytes);
            if (st != Ikc5Status.Ok) return st;
            ulong fp16Bytes = (ulong)desc.NumKvHeads * desc.PageTokens * desc.HeadDim * 4UL;
            bytesPerToken = (double)activeBytes / desc.PageTokens;
            ratioVsFp16 = (double)activeBytes / fp16Bytes;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Draft4TapValidate(Ikc5Draft4TapDesc desc, out uint outWarnings)
        {
            outWarnings = 0u;
            if (desc == null) return Ikc5Status.ErrNull;
            if (desc.Version != Ikc5Draft4TapVersion) return Ikc5Status.ErrBadVersion;
            if (desc.DrafterKind < (uint)Ikc5DrafterKind.DFlash2 || desc.DrafterKind > (uint)Ikc5DrafterKind.Generic4Tap)
                return Ikc5Status.ErrBadFormat;
            if ((desc.Flags & ~Ikc5DraftFlagKnownMask) != 0u || desc.Reserved != 0u) return Ikc5Status.ErrInvalidArg;
            if (desc.TargetNumLayers < 4u || desc.TargetNumLayers > Ikc5DraftMaxLayers) return Ikc5Status.ErrInvalidArg;
            for (int i = 0; i < 4; i++) {
                if (desc.TapLayers[i] >= desc.TargetNumLayers) return Ikc5Status.ErrInvalidArg;
                if (i > 0 && desc.TapLayers[i] <= desc.TapLayers[i - 1]) return Ikc5Status.ErrInvalidArg;
            }
            if (desc.HiddenDim < 64u || (desc.HiddenDim % 16u) != 0u) return Ikc5Status.ErrBadAlign;
            if (desc.DraftBlockSize == 0u || desc.DraftBlockSize > Ikc5DraftMaxBlockSize) return Ikc5Status.ErrInvalidArg;
            if (desc.MaxBatchGate == 0u || desc.MaxBatchGate > Ikc5DraftMaxBatchGate) return Ikc5Status.ErrInvalidArg;
            if (desc.Lm4PleActive > 1u || desc.ConfGateX1000 > 1000u) return Ikc5Status.ErrInvalidArg;
            uint elemBytes;
            switch (desc.TapDtype) {
                case Ikc5DtypeFp16: elemBytes = 2u; break;
                case Ikc5DtypeBf16: elemBytes = 2u; break;
                case Ikc5DtypeFp32: elemBytes = 4u; break;
                default: return Ikc5Status.ErrBadFormat;
            }
            if ((desc.TapStrideBytes % elemBytes) != 0u) return Ikc5Status.ErrBadAlign;
            if (desc.TapStrideBytes < (ulong)desc.HiddenDim * elemBytes) return Ikc5Status.ErrBufferTooSmall;
            uint warns = 0u;
            if (desc.Lm4PleActive != 0u && desc.DrafterKind == (uint)Ikc5DrafterKind.DFlash2) warns |= Ikc5DraftWarnLm4PleDflash2;
            if ((desc.Flags & Ikc5DraftFlagMoeTarget) != 0u && desc.DraftBlockSize > 1u) warns |= Ikc5DraftWarnMoeTreeFanout;
            if (desc.MaxBatchGate > 4u) warns |= Ikc5DraftWarnHighBatchGate;
            outWarnings = warns;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Draft4TapSerializeLe(Ikc5Draft4TapDesc desc, byte[] outWire, out uint outCrc32c)
        {
            outCrc32c = 0u;
            if (desc == null || outWire == null) return Ikc5Status.ErrNull;
            if (outWire.Length < Ikc5Draft4TapWireBytes) return Ikc5Status.ErrBufferTooSmall;
            uint warns;
            Ikc5Status st = Draft4TapValidate(desc, out warns);
            if (st != Ikc5Status.Ok) return st;
            Buffer.BlockCopy(Draft4TapMagic, 0, outWire, 0, 8);
            WrU32Le(outWire, 8, desc.Version);
            WrU32Le(outWire, 12, desc.DrafterKind);
            WrU32Le(outWire, 16, desc.Flags);
            WrU32Le(outWire, 20, desc.TargetNumLayers);
            WrU32Le(outWire, 24, desc.TapLayers[0]);
            WrU32Le(outWire, 28, desc.TapLayers[1]);
            WrU32Le(outWire, 32, desc.TapLayers[2]);
            WrU32Le(outWire, 36, desc.TapLayers[3]);
            WrU32Le(outWire, 40, desc.HiddenDim);
            WrU32Le(outWire, 44, desc.DraftBlockSize);
            WrU32Le(outWire, 48, desc.MaxBatchGate);
            WrU32Le(outWire, 52, desc.TapDtype);
            WrU32Le(outWire, 56, desc.TapStrideBytes);
            WrU32Le(outWire, 60, desc.LmHeadVocab);
            WrU32Le(outWire, 64, desc.Lm4PleActive);
            WrU32Le(outWire, 68, desc.ConfGateX1000);
            WrU32Le(outWire, 72, desc.Reserved);
            uint crc = Crc32c(0u, outWire, 0, 76);
            WrU32Le(outWire, 76, crc);
            outCrc32c = crc;
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status Draft4TapDeserializeLe(byte[] wire, out Ikc5Draft4TapDesc outDesc, out uint outWarnings)
        {
            outDesc = null;
            outWarnings = 0u;
            if (wire == null) return Ikc5Status.ErrNull;
            if (wire.Length < Ikc5Draft4TapWireBytes) return Ikc5Status.ErrBufferTooSmall;
            if (!MagicEq8(wire, Draft4TapMagic)) return Ikc5Status.ErrBadMagic;
            uint expCrc = RdU32Le(wire, 76);
            if (expCrc != Crc32c(0u, wire, 0, 76)) return Ikc5Status.ErrCrcMismatch;
            var tmp = new Ikc5Draft4TapDesc {
                Version = RdU32Le(wire, 8), DrafterKind = RdU32Le(wire, 12), Flags = RdU32Le(wire, 16),
                TargetNumLayers = RdU32Le(wire, 20), HiddenDim = RdU32Le(wire, 40),
                DraftBlockSize = RdU32Le(wire, 44), MaxBatchGate = RdU32Le(wire, 48),
                TapDtype = RdU32Le(wire, 52), TapStrideBytes = RdU32Le(wire, 56),
                LmHeadVocab = RdU32Le(wire, 60), Lm4PleActive = RdU32Le(wire, 64),
                ConfGateX1000 = RdU32Le(wire, 68), Reserved = RdU32Le(wire, 72), Crc32c = expCrc
            };
            tmp.TapLayers[0] = RdU32Le(wire, 24);
            tmp.TapLayers[1] = RdU32Le(wire, 28);
            tmp.TapLayers[2] = RdU32Le(wire, 32);
            tmp.TapLayers[3] = RdU32Le(wire, 36);
            uint warns;
            Ikc5Status st = Draft4TapValidate(tmp, out warns);
            if (st != Ikc5Status.Ok) return st;
            outDesc = tmp;
            outWarnings = warns;
            return Ikc5Status.Ok;
        }

        static bool ValidateParityCfg(Ikc5VerifyParityCfg cfg)
        {
            if (cfg.VerifyDtype != Ikc5DtypeFp16 && cfg.VerifyDtype != Ikc5DtypeBf16 && cfg.VerifyDtype != Ikc5DtypeFp32)
                return false;
            if (!IsFiniteF64(cfg.AbsMarginTol) || cfg.AbsMarginTol < 0.0 || !IsFiniteF64(cfg.RelUlpMult) || cfg.RelUlpMult < 0.0)
                return false;
            if (cfg.FailOnNearTieStable > 1 || cfg.FailOnAnyFlip > 1) return false;
            return true;
        }

        static byte FlipSeverity(Ikc5FlipClass fc)
        {
            switch (fc) {
                case Ikc5FlipClass.NoneStable: return 0;
                case Ikc5FlipClass.NearTieStable: return 1;
                case Ikc5FlipClass.QuantCollapse: return 2;
                case Ikc5FlipClass.NearTieExact: return 3;
                case Ikc5FlipClass.NearTiePrecision: return 4;
                case Ikc5FlipClass.HardDivergence: return 5;
                case Ikc5FlipClass.NonFinite: return 6;
                default: return 7;
            }
        }

        internal static Ikc5Status CheckVerifyParityF32(Ikc5VerifyParityCfg cfg, uint vocabSize, float[] logitsRow1, int r1Off, float[] logitsRowm, int rmOff, out Ikc5VerifyParityReport report)
        {
            report = default(Ikc5VerifyParityReport);
            if (logitsRow1 == null || logitsRowm == null) return Ikc5Status.ErrNull;
            if (vocabSize < 2u || !ValidateParityCfg(cfg)) return Ikc5Status.ErrInvalidArg;
            if (r1Off < 0 || rmOff < 0 || logitsRow1.Length - r1Off < vocabSize || logitsRowm.Length - rmOff < vocabSize)
                return Ikc5Status.ErrBufferTooSmall;

            uint t1i = 0u, t2i = 1u, m1i = 0u, m2i = 1u;
            double t1v = 0.0, t2v = 0.0, m1v = 0.0, m2v = 0.0, maxDiff = 0.0;
            for (uint v = 0u; v < vocabSize; v++) {
                float r1f = logitsRow1[r1Off + (int)v];
                float rmf = logitsRowm[rmOff + (int)v];
                if (!IsFiniteF32(r1f) || !IsFiniteF32(rmf)) {
                    report.FlipClass = Ikc5FlipClass.NonFinite;
                    report.VocabSize = vocabSize;
                    return Ikc5Status.ErrNonFinite;
                }
                double r1 = r1f, rm = rmf;
                double d = AbsF64(rm - r1);
                if (d > maxDiff) maxDiff = d;
                if (v == 0u) { t1i = 0u; t1v = r1; m1i = 0u; m1v = rm; }
                else if (v == 1u) {
                    if (r1 > t1v) { t2i = t1i; t2v = t1v; t1i = 1u; t1v = r1; } else { t2i = 1u; t2v = r1; }
                    if (rm > m1v) { m2i = m1i; m2v = m1v; m1i = 1u; m1v = rm; } else { m2i = 1u; m2v = rm; }
                } else {
                    if (r1 > t1v) { t2i = t1i; t2v = t1v; t1i = v; t1v = r1; } else if (r1 > t2v) { t2i = v; t2v = r1; }
                    if (rm > m1v) { m2i = m1i; m2v = m1v; m1i = v; m1v = rm; } else if (rm > m2v) { m2i = v; m2v = rm; }
                }
            }

            double fp16T1 = Fp16ToF64(F32ToFp16Rne(logitsRow1[r1Off + (int)t1i]));
            byte unusedGt;
            double bf16T1 = Bf16BitsToF64(F32ToBf16RneBits(logitsRow1[r1Off + (int)t1i], out unusedGt));
            byte fp16Haz = IsFiniteF64(fp16T1) ? (byte)0 : (byte)1;
            byte bf16Haz = IsFiniteF64(bf16T1) ? (byte)0 : (byte)1;
            for (uint v = 0u; v < vocabSize && (fp16Haz == 0 || bf16Haz == 0); v++) {
                if (v == t1i) continue;
                if (fp16Haz == 0) {
                    double c16 = Fp16ToF64(F32ToFp16Rne(logitsRow1[r1Off + (int)v]));
                    if (!IsFiniteF64(c16) || c16 >= fp16T1) fp16Haz = 1;
                }
                if (bf16Haz == 0) {
                    double cb16 = Bf16BitsToF64(F32ToBf16RneBits(logitsRow1[r1Off + (int)v], out unusedGt));
                    if (!IsFiniteF64(cb16) || cb16 >= bf16T1) bf16Haz = 1;
                }
            }

            double margin1 = t1v - t2v;
            double marginm = m1v - m2v;
            double refMag = Math.Max(AbsF64(t1v), AbsF64(m1v));
            double ulpTerm = cfg.RelUlpMult * Ikc5LocalUlpF64(refMag, cfg.VerifyDtype);
            double bound = Math.Max(ulpTerm, cfg.AbsMarginTol);
            byte match = t1i == m1i ? (byte)1 : (byte)0;
            Ikc5FlipClass fc;
            if (match == 0) {
                if (margin1 == 0.0 || marginm == 0.0) fc = Ikc5FlipClass.NearTieExact;
                else if (margin1 <= bound) fc = Ikc5FlipClass.NearTiePrecision;
                else fc = Ikc5FlipClass.HardDivergence;
            } else if ((cfg.VerifyDtype == Ikc5DtypeFp16 && fp16Haz != 0) || (cfg.VerifyDtype == Ikc5DtypeBf16 && bf16Haz != 0)) {
                fc = Ikc5FlipClass.QuantCollapse;
            } else if (margin1 <= bound) fc = Ikc5FlipClass.NearTieStable;
            else fc = Ikc5FlipClass.NoneStable;

            byte passed = 1;
            if (fc == Ikc5FlipClass.HardDivergence) passed = 0;
            else if (match == 0 && cfg.FailOnAnyFlip != 0) passed = 0;
            else if ((fc == Ikc5FlipClass.NearTieStable || fc == Ikc5FlipClass.QuantCollapse) && cfg.FailOnNearTieStable != 0) passed = 0;

            report = new Ikc5VerifyParityReport {
                FlipClass = fc, Passed = passed, ArgmaxMatch = match,
                Fp16CastWouldFlipOrTie = fp16Haz, Bf16CastWouldFlipOrTie = bf16Haz,
                VocabSize = vocabSize, Top1IdxRow1 = t1i, Top2IdxRow1 = t2i, Top1IdxRowm = m1i, Top2IdxRowm = m2i,
                Top1ValRow1 = t1v, Top2ValRow1 = t2v, Top1ValRowm = m1v, Top2ValRowm = m2v,
                MarginRow1 = margin1, MarginRowm = marginm,
                RowmGapOnRow1Top1 = m1v - logitsRowm[rmOff + (int)t1i],
                PrecisionBound = bound, MaxAbsLogitDiff = maxDiff,
                Top1Row1Delta = AbsF64(logitsRowm[rmOff + (int)t1i] - t1v),
                Top1RowmDelta = AbsF64(m1v - logitsRow1[r1Off + (int)m1i])
            };
            return Ikc5Status.Ok;
        }

        internal static Ikc5Status CheckVerifyParityBatchF32(Ikc5VerifyParityCfg cfg, uint numRows, uint vocabSize, int row1Stride, float[] row1Base, int rowmStride, float[] rowmBase, out Ikc5VerifyBatchSummary summary)
        {
            summary = default(Ikc5VerifyBatchSummary);
            if (row1Base == null || rowmBase == null) return Ikc5Status.ErrNull;
            if (numRows == 0u || vocabSize < 2u || !ValidateParityCfg(cfg)) return Ikc5Status.ErrInvalidArg;
            if (row1Stride < vocabSize || rowmStride < vocabSize) return Ikc5Status.ErrBadAlign;
            ulong span1, spanm;
            if (MulU64Ovf(numRows - 1u, (ulong)row1Stride, out span1) || AddU64Ovf(span1, vocabSize, out span1) || span1 > (ulong)row1Base.Length ||
                MulU64Ovf(numRows - 1u, (ulong)rowmStride, out spanm) || AddU64Ovf(spanm, vocabSize, out spanm) || spanm > (ulong)rowmBase.Length)
                return Ikc5Status.ErrOverflow;

            uint flips = 0u, nearTies = 0u, firstFlip = uint.MaxValue;
            Ikc5FlipClass worst = Ikc5FlipClass.NoneStable;
            double minMargin = 0.0, maxDiff = 0.0;
            byte allPass = 1;
            for (uint r = 0u; r < numRows; r++) {
                Ikc5VerifyParityReport rep;
                Ikc5Status st = CheckVerifyParityF32(cfg, vocabSize, row1Base, (int)r * row1Stride, rowmBase, (int)r * rowmStride, out rep);
                if (st == Ikc5Status.ErrNonFinite) {
                    summary = new Ikc5VerifyBatchSummary {
                        NumRows = numRows, FlipCount = flips, NearTieCount = nearTies,
                        FirstFlipRow = firstFlip == uint.MaxValue ? r : firstFlip,
                        WorstClass = Ikc5FlipClass.NonFinite, MinMarginRow1 = r == 0u ? 0.0 : minMargin,
                        MaxAbsLogitDiff = maxDiff, Passed = 0
                    };
                    return Ikc5Status.ErrNonFinite;
                }
                if (st != Ikc5Status.Ok) return st;
                if (r == 0u || rep.MarginRow1 < minMargin) minMargin = rep.MarginRow1;
                if (rep.MaxAbsLogitDiff > maxDiff) maxDiff = rep.MaxAbsLogitDiff;
                if (rep.ArgmaxMatch == 0) { flips++; if (firstFlip == uint.MaxValue) firstFlip = r; }
                if (rep.FlipClass == Ikc5FlipClass.NearTieStable || rep.FlipClass == Ikc5FlipClass.QuantCollapse ||
                    rep.FlipClass == Ikc5FlipClass.NearTieExact || rep.FlipClass == Ikc5FlipClass.NearTiePrecision)
                    nearTies++;
                if (FlipSeverity(rep.FlipClass) > FlipSeverity(worst)) worst = rep.FlipClass;
                if (rep.Passed == 0) allPass = 0;
            }
            summary = new Ikc5VerifyBatchSummary {
                NumRows = numRows, FlipCount = flips, NearTieCount = nearTies, FirstFlipRow = firstFlip,
                WorstClass = worst, MinMarginRow1 = minMargin, MaxAbsLogitDiff = maxDiff, Passed = allPass
            };
            return Ikc5Status.Ok;
        }

        // =====================================================================
        // I6: Legacy GGUF, IQ4_NL, soatile16, OCP-MX / NVFP4 & IKCVEC2
        // =====================================================================

        internal static string LoStatusStr(IkcLoStatus st)
        {
            switch (st) {
                case IkcLoStatus.Ok: return "IKC_LO_OK";
                case IkcLoStatus.ErrInvalidArg: return "IKC_LO_ERR_INVALID_ARG";
                case IkcLoStatus.ErrUnsupported: return "IKC_LO_ERR_UNSUPPORTED";
                case IkcLoStatus.ErrBadAlign: return "IKC_LO_ERR_BAD_ALIGN";
                case IkcLoStatus.ErrBadDtype: return "IKC_LO_ERR_BAD_DTYPE";
                case IkcLoStatus.ErrBufferTooSmall: return "IKC_LO_ERR_BUFFER_TOO_SMALL";
                case IkcLoStatus.ErrNanPoison: return "IKC_LO_ERR_NAN_POISON";
                case IkcLoStatus.ErrOobWrite: return "IKC_LO_ERR_OOB_WRITE";
                case IkcLoStatus.ErrCrcMismatch: return "IKC_LO_ERR_CRC_MISMATCH";
                case IkcLoStatus.ErrTolerance: return "IKC_LO_ERR_TOLERANCE";
                case IkcLoStatus.ErrOverflow: return "IKC_LO_ERR_OVERFLOW";
                case IkcLoStatus.ErrAliasing: return "IKC_LO_ERR_ALIASING";
                case IkcLoStatus.ErrBadPad: return "IKC_LO_ERR_BAD_PAD";
                case IkcLoStatus.ErrLayoutMismatch: return "IKC_LO_ERR_LAYOUT_MISMATCH";
                case IkcLoStatus.ErrBadHeader: return "IKC_LO_ERR_BAD_HEADER";
                case IkcLoStatus.ErrBadMagic: return "IKC_LO_ERR_BAD_MAGIC";
                case IkcLoStatus.ErrBadVersion: return "IKC_LO_ERR_BAD_VERSION";
                case IkcLoStatus.ErrTruncated: return "IKC_LO_ERR_TRUNCATED";
                default: return "IKC_LO_ERR_UNKNOWN";
            }
        }

        internal static string LoDtypeName(IkcLoDtype dt)
        {
            switch (dt) {
                case IkcLoDtype.F32: return "F32";
                case IkcLoDtype.F16: return "F16";
                case IkcLoDtype.Bf16: return "BF16";
                case IkcLoDtype.F64: return "F64";
                case IkcLoDtype.I8: return "I8";
                case IkcLoDtype.I32: return "I32";
                case IkcLoDtype.Fp8E4m3fn: return "FP8_E4M3FN";
                case IkcLoDtype.Fp8E4m3fnuz: return "FP8_E4M3FNUZ";
                case IkcLoDtype.Fp8E5m2: return "FP8_E5M2";
                case IkcLoDtype.Q4K: return "Q4_K";
                case IkcLoDtype.Q50: return "Q5_0";
                case IkcLoDtype.Q51: return "Q5_1";
                case IkcLoDtype.Q6K: return "Q6_K";
                case IkcLoDtype.Q80: return "Q8_0";
                case IkcLoDtype.Q81: return "Q8_1";
                case IkcLoDtype.Iq4Xs: return "IQ4_XS";
                case IkcLoDtype.Iq4Nl: return "IQ4_NL";
                case IkcLoDtype.OcpMxfp4: return "OCP_MXFP4";
                case IkcLoDtype.OcpMxfp8: return "OCP_MXFP8";
                case IkcLoDtype.Nvfp4: return "NVFP4";
                case IkcLoDtype.Ue8m0: return "UE8M0";
                default: return "UNKNOWN";
            }
        }

        internal static IkcLoStatus GgufDtypeInfo(IkcLoDtype dtype, out uint blockElems, out uint blockBytes)
        {
            blockElems = 0u; blockBytes = 0u;
            switch (dtype) {
                case IkcLoDtype.Q4K: blockElems = LoQ4kBlockElems; blockBytes = LoQ4kBlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Q50: blockElems = LoQ50BlockElems; blockBytes = LoQ50BlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Q51: blockElems = LoQ51BlockElems; blockBytes = LoQ51BlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Q6K: blockElems = LoQ6kBlockElems; blockBytes = LoQ6kBlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Q80: blockElems = LoQ80BlockElems; blockBytes = LoQ80BlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Q81: blockElems = LoQ81BlockElems; blockBytes = LoQ81BlockBytes; return IkcLoStatus.Ok;
                case IkcLoDtype.Iq4Nl: blockElems = LoIq4nlBlockElems; blockBytes = LoIq4nlBlockBytes; return IkcLoStatus.Ok;
                default: return IkcLoStatus.ErrBadDtype;
            }
        }

        internal static IkcLoStatus LoDtypeToXeTile16Type(IkcLoDtype dt, out uint typeId)
        {
            typeId = 0u;
            switch (dt) {
                case IkcLoDtype.Q4K: typeId = 12u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q6K: typeId = 14u; return IkcLoStatus.Ok;
                case IkcLoDtype.Iq4Xs: typeId = 23u; return IkcLoStatus.Ok;
                case IkcLoDtype.OcpMxfp4: typeId = 39u; return IkcLoStatus.Ok;
                case IkcLoDtype.OcpMxfp8: typeId = 44u; return IkcLoStatus.Ok; // canonical xetile16_v0
                default: return IkcLoStatus.ErrUnsupported;
            }
        }

        internal static IkcLoStatus LoDtypeToGgmlType(IkcLoDtype dt, out uint ggmlId)
        {
            ggmlId = 0u;
            switch (dt) {
                case IkcLoDtype.Q4K: ggmlId = 12u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q50: ggmlId = 6u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q51: ggmlId = 7u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q6K: ggmlId = 14u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q80: ggmlId = 8u; return IkcLoStatus.Ok;
                case IkcLoDtype.Q81: ggmlId = 9u; return IkcLoStatus.Ok;
                case IkcLoDtype.Iq4Nl: ggmlId = 20u; return IkcLoStatus.Ok;
                case IkcLoDtype.OcpMxfp4: ggmlId = 39u; return IkcLoStatus.Ok;
                case IkcLoDtype.OcpMxfp8: ggmlId = 43u; return IkcLoStatus.Ok; // GGML namespace (distinct from 44)
                default: return IkcLoStatus.ErrUnsupported;
            }
        }

        internal static IkcLoStatus GetTolEnvelope(IkcLoTolProfile profile, out IkcLoTolEnvelope env)
        {
            env = default(IkcLoTolEnvelope);
            switch (profile) {
                case IkcLoTolProfile.ExactIntNoFma:
                    env = new IkcLoTolEnvelope { Profile = profile, Name = "exact_int_no_fma [MODEL_ASSUMPTION]", MaxUlp = 0UL, MaxAbsErr = 0.0, MaxRelRms = 0.0, MinSqnrDb = 999.0, IsModelAssumption = 1 };
                    return IkcLoStatus.Ok;
                case IkcLoTolProfile.MlxAffineF16:
                    env = new IkcLoTolEnvelope { Profile = profile, Name = "mlx_affine_f16 [MODEL_ASSUMPTION]", MaxUlp = 0UL, MaxAbsErr = 1.0e-2, MaxRelRms = 1.0e-3, MinSqnrDb = 60.0, IsModelAssumption = 1 };
                    return IkcLoStatus.Ok;
                case IkcLoTolProfile.OcpMxCpuRef:
                    env = new IkcLoTolEnvelope { Profile = profile, Name = "ocp_mx_cpu_ref [MODEL_ASSUMPTION]", MaxUlp = 2UL, MaxAbsErr = 1.0e-6, MaxRelRms = 1.0e-6, MinSqnrDb = 80.0, IsModelAssumption = 1 };
                    return IkcLoStatus.Ok;
                default:
                    return IkcLoStatus.ErrInvalidArg;
            }
        }

        internal static bool Fp8IsFinite(byte v, IkcLoDtype fp8Dtype)
        {
            switch (fp8Dtype) {
                case IkcLoDtype.Fp8E4m3fn: return (v & 0x7Fu) != 0x7Fu;
                case IkcLoDtype.Fp8E4m3fnuz: return v != 0x80u;
                case IkcLoDtype.Fp8E5m2: return (v & 0x7Cu) != 0x7Cu;
                default: return false;
            }
        }

        internal static IkcLoStatus Fp8DecodeF64(byte v, IkcLoDtype fp8Dtype, bool allowNonFinite, out double outVal)
        {
            outVal = 0.0;
            ulong signBit = (ulong)(v & 0x80u) << 56;
            double sign = (v & 0x80u) != 0u ? -1.0 : 1.0;
            switch (fp8Dtype) {
                case IkcLoDtype.Fp8E4m3fn: {
                    uint exp = ((uint)v >> 3) & 0x0Fu;
                    uint mant = (uint)v & 0x07u;
                    if (exp == 15u && mant == 7u) {
                        if (!allowNonFinite) return IkcLoStatus.ErrNanPoison;
                        outVal = U64ToF64(signBit | 0x7FF8000000000000UL);
                        return IkcLoStatus.Ok;
                    }
                    if (exp == 0u) {
                        outVal = mant == 0u ? U64ToF64(signBit) : sign * mant * Pow2NormalF64(-9);
                        return IkcLoStatus.Ok;
                    }
                    outVal = sign * (8u + mant) * Pow2NormalF64((int)exp - 10);
                    return IkcLoStatus.Ok;
                }
                case IkcLoDtype.Fp8E4m3fnuz: {
                    uint exp = ((uint)v >> 3) & 0x0Fu;
                    uint mant = (uint)v & 0x07u;
                    if (v == 0x80u) {
                        if (!allowNonFinite) return IkcLoStatus.ErrNanPoison;
                        outVal = QnanF64();
                        return IkcLoStatus.Ok;
                    }
                    if (v == 0x00u) { outVal = 0.0; return IkcLoStatus.Ok; }
                    if (exp == 0u) { outVal = sign * mant * Pow2NormalF64(-10); return IkcLoStatus.Ok; }
                    outVal = sign * (8u + mant) * Pow2NormalF64((int)exp - 11);
                    return IkcLoStatus.Ok;
                }
                case IkcLoDtype.Fp8E5m2: {
                    uint exp = ((uint)v >> 2) & 0x1Fu;
                    uint mant = (uint)v & 0x03u;
                    if (exp == 31u) {
                        if (!allowNonFinite) return IkcLoStatus.ErrNanPoison;
                        outVal = U64ToF64(signBit | (mant == 0u ? 0x7FF0000000000000UL : 0x7FF8000000000000UL));
                        return IkcLoStatus.Ok;
                    }
                    if (exp == 0u) {
                        outVal = mant == 0u ? U64ToF64(signBit) : sign * mant * Pow2NormalF64(-16);
                        return IkcLoStatus.Ok;
                    }
                    outVal = sign * (4u + mant) * Pow2NormalF64((int)exp - 17);
                    return IkcLoStatus.Ok;
                }
                default:
                    return IkcLoStatus.ErrBadDtype;
            }
        }

        internal static double E2m1ToF64(byte nibble) { return U64ToF64(E2m1F64Bits[nibble & 0x0Fu]); }
        internal static float E2m1ToF32(byte nibble) { return U32ToF32(E2m1F32Bits[nibble & 0x0Fu]); }
        internal static bool Ue8m0IsNan(byte expU8) { return expU8 == LoUe8m0Nan; }
        internal static double Ue8m0ToF64(byte expU8) { return expU8 == LoUe8m0Nan ? QnanF64() : Pow2NormalF64(expU8 - LoUe8m0Bias); }
        internal static float Ue8m0ToF32(byte expU8)
        {
            if (expU8 == LoUe8m0Nan) return U32ToF32(0x7FC00000u);
            if (expU8 == 0) return U32ToF32(0x00400000u);
            return U32ToF32((uint)expU8 << 23);
        }

        internal static IkcLoStatus Iq4nlLookup(byte nibble, out sbyte outVal)
        {
            outVal = 0;
            if (nibble > 15) return IkcLoStatus.ErrInvalidArg;
            outVal = KvaluesIq4nl[nibble];
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus UnpackScaleMinK4(byte[] scales12, int off, byte[] scOut, byte[] mnOut)
        {
            if (scales12 == null || scOut == null || mnOut == null || scales12.Length - off < 12 || scOut.Length < 8 || mnOut.Length < 8)
                return IkcLoStatus.ErrInvalidArg;
            if (ReferenceEquals(scales12, scOut) || ReferenceEquals(scales12, mnOut) || ReferenceEquals(scOut, mnOut))
                return IkcLoStatus.ErrAliasing;
            for (int j = 0; j < 4; j++) {
                scOut[j] = (byte)(scales12[off + j] & 63u);
                mnOut[j] = (byte)(scales12[off + j + 4] & 63u);
            }
            for (int j = 4; j < 8; j++) {
                scOut[j] = (byte)((scales12[off + j + 4] & 0x0Fu) | (((uint)scales12[off + j - 4] >> 6) << 4));
                mnOut[j] = (byte)(((uint)scales12[off + j + 4] >> 4) | (((uint)scales12[off + j] >> 6) << 4));
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus PackScaleMinK4(byte[] sc, byte[] mn, byte[] scales12Out)
        {
            if (sc == null || mn == null || scales12Out == null || sc.Length < 8 || mn.Length < 8 || scales12Out.Length < 12)
                return IkcLoStatus.ErrInvalidArg;
            for (int j = 0; j < 8; j++) if (sc[j] > 63 || mn[j] > 63) return IkcLoStatus.ErrInvalidArg;
            var tmp = new byte[12];
            for (int j = 0; j < 4; j++) {
                tmp[j] = (byte)(sc[j] & 63u);
                tmp[j + 4] = (byte)(mn[j] & 63u);
            }
            for (int j = 4; j < 8; j++) {
                tmp[j + 4] = (byte)((sc[j] & 0x0Fu) | ((mn[j] & 0x0Fu) << 4));
                tmp[j - 4] = (byte)(tmp[j - 4] | ((sc[j] >> 4) << 6));
                tmp[j] = (byte)(tmp[j] | ((mn[j] >> 4) << 6));
            }
            Buffer.BlockCopy(tmp, 0, scales12Out, 0, 12);
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus Q4kToMlxAffine(byte[] block, int off, out IkcQ4kMlxAffine aff)
        {
            aff = null;
            if (block == null || block.Length - off < (int)LoQ4kBlockBytes) return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off);
            ushort dmH = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dH) || !Fp16IsFinite(dmH)) return IkcLoStatus.ErrNanPoison;
            var sc = new byte[8];
            var mn = new byte[8];
            IkcLoStatus st = UnpackScaleMinK4(block, off + 4, sc, mn);
            if (st != IkcLoStatus.Ok) return st;
            double d = Fp16ToF64(dH), dmin = Fp16ToF64(dmH);
            var res = new IkcQ4kMlxAffine();
            for (int j = 0; j < 8; j++) {
                double s = d * sc[j], b = -(dmin * mn[j]);
                if (!IsFiniteF64(s) || !IsFiniteF64(b)) return IkcLoStatus.ErrNanPoison;
                res.ScaleF64[j] = s; res.BiasF64[j] = b;
                res.ScaleF16[j] = F64ToFp16Rne(s); res.BiasF16[j] = F64ToFp16Rne(b);
            }
            for (int c = 0; c < 4; c++) {
                int qOff = off + 16 + c * 32;
                for (int l = 0; l < 32; l++) {
                    res.Q[c * 64 + l] = (byte)(block[qOff + l] & 0x0Fu);
                    res.Q[c * 64 + 32 + l] = (byte)(block[qOff + l] >> 4);
                }
            }
            aff = res;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus MlxAffineDequantF64(IkcQ4kMlxAffine aff, double[] dst256)
        {
            if (aff == null || dst256 == null || dst256.Length < (int)LoQ4kBlockElems) return IkcLoStatus.ErrInvalidArg;
            for (int j = 0; j < 8; j++) if (!IsFiniteF64(aff.ScaleF64[j]) || !IsFiniteF64(aff.BiasF64[j])) return IkcLoStatus.ErrNanPoison;
            for (int j = 0; j < 8; j++) {
                double s = aff.ScaleF64[j], b = aff.BiasF64[j];
                for (int l = 0; l < 32; l++) dst256[j * 32 + l] = s * (aff.Q[j * 32 + l] & 0x0Fu) + b;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ4kBlockF64(byte[] block, int off, double[] dst256, int dstOff)
        {
            if (block == null || dst256 == null || block.Length - off < (int)LoQ4kBlockBytes || dst256.Length - dstOff < (int)LoQ4kBlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off), dmH = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dH) || !Fp16IsFinite(dmH)) return IkcLoStatus.ErrNanPoison;
            var sc = new byte[8]; var mn = new byte[8];
            IkcLoStatus st = UnpackScaleMinK4(block, off + 4, sc, mn);
            if (st != IkcLoStatus.Ok) return st;
            double d = Fp16ToF64(dH), dmin = Fp16ToF64(dmH);
            for (int c = 0; c < 4; c++) {
                int qOff = off + 16 + c * 32;
                double d1 = d * sc[2 * c], m1 = dmin * mn[2 * c];
                double d2 = d * sc[2 * c + 1], m2 = dmin * mn[2 * c + 1];
                for (int l = 0; l < 32; l++) {
                    dst256[dstOff + c * 64 + l] = d1 * (block[qOff + l] & 0x0Fu) - m1;
                    dst256[dstOff + c * 64 + 32 + l] = d2 * (block[qOff + l] >> 4) - m2;
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ50BlockF64(byte[] block, int off, double[] dst32, int dstOff)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoQ50BlockBytes || dst32.Length - dstOff < (int)LoQ50BlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off);
            if (!Fp16IsFinite(dH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            uint qh = RdU32Le(block, off + 2);
            for (int j = 0; j < 16; j++) {
                byte qb = block[off + 6 + j];
                uint xh0 = ((qh >> j) & 1u) << 4;
                uint xh1 = ((qh >> (j + 16)) & 1u) << 4;
                dst32[dstOff + j] = (double)((int)((qb & 0x0Fu) | xh0) - 16) * d;
                dst32[dstOff + j + 16] = (double)((int)(((uint)qb >> 4) | xh1) - 16) * d;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ51BlockF64(byte[] block, int off, double[] dst32, int dstOff)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoQ51BlockBytes || dst32.Length - dstOff < (int)LoQ51BlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off), mH = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dH) || !Fp16IsFinite(mH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH), m = Fp16ToF64(mH);
            uint qh = RdU32Le(block, off + 4);
            for (int j = 0; j < 16; j++) {
                byte qb = block[off + 8 + j];
                uint xh0 = ((qh >> j) & 1u) << 4;
                uint xh1 = ((qh >> (j + 16)) & 1u) << 4;
                dst32[dstOff + j] = (double)((qb & 0x0Fu) | xh0) * d + m;
                dst32[dstOff + j + 16] = (double)(((uint)qb >> 4) | xh1) * d + m;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ6kBlockF64(byte[] block, int off, double[] dst256, int dstOff)
        {
            if (block == null || dst256 == null || block.Length - off < (int)LoQ6kBlockBytes || dst256.Length - dstOff < (int)LoQ6kBlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off + 208);
            if (!Fp16IsFinite(dH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            for (int n = 0; n < 256; n += 128) {
                int qlOff = off + (n / 2);
                int qhOff = off + 128 + (n / 4);
                int scOff = off + 192 + (n / 16);
                for (int l = 0; l < 32; l++) {
                    int isIdx = l / 16;
                    int q1 = (int)((block[qlOff + l] & 0x0Fu) | (((uint)block[qhOff + l] & 3u) << 4)) - 32;
                    int q2 = (int)((block[qlOff + l + 32] & 0x0Fu) | ((((uint)block[qhOff + l] >> 2) & 3u) << 4)) - 32;
                    int q3 = (int)(((uint)block[qlOff + l] >> 4) | ((((uint)block[qhOff + l] >> 4) & 3u) << 4)) - 32;
                    int q4 = (int)(((uint)block[qlOff + l + 32] >> 4) | ((((uint)block[qhOff + l] >> 6) & 3u) << 4)) - 32;
                    dst256[dstOff + n + l + 0] = d * unchecked((sbyte)block[scOff + isIdx + 0]) * q1;
                    dst256[dstOff + n + l + 32] = d * unchecked((sbyte)block[scOff + isIdx + 2]) * q2;
                    dst256[dstOff + n + l + 64] = d * unchecked((sbyte)block[scOff + isIdx + 4]) * q3;
                    dst256[dstOff + n + l + 96] = d * unchecked((sbyte)block[scOff + isIdx + 6]) * q4;
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ80BlockF64(byte[] block, int off, double[] dst32, int dstOff)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoQ80BlockBytes || dst32.Length - dstOff < (int)LoQ80BlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off);
            if (!Fp16IsFinite(dH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            for (int j = 0; j < 32; j++) dst32[dstOff + j] = d * unchecked((sbyte)block[off + 2 + j]);
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantQ81BlockF64(byte[] block, int off, double[] dst32, int dstOff)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoQ81BlockBytes || dst32.Length - dstOff < (int)LoQ81BlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off), sH = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dH) || !Fp16IsFinite(sH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            for (int j = 0; j < 32; j++) dst32[dstOff + j] = d * unchecked((sbyte)block[off + 4 + j]);
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus Q81CheckSumF64(byte[] block, int off, out double expectedS, out double storedS, out double absErr)
        {
            expectedS = 0.0; storedS = 0.0; absErr = 0.0;
            if (block == null || block.Length - off < (int)LoQ81BlockBytes) return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off), sH = RdU16Le(block, off + 2);
            if (!Fp16IsFinite(dH) || !Fp16IsFinite(sH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            double ss = Fp16ToF64(sH);
            int sumQ = 0;
            for (int j = 0; j < 32; j++) sumQ += unchecked((sbyte)block[off + 4 + j]);
            double es = d * sumQ;
            expectedS = es; storedS = ss; absErr = AbsF64(es - ss);
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantIq4nlBlockF64(byte[] block, int off, double[] dst32, int dstOff)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoIq4nlBlockBytes || dst32.Length - dstOff < (int)LoIq4nlBlockElems)
                return IkcLoStatus.ErrInvalidArg;
            ushort dH = RdU16Le(block, off);
            if (!Fp16IsFinite(dH)) return IkcLoStatus.ErrNanPoison;
            double d = Fp16ToF64(dH);
            for (int j = 0; j < 16; j++) {
                byte qb = block[off + 2 + j];
                dst32[dstOff + j] = d * KvaluesIq4nl[qb & 0x0Fu];
                dst32[dstOff + j + 16] = d * KvaluesIq4nl[qb >> 4];
            }
            return IkcLoStatus.Ok;
        }

        static IkcLoStatus DequantGgmlBlockF64(IkcLoDtype dt, byte[] blk, int off, double[] dst, int dstOff)
        {
            switch (dt) {
                case IkcLoDtype.Q4K: return DequantQ4kBlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Q50: return DequantQ50BlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Q51: return DequantQ51BlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Q6K: return DequantQ6kBlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Q80: return DequantQ80BlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Q81: return DequantQ81BlockF64(blk, off, dst, dstOff);
                case IkcLoDtype.Iq4Nl: return DequantIq4nlBlockF64(blk, off, dst, dstOff);
                default: return IkcLoStatus.ErrBadDtype;
            }
        }

        static IkcLoStatus ValidateGgmlBlockScales(IkcLoDtype dt, byte[] blk, int off)
        {
            switch (dt) {
                case IkcLoDtype.Q4K:
                case IkcLoDtype.Q51:
                case IkcLoDtype.Q81:
                    return Fp16IsFinite(RdU16Le(blk, off)) && Fp16IsFinite(RdU16Le(blk, off + 2)) ? IkcLoStatus.Ok : IkcLoStatus.ErrNanPoison;
                case IkcLoDtype.Q50:
                case IkcLoDtype.Q80:
                case IkcLoDtype.Iq4Nl:
                    return Fp16IsFinite(RdU16Le(blk, off)) ? IkcLoStatus.Ok : IkcLoStatus.ErrNanPoison;
                case IkcLoDtype.Q6K:
                    return Fp16IsFinite(RdU16Le(blk, off + 208)) ? IkcLoStatus.Ok : IkcLoStatus.ErrNanPoison;
                default:
                    return IkcLoStatus.ErrBadDtype;
            }
        }

        internal static IkcLoStatus GgmlRawBytes(IkcLoDtype dt, uint rows, uint k, out ulong outBytes)
        {
            outBytes = 0UL;
            if (rows == 0u || k == 0u) return IkcLoStatus.ErrInvalidArg;
            uint blkElems, blkBytes;
            IkcLoStatus st = GgufDtypeInfo(dt, out blkElems, out blkBytes);
            if (st != IkcLoStatus.Ok) return st;
            if ((k % blkElems) != 0u) return IkcLoStatus.ErrBadAlign;
            ulong totalBlocks, totalBytes;
            if (MulU64Ovf(rows, k / blkElems, out totalBlocks) || MulU64Ovf(totalBlocks, blkBytes, out totalBytes))
                return IkcLoStatus.ErrOverflow;
            outBytes = totalBytes;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus DequantGgmlMatrixF64(IkcLoDtype dt, uint rows, uint k, byte[] srcGgml, double[] dstF64)
        {
            if (srcGgml == null || dstF64 == null) return IkcLoStatus.ErrInvalidArg;
            ulong needBytes, needElems;
            IkcLoStatus st = GgmlRawBytes(dt, rows, k, out needBytes);
            if (st != IkcLoStatus.Ok) return st;
            if ((ulong)srcGgml.Length < needBytes) return IkcLoStatus.ErrBufferTooSmall;
            if (MulU64Ovf(rows, k, out needElems)) return IkcLoStatus.ErrOverflow;
            if ((ulong)dstF64.Length < needElems) return IkcLoStatus.ErrBufferTooSmall;
            uint blkElems, blkBytes;
            GgufDtypeInfo(dt, out blkElems, out blkBytes);
            int nBlocks = (int)(needBytes / blkBytes);
            for (int b = 0; b < nBlocks; b++) {
                if ((st = ValidateGgmlBlockScales(dt, srcGgml, b * (int)blkBytes)) != IkcLoStatus.Ok) return st;
            }
            for (int b = 0; b < nBlocks; b++) {
                if ((st = DequantGgmlBlockF64(dt, srcGgml, b * (int)blkBytes, dstF64, b * (int)blkElems)) != IkcLoStatus.Ok) return st;
            }
            return IkcLoStatus.Ok;
        }

        struct FieldDesc
        {
            internal int RawOff;
            internal int Len;
            internal int PlaneOff;
            internal FieldDesc(int rawOff, int len, int planeOff) { RawOff = rawOff; Len = len; PlaneOff = planeOff; }
        }

        static FieldDesc[] GetSoaTile16Fields(IkcLoDtype dt)
        {
            switch (dt) {
                case IkcLoDtype.Q4K: return new[] { new FieldDesc(16, 128, 0), new FieldDesc(4, 12, 2048), new FieldDesc(0, 2, 2240), new FieldDesc(2, 2, 2272) };
                case IkcLoDtype.Q50: return new[] { new FieldDesc(6, 16, 0), new FieldDesc(2, 4, 256), new FieldDesc(0, 2, 320) };
                case IkcLoDtype.Q51: return new[] { new FieldDesc(8, 16, 0), new FieldDesc(4, 4, 256), new FieldDesc(0, 2, 320), new FieldDesc(2, 2, 352) };
                case IkcLoDtype.Q6K: return new[] { new FieldDesc(0, 128, 0), new FieldDesc(128, 64, 2048), new FieldDesc(192, 16, 3072), new FieldDesc(208, 2, 3328) };
                case IkcLoDtype.Q80: return new[] { new FieldDesc(2, 32, 0), new FieldDesc(0, 2, 512) };
                case IkcLoDtype.Q81: return new[] { new FieldDesc(4, 32, 0), new FieldDesc(0, 2, 512), new FieldDesc(2, 2, 544) };
                case IkcLoDtype.Iq4Nl: return new[] { new FieldDesc(2, 16, 0), new FieldDesc(0, 2, 256) };
                default: return null;
            }
        }

        internal static IkcLoStatus SoaTile16Bytes(IkcLoDtype dt, uint rows, uint k, out ulong outBytes)
        {
            outBytes = 0UL;
            if (rows == 0u || k == 0u) return IkcLoStatus.ErrInvalidArg;
            uint blkElems, blkBytes;
            IkcLoStatus st = GgufDtypeInfo(dt, out blkElems, out blkBytes);
            if (st != IkcLoStatus.Ok) return st;
            if ((k % blkElems) != 0u) return IkcLoStatus.ErrBadAlign;
            if (rows > uint.MaxValue - 15u) return IkcLoStatus.ErrOverflow;
            ulong nTiles = (rows + 15u) / 16u;
            ulong kBlocks = k / blkElems;
            ulong tileBytes = LoSoaTile16Rows * blkBytes;
            ulong numTilesK, total;
            if (MulU64Ovf(nTiles, kBlocks, out numTilesK) || MulU64Ovf(numTilesK, tileBytes, out total)) return IkcLoStatus.ErrOverflow;
            outBytes = total;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus SoaTile16Pack(IkcLoDtype dt, uint rows, uint k, byte[] srcGgml, byte[] dstPlanar)
        {
            if (srcGgml == null || dstPlanar == null) return IkcLoStatus.ErrInvalidArg;
            ulong needSrc, needDst;
            IkcLoStatus st;
            if ((st = GgmlRawBytes(dt, rows, k, out needSrc)) != IkcLoStatus.Ok) return st;
            if ((st = SoaTile16Bytes(dt, rows, k, out needDst)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcGgml.Length < needSrc || (ulong)dstPlanar.Length < needDst) return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcGgml, dstPlanar)) return IkcLoStatus.ErrAliasing;
            uint blkElems, blkBytes;
            GgufDtypeInfo(dt, out blkElems, out blkBytes);
            FieldDesc[] fields = GetSoaTile16Fields(dt);
            if (fields == null) return IkcLoStatus.ErrBadDtype;
            uint nTiles = (rows + 15u) / 16u;
            uint kBlocks = k / blkElems;
            int tileBytes = (int)(LoSoaTile16Rows * blkBytes);
            for (uint t = 0u; t < nTiles; t++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    int tileOff = (int)((t * kBlocks + kb) * (uint)tileBytes);
                    for (uint r = 0u; r < LoSoaTile16Rows; r++) {
                        uint row = t * LoSoaTile16Rows + r;
                        if (row < rows) {
                            int blkOff = (int)((row * kBlocks + kb) * blkBytes);
                            for (int f = 0; f < fields.Length; f++)
                                Buffer.BlockCopy(srcGgml, blkOff + fields[f].RawOff, dstPlanar, tileOff + fields[f].PlaneOff + (int)r * fields[f].Len, fields[f].Len);
                        } else {
                            for (int f = 0; f < fields.Length; f++)
                                Array.Clear(dstPlanar, tileOff + fields[f].PlaneOff + (int)r * fields[f].Len, fields[f].Len);
                        }
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        static IkcLoStatus CheckSoaTile16ZeroPad(FieldDesc[] fields, uint rows, uint nTiles, uint kBlocks, int tileBytes, byte[] srcPlanar)
        {
            if ((rows % LoSoaTile16Rows) == 0u || nTiles == 0u) return IkcLoStatus.Ok;
            uint t = nTiles - 1u;
            for (uint kb = 0u; kb < kBlocks; kb++) {
                int tileOff = (int)((t * kBlocks + kb) * (uint)tileBytes);
                for (uint r = rows % LoSoaTile16Rows; r < LoSoaTile16Rows; r++) {
                    for (int f = 0; f < fields.Length; f++) {
                        int p = tileOff + fields[f].PlaneOff + (int)r * fields[f].Len;
                        for (int i = 0; i < fields[f].Len; i++) if (srcPlanar[p + i] != 0) return IkcLoStatus.ErrBadPad;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus SoaTile16Unpack(IkcLoDtype dt, uint rows, uint k, byte[] srcPlanar, byte[] dstGgml, uint flags)
        {
            if (srcPlanar == null || dstGgml == null) return IkcLoStatus.ErrInvalidArg;
            ulong needSrc, needDst;
            IkcLoStatus st;
            if ((st = SoaTile16Bytes(dt, rows, k, out needSrc)) != IkcLoStatus.Ok) return st;
            if ((st = GgmlRawBytes(dt, rows, k, out needDst)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcPlanar.Length < needSrc || (ulong)dstGgml.Length < needDst) return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcPlanar, dstGgml)) return IkcLoStatus.ErrAliasing;
            uint blkElems, blkBytes;
            GgufDtypeInfo(dt, out blkElems, out blkBytes);
            FieldDesc[] fields = GetSoaTile16Fields(dt);
            if (fields == null) return IkcLoStatus.ErrBadDtype;
            uint nTiles = (rows + 15u) / 16u;
            uint kBlocks = k / blkElems;
            int tileBytes = (int)(LoSoaTile16Rows * blkBytes);
            if ((flags & LoSoaTileFlagStrictZeroPad) != 0u && (st = CheckSoaTile16ZeroPad(fields, rows, nTiles, kBlocks, tileBytes, srcPlanar)) != IkcLoStatus.Ok)
                return st;
            for (uint t = 0u; t < nTiles; t++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    int tileOff = (int)((t * kBlocks + kb) * (uint)tileBytes);
                    for (uint r = 0u; r < LoSoaTile16Rows; r++) {
                        uint row = t * LoSoaTile16Rows + r;
                        if (row >= rows) break;
                        int blkOff = (int)((row * kBlocks + kb) * blkBytes);
                        for (int f = 0; f < fields.Length; f++)
                            Buffer.BlockCopy(srcPlanar, tileOff + fields[f].PlaneOff + (int)r * fields[f].Len, dstGgml, blkOff + fields[f].RawOff, fields[f].Len);
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus SoaTile16DequantF64(IkcLoDtype dt, uint rows, uint k, byte[] srcPlanar, double[] dstF64, uint flags)
        {
            if (srcPlanar == null || dstF64 == null) return IkcLoStatus.ErrInvalidArg;
            ulong needSrc, needElems;
            IkcLoStatus st;
            if ((st = SoaTile16Bytes(dt, rows, k, out needSrc)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcPlanar.Length < needSrc) return IkcLoStatus.ErrBufferTooSmall;
            if (MulU64Ovf(rows, k, out needElems) || (ulong)dstF64.Length < needElems) return IkcLoStatus.ErrBufferTooSmall;
            uint blkElems, blkBytes;
            GgufDtypeInfo(dt, out blkElems, out blkBytes);
            FieldDesc[] fields = GetSoaTile16Fields(dt);
            if (fields == null) return IkcLoStatus.ErrBadDtype;
            uint nTiles = (rows + 15u) / 16u;
            uint kBlocks = k / blkElems;
            int tileBytes = (int)(LoSoaTile16Rows * blkBytes);
            if ((flags & LoSoaTileFlagStrictZeroPad) != 0u && (st = CheckSoaTile16ZeroPad(fields, rows, nTiles, kBlocks, tileBytes, srcPlanar)) != IkcLoStatus.Ok)
                return st;
            var scratch = new byte[LoQ6kBlockBytes];
            for (uint t = 0u; t < nTiles; t++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    int tileOff = (int)((t * kBlocks + kb) * (uint)tileBytes);
                    for (uint r = 0u; r < LoSoaTile16Rows; r++) {
                        uint row = t * LoSoaTile16Rows + r;
                        if (row >= rows) break;
                        for (int f = 0; f < fields.Length; f++)
                            Buffer.BlockCopy(srcPlanar, tileOff + fields[f].PlaneOff + (int)r * fields[f].Len, scratch, fields[f].RawOff, fields[f].Len);
                        if ((st = ValidateGgmlBlockScales(dt, scratch, 0)) != IkcLoStatus.Ok) return st;
                    }
                }
            }
            for (uint t = 0u; t < nTiles; t++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    int tileOff = (int)((t * kBlocks + kb) * (uint)tileBytes);
                    for (uint r = 0u; r < LoSoaTile16Rows; r++) {
                        uint row = t * LoSoaTile16Rows + r;
                        if (row >= rows) break;
                        for (int f = 0; f < fields.Length; f++)
                            Buffer.BlockCopy(srcPlanar, tileOff + fields[f].PlaneOff + (int)r * fields[f].Len, scratch, fields[f].RawOff, fields[f].Len);
                        if ((st = DequantGgmlBlockF64(dt, scratch, 0, dstF64, (int)(row * k + kb * blkElems))) != IkcLoStatus.Ok) return st;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        // --- I6 OCP-MX & NVFP4 128x4 Swizzle & FP64 Decoders ---

        internal static IkcLoStatus MxPaddedRows(uint rows, out uint outPadded)
        {
            outPadded = 0u;
            if (rows == 0u) return IkcLoStatus.ErrInvalidArg;
            if (rows > uint.MaxValue - (LoMxTileM - 1u)) return IkcLoStatus.ErrOverflow;
            uint mt = (rows + LoMxTileM - 1u) / LoMxTileM;
            if (mt > uint.MaxValue / LoMxTileM) return IkcLoStatus.ErrOverflow;
            outPadded = mt * LoMxTileM;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus MxPaddedKblocks(uint kBlocks, out uint outPadded)
        {
            outPadded = 0u;
            if (kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            if (kBlocks > uint.MaxValue - (LoMxTileK - 1u)) return IkcLoStatus.ErrOverflow;
            uint kt = (kBlocks + LoMxTileK - 1u) / LoMxTileK;
            if (kt > uint.MaxValue / LoMxTileK) return IkcLoStatus.ErrOverflow;
            outPadded = kt * LoMxTileK;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus MxSwizzledScaleBytes2D(uint rows, uint kBlocks, out ulong outBytes)
        {
            outBytes = 0UL;
            uint rp, kbp;
            IkcLoStatus st;
            if ((st = MxPaddedRows(rows, out rp)) != IkcLoStatus.Ok) return st;
            if ((st = MxPaddedKblocks(kBlocks, out kbp)) != IkcLoStatus.Ok) return st;
            if (MulU64Ovf(rp, kbp, out outBytes)) return IkcLoStatus.ErrOverflow;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus MxSwizzledScaleBytes3D(uint batch, uint rows, uint kBlocks, out ulong outBytes)
        {
            outBytes = 0UL;
            if (batch == 0u) return IkcLoStatus.ErrInvalidArg;
            ulong slice;
            IkcLoStatus st = MxSwizzledScaleBytes2D(rows, kBlocks, out slice);
            if (st != IkcLoStatus.Ok) return st;
            if (MulU64Ovf(batch, slice, out outBytes)) return IkcLoStatus.ErrOverflow;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus MxSwizzleOffset128x4(uint row, uint kBlk, uint kTiles, out ulong outOffset)
        {
            outOffset = 0UL;
            if (kTiles == 0u) return IkcLoStatus.ErrInvalidArg;
            uint mTile = row / LoMxTileM;
            uint kTile = kBlk / LoMxTileK;
            if (kTile >= kTiles) return IkcLoStatus.ErrInvalidArg;
            uint outerM = row % LoMxAtomOuterM;
            uint innerM = (row % LoMxTileM) / LoMxAtomOuterM;
            uint innerK = kBlk % LoMxTileK;
            ulong tileIdx, baseOff;
            if (MulU64Ovf(mTile, kTiles, out tileIdx) || AddU64Ovf(tileIdx, kTile, out tileIdx) ||
                MulU64Ovf(tileIdx, LoMxTileBytes, out baseOff) ||
                AddU64Ovf(baseOff, (ulong)outerM * 16UL + (ulong)innerM * 4UL + innerK, out outOffset))
                return IkcLoStatus.ErrOverflow;
            return IkcLoStatus.Ok;
        }

        static bool ScaleByteIsNan(byte b, uint flags)
        {
            if ((flags & LoMxFlagUseE4m3fnDomain) != 0u) return (b & 0x7Fu) == 0x7Fu;
            return b == LoUe8m0Nan;
        }

        static IkcLoStatus CheckMxScaleFlags(uint rows, uint kBlocks, uint flags)
        {
            if ((flags & LoMxFlagRequireAlignedRows) != 0u && (rows % LoMxTileM) != 0u) return IkcLoStatus.ErrBadAlign;
            if ((flags & LoMxFlagRequireAlignedK4) != 0u && (kBlocks % LoMxTileK) != 0u) return IkcLoStatus.ErrBadAlign;
            if ((flags & LoMxFlagUseUe8m0Domain) != 0u && (flags & LoMxFlagUseE4m3fnDomain) != 0u) return IkcLoStatus.ErrInvalidArg;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxInterleaveScales128x4(uint rows, uint kBlocks, byte[] srcRowMajor, int srcOff, byte[] dstSwizzled, int dstOff, byte padByte, uint flags)
        {
            if (srcRowMajor == null || dstSwizzled == null || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmBytes = (ulong)rows * kBlocks, swizBytes;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizBytes)) != IkcLoStatus.Ok) return st;
            if ((ulong)(srcRowMajor.Length - srcOff) < rmBytes || (ulong)(dstSwizzled.Length - dstOff) < swizBytes)
                return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcRowMajor, dstSwizzled)) return IkcLoStatus.ErrAliasing;
            if ((flags & LoMxFlagAllowNanScale) == 0u) {
                if (ScaleByteIsNan(padByte, flags)) return IkcLoStatus.ErrNanPoison;
                for (ulong i = 0UL; i < rmBytes; i++) if (ScaleByteIsNan(srcRowMajor[srcOff + (int)i], flags)) return IkcLoStatus.ErrNanPoison;
            }
            uint kbP; MxPaddedKblocks(kBlocks, out kbP);
            uint kTiles = kbP / LoMxTileK;
            for (ulong i = 0UL; i < swizBytes; i++) dstSwizzled[dstOff + (int)i] = padByte;
            for (uint r = 0u; r < rows; r++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    ulong off;
                    MxSwizzleOffset128x4(r, kb, kTiles, out off);
                    dstSwizzled[dstOff + (int)off] = srcRowMajor[srcOff + (int)(r * kBlocks + kb)];
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxDeinterleaveScales128x4(uint rows, uint kBlocks, byte[] srcSwizzled, int srcOff, byte[] dstRowMajor, int dstOff, byte expectedPadByte, uint flags)
        {
            if (srcSwizzled == null || dstRowMajor == null || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmBytes = (ulong)rows * kBlocks, swizBytes;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizBytes)) != IkcLoStatus.Ok) return st;
            if ((ulong)(srcSwizzled.Length - srcOff) < swizBytes || (ulong)(dstRowMajor.Length - dstOff) < rmBytes)
                return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcSwizzled, dstRowMajor)) return IkcLoStatus.ErrAliasing;
            uint rowsP, kbP; MxPaddedRows(rows, out rowsP); MxPaddedKblocks(kBlocks, out kbP);
            uint kTiles = kbP / LoMxTileK;
            for (uint r = 0u; r < rowsP; r++) {
                for (uint kb = 0u; kb < kbP; kb++) {
                    ulong off; MxSwizzleOffset128x4(r, kb, kTiles, out off);
                    byte v = srcSwizzled[srcOff + (int)off];
                    if (r < rows && kb < kBlocks) {
                        if ((flags & LoMxFlagAllowNanScale) == 0u && ScaleByteIsNan(v, flags)) return IkcLoStatus.ErrNanPoison;
                    } else if ((flags & LoMxFlagStrictZeroPad) != 0u && v != expectedPadByte) return IkcLoStatus.ErrBadPad;
                }
            }
            for (uint r = 0u; r < rows; r++) {
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    ulong off; MxSwizzleOffset128x4(r, kb, kTiles, out off);
                    dstRowMajor[dstOff + (int)(r * kBlocks + kb)] = srcSwizzled[srcOff + (int)off];
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxInterleaveScalesBatched128x4(uint batch, uint rows, uint kBlocks, byte[] srcRowMajor, byte[] dstSwizzled, byte padByte, uint flags)
        {
            if (srcRowMajor == null || dstSwizzled == null || batch == 0u || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmSlice = (ulong)rows * kBlocks, swizSlice;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizSlice)) != IkcLoStatus.Ok) return st;
            ulong rmTotal = batch * rmSlice, swizTotal = batch * swizSlice;
            if ((ulong)srcRowMajor.Length < rmTotal || (ulong)dstSwizzled.Length < swizTotal) return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcRowMajor, dstSwizzled)) return IkcLoStatus.ErrAliasing;
            if ((flags & LoMxFlagAllowNanScale) == 0u) {
                if (ScaleByteIsNan(padByte, flags)) return IkcLoStatus.ErrNanPoison;
                for (ulong i = 0UL; i < rmTotal; i++) if (ScaleByteIsNan(srcRowMajor[(int)i], flags)) return IkcLoStatus.ErrNanPoison;
            }
            for (uint b = 0u; b < batch; b++) {
                st = OcpMxInterleaveScales128x4(rows, kBlocks, srcRowMajor, (int)(b * rmSlice), dstSwizzled, (int)(b * swizSlice), padByte, flags);
                if (st != IkcLoStatus.Ok) return st;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxDeinterleaveScalesBatched128x4(uint batch, uint rows, uint kBlocks, byte[] srcSwizzled, byte[] dstRowMajor, byte expectedPadByte, uint flags)
        {
            if (srcSwizzled == null || dstRowMajor == null || batch == 0u || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmSlice = (ulong)rows * kBlocks, swizSlice;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizSlice)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcSwizzled.Length < batch * swizSlice || (ulong)dstRowMajor.Length < batch * rmSlice) return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcSwizzled, dstRowMajor)) return IkcLoStatus.ErrAliasing;
            uint rowsP, kbP; MxPaddedRows(rows, out rowsP); MxPaddedKblocks(kBlocks, out kbP);
            uint kTiles = kbP / LoMxTileK;
            for (uint b = 0u; b < batch; b++) {
                int sBase = (int)(b * swizSlice);
                for (uint r = 0u; r < rowsP; r++) {
                    for (uint kb = 0u; kb < kbP; kb++) {
                        ulong off; MxSwizzleOffset128x4(r, kb, kTiles, out off);
                        byte v = srcSwizzled[sBase + (int)off];
                        if (r < rows && kb < kBlocks) {
                            if ((flags & LoMxFlagAllowNanScale) == 0u && ScaleByteIsNan(v, flags)) return IkcLoStatus.ErrNanPoison;
                        } else if ((flags & LoMxFlagStrictZeroPad) != 0u && v != expectedPadByte) return IkcLoStatus.ErrBadPad;
                    }
                }
            }
            for (uint b = 0u; b < batch; b++) {
                st = OcpMxDeinterleaveScales128x4(rows, kBlocks, srcSwizzled, (int)(b * swizSlice), dstRowMajor, (int)(b * rmSlice), expectedPadByte, flags);
                if (st != IkcLoStatus.Ok) return st;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxShuffleRowsScales128x4(uint rows, uint kBlocks, byte[] srcRowMajor, uint[] rowPerm, byte[] dstSwizzled, byte padByte, uint flags)
        {
            if (srcRowMajor == null || rowPerm == null || dstSwizzled == null || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmBytes = (ulong)rows * kBlocks, swizBytes;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizBytes)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcRowMajor.Length < rmBytes || rowPerm.Length < rows || (ulong)dstSwizzled.Length < swizBytes)
                return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcRowMajor, dstSwizzled)) return IkcLoStatus.ErrAliasing;
            var seen = new bool[rows];
            for (uint dstR = 0u; dstR < rows; dstR++) {
                uint idx = rowPerm[dstR];
                if (idx >= rows || seen[idx]) return IkcLoStatus.ErrInvalidArg;
                seen[idx] = true;
            }
            if ((flags & LoMxFlagAllowNanScale) == 0u) {
                if (ScaleByteIsNan(padByte, flags)) return IkcLoStatus.ErrNanPoison;
                for (ulong i = 0UL; i < rmBytes; i++) if (ScaleByteIsNan(srcRowMajor[(int)i], flags)) return IkcLoStatus.ErrNanPoison;
            }
            uint kbP; MxPaddedKblocks(kBlocks, out kbP);
            uint kTiles = kbP / LoMxTileK;
            for (ulong i = 0UL; i < swizBytes; i++) dstSwizzled[(int)i] = padByte;
            for (uint dstR = 0u; dstR < rows; dstR++) {
                uint srcR = rowPerm[dstR];
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    ulong off; MxSwizzleOffset128x4(dstR, kb, kTiles, out off);
                    dstSwizzled[(int)off] = srcRowMajor[(int)(srcR * kBlocks + kb)];
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxVerifyInterleave128x4(uint rows, uint kBlocks, byte[] srcRowMajor, byte[] candSwizzled, byte expectedPadByte, uint flags, out int firstBadOffset)
        {
            firstBadOffset = -1;
            if (srcRowMajor == null || candSwizzled == null || rows == 0u || kBlocks == 0u) return IkcLoStatus.ErrInvalidArg;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rmBytes = (ulong)rows * kBlocks, swizBytes;
            if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out swizBytes)) != IkcLoStatus.Ok) return st;
            if ((ulong)srcRowMajor.Length < rmBytes || (ulong)candSwizzled.Length < swizBytes) return IkcLoStatus.ErrBufferTooSmall;
            if ((ulong)candSwizzled.Length != swizBytes) return IkcLoStatus.ErrBadPad;
            uint rowsP, kbP; MxPaddedRows(rows, out rowsP); MxPaddedKblocks(kBlocks, out kbP);
            uint kTiles = kbP / LoMxTileK;
            for (uint r = 0u; r < rowsP; r++) {
                for (uint kb = 0u; kb < kbP; kb++) {
                    ulong off; MxSwizzleOffset128x4(r, kb, kTiles, out off);
                    byte got = candSwizzled[(int)off];
                    if (r < rows && kb < kBlocks) {
                        byte exp = srcRowMajor[(int)(r * kBlocks + kb)];
                        if ((flags & LoMxFlagAllowNanScale) == 0u && (ScaleByteIsNan(got, flags) || ScaleByteIsNan(exp, flags))) {
                            firstBadOffset = (int)off;
                            return IkcLoStatus.ErrNanPoison;
                        }
                        if (got != exp) { firstBadOffset = (int)off; return IkcLoStatus.ErrLayoutMismatch; }
                    } else if ((flags & LoMxFlagStrictZeroPad) != 0u && got != expectedPadByte) {
                        firstBadOffset = (int)off;
                        return IkcLoStatus.ErrBadPad;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus OcpMxPadMoeK(IkcLoDtype mxDtype, uint rows, uint kIn, uint kPad, byte[] srcWeights, byte[] srcScales, byte[] dstWeights, byte[] dstScales, byte scalePadByte, uint flags)
        {
            if (srcWeights == null || srcScales == null || dstWeights == null || dstScales == null || rows == 0u || kIn == 0u || kPad < kIn)
                return IkcLoStatus.ErrInvalidArg;
            if ((kIn % LoMxBlockElems) != 0u || (kPad % LoMxBlockElems) != 0u) return IkcLoStatus.ErrBadAlign;
            if ((flags & LoMxFlagRequireAlignedK4) != 0u && (kPad % (LoMxBlockElems * LoMxTileK)) != 0u) return IkcLoStatus.ErrBadAlign;
            int srcWRow, dstWRow;
            if (mxDtype == IkcLoDtype.OcpMxfp4) { srcWRow = (int)(kIn / 2u); dstWRow = (int)(kPad / 2u); }
            else if (mxDtype == IkcLoDtype.OcpMxfp8) { srcWRow = (int)kIn; dstWRow = (int)kPad; }
            else return IkcLoStatus.ErrBadDtype;
            int srcSRow = (int)(kIn / LoMxBlockElems), dstSRow = (int)(kPad / LoMxBlockElems);
            ulong needSw = (ulong)rows * (ulong)srcWRow, needDw = (ulong)rows * (ulong)dstWRow;
            ulong needSs = (ulong)rows * (ulong)srcSRow, needDs = (ulong)rows * (ulong)dstSRow;
            if ((ulong)srcWeights.Length < needSw || (ulong)dstWeights.Length < needDw || (ulong)srcScales.Length < needSs || (ulong)dstScales.Length < needDs)
                return IkcLoStatus.ErrBufferTooSmall;
            if (ReferenceEquals(srcWeights, dstWeights) || ReferenceEquals(srcScales, dstScales)) return IkcLoStatus.ErrAliasing;
            if ((flags & LoMxFlagAllowNanScale) == 0u) {
                if (scalePadByte == LoUe8m0Nan) return IkcLoStatus.ErrNanPoison;
                for (ulong i = 0UL; i < needSs; i++) if (srcScales[(int)i] == LoUe8m0Nan) return IkcLoStatus.ErrNanPoison;
            }
            for (uint r = 0u; r < rows; r++) {
                Buffer.BlockCopy(srcWeights, (int)r * srcWRow, dstWeights, (int)r * dstWRow, srcWRow);
                if (dstWRow > srcWRow) Array.Clear(dstWeights, (int)r * dstWRow + srcWRow, dstWRow - srcWRow);
                Buffer.BlockCopy(srcScales, (int)r * srcSRow, dstScales, (int)r * dstSRow, srcSRow);
                for (int c = srcSRow; c < dstSRow; c++) dstScales[(int)r * dstSRow + c] = scalePadByte;
            }
            return IkcLoStatus.Ok;
        }

        static byte FetchMxScale(byte[] scales, uint row, uint kBlk, uint kBlocks, uint kTiles, IkcLoLayout layout)
        {
            if (layout == IkcLoLayout.RowMajor) return scales[(int)(row * kBlocks + kBlk)];
            ulong off;
            MxSwizzleOffset128x4(row, kBlk, kTiles, out off);
            return scales[(int)off];
        }

        internal static IkcLoStatus Mxfp4DequantRawBlockF64(byte[] block, int off, uint flags, double[] dst32)
        {
            if (block == null || dst32 == null || block.Length - off < (int)LoMxfp4BlockBytes || dst32.Length < (int)LoMxBlockElems)
                return IkcLoStatus.ErrInvalidArg;
            byte e8m0 = block[off];
            bool allowNf = (flags & LoMxFlagAllowNanScale) != 0u || (flags & LoMxFlagAllowNonFiniteOut) != 0u;
            if (Ue8m0IsNan(e8m0) && !allowNf) return IkcLoStatus.ErrNanPoison;
            double scale = Ue8m0ToF64(e8m0);
            for (int i = 0; i < (int)LoMxfp4PackedBytes; i++) {
                byte b = block[off + 1 + i];
                dst32[2 * i] = E2m1ToF64((byte)(b & 0x0Fu)) * scale;
                dst32[2 * i + 1] = E2m1ToF64((byte)(b >> 4)) * scale;
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus Mxfp4DequantF64(uint rows, uint k, byte[] packedE2m1, byte[] scalesUe8m0, IkcLoLayout scaleLayout, IkcLoDtype scaleDtype, uint flags, double[] dstF64)
        {
            if (packedE2m1 == null || scalesUe8m0 == null || dstF64 == null || rows == 0u || k == 0u) return IkcLoStatus.ErrInvalidArg;
            if (scaleDtype != IkcLoDtype.Ue8m0) return IkcLoStatus.ErrBadDtype;
            if ((k % LoMxBlockElems) != 0u) return IkcLoStatus.ErrBadAlign;
            uint kBlocks = k / LoMxBlockElems;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rowPBytes = k / 2u, needPBytes = rows * rowPBytes, needElems = (ulong)rows * k, needSBytes;
            uint kTiles = 1u;
            if (scaleLayout == IkcLoLayout.RowMajor) needSBytes = (ulong)rows * kBlocks;
            else if (scaleLayout == IkcLoLayout.MxInterleave128x4) {
                if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out needSBytes)) != IkcLoStatus.Ok) return st;
                uint kbP; MxPaddedKblocks(kBlocks, out kbP); kTiles = kbP / LoMxTileK;
            } else return IkcLoStatus.ErrUnsupported;
            if ((ulong)packedE2m1.Length < needPBytes || (ulong)scalesUe8m0.Length < needSBytes || (ulong)dstF64.Length < needElems)
                return IkcLoStatus.ErrBufferTooSmall;
            bool allowNf = (flags & LoMxFlagAllowNanScale) != 0u || (flags & LoMxFlagAllowNonFiniteOut) != 0u;
            if (!allowNf) {
                for (uint r = 0u; r < rows; r++)
                    for (uint kb = 0u; kb < kBlocks; kb++)
                        if (Ue8m0IsNan(FetchMxScale(scalesUe8m0, r, kb, kBlocks, kTiles, scaleLayout))) return IkcLoStatus.ErrNanPoison;
            }
            for (uint r = 0u; r < rows; r++) {
                int rp = (int)(r * rowPBytes), rd = (int)(r * k);
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    double scale = Ue8m0ToF64(FetchMxScale(scalesUe8m0, r, kb, kBlocks, kTiles, scaleLayout));
                    for (uint i = 0u; i < LoMxfp4PackedBytes; i++) {
                        byte b = packedE2m1[rp + (int)(kb * LoMxfp4PackedBytes + i)];
                        uint c0 = kb * LoMxBlockElems + 2u * i;
                        dstF64[rd + (int)c0] = E2m1ToF64((byte)(b & 0x0Fu)) * scale;
                        dstF64[rd + (int)c0 + 1] = E2m1ToF64((byte)(b >> 4)) * scale;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus Mxfp8DequantF64(uint rows, uint k, IkcLoDtype elemDtype, byte[] elemsFp8, byte[] scalesUe8m0, IkcLoLayout scaleLayout, IkcLoDtype scaleDtype, uint flags, double[] dstF64)
        {
            if (elemsFp8 == null || scalesUe8m0 == null || dstF64 == null || rows == 0u || k == 0u) return IkcLoStatus.ErrInvalidArg;
            if (elemDtype != IkcLoDtype.Fp8E4m3fn && elemDtype != IkcLoDtype.Fp8E5m2) return IkcLoStatus.ErrBadDtype;
            if (scaleDtype != IkcLoDtype.Ue8m0) return IkcLoStatus.ErrBadDtype;
            if ((k % LoMxBlockElems) != 0u) return IkcLoStatus.ErrBadAlign;
            uint kBlocks = k / LoMxBlockElems;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong needElems = (ulong)rows * k, needSBytes;
            uint kTiles = 1u;
            if (scaleLayout == IkcLoLayout.RowMajor) needSBytes = (ulong)rows * kBlocks;
            else if (scaleLayout == IkcLoLayout.MxInterleave128x4) {
                if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out needSBytes)) != IkcLoStatus.Ok) return st;
                uint kbP; MxPaddedKblocks(kBlocks, out kbP); kTiles = kbP / LoMxTileK;
            } else return IkcLoStatus.ErrUnsupported;
            if ((ulong)elemsFp8.Length < needElems || (ulong)scalesUe8m0.Length < needSBytes || (ulong)dstF64.Length < needElems)
                return IkcLoStatus.ErrBufferTooSmall;
            bool allowNfScale = (flags & LoMxFlagAllowNanScale) != 0u || (flags & LoMxFlagAllowNonFiniteOut) != 0u;
            bool allowNfElem = (flags & LoMxFlagAllowNonFiniteOut) != 0u;
            for (uint r = 0u; r < rows; r++) {
                int re = (int)(r * k);
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    if (!allowNfScale && Ue8m0IsNan(FetchMxScale(scalesUe8m0, r, kb, kBlocks, kTiles, scaleLayout))) return IkcLoStatus.ErrNanPoison;
                    if (!allowNfElem) {
                        for (uint i = 0u; i < LoMxBlockElems; i++)
                            if (!Fp8IsFinite(elemsFp8[re + (int)(kb * LoMxBlockElems + i)], elemDtype)) return IkcLoStatus.ErrNanPoison;
                    }
                }
            }
            for (uint r = 0u; r < rows; r++) {
                int re = (int)(r * k);
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    double scale = Ue8m0ToF64(FetchMxScale(scalesUe8m0, r, kb, kBlocks, kTiles, scaleLayout));
                    for (uint i = 0u; i < LoMxBlockElems; i++) {
                        uint col = kb * LoMxBlockElems + i;
                        double ev;
                        if ((st = Fp8DecodeF64(elemsFp8[re + (int)col], elemDtype, allowNfElem, out ev)) != IkcLoStatus.Ok) return st;
                        dstF64[re + (int)col] = ev * scale;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus Nvfp4DequantF64(uint rows, uint k, byte[] packedE2m1, byte[] scalesE4m3fn, IkcLoLayout scaleLayout, IkcLoDtype scaleDtype, float tensorScaleF32, uint flags, double[] dstF64)
        {
            if (packedE2m1 == null || scalesE4m3fn == null || dstF64 == null || rows == 0u || k == 0u) return IkcLoStatus.ErrInvalidArg;
            if (scaleDtype != IkcLoDtype.Fp8E4m3fn) return IkcLoStatus.ErrBadDtype;
            bool allowNf = (flags & LoMxFlagAllowNanScale) != 0u || (flags & LoMxFlagAllowNonFiniteOut) != 0u;
            if (!allowNf && !IsFiniteF32(tensorScaleF32)) return IkcLoStatus.ErrNanPoison;
            if ((k % LoNvfp4GroupElems) != 0u) return IkcLoStatus.ErrBadAlign;
            uint kBlocks = k / LoNvfp4GroupElems;
            IkcLoStatus st = CheckMxScaleFlags(rows, kBlocks, flags);
            if (st != IkcLoStatus.Ok) return st;
            ulong rowPBytes = k / 2u, needPBytes = rows * rowPBytes, needElems = (ulong)rows * k, needSBytes;
            uint kTiles = 1u;
            if (scaleLayout == IkcLoLayout.RowMajor) needSBytes = (ulong)rows * kBlocks;
            else if (scaleLayout == IkcLoLayout.MxInterleave128x4) {
                if ((st = MxSwizzledScaleBytes2D(rows, kBlocks, out needSBytes)) != IkcLoStatus.Ok) return st;
                uint kbP; MxPaddedKblocks(kBlocks, out kbP); kTiles = kbP / LoMxTileK;
            } else return IkcLoStatus.ErrUnsupported;
            if ((ulong)packedE2m1.Length < needPBytes || (ulong)scalesE4m3fn.Length < needSBytes || (ulong)dstF64.Length < needElems)
                return IkcLoStatus.ErrBufferTooSmall;
            if (!allowNf) {
                for (uint r = 0u; r < rows; r++)
                    for (uint kb = 0u; kb < kBlocks; kb++)
                        if (!Fp8IsFinite(FetchMxScale(scalesE4m3fn, r, kb, kBlocks, kTiles, scaleLayout), IkcLoDtype.Fp8E4m3fn))
                            return IkcLoStatus.ErrNanPoison;
            }
            double gscale = tensorScaleF32;
            for (uint r = 0u; r < rows; r++) {
                int rp = (int)(r * rowPBytes), rd = (int)(r * k);
                for (uint kb = 0u; kb < kBlocks; kb++) {
                    byte sByte = FetchMxScale(scalesE4m3fn, r, kb, kBlocks, kTiles, scaleLayout);
                    double bscale;
                    if ((st = Fp8DecodeF64(sByte, IkcLoDtype.Fp8E4m3fn, allowNf, out bscale)) != IkcLoStatus.Ok) return st;
                    double combined = bscale * gscale;
                    for (uint i = 0u; i < LoNvfp4PackedBytes; i++) {
                        byte b = packedE2m1[rp + (int)(kb * LoNvfp4PackedBytes + i)];
                        uint c0 = kb * LoNvfp4GroupElems + 2u * i;
                        dstF64[rd + (int)c0] = E2m1ToF64((byte)(b & 0x0Fu)) * combined;
                        dstF64[rd + (int)c0 + 1] = E2m1ToF64((byte)(b >> 4)) * combined;
                    }
                }
            }
            return IkcLoStatus.Ok;
        }

        // --- I6 IKCVEC2 Parser & Validator ---

        internal static IkcLoStatus LoVecParseHeader(byte[] blob, out IkcLoVecPackHdr outHdr)
        {
            outHdr = null;
            if (blob == null) return IkcLoStatus.ErrInvalidArg;
            if ((ulong)blob.Length < LoVecHdrBytes) return IkcLoStatus.ErrTruncated;
            for (int i = 0; i < LoVecMagicBytes; i++) if (blob[i] != VecMagic[i]) return IkcLoStatus.ErrBadMagic;
            uint ver = RdU32Le(blob, 8);
            if (ver != LoVecVersion) return IkcLoStatus.ErrBadVersion;
            uint end = RdU32Le(blob, 12);
            if (end != LoVecEndianTag) return IkcLoStatus.ErrBadHeader;
            uint pid = RdU32Le(blob, 16);
            uint nCases = RdU32Le(blob, 20);
            uint flags = RdU32Le(blob, 24);
            uint crc = RdU32Le(blob, 28);
            ulong payload = RdU64Le(blob, 32);
            ulong tocOff = RdU64Le(blob, 40);
            for (int i = 48; i < 64; i++) if (blob[i] != 0) return IkcLoStatus.ErrBadHeader;
            var tmp = new byte[LoVecHdrBytes];
            Buffer.BlockCopy(blob, 0, tmp, 0, (int)LoVecHdrBytes);
            WrU32Le(tmp, 28, 0u);
            if (Crc32c(0u, tmp, 0, (int)LoVecHdrBytes) != crc) return IkcLoStatus.ErrCrcMismatch;
            ulong minToc, tocBytes, tocEnd;
            if (AddU64Ovf(LoVecHdrBytes, payload, out minToc)) return IkcLoStatus.ErrOverflow;
            if (tocOff != minToc) return IkcLoStatus.ErrBadHeader;
            if (MulU64Ovf(nCases, LoVecEntryBytes, out tocBytes) || AddU64Ovf(minToc, tocBytes, out tocEnd)) return IkcLoStatus.ErrOverflow;
            if (tocEnd > (ulong)blob.Length) return IkcLoStatus.ErrTruncated;
            if (tocEnd != (ulong)blob.Length) return IkcLoStatus.ErrBadHeader;
            var h = new IkcLoVecPackHdr {
                Version = ver, EndianTag = end, PackId = pid, NumCases = nCases,
                Flags = flags, HeaderCrc32c = crc, PayloadBytes = payload, TocOffset = tocOff
            };
            Buffer.BlockCopy(blob, 0, h.Magic, 0, 8);
            outHdr = h;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus LoVecParseCase(byte[] blob, IkcLoVecPackHdr hdr, uint idx, out IkcLoVecCaseEntry outEntry)
        {
            outEntry = default(IkcLoVecCaseEntry);
            if (blob == null || hdr == null || idx >= hdr.NumCases) return IkcLoStatus.ErrInvalidArg;
            if (hdr.TocOffset > (ulong)blob.Length) return IkcLoStatus.ErrTruncated;
            ulong off, end;
            if (MulU64Ovf(idx, LoVecEntryBytes, out off) || AddU64Ovf(hdr.TocOffset, off, out off) || AddU64Ovf(off, LoVecEntryBytes, out end))
                return IkcLoStatus.ErrOverflow;
            if (end > (ulong)blob.Length) return IkcLoStatus.ErrTruncated;
            int p = (int)off;
            var e = new IkcLoVecCaseEntry {
                CaseId = RdU32Le(blob, p + 0), Op = RdU32Le(blob, p + 4), ExpectedStatus = RdI32Le(blob, p + 8),
                ShapeFlags = RdU32Le(blob, p + 12), DescOffset = RdU64Le(blob, p + 16), InputOffset = RdU64Le(blob, p + 24),
                InputBytes = RdU64Le(blob, p + 32), GoldenF64Offset = RdU64Le(blob, p + 40), GoldenF64Bytes = RdU64Le(blob, p + 48),
                GoldenCrc32c = RdU32Le(blob, p + 56), Reserved = RdU32Le(blob, p + 60)
            };
            if (e.Reserved != 0u) return IkcLoStatus.ErrBadHeader;
            outEntry = e;
            return IkcLoStatus.Ok;
        }

        internal static IkcLoStatus LoVecValidatePack(byte[] blob, uint expectedPackId, out IkcLoVecPackHdr outHdr)
        {
            outHdr = null;
            IkcLoVecPackHdr h;
            IkcLoStatus st = LoVecParseHeader(blob, out h);
            if (st != IkcLoStatus.Ok) return st;
            if (expectedPackId != 0u && h.PackId != expectedPackId) return IkcLoStatus.ErrBadHeader;
            for (uint i = 0u; i < h.NumCases; i++) {
                IkcLoVecCaseEntry e;
                if ((st = LoVecParseCase(blob, h, i, out e)) != IkcLoStatus.Ok) return st;
                if (h.TocOffset < LoVecHdrBytes + 32UL || e.DescOffset < LoVecHdrBytes || e.DescOffset > h.TocOffset - 32UL)
                    return IkcLoStatus.ErrBadHeader;
                ulong inEnd, gEnd;
                if (e.InputOffset < LoVecHdrBytes || e.InputOffset > h.TocOffset || e.InputBytes > h.TocOffset - e.InputOffset ||
                    AddU64Ovf(e.InputOffset, e.InputBytes, out inEnd) || inEnd > h.TocOffset)
                    return IkcLoStatus.ErrTruncated;
                if (e.GoldenF64Bytes > 0UL) {
                    if (e.GoldenF64Offset < LoVecHdrBytes || e.GoldenF64Offset > h.TocOffset || e.GoldenF64Bytes > h.TocOffset - e.GoldenF64Offset ||
                        AddU64Ovf(e.GoldenF64Offset, e.GoldenF64Bytes, out gEnd) || gEnd > h.TocOffset)
                        return IkcLoStatus.ErrTruncated;
                    if (Crc32c(0u, blob, (int)e.GoldenF64Offset, (int)e.GoldenF64Bytes) != e.GoldenCrc32c)
                        return IkcLoStatus.ErrCrcMismatch;
                } else if (e.GoldenF64Offset != 0UL) return IkcLoStatus.ErrBadHeader;
                else if (e.GoldenCrc32c != 0u) return IkcLoStatus.ErrCrcMismatch;
            }
            outHdr = h;
            return IkcLoStatus.Ok;
        }

        // =====================================================================
        // Instance Facade Methods (for ArcaneWorkbenchServices wiring)
        // =====================================================================

        internal IkcFopStatus VerifyGdnChunkWyParity(IkcFopGdnParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] initState, double tolAbs, double tolRelRms, out IkcFopCmpMetrics metrics)
        {
            metrics = default(IkcFopCmpMetrics);
            int sElems = (int)(p.NumVHeads * p.HeadDimK * p.HeadDimV);
            int oElems = (int)(p.SeqLen * p.NumVHeads * p.HeadDimV);
            var sSeq = new double[sElems];
            var sWy = new double[sElems];
            Array.Copy(initState, sSeq, sElems);
            Array.Copy(initState, sWy, sElems);
            var oSeq = new double[oElems];
            var oWy = new double[oElems];
            ulong scrBytes;
            IkcFopStatus st = GdnWyScratchBytes(p, out scrBytes);
            if (st != IkcFopStatus.Ok) return st;
            var scratch = new double[(scrBytes + 7UL) / 8UL];
            if ((st = GdnSequentialF64(p, q, k, v, gIn, betaIn, sSeq, oSeq)) != IkcFopStatus.Ok) return st;
            if ((st = GdnChunkWyF64(p, q, k, v, gIn, betaIn, sWy, oWy, scratch)) != IkcFopStatus.Ok) return st;
            return FopCompareF64VsF64(oSeq, oWy, oElems, tolAbs, tolRelRms, out metrics);
        }

        internal Ikc5Status CheckExl3VerifyParity(Ikc5VerifyParityCfg cfg, uint vocabSize, float[] row1, float[] rowm, out Ikc5VerifyParityReport report)
        {
            return CheckVerifyParityF32(cfg, vocabSize, row1, 0, rowm, 0, out report);
        }

        internal IkcLoStatus DecodeOcpMxfp4(uint rows, uint k, byte[] packedE2m1, byte[] scalesUe8m0, IkcLoLayout scaleLayout, uint flags, double[] dstF64)
        {
            return Mxfp4DequantF64(rows, k, packedE2m1, scalesUe8m0, scaleLayout, IkcLoDtype.Ue8m0, flags, dstF64);
        }

        internal IkcLoStatus DecodeOcpMxfp8(uint rows, uint k, IkcLoDtype elemDtype, byte[] elemsFp8, byte[] scalesUe8m0, IkcLoLayout scaleLayout, uint flags, double[] dstF64)
        {
            return Mxfp8DequantF64(rows, k, elemDtype, elemsFp8, scalesUe8m0, scaleLayout, IkcLoDtype.Ue8m0, flags, dstF64);
        }

        internal IkcLoStatus DecodeNvfp4(uint rows, uint k, byte[] packedE2m1, byte[] scalesE4m3fn, IkcLoLayout scaleLayout, float tensorScaleF32, uint flags, double[] dstF64)
        {
            return Nvfp4DequantF64(rows, k, packedE2m1, scalesE4m3fn, scaleLayout, IkcLoDtype.Fp8E4m3fn, tensorScaleF32, flags, dstF64);
        }
    }
}
