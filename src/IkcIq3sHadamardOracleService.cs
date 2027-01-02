// Pure C# 7.3 / .NET Framework 4.8 port of Wave 14 IKC IQ3_S >= 1,280-token
// chunk-boundary parity oracle & prism.hadamard normalized Sylvester-Walsh-Hadamard
// (FWHT) reference (ikc_iq3s_hadamard_ref.h, ikc_iq3s_tables.h, ikc_iq3s_hadamard_ref.c).
//
// Upstream provenance:
//   - IQ3_S block layouts & LUTs from ggml-org/llama.cpp commit e65d5a0ced664e0de2b3a7d4588974c49a2dd17b
//     (ikc_kmask_iq2xs FNV-1a-64 = 0x0af7003a53c25e16, ikc_iq3s_grid FNV-1a-64 = 0xfa37020c25b44829).
//   - prism.hadamard rules from llama.cpp PR #36538 (enables gemma4 & inkling2_loop).
//
// Silicon status: N/A (CPU-only pure managed C# 7.3 reference oracle).
// Strict rules: managed C# 7.3 only, explicit NaN/Inf checks, pure ASCII.

using System;

namespace ArcaneDesktop
{
    internal enum IkcGgmlType
    {
        Q8K = 15,
        Iq2Xs = 17,
        Iq3Xxs = 18,
        Iq3S = 21,
        Iq2S = 22
    }

    internal enum IkcIhStatus
    {
        Ok = 0,
        ErrInvalidArg = -1,
        ErrBadLength = -2,
        ErrUnsupportedType = -3,
        ErrNonFinite = -4,
        ErrNotPow2 = -5,
        ErrInvalidSign = -6,
        ErrOverflow = -7,
        ErrCoarseRounding = -8,
        ErrChunkDrift = -9,
        ErrBadMeta = -10,
        ErrUnsupportedArch = -11,
        ErrBlockDivisibility = -12
    }

    internal enum IkcIhFaultMode
    {
        None = 0,
        CoarseScaleGe1280 = 1,
        CoarseWeightGe1280 = 2,
        CoarseScaleGe2048 = 3,
        DropQhBitGe1280 = 4
    }

    internal enum IkcIhArch
    {
        Other = 0,
        Gemma4 = 1,
        Inkling2Loop = 2,
        Lfm3 = 3,
        Llama = 4,
        Qwen3 = 5,
        Qwen3Moe = 6,
        Qwen35 = 7,
        Qwen35Moe = 8,
        Qwen3Next = 9,
        Qwen4Exp = 10
    }

    internal enum IkcIhHdmdMode
    {
        FwdSignThenH = 0,
        InvHThenSign = 1,
        ExplicitPostModelAssumption = 2
    }

    internal enum IkcIhSignMode
    {
        Identity = 0,
        Explicit = 1
    }

    internal sealed class IkcBlockQ8K
    {
        internal const int SerializedBytes = 292;
        internal const int QsLen = 256;
        internal const int BsumsLen = 16;

        internal float D { get; set; }
        internal sbyte[] Qs { get; } = new sbyte[QsLen];
        internal short[] Bsums { get; } = new short[BsumsLen];
    }

    internal sealed class IkcBlockIq3S
    {
        internal const int SerializedBytes = 110;
        internal const int QsLen = 64;
        internal const int QhLen = 8;
        internal const int SignsLen = 32;
        internal const int ScalesLen = 4;

        internal ushort D { get; set; }
        internal byte[] Qs { get; } = new byte[QsLen];
        internal byte[] Qh { get; } = new byte[QhLen];
        internal byte[] Signs { get; } = new byte[SignsLen];
        internal byte[] Scales { get; } = new byte[ScalesLen];

        internal byte[] ToBytes()
        {
            var buf = new byte[SerializedBytes];
            buf[0] = (byte)(D & 0xFFu);
            buf[1] = (byte)((D >> 8) & 0xFFu);
            Buffer.BlockCopy(Qs, 0, buf, 2, QsLen);
            Buffer.BlockCopy(Qh, 0, buf, 66, QhLen);
            Buffer.BlockCopy(Signs, 0, buf, 74, SignsLen);
            Buffer.BlockCopy(Scales, 0, buf, 106, ScalesLen);
            return buf;
        }

