// Pure C# 7.3 / .NET Framework 4.x port of gguf_m2_compat.{h,c} (MIT-0 reference oracle)
// M2 GGUF Compatibility Reference Oracle & Bounded File Preflight Service.
// Zero external dependencies, zero unsafe code, zero .NET Core-only APIs.
// Preserves all [MODEL_ASSUMPTION] fail-closed gates and integer overflow guards.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ArcaneDesktop
{
    internal enum Gm2GgmlType : uint
    {
        F32 = 0,
        F16 = 1,
        Q4_0 = 2,
        Q4_1 = 3,
        Q5_0 = 6,
        Q5_1 = 7,
        Q8_0 = 8,
        Q8_1 = 9,
        Q2_K = 10,
        Q3_K = 11,
        Q4_K = 12,
        Q5_K = 13,
        Q6_K = 14,
        Q8_K = 15,
        IQ4_NL = 20,
        I8 = 24,
        I16 = 25,
        I32 = 26,
        I64 = 27,
        F64 = 28,
        BF16 = 30,
        TQ1_0 = 34,
        TQ2_0 = 35,
        MXFP4 = 39,
        NVFP4 = 40,
        Q2_0 = 42,
        PTQ1_0 = 143
    }

    internal enum Gm2Status
    {
        Ok = 0,
        ErrNullArg,
        ErrInvalidDims,
        ErrZeroOrNegDim,
        ErrUnusedDimNotOne,
        ErrDimAlign,
        ErrOverflow,
        ErrUnknownType,
        ErrBlockSizeMismatch,
        ErrType40ForkCollision,
        ErrHadamardUnsupported,
        ErrInvalidName,
        ErrDuplicateTensor,
        ErrTooManyTensors,
        ErrGuShapeMismatch,
        ErrBufferTooSmall,
        ErrScaleZero,
        ErrScaleSubnormal,
        ErrScaleInf,
        ErrScaleNan,
        ErrInvalidCodepoint,
        ErrBf16RangeOrNonFinite,
        ErrInvalidString,
        ErrUnknownArchOrProj,
        ErrAliasFingerprintFailed,
        ErrPrefixCollision,
        ErrNamespaceConflict,
        ErrTargetDimMismatch,
        ErrRopeOrderConflict,
        ErrRopeSectionsInvalid,
        ErrAssumedLayoutBlocked
    }

    [Flags]
    internal enum Gm2Warnings : uint
    {
        None = 0u,
        TrailingSingletonCollapsed = 1u << 0,
        GuDtypeMismatchSeparate = 1u << 1,
        AssumedLayoutUsed = 1u << 2,
        Bf16PromoteF32 = 1u << 3,
        Bf16PromoteF16 = 1u << 4,
        AliasNormalized = 1u << 5,
        RopeOrderMissingZyxt = 1u << 6,
        PrefixRemapGlm5 = 1u << 7,
        MtpNamespaceRemap = 1u << 8
    }

    internal enum Gm2GuStatus
    {
        MatchFusable = 0,
        DtypeMismatchSeparate = 1,
        ShapeMismatch = 2
    }

    internal enum Gm2CliffKind
    {
        None = 0,
        PleConv1d = 1,
        Conv1d = 2,
        SsmBetaAlpha = 3,
        RecurrenceOrNorm = 4,
        OddBatchedBf16 = 5
    }

    internal enum Gm2PromoteDtype
    {
        None = 0,
        F32 = 1,
        F16IfInRange = 2,
        F16 = 3
    }

    internal enum Gm2AliasId
    {
        None = 0,
        Minicpmo5 = 1,
        Glm5Next = 2,
        Gemma4Assistant = 3
    }

    internal enum Gm2PreflightVerdict
    {
        Pass = 0,
        PassWithWarnings = 1,
        RefuseAssumedLayout = 2,
        Fail = 3
    }

    internal sealed class Gm2TypeTraits
    {
        internal uint TypeId { get; set; }
        internal string Name { get; set; }
        internal uint BlockSize { get; set; }
        internal uint TypeSize { get; set; }
        internal bool IsQuantized { get; set; }
        internal bool IsAssumedLayout { get; set; }
    }

    internal sealed class Gm2TensorDesc
    {
        internal string Name { get; set; }
        internal uint NDims { get; set; }
        internal long[] Ne { get; set; }
        internal uint GgmlType { get; set; }
        internal ulong ActualNBytes { get; set; }
        internal bool HasActualNBytes { get; set; }

        internal static Gm2TensorDesc Create(
            string name,
            uint nDims,
            long ne0,
            long ne1,
            long ne2,
            long ne3,
            uint ggmlType,
            bool hasActualNBytes = false,
            ulong actualNBytes = 0UL)
        {
            return new Gm2TensorDesc {
                Name = name,
                NDims = nDims,
                Ne = new[] { ne0, ne1, ne2, ne3 },
                GgmlType = ggmlType,
                HasActualNBytes = hasActualNBytes,
                ActualNBytes = actualNBytes
            };
        }
    }

    internal struct Gm2CanonShape
    {
        internal uint OrigDims { get; set; }
        internal uint EffDims { get; set; }
        internal long Ne0 { get; set; }
        internal long Ne1 { get; set; }
        internal long Ne2 { get; set; }
        internal long Ne3 { get; set; }
        internal ulong NElems { get; set; }
        internal ulong ExpectedNBytes { get; set; }
        internal Gm2Warnings Warnings { get; set; }
        internal bool HasInteriorSingleton { get; set; }

        internal long GetPaddedDim(int index)
        {
            switch (index) {
                case 0: return Ne0;
                case 1: return Ne1;
                case 2: return Ne2;
                case 3: return Ne3;
                default: throw new ArgumentOutOfRangeException("index");
            }
        }
    }

    internal struct Gm2GuPairResult
    {
        internal uint LayerIndex { get; set; }
        internal bool IsMoeExps { get; set; }
        internal bool IsSharedExp { get; set; }
        internal uint GateType { get; set; }
        internal uint UpType { get; set; }
        internal bool FusedAllowed { get; set; }
        internal Gm2GuStatus Status { get; set; }
    }

    internal struct Gm2BatchReport
    {
        internal int TotalTensors { get; set; }
        internal int NDims4RawCount { get; set; }
        internal int NDims4CollapsedCount { get; set; }
        internal int NDims4True4dCount { get; set; }
        internal int InteriorSingletonPreservedCount { get; set; }
        internal int GuPairsChecked { get; set; }
        internal int GuPairsFusable { get; set; }
        internal int GuDtypeMismatches { get; set; }
        internal int GuPairsTruncated { get; set; }
        internal int FirstErrorIndex { get; set; }
        internal Gm2Warnings Warnings { get; set; }
    }

    internal struct Gm2Bf16CliffReport
    {
        internal Gm2CliffKind Kind { get; set; }
        internal Gm2PromoteDtype Promote { get; set; }
        internal bool IsCliff { get; set; }
        internal Gm2Warnings Warnings { get; set; }
        internal string Reason { get; set; }
    }

    internal struct Gm2AliasPair
    {
        internal Gm2AliasId Id { get; set; }
        internal string MetadataKey { get; set; }
        internal string LegacyName { get; set; }
        internal string CanonicalName { get; set; }
    }

    internal sealed class Gm2Minicpmo5Ctx
    {
        internal string ProjType { get; set; }
        internal string ClipArch { get; set; }
        internal bool HasVBlk26 { get; set; }
        internal uint VisionLayerCount { get; set; }
        internal uint ScaleFactor { get; set; }
        internal bool HasTextPair { get; set; }
        internal string TextArch { get; set; }
        internal bool HasRopeSectionOrder { get; set; }
        internal string RopeSectionOrder { get; set; }
        internal uint RopeDimSectionsLen { get; set; }
    }

    internal sealed class Gm2Glm5NextCtx
    {
        internal string Arch { get; set; }
        internal bool HasBlockCount { get; set; }
        internal ulong BlockCount { get; set; }
        internal bool HasMixedPrefixes { get; set; }
        internal uint ExpertCount { get; set; }
        internal uint ExpertUsedCount { get; set; }
        internal bool HasKdaOrMlaMeta { get; set; }
        internal bool HasBlk0 { get; set; }
    }

    internal sealed class Gm2Gemma4AsstCtx
    {
        internal string Arch { get; set; }
        internal bool HasNextnNs { get; set; }
        internal bool HasMtpNs { get; set; }
        internal ulong BlockCount { get; set; }
        internal bool IsAdapterOrLora { get; set; }
        internal ulong EmbeddingLength { get; set; }
        internal ulong VocabSize { get; set; }
        internal bool HasTargetDims { get; set; }
        internal ulong TargetEmbeddingLength { get; set; }
        internal ulong TargetVocabSize { get; set; }
    }

    internal struct Gm2AliasResult
    {
        internal Gm2AliasId Id { get; set; }
        internal string Canonical { get; set; }
        internal Gm2Warnings Warnings { get; set; }
        internal bool RemapGlm5Prefix { get; set; }
        internal bool RemapMtpToNextn { get; set; }
        internal bool RopeDefaultedZyxt { get; set; }
        internal string EffectiveRopeOrder { get; set; }
        internal string Reason { get; set; }
    }

    internal sealed class Gm2PreflightOptions
    {
        internal bool AllowAssumedLayout { get; set; }
        internal bool HadamardEnabled { get; set; }
        internal long MaxHeaderBytes { get; set; } = GgufM2CompatOracleService.DefaultMaxHeaderBytes;
        internal int MaxTensors { get; set; } = (int)GgufM2CompatOracleService.MaxBatchTensors;
        internal int MaxMetadataEntries { get; set; } = GgufM2CompatOracleService.DefaultMaxMetadataEntries;
        internal int MaxStringBytes { get; set; } = GgufM2CompatOracleService.DefaultMaxStringBytes;
        internal bool HasTargetDims { get; set; }
        internal ulong TargetEmbeddingLength { get; set; }
        internal ulong TargetVocabSize { get; set; }
    }

    internal sealed class Gm2PreflightReport
    {
        internal Gm2PreflightVerdict Verdict { get; set; }
        internal Gm2Status Status { get; set; }
        internal Gm2Warnings Warnings { get; set; }
        internal string Message { get; set; }
        internal uint GgufVersion { get; set; }
        internal ulong TensorCount { get; set; }
        internal ulong MetadataCount { get; set; }
        internal ulong DataStartOffset { get; set; }
        internal ulong Alignment { get; set; }
        internal string Architecture { get; set; }
        internal string ProjectorType { get; set; }
        internal bool HasAssumedLayoutTensor { get; set; }
        internal List<uint> AssumedLayoutTypes { get; set; } = new List<uint>();
        internal bool HasHadamardFlag { get; set; }
        internal Gm2BatchReport BatchReport { get; set; }
        internal List<Gm2GuPairResult> GuPairs { get; set; } = new List<Gm2GuPairResult>();
        internal List<Gm2Bf16CliffReport> Bf16Cliffs { get; set; } = new List<Gm2Bf16CliffReport>();
        internal bool HasAliasResult { get; set; }
        internal Gm2AliasResult AliasResult { get; set; }
        internal bool HasProjectorAliasResult { get; set; }
        internal Gm2AliasResult ProjectorAliasResult { get; set; }
        internal long BytesReadFromHeader { get; set; }
    }

    internal static class GgufM2CompatOracleService
    {
        internal const uint MaxDims = 4u;
        internal const ulong MaxElemsCap = 1UL << 42;
        internal const uint MaxBatchTensors = 65536u;
        internal const int MaxTensorName = 128;
        internal const int MaxKeyLen = 64;

        internal const uint QkI8Raw = 1u;
        internal const uint BytesI8Raw = 1u;
        internal const uint QkI8Sym = 32u;
        internal const uint BytesI8Sym = 34u;
        internal const uint QkQ2_0 = 64u;
        internal const uint BytesQ2_0 = 18u;
        internal const uint QkTq1_0 = 256u;
        internal const uint BytesTq1_0 = 54u;
        internal const uint QkPtq1_0 = 256u;
        internal const uint BytesPtq1_0 = 54u;

        internal const int TqQsBytes = 48;
        internal const int TqQhBytes = 4;
        internal const int TqQsTritsPerByte = 5;
        internal const int TqQhTritsPerByte = 4;
        internal const byte TqQsLimit = 243;
        internal const byte TqQhLimit = 81;

        internal const uint IkcDtypeI8 = 4u;
        internal const uint IkcDtypeQ5_1 = 22u;

        internal const ulong Bf16OddNe0Small = 16UL;
        internal const ulong Bf16OddNe0Batch = 64UL;
        internal const ulong Bf16OddMaxElems = 1UL << 20;

        internal const float Fp16MaxNormal = 65504.0f;
        internal const float Fp16MinNormal = 6.103515625e-5f;

        internal const uint Minicpmo5VisionLayers = 27u;
        internal const ulong Glm5MaxBlocks = 128UL;
        internal const ulong Gemma4AsstMaxBlocks = 16UL;

        internal const uint GgufMagic = 0x46554747u;
        internal const long DefaultMaxHeaderBytes = 64L * 1024 * 1024;
        internal const long HardMaxHeaderBytes = 256L * 1024 * 1024;
        internal const int DefaultMaxMetadataEntries = 65536;
        internal const int HardMaxMetadataEntries = 131072;
        internal const int DefaultMaxStringBytes = 64 * 1024 * 1024;
        internal const int MaxArrayElements = 2000000;

        private const int BloomWords = 256;
        private const int BloomBits = BloomWords * 64;
        private const int StreamBufferSize = 65536;

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatBits
        {
            [FieldOffset(0)]
            internal float F;
            [FieldOffset(0)]
            internal uint U;
        }

        private static readonly Gm2TypeTraits[] TypeTable = {
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.F32,    Name = "F32",    BlockSize = 1u,   TypeSize = 4u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.F16,    Name = "F16",    BlockSize = 1u,   TypeSize = 2u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q4_0,   Name = "Q4_0",   BlockSize = 32u,  TypeSize = 18u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q4_1,   Name = "Q4_1",   BlockSize = 32u,  TypeSize = 20u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q5_0,   Name = "Q5_0",   BlockSize = 32u,  TypeSize = 22u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q5_1,   Name = "Q5_1",   BlockSize = 32u,  TypeSize = 24u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q8_0,   Name = "Q8_0",   BlockSize = 32u,  TypeSize = 34u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q8_1,   Name = "Q8_1",   BlockSize = 32u,  TypeSize = 36u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q2_K,   Name = "Q2_K",   BlockSize = 256u, TypeSize = 84u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q3_K,   Name = "Q3_K",   BlockSize = 256u, TypeSize = 110u, IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q4_K,   Name = "Q4_K",   BlockSize = 256u, TypeSize = 144u, IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q5_K,   Name = "Q5_K",   BlockSize = 256u, TypeSize = 176u, IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q6_K,   Name = "Q6_K",   BlockSize = 256u, TypeSize = 210u, IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q8_K,   Name = "Q8_K",   BlockSize = 256u, TypeSize = 292u, IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.IQ4_NL, Name = "IQ4_NL", BlockSize = 32u,  TypeSize = 18u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.I8,     Name = "I8",     BlockSize = 1u,   TypeSize = 1u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.I16,    Name = "I16",    BlockSize = 1u,   TypeSize = 2u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.I32,    Name = "I32",    BlockSize = 1u,   TypeSize = 4u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.I64,    Name = "I64",    BlockSize = 1u,   TypeSize = 8u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.F64,    Name = "F64",    BlockSize = 1u,   TypeSize = 8u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.BF16,   Name = "BF16",   BlockSize = 1u,   TypeSize = 2u,   IsQuantized = false, IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.TQ1_0,  Name = "TQ1_0",  BlockSize = 256u, TypeSize = 54u,  IsQuantized = true,  IsAssumedLayout = true  },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.TQ2_0,  Name = "TQ2_0",  BlockSize = 256u, TypeSize = 66u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.MXFP4,  Name = "MXFP4",  BlockSize = 32u,  TypeSize = 17u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.NVFP4,  Name = "NVFP4",  BlockSize = 64u,  TypeSize = 36u,  IsQuantized = true,  IsAssumedLayout = false },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.Q2_0,   Name = "Q2_0",   BlockSize = 64u,  TypeSize = 18u,  IsQuantized = true,  IsAssumedLayout = true  },
            new Gm2TypeTraits { TypeId = (uint)Gm2GgmlType.PTQ1_0, Name = "PTQ1_0", BlockSize = 256u, TypeSize = 54u,  IsQuantized = true,  IsAssumedLayout = true  }
        };

        private static readonly Gm2AliasPair[] AliasTable = {
            new Gm2AliasPair { Id = Gm2AliasId.Minicpmo5,       MetadataKey = "clip.projector_type",  LegacyName = "minicpmo5",        CanonicalName = "minicpmo5_5" },
            new Gm2AliasPair { Id = Gm2AliasId.Glm5Next,        MetadataKey = "general.architecture", LegacyName = "glm5next",         CanonicalName = "glm5-next" },
            new Gm2AliasPair { Id = Gm2AliasId.Gemma4Assistant, MetadataKey = "general.architecture", LegacyName = "gemma4_assistant", CanonicalName = "gemma4-assistant" }
        };

        // GGUF metadata scalar element byte sizes indexed by GGUF value type ID (0..12).
        private static readonly int[] GgufScalarWidths = { 1, 1, 2, 2, 4, 4, 4, 1, 0, 0, 8, 8, 8 };

        internal static string StatusStr(Gm2Status status)
        {
            switch (status) {
                case Gm2Status.Ok:                        return "OK";
                case Gm2Status.ErrNullArg:                return "ERR_NULL_ARG";
                case Gm2Status.ErrInvalidDims:            return "ERR_INVALID_DIMS";
                case Gm2Status.ErrZeroOrNegDim:           return "ERR_ZERO_OR_NEG_DIM";
                case Gm2Status.ErrUnusedDimNotOne:        return "ERR_UNUSED_DIM_NOT_ONE";
                case Gm2Status.ErrDimAlign:               return "ERR_DIM_ALIGN";
                case Gm2Status.ErrOverflow:               return "ERR_OVERFLOW";
                case Gm2Status.ErrUnknownType:            return "ERR_UNKNOWN_TYPE";
                case Gm2Status.ErrBlockSizeMismatch:      return "ERR_BLOCK_SIZE_MISMATCH";
                case Gm2Status.ErrType40ForkCollision:    return "ERR_TYPE40_FORK_COLLISION";
                case Gm2Status.ErrHadamardUnsupported:    return "ERR_HADAMARD_UNSUPPORTED";
                case Gm2Status.ErrInvalidName:            return "ERR_INVALID_NAME";
                case Gm2Status.ErrDuplicateTensor:        return "ERR_DUPLICATE_TENSOR";
                case Gm2Status.ErrTooManyTensors:         return "ERR_TOO_MANY_TENSORS";
                case Gm2Status.ErrGuShapeMismatch:        return "ERR_GU_SHAPE_MISMATCH";
                case Gm2Status.ErrBufferTooSmall:         return "ERR_BUFFER_TOO_SMALL";
                case Gm2Status.ErrScaleZero:              return "ERR_SCALE_ZERO";
                case Gm2Status.ErrScaleSubnormal:         return "ERR_SCALE_SUBNORMAL";
                case Gm2Status.ErrScaleInf:               return "ERR_SCALE_INF";
                case Gm2Status.ErrScaleNan:               return "ERR_SCALE_NAN";
                case Gm2Status.ErrInvalidCodepoint:       return "ERR_INVALID_CODEPOINT";
                case Gm2Status.ErrBf16RangeOrNonFinite:   return "ERR_BF16_RANGE_OR_NONFINITE";
                case Gm2Status.ErrInvalidString:          return "ERR_INVALID_STRING";
                case Gm2Status.ErrUnknownArchOrProj:      return "ERR_UNKNOWN_ARCH_OR_PROJ";
                case Gm2Status.ErrAliasFingerprintFailed: return "ERR_ALIAS_FINGERPRINT_FAILED";
                case Gm2Status.ErrPrefixCollision:        return "ERR_PREFIX_COLLISION";
                case Gm2Status.ErrNamespaceConflict:      return "ERR_NAMESPACE_CONFLICT";
                case Gm2Status.ErrTargetDimMismatch:      return "ERR_TARGET_DIM_MISMATCH";
                case Gm2Status.ErrRopeOrderConflict:      return "ERR_ROPE_ORDER_CONFLICT";
                case Gm2Status.ErrRopeSectionsInvalid:    return "ERR_ROPE_SECTIONS_INVALID";
                case Gm2Status.ErrAssumedLayoutBlocked:   return "ERR_ASSUMED_LAYOUT_BLOCKED";
                default:                                  return "ERR_UNKNOWN";
            }
        }

        // =====================================================================
        // Internal bit & string helpers
        // =====================================================================

        private static ushort ReadU16Le(byte[] p, int offset)
        {
            return (ushort)(p[offset] | (p[offset + 1] << 8));
        }

        private static uint ReadU32Le(byte[] p, int offset)
        {
            return (uint)p[offset]
                | ((uint)p[offset + 1] << 8)
                | ((uint)p[offset + 2] << 16)
                | ((uint)p[offset + 3] << 24);
        }

        private static ulong ReadU64Le(byte[] p, int offset)
        {
            return (ulong)ReadU32Le(p, offset) | ((ulong)ReadU32Le(p, offset + 4) << 32);
        }

        private static int DecodeI8(byte b)
        {
            return b < 128 ? b : (b - 256);
        }

        internal static float U32ToF32(uint bits)
        {
            FloatBits fb = default(FloatBits);
            fb.U = bits;
            return fb.F;
        }

        internal static uint F32ToU32(float f)
        {
            FloatBits fb = default(FloatBits);
            fb.F = f;
            return fb.U;
        }

        internal static double U64ToF64(ulong bits)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)bits));
        }

        internal static ulong F64ToU64(double d)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(d));
        }

        private static bool IsIdentChar(char c)
        {
            if (c >= 'A' && c <= 'Z') return true;
            if (c >= 'a' && c <= 'z') return true;
            if (c >= '0' && c <= '9') return true;
            return c == '.' || c == '_' || c == '-';
        }

        private static char AsciiLower(char c)
        {
            if (c >= 'A' && c <= 'Z') return (char)(c + ('a' - 'A'));
            return c;
        }

        private static bool ContainsAsciiIgnoreCase(string s, string needle)
        {
            if (string.IsNullOrEmpty(needle)) return true;
            if (string.IsNullOrEmpty(s) || s.Length < needle.Length) return false;
            int limit = s.Length - needle.Length;
            for (int i = 0; i <= limit; i++) {
                bool match = true;
                for (int j = 0; j < needle.Length; j++) {
                    if (AsciiLower(s[i + j]) != AsciiLower(needle[j])) {
                        match = false;
                        break;
                    }
                }
                if (match) return true;
            }
            return false;
        }

        private static ulong Fnv1a64(string s)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < s.Length; i++) {
                h ^= (byte)s[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        private static ulong Mix64(ulong x)
        {
            x ^= x >> 30;
            x *= 0xbf58476d1ce4e5b9UL;
            x ^= x >> 27;
            x *= 0x94d049bb133111ebUL;
            x ^= x >> 31;
            return x;
        }

        private static bool BloomTestAndSet(ulong[] bloom, ulong h)
        {
            ulong mask = (ulong)(BloomBits - 1);
            ulong b1 = h & mask;
            ulong b2 = Mix64(h) & mask;
            ulong m1 = 1UL << (int)(b1 & 63UL);
            ulong m2 = 1UL << (int)(b2 & 63UL);
            int w1 = (int)(b1 >> 6);
            int w2 = (int)(b2 >> 6);
            bool hit = ((bloom[w1] & m1) != 0UL) && ((bloom[w2] & m2) != 0UL);
            bloom[w1] |= m1;
            bloom[w2] |= m2;
            return hit;
        }

        // =====================================================================
        // Module 1: Type Traits, n_dims=4 Collapse, Checked nbytes & GU Audit
        // =====================================================================

        internal static Gm2TypeTraits LookupTypeTraits(uint ggmlType)
        {
            for (int i = 0; i < TypeTable.Length; i++) {
                if (TypeTable[i].TypeId == ggmlType) return TypeTable[i];
            }
            return null;
        }

        internal static Gm2Status GgmlToIkcDtype(uint ggmlType, out uint outIkcDtype)
        {
            switch (ggmlType) {
                case (uint)Gm2GgmlType.I8:
                    outIkcDtype = IkcDtypeI8;
                    return Gm2Status.Ok;
                case (uint)Gm2GgmlType.Q5_1:
                    outIkcDtype = IkcDtypeQ5_1;
                    return Gm2Status.Ok;
                default:
                    outIkcDtype = 0u;
                    return Gm2Status.ErrUnknownType;
            }
        }

        internal static Gm2Status ValidateIdentStr(string s, int maxLen)
        {
            if (s == null || maxLen < 0) return Gm2Status.ErrInvalidString;
            if (s.Length == 0 || s.Length > maxLen) return Gm2Status.ErrInvalidString;
            for (int i = 0; i < s.Length; i++) {
                if (!IsIdentChar(s[i])) return Gm2Status.ErrInvalidString;
            }
            return Gm2Status.Ok;
        }

        private static Gm2Status CheckedNBytesImpl(
            long ne0,
            long ne1,
            long ne2,
            long ne3,
            uint ggmlType,
            out ulong outElems,
            out ulong outBytes)
        {
            outElems = 0UL;
            outBytes = 0UL;

            Gm2TypeTraits tr = LookupTypeTraits(ggmlType);
            if (tr == null || tr.BlockSize == 0u || tr.TypeSize == 0u) {
                return Gm2Status.ErrUnknownType;
            }

            if (ne0 <= 0 || ne1 <= 0 || ne2 <= 0 || ne3 <= 0) {
                return Gm2Status.ErrZeroOrNegDim;
            }

            if (((ulong)ne0 % tr.BlockSize) != 0UL) {
                return Gm2Status.ErrDimAlign;
            }

            ulong elems = (ulong)ne0;
            if (elems > MaxElemsCap) return Gm2Status.ErrOverflow;

            ulong d1 = (ulong)ne1;
            if (d1 > MaxElemsCap / elems) return Gm2Status.ErrOverflow;
            elems *= d1;

            ulong d2 = (ulong)ne2;
            if (d2 > MaxElemsCap / elems) return Gm2Status.ErrOverflow;
            elems *= d2;

            ulong d3 = (ulong)ne3;
            if (d3 > MaxElemsCap / elems) return Gm2Status.ErrOverflow;
            elems *= d3;

            ulong blocks = elems / tr.BlockSize;
            if (blocks == 0UL || blocks > ulong.MaxValue / tr.TypeSize) {
                return Gm2Status.ErrOverflow;
            }

            outElems = elems;
            outBytes = blocks * tr.TypeSize;
            return Gm2Status.Ok;
        }

        internal static Gm2Status CheckedTensorNBytes(long[] ne, uint ggmlType, out ulong outBytes)
        {
            outBytes = 0UL;
            if (ne == null || ne.Length < (int)MaxDims) return Gm2Status.ErrNullArg;
            return CheckedNBytesImpl(ne[0], ne[1], ne[2], ne[3], ggmlType, out _, out outBytes);
        }

        internal static Gm2Status CanonicalizeShape(
            uint nDims,
            long[] ne,
            uint ggmlType,
            out Gm2CanonShape result)
        {
            result = default(Gm2CanonShape);
            if (ne == null || ne.Length < (int)MaxDims) return Gm2Status.ErrNullArg;
            if (nDims == 0u || nDims > MaxDims) return Gm2Status.ErrInvalidDims;

            long[] padded = new long[4];
            for (int d = 0; d < (int)nDims; d++) {
                if (ne[d] <= 0) return Gm2Status.ErrZeroOrNegDim;
                padded[d] = ne[d];
            }
            for (int d = (int)nDims; d < (int)MaxDims; d++) {
                if (ne[d] != 1) return Gm2Status.ErrUnusedDimNotOne;
                padded[d] = 1;
            }

            ulong elems;
            ulong bytes;
            Gm2Status st = CheckedNBytesImpl(padded[0], padded[1], padded[2], padded[3], ggmlType, out elems, out bytes);
            if (st != Gm2Status.Ok) return st;

            uint eff = nDims;
            while (eff > 1u && padded[eff - 1u] == 1) {
                eff--;
            }

            Gm2Warnings warnings = Gm2Warnings.None;
            if (eff < nDims) {
                warnings |= Gm2Warnings.TrailingSingletonCollapsed;
            }

            bool interiorOne = false;
            for (uint d = 0u; d + 1u < eff; d++) {
                if (padded[d] == 1) {
                    interiorOne = true;
                    break;
                }
            }

            result = new Gm2CanonShape {
                OrigDims = nDims,
                EffDims = eff,
                Ne0 = padded[0],
                Ne1 = padded[1],
                Ne2 = padded[2],
                Ne3 = padded[3],
                NElems = elems,
                ExpectedNBytes = bytes,
                Warnings = warnings,
                HasInteriorSingleton = interiorOne
            };
            return Gm2Status.Ok;
        }

        internal static Gm2Status ValidateTensorDesc(Gm2TensorDesc desc, out Gm2CanonShape result)
        {
            result = default(Gm2CanonShape);
            if (desc == null) return Gm2Status.ErrNullArg;
            if (ValidateIdentStr(desc.Name, MaxTensorName) != Gm2Status.Ok) {
                return Gm2Status.ErrInvalidName;
            }

            Gm2CanonShape local;
            Gm2Status st = CanonicalizeShape(desc.NDims, desc.Ne, desc.GgmlType, out local);
            if (st != Gm2Status.Ok) return st;

            if (desc.HasActualNBytes && desc.ActualNBytes != local.ExpectedNBytes) {
                return Gm2Status.ErrBlockSizeMismatch;
            }

            result = local;
            return Gm2Status.Ok;
        }

        internal static Gm2Status CheckType40Collision(Gm2TensorDesc desc, string quantTag)
        {
            if (desc == null) return Gm2Status.ErrNullArg;
            if (desc.GgmlType != (uint)Gm2GgmlType.NVFP4) return Gm2Status.Ok;

            if (!string.IsNullOrEmpty(quantTag)) {
                if (ContainsAsciiIgnoreCase(quantTag, "fractal") ||
                    ContainsAsciiIgnoreCase(quantTag, "modchip")) {
                    return Gm2Status.ErrType40ForkCollision;
                }
            }

            Gm2CanonShape sh;
            Gm2Status st = CanonicalizeShape(desc.NDims, desc.Ne, desc.GgmlType, out sh);
            if (st != Gm2Status.Ok) return Gm2Status.ErrType40ForkCollision;

            if (!desc.HasActualNBytes || desc.ActualNBytes != sh.ExpectedNBytes) {
                return Gm2Status.ErrType40ForkCollision;
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status CheckQ2_0HadamardFlag(bool hasHadamardFlag, bool hadamardEnabled)
        {
            if (hasHadamardFlag && !hadamardEnabled) {
                return Gm2Status.ErrHadamardUnsupported;
            }
            return Gm2Status.Ok;
        }

        private struct FfnKey
        {
            internal bool Valid;
            internal bool IsGate;
            internal bool IsMoeExps;
            internal bool IsSharedExp;
            internal uint LayerIndex;
        }

        private static bool ParseFfnGuName(string s, out FfnKey key)
        {
            key = default(FfnKey);
            if (s == null || s.Length < 16 || !s.StartsWith("blk.", StringComparison.Ordinal)) {
                return false;
            }

            int pos = 4;
            ulong layer = 0UL;
            int digits = 0;
            while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') {
                layer = layer * 10UL + (ulong)(s[pos] - '0');
                if (layer > uint.MaxValue) return false;
                pos++;
                digits++;
            }
            if (digits == 0 || pos >= s.Length || s[pos] != '.') return false;
            pos++;

            string rest = s.Substring(pos);
            key.LayerIndex = (uint)layer;

            if (string.Equals(rest, "ffn_gate.weight", StringComparison.Ordinal)) {
                key.IsGate = true;
            } else if (string.Equals(rest, "ffn_up.weight", StringComparison.Ordinal)) {
                key.IsGate = false;
            } else if (string.Equals(rest, "ffn_gate_exps.weight", StringComparison.Ordinal)) {
                key.IsGate = true;
                key.IsMoeExps = true;
            } else if (string.Equals(rest, "ffn_up_exps.weight", StringComparison.Ordinal)) {
                key.IsGate = false;
                key.IsMoeExps = true;
            } else if (string.Equals(rest, "ffn_gate_shexp.weight", StringComparison.Ordinal)) {
                key.IsGate = true;
                key.IsSharedExp = true;
            } else if (string.Equals(rest, "ffn_up_shexp.weight", StringComparison.Ordinal)) {
                key.IsGate = false;
                key.IsSharedExp = true;
            } else {
                return false;
            }

            key.Valid = true;
            return true;
        }

        private static bool SameCanonShape(Gm2CanonShape a, Gm2CanonShape b)
        {
            return a.EffDims == b.EffDims
                && a.Ne0 == b.Ne0
                && a.Ne1 == b.Ne1
                && a.Ne2 == b.Ne2
                && a.Ne3 == b.Ne3;
        }

        internal static Gm2Status AuditTensorBatch(
            IList<Gm2TensorDesc> tensors,
            out Gm2BatchReport report,
            Gm2GuPairResult[] guOut = null)
        {
            report = default(Gm2BatchReport);
            int count = tensors == null ? 0 : tensors.Count;
            if (count > (int)MaxBatchTensors) return Gm2Status.ErrTooManyTensors;

            Gm2BatchReport rep = new Gm2BatchReport { TotalTensors = count };
            if (count == 0) {
                report = rep;
                return Gm2Status.Ok;
            }

            ulong[] bloom = new ulong[BloomWords];
            Gm2CanonShape[] shapes = new Gm2CanonShape[count];
            int guCap = guOut == null ? 0 : guOut.Length;

            // Pass 1: validate every tensor descriptor and check exact duplicates.
            for (int i = 0; i < count; i++) {
                Gm2TensorDesc desc = tensors[i];
                Gm2CanonShape sh;
                Gm2Status st = ValidateTensorDesc(desc, out sh);
                if (st != Gm2Status.Ok) {
                    rep.FirstErrorIndex = i;
                    report = rep;
                    return st;
                }

                ulong h = Fnv1a64(desc.Name);
                if (BloomTestAndSet(bloom, h)) {
                    for (int j = 0; j < i; j++) {
                        if (string.Equals(tensors[j].Name, desc.Name, StringComparison.Ordinal)) {
                            rep.FirstErrorIndex = i;
                            report = rep;
                            return Gm2Status.ErrDuplicateTensor;
                        }
                    }
                }

                shapes[i] = sh;
                rep.Warnings |= sh.Warnings;
                if (sh.OrigDims == 4u) {
                    rep.NDims4RawCount++;
                    if (sh.EffDims < 4u) {
                        rep.NDims4CollapsedCount++;
                    } else {
                        rep.NDims4True4dCount++;
                    }
                }
                if (sh.HasInteriorSingleton) {
                    rep.InteriorSingletonPreservedCount++;
                }
            }

            // Pass 2: pair FFN gate / up tensors (dense, MoE exps, shared exp).
            for (int i = 0; i < count; i++) {
                FfnKey ki;
                if (!ParseFfnGuName(tensors[i].Name, out ki) || !ki.IsGate) continue;

                Gm2CanonShape shi = shapes[i];
                for (int j = 0; j < count; j++) {
                    if (j == i) continue;
                    FfnKey kj;
                    if (!ParseFfnGuName(tensors[j].Name, out kj)) continue;
                    if (kj.IsGate ||
                        kj.LayerIndex != ki.LayerIndex ||
                        kj.IsMoeExps != ki.IsMoeExps ||
                        kj.IsSharedExp != ki.IsSharedExp) {
                        continue;
                    }

                    Gm2CanonShape shj = shapes[j];
                    Gm2GuPairResult pr = new Gm2GuPairResult {
                        LayerIndex = ki.LayerIndex,
                        IsMoeExps = ki.IsMoeExps,
                        IsSharedExp = ki.IsSharedExp,
                        GateType = tensors[i].GgmlType,
                        UpType = tensors[j].GgmlType
                    };

                    if (!SameCanonShape(shi, shj)) {
                        pr.FusedAllowed = false;
                        pr.Status = Gm2GuStatus.ShapeMismatch;
                        if (rep.GuPairsChecked < guCap) {
                            guOut[rep.GuPairsChecked] = pr;
                        }
                        rep.GuPairsChecked++;
                        rep.FirstErrorIndex = j;
                        report = rep;
                        return Gm2Status.ErrGuShapeMismatch;
                    }

                    if (tensors[i].GgmlType != tensors[j].GgmlType) {
                        pr.FusedAllowed = false;
                        pr.Status = Gm2GuStatus.DtypeMismatchSeparate;
                        rep.GuDtypeMismatches++;
                        rep.Warnings |= Gm2Warnings.GuDtypeMismatchSeparate;
                    } else {
                        pr.FusedAllowed = true;
                        pr.Status = Gm2GuStatus.MatchFusable;
                        rep.GuPairsFusable++;
                    }

                    if (rep.GuPairsChecked < guCap) {
                        guOut[rep.GuPairsChecked] = pr;
                    } else if (guOut != null) {
                        rep.GuPairsTruncated++;
                    }
                    rep.GuPairsChecked++;
                    break;
                }
            }

            report = rep;
            return Gm2Status.Ok;
        }

        // =====================================================================
        // Module 2: IEEE-754 Conversions & Write-After-Validation Dequantizers
        // =====================================================================

        internal static Gm2Status Fp16Classify(ushort h)
        {
            uint exp = (uint)((h >> 10) & 0x1F);
            uint mant = (uint)(h & 0x03FF);
            if (exp == 0u) {
                return mant == 0u ? Gm2Status.ErrScaleZero : Gm2Status.ErrScaleSubnormal;
            }
            if (exp == 31u) {
                return mant == 0u ? Gm2Status.ErrScaleInf : Gm2Status.ErrScaleNan;
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status Fp16ToF64Checked(ushort h, out double result)
        {
            result = 0.0;
            Gm2Status st = Fp16Classify(h);
            if (st != Gm2Status.Ok) return st;

            ulong sign = (ulong)((h >> 15) & 1);
            ulong exp = (ulong)((h >> 10) & 0x1F);
            ulong mant = (ulong)(h & 0x03FF);

            ulong f64Bits = (sign << 63)
                | ((exp + (1023UL - 15UL)) << 52)
                | (mant << 42);
            result = U64ToF64(f64Bits);
            return Gm2Status.Ok;
        }

        internal static Gm2Status Fp16ToF32Checked(ushort h, out float result)
        {
            result = 0.0f;
            Gm2Status st = Fp16Classify(h);
            if (st != Gm2Status.Ok) return st;

            uint sign = (uint)((h >> 15) & 1);
            uint exp = (uint)((h >> 10) & 0x1F);
            uint mant = (uint)(h & 0x03FF);

            uint f32Bits = (sign << 31)
                | ((exp + (127u - 15u)) << 23)
                | (mant << 13);
            result = U32ToF32(f32Bits);
            return Gm2Status.Ok;
        }

        internal static float Bf16ToF32(ushort b)
        {
            return U32ToF32(((uint)b) << 16);
        }

        internal static Gm2Status Bf16ToF32Array(ushort[] src, int count, float[] dst)
        {
            if (count < 0) return Gm2Status.ErrBufferTooSmall;
            if (count > 0 && (src == null || dst == null)) return Gm2Status.ErrNullArg;
            if (count > 0 && (src.Length < count || dst.Length < count)) return Gm2Status.ErrBufferTooSmall;
            for (int i = 0; i < count; i++) {
                dst[i] = Bf16ToF32(src[i]);
            }
            return Gm2Status.Ok;
        }

        private static Gm2Status Bf16OneToF16Rne(ushort b, out ushort result)
        {
            result = 0;
            uint fbits = ((uint)b) << 16;
            uint sign = (fbits >> 31) & 1u;
            uint exp = (fbits >> 23) & 0xFFu;
            uint mant = fbits & 0x007FFFFFu;

            if (exp == 0xFFu) return Gm2Status.ErrBf16RangeOrNonFinite;
            if (exp == 0u) {
                if (mant != 0u) return Gm2Status.ErrBf16RangeOrNonFinite;
                result = (ushort)(sign << 15);
                return Gm2Status.Ok;
            }

            if (exp < 113u || exp > 142u) {
                return Gm2Status.ErrBf16RangeOrNonFinite;
            }

            uint hExp = exp - 112u;
            uint hMant = mant >> 13;
            uint rem = mant & 0x1FFFu;
            if (rem > 0x1000u || (rem == 0x1000u && (hMant & 1u) != 0u)) {
                hMant++;
                if (hMant == 0x0400u) {
                    hMant = 0u;
                    hExp++;
                }
            }
            if (hExp >= 31u) {
                return Gm2Status.ErrBf16RangeOrNonFinite;
            }

            result = (ushort)((sign << 15) | (hExp << 10) | hMant);
            return Gm2Status.Ok;
        }

        internal static Gm2Status Bf16ToF16ArrayChecked(ushort[] src, int count, ushort[] dst)
        {
            if (count < 0) return Gm2Status.ErrBufferTooSmall;
            if (count > 0 && (src == null || dst == null)) return Gm2Status.ErrNullArg;
            if (count > 0 && (src.Length < count || dst.Length < count)) return Gm2Status.ErrBufferTooSmall;

            ushort tmp;
            for (int i = 0; i < count; i++) {
                Gm2Status st = Bf16OneToF16Rne(src[i], out tmp);
                if (st != Gm2Status.Ok) return st;
            }
            for (int i = 0; i < count; i++) {
                Bf16OneToF16Rne(src[i], out dst[i]);
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status Q8_0IsZeroScalePayload(byte[] block, out bool isSuspicious)
        {
            isSuspicious = false;
            if (block == null) return Gm2Status.ErrNullArg;
            if (block.Length < (int)BytesI8Sym) return Gm2Status.ErrBufferTooSmall;

            ushort dBits = ReadU16Le(block, 0);
            if ((dBits & 0x7FFF) == 0) {
                for (int i = 0; i < (int)QkI8Sym; i++) {
                    if (block[2 + i] != 0) {
                        isSuspicious = true;
                        return Gm2Status.Ok;
                    }
                }
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status DequantI8Raw(byte[] src, int nElems, float[] dst)
        {
            if (nElems < 0) return Gm2Status.ErrBufferTooSmall;
            if (nElems > 0 && (src == null || dst == null)) return Gm2Status.ErrNullArg;
            if (nElems > 0 && (src.Length < nElems || dst.Length < nElems)) return Gm2Status.ErrBufferTooSmall;

            for (int i = 0; i < nElems; i++) {
                dst[i] = DecodeI8(src[i]);
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status DequantI8SymBlock(
            byte[] src,
            int srcOffset,
            float[] dst,
            int dstOffset,
            ref Gm2Warnings outWarnings)
        {
            if (src == null || dst == null) return Gm2Status.ErrNullArg;
            if (srcOffset < 0 || dstOffset < 0 ||
                src.Length - srcOffset < (int)BytesI8Sym ||
                dst.Length - dstOffset < (int)QkI8Sym) {
                return Gm2Status.ErrBufferTooSmall;
            }

            ushort dBits = ReadU16Le(src, srcOffset);
            double d;
            Gm2Status st = Fp16ToF64Checked(dBits, out d);
            if (st != Gm2Status.Ok) return st;

            for (int i = 0; i < (int)QkI8Sym; i++) {
                int q = DecodeI8(src[srcOffset + 2 + i]);
                dst[dstOffset + i] = (float)(q * d);
            }
            outWarnings |= Gm2Warnings.AssumedLayoutUsed;
            return Gm2Status.Ok;
        }

        internal static Gm2Status DequantI8SymBlock(byte[] src, float[] dst, ref Gm2Warnings outWarnings)
        {
            return DequantI8SymBlock(src, 0, dst, 0, ref outWarnings);
        }

        internal static Gm2Status DequantI8SymRows(
            byte[] src,
            int nBlocks,
            float[] dst,
            ref Gm2Warnings outWarnings)
        {
            if (nBlocks < 0) return Gm2Status.ErrBufferTooSmall;
            if (nBlocks > 0 && (src == null || dst == null)) return Gm2Status.ErrNullArg;
            if (nBlocks > int.MaxValue / (int)BytesI8Sym || nBlocks > int.MaxValue / (int)QkI8Sym) {
                return Gm2Status.ErrOverflow;
            }
            int needSrc = nBlocks * (int)BytesI8Sym;
            int needDst = nBlocks * (int)QkI8Sym;
            if (src != null && src.Length < needSrc) return Gm2Status.ErrBufferTooSmall;
            if (dst != null && dst.Length < needDst) return Gm2Status.ErrBufferTooSmall;

            // Validate every block scale BEFORE writing any output element.
            for (int b = 0; b < nBlocks; b++) {
                ushort dBits = ReadU16Le(src, b * (int)BytesI8Sym);
                Gm2Status st = Fp16Classify(dBits);
                if (st != Gm2Status.Ok) return st;
            }
            for (int b = 0; b < nBlocks; b++) {
                Gm2Status st = DequantI8SymBlock(src, b * (int)BytesI8Sym, dst, b * (int)QkI8Sym, ref outWarnings);
                if (st != Gm2Status.Ok) return st;
            }
            return Gm2Status.Ok;
        }

        // [MODEL_ASSUMPTION] Q2_0 (type 42, QK=64, 18 B = 2.25 bpw):
        // sequential LSB-first 2-bit codes in qs[16], offset (code - 2).
        internal static Gm2Status DequantQ2_0Block(
            byte[] src,
            int srcOffset,
            float[] dst,
            int dstOffset,
            ref Gm2Warnings outWarnings)
        {
            if (src == null || dst == null) return Gm2Status.ErrNullArg;
            if (srcOffset < 0 || dstOffset < 0 ||
                src.Length - srcOffset < (int)BytesQ2_0 ||
                dst.Length - dstOffset < (int)QkQ2_0) {
                return Gm2Status.ErrBufferTooSmall;
            }

            ushort dBits = ReadU16Le(src, srcOffset);
            double d;
            Gm2Status st = Fp16ToF64Checked(dBits, out d);
            if (st != Gm2Status.Ok) return st;

            for (int i = 0; i < (int)QkQ2_0; i++) {
                byte b = src[srcOffset + 2 + (i >> 2)];
                int code = (b >> ((i & 3) * 2)) & 0x3;
                int q = code - 2;
                dst[dstOffset + i] = (float)(q * d);
            }
            outWarnings |= Gm2Warnings.AssumedLayoutUsed;
            return Gm2Status.Ok;
        }

        internal static Gm2Status DequantQ2_0Block(byte[] src, float[] dst, ref Gm2Warnings outWarnings)
        {
            return DequantQ2_0Block(src, 0, dst, 0, ref outWarnings);
        }

        internal static Gm2Status DequantQ2_0Rows(
            byte[] src,
            int nBlocks,
            float[] dst,
            ref Gm2Warnings outWarnings)
        {
            if (nBlocks < 0) return Gm2Status.ErrBufferTooSmall;
            if (nBlocks > 0 && (src == null || dst == null)) return Gm2Status.ErrNullArg;
            if (nBlocks > int.MaxValue / (int)BytesQ2_0 || nBlocks > int.MaxValue / (int)QkQ2_0) {
                return Gm2Status.ErrOverflow;
            }
            int needSrc = nBlocks * (int)BytesQ2_0;
            int needDst = nBlocks * (int)QkQ2_0;
            if (src != null && src.Length < needSrc) return Gm2Status.ErrBufferTooSmall;
            if (dst != null && dst.Length < needDst) return Gm2Status.ErrBufferTooSmall;

            for (int b = 0; b < nBlocks; b++) {
                ushort dBits = ReadU16Le(src, b * (int)BytesQ2_0);
                Gm2Status st = Fp16Classify(dBits);
                if (st != Gm2Status.Ok) return st;
            }
            for (int b = 0; b < nBlocks; b++) {
                Gm2Status st = DequantQ2_0Block(src, b * (int)BytesQ2_0, dst, b * (int)QkQ2_0, ref outWarnings);
                if (st != Gm2Status.Ok) return st;
            }
            return Gm2Status.Ok;
        }

        private static Gm2Status DequantTernaryBase3Impl(
            byte[] src,
            int qsOffset,
            int qhOffset,
            ushort dBits,
            float[] dst,
            int dstOffset,
            ref Gm2Warnings outWarnings)
        {
            double d;
            Gm2Status st = Fp16ToF64Checked(dBits, out d);
            if (st != Gm2Status.Ok) return st;

            for (int i = 0; i < TqQsBytes; i++) {
                if (src[qsOffset + i] >= TqQsLimit) return Gm2Status.ErrInvalidCodepoint;
            }
            for (int i = 0; i < TqQhBytes; i++) {
                if (src[qhOffset + i] >= TqQhLimit) return Gm2Status.ErrInvalidCodepoint;
            }

            int outIdx = dstOffset;
            for (int i = 0; i < TqQsBytes; i++) {
                int v = src[qsOffset + i];
                for (int k = 0; k < TqQsTritsPerByte; k++) {
                    int trit = (v % 3) - 1;
                    v /= 3;
                    dst[outIdx++] = (float)(trit * d);
                }
            }
            for (int i = 0; i < TqQhBytes; i++) {
                int v = src[qhOffset + i];
                for (int k = 0; k < TqQhTritsPerByte; k++) {
                    int trit = (v % 3) - 1;
                    v /= 3;
                    dst[outIdx++] = (float)(trit * d);
                }
            }

            outWarnings |= Gm2Warnings.AssumedLayoutUsed;
            return Gm2Status.Ok;
        }

        // [MODEL_ASSUMPTION] TQ1_0 (34): scale-last qs[48] + qh[4] + FP16 LE d.
        internal static Gm2Status DequantTq1_0Block(
            byte[] src,
            float[] dst,
            ref Gm2Warnings outWarnings)
        {
            if (src == null || dst == null) return Gm2Status.ErrNullArg;
            if (src.Length < (int)BytesTq1_0 || dst.Length < (int)QkTq1_0) {
                return Gm2Status.ErrBufferTooSmall;
            }
            return DequantTernaryBase3Impl(
                src,
                0,
                TqQsBytes,
                ReadU16Le(src, TqQsBytes + TqQhBytes),
                dst,
                0,
                ref outWarnings);
        }

        // [MODEL_ASSUMPTION] PTQ1_0 (143): scale-first FP16 LE d + qs[48] + qh[4].
        // Fails closed with ErrAssumedLayoutBlocked unless allowAssumedLayout is true.
        internal static Gm2Status DequantPtq1_0Block(
            byte[] src,
            float[] dst,
            bool allowAssumedLayout,
            ref Gm2Warnings outWarnings)
        {
            if (src == null || dst == null) return Gm2Status.ErrNullArg;
            if (!allowAssumedLayout) return Gm2Status.ErrAssumedLayoutBlocked;
            if (src.Length < (int)BytesPtq1_0 || dst.Length < (int)QkPtq1_0) {
                return Gm2Status.ErrBufferTooSmall;
            }
            return DequantTernaryBase3Impl(
                src,
                2,
                2 + TqQsBytes,
                ReadU16Le(src, 0),
                dst,
                0,
                ref outWarnings);
        }

        // =====================================================================
        // Module 3: ple_conv1d BF16 MUL_MAT Cliff Detector (#33940 / #34322)
        // =====================================================================

        internal static Gm2Status DetectBf16MulmatCliff(Gm2TensorDesc desc, out Gm2Bf16CliffReport report)
        {
            report = new Gm2Bf16CliffReport { Reason = "none" };
            if (desc == null) return Gm2Status.ErrNullArg;

            Gm2CanonShape sh;
            Gm2Status st = ValidateTensorDesc(desc, out sh);
            if (st != Gm2Status.Ok) return st;

            if (desc.GgmlType != (uint)Gm2GgmlType.BF16) {
                return Gm2Status.Ok;
            }

            if (desc.Name.EndsWith("ple_conv1d.weight", StringComparison.Ordinal)) {
                report = new Gm2Bf16CliffReport {
                    Kind = Gm2CliffKind.PleConv1d,
                    Promote = Gm2PromoteDtype.F32,
                    IsCliff = true,
                    Warnings = Gm2Warnings.Bf16PromoteF32,
                    Reason = "BF16 ple_conv1d.weight hits #33940 (10-13x B70) / #34322 (1,319x op B50) SYCL cliff; promote value-converting to F32"
                };
                return Gm2Status.Ok;
            }

            if (desc.Name.EndsWith(".conv1d.weight", StringComparison.Ordinal)) {
                report = new Gm2Bf16CliffReport {
                    Kind = Gm2CliffKind.Conv1d,
                    Promote = Gm2PromoteDtype.F32,
                    IsCliff = true,
                    Warnings = Gm2Warnings.Bf16PromoteF32,
                    Reason = "BF16 conv1d.weight hits non-F16 SYCL fast-path fallback; promote value-converting to F32"
                };
                return Gm2Status.Ok;
            }

            if (desc.Name.EndsWith("ssm_beta_alpha.weight", StringComparison.Ordinal)) {
                report = new Gm2Bf16CliffReport {
                    Kind = Gm2CliffKind.SsmBetaAlpha,
                    Promote = Gm2PromoteDtype.F32,
                    IsCliff = true,
                    Warnings = Gm2Warnings.Bf16PromoteF32,
                    Reason = "BF16 ssm_beta_alpha.weight hits #34322 tail cliff; promote value-converting to F32"
                };
                return Gm2Status.Ok;
            }

            if (desc.Name.EndsWith("ssm_a", StringComparison.Ordinal) ||
                desc.Name.EndsWith("ssm_dt.bias", StringComparison.Ordinal) ||
                desc.Name.EndsWith("_norm.weight", StringComparison.Ordinal) ||
                desc.Name.EndsWith(".norm.weight", StringComparison.Ordinal)) {
                report = new Gm2Bf16CliffReport {
                    Kind = Gm2CliffKind.RecurrenceOrNorm,
                    Promote = Gm2PromoteDtype.F32,
                    IsCliff = true,
                    Warnings = Gm2Warnings.Bf16PromoteF32,
                    Reason = "BF16 recurrence/norm tensor; promote value-converting to F32"
                };
                return Gm2Status.Ok;
            }

            if (((ulong)sh.Ne0 <= Bf16OddNe0Small && sh.NElems <= Bf16OddMaxElems) ||
                ((ulong)sh.Ne2 > 1UL && (ulong)sh.Ne0 <= Bf16OddNe0Batch)) {
                report = new Gm2Bf16CliffReport {
                    Kind = Gm2CliffKind.OddBatchedBf16,
                    Promote = Gm2PromoteDtype.F16IfInRange,
                    IsCliff = true,
                    Warnings = Gm2Warnings.Bf16PromoteF32,
                    Reason = "Odd/small batched BF16 MUL_MAT tensor hits F16-only SYCL gate; convert to F16 only if finite in-range, else F32"
                };
                return Gm2Status.Ok;
            }

            return Gm2Status.Ok;
        }

        internal static Gm2Status DetectBf16CliffWithData(
            Gm2TensorDesc desc,
            ushort[] bf16Vals,
            int valCount,
            out Gm2Bf16CliffReport report)
        {
            Gm2Status st = DetectBf16MulmatCliff(desc, out report);
            if (st != Gm2Status.Ok) return st;
            if (!report.IsCliff) return Gm2Status.Ok;

            if (bf16Vals == null) return Gm2Status.ErrNullArg;
            if (valCount < 0 || valCount > bf16Vals.Length) return Gm2Status.ErrBufferTooSmall;

            Gm2CanonShape sh;
            CanonicalizeShape(desc.NDims, desc.Ne, desc.GgmlType, out sh);
            if (sh.NElems > int.MaxValue) return Gm2Status.ErrOverflow;
            if ((ulong)valCount < sh.NElems) return Gm2Status.ErrBufferTooSmall;

            if (report.Promote == Gm2PromoteDtype.F16IfInRange) {
                bool canF16 = true;
                int n = (int)sh.NElems;
                for (int i = 0; i < n; i++) {
                    uint fbits = F32ToU32(Bf16ToF32(bf16Vals[i]));
                    ushort dummy;
                    if (((fbits >> 23) & 0xFFu) == 0xFFu ||
                        Bf16OneToF16Rne(bf16Vals[i], out dummy) != Gm2Status.Ok) {
                        canF16 = false;
                        break;
                    }
                }
                if (canF16) {
                    report.Promote = Gm2PromoteDtype.F16;
                    report.Warnings = Gm2Warnings.Bf16PromoteF16;
                    report.Reason = "Odd/small batched BF16 values verified finite normal in FP16 range; promote value-converting to F16";
                } else {
                    report.Promote = Gm2PromoteDtype.F32;
                    report.Warnings = Gm2Warnings.Bf16PromoteF32;
                    report.Reason = "Odd/small batched BF16 has overflow, subnormal, or non-finite value; fall back value-converting to F32";
                }
            }
            return Gm2Status.Ok;
        }

        // =====================================================================
        // Module 4: Architecture Alias Normalizer & Structural Fingerprints
        // =====================================================================

        internal static Gm2Status AliasLookup(string name, out Gm2AliasPair pair)
        {
            pair = default(Gm2AliasPair);
            if (ValidateIdentStr(name, MaxKeyLen) != Gm2Status.Ok) {
                return Gm2Status.ErrInvalidString;
            }

            for (int i = 0; i < AliasTable.Length; i++) {
                if (string.Equals(name, AliasTable[i].LegacyName, StringComparison.Ordinal) ||
                    string.Equals(name, AliasTable[i].CanonicalName, StringComparison.Ordinal)) {
                    pair = AliasTable[i];
                    return Gm2Status.Ok;
                }
            }
            return Gm2Status.ErrUnknownArchOrProj;
        }

        internal static Gm2Status NormalizeMinicpmo5Alias(Gm2Minicpmo5Ctx ctx, out Gm2AliasResult result)
        {
            result = new Gm2AliasResult { Reason = "none" };
            if (ctx == null) return Gm2Status.ErrNullArg;

            if (ValidateIdentStr(ctx.ProjType, MaxKeyLen) != Gm2Status.Ok) {
                return Gm2Status.ErrInvalidString;
            }

            bool isLegacy = string.Equals(ctx.ProjType, "minicpmo5", StringComparison.Ordinal);
            bool isCanon = string.Equals(ctx.ProjType, "minicpmo5_5", StringComparison.Ordinal);
            if (!isLegacy && !isCanon) {
                return Gm2Status.ErrUnknownArchOrProj;
            }

            if (!string.IsNullOrEmpty(ctx.ClipArch)) {
                if (ValidateIdentStr(ctx.ClipArch, MaxKeyLen) != Gm2Status.Ok) {
                    return Gm2Status.ErrInvalidString;
                }
                if (!string.Equals(ctx.ClipArch, "clip", StringComparison.Ordinal)) {
                    return Gm2Status.ErrAliasFingerprintFailed;
                }
            }

            if (!ctx.HasVBlk26 ||
                ctx.VisionLayerCount != Minicpmo5VisionLayers ||
                (ctx.ScaleFactor != 4u && ctx.ScaleFactor != 16u)) {
                return Gm2Status.ErrAliasFingerprintFailed;
            }

            result.Id = Gm2AliasId.Minicpmo5;
            result.Canonical = "minicpmo5_5";
            if (isLegacy) {
                result.Warnings |= Gm2Warnings.AliasNormalized;
                result.Reason = "normalized legacy clip.projector_type minicpmo5 -> minicpmo5_5";
            } else {
                result.Reason = "canonical clip.projector_type minicpmo5_5 verified";
            }

            if (ctx.HasTextPair) {
                if (ValidateIdentStr(ctx.TextArch, MaxKeyLen) != Gm2Status.Ok) {
                    return Gm2Status.ErrInvalidString;
                }
                if (string.Equals(ctx.TextArch, "qwen35moe", StringComparison.Ordinal)) {
                    if (ctx.RopeDimSectionsLen != 4u) {
                        return Gm2Status.ErrRopeSectionsInvalid;
                    }
                    if (!ctx.HasRopeSectionOrder) {
                        result.Warnings |= Gm2Warnings.RopeOrderMissingZyxt;
                        result.RopeDefaultedZyxt = true;
                        result.EffectiveRopeOrder = "zyxt";
                        result.Reason = "minicpmo5_5 paired with qwen35moe missing rope.section_order; defaulting to zyxt (warn)";
                    } else {
                        if (ValidateIdentStr(ctx.RopeSectionOrder, MaxKeyLen) != Gm2Status.Ok) {
                            return Gm2Status.ErrInvalidString;
                        }
                        if (!string.Equals(ctx.RopeSectionOrder, "zyxt", StringComparison.Ordinal)) {
                            return Gm2Status.ErrRopeOrderConflict;
                        }
                        result.EffectiveRopeOrder = "zyxt";
                    }
                }
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status NormalizeGlm5NextAlias(Gm2Glm5NextCtx ctx, out Gm2AliasResult result)
        {
            result = new Gm2AliasResult { Reason = "none" };
            if (ctx == null) return Gm2Status.ErrNullArg;

            if (ValidateIdentStr(ctx.Arch, MaxKeyLen) != Gm2Status.Ok) {
                return Gm2Status.ErrInvalidString;
            }

            bool isLegacy = string.Equals(ctx.Arch, "glm5next", StringComparison.Ordinal);
            bool isCanon = string.Equals(ctx.Arch, "glm5-next", StringComparison.Ordinal);
            if (!isLegacy && !isCanon) {
                return Gm2Status.ErrUnknownArchOrProj;
            }

            if (ctx.HasMixedPrefixes) {
                return Gm2Status.ErrPrefixCollision;
            }

            if (!ctx.HasBlockCount ||
                ctx.BlockCount == 0UL ||
                ctx.BlockCount > Glm5MaxBlocks ||
                ctx.ExpertCount == 0u ||
                ctx.ExpertUsedCount == 0u ||
                ctx.ExpertUsedCount > ctx.ExpertCount ||
                !ctx.HasKdaOrMlaMeta ||
                !ctx.HasBlk0) {
                return Gm2Status.ErrAliasFingerprintFailed;
            }

            result.Id = Gm2AliasId.Glm5Next;
            result.Canonical = "glm5-next";
            if (isLegacy) {
                result.Warnings |= Gm2Warnings.AliasNormalized | Gm2Warnings.PrefixRemapGlm5;
                result.RemapGlm5Prefix = true;
                result.Reason = "normalized legacy general.architecture glm5next -> glm5-next and remapped glm5next.* -> glm5-next.*";
            } else {
                result.Reason = "canonical general.architecture glm5-next verified";
            }
            return Gm2Status.Ok;
        }

        internal static Gm2Status NormalizeGemma4AssistantAlias(Gm2Gemma4AsstCtx ctx, out Gm2AliasResult result)
        {
            result = new Gm2AliasResult { Reason = "none" };
            if (ctx == null) return Gm2Status.ErrNullArg;

            if (ValidateIdentStr(ctx.Arch, MaxKeyLen) != Gm2Status.Ok) {
                return Gm2Status.ErrInvalidString;
            }

            bool isLegacy = string.Equals(ctx.Arch, "gemma4_assistant", StringComparison.Ordinal);
            bool isCanon = string.Equals(ctx.Arch, "gemma4-assistant", StringComparison.Ordinal);
            if (!isLegacy && !isCanon) {
                return Gm2Status.ErrUnknownArchOrProj;
            }

            if (ctx.HasNextnNs && ctx.HasMtpNs) {
                return Gm2Status.ErrNamespaceConflict;
            }
            if ((!ctx.HasNextnNs && !ctx.HasMtpNs) ||
                ctx.BlockCount == 0UL ||
                ctx.BlockCount > Gemma4AsstMaxBlocks ||
                ctx.IsAdapterOrLora ||
                ctx.EmbeddingLength == 0UL ||
                ctx.VocabSize == 0UL) {
                return Gm2Status.ErrAliasFingerprintFailed;
            }

            if (ctx.HasTargetDims) {
                if (ctx.TargetEmbeddingLength != ctx.EmbeddingLength ||
                    ctx.TargetVocabSize != ctx.VocabSize) {
                    return Gm2Status.ErrTargetDimMismatch;
                }
            }

            result.Id = Gm2AliasId.Gemma4Assistant;
            result.Canonical = "gemma4-assistant";
            if (isLegacy) {
                result.Warnings |= Gm2Warnings.AliasNormalized;
                result.Reason = "normalized legacy gemma4_assistant -> gemma4-assistant";
            } else {
                result.Reason = "canonical gemma4-assistant verified";
            }
            if (ctx.HasMtpNs) {
                result.Warnings |= Gm2Warnings.MtpNamespaceRemap;
                result.RemapMtpToNextn = true;
                result.Reason = "gemma4-assistant using mtp.* namespace; remap mtp.* -> nextn.*";
            }
            return Gm2Status.Ok;
        }

        // =====================================================================
        // Bounded GGUF v2/v3 Disk Header Preflight (zero full-file load)
        // =====================================================================

        private sealed class BoundedGgufReader
        {
            private readonly Stream stream;
            private readonly long maxBytes;
            private readonly byte[] buf = new byte[StreamBufferSize];
            private int bufPos;
            private int bufLen;
            internal long Position { get; private set; }

            internal BoundedGgufReader(Stream stream, long maxBytes)
            {
                this.stream = stream;
                this.maxBytes = maxBytes;
            }

            private void EnsureAvailable(int n)
            {
                if (n < 0 || n > maxBytes - Position) {
                    throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF header exceeds bounded read limit or overflows");
                }
                if (bufLen - bufPos >= n) return;
                if (n > buf.Length) {
                    throw new GgufPreflightException(Gm2Status.ErrBufferTooSmall, "Internal read chunk overflow");
                }

                int remain = bufLen - bufPos;
                if (remain > 0 && bufPos > 0) {
                    Buffer.BlockCopy(buf, bufPos, buf, 0, remain);
                }
                bufPos = 0;
                bufLen = remain;

                while (bufLen < n) {
                    int allowed = (int)Math.Min(buf.Length - bufLen, maxBytes - (Position + bufLen));
                    if (allowed <= 0) {
                        throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF header exceeds bounded read limit");
                    }
                    int read = stream.Read(buf, bufLen, allowed);
                    if (read == 0) {
                        throw new GgufPreflightException(Gm2Status.ErrBufferTooSmall, "Truncated GGUF header or unexpected EOF");
                    }
                    bufLen += read;
                }
            }

            internal byte[] ReadBytesExact(int n)
            {
                if (n < 0 || n > maxBytes - Position) {
                    throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF string/value length exceeds bounded read limit");
                }
                byte[] outBytes = new byte[n];
                int written = 0;
                while (written < n) {
                    int avail = bufLen - bufPos;
                    if (avail > 0) {
                        int take = Math.Min(avail, n - written);
                        Buffer.BlockCopy(buf, bufPos, outBytes, written, take);
                        bufPos += take;
                        written += take;
                        Position += take;
                    } else {
                        int chunk = Math.Min(buf.Length, n - written);
                        EnsureAvailable(chunk);
                    }
                }
                return outBytes;
            }

            internal void SkipBytes(ulong count)
            {
                if (count > (ulong)(maxBytes - Position)) {
                    throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF metadata skip exceeds bounded header limit");
                }
                long remaining = (long)count;
                while (remaining > 0) {
                    int avail = bufLen - bufPos;
                    if (avail > 0) {
                        int take = (int)Math.Min(avail, remaining);
                        bufPos += take;
                        remaining -= take;
                        Position += take;
                    } else {
                        int chunk = (int)Math.Min(buf.Length, remaining);
                        EnsureAvailable(chunk);
                    }
                }
            }

            internal uint ReadU32()
            {
                EnsureAvailable(4);
                uint v = ReadU32Le(buf, bufPos);
                bufPos += 4;
                Position += 4;
                return v;
            }

            internal ulong ReadU64()
            {
                EnsureAvailable(8);
                ulong v = ReadU64Le(buf, bufPos);
                bufPos += 8;
                Position += 8;
                return v;
            }

            internal bool ReadBool()
            {
                EnsureAvailable(1);
                byte b = buf[bufPos++];
                Position++;
                return b != 0;
            }

            internal string ReadString(int maxLen)
            {
                ulong len = ReadU64();
                if (len > (ulong)maxLen) {
                    throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF string length exceeds safety cap");
                }
                if (len > (ulong)(maxBytes - Position)) {
                    throw new GgufPreflightException(Gm2Status.ErrBufferTooSmall, "GGUF string exceeds header read bound");
                }
                if (len == 0UL) return string.Empty;
                byte[] bytes = ReadBytesExact((int)len);
                return Encoding.UTF8.GetString(bytes);
            }

            internal void SkipValue(uint valueType, int maxStringBytes)
            {
                if (valueType == 8u) {
                    ulong len = ReadU64();
                    if (len > (ulong)maxStringBytes) {
                        throw new GgufPreflightException(Gm2Status.ErrOverflow, "GGUF metadata string exceeds safety cap");
                    }
                    SkipBytes(len);
                    return;
                }
                if (valueType >= (uint)GgufScalarWidths.Length || GgufScalarWidths[valueType] == 0) {
                    throw new GgufPreflightException(Gm2Status.ErrUnknownType, "Unsupported or nested GGUF metadata value type " + valueType);
                }
                SkipBytes((ulong)GgufScalarWidths[valueType]);
            }

            internal bool TryReadUIntScalar(uint valueType, out ulong value)
            {
                value = 0UL;
                switch (valueType) {
                    case 0u: // uint8
                    case 1u: // int8
                        EnsureAvailable(1);
                        byte b = buf[bufPos++];
                        Position++;
                        if (valueType == 1u && b >= 128) {
                            return false;
                        }
                        value = b;
                        return true;
                    case 2u: // uint16
                        EnsureAvailable(2);
                        value = ReadU16Le(buf, bufPos);
                        bufPos += 2;
                        Position += 2;
                        return true;
                    case 4u: // uint32
                        value = ReadU32();
                        return true;
                    case 5u: // int32
                        int iv = unchecked((int)ReadU32());
                        if (iv < 0) return false;
                        value = (ulong)iv;
                        return true;
                    case 10u: // uint64
                        value = ReadU64();
                        return true;
                    case 11u: // int64
                        long lv = unchecked((long)ReadU64());
                        if (lv < 0) return false;
                        value = (ulong)lv;
                        return true;
                    default:
                        return false;
                }
            }
        }

        private sealed class GgufPreflightException : Exception
        {
            internal Gm2Status Status { get; private set; }
            internal GgufPreflightException(Gm2Status status, string message) : base(message)
            {
                Status = status;
            }
        }

        private sealed class ParsedTensorOffset
        {
            internal Gm2TensorDesc Desc { get; set; }
            internal ulong Offset { get; set; }
            internal ulong ExpectedNBytes { get; set; }
        }

        private static bool IsPowerOfTwo(ulong value)
        {
            return value != 0UL && (value & (value - 1UL)) == 0UL;
        }

        private static bool TryAlignUp(ulong value, ulong alignment, out ulong aligned)
        {
            aligned = 0UL;
            if (!IsPowerOfTwo(alignment)) return false;
            ulong add = alignment - 1UL;
            if (value > ulong.MaxValue - add) return false;
            aligned = (value + add) & ~add;
            return true;
        }

        private static Gm2PreflightReport FailReport(Gm2Status status, string message, Gm2PreflightReport report = null)
        {
            Gm2PreflightReport r = report ?? new Gm2PreflightReport();
            r.Verdict = Gm2PreflightVerdict.Fail;
            r.Status = status;
            r.Message = message;
            return r;
        }

        internal static Gm2PreflightReport PreflightGgufFile(string path, Gm2PreflightOptions options = null)
        {
            Gm2PreflightOptions opts = options ?? new Gm2PreflightOptions();
            Gm2PreflightReport report = new Gm2PreflightReport {
                Verdict = Gm2PreflightVerdict.Fail,
                Status = Gm2Status.ErrNullArg,
                Alignment = 32UL
            };

            if (string.IsNullOrWhiteSpace(path)) {
                return FailReport(Gm2Status.ErrNullArg, "GGUF path is null or empty", report);
            }
            if (opts.MaxHeaderBytes <= 0 || opts.MaxHeaderBytes > HardMaxHeaderBytes) {
                return FailReport(Gm2Status.ErrOverflow, "MaxHeaderBytes outside [1, 256 MiB]", report);
            }
            if (opts.MaxTensors <= 0 || opts.MaxTensors > (int)MaxBatchTensors) {
                return FailReport(Gm2Status.ErrTooManyTensors, "MaxTensors outside [1, 65536]", report);
            }
            if (opts.MaxMetadataEntries <= 0 || opts.MaxMetadataEntries > HardMaxMetadataEntries) {
                return FailReport(Gm2Status.ErrOverflow, "MaxMetadataEntries outside [1, 131072]", report);
            }
            if (opts.MaxStringBytes <= 0 || opts.MaxStringBytes > HardMaxHeaderBytes) {
                return FailReport(Gm2Status.ErrOverflow, "MaxStringBytes outside [1, 256 MiB]", report);
            }

            try {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    ulong fileLen = (ulong)fs.Length;
                    if (fileLen < 24UL) {
                        return FailReport(Gm2Status.ErrBufferTooSmall, "Truncated GGUF file (< 24 byte header)", report);
                    }

                    long boundedLimit = Math.Min(fs.Length, opts.MaxHeaderBytes);
                    var reader = new BoundedGgufReader(fs, boundedLimit);

                    uint magic = reader.ReadU32();
                    if (magic != GgufMagic) {
                        report.BytesReadFromHeader = reader.Position;
                        return FailReport(Gm2Status.ErrInvalidName, "Invalid GGUF magic header", report);
                    }

                    uint version = reader.ReadU32();
                    report.GgufVersion = version;
                    if (version != 2u && version != 3u) {
                        report.BytesReadFromHeader = reader.Position;
                        return FailReport(Gm2Status.ErrUnknownType, "Unsupported GGUF version " + version, report);
                    }

                    ulong tensorCount = reader.ReadU64();
                    ulong kvCount = reader.ReadU64();
                    report.TensorCount = tensorCount;
                    report.MetadataCount = kvCount;

                    if (tensorCount == 0UL) {
                        report.BytesReadFromHeader = reader.Position;
                        return FailReport(Gm2Status.ErrInvalidDims, "GGUF declares zero tensors", report);
                    }
                    if (tensorCount > (ulong)opts.MaxTensors) {
                        report.BytesReadFromHeader = reader.Position;
                        return FailReport(Gm2Status.ErrTooManyTensors, "GGUF tensor count exceeds safety cap: " + tensorCount, report);
                    }
                    if (kvCount > (ulong)opts.MaxMetadataEntries) {
                        report.BytesReadFromHeader = reader.Position;
                        return FailReport(Gm2Status.ErrOverflow, "GGUF metadata entry count exceeds safety cap: " + kvCount, report);
                    }

                    // Metadata capture state for M2 compatibility gates.
                    string arch = null;
                    string projectorType = null;
                    string generalType = null;
                    string quantTag = null;
                    string ropeSectionOrder = null;
                    bool hasRopeSectionOrder = false;
                    uint ropeDimSectionsLen = 0u;
                    bool hasBlockCount = false;
                    ulong blockCount = 0UL;
                    ulong visionLayerCount = 0UL;
                    ulong scaleFactor = 0UL;
                    ulong expertCount = 0UL;
                    ulong expertUsedCount = 0UL;
                    ulong embeddingLength = 0UL;
                    ulong vocabSize = 0UL;
                    ulong tokenArrayLen = 0UL;
                    bool seenGlm5LegacyPrefix = false;
                    bool seenGlm5CanonPrefix = false;
                    bool hasKdaOrMlaMeta = false;
                    bool hasHadamardFlag = false;
                    ulong alignment = 32UL;

                    for (ulong i = 0UL; i < kvCount; i++) {
                        string key = reader.ReadString(1024);
                        uint valueType = reader.ReadU32();

                        if (key.StartsWith("glm5next.", StringComparison.Ordinal)) {
                            seenGlm5LegacyPrefix = true;
                            if (key.IndexOf(".kda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf(".mla", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf("kv_lora_rank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf("q_lora_rank", StringComparison.OrdinalIgnoreCase) >= 0) {
                                hasKdaOrMlaMeta = true;
                            }
                        } else if (key.StartsWith("glm5-next.", StringComparison.Ordinal)) {
                            seenGlm5CanonPrefix = true;
                            if (key.IndexOf(".kda", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf(".mla", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf("kv_lora_rank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                key.IndexOf("q_lora_rank", StringComparison.OrdinalIgnoreCase) >= 0) {
                                hasKdaOrMlaMeta = true;
                            }
                        }

                        if (valueType == 8u) {
                            if (string.Equals(key, "general.architecture", StringComparison.Ordinal)) {
                                arch = reader.ReadString(MaxKeyLen);
                            } else if (string.Equals(key, "clip.projector_type", StringComparison.Ordinal)) {
                                projectorType = reader.ReadString(MaxKeyLen);
                            } else if (string.Equals(key, "general.type", StringComparison.Ordinal)) {
                                generalType = reader.ReadString(MaxKeyLen);
                            } else if (string.Equals(key, "general.quantization", StringComparison.Ordinal) ||
                                       string.Equals(key, "general.quant_method", StringComparison.Ordinal) ||
                                       string.Equals(key, "general.quant_tag", StringComparison.Ordinal) ||
                                       string.Equals(key, "general.file_type_name", StringComparison.Ordinal)) {
                                string q = reader.ReadString(256);
                                quantTag = string.IsNullOrEmpty(quantTag) ? q : (quantTag + " " + q);
                            } else if (key.EndsWith(".rope.section_order", StringComparison.Ordinal)) {
                                ropeSectionOrder = reader.ReadString(MaxKeyLen);
                                hasRopeSectionOrder = true;
                            } else {
                                reader.SkipValue(valueType, opts.MaxStringBytes);
                            }
                        } else if (valueType == 7u) {
                            bool bv = reader.ReadBool();
                            if (bv && key.IndexOf("hadamard", StringComparison.OrdinalIgnoreCase) >= 0) {
                                hasHadamardFlag = true;
                            }
                        } else if (valueType == 9u) {
                            uint elemType = reader.ReadU32();
                            ulong arrCount = reader.ReadU64();
                            if (elemType == 9u) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrUnknownType, "Nested GGUF arrays are not allowed", report);
                            }
                            if (arrCount > (ulong)MaxArrayElements) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrOverflow, "GGUF array length exceeds safety cap: " + arrCount, report);
                            }
                            if (key.EndsWith(".rope.dimension_sections", StringComparison.Ordinal)) {
                                if (arrCount <= uint.MaxValue) ropeDimSectionsLen = (uint)arrCount;
                            } else if (string.Equals(key, "tokenizer.ggml.tokens", StringComparison.Ordinal)) {
                                tokenArrayLen = arrCount;
                            }
                            if (elemType == 8u) {
                                for (ulong e = 0UL; e < arrCount; e++) {
                                    reader.SkipValue(8u, opts.MaxStringBytes);
                                }
                            } else {
                                if (elemType >= (uint)GgufScalarWidths.Length || GgufScalarWidths[elemType] == 0) {
                                    report.BytesReadFromHeader = reader.Position;
                                    return FailReport(Gm2Status.ErrUnknownType, "Unsupported GGUF array element type " + elemType, report);
                                }
                                ulong w = (ulong)GgufScalarWidths[elemType];
                                if (arrCount > ulong.MaxValue / w) {
                                    report.BytesReadFromHeader = reader.Position;
                                    return FailReport(Gm2Status.ErrOverflow, "GGUF array byte size overflow", report);
                                }
                                reader.SkipBytes(arrCount * w);
                            }
                        } else if (string.Equals(key, "general.alignment", StringComparison.Ordinal)) {
                            ulong al;
                            if (!reader.TryReadUIntScalar(valueType, out al) || !IsPowerOfTwo(al)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrDimAlign, "Invalid non-power-of-two general.alignment", report);
                            }
                            alignment = al;
                        } else if (string.Equals(key, "clip.vision.block_count", StringComparison.Ordinal)) {
                            ulong v;
                            if (!reader.TryReadUIntScalar(valueType, out v)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid clip.vision.block_count scalar", report);
                            }
                            visionLayerCount = v;
                        } else if (string.Equals(key, "clip.vision.scale_factor", StringComparison.Ordinal) ||
                                   string.Equals(key, "clip.projector.scale_factor", StringComparison.Ordinal)) {
                            ulong v;
                            if (!reader.TryReadUIntScalar(valueType, out v)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid scale_factor scalar", report);
                            }
                            scaleFactor = v;
                        } else if (key.EndsWith(".block_count", StringComparison.Ordinal)) {
                            ulong v;
                            if (!reader.TryReadUIntScalar(valueType, out v)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid block_count scalar", report);
                            }
                            if (arch == null || key.StartsWith(arch + ".", StringComparison.Ordinal)) {
                                hasBlockCount = true;
                                blockCount = v;
                            }
                        } else if (key.EndsWith(".expert_count", StringComparison.Ordinal)) {
                            ulong v;
                            if (reader.TryReadUIntScalar(valueType, out v)) {
                                expertCount = v;
                            } else {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid expert_count scalar", report);
                            }
                        } else if (key.EndsWith(".expert_used_count", StringComparison.Ordinal)) {
                            ulong v;
                            if (reader.TryReadUIntScalar(valueType, out v)) {
                                expertUsedCount = v;
                            } else {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid expert_used_count scalar", report);
                            }
                        } else if (key.EndsWith(".embedding_length", StringComparison.Ordinal)) {
                            ulong v;
                            if (!reader.TryReadUIntScalar(valueType, out v)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid embedding_length scalar", report);
                            }
                            if (!key.StartsWith("clip.", StringComparison.Ordinal)) embeddingLength = v;
                        } else if (key.EndsWith(".vocab_size", StringComparison.Ordinal)) {
                            ulong v;
                            if (!reader.TryReadUIntScalar(valueType, out v)) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrAliasFingerprintFailed, "Invalid vocab_size scalar", report);
                            }
                            if (!key.StartsWith("clip.", StringComparison.Ordinal)) vocabSize = v;
                        } else if (key.IndexOf("hadamard", StringComparison.OrdinalIgnoreCase) >= 0) {
                            ulong v;
                            if (reader.TryReadUIntScalar(valueType, out v)) {
                                if (v != 0UL) hasHadamardFlag = true;
                            } else {
                                reader.SkipValue(valueType, opts.MaxStringBytes);
                            }
                        } else {
                            reader.SkipValue(valueType, opts.MaxStringBytes);
                        }
                    }

                    report.Architecture = arch;
                    report.ProjectorType = projectorType;
                    report.Alignment = alignment;
                    report.HasHadamardFlag = hasHadamardFlag;
                    if (vocabSize == 0UL) vocabSize = tokenArrayLen;

                    // Parse tensor directory entries.
                    var parsed = new List<ParsedTensorOffset>((int)tensorCount);
                    var descs = new List<Gm2TensorDesc>((int)tensorCount);
                    var assumedSet = new HashSet<uint>();
                    bool hasVBlk26 = false;
                    bool hasBlk0 = false;
                    bool hasNextnNs = false;
                    bool hasMtpNs = false;

                    for (ulong i = 0UL; i < tensorCount; i++) {
                        string name = reader.ReadString(MaxTensorName);
                        uint nDims = reader.ReadU32();
                        if (nDims == 0u || nDims > MaxDims) {
                            report.BytesReadFromHeader = reader.Position;
                            return FailReport(Gm2Status.ErrInvalidDims, "Invalid tensor rank " + nDims + " on " + name, report);
                        }

                        long[] ne = { 1, 1, 1, 1 };
                        for (uint d = 0u; d < nDims; d++) {
                            ulong dim = reader.ReadU64();
                            if (dim == 0UL) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrZeroOrNegDim, "Zero dimension on tensor " + name, report);
                            }
                            if (dim > (ulong)long.MaxValue) {
                                report.BytesReadFromHeader = reader.Position;
                                return FailReport(Gm2Status.ErrOverflow, "Dimension exceeds Int64.MaxValue on tensor " + name, report);
                            }
                            ne[d] = (long)dim;
                        }

                        uint ggmlType = reader.ReadU32();
                        ulong offset = reader.ReadU64();

                        var desc = new Gm2TensorDesc {
                            Name = name,
                            NDims = nDims,
                            Ne = ne,
                            GgmlType = ggmlType
                        };

                        Gm2CanonShape shape;
                        Gm2Status vs = ValidateTensorDesc(desc, out shape);
                        if (vs != Gm2Status.Ok) {
                            report.BytesReadFromHeader = reader.Position;
                            return FailReport(vs, "Tensor validation failed for '" + name + "': " + StatusStr(vs), report);
                        }

                        Gm2TypeTraits tr = LookupTypeTraits(ggmlType);
                        if (tr != null && tr.IsAssumedLayout) {
                            report.HasAssumedLayoutTensor = true;
                            if (assumedSet.Add(ggmlType)) {
                                report.AssumedLayoutTypes.Add(ggmlType);
                            }
                        }

                        if (name.StartsWith("v.blk.26.", StringComparison.Ordinal)) hasVBlk26 = true;
                        if (name.StartsWith("blk.0.", StringComparison.Ordinal)) hasBlk0 = true;
                        if (name.StartsWith("nextn.", StringComparison.Ordinal)) hasNextnNs = true;
                        if (name.StartsWith("mtp.", StringComparison.Ordinal)) hasMtpNs = true;

                        parsed.Add(new ParsedTensorOffset {
                            Desc = desc,
                            Offset = offset,
                            ExpectedNBytes = shape.ExpectedNBytes
                        });
                        descs.Add(desc);
                    }

                    report.BytesReadFromHeader = reader.Position;

                    ulong dataStart;
                    if (!TryAlignUp((ulong)reader.Position, alignment, out dataStart)) {
                        return FailReport(Gm2Status.ErrOverflow, "GGUF data section alignment overflow", report);
                    }
                    report.DataStartOffset = dataStart;

                    // Validate tensor payload offsets & bounds against file length and neighboring offsets.
                    parsed.Sort((a, b) => a.Offset.CompareTo(b.Offset));
                    for (int i = 0; i < parsed.Count; i++) {
                        ParsedTensorOffset cur = parsed[i];
                        if (cur.Offset > ulong.MaxValue - dataStart) {
                            return FailReport(Gm2Status.ErrOverflow, "Tensor offset overflow on " + cur.Desc.Name, report);
                        }
                        ulong absStart = dataStart + cur.Offset;
                        if (absStart > fileLen || cur.ExpectedNBytes > fileLen - absStart) {
                            return FailReport(Gm2Status.ErrBlockSizeMismatch, "Truncated or out-of-bounds tensor payload for " + cur.Desc.Name, report);
                        }

                        if (i + 1 < parsed.Count) {
                            ulong span = parsed[i + 1].Offset - cur.Offset;
                            if (span < cur.ExpectedNBytes) {
                                Gm2Status shortStatus = cur.Desc.GgmlType == (uint)Gm2GgmlType.NVFP4
                                    ? Gm2Status.ErrType40ForkCollision
                                    : Gm2Status.ErrBlockSizeMismatch;
                                return FailReport(shortStatus, "Overlapping or undersized tensor span for " + cur.Desc.Name, report);
                            }
                            ulong alignedExpected;
                            if (TryAlignUp(cur.ExpectedNBytes, alignment, out alignedExpected) &&
                                cur.Desc.GgmlType == (uint)Gm2GgmlType.NVFP4) {
                                cur.Desc.HasActualNBytes = true;
                                cur.Desc.ActualNBytes = span == alignedExpected ? cur.ExpectedNBytes : span;
                            }
                        } else if (cur.Desc.GgmlType == (uint)Gm2GgmlType.NVFP4) {
                            cur.Desc.HasActualNBytes = true;
                            cur.Desc.ActualNBytes = cur.ExpectedNBytes;
                        }

                        if (cur.Desc.GgmlType == (uint)Gm2GgmlType.NVFP4) {
                            Gm2Status t40 = CheckType40Collision(cur.Desc, quantTag);
                            if (t40 != Gm2Status.Ok) {
                                return FailReport(t40, "Type-40 NVFP4 fork collision detected on " + cur.Desc.Name, report);
                            }
                        }
                    }

                    // Batch validation: duplicate detection, n_dims=4 collapse, GU mismatch audit.
                    Gm2GuPairResult[] guBuf = new Gm2GuPairResult[Math.Min(parsed.Count, 256)];
                    Gm2BatchReport batchRep;
                    Gm2Status batchStatus = AuditTensorBatch(descs, out batchRep, guBuf);
                    report.BatchReport = batchRep;
                    report.Warnings |= batchRep.Warnings;
                    int guToCopy = Math.Min(batchRep.GuPairsChecked, guBuf.Length);
                    for (int g = 0; g < guToCopy; g++) {
                        report.GuPairs.Add(guBuf[g]);
                    }
                    if (batchStatus != Gm2Status.Ok) {
                        return FailReport(batchStatus, "Batch audit failed: " + StatusStr(batchStatus), report);
                    }

                    // Q2_0 Hadamard check.
                    if (assumedSet.Contains((uint)Gm2GgmlType.Q2_0)) {
                        Gm2Status hadStatus = CheckQ2_0HadamardFlag(hasHadamardFlag, opts.HadamardEnabled);
                        if (hadStatus != Gm2Status.Ok) {
                            return FailReport(hadStatus, "Hadamard-flagged Q2_0 rejected without Hadamard support enabled", report);
                        }
                    }

                    // BF16 MUL_MAT cliff detection.
                    for (int i = 0; i < descs.Count; i++) {
                        if (descs[i].GgmlType != (uint)Gm2GgmlType.BF16) continue;
                        Gm2Bf16CliffReport cliff;
                        Gm2Status cs = DetectBf16MulmatCliff(descs[i], out cliff);
                        if (cs != Gm2Status.Ok) {
                            return FailReport(cs, "BF16 cliff check failed on " + descs[i].Name, report);
                        }
                        if (cliff.IsCliff) {
                            report.Bf16Cliffs.Add(cliff);
                            report.Warnings |= cliff.Warnings;
                        }
                    }

                    // Alias & structural fingerprint checks when applicable.
                    if (string.Equals(projectorType, "minicpmo5", StringComparison.Ordinal) ||
                        string.Equals(projectorType, "minicpmo5_5", StringComparison.Ordinal)) {
                        bool isStandaloneClip = string.Equals(arch, "clip", StringComparison.Ordinal);
                        Gm2AliasResult projRes;
                        Gm2Status ps = NormalizeMinicpmo5Alias(new Gm2Minicpmo5Ctx {
                            ProjType = projectorType,
                            ClipArch = isStandaloneClip ? arch : null,
                            HasVBlk26 = hasVBlk26,
                            VisionLayerCount = (uint)Math.Min(visionLayerCount, uint.MaxValue),
                            ScaleFactor = (uint)Math.Min(scaleFactor, uint.MaxValue),
                            HasTextPair = !string.IsNullOrEmpty(arch) && !isStandaloneClip,
                            TextArch = arch,
                            HasRopeSectionOrder = hasRopeSectionOrder,
                            RopeSectionOrder = ropeSectionOrder,
                            RopeDimSectionsLen = ropeDimSectionsLen
                        }, out projRes);
                        if (ps != Gm2Status.Ok) {
                            return FailReport(ps, "MiniCPM-o 5.5 projector alias check failed: " + StatusStr(ps), report);
                        }
                        report.HasProjectorAliasResult = true;
                        report.ProjectorAliasResult = projRes;
                        report.Warnings |= projRes.Warnings;
                    }

                    if (string.Equals(arch, "glm5next", StringComparison.Ordinal) ||
                        string.Equals(arch, "glm5-next", StringComparison.Ordinal)) {
                        Gm2AliasResult glmRes;
                        Gm2Status gs = NormalizeGlm5NextAlias(new Gm2Glm5NextCtx {
                            Arch = arch,
                            HasBlockCount = hasBlockCount,
                            BlockCount = blockCount,
                            HasMixedPrefixes = seenGlm5LegacyPrefix && seenGlm5CanonPrefix,
                            ExpertCount = (uint)Math.Min(expertCount, uint.MaxValue),
                            ExpertUsedCount = (uint)Math.Min(expertUsedCount, uint.MaxValue),
                            HasKdaOrMlaMeta = hasKdaOrMlaMeta,
                            HasBlk0 = hasBlk0
                        }, out glmRes);
                        if (gs != Gm2Status.Ok) {
                            return FailReport(gs, "GLM5-Next alias check failed: " + StatusStr(gs), report);
                        }
                        report.HasAliasResult = true;
                        report.AliasResult = glmRes;
                        report.Warnings |= glmRes.Warnings;
                    } else if (string.Equals(arch, "gemma4_assistant", StringComparison.Ordinal) ||
                               string.Equals(arch, "gemma4-assistant", StringComparison.Ordinal)) {
                        bool isAdapter = !string.IsNullOrEmpty(generalType) &&
                            (string.Equals(generalType, "adapter", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(generalType, "lora", StringComparison.OrdinalIgnoreCase));
                        Gm2AliasResult g4Res;
                        Gm2Status g4s = NormalizeGemma4AssistantAlias(new Gm2Gemma4AsstCtx {
                            Arch = arch,
                            HasNextnNs = hasNextnNs,
                            HasMtpNs = hasMtpNs,
                            BlockCount = blockCount,
                            IsAdapterOrLora = isAdapter,
                            EmbeddingLength = embeddingLength,
                            VocabSize = vocabSize,
                            HasTargetDims = opts.HasTargetDims,
                            TargetEmbeddingLength = opts.TargetEmbeddingLength,
                            TargetVocabSize = opts.TargetVocabSize
                        }, out g4Res);
                        if (g4s != Gm2Status.Ok) {
                            return FailReport(g4s, "Gemma4-Assistant alias check failed: " + StatusStr(g4s), report);
                        }
                        report.HasAliasResult = true;
                        report.AliasResult = g4Res;
                        report.Warnings |= g4Res.Warnings;
                    }

                    // Gate unverified [MODEL_ASSUMPTION] layouts fail-closed unless explicitly opted in.
                    if (report.HasAssumedLayoutTensor) {
                        if (!opts.AllowAssumedLayout) {
                            report.Verdict = Gm2PreflightVerdict.RefuseAssumedLayout;
                            report.Status = Gm2Status.ErrAssumedLayoutBlocked;
                            report.Message = "Refused unverified [MODEL_ASSUMPTION] quantization layout(s); pass AllowAssumedLayout=true to opt in";
                            return report;
                        }
                        report.Warnings |= Gm2Warnings.AssumedLayoutUsed;
                    }

                    if (report.Warnings != Gm2Warnings.None) {
                        report.Verdict = Gm2PreflightVerdict.PassWithWarnings;
                        report.Status = Gm2Status.Ok;
                        report.Message = "GGUF passed M2 compatibility preflight with warnings: " + report.Warnings;
                    } else {
                        report.Verdict = Gm2PreflightVerdict.Pass;
                        report.Status = Gm2Status.Ok;
                        report.Message = "GGUF passed M2 compatibility preflight cleanly";
                    }
                    return report;
                }
            } catch (GgufPreflightException ex) {
                return FailReport(ex.Status, ex.Message, report);
            } catch (IOException ex) {
                return FailReport(Gm2Status.ErrBufferTooSmall, "IO error reading GGUF: " + ex.Message, report);
            } catch (UnauthorizedAccessException ex) {
                return FailReport(Gm2Status.ErrInvalidName, "Access denied reading GGUF: " + ex.Message, report);
            }
        }
    }
}