        internal static IkcBlockIq3S FromBytes(byte[] src, int offset)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (offset < 0 || src.Length - offset < SerializedBytes)
                throw new ArgumentException("IQ3_S block requires 110 bytes.", nameof(src));
            var blk = new IkcBlockIq3S();
            blk.D = (ushort)(src[offset] | (src[offset + 1] << 8));
            Buffer.BlockCopy(src, offset + 2, blk.Qs, 0, QsLen);
            Buffer.BlockCopy(src, offset + 66, blk.Qh, 0, QhLen);
            Buffer.BlockCopy(src, offset + 74, blk.Signs, 0, SignsLen);
            Buffer.BlockCopy(src, offset + 106, blk.Scales, 0, ScalesLen);
            return blk;
        }
    }

    internal sealed class IkcIhParityPolicy
    {
        internal double AbsTol { get; set; }
        internal double RelTol { get; set; }
        internal double LongVsShortSpikeRatio { get; set; }
        internal double LongMinAbsForSpike { get; set; }
    }

    internal sealed class IkcIhParityStats
    {
        internal double MaxAbsErr { get; set; }
        internal double MaxRelErr { get; set; }
        internal double RmsErr { get; set; }
        internal double ShortChunkMaxAbs { get; set; }
        internal double LongChunkMaxAbs { get; set; }
        internal int WorstToken { get; set; }
        internal int WorstOut { get; set; }
        internal bool SawNonFinite { get; set; }
    }

    internal sealed class IkcIhPrismMeta
    {
        internal uint Version { get; set; }
        internal bool TiedOutput { get; set; }
        internal bool HasOutputWeight { get; set; }
        internal uint BlockSize { get; set; }
        internal bool TransformIsNswh { get; set; }
        internal bool AxisIsInputLast { get; set; }
        internal IkcIhSignMode SignMode { get; set; }
        internal int[] SignWidths { get; set; }
        internal int[] SignValues { get; set; }
        internal int WeightNameCount { get; set; }
        internal IkcIhArch Arch { get; set; }
        internal bool SplitModeIsTensor { get; set; }
    }

    internal sealed class IkcIq3sHadamardOracleService
    {
        internal const int QkK = 256;
        internal const int Iq3sNScale = QkK / 64;
        internal const uint MaxBlockSize = 16384u;

        internal const double UnitRoundoffF64 = 1.11022302462515654042e-16;
        internal const double UnitRoundoffF32 = 5.96046447753906250000e-08;
        internal const ulong InvSqrt2F64Bits = 0x3FE6A09E667F3BCDUL;
        internal const uint InvSqrt2F32Bits = 0x3F3504F3u;

        internal const ulong KmaskFnv1a64Expected = 0x0af7003a53c25e16UL;
        internal const ulong Iq3sGridFnv1a64Expected = 0xfa37020c25b44829UL;

        // Exact upstream kmask_iq2xs[8] (ggml-common.h @ e65d5a0c)
        internal static readonly byte[] KmaskIq2xs = {
            1, 2, 4, 8, 16, 32, 64, 128
        };

        // Exact upstream iq3s_grid[512] (ggml-common.h @ e65d5a0c)
        internal static readonly uint[] Iq3sGrid = {
            0x01010101u, 0x01010103u, 0x01010105u, 0x0101010bu, 0x0101010fu, 0x01010301u, 0x01010303u, 0x01010305u,
            0x01010309u, 0x0101030du, 0x01010501u, 0x01010503u, 0x0101050bu, 0x01010707u, 0x01010901u, 0x01010905u,
            0x0101090bu, 0x0101090fu, 0x01010b03u, 0x01010b07u, 0x01010d01u, 0x01010d05u, 0x01010f03u, 0x01010f09u,
            0x01010f0fu, 0x01030101u, 0x01030103u, 0x01030105u, 0x01030109u, 0x01030301u, 0x01030303u, 0x0103030bu,
            0x01030501u, 0x01030507u, 0x0103050fu, 0x01030703u, 0x0103070bu, 0x01030909u, 0x01030d03u, 0x01030d0bu,
            0x01030f05u, 0x01050101u, 0x01050103u, 0x0105010bu, 0x0105010fu, 0x01050301u, 0x01050307u, 0x0105030du,
            0x01050503u, 0x0105050bu, 0x01050701u, 0x01050709u, 0x01050905u, 0x0105090bu, 0x0105090fu, 0x01050b03u,
            0x01050b07u, 0x01050f01u, 0x01050f07u, 0x01070107u, 0x01070303u, 0x0107030bu, 0x01070501u, 0x01070505u,
            0x01070703u, 0x01070707u, 0x0107070du, 0x01070909u, 0x01070b01u, 0x01070b05u, 0x01070d0fu, 0x01070f03u,
            0x01070f0bu, 0x01090101u, 0x01090307u, 0x0109030fu, 0x01090503u, 0x01090509u, 0x01090705u, 0x01090901u,
            0x01090907u, 0x01090b03u, 0x01090f01u, 0x010b0105u, 0x010b0109u, 0x010b0501u, 0x010b0505u, 0x010b050du,
            0x010b0707u, 0x010b0903u, 0x010b090bu, 0x010b090fu, 0x010b0d0du, 0x010b0f07u, 0x010d010du, 0x010d0303u,
            0x010d0307u, 0x010d0703u, 0x010d0b05u, 0x010d0f03u, 0x010f0101u, 0x010f0105u, 0x010f0109u, 0x010f0501u,
            0x010f0505u, 0x010f050du, 0x010f0707u, 0x010f0b01u, 0x010f0b09u, 0x03010101u, 0x03010103u, 0x03010105u,
            0x03010109u, 0x03010301u, 0x03010303u, 0x03010307u, 0x0301030bu, 0x0301030fu, 0x03010501u, 0x03010505u,
            0x03010703u, 0x03010709u, 0x0301070du, 0x03010b09u, 0x03010b0du, 0x03010d03u, 0x03010f05u, 0x03030101u,
            0x03030103u, 0x03030107u, 0x0303010du, 0x03030301u, 0x03030309u, 0x03030503u, 0x03030701u, 0x03030707u,
            0x03030903u, 0x03030b01u, 0x03030b05u, 0x03030f01u, 0x03030f0du, 0x03050101u, 0x03050305u, 0x0305030bu,
            0x0305030fu, 0x03050501u, 0x03050509u, 0x03050705u, 0x03050901u, 0x03050907u, 0x03050b0bu, 0x03050d01u,
            0x03050f05u, 0x03070103u, 0x03070109u, 0x0307010fu, 0x03070301u, 0x03070307u, 0x03070503u, 0x0307050fu,
            0x03070701u, 0x03070709u, 0x03070903u, 0x03070d05u, 0x03070f01u, 0x03090107u, 0x0309010bu, 0x03090305u,
            0x03090309u, 0x03090703u, 0x03090707u, 0x03090905u, 0x0309090du, 0x03090b01u, 0x03090b09u, 0x030b0103u,
            0x030b0301u, 0x030b0307u, 0x030b0503u, 0x030b0701u, 0x030b0705u, 0x030b0b03u, 0x030d0501u, 0x030d0509u,
            0x030d050fu, 0x030d0909u, 0x030d090du, 0x030f0103u, 0x030f0107u, 0x030f0301u, 0x030f0305u, 0x030f0503u,
            0x030f070bu, 0x030f0903u, 0x030f0d05u, 0x030f0f01u, 0x05010101u, 0x05010103u, 0x05010107u, 0x0501010bu,
            0x0501010fu, 0x05010301u, 0x05010305u, 0x05010309u, 0x0501030du, 0x05010503u, 0x05010507u, 0x0501050fu,
            0x05010701u, 0x05010705u, 0x05010903u, 0x05010907u, 0x0501090bu, 0x05010b01u, 0x05010b05u, 0x05010d0fu,
            0x05010f01u, 0x05010f07u, 0x05010f0bu, 0x05030101u, 0x05030105u, 0x05030301u, 0x05030307u, 0x0503030fu,
            0x05030505u, 0x0503050bu, 0x05030703u, 0x05030709u, 0x05030905u, 0x05030b03u, 0x05050103u, 0x05050109u,
            0x0505010fu, 0x05050503u, 0x05050507u, 0x05050701u, 0x0505070fu, 0x05050903u, 0x05050b07u, 0x05050b0fu,
            0x05050f03u, 0x05050f09u, 0x05070101u, 0x05070105u, 0x0507010bu, 0x05070303u, 0x05070505u, 0x05070509u,
            0x05070703u, 0x05070707u, 0x05070905u, 0x05070b01u, 0x05070d0du, 0x05090103u, 0x0509010fu, 0x05090501u,
            0x05090507u, 0x05090705u, 0x0509070bu, 0x05090903u, 0x05090f05u, 0x05090f0bu, 0x050b0109u, 0x050b0303u,
            0x050b0505u, 0x050b070fu, 0x050b0901u, 0x050b0b07u, 0x050b0f01u, 0x050d0101u, 0x050d0105u, 0x050d010fu,
            0x050d0503u, 0x050d0b0bu, 0x050d0d03u, 0x050f010bu, 0x050f0303u, 0x050f050du, 0x050f0701u, 0x050f0907u,
            0x050f0b01u, 0x07010105u, 0x07010303u, 0x07010307u, 0x0701030bu, 0x0701030fu, 0x07010505u, 0x07010703u,
            0x07010707u, 0x0701070bu, 0x07010905u, 0x07010909u, 0x0701090fu, 0x07010b03u, 0x07010d07u, 0x07010f03u,
            0x07030103u, 0x07030107u, 0x0703010bu, 0x07030309u, 0x07030503u, 0x07030507u, 0x07030901u, 0x07030d01u,
            0x07030f05u, 0x07030f0du, 0x07050101u, 0x07050305u, 0x07050501u, 0x07050705u, 0x07050709u, 0x07050b01u,
            0x07070103u, 0x07070301u, 0x07070309u, 0x07070503u, 0x07070507u, 0x0707050fu, 0x07070701u, 0x07070903u,
            0x07070907u, 0x0707090fu, 0x07070b0bu, 0x07070f07u, 0x07090107u, 0x07090303u, 0x0709030du, 0x07090505u,
            0x07090703u, 0x07090b05u, 0x07090d01u, 0x07090d09u, 0x070b0103u, 0x070b0301u, 0x070b0305u, 0x070b050bu,
            0x070b0705u, 0x070b0909u, 0x070b0b0du, 0x070b0f07u, 0x070d030du, 0x070d0903u, 0x070f0103u, 0x070f0107u,
            0x070f0501u, 0x070f0505u, 0x070f070bu, 0x09010101u, 0x09010109u, 0x09010305u, 0x09010501u, 0x09010509u,
            0x0901050fu, 0x09010705u, 0x09010903u, 0x09010b01u, 0x09010f01u, 0x09030105u, 0x0903010fu, 0x09030303u,
            0x09030307u, 0x09030505u, 0x09030701u, 0x0903070bu, 0x09030907u, 0x09030b03u, 0x09030b0bu, 0x09050103u,
            0x09050107u, 0x09050301u, 0x0905030bu, 0x09050503u, 0x09050707u, 0x09050901u, 0x09050b0fu, 0x09050d05u,
            0x09050f01u, 0x09070109u, 0x09070303u, 0x09070307u, 0x09070501u, 0x09070505u, 0x09070703u, 0x0907070bu,
            0x09090101u, 0x09090105u, 0x09090509u, 0x0909070fu, 0x09090901u, 0x09090f03u, 0x090b010bu, 0x090b010fu,
            0x090b0503u, 0x090b0d05u, 0x090d0307u, 0x090d0709u, 0x090d0d01u, 0x090f0301u, 0x090f030bu, 0x090f0701u,
            0x090f0907u, 0x090f0b03u, 0x0b010105u, 0x0b010301u, 0x0b010309u, 0x0b010505u, 0x0b010901u, 0x0b010909u,
            0x0b01090fu, 0x0b010b05u, 0x0b010d0du, 0x0b010f09u, 0x0b030103u, 0x0b030107u, 0x0b03010bu, 0x0b030305u,
            0x0b030503u, 0x0b030705u, 0x0b030f05u, 0x0b050101u, 0x0b050303u, 0x0b050507u, 0x0b050701u, 0x0b05070du,
            0x0b050b07u, 0x0b070105u, 0x0b07010fu, 0x0b070301u, 0x0b07050fu, 0x0b070909u, 0x0b070b03u, 0x0b070d0bu,
            0x0b070f07u, 0x0b090103u, 0x0b090109u, 0x0b090501u, 0x0b090705u, 0x0b09090du, 0x0b0b0305u, 0x0b0b050du,
            0x0b0b0b03u, 0x0b0b0b07u, 0x0b0d0905u, 0x0b0f0105u, 0x0b0f0109u, 0x0b0f0505u, 0x0d010303u, 0x0d010307u,
            0x0d01030bu, 0x0d010703u, 0x0d010707u, 0x0d010d01u, 0x0d030101u, 0x0d030501u, 0x0d03050fu, 0x0d030d09u,
            0x0d050305u, 0x0d050709u, 0x0d050905u, 0x0d050b0bu, 0x0d050d05u, 0x0d050f01u, 0x0d070101u, 0x0d070309u,
            0x0d070503u, 0x0d070901u, 0x0d09050bu, 0x0d090907u, 0x0d090d05u, 0x0d0b0101u, 0x0d0b0107u, 0x0d0b0709u,
            0x0d0b0d01u, 0x0d0d010bu, 0x0d0d0901u, 0x0d0f0303u, 0x0d0f0307u, 0x0f010101u, 0x0f010109u, 0x0f01010fu,
            0x0f010501u, 0x0f010505u, 0x0f01070du, 0x0f010901u, 0x0f010b09u, 0x0f010d05u, 0x0f030105u, 0x0f030303u,
            0x0f030509u, 0x0f030907u, 0x0f03090bu, 0x0f050103u, 0x0f050109u, 0x0f050301u, 0x0f05030du, 0x0f050503u,
            0x0f050701u, 0x0f050b03u, 0x0f070105u, 0x0f070705u, 0x0f07070bu, 0x0f070b07u, 0x0f090103u, 0x0f09010bu,
            0x0f090307u, 0x0f090501u, 0x0f090b01u, 0x0f0b0505u, 0x0f0b0905u, 0x0f0d0105u, 0x0f0d0703u, 0x0f0f0101u
        };

        internal static string StatusStr(IkcIhStatus status)
        {
            switch (status) {
                case IkcIhStatus.Ok: return "IKC_IH_OK";
                case IkcIhStatus.ErrInvalidArg: return "IKC_IH_ERR_INVALID_ARG";
                case IkcIhStatus.ErrBadLength: return "IKC_IH_ERR_BAD_LENGTH";
                case IkcIhStatus.ErrUnsupportedType: return "IKC_IH_ERR_UNSUPPORTED_TYPE";
                case IkcIhStatus.ErrNonFinite: return "IKC_IH_ERR_NON_FINITE";
                case IkcIhStatus.ErrNotPow2: return "IKC_IH_ERR_NOT_POW2";
                case IkcIhStatus.ErrInvalidSign: return "IKC_IH_ERR_INVALID_SIGN";
                case IkcIhStatus.ErrOverflow: return "IKC_IH_ERR_OVERFLOW";
                case IkcIhStatus.ErrCoarseRounding: return "IKC_IH_ERR_COARSE_ROUNDING";
                case IkcIhStatus.ErrChunkDrift: return "IKC_IH_ERR_CHUNK_DRIFT";
                case IkcIhStatus.ErrBadMeta: return "IKC_IH_ERR_BAD_META";
                case IkcIhStatus.ErrUnsupportedArch: return "IKC_IH_ERR_UNSUPPORTED_ARCH";
                case IkcIhStatus.ErrBlockDivisibility: return "IKC_IH_ERR_BLOCK_DIVISIBILITY";
                default: return "IKC_IH_ERR_UNKNOWN";
            }
        }

        // =====================================================================
        // Bit-level IEEE-754 & Hashing Helpers (explicit NaN/Inf checks, managed only)
        // =====================================================================

        internal static bool IsFiniteF32(float x)
        {
            return !float.IsNaN(x) && !float.IsInfinity(x);
        }

        internal static bool IsFiniteF64(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        internal static uint F32ToU32(float f)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);
        }

        internal static float U32ToF32(uint u)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(u), 0);
        }

        internal static ulong F64ToU64(double d)
        {
            return (ulong)BitConverter.DoubleToInt64Bits(d);
        }

        internal static double U64ToF64(ulong u)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)u));
        }

        internal static bool IsPow2(int n)
        {
            return n > 0 && (n & (n - 1)) == 0;
        }

        internal static bool IsPow2U32(uint n)
        {
            return n > 0u && (n & (n - 1u)) == 0u;
        }

        internal static bool Fp16IsFinite(ushort h)
        {
            return (h & 0x7C00u) != 0x7C00u;
        }

        internal static float Fp16ToFp32(ushort h)
        {
            uint sign = ((uint)(h & 0x8000u)) << 16;
            uint exp = (uint)((h >> 10) & 0x1Fu);
            uint mant = (uint)(h & 0x03FFu);

            if (exp == 0u) {
                if (mant == 0u) return U32ToF32(sign);
                int e = -14;
                while ((mant & 0x0400u) == 0u) {
                    mant <<= 1;
                    e -= 1;
                }
                mant &= 0x03FFu;
                return U32ToF32(sign | ((uint)(e + 127) << 23) | (mant << 13));
            }
            if (exp == 31u) {
                if (mant == 0u) return U32ToF32(sign | 0x7F800000u);
                return U32ToF32(sign | 0x7FC00000u | (mant << 13));
            }
            return U32ToF32(sign | ((exp + 112u) << 23) | (mant << 13));
        }

        internal static double Fp16ToFp64(ushort h)
        {
            ulong sign = ((ulong)(h & 0x8000u)) << 48;
            ulong exp = (ulong)((h >> 10) & 0x1Fu);
            ulong mant = (ulong)(h & 0x03FFu);

            if (exp == 0UL) {
                if (mant == 0UL) return U64ToF64(sign);
                int e = -14;
                while ((mant & 0x0400UL) == 0UL) {
                    mant <<= 1;
                    e -= 1;
                }
                mant &= 0x03FFUL;
                return U64ToF64(sign | ((ulong)(e + 1023) << 52) | (mant << 42));
            }
            if (exp == 31UL) {
                if (mant == 0UL) return U64ToF64(sign | 0x7FF0000000000000UL);
                return U64ToF64(sign | 0x7FF8000000000000UL | (mant << 42));
            }
            return U64ToF64(sign | ((exp + 1008UL) << 52) | (mant << 42));
        }

        internal static ushort Fp32ToFp16(float f)
        {
            uint w = F32ToU32(f);
            uint sign = (w >> 16) & 0x8000u;
            int exp = (int)((w >> 23) & 0xFFu) - 127;
            uint mant = w & 0x007FFFFFu;

            if (exp == 128) return (ushort)(sign | (mant == 0u ? 0x7C00u : 0x7E00u));
            if (exp > 15) return (ushort)(sign | 0x7C00u);
            if (exp >= -14) {
                uint hExp = (uint)(exp + 15);
                uint hMant = mant >> 13;
                uint rem = mant & 0x1FFFu;
                if (rem > 0x1000u || (rem == 0x1000u && (hMant & 1u) != 0u)) {
                    hMant += 1u;
                    if (hMant == 0x0400u) {
                        hMant = 0u;
                        hExp += 1u;
                        if (hExp >= 31u) return (ushort)(sign | 0x7C00u);
                    }
                }
                return (ushort)(sign | (hExp << 10) | hMant);
            }
            if (exp >= -25) {
                uint sig = mant | 0x00800000u;
                int shift = -1 - exp;
                uint hMant = sig >> shift;
                uint mask = (1u << shift) - 1u;
                uint half = 1u << (shift - 1);
                uint rem = sig & mask;
                if (rem > half || (rem == half && (hMant & 1u) != 0u)) {
                    hMant += 1u;
                }
                return (ushort)(sign | hMant);
            }
            return (ushort)sign;
        }

        internal static int LrintfTiesEven(float x)
        {
            if (!IsFiniteF32(x)) return 0;
            if (x >= 127.0f) return 127;
            if (x <= -128.0f) return -128;

            uint bits = F32ToU32(x);
            uint sign = bits & 0x80000000u;
            int exp = (int)((bits >> 23) & 0xFFu) - 127;
            uint mant = bits & 0x007FFFFFu;

            if (exp < -1) return 0;
            if (exp == -1) {
                if (mant == 0u) return 0;
                return sign != 0u ? -1 : 1;
            }

            uint sig = mant | 0x00800000u;
            int shift = 23 - exp;
            uint q = sig >> shift;
            uint mask = (1u << shift) - 1u;
            uint half = 1u << (shift - 1);
            uint rem = sig & mask;
            if (rem > half || (rem == half && (q & 1u) != 0u)) {
                q += 1u;
            }
            if (sign != 0u) return q >= 128u ? -128 : -(int)q;
            return q >= 127u ? 127 : (int)q;
        }

        static int Log2Pow2(int n)
        {
            int k = 0;
            while (n > 1) {
                n >>= 1;
                k += 1;
            }
            return k;
        }

        internal static double InvSqrtPow2F64(int blockSize)
        {
            if (!IsPow2(blockSize)) return U64ToF64(0x7FF8000000000000UL);
            int k = Log2Pow2(blockSize);
            int m = k >> 1;
            if ((k & 1) == 0) {
                return U64ToF64((ulong)(1023 - m) << 52);
            }
            ulong expBits = ((InvSqrt2F64Bits >> 52) & 0x7FFUL) - (ulong)m;
            ulong mantBits = InvSqrt2F64Bits & 0x000FFFFFFFFFFFFFUL;
            return U64ToF64((expBits << 52) | mantBits);
        }

        internal static float InvSqrtPow2F32(int blockSize)
        {
            if (!IsPow2(blockSize)) return U32ToF32(0x7FC00000u);
            int k = Log2Pow2(blockSize);
            int m = k >> 1;
            if ((k & 1) == 0) {
                return U32ToF32((uint)(127 - m) << 23);
            }
            uint expBits = ((InvSqrt2F32Bits >> 23) & 0xFFu) - (uint)m;
            uint mantBits = InvSqrt2F32Bits & 0x007FFFFFu;
            return U32ToF32((expBits << 23) | mantBits);
        }

        internal static uint PopcountU32(uint v)
        {
            v -= (v >> 1) & 0x55555555u;
            v = (v & 0x33333333u) + ((v >> 2) & 0x33333333u);
            v = (v + (v >> 4)) & 0x0F0F0F0Fu;
            return unchecked(v * 0x01010101u) >> 24;
        }

        internal static ulong Fnv1a64(byte[] data, int offset = 0, int count = -1)
        {
            ulong h = 14695981039346656037UL;
            if (data == null) return h;
            int len = count < 0 ? data.Length - offset : count;
            unchecked {
                for (int i = 0; i < len; i++) {
                    h ^= data[offset + i];
                    h *= 1099511628211UL;
                }
            }
            return h;
        }

        internal static ulong Fnv1a64GridTable()
        {
            ulong h = 14695981039346656037UL;
            unchecked {
                for (int i = 0; i < Iq3sGrid.Length; i++) {
                    uint v = Iq3sGrid[i];
                    h ^= (v & 0xFFu); h *= 1099511628211UL;
                    h ^= ((v >> 8) & 0xFFu); h *= 1099511628211UL;
                    h ^= ((v >> 16) & 0xFFu); h *= 1099511628211UL;
                    h ^= ((v >> 24) & 0xFFu); h *= 1099511628211UL;
                }
            }
            return h;
        }

        internal static ulong SplitMix64Next(ref ulong state)
        {
            unchecked {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        static byte GridByteU32(uint entry, int j)
        {
            return (byte)((entry >> (8 * j)) & 0xFFu);
        }

        static bool CheckIq3sLen(int nElements)
        {
            return nElements > 0 && (nElements % QkK) == 0;
        }

        static bool MulOverflowInt(int a, int b, out int prod)
        {
            if (a < 0 || b < 0) {
                prod = 0;
                return true;
            }
            long p = (long)a * (long)b;
            if (p > int.MaxValue) {
                prod = 0;
                return true;
            }
            prod = (int)p;
            return false;
        }

        static bool ValidFaultMode(IkcIhFaultMode mode)
        {
            return mode == IkcIhFaultMode.None ||
                   mode == IkcIhFaultMode.CoarseScaleGe1280 ||
                   mode == IkcIhFaultMode.CoarseWeightGe1280 ||
                   mode == IkcIhFaultMode.CoarseScaleGe2048 ||
                   mode == IkcIhFaultMode.DropQhBitGe1280;
        }

        static bool ValidHdmdMode(IkcIhHdmdMode mode)
        {
            return mode == IkcIhHdmdMode.FwdSignThenH ||
                   mode == IkcIhHdmdMode.InvHThenSign ||
                   mode == IkcIhHdmdMode.ExplicitPostModelAssumption;
        }

        static bool ArchSupported(IkcIhArch arch)
        {
            switch (arch) {
                case IkcIhArch.Gemma4:
                case IkcIhArch.Inkling2Loop:
                case IkcIhArch.Lfm3:
                case IkcIhArch.Llama:
                case IkcIhArch.Qwen3:
                case IkcIhArch.Qwen3Moe:
                case IkcIhArch.Qwen35:
                case IkcIhArch.Qwen35Moe:
                case IkcIhArch.Qwen3Next:
                case IkcIhArch.Qwen4Exp:
                    return true;
                default:
                    return false;
            }
        }

        // =====================================================================
        // Part 1: IQ3_S Dequantization, Q8_K Quantizer & Chunk-Boundary Parity
        // =====================================================================

        internal static IkcIhStatus QuantizeRowQ8KF32(float[] x, IkcBlockQ8K[] y, int nElements, int xOffset = 0)
        {
            if (x == null || y == null || xOffset < 0) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nElements)) return IkcIhStatus.ErrBadLength;
            int nb = nElements / QkK;
            if (x.Length - xOffset < nElements || y.Length < nb) return IkcIhStatus.ErrBadLength;

            for (int i = 0; i < nb; i++) {
                int baseOff = xOffset + i * QkK;
                float maxVal = 0.0f;
                float amax = 0.0f;
                for (int j = 0; j < QkK; j++) {
                    float xv = x[baseOff + j];
                    if (!IsFiniteF32(xv)) return IkcIhStatus.ErrNonFinite;
                    float ax = Math.Abs(xv);
                    if (ax > amax) {
                        amax = ax;
                        maxVal = xv;
                    }
                }
                if (y[i] == null) y[i] = new IkcBlockQ8K();
                if (amax == 0.0f) {
                    y[i].D = 0.0f;
                    Array.Clear(y[i].Qs, 0, IkcBlockQ8K.QsLen);
                    Array.Clear(y[i].Bsums, 0, IkcBlockQ8K.BsumsLen);
                    continue;
                }
                float iscale = -127.0f / maxVal;
                float d = 1.0f / iscale;
                if (!IsFiniteF32(iscale) || !IsFiniteF32(d)) return IkcIhStatus.ErrNonFinite;

                for (int j = 0; j < QkK; j++) {
                    float scaled = iscale * x[baseOff + j];
                    if (!IsFiniteF32(scaled)) return IkcIhStatus.ErrNonFinite;
                    y[i].Qs[j] = (sbyte)LrintfTiesEven(scaled);
                }
                for (int j = 0; j < QkK / 16; j++) {
                    int sum = 0;
                    for (int ii = 0; ii < 16; ii++) {
                        sum += y[i].Qs[j * 16 + ii];
                    }
                    y[i].Bsums[j] = (short)sum;
                }
                y[i].D = d;
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus DequantizeIq3SF32(IkcBlockIq3S[] x, float[] y, int nElements)
        {
            if (x == null || y == null) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nElements)) return IkcIhStatus.ErrBadLength;
            int nb = nElements / QkK;
            if (x.Length < nb || y.Length < nElements) return IkcIhStatus.ErrBadLength;

            // Pre-validate all blocks before mutating y (fail-closed)
            for (int i = 0; i < nb; i++) {
                if (x[i] == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(x[i].D)) return IkcIhStatus.ErrNonFinite;
            }

            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = x[i];
                float d = Fp16ToFp32(blk.D);
                int yBase = i * QkK;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    float db0 = d * (1u + 2u * (uint)(blk.Scales[ib32 / 2] & 0x0Fu));
                    float db1 = d * (1u + 2u * (uint)(blk.Scales[ib32 / 2] >> 4));
                    if (!IsFiniteF32(db0) || !IsFiniteF32(db1)) return IkcIhStatus.ErrNonFinite;
                    for (int half = 0; half < 2; half++) {
                        float dl = half == 0 ? db0 : db1;
                        uint qhB = blk.Qh[qhOff + half];
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                float s1 = (sb & KmaskIq2xs[j + 0]) != 0 ? -1.0f : 1.0f;
                                float s2 = (sb & KmaskIq2xs[j + 4]) != 0 ? -1.0f : 1.0f;
                                float v1 = dl * GridByteU32(g1, j) * s1;
                                float v2 = dl * GridByteU32(g2, j) * s2;
                                if (!IsFiniteF32(v1) || !IsFiniteF32(v2)) return IkcIhStatus.ErrNonFinite;
                                y[yBase + j + 0] = v1;
                                y[yBase + j + 4] = v2;
                            }
                            yBase += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                    }
                    qhOff += 2;
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus DequantizeIq3SF64(IkcBlockIq3S[] x, double[] y, int nElements)
        {
            if (x == null || y == null) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nElements)) return IkcIhStatus.ErrBadLength;
            int nb = nElements / QkK;
            if (x.Length < nb || y.Length < nElements) return IkcIhStatus.ErrBadLength;

            for (int i = 0; i < nb; i++) {
                if (x[i] == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(x[i].D)) return IkcIhStatus.ErrNonFinite;
            }

            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = x[i];
                double d = Fp16ToFp64(blk.D);
                int yBase = i * QkK;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    double db0 = d * (1u + 2u * (uint)(blk.Scales[ib32 / 2] & 0x0Fu));
                    double db1 = d * (1u + 2u * (uint)(blk.Scales[ib32 / 2] >> 4));
                    if (!IsFiniteF64(db0) || !IsFiniteF64(db1)) return IkcIhStatus.ErrNonFinite;
                    for (int half = 0; half < 2; half++) {
                        double dl = half == 0 ? db0 : db1;
                        uint qhB = blk.Qh[qhOff + half];
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                double s1 = (sb & KmaskIq2xs[j + 0]) != 0 ? -1.0 : 1.0;
                                double s2 = (sb & KmaskIq2xs[j + 4]) != 0 ? -1.0 : 1.0;
                                double v1 = dl * GridByteU32(g1, j) * s1;
                                double v2 = dl * GridByteU32(g2, j) * s2;
                                if (!IsFiniteF64(v1) || !IsFiniteF64(v2)) return IkcIhStatus.ErrNonFinite;
                                y[yBase + j + 0] = v1;
                                y[yBase + j + 4] = v2;
                            }
                            yBase += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                    }
                    qhOff += 2;
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus VecDotIq3SF64Oracle(
            IkcBlockIq3S[] w,
            int wOffset,
            float[] x,
            int xOffset,
            int nIn,
            out double result)
        {
            result = 0.0;
            if (w == null || x == null || wOffset < 0 || xOffset < 0) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn)) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            if (w.Length - wOffset < nb || x.Length - xOffset < nIn) return IkcIhStatus.ErrBadLength;

            double total = 0.0;
            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = w[wOffset + i];
                if (blk == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(blk.D)) return IkcIhStatus.ErrNonFinite;
                double d = Fp16ToFp64(blk.D);
                int xBase = xOffset + i * QkK;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;
                double blkSum = 0.0;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    uint ls0 = 1u + 2u * (uint)(blk.Scales[ib32 / 2] & 0x0Fu);
                    uint ls1 = 1u + 2u * (uint)(blk.Scales[ib32 / 2] >> 4);
                    for (int half = 0; half < 2; half++) {
                        uint ls = half == 0 ? ls0 : ls1;
                        uint qhB = blk.Qh[qhOff + half];
                        double subSum = 0.0;
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                float a1 = x[xBase + j + 0];
                                float a2 = x[xBase + j + 4];
                                if (!IsFiniteF32(a1) || !IsFiniteF32(a2)) return IkcIhStatus.ErrNonFinite;
                                int gv1 = GridByteU32(g1, j);
                                int gv2 = GridByteU32(g2, j);
                                int sv1 = (sb & KmaskIq2xs[j + 0]) != 0 ? -gv1 : gv1;
                                int sv2 = (sb & KmaskIq2xs[j + 4]) != 0 ? -gv2 : gv2;
                                subSum += (double)sv1 * a1 + (double)sv2 * a2;
                            }
                            xBase += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                        blkSum += subSum * ls;
                    }
                    qhOff += 2;
                }
                total += d * blkSum;
                if (!IsFiniteF64(total)) return IkcIhStatus.ErrNonFinite;
            }
            result = total;
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus VecDotIq3SQ8KF64Oracle(
            IkcBlockIq3S[] w,
            int wOffset,
            IkcBlockQ8K[] xQ8,
            int xOffset,
            int nIn,
            out double result)
        {
            result = 0.0;
            if (w == null || xQ8 == null || wOffset < 0 || xOffset < 0) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn)) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            if (w.Length - wOffset < nb || xQ8.Length - xOffset < nb) return IkcIhStatus.ErrBadLength;

            double total = 0.0;
            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = w[wOffset + i];
                IkcBlockQ8K qblk = xQ8[xOffset + i];
                if (blk == null || qblk == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(blk.D) || !IsFiniteF32(qblk.D)) return IkcIhStatus.ErrNonFinite;
                double d = Fp16ToFp64(blk.D) * qblk.D;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;
                int q8Off = 0;
                long bsum = 0;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    long ls0 = 1L + 2L * (blk.Scales[ib32 / 2] & 0x0F);
                    long ls1 = 1L + 2L * (blk.Scales[ib32 / 2] >> 4);
                    for (int half = 0; half < 2; half++) {
                        long ls = half == 0 ? ls0 : ls1;
                        uint qhB = blk.Qh[qhOff + half];
                        long sumi = 0;
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                long gv1 = GridByteU32(g1, j);
                                long gv2 = GridByteU32(g2, j);
                                long qv1 = qblk.Qs[q8Off + j + 0];
                                long qv2 = qblk.Qs[q8Off + j + 4];
                                sumi += (sb & KmaskIq2xs[j + 0]) != 0 ? -(gv1 * qv1) : (gv1 * qv1);
                                sumi += (sb & KmaskIq2xs[j + 4]) != 0 ? -(gv2 * qv2) : (gv2 * qv2);
                            }
                            q8Off += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                        bsum += sumi * ls;
                    }
                    qhOff += 2;
                }
                total += d * bsum;
                if (!IsFiniteF64(total)) return IkcIhStatus.ErrNonFinite;
            }
            result = total;
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus Iq3sGemmF64Oracle(
            IkcBlockIq3S[] weights,
            int nOut,
            int nIn,
            float[] actF32,
            int seqLen,
            double[] outF64)
        {
            if (weights == null || actF32 == null || outF64 == null) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn) || nOut <= 0 || seqLen <= 0) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            int wCount, aCount, oCount;
            if (MulOverflowInt(nOut, nb, out wCount) ||
                MulOverflowInt(seqLen, nIn, out aCount) ||
                MulOverflowInt(seqLen, nOut, out oCount)) return IkcIhStatus.ErrOverflow;
            if (weights.Length < wCount || actF32.Length < aCount || outF64.Length < oCount)
                return IkcIhStatus.ErrBadLength;

            for (int t = 0; t < seqLen; t++) {
                int xOff = t * nIn;
                for (int o = 0; o < nOut; o++) {
                    double v;
                    IkcIhStatus st = VecDotIq3SF64Oracle(weights, o * nb, actF32, xOff, nIn, out v);
                    if (st != IkcIhStatus.Ok) return st;
                    outF64[t * nOut + o] = v;
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus Iq3sGemmQ8KF64Oracle(
            IkcBlockIq3S[] weights,
            int nOut,
            int nIn,
            IkcBlockQ8K[] actQ8,
            int seqLen,
            double[] outF64)
        {
            if (weights == null || actQ8 == null || outF64 == null) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn) || nOut <= 0 || seqLen <= 0) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            int wCount, aCount, oCount;
            if (MulOverflowInt(nOut, nb, out wCount) ||
                MulOverflowInt(seqLen, nb, out aCount) ||
                MulOverflowInt(seqLen, nOut, out oCount)) return IkcIhStatus.ErrOverflow;
            if (weights.Length < wCount || actQ8.Length < aCount || outF64.Length < oCount)
                return IkcIhStatus.ErrBadLength;

            for (int t = 0; t < seqLen; t++) {
                int xOff = t * nb;
                for (int o = 0; o < nOut; o++) {
                    double v;
                    IkcIhStatus st = VecDotIq3SQ8KF64Oracle(weights, o * nb, actQ8, xOff, nIn, out v);
                    if (st != IkcIhStatus.Ok) return st;
                    outF64[t * nOut + o] = v;
                }
            }
            return IkcIhStatus.Ok;
        }

        static IkcIhStatus EvalIq3sChunkTokenF32(
            IkcBlockIq3S[] w,
            int wOffset,
            float[] x,
            int xOffset,
            int nIn,
            int chunkLen,
            IkcIhFaultMode faultMode,
            out float result)
        {
            result = 0.0f;
            bool coarseScale = (faultMode == IkcIhFaultMode.CoarseScaleGe1280 && chunkLen >= 1280) ||
                               (faultMode == IkcIhFaultMode.CoarseScaleGe2048 && chunkLen >= 2048);
            bool coarseW = faultMode == IkcIhFaultMode.CoarseWeightGe1280 && chunkLen >= 1280;
            bool dropQh = faultMode == IkcIhFaultMode.DropQhBitGe1280 && chunkLen >= 1280;

            int nb = nIn / QkK;
            float sumf = 0.0f;
            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = w[wOffset + i];
                if (blk == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(blk.D)) return IkcIhStatus.ErrNonFinite;
                float d = Fp16ToFp32(blk.D);
                int xBase = xOffset + i * QkK;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;
                float blkSum = 0.0f;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    uint sc0 = (uint)(blk.Scales[ib32 / 2] & 0x0Fu);
                    uint sc1 = (uint)(blk.Scales[ib32 / 2] >> 4);
                    if (coarseScale) {
                        sc0 &= 0x0Cu;
                        sc1 &= 0x0Cu;
                    }
                    uint ls0 = 1u + 2u * sc0;
                    uint ls1 = 1u + 2u * sc1;
                    for (int half = 0; half < 2; half++) {
                        uint ls = half == 0 ? ls0 : ls1;
                        uint qhB = dropQh ? 0u : blk.Qh[qhOff + half];
                        float subSum = 0.0f;
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                float a1 = x[xBase + j + 0];
                                float a2 = x[xBase + j + 4];
                                if (!IsFiniteF32(a1) || !IsFiniteF32(a2)) return IkcIhStatus.ErrNonFinite;
                                uint gv1 = GridByteU32(g1, j);
                                uint gv2 = GridByteU32(g2, j);
                                if (coarseW) {
                                    gv1 &= ~3u;
                                    gv2 &= ~3u;
                                }
                                float sv1 = (sb & KmaskIq2xs[j + 0]) != 0 ? -(float)gv1 : gv1;
                                float sv2 = (sb & KmaskIq2xs[j + 4]) != 0 ? -(float)gv2 : gv2;
                                subSum += sv1 * a1 + sv2 * a2;
                            }
                            xBase += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                        blkSum += subSum * ls;
                    }
                    qhOff += 2;
                }
                sumf += d * blkSum;
                if (!IsFiniteF32(sumf)) return IkcIhStatus.ErrNonFinite;
            }
            result = sumf;
            return IkcIhStatus.Ok;
        }

        static IkcIhStatus EvalIq3sChunkTokenQ8KF32(
            IkcBlockIq3S[] w,
            int wOffset,
            IkcBlockQ8K[] xQ8,
            int xOffset,
            int nIn,
            int chunkLen,
            IkcIhFaultMode faultMode,
            out float result)
        {
            result = 0.0f;
            bool coarseScale = (faultMode == IkcIhFaultMode.CoarseScaleGe1280 && chunkLen >= 1280) ||
                               (faultMode == IkcIhFaultMode.CoarseScaleGe2048 && chunkLen >= 2048);
            bool coarseW = faultMode == IkcIhFaultMode.CoarseWeightGe1280 && chunkLen >= 1280;
            bool dropQh = faultMode == IkcIhFaultMode.DropQhBitGe1280 && chunkLen >= 1280;

            int nb = nIn / QkK;
            float sumf = 0.0f;
            for (int i = 0; i < nb; i++) {
                IkcBlockIq3S blk = w[wOffset + i];
                IkcBlockQ8K qblk = xQ8[xOffset + i];
                if (blk == null || qblk == null) return IkcIhStatus.ErrInvalidArg;
                if (!Fp16IsFinite(blk.D) || !IsFiniteF32(qblk.D)) return IkcIhStatus.ErrNonFinite;
                float d = Fp16ToFp32(blk.D) * qblk.D;
                int qsOff = 0;
                int qhOff = 0;
                int signOff = 0;
                int q8Off = 0;
                int bsum = 0;

                for (int ib32 = 0; ib32 < QkK / 32; ib32 += 2) {
                    uint sc0 = (uint)(blk.Scales[ib32 / 2] & 0x0Fu);
                    uint sc1 = (uint)(blk.Scales[ib32 / 2] >> 4);
                    if (coarseScale) {
                        sc0 &= 0x0Cu;
                        sc1 &= 0x0Cu;
                    }
                    int ls0 = (int)(1u + 2u * sc0);
                    int ls1 = (int)(1u + 2u * sc1);
                    for (int half = 0; half < 2; half++) {
                        int ls = half == 0 ? ls0 : ls1;
                        uint qhB = dropQh ? 0u : blk.Qh[qhOff + half];
                        int sumi = 0;
                        for (int l = 0; l < 4; l++) {
                            uint idx1 = blk.Qs[qsOff + 2 * l + 0] | ((qhB << (8 - 2 * l)) & 256u);
                            uint idx2 = blk.Qs[qsOff + 2 * l + 1] | ((qhB << (7 - 2 * l)) & 256u);
                            uint g1 = Iq3sGrid[idx1];
                            uint g2 = Iq3sGrid[idx2];
                            byte sb = blk.Signs[signOff + l];
                            for (int j = 0; j < 4; j++) {
                                uint gv1 = GridByteU32(g1, j);
                                uint gv2 = GridByteU32(g2, j);
                                if (coarseW) {
                                    gv1 &= ~3u;
                                    gv2 &= ~3u;
                                }
                                int ig1 = (int)gv1;
                                int ig2 = (int)gv2;
                                int qv1 = qblk.Qs[q8Off + j + 0];
                                int qv2 = qblk.Qs[q8Off + j + 4];
                                sumi += (sb & KmaskIq2xs[j + 0]) != 0 ? -(ig1 * qv1) : (ig1 * qv1);
                                sumi += (sb & KmaskIq2xs[j + 4]) != 0 ? -(ig2 * qv2) : (ig2 * qv2);
                            }
                            q8Off += 8;
                        }
                        qsOff += 8;
                        signOff += 4;
                        bsum += sumi * ls;
                    }
                    qhOff += 2;
                }
                float term = d * bsum;
                if (!IsFiniteF32(d) || !IsFiniteF32(term)) return IkcIhStatus.ErrNonFinite;
                sumf += term;
                if (!IsFiniteF32(sumf)) return IkcIhStatus.ErrNonFinite;
            }
            result = sumf;
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus Iq3sGemmChunkedF32(
            IkcBlockIq3S[] weights,
            int nOut,
            int nIn,
            float[] actF32,
            int seqLen,
            int chunkSize,
            IkcIhFaultMode faultMode,
            float[] outF32)
        {
            if (weights == null || actF32 == null || outF32 == null) return IkcIhStatus.ErrInvalidArg;
            if (!ValidFaultMode(faultMode)) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn) || nOut <= 0 || seqLen <= 0 || chunkSize <= 0) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            int wCount, aCount, oCount;
            if (MulOverflowInt(nOut, nb, out wCount) ||
                MulOverflowInt(seqLen, nIn, out aCount) ||
                MulOverflowInt(seqLen, nOut, out oCount)) return IkcIhStatus.ErrOverflow;
            if (weights.Length < wCount || actF32.Length < aCount || outF32.Length < oCount)
                return IkcIhStatus.ErrBadLength;

            int t0 = 0;
            while (t0 < seqLen) {
                int rem = seqLen - t0;
                int chunkLen = rem < chunkSize ? rem : chunkSize;
                for (int dt = 0; dt < chunkLen; dt++) {
                    int t = t0 + dt;
                    int xOff = t * nIn;
                    for (int o = 0; o < nOut; o++) {
                        float v;
                        IkcIhStatus st = EvalIq3sChunkTokenF32(weights, o * nb, actF32, xOff, nIn, chunkLen, faultMode, out v);
                        if (st != IkcIhStatus.Ok) return st;
                        outF32[t * nOut + o] = v;
                    }
                }
                t0 += chunkLen;
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus Iq3sGemmChunksExplicitF32(
            IkcBlockIq3S[] weights,
            int nOut,
            int nIn,
            float[] actF32,
            int seqLen,
            int[] chunkLens,
            IkcIhFaultMode faultMode,
            float[] outF32)
        {
            if (weights == null || actF32 == null || chunkLens == null || outF32 == null)
                return IkcIhStatus.ErrInvalidArg;
            if (!ValidFaultMode(faultMode)) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn) || nOut <= 0 || seqLen <= 0 || chunkLens.Length == 0)
                return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            int wCount, aCount, oCount;
            if (MulOverflowInt(nOut, nb, out wCount) ||
                MulOverflowInt(seqLen, nIn, out aCount) ||
                MulOverflowInt(seqLen, nOut, out oCount)) return IkcIhStatus.ErrOverflow;
            if (weights.Length < wCount || actF32.Length < aCount || outF32.Length < oCount)
                return IkcIhStatus.ErrBadLength;

            int totalLen = 0;
            for (int c = 0; c < chunkLens.Length; c++) {
                if (chunkLens[c] <= 0 || chunkLens[c] > seqLen - totalLen)
                    return IkcIhStatus.ErrBadLength;
                totalLen += chunkLens[c];
            }
            if (totalLen != seqLen) return IkcIhStatus.ErrBadLength;

            int t0 = 0;
            for (int c = 0; c < chunkLens.Length; c++) {
                int chunkLen = chunkLens[c];
                for (int dt = 0; dt < chunkLen; dt++) {
                    int t = t0 + dt;
                    int xOff = t * nIn;
                    for (int o = 0; o < nOut; o++) {
                        float v;
                        IkcIhStatus st = EvalIq3sChunkTokenF32(weights, o * nb, actF32, xOff, nIn, chunkLen, faultMode, out v);
                        if (st != IkcIhStatus.Ok) return st;
                        outF32[t * nOut + o] = v;
                    }
                }
                t0 += chunkLen;
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus Iq3sGemmChunkedQ8KF32(
            IkcBlockIq3S[] weights,
            int nOut,
            int nIn,
            IkcBlockQ8K[] actQ8,
            int seqLen,
            int chunkSize,
            IkcIhFaultMode faultMode,
            float[] outF32)
        {
            if (weights == null || actQ8 == null || outF32 == null) return IkcIhStatus.ErrInvalidArg;
            if (!ValidFaultMode(faultMode)) return IkcIhStatus.ErrInvalidArg;
            if (!CheckIq3sLen(nIn) || nOut <= 0 || seqLen <= 0 || chunkSize <= 0) return IkcIhStatus.ErrBadLength;
            int nb = nIn / QkK;
            int wCount, aCount, oCount;
            if (MulOverflowInt(nOut, nb, out wCount) ||
                MulOverflowInt(seqLen, nb, out aCount) ||
                MulOverflowInt(seqLen, nOut, out oCount)) return IkcIhStatus.ErrOverflow;
            if (weights.Length < wCount || actQ8.Length < aCount || outF32.Length < oCount)
                return IkcIhStatus.ErrBadLength;

            int t0 = 0;
            while (t0 < seqLen) {
                int rem = seqLen - t0;
                int chunkLen = rem < chunkSize ? rem : chunkSize;
                for (int dt = 0; dt < chunkLen; dt++) {
                    int t = t0 + dt;
                    int xOff = t * nb;
                    for (int o = 0; o < nOut; o++) {
                        float v;
                        IkcIhStatus st = EvalIq3sChunkTokenQ8KF32(weights, o * nb, actQ8, xOff, nIn, chunkLen, faultMode, out v);
                        if (st != IkcIhStatus.Ok) return st;
                        outF32[t * nOut + o] = v;
                    }
                }
                t0 += chunkLen;
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus CheckParity(
            float[] candF32,
            double[] refF64,
            int seqLen,
            int nOut,
            int chunkSize,
            IkcIhParityPolicy policy,
            out IkcIhParityStats statsOut)
        {
            statsOut = new IkcIhParityStats();
            if (candF32 == null || refF64 == null || policy == null) return IkcIhStatus.ErrInvalidArg;
            if (seqLen <= 0 || nOut <= 0) return IkcIhStatus.ErrBadLength;
            int nTotal;
            if (MulOverflowInt(seqLen, nOut, out nTotal)) return IkcIhStatus.ErrOverflow;
            if (candF32.Length < nTotal || refF64.Length < nTotal) return IkcIhStatus.ErrBadLength;
            if (!IsFiniteF64(policy.AbsTol) || !IsFiniteF64(policy.RelTol) ||
                policy.AbsTol < 0.0 || policy.RelTol < 0.0)
                return IkcIhStatus.ErrInvalidArg;

            double sumSq = 0.0;
            bool tolExceeded = false;
            bool hasShort = false;
            bool hasLong = false;

            for (int t = 0; t < seqLen; t++) {
                bool isLongTok;
                if (chunkSize > 0) {
                    int cStart = (t / chunkSize) * chunkSize;
                    int cRem = seqLen - cStart;
                    int cLen = cRem < chunkSize ? cRem : chunkSize;
                    isLongTok = cLen >= 1280;
                } else {
                    isLongTok = seqLen >= 1280;
                }
                if (isLongTok) hasLong = true;
                else hasShort = true;

                for (int o = 0; o < nOut; o++) {
                    int idx = t * nOut + o;
                    float cf = candF32[idx];
                    double rd = refF64[idx];
                    if (!IsFiniteF32(cf) || !IsFiniteF64(rd)) {
                        statsOut.SawNonFinite = true;
                        statsOut.WorstToken = t;
                        statsOut.WorstOut = o;
                        return IkcIhStatus.ErrNonFinite;
                    }
                    double absE = Math.Abs((double)cf - rd);
                    double absR = Math.Abs(rd);
                    double denom = absR > 1.0 ? absR : 1.0;
                    double relE = absE / denom;
                    sumSq += absE * absE;

                    if (absE > statsOut.MaxAbsErr) {
                        statsOut.MaxAbsErr = absE;
                        statsOut.WorstToken = t;
                        statsOut.WorstOut = o;
                    }
                    if (relE > statsOut.MaxRelErr) statsOut.MaxRelErr = relE;
                    if (isLongTok) {
                        if (absE > statsOut.LongChunkMaxAbs) statsOut.LongChunkMaxAbs = absE;
                    } else {
                        if (absE > statsOut.ShortChunkMaxAbs) statsOut.ShortChunkMaxAbs = absE;
                    }
                    if (absE > policy.AbsTol && relE > policy.RelTol) tolExceeded = true;
                }
            }

            statsOut.RmsErr = Math.Sqrt(sumSq / nTotal);
            if (tolExceeded) return IkcIhStatus.ErrCoarseRounding;
            if (hasShort && hasLong &&
                policy.LongVsShortSpikeRatio > 0.0 &&
                statsOut.LongChunkMaxAbs > policy.LongMinAbsForSpike) {
                double floorRef = statsOut.ShortChunkMaxAbs > 1e-12 ? statsOut.ShortChunkMaxAbs : 1e-12;
                if (statsOut.LongChunkMaxAbs > policy.LongVsShortSpikeRatio * floorRef)
                    return IkcIhStatus.ErrCoarseRounding;
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus CheckChunkInvariance(
            float[] baselineF32,
            float[] candF32,
            int seqLen,
            int nOut,
            double absTol,
            double relTol,
            out IkcIhParityStats statsOut)
        {
            statsOut = new IkcIhParityStats();
            if (baselineF32 == null || candF32 == null) return IkcIhStatus.ErrInvalidArg;
            if (seqLen <= 0 || nOut <= 0) return IkcIhStatus.ErrBadLength;
            int nTotal;
            if (MulOverflowInt(seqLen, nOut, out nTotal)) return IkcIhStatus.ErrOverflow;
            if (baselineF32.Length < nTotal || candF32.Length < nTotal) return IkcIhStatus.ErrBadLength;
            if (!IsFiniteF64(absTol) || !IsFiniteF64(relTol) || absTol < 0.0 || relTol < 0.0)
                return IkcIhStatus.ErrInvalidArg;

            double sumSq = 0.0;
            bool drifted = false;
            for (int t = 0; t < seqLen; t++) {
                for (int o = 0; o < nOut; o++) {
                    int idx = t * nOut + o;
                    float bf = baselineF32[idx];
                    float cf = candF32[idx];
                    if (!IsFiniteF32(bf) || !IsFiniteF32(cf)) {
                        statsOut.SawNonFinite = true;
                        statsOut.WorstToken = t;
                        statsOut.WorstOut = o;
                        return IkcIhStatus.ErrNonFinite;
                    }
                    double absE = Math.Abs((double)cf - bf);
                    double absB = Math.Abs((double)bf);
                    double denom = absB > 1.0 ? absB : 1.0;
                    double relE = absE / denom;
                    sumSq += absE * absE;
                    if (absE > statsOut.MaxAbsErr) {
                        statsOut.MaxAbsErr = absE;
                        statsOut.WorstToken = t;
                        statsOut.WorstOut = o;
                    }
                    if (relE > statsOut.MaxRelErr) statsOut.MaxRelErr = relE;
                    if (absE > absTol && relE > relTol) drifted = true;
                }
            }
            statsOut.RmsErr = Math.Sqrt(sumSq / nTotal);
            return drifted ? IkcIhStatus.ErrChunkDrift : IkcIhStatus.Ok;
        }

        // =====================================================================
        // Part 2: prism.hadamard / FWHT (Normalized Sylvester-Walsh-Hadamard)
        // =====================================================================

        internal static IkcIhStatus ValidatePrismMeta(IkcIhPrismMeta meta)
        {
            if (meta == null) return IkcIhStatus.ErrInvalidArg;
            if (meta.Version != 1u && meta.Version != 2u) return IkcIhStatus.ErrBadMeta;
            if (meta.SplitModeIsTensor) return IkcIhStatus.ErrBadMeta;
            if ((meta.Version == 2u) != meta.TiedOutput) return IkcIhStatus.ErrBadMeta;
            if (meta.TiedOutput && meta.HasOutputWeight) return IkcIhStatus.ErrBadMeta;
            if (!IsPow2U32(meta.BlockSize) || meta.BlockSize > MaxBlockSize) return IkcIhStatus.ErrNotPow2;
            if (!meta.TransformIsNswh || !meta.AxisIsInputLast) return IkcIhStatus.ErrBadMeta;
            if (meta.WeightNameCount <= 0) return IkcIhStatus.ErrBadMeta;
            if (meta.SignMode != IkcIhSignMode.Identity && meta.SignMode != IkcIhSignMode.Explicit)
                return IkcIhStatus.ErrBadMeta;

            if (meta.SignMode == IkcIhSignMode.Explicit) {
                if (meta.SignWidths == null || meta.SignWidths.Length == 0 || meta.SignValues == null)
                    return IkcIhStatus.ErrBadMeta;
                int off = 0;
                for (int i = 0; i < meta.SignWidths.Length; i++) {
                    int w = meta.SignWidths[i];
                    if (w <= 0 || ((uint)w % meta.BlockSize) != 0u)
                        return IkcIhStatus.ErrBlockDivisibility;
                    if (w > meta.SignValues.Length - off) return IkcIhStatus.ErrBadMeta;
                    for (int k = 0; k < i; k++) {
                        if (meta.SignWidths[k] == w) return IkcIhStatus.ErrBadMeta;
                    }
                    for (int j = 0; j < w; j++) {
                        int sv = meta.SignValues[off + j];
                        if (sv != 1 && sv != -1) return IkcIhStatus.ErrInvalidSign;
                    }
                    off += w;
                }
                if (off != meta.SignValues.Length) return IkcIhStatus.ErrBadMeta;
            }
            if (!ArchSupported(meta.Arch)) return IkcIhStatus.ErrUnsupportedArch;
            return IkcIhStatus.Ok;
        }

        static IkcIhStatus FwhtF64Unchecked(double[] x, int offset, int n, bool normalize)
        {
            for (int h = 1; h < n; h <<= 1) {
                int step = h << 1;
                for (int i = 0; i < n; i += step) {
                    for (int j = i; j < i + h; j++) {
                        double u = x[offset + j];
                        double v = x[offset + j + h];
                        double a = u + v;
                        double b = u - v;
                        if (!IsFiniteF64(a) || !IsFiniteF64(b)) return IkcIhStatus.ErrOverflow;
                        x[offset + j] = a;
                        x[offset + j + h] = b;
                    }
                }
            }
            if (normalize) {
                double scale = InvSqrtPow2F64(n);
                for (int i = 0; i < n; i++) {
                    double y = x[offset + i] * scale;
                    if (!IsFiniteF64(y)) return IkcIhStatus.ErrOverflow;
                    x[offset + i] = y;
                }
            }
            return IkcIhStatus.Ok;
        }

        static IkcIhStatus FwhtF32Unchecked(float[] x, int offset, int n, bool normalize)
        {
            for (int h = 1; h < n; h <<= 1) {
                int step = h << 1;
                for (int i = 0; i < n; i += step) {
                    for (int j = i; j < i + h; j++) {
                        float u = x[offset + j];
                        float v = x[offset + j + h];
                        float a = u + v;
                        float b = u - v;
                        if (!IsFiniteF32(a) || !IsFiniteF32(b)) return IkcIhStatus.ErrOverflow;
                        x[offset + j] = a;
                        x[offset + j + h] = b;
                    }
                }
            }
            if (normalize) {
                float scale = InvSqrtPow2F32(n);
                for (int i = 0; i < n; i++) {
                    float y = x[offset + i] * scale;
                    if (!IsFiniteF32(y)) return IkcIhStatus.ErrOverflow;
                    x[offset + i] = y;
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus FwhtF64Inplace(double[] x, int n, bool normalize)
        {
            if (x == null) return IkcIhStatus.ErrInvalidArg;
            if (n <= 0 || !IsPow2(n)) return IkcIhStatus.ErrNotPow2;
            if (n > (int)MaxBlockSize || x.Length < n) return IkcIhStatus.ErrBadLength;
            double maxIn = (double.MaxValue / n) * 0.5;
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF64(x[i])) return IkcIhStatus.ErrNonFinite;
                if (Math.Abs(x[i]) > maxIn) return IkcIhStatus.ErrOverflow;
            }
            return FwhtF64Unchecked(x, 0, n, normalize);
        }

        internal static IkcIhStatus FwhtF32Inplace(float[] x, int n, bool normalize)
        {
            if (x == null) return IkcIhStatus.ErrInvalidArg;
            if (n <= 0 || !IsPow2(n)) return IkcIhStatus.ErrNotPow2;
            if (n > (int)MaxBlockSize || x.Length < n) return IkcIhStatus.ErrBadLength;
            float maxIn = (float.MaxValue / n) * 0.5f;
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF32(x[i])) return IkcIhStatus.ErrNonFinite;
                if (Math.Abs(x[i]) > maxIn) return IkcIhStatus.ErrOverflow;
            }
            return FwhtF32Unchecked(x, 0, n, normalize);
        }

        internal static IkcIhStatus FwhtBlockF64(
            double[] input,
            double[] output,
            int nTotal,
            int blockSize,
            sbyte[] signs,
            IkcIhHdmdMode mode,
            bool normalize)
        {
            if (input == null || output == null || !ValidHdmdMode(mode)) return IkcIhStatus.ErrInvalidArg;
            if (!IsPow2(blockSize)) return IkcIhStatus.ErrNotPow2;
            if (blockSize > (int)MaxBlockSize || nTotal <= 0 || input.Length < nTotal || output.Length < nTotal)
                return IkcIhStatus.ErrBadLength;
            if ((nTotal % blockSize) != 0) return IkcIhStatus.ErrBlockDivisibility;
            if (signs != null && signs.Length < nTotal) return IkcIhStatus.ErrBadLength;

            double maxIn = (double.MaxValue / blockSize) * 0.5;
            for (int i = 0; i < nTotal; i++) {
                if (!IsFiniteF64(input[i])) return IkcIhStatus.ErrNonFinite;
                if (Math.Abs(input[i]) > maxIn) return IkcIhStatus.ErrOverflow;
                if (signs != null && signs[i] != 1 && signs[i] != -1) return IkcIhStatus.ErrInvalidSign;
            }

            bool signBefore = signs != null && mode == IkcIhHdmdMode.FwdSignThenH;
            bool signAfter = signs != null && mode != IkcIhHdmdMode.FwdSignThenH;

            for (int i = 0; i < nTotal; i++) {
                output[i] = signBefore ? input[i] * signs[i] : input[i];
            }
            for (int off = 0; off < nTotal; off += blockSize) {
                IkcIhStatus st = FwhtF64Unchecked(output, off, blockSize, normalize);
                if (st != IkcIhStatus.Ok) return st;
            }
            if (signAfter) {
                for (int i = 0; i < nTotal; i++) {
                    output[i] *= signs[i];
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus FwhtBlockF32(
            float[] input,
            float[] output,
            int nTotal,
            int blockSize,
            sbyte[] signs,
            IkcIhHdmdMode mode,
            bool normalize)
        {
            if (input == null || output == null || !ValidHdmdMode(mode)) return IkcIhStatus.ErrInvalidArg;
            if (!IsPow2(blockSize)) return IkcIhStatus.ErrNotPow2;
            if (blockSize > (int)MaxBlockSize || nTotal <= 0 || input.Length < nTotal || output.Length < nTotal)
                return IkcIhStatus.ErrBadLength;
            if ((nTotal % blockSize) != 0) return IkcIhStatus.ErrBlockDivisibility;
            if (signs != null && signs.Length < nTotal) return IkcIhStatus.ErrBadLength;

            float maxIn = (float.MaxValue / blockSize) * 0.5f;
            for (int i = 0; i < nTotal; i++) {
                if (!IsFiniteF32(input[i])) return IkcIhStatus.ErrNonFinite;
                if (Math.Abs(input[i]) > maxIn) return IkcIhStatus.ErrOverflow;
                if (signs != null && signs[i] != 1 && signs[i] != -1) return IkcIhStatus.ErrInvalidSign;
            }

            bool signBefore = signs != null && mode == IkcIhHdmdMode.FwdSignThenH;
            bool signAfter = signs != null && mode != IkcIhHdmdMode.FwdSignThenH;

            for (int i = 0; i < nTotal; i++) {
                output[i] = signBefore ? input[i] * signs[i] : input[i];
            }
            for (int off = 0; off < nTotal; off += blockSize) {
                IkcIhStatus st = FwhtF32Unchecked(output, off, blockSize, normalize);
                if (st != IkcIhStatus.Ok) return st;
            }
            if (signAfter) {
                for (int i = 0; i < nTotal; i++) {
                    output[i] *= signs[i];
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus SwhtDenseOracleF64(
            double[] input,
            double[] output,
            int nTotal,
            int blockSize,
            sbyte[] signs,
            IkcIhHdmdMode mode,
            bool normalize)
        {
            if (input == null || output == null || ReferenceEquals(input, output) || !ValidHdmdMode(mode))
                return IkcIhStatus.ErrInvalidArg;
            if (!IsPow2(blockSize)) return IkcIhStatus.ErrNotPow2;
            if (blockSize > (int)MaxBlockSize || nTotal <= 0 || input.Length < nTotal || output.Length < nTotal)
                return IkcIhStatus.ErrBadLength;
            if ((nTotal % blockSize) != 0) return IkcIhStatus.ErrBlockDivisibility;
            if (signs != null && signs.Length < nTotal) return IkcIhStatus.ErrBadLength;

            double maxIn = (double.MaxValue / blockSize) * 0.5;
            for (int i = 0; i < nTotal; i++) {
                if (!IsFiniteF64(input[i])) return IkcIhStatus.ErrNonFinite;
                if (Math.Abs(input[i]) > maxIn) return IkcIhStatus.ErrOverflow;
                if (signs != null && signs[i] != 1 && signs[i] != -1) return IkcIhStatus.ErrInvalidSign;
            }

            bool signBefore = signs != null && mode == IkcIhHdmdMode.FwdSignThenH;
            bool signAfter = signs != null && mode != IkcIhHdmdMode.FwdSignThenH;
            double scale = normalize ? InvSqrtPow2F64(blockSize) : 1.0;

            for (int off = 0; off < nTotal; off += blockSize) {
                for (int row = 0; row < blockSize; row++) {
                    double acc = 0.0;
                    for (int col = 0; col < blockSize; col++) {
                        uint parity = PopcountU32((uint)(row & col)) & 1u;
                        double xval = input[off + col];
                        if (signBefore) xval *= signs[off + col];
                        acc += parity != 0u ? -xval : xval;
                    }
                    double yval = acc * scale;
                    if (signAfter) yval *= signs[off + row];
                    if (!IsFiniteF64(yval)) return IkcIhStatus.ErrOverflow;
                    output[off + row] = yval;
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus HadamardPermuteGdnF64(
            double[] input,
            double[] output,
            int hd,
            int nk,
            int rep)
        {
            if (input == null || output == null || ReferenceEquals(input, output))
                return IkcIhStatus.ErrInvalidArg;
            if (hd <= 0 || nk <= 0 || rep <= 0) return IkcIhStatus.ErrBadLength;
            int tmp, nTotal;
            if (MulOverflowInt(hd, nk, out tmp) || MulOverflowInt(tmp, rep, out nTotal))
                return IkcIhStatus.ErrOverflow;
            if (input.Length < nTotal || output.Length < nTotal) return IkcIhStatus.ErrBadLength;
            for (int i = 0; i < nTotal; i++) {
                if (!IsFiniteF64(input[i])) return IkcIhStatus.ErrNonFinite;
            }
            for (int r = 0; r < rep; r++) {
                for (int k = 0; k < nk; k++) {
                    for (int h = 0; h < hd; h++) {
                        int srcIdx = h + hd * (k + nk * r);
                        int dstIdx = h + hd * (r + rep * k);
                        output[dstIdx] = input[srcIdx];
                    }
                }
            }
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus EnergyF64(double[] x, int n, out double energyOut)
        {
            energyOut = 0.0;
            if (x == null) return IkcIhStatus.ErrInvalidArg;
            if (n <= 0 || x.Length < n) return IkcIhStatus.ErrBadLength;
            double e = 0.0;
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF64(x[i])) return IkcIhStatus.ErrNonFinite;
                double sq = x[i] * x[i];
                if (!IsFiniteF64(sq)) return IkcIhStatus.ErrOverflow;
                e += sq;
                if (!IsFiniteF64(e)) return IkcIhStatus.ErrOverflow;
            }
            energyOut = e;
            return IkcIhStatus.Ok;
        }

        internal static IkcIhStatus FwhtL2ErrorBoundF64(int blockSize, double l2NormX, bool isF32Path, out double boundOut)
        {
            boundOut = 0.0;
            if (blockSize <= 0 || !IsPow2(blockSize) || blockSize > (int)MaxBlockSize)
                return IkcIhStatus.ErrNotPow2;
            if (!IsFiniteF64(l2NormX) || l2NormX < 0.0) return IkcIhStatus.ErrNonFinite;
            int k = Log2Pow2(blockSize);
            double u = isF32Path ? UnitRoundoffF32 : UnitRoundoffF64;
            boundOut = 2.0 * (k + 1) * u * l2NormX;
            return IkcIhStatus.Ok;
        }

        // Instance entry points for ArcaneWorkbenchServices facade
        internal IkcIhStatus DequantizeBlockF64(IkcBlockIq3S block, double[] output)
        {
            if (block == null) return IkcIhStatus.ErrInvalidArg;
            return DequantizeIq3SF64(new[] { block }, output, QkK);
        }

        internal IkcIhStatus VerifyParity(
            float[] candF32,
            double[] refF64,
            int seqLen,
            int nOut,
            int chunkSize,
            IkcIhParityPolicy policy,
            out IkcIhParityStats statsOut)
        {
            return CheckParity(candF32, refF64, seqLen, nOut, chunkSize, policy, out statsOut);
        }

        internal IkcIhStatus CheckPrismMetadata(IkcIhPrismMeta meta)
        {
            return ValidatePrismMeta(meta);
        }

        internal IkcIhStatus ApplyBlockFwhtF64(
            double[] input,
            double[] output,
            int nTotal,
            int blockSize,
            sbyte[] signs,
            IkcIhHdmdMode mode,
            bool normalize = true)
        {
            return FwhtBlockF64(input, output, nTotal, blockSize, signs, mode, normalize);
        }
    }
}
