using System;
using System.Runtime.InteropServices;

namespace ArcaneDesktop
{
    // =========================================================================
    // Seam (arXiv:2612.38215v1) Types & Enums
    // =========================================================================

    internal enum SeamStatus
    {
        Ok = 0,
        ErrNullPtr = -1,
        ErrInvalidArg = -2,
        ErrBufferTooSmall = -3,
        ErrOutOfRange = -4,
        ErrOverflow = -5,
        ErrNonFiniteNaN = -6,
        ErrNonFiniteInf = -7,
        ErrSignedZero = -8,
        ErrSubnormalFtzRisk = -9,
        ErrProofInvalid = -10,
        ErrRootMismatch = -11,
        ErrLowPrecisionRejected = -12,
        ErrSketchCheckRejected = -13
    }

    internal enum SeamFp32Mode : uint
    {
        Canonical = 0u,
        Strict = 1u,
        RawPreserve = 2u
    }

    internal sealed class SeamFp32Stats
    {
        internal int TotalElems { get; set; }
        internal int NanCount { get; set; }
        internal int InfCount { get; set; }
        internal int NegZeroCount { get; set; }
        internal int SubnormalCount { get; set; }
        internal int FirstBadIndex { get; set; }
        internal bool HasBad { get; set; }
    }

    internal sealed class SeamMerkleProof
    {
        internal byte[][] Siblings { get; set; } = new byte[SeamTensorBridgeOracleService.SeamMaxProofDepth][];
        internal byte[] SiblingIsRight { get; set; } = new byte[SeamTensorBridgeOracleService.SeamMaxProofDepth];
        internal int Depth { get; set; }

        internal SeamMerkleProof Clone()
        {
            var copy = new SeamMerkleProof { Depth = Depth };
            for (int i = 0; i < SeamTensorBridgeOracleService.SeamMaxProofDepth; i++) {
                copy.SiblingIsRight[i] = SiblingIsRight[i];
                if (Siblings[i] != null) {
                    copy.Siblings[i] = new byte[Siblings[i].Length];
                    Buffer.BlockCopy(Siblings[i], 0, copy.Siblings[i], 0, Siblings[i].Length);
                }
            }
            return copy;
        }
    }

    internal sealed class SeamDiffResult
    {
        internal bool Found { get; set; }
        internal uint FirstLayer { get; set; }
        internal int FirstLeaf { get; set; }
        internal int FirstElem { get; set; }
        internal uint RefBits { get; set; }
        internal uint CandBits { get; set; }
        internal uint UlpDiff { get; set; }
        internal byte[] RefHash { get; set; } = new byte[SeamTensorBridgeOracleService.SeamHashBytes];
        internal byte[] CandHash { get; set; } = new byte[SeamTensorBridgeOracleService.SeamHashBytes];
    }

    internal sealed class SeamL2Summary
    {
        internal double ResidualSq { get; set; }
        internal double RefNormSq { get; set; }
        internal double MaxAbsDiff { get; set; }
        internal uint MaxUlpDiff { get; set; }
        internal bool WithinRelTol { get; set; }
        internal bool HasNonFinite { get; set; }
    }

    internal sealed class SeamAuditPlan
    {
        internal uint ExecPrecision { get; set; }
        internal uint ReplayPrecision { get; set; }
        internal uint CheckKind { get; set; }
        internal uint NumSegments { get; set; }
        internal bool CommittedBeforeSelect { get; set; }
        internal bool ReplayFromRecordedIn { get; set; }
        internal double RelL2Tolerance { get; set; }
    }

    // =========================================================================
    // TensorBridge (arXiv:2612.39491) + Wave 12 K6 UE8M0 Types & Enums
    // =========================================================================

    internal enum TbStatus
    {
        Ok = 0,
        ErrNullPtr = -1,
        ErrInvalidArg = -2,
        ErrAmbiguousDtype = -3,
        ErrUnknownDtype = -4,
        ErrUnsupportedDtype = -5,
        ErrDialectMismatch = -6,
        ErrVendorMismatch = -7,
        ErrScaleDtypeMismatch = -8,
        ErrBlockSizeMismatch = -9,
        ErrGlobalScaleRule = -10,
        ErrNanCode = -11,
        ErrNanScale = -12,
        ErrInfUnsupported = -13,
        ErrOverflow = -14,
        ErrSignedZero = -15,
        ErrSubnormalFtzRisk = -16,
        ErrFtzDetected = -17,
        ErrInvalidScale = -18,
        ErrBufferTooSmall = -19,
        ErrLayoutUnsupported = -20
    }

    internal enum TbDtype
    {
        Unknown = 0,
        F32 = 1,
        F16 = 2,
        Bf16 = 3,
        Fp8E4M3Fn = 10,
        Fp8E4M3Fnuz = 11,
        Fp8E5M2 = 12,
        Ue8m0 = 20,
        Mxfp4 = 30,
        Mxfp8 = 31,
        Nvfp4 = 32,
        Fp8Ambiguous = 90,
        Fp4Ambiguous = 91
    }

    internal enum TbVendor
    {
        Unknown = 0,
        CpuRef = 1,
        Xe2BmgG21 = 2,
        Xe2BmgG31 = 3,
        Xe3p = 4,
        CudaSm75 = 5,
        CudaSm89 = 6,
        CudaSm90 = 7,
        CudaSm120 = 8,
        RocmRdna4Gfx1200 = 9,
        RocmCdna3Gfx942 = 10,
        Metal = 11
    }

    internal enum TbLayout
    {
        Unknown = 0,
        RowMajor = 1,
        ColMajor = 2,
        MxInterleave128x4 = 3,
        Planar = 4
    }

    internal enum TbFtzPolicy
    {
        PreserveSubnormals = 0,
        FlushDetected = 1,
        Unknown = 2
    }

    internal enum TbConvMode
    {
        Saturate = 0,
        Strict = 1
    }

    internal static class TbConvFlags
    {
        internal const uint None = 0x00u;
        internal const uint AllowCrossDialect = 0x01u;
        internal const uint RejectSubnorm = 0x02u;
        internal const uint RejectNegZero = 0x04u;
        internal const uint EmulateFtz = 0x08u;
        internal const uint AllowSwarEmul = 0x10u;
    }

    internal sealed class TbFp8FormatInfo
    {
        internal TbDtype Dtype { get; set; }
        internal int Bias { get; set; }
        internal uint MaxFiniteF32Bits { get; set; }
        internal uint MinNormalF32Bits { get; set; }
        internal uint MinSubnormF32Bits { get; set; }
        internal byte MaxFiniteCode { get; set; }
        internal byte NanCode0 { get; set; }
        internal byte NanCode1 { get; set; }
        internal byte NumNanCodes { get; set; }
        internal bool HasNegZero { get; set; }
        internal bool HasInf { get; set; }
    }

    internal sealed class TbFormatDesc
    {
        internal TbDtype Dtype { get; set; }
        internal TbDtype ScaleDtype { get; set; } = TbDtype.Unknown;
        internal TbVendor Vendor { get; set; }
        internal TbLayout Layout { get; set; } = TbLayout.RowMajor;
        internal TbFtzPolicy FtzPolicy { get; set; } = TbFtzPolicy.PreserveSubnormals;
        internal uint BlockSize { get; set; }
        internal bool HasGlobalScale { get; set; }
        internal bool AllowSwarEmul { get; set; }
    }

    internal sealed class TbConvStats
    {
        internal ulong TotalElems { get; set; }
        internal ulong ExactCount { get; set; }
        internal ulong RoundedCount { get; set; }
        internal ulong NanCount { get; set; }
        internal ulong InfCount { get; set; }
        internal ulong OverflowSatCount { get; set; }
        internal ulong UnderflowZeroCount { get; set; }
        internal ulong SubnormalInCount { get; set; }
        internal ulong SubnormalOutCount { get; set; }
        internal ulong NegZeroFoldedCount { get; set; }
        internal ulong FtzSubnormalFlushedCount { get; set; }
        internal bool FtzDetected { get; set; }
    }

    internal sealed class TbFoldedScale
    {
        internal int UnbiasedExp { get; set; }
        internal uint ScaleDirectBits { get; set; }
        internal uint ScaleS1Bits { get; set; }
        internal uint ScaleS2Bits { get; set; }
        internal byte E8m0 { get; set; }
        internal byte BiasFold { get; set; }
        internal bool DirectValid { get; set; }
        internal bool RequiresSplitScale { get; set; }
        internal bool IsNaN { get; set; }
    }

    internal sealed class TbFp8ConvertResult
    {
        internal TbStatus Status { get; set; }
        internal byte OutputCode { get; set; }
        internal TbConvStats Stats { get; set; } = new TbConvStats();
    }

    internal sealed class TbFoldedScaleResult
    {
        internal TbStatus Status { get; set; }
        internal TbFoldedScale Scale { get; set; }
    }

    // Pure C# 7.3 bit-exact port of ikc_seam_merkle.h + ikc_tensorbridge_fp8.h.
    internal static class SeamTensorBridgeOracleService
    {
        // Seam constants
        internal const int SeamHashBytes = 32;
        internal const int SeamSha256BlockBytes = 64;
        internal const int SeamMaxProofDepth = 64;

        internal const byte SeamDomainLeaf = 0x00;
        internal const byte SeamDomainNode = 0x01;
        internal const byte SeamDomainManifest = 0x02;

        internal const uint SeamF32SignMask = 0x80000000u;
        internal const uint SeamF32ExpMask = 0x7F800000u;
        internal const uint SeamF32MantMask = 0x007FFFFFu;
        internal const uint SeamF32PosZero = 0x00000000u;
        internal const uint SeamF32NegZero = 0x80000000u;
        internal const uint SeamF32PosInf = 0x7F800000u;
        internal const uint SeamF32NegInf = 0xFF800000u;
        internal const uint SeamF32CanonQNaN = 0x7FC00000u;

        internal const int SeamDefaultLeafElems = 16;
        internal const uint SeamFlagNone = 0x00u;
        internal const uint SeamFlagRejectSubnormal = 0x01u;

        internal const uint SeamPrecUnknown = 0u;
        internal const uint SeamPrecFp32 = 1u;
        internal const uint SeamPrecBf16 = 2u;
        internal const uint SeamPrecFp16 = 3u;
        internal const uint SeamPrecMixed = 4u;

        internal const uint SeamCheckUnknown = 0u;
        internal const uint SeamCheckFullActivation = 1u;
        internal const uint SeamCheckSketchCoords = 2u;
        internal const uint SeamCheckSketchProjection = 3u;
        internal const uint SeamCheckSketchCombined = 4u;

        // TensorBridge & K6 constants
        internal const int TbMxfp4BlockElems = 32;
        internal const int TbMxfp4BlockBytes = 17;
        internal const int TbMxfp8BlockElems = 32;
        internal const int TbMxfp8BlockBytes = 33;
        internal const int TbNvfp4BlockElems = 16;
        internal const int TbNvfp4BlockBytes = 9;

        internal const ushort TbFp16QNaN = 0x7E00;
        internal const ushort TbFp16PosInf = 0x7C00;
        internal const ushort TbFp16NegInf = 0xFC00;
        internal const ushort TbFp16SubnormHalf = 0x0200;

        internal const uint TbFp32QNaN = 0x7FC00000u;
        internal const uint TbFp32PosInf = 0x7F800000u;
        internal const uint TbFp32NegInf = 0xFF800000u;
        internal const uint TbFp32MinSubnorm = 0x00000001u;

        internal const int TbE4M3FnBias = 7;
        internal const byte TbE4M3FnMaxCode = 0x7E;
        internal const byte TbE4M3FnNaNPos = 0x7F;
        internal const byte TbE4M3FnNaNNeg = 0xFF;
        internal const byte TbE4M3FnNegZero = 0x80;

        internal const int TbE4M3FnuzBias = 8;
        internal const byte TbE4M3FnuzMaxCode = 0x7F;
        internal const byte TbE4M3FnuzNaN = 0x80;

        internal const int TbUe8m0Bias = 127;
        internal const byte TbUe8m0NaN = 0xFF;
        internal const byte Ue8m0E2m1Fp16BiasFold = 14;
        internal const byte Ue8m0E2m1Fp32BiasFold = 126;
        internal const byte Ue8m0E4m3FnFp16BiasFold = 8;
        internal const byte Ue8m0E4m3FnFp32BiasFold = 120;
        internal const byte Ue8m0E2m1Fp32SplitMin = 129;
        internal const byte Ue8m0E2m1Fp16SplitMin = 241;

        internal const byte TbFpmaScalePrefoldDelta = 0x1C;
        internal const byte TbFpmaScaleMinRaw = 0x1C;
        internal const byte TbFpmaScaleMaxRaw = 0x7E;
        internal const byte TbFpmaScaleMaxPrefolded = 0x62;
        internal const float TbFpmaGlobalScaleFactor = 6.0f;

        [StructLayout(LayoutKind.Explicit)]
        struct FloatBitsUnion
        {
            [FieldOffset(0)] internal float F;
            [FieldOffset(0)] internal uint U;
        }

        internal static uint F32ToBits(float v)
        {
            var u = new FloatBitsUnion { F = v };
            return u.U;
        }

        internal static float BitsToF32(uint bits)
        {
            var u = new FloatBitsUnion { U = bits };
            return u.F;
        }

        // =====================================================================
        // Pure C# FIPS 180-4 SHA-256 (matching seam_sha256_*)
        // =====================================================================

        internal sealed class SeamSha256Context
        {
            internal readonly uint[] State = new uint[8];
            internal ulong BitLen;
            internal readonly byte[] Block = new byte[SeamSha256BlockBytes];
            internal int BlockUsed;
            internal bool Overflow;
        }

        static readonly uint[] Sha256K = {
            0x428a2f98u, 0x71374491u, 0xb5c0fbcfu, 0xe9b5dba5u,
            0x3956c25bu, 0x59f111f1u, 0x923f82a4u, 0xab1c5ed5u,
            0xd807aa98u, 0x12835b01u, 0x243185beu, 0x550c7dc3u,
            0x72be5d74u, 0x80deb1feu, 0x9bdc06a7u, 0xc19bf174u,
            0xe49b69c1u, 0xefbe4786u, 0x0fc19dc6u, 0x240ca1ccu,
            0x2de92c6fu, 0x4a7484aau, 0x5cb0a9dcu, 0x76f988dau,
            0x983e5152u, 0xa831c66du, 0xb00327c8u, 0xbf597fc7u,
            0xc6e00bf3u, 0xd5a79147u, 0x06ca6351u, 0x14292967u,
            0x27b70a85u, 0x2e1b2138u, 0x4d2c6dfcu, 0x53380d13u,
            0x650a7354u, 0x766a0abbu, 0x81c2c92eu, 0x92722c85u,
            0xa2bfe8a1u, 0xa81a664bu, 0xc24b8b70u, 0xc76c51a3u,
            0xd192e819u, 0xd6990624u, 0xf40e3585u, 0x106aa070u,
            0x19a4c116u, 0x1e376c08u, 0x2748774cu, 0x34b0bcb5u,
            0x391c0cb3u, 0x4ed8aa4au, 0x5b9cca4fu, 0x682e6ff3u,
            0x748f82eeu, 0x78a5636fu, 0x84c87814u, 0x8cc70208u,
            0x90befffau, 0xa4506cebu, 0xbef9a3f7u, 0xc67178f2u
        };

        static uint Rotr32(uint x, int n) => (x >> n) | (x << (32 - n));

        static void StoreBe32(byte[] dst, int offset, uint v)
        {
            dst[offset] = (byte)((v >> 24) & 0xFFu);
            dst[offset + 1] = (byte)((v >> 16) & 0xFFu);
            dst[offset + 2] = (byte)((v >> 8) & 0xFFu);
            dst[offset + 3] = (byte)(v & 0xFFu);
        }

        static void StoreBe64(byte[] dst, int offset, ulong v)
        {
            dst[offset] = (byte)((v >> 56) & 0xFFu);
            dst[offset + 1] = (byte)((v >> 48) & 0xFFu);
            dst[offset + 2] = (byte)((v >> 40) & 0xFFu);
            dst[offset + 3] = (byte)((v >> 32) & 0xFFu);
            dst[offset + 4] = (byte)((v >> 24) & 0xFFu);
            dst[offset + 5] = (byte)((v >> 16) & 0xFFu);
            dst[offset + 6] = (byte)((v >> 8) & 0xFFu);
            dst[offset + 7] = (byte)(v & 0xFFu);
        }

        static void StoreLe32(byte[] dst, int offset, uint v)
        {
            dst[offset] = (byte)(v & 0xFFu);
            dst[offset + 1] = (byte)((v >> 8) & 0xFFu);
            dst[offset + 2] = (byte)((v >> 16) & 0xFFu);
            dst[offset + 3] = (byte)((v >> 24) & 0xFFu);
        }

        static void StoreLe64(byte[] dst, int offset, ulong v)
        {
            dst[offset] = (byte)(v & 0xFFu);
            dst[offset + 1] = (byte)((v >> 8) & 0xFFu);
            dst[offset + 2] = (byte)((v >> 16) & 0xFFu);
            dst[offset + 3] = (byte)((v >> 24) & 0xFFu);
            dst[offset + 4] = (byte)((v >> 32) & 0xFFu);
            dst[offset + 5] = (byte)((v >> 40) & 0xFFu);
            dst[offset + 6] = (byte)((v >> 48) & 0xFFu);
            dst[offset + 7] = (byte)((v >> 56) & 0xFFu);
        }

        static uint LoadBe32(byte[] src, int offset)
        {
            return ((uint)src[offset] << 24) |
                   ((uint)src[offset + 1] << 16) |
                   ((uint)src[offset + 2] << 8) |
                   src[offset + 3];
        }

        static void Sha256Transform(SeamSha256Context ctx, byte[] blk, int blkOffset)
        {
            uint[] w = new uint[64];
            for (int i = 0; i < 16; i++)
                w[i] = LoadBe32(blk, blkOffset + i * 4);
            for (int i = 16; i < 64; i++) {
                uint s0 = Rotr32(w[i - 15], 7) ^ Rotr32(w[i - 15], 18) ^ (w[i - 15] >> 3);
                uint s1 = Rotr32(w[i - 2], 17) ^ Rotr32(w[i - 2], 19) ^ (w[i - 2] >> 10);
                w[i] = unchecked(w[i - 16] + s0 + w[i - 7] + s1);
            }

            uint a = ctx.State[0];
            uint b = ctx.State[1];
            uint c = ctx.State[2];
            uint d = ctx.State[3];
            uint e = ctx.State[4];
            uint f = ctx.State[5];
            uint g = ctx.State[6];
            uint h = ctx.State[7];

            for (int i = 0; i < 64; i++) {
                uint bigS1 = Rotr32(e, 6) ^ Rotr32(e, 11) ^ Rotr32(e, 25);
                uint ch = (e & f) ^ ((~e) & g);
                uint temp1 = unchecked(h + bigS1 + ch + Sha256K[i] + w[i]);
                uint bigS0 = Rotr32(a, 2) ^ Rotr32(a, 13) ^ Rotr32(a, 22);
                uint maj = (a & b) ^ (a & c) ^ (b & c);
                uint temp2 = unchecked(bigS0 + maj);

                h = g;
                g = f;
                f = e;
                e = unchecked(d + temp1);
                d = c;
                c = b;
                b = a;
                a = unchecked(temp1 + temp2);
            }

            ctx.State[0] = unchecked(ctx.State[0] + a);
            ctx.State[1] = unchecked(ctx.State[1] + b);
            ctx.State[2] = unchecked(ctx.State[2] + c);
            ctx.State[3] = unchecked(ctx.State[3] + d);
            ctx.State[4] = unchecked(ctx.State[4] + e);
            ctx.State[5] = unchecked(ctx.State[5] + f);
            ctx.State[6] = unchecked(ctx.State[6] + g);
            ctx.State[7] = unchecked(ctx.State[7] + h);
        }

        static void AddBits(SeamSha256Context ctx, ulong addBits)
        {
            if (ulong.MaxValue - ctx.BitLen < addBits) ctx.Overflow = true;
            else ctx.BitLen += addBits;
        }

        internal static SeamStatus Sha256Init(SeamSha256Context ctx)
        {
            if (ctx == null) return SeamStatus.ErrNullPtr;
            ctx.State[0] = 0x6a09e667u;
            ctx.State[1] = 0xbb67ae85u;
            ctx.State[2] = 0x3c6ef372u;
            ctx.State[3] = 0xa54ff53au;
            ctx.State[4] = 0x510e527fu;
            ctx.State[5] = 0x9b05688cu;
            ctx.State[6] = 0x1f83d9abu;
            ctx.State[7] = 0x5be0cd19u;
            ctx.BitLen = 0ul;
            ctx.BlockUsed = 0;
            ctx.Overflow = false;
            Array.Clear(ctx.Block, 0, ctx.Block.Length);
            return SeamStatus.Ok;
        }

        internal static SeamStatus Sha256Update(SeamSha256Context ctx, byte[] data, int offset, int len)
        {
            if (ctx == null) return SeamStatus.ErrNullPtr;
            if (ctx.BlockUsed < 0 || ctx.BlockUsed >= SeamSha256BlockBytes || offset < 0 || len < 0)
                return SeamStatus.ErrInvalidArg;
            if (len == 0) return SeamStatus.Ok;
            if (data == null) return SeamStatus.ErrNullPtr;
            if (offset > data.Length - len) return SeamStatus.ErrOutOfRange;

            int pos = 0;
            if (ctx.BlockUsed > 0) {
                int need = SeamSha256BlockBytes - ctx.BlockUsed;
                if (len < need) {
                    Buffer.BlockCopy(data, offset, ctx.Block, ctx.BlockUsed, len);
                    ctx.BlockUsed += len;
                    return SeamStatus.Ok;
                }
                Buffer.BlockCopy(data, offset, ctx.Block, ctx.BlockUsed, need);
                Sha256Transform(ctx, ctx.Block, 0);
                AddBits(ctx, 512ul);
                ctx.BlockUsed = 0;
                pos = need;
            }

            while (len - pos >= SeamSha256BlockBytes) {
                Sha256Transform(ctx, data, offset + pos);
                AddBits(ctx, 512ul);
                pos += SeamSha256BlockBytes;
            }

            if (pos < len) {
                int rem = len - pos;
                Buffer.BlockCopy(data, offset + pos, ctx.Block, 0, rem);
                ctx.BlockUsed = rem;
            }

            return ctx.Overflow ? SeamStatus.ErrOverflow : SeamStatus.Ok;
        }

        internal static SeamStatus Sha256Final(SeamSha256Context ctx, byte[] outDigest)
        {
            if (ctx == null || outDigest == null) return SeamStatus.ErrNullPtr;
            if (outDigest.Length < SeamHashBytes) return SeamStatus.ErrBufferTooSmall;
            if (ctx.BlockUsed < 0 || ctx.BlockUsed >= SeamSha256BlockBytes) return SeamStatus.ErrInvalidArg;

            AddBits(ctx, (ulong)ctx.BlockUsed * 8ul);
            if (ctx.Overflow) return SeamStatus.ErrOverflow;

            ctx.Block[ctx.BlockUsed++] = 0x80;
            if (ctx.BlockUsed > 56) {
                Array.Clear(ctx.Block, ctx.BlockUsed, SeamSha256BlockBytes - ctx.BlockUsed);
                Sha256Transform(ctx, ctx.Block, 0);
                ctx.BlockUsed = 0;
            }
            Array.Clear(ctx.Block, ctx.BlockUsed, 56 - ctx.BlockUsed);
            StoreBe64(ctx.Block, 56, ctx.BitLen);
            Sha256Transform(ctx, ctx.Block, 0);

            for (int i = 0; i < 8; i++)
                StoreBe32(outDigest, i * 4, ctx.State[i]);
            return SeamStatus.Ok;
        }

        internal static SeamStatus Sha256Oneshot(byte[] data, int len, byte[] outDigest)
        {
            if (outDigest == null) return SeamStatus.ErrNullPtr;
            if (outDigest.Length < SeamHashBytes) return SeamStatus.ErrBufferTooSmall;
            if (len < 0) return SeamStatus.ErrInvalidArg;
            if (len > 0 && data == null) return SeamStatus.ErrNullPtr;
            var ctx = new SeamSha256Context();
            SeamStatus st = Sha256Init(ctx);
            if (st != SeamStatus.Ok) return st;
            st = Sha256Update(ctx, data, 0, len);
            if (st != SeamStatus.Ok) return st;
            return Sha256Final(ctx, outDigest);
        }

        // =====================================================================
        // Seam (arXiv:2612.38215v1) FP32 Merkle Determinism & Audit
        // =====================================================================

        internal static string SeamStatusStr(SeamStatus st)
        {
            switch (st) {
                case SeamStatus.Ok: return "SEAM_OK";
                case SeamStatus.ErrNullPtr: return "SEAM_ERR_NULL_PTR";
                case SeamStatus.ErrInvalidArg: return "SEAM_ERR_INVALID_ARG";
                case SeamStatus.ErrBufferTooSmall: return "SEAM_ERR_BUFFER_TOO_SMALL";
                case SeamStatus.ErrOutOfRange: return "SEAM_ERR_OUT_OF_RANGE";
                case SeamStatus.ErrOverflow: return "SEAM_ERR_OVERFLOW";
                case SeamStatus.ErrNonFiniteNaN: return "SEAM_ERR_NONFINITE_NAN";
                case SeamStatus.ErrNonFiniteInf: return "SEAM_ERR_NONFINITE_INF";
                case SeamStatus.ErrSignedZero: return "SEAM_ERR_SIGNED_ZERO";
                case SeamStatus.ErrSubnormalFtzRisk: return "SEAM_ERR_SUBNORMAL_FTZ_RISK";
                case SeamStatus.ErrProofInvalid: return "SEAM_ERR_PROOF_INVALID";
                case SeamStatus.ErrRootMismatch: return "SEAM_ERR_ROOT_MISMATCH";
                case SeamStatus.ErrLowPrecisionRejected: return "SEAM_ERR_LOW_PRECISION_REJECTED";
                case SeamStatus.ErrSketchCheckRejected: return "SEAM_ERR_SKETCH_CHECK_REJECTED";
                default: return "SEAM_ERR_UNKNOWN";
            }
        }

        internal static bool HashEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length < SeamHashBytes || b.Length < SeamHashBytes)
                return false;
            int diff = 0;
            for (int i = 0; i < SeamHashBytes; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        internal static bool SeamIsNanBits(uint bits)
        {
            return (bits & SeamF32ExpMask) == SeamF32ExpMask && (bits & SeamF32MantMask) != 0u;
        }

        internal static bool SeamIsInfBits(uint bits)
        {
            return (bits & 0x7FFFFFFFu) == SeamF32PosInf;
        }

        internal static bool SeamIsNegZeroBits(uint bits)
        {
            return bits == SeamF32NegZero;
        }

        internal static bool SeamIsSubnormalBits(uint bits)
        {
            return (bits & SeamF32ExpMask) == 0u && (bits & SeamF32MantMask) != 0u;
        }

        static uint SeamFp32ToOrdered(uint bits)
        {
            if ((bits & SeamF32SignMask) != 0u) return unchecked((~bits) + 1u);
            return unchecked(bits + 0x80000000u);
        }

        internal static uint SeamUlpDiffBits(uint aBits, uint bBits)
        {
            if (SeamIsNanBits(aBits) || SeamIsNanBits(bBits)) return uint.MaxValue;
            if ((SeamIsInfBits(aBits) || SeamIsInfBits(bBits)) && aBits != bBits) return uint.MaxValue;
            if ((aBits & 0x7FFFFFFFu) == 0u && (bBits & 0x7FFFFFFFu) == 0u) return 0u;
            uint oa = SeamFp32ToOrdered(aBits);
            uint ob = SeamFp32ToOrdered(bBits);
            return oa >= ob ? oa - ob : ob - oa;
        }

        static bool IsValidSeamMode(SeamFp32Mode mode)
        {
            return mode == SeamFp32Mode.Canonical ||
                   mode == SeamFp32Mode.Strict ||
                   mode == SeamFp32Mode.RawPreserve;
        }

        internal static SeamStatus SeamNormalizeBits(uint rawBits, SeamFp32Mode mode, uint flags, out uint outBits)
        {
            outBits = 0u;
            if (!IsValidSeamMode(mode)) return SeamStatus.ErrInvalidArg;
            if ((flags & ~SeamFlagRejectSubnormal) != 0u) return SeamStatus.ErrInvalidArg;

            if ((flags & SeamFlagRejectSubnormal) != 0u && SeamIsSubnormalBits(rawBits))
                return SeamStatus.ErrSubnormalFtzRisk;

            if (mode == SeamFp32Mode.RawPreserve) {
                outBits = rawBits;
                return SeamStatus.Ok;
            }
            if (SeamIsNanBits(rawBits)) {
                if (mode == SeamFp32Mode.Strict) return SeamStatus.ErrNonFiniteNaN;
                outBits = SeamF32CanonQNaN;
                return SeamStatus.Ok;
            }
            if (SeamIsInfBits(rawBits)) {
                if (mode == SeamFp32Mode.Strict) return SeamStatus.ErrNonFiniteInf;
                outBits = rawBits;
                return SeamStatus.Ok;
            }
            if (SeamIsNegZeroBits(rawBits)) {
                if (mode == SeamFp32Mode.Strict) return SeamStatus.ErrSignedZero;
                outBits = SeamF32PosZero;
                return SeamStatus.Ok;
            }
            outBits = rawBits;
            return SeamStatus.Ok;
        }

        static void AccumRawStats(SeamFp32Stats st, uint rawBits, int idx, SeamStatus elemStatus)
        {
            if (SeamIsNanBits(rawBits)) st.NanCount++;
            else if (SeamIsInfBits(rawBits)) st.InfCount++;
            else if (SeamIsNegZeroBits(rawBits)) st.NegZeroCount++;
            else if (SeamIsSubnormalBits(rawBits)) st.SubnormalCount++;
            if (elemStatus != SeamStatus.Ok && !st.HasBad) {
                st.HasBad = true;
                st.FirstBadIndex = idx;
            }
        }

        internal static SeamStatus SeamNormalizeArrayBits(
            uint[] rawBits,
            SeamFp32Mode mode,
            uint flags,
            uint[] outBits,
            out SeamFp32Stats outStats)
        {
            outStats = null;
            if (rawBits == null) return SeamStatus.ErrNullPtr;
            if (!IsValidSeamMode(mode) || (flags & ~SeamFlagRejectSubnormal) != 0u) return SeamStatus.ErrInvalidArg;
            if (outBits != null && outBits.Length < rawBits.Length) return SeamStatus.ErrBufferTooSmall;

            var stats = new SeamFp32Stats { TotalElems = rawBits.Length };
            SeamStatus firstErr = SeamStatus.Ok;
            for (int i = 0; i < rawBits.Length; i++) {
                uint norm;
                SeamStatus st = SeamNormalizeBits(rawBits[i], mode, flags, out norm);
                AccumRawStats(stats, rawBits[i], i, st);
                if (st != SeamStatus.Ok && firstErr == SeamStatus.Ok) firstErr = st;
            }
            outStats = stats;
            if (firstErr != SeamStatus.Ok) return firstErr;
            if (outBits != null) {
                for (int i = 0; i < rawBits.Length; i++) {
                    uint norm;
                    SeamNormalizeBits(rawBits[i], mode, flags, out norm);
                    outBits[i] = norm;
                }
            }
            return SeamStatus.Ok;
        }

        internal static SeamStatus SeamCompareL2Bits(
            uint[] refBits,
            uint[] candBits,
            int count,
            double relL2Tol,
            out SeamL2Summary outSummary)
        {
            outSummary = null;
            if (count < 0) return SeamStatus.ErrInvalidArg;
            if (count > 0 && (refBits == null || candBits == null)) return SeamStatus.ErrNullPtr;
            if (count > 0 && (refBits.Length < count || candBits.Length < count)) return SeamStatus.ErrBufferTooSmall;
            if (!(relL2Tol >= 0.0)) return SeamStatus.ErrInvalidArg;

            var sum = new SeamL2Summary();
            for (int i = 0; i < count; i++) {
                uint rb = refBits[i];
                uint cb = candBits[i];
                uint ulp = SeamUlpDiffBits(rb, cb);
                if (ulp > sum.MaxUlpDiff) sum.MaxUlpDiff = ulp;
                if (SeamIsNanBits(rb) || SeamIsNanBits(cb) || SeamIsInfBits(rb) || SeamIsInfBits(cb)) {
                    sum.HasNonFinite = true;
                } else {
                    double rv = BitsToF32(rb);
                    double cv = BitsToF32(cb);
                    double d = cv - rv;
                    double ad = d < 0.0 ? -d : d;
                    if (ad > sum.MaxAbsDiff) sum.MaxAbsDiff = ad;
                    sum.ResidualSq += d * d;
                    sum.RefNormSq += rv * rv;
                }
            }
            if (!sum.HasNonFinite) {
                double rhs = (relL2Tol * relL2Tol) * sum.RefNormSq;
                sum.WithinRelTol = sum.RefNormSq == 0.0 ? sum.ResidualSq == 0.0 : sum.ResidualSq <= rhs;
            }
            outSummary = sum;
            return SeamStatus.Ok;
        }

        internal static SeamStatus ValidateAuditPlan(SeamAuditPlan plan)
        {
            if (plan == null) return SeamStatus.ErrNullPtr;
            if (plan.NumSegments == 0u || !plan.CommittedBeforeSelect || !plan.ReplayFromRecordedIn ||
                !(plan.RelL2Tolerance >= 0.0)) {
                return SeamStatus.ErrInvalidArg;
            }
            if (plan.CheckKind != SeamCheckFullActivation) return SeamStatus.ErrSketchCheckRejected;
            if (plan.ExecPrecision != SeamPrecFp32 || plan.ReplayPrecision != SeamPrecFp32)
                return SeamStatus.ErrLowPrecisionRejected;
            return SeamStatus.Ok;
        }

        internal static SeamStatus SeamLeafCount(int totalElems, int leafElems, out int outLeafCount)
        {
            outLeafCount = 0;
            if (totalElems <= 0 || leafElems <= 0) return SeamStatus.ErrInvalidArg;
            int q = totalElems / leafElems;
            int r = totalElems % leafElems;
            if (r != 0) {
                if (q == int.MaxValue) return SeamStatus.ErrOverflow;
                q++;
            }
            outLeafCount = q;
            return SeamStatus.Ok;
        }

        internal static SeamStatus HashFp32LeafBits(
            uint[] elemsBits,
            int startOffset,
            int elemCount,
            ulong leafIndex,
            SeamFp32Mode mode,
            uint flags,
            out byte[] outHash)
        {
            outHash = null;
            if (elemsBits == null) return SeamStatus.ErrNullPtr;
            if (startOffset < 0 || elemCount <= 0 || !IsValidSeamMode(mode) || (flags & ~SeamFlagRejectSubnormal) != 0u)
                return SeamStatus.ErrInvalidArg;
            if (startOffset > elemsBits.Length - elemCount) return SeamStatus.ErrOutOfRange;

            var ctx = new SeamSha256Context();
            SeamStatus st = Sha256Init(ctx);
            if (st != SeamStatus.Ok) return st;

            byte[] hdr = new byte[17];
            hdr[0] = SeamDomainLeaf;
            StoreLe64(hdr, 1, leafIndex);
            StoreLe32(hdr, 9, (uint)elemCount);
            StoreLe32(hdr, 13, (uint)mode);
            st = Sha256Update(ctx, hdr, 0, hdr.Length);
            if (st != SeamStatus.Ok) return st;

            byte[] le4 = new byte[4];
            for (int i = 0; i < elemCount; i++) {
                uint norm;
                st = SeamNormalizeBits(elemsBits[startOffset + i], mode, flags, out norm);
                if (st != SeamStatus.Ok) return st;
                StoreLe32(le4, 0, norm);
                st = Sha256Update(ctx, le4, 0, 4);
                if (st != SeamStatus.Ok) return st;
            }

            byte[] digest = new byte[SeamHashBytes];
            st = Sha256Final(ctx, digest);
            if (st != SeamStatus.Ok) return st;
            outHash = digest;
            return SeamStatus.Ok;
        }

        internal static SeamStatus HashNode(byte[] left, byte[] right, out byte[] outParent)
        {
            outParent = null;
            if (left == null || right == null) return SeamStatus.ErrNullPtr;
            if (left.Length < SeamHashBytes || right.Length < SeamHashBytes) return SeamStatus.ErrBufferTooSmall;
            byte[] buf = new byte[1 + 2 * SeamHashBytes];
            buf[0] = SeamDomainNode;
            Buffer.BlockCopy(left, 0, buf, 1, SeamHashBytes);
            Buffer.BlockCopy(right, 0, buf, 1 + SeamHashBytes, SeamHashBytes);
            byte[] parent = new byte[SeamHashBytes];
            SeamStatus st = Sha256Oneshot(buf, buf.Length, parent);
            if (st != SeamStatus.Ok) return st;
            outParent = parent;
            return SeamStatus.Ok;
        }

        static SeamStatus ReduceInPlace(
            byte[][] work,
            int leafCount,
            bool trackProof,
            int targetIdx,
            SeamMerkleProof outProof,
            out byte[] outRoot)
        {
            outRoot = null;
            int levelLen = leafCount;
            int curIdx = targetIdx;
            int depth = 0;

            while (levelLen > 1) {
                if (trackProof) {
                    if ((curIdx & 1) == 0) {
                        if (curIdx + 1 < levelLen) {
                            if (depth >= SeamMaxProofDepth) return SeamStatus.ErrOverflow;
                            byte[] sib = new byte[SeamHashBytes];
                            Buffer.BlockCopy(work[curIdx + 1], 0, sib, 0, SeamHashBytes);
                            outProof.Siblings[depth] = sib;
                            outProof.SiblingIsRight[depth] = 1;
                            depth++;
                        }
                    } else {
                        if (depth >= SeamMaxProofDepth) return SeamStatus.ErrOverflow;
                        byte[] sib = new byte[SeamHashBytes];
                        Buffer.BlockCopy(work[curIdx - 1], 0, sib, 0, SeamHashBytes);
                        outProof.Siblings[depth] = sib;
                        outProof.SiblingIsRight[depth] = 0;
                        depth++;
                    }
                    curIdx >>= 1;
                }

                int nextLen = 0;
                for (int i = 0; i < levelLen; i += 2) {
                    if (i + 1 < levelLen) {
                        byte[] parent;
                        SeamStatus st = HashNode(work[i], work[i + 1], out parent);
                        if (st != SeamStatus.Ok) return st;
                        work[nextLen] = parent;
                    } else {
                        // Promote odd trailing node directly (no CVE-2012-2459 duplication).
                        byte[] promoted = new byte[SeamHashBytes];
                        Buffer.BlockCopy(work[i], 0, promoted, 0, SeamHashBytes);
                        work[nextLen] = promoted;
                    }
                    nextLen++;
                }
                levelLen = nextLen;
            }

            if (trackProof) outProof.Depth = depth;
            outRoot = new byte[SeamHashBytes];
            Buffer.BlockCopy(work[0], 0, outRoot, 0, SeamHashBytes);
            return SeamStatus.Ok;
        }

        internal static SeamStatus RootFromLeaves(byte[][] leaves, int leafCount, out byte[] outRoot)
        {
            outRoot = null;
            if (leaves == null) return SeamStatus.ErrNullPtr;
            if (leafCount <= 0) return SeamStatus.ErrInvalidArg;
            if (leaves.Length < leafCount) return SeamStatus.ErrBufferTooSmall;
            byte[][] work = new byte[leafCount][];
            for (int i = 0; i < leafCount; i++) {
                if (leaves[i] == null || leaves[i].Length < SeamHashBytes) return SeamStatus.ErrNullPtr;
                work[i] = new byte[SeamHashBytes];
                Buffer.BlockCopy(leaves[i], 0, work[i], 0, SeamHashBytes);
            }
            return ReduceInPlace(work, leafCount, false, 0, null, out outRoot);
        }

        internal static SeamStatus ProveFromLeaves(
            byte[][] leaves,
            int leafCount,
            int leafIndex,
            out SeamMerkleProof outProof,
            out byte[] outRoot)
        {
            outProof = null;
            outRoot = null;
            if (leaves == null) return SeamStatus.ErrNullPtr;
            if (leafCount <= 0) return SeamStatus.ErrInvalidArg;
            if (leafIndex < 0 || leafIndex >= leafCount) return SeamStatus.ErrOutOfRange;
            if (leaves.Length < leafCount) return SeamStatus.ErrBufferTooSmall;

            byte[][] work = new byte[leafCount][];
            for (int i = 0; i < leafCount; i++) {
                if (leaves[i] == null || leaves[i].Length < SeamHashBytes) return SeamStatus.ErrNullPtr;
                work[i] = new byte[SeamHashBytes];
                Buffer.BlockCopy(leaves[i], 0, work[i], 0, SeamHashBytes);
            }
            var proof = new SeamMerkleProof();
            SeamStatus st = ReduceInPlace(work, leafCount, true, leafIndex, proof, out outRoot);
            if (st != SeamStatus.Ok) return st;
            outProof = proof;
            return SeamStatus.Ok;
        }

        internal static SeamStatus BindTreeRoot(
            byte[] treeRoot,
            ulong leafCount,
            ulong totalElems,
            uint modeTag,
            out byte[] outBoundRoot)
        {
            outBoundRoot = null;
            if (treeRoot == null) return SeamStatus.ErrNullPtr;
            if (treeRoot.Length < SeamHashBytes) return SeamStatus.ErrBufferTooSmall;
            if (leafCount == 0ul || totalElems == 0ul) return SeamStatus.ErrInvalidArg;

            byte[] buf = new byte[1 + SeamHashBytes + 8 + 8 + 4];
            buf[0] = SeamDomainManifest;
            Buffer.BlockCopy(treeRoot, 0, buf, 1, SeamHashBytes);
            StoreLe64(buf, 1 + SeamHashBytes, leafCount);
            StoreLe64(buf, 1 + SeamHashBytes + 8, totalElems);
            StoreLe32(buf, 1 + SeamHashBytes + 16, modeTag);
            byte[] bound = new byte[SeamHashBytes];
            SeamStatus st = Sha256Oneshot(buf, buf.Length, bound);
            if (st != SeamStatus.Ok) return st;
            outBoundRoot = bound;
            return SeamStatus.Ok;
        }

        internal static SeamStatus VerifyProof(
            byte[] leafHash,
            int leafIndex,
            int leafCount,
            SeamMerkleProof proof,
            byte[] expectedRoot)
        {
            if (leafHash == null || proof == null || expectedRoot == null) return SeamStatus.ErrNullPtr;
            if (leafHash.Length < SeamHashBytes || expectedRoot.Length < SeamHashBytes) return SeamStatus.ErrBufferTooSmall;
            if (leafCount <= 0) return SeamStatus.ErrInvalidArg;
            if (leafIndex < 0 || leafIndex >= leafCount) return SeamStatus.ErrOutOfRange;
            if (proof.Depth < 0 || proof.Depth > SeamMaxProofDepth) return SeamStatus.ErrProofInvalid;
            if (proof.Siblings == null || proof.SiblingIsRight == null ||
                proof.Siblings.Length < proof.Depth || proof.SiblingIsRight.Length < proof.Depth)
                return SeamStatus.ErrProofInvalid;

            byte[] cur = new byte[SeamHashBytes];
            Buffer.BlockCopy(leafHash, 0, cur, 0, SeamHashBytes);
            int levelLen = leafCount;
            int idx = leafIndex;
            int step = 0;

            while (levelLen > 1) {
                if ((idx & 1) == 0) {
                    if (idx + 1 < levelLen) {
                        if (step >= proof.Depth || proof.SiblingIsRight[step] != 1 || proof.Siblings[step] == null)
                            return SeamStatus.ErrProofInvalid;
                        byte[] next;
                        SeamStatus st = HashNode(cur, proof.Siblings[step], out next);
                        if (st != SeamStatus.Ok) return st;
                        cur = next;
                        step++;
                    }
                } else {
                    if (step >= proof.Depth || proof.SiblingIsRight[step] != 0 || proof.Siblings[step] == null)
                        return SeamStatus.ErrProofInvalid;
                    byte[] next;
                    SeamStatus st = HashNode(proof.Siblings[step], cur, out next);
                    if (st != SeamStatus.Ok) return st;
                    cur = next;
                    step++;
                }
                idx >>= 1;
                levelLen = (levelLen >> 1) + (levelLen & 1);
            }

            if (step != proof.Depth) return SeamStatus.ErrProofInvalid;
            return HashEqual(cur, expectedRoot) ? SeamStatus.Ok : SeamStatus.ErrRootMismatch;
        }

        internal static SeamStatus CommitFp32Bits(
            uint[] elemsBits,
            int leafElems,
            SeamFp32Mode mode,
            uint flags,
            out byte[] outRoot,
            out SeamFp32Stats outStats)
        {
            outRoot = null;
            outStats = null;
            if (elemsBits == null) return SeamStatus.ErrNullPtr;
            int leafCount;
            SeamStatus st = SeamLeafCount(elemsBits.Length, leafElems, out leafCount);
            if (st != SeamStatus.Ok) return st;
            if (!IsValidSeamMode(mode) || (flags & ~SeamFlagRejectSubnormal) != 0u) return SeamStatus.ErrInvalidArg;

            var stats = new SeamFp32Stats { TotalElems = elemsBits.Length };
            byte[][] leaves = new byte[leafCount][];
            SeamStatus firstErr = SeamStatus.Ok;

            for (int leafIdx = 0; leafIdx < leafCount; leafIdx++) {
                int start = leafIdx * leafElems;
                int chunk = Math.Min(leafElems, elemsBits.Length - start);
                for (int j = 0; j < chunk; j++) {
                    uint norm;
                    SeamStatus est = SeamNormalizeBits(elemsBits[start + j], mode, flags, out norm);
                    AccumRawStats(stats, elemsBits[start + j], start + j, est);
                    if (est != SeamStatus.Ok && firstErr == SeamStatus.Ok) firstErr = est;
                }
                if (firstErr == SeamStatus.Ok) {
                    byte[] lh;
                    st = HashFp32LeafBits(elemsBits, start, chunk, (ulong)leafIdx, mode, flags, out lh);
                    if (st != SeamStatus.Ok) firstErr = st;
                    else leaves[leafIdx] = lh;
                }
            }
            outStats = stats;
            if (firstErr != SeamStatus.Ok) return firstErr;
            return ReduceInPlace(leaves, leafCount, false, 0, null, out outRoot);
        }

        internal static SeamStatus CommitFp32(
            float[] elems,
            int leafElems,
            SeamFp32Mode mode,
            uint flags,
            out byte[] outRoot,
            out SeamFp32Stats outStats)
        {
            outRoot = null;
            outStats = null;
            if (elems == null) return SeamStatus.ErrNullPtr;
            uint[] bits = new uint[elems.Length];
            for (int i = 0; i < elems.Length; i++) bits[i] = F32ToBits(elems[i]);
            return CommitFp32Bits(bits, leafElems, mode, flags, out outRoot, out outStats);
        }

        internal static SeamStatus VerifyFp32Bits(
            uint[] elemsBits,
            int leafElems,
            SeamFp32Mode mode,
            uint flags,
            byte[] expectedRoot,
            out SeamFp32Stats outStats)
        {
            outStats = null;
            if (expectedRoot == null) return SeamStatus.ErrNullPtr;
            byte[] computed;
            SeamStatus st = CommitFp32Bits(elemsBits, leafElems, mode, flags, out computed, out outStats);
            if (st != SeamStatus.Ok) return st;
            return HashEqual(computed, expectedRoot) ? SeamStatus.Ok : SeamStatus.ErrRootMismatch;
        }

        internal static SeamStatus LocalizeFirstDiff(
            byte[][] refLayerRoots,
            byte[][] candLayerRoots,
            int numLayers,
            byte[] expectedRefRoot,
            byte[] expectedCandRoot,
            out SeamDiffResult outDiff)
        {
            outDiff = null;
            if (refLayerRoots == null || candLayerRoots == null) return SeamStatus.ErrNullPtr;
            if (numLayers <= 0 || refLayerRoots.Length < numLayers || candLayerRoots.Length < numLayers)
                return SeamStatus.ErrInvalidArg;

            if (expectedRefRoot != null) {
                byte[] root;
                SeamStatus st = RootFromLeaves(refLayerRoots, numLayers, out root);
                if (st != SeamStatus.Ok) return st;
                if (!HashEqual(root, expectedRefRoot)) return SeamStatus.ErrRootMismatch;
            }
            if (expectedCandRoot != null) {
                byte[] root;
                SeamStatus st = RootFromLeaves(candLayerRoots, numLayers, out root);
                if (st != SeamStatus.Ok) return st;
                if (!HashEqual(root, expectedCandRoot)) return SeamStatus.ErrRootMismatch;
            }

            var res = new SeamDiffResult();
            for (int i = 0; i < numLayers; i++) {
                if (!HashEqual(refLayerRoots[i], candLayerRoots[i])) {
                    res.Found = true;
                    res.FirstLayer = (uint)i;
                    Buffer.BlockCopy(refLayerRoots[i], 0, res.RefHash, 0, SeamHashBytes);
                    Buffer.BlockCopy(candLayerRoots[i], 0, res.CandHash, 0, SeamHashBytes);
                    outDiff = res;
                    return SeamStatus.Ok;
                }
            }
            outDiff = res;
            return SeamStatus.Ok;
        }

        internal static SeamStatus LocalizeFirstDiffFp32Bits(
            uint layerIndex,
            uint[] refBits,
            uint[] candBits,
            int totalElems,
            int leafElems,
            SeamFp32Mode mode,
            uint flags,
            byte[] expectedRefLayerRoot,
            byte[] expectedCandLayerRoot,
            out SeamDiffResult outDiff)
        {
            outDiff = null;
            if (refBits == null || candBits == null) return SeamStatus.ErrNullPtr;
            if (refBits.Length < totalElems || candBits.Length < totalElems) return SeamStatus.ErrBufferTooSmall;
            int leafCount;
            SeamStatus st = SeamLeafCount(totalElems, leafElems, out leafCount);
            if (st != SeamStatus.Ok) return st;
            if (!IsValidSeamMode(mode) || (flags & ~SeamFlagRejectSubnormal) != 0u) return SeamStatus.ErrInvalidArg;

            if (expectedRefLayerRoot != null) {
                SeamFp32Stats unused;
                st = VerifyFp32Bits(SliceUint(refBits, totalElems), leafElems, mode, flags, expectedRefLayerRoot, out unused);
                if (st != SeamStatus.Ok) return st;
            }
            if (expectedCandLayerRoot != null) {
                SeamFp32Stats unused;
                st = VerifyFp32Bits(SliceUint(candBits, totalElems), leafElems, mode, flags, expectedCandLayerRoot, out unused);
                if (st != SeamStatus.Ok) return st;
            }

            var res = new SeamDiffResult { FirstLayer = layerIndex };
            for (int leafIdx = 0; leafIdx < leafCount; leafIdx++) {
                int start = leafIdx * leafElems;
                int chunk = Math.Min(leafElems, totalElems - start);
                byte[] refH, candH;
                st = HashFp32LeafBits(refBits, start, chunk, (ulong)leafIdx, mode, flags, out refH);
                if (st != SeamStatus.Ok) return st;
                st = HashFp32LeafBits(candBits, start, chunk, (ulong)leafIdx, mode, flags, out candH);
                if (st != SeamStatus.Ok) return st;
                if (!HashEqual(refH, candH)) {
                    res.Found = true;
                    res.FirstLeaf = leafIdx;
                    Buffer.BlockCopy(refH, 0, res.RefHash, 0, SeamHashBytes);
                    Buffer.BlockCopy(candH, 0, res.CandHash, 0, SeamHashBytes);
                    for (int j = 0; j < chunk; j++) {
                        uint rb, cb;
                        SeamNormalizeBits(refBits[start + j], mode, flags, out rb);
                        SeamNormalizeBits(candBits[start + j], mode, flags, out cb);
                        if (rb != cb) {
                            res.FirstElem = start + j;
                            res.RefBits = rb;
                            res.CandBits = cb;
                            res.UlpDiff = SeamUlpDiffBits(rb, cb);
                            break;
                        }
                    }
                    outDiff = res;
                    return SeamStatus.Ok;
                }
            }
            outDiff = res;
            return SeamStatus.Ok;
        }

        static uint[] SliceUint(uint[] src, int count)
        {
            if (src.Length == count) return src;
            uint[] copy = new uint[count];
            Array.Copy(src, 0, copy, 0, count);
            return copy;
        }

        internal static SeamStatus LocalizeFirstDiffFp32(
            uint layerIndex,
            float[] refElems,
            float[] candElems,
            int totalElems,
            int leafElems,
            SeamFp32Mode mode,
            uint flags,
            byte[] expectedRefLayerRoot,
            byte[] expectedCandLayerRoot,
            out SeamDiffResult outDiff)
        {
            outDiff = null;
            if (refElems == null || candElems == null) return SeamStatus.ErrNullPtr;
            if (totalElems < 0 || refElems.Length < totalElems || candElems.Length < totalElems)
                return SeamStatus.ErrBufferTooSmall;
            uint[] rb = new uint[totalElems];
            uint[] cb = new uint[totalElems];
            for (int i = 0; i < totalElems; i++) {
                rb[i] = F32ToBits(refElems[i]);
                cb[i] = F32ToBits(candElems[i]);
            }
            return LocalizeFirstDiffFp32Bits(layerIndex, rb, cb, totalElems, leafElems, mode, flags,
                expectedRefLayerRoot, expectedCandLayerRoot, out outDiff);
        }

        // =====================================================================
        // TensorBridge (arXiv:2612.39491) FP8 Exact Codecs + K6 UE8M0
        // =====================================================================

        internal static string TbStatusStr(TbStatus st)
        {
            switch (st) {
                case TbStatus.Ok: return "TB_OK";
                case TbStatus.ErrNullPtr: return "TB_ERR_NULL_PTR";
                case TbStatus.ErrInvalidArg: return "TB_ERR_INVALID_ARG";
                case TbStatus.ErrAmbiguousDtype: return "TB_ERR_AMBIGUOUS_DTYPE";
                case TbStatus.ErrUnknownDtype: return "TB_ERR_UNKNOWN_DTYPE";
                case TbStatus.ErrUnsupportedDtype: return "TB_ERR_UNSUPPORTED_DTYPE";
                case TbStatus.ErrDialectMismatch: return "TB_ERR_DIALECT_MISMATCH";
                case TbStatus.ErrVendorMismatch: return "TB_ERR_VENDOR_MISMATCH";
                case TbStatus.ErrScaleDtypeMismatch: return "TB_ERR_SCALE_DTYPE_MISMATCH";
                case TbStatus.ErrBlockSizeMismatch: return "TB_ERR_BLOCK_SIZE_MISMATCH";
                case TbStatus.ErrGlobalScaleRule: return "TB_ERR_GLOBAL_SCALE_RULE";
                case TbStatus.ErrNanCode: return "TB_ERR_NAN_CODE";
                case TbStatus.ErrNanScale: return "TB_ERR_NAN_SCALE";
                case TbStatus.ErrInfUnsupported: return "TB_ERR_INF_UNSUPPORTED";
                case TbStatus.ErrOverflow: return "TB_ERR_OVERFLOW";
                case TbStatus.ErrSignedZero: return "TB_ERR_SIGNED_ZERO";
                case TbStatus.ErrSubnormalFtzRisk: return "TB_ERR_SUBNORMAL_FTZ_RISK";
                case TbStatus.ErrFtzDetected: return "TB_ERR_FTZ_DETECTED";
                case TbStatus.ErrInvalidScale: return "TB_ERR_INVALID_SCALE";
                case TbStatus.ErrBufferTooSmall: return "TB_ERR_BUFFER_TOO_SMALL";
                case TbStatus.ErrLayoutUnsupported: return "TB_ERR_LAYOUT_UNSUPPORTED";
                default: return "TB_ERR_UNKNOWN";
            }
        }

        internal static string TbDtypeStr(TbDtype dt)
        {
            switch (dt) {
                case TbDtype.F32: return "f32";
                case TbDtype.F16: return "f16";
                case TbDtype.Bf16: return "bf16";
                case TbDtype.Fp8E4M3Fn: return "fp8_e4m3fn";
                case TbDtype.Fp8E4M3Fnuz: return "fp8_e4m3fnuz";
                case TbDtype.Fp8E5M2: return "fp8_e5m2";
                case TbDtype.Ue8m0: return "ue8m0";
                case TbDtype.Mxfp4: return "mxfp4";
                case TbDtype.Mxfp8: return "mxfp8";
                case TbDtype.Nvfp4: return "nvfp4";
                case TbDtype.Fp8Ambiguous: return "fp8_ambiguous";
                case TbDtype.Fp4Ambiguous: return "fp4_ambiguous";
                default: return "unknown";
            }
        }

        internal static string TbVendorStr(TbVendor v)
        {
            switch (v) {
                case TbVendor.CpuRef: return "cpu_ref";
                case TbVendor.Xe2BmgG21: return "xe2_bmg_g21";
                case TbVendor.Xe2BmgG31: return "xe2_bmg_g31";
                case TbVendor.Xe3p: return "xe3p";
                case TbVendor.CudaSm75: return "cuda_sm75";
                case TbVendor.CudaSm89: return "cuda_sm89";
                case TbVendor.CudaSm90: return "cuda_sm90";
                case TbVendor.CudaSm120: return "cuda_sm120";
                case TbVendor.RocmRdna4Gfx1200: return "rocm_rdna4_gfx1200";
                case TbVendor.RocmCdna3Gfx942: return "rocm_cdna3_gfx942";
                case TbVendor.Metal: return "metal";
                default: return "unknown";
            }
        }

        static bool IsE4M3CodecFmt(TbDtype fmt)
        {
            return fmt == TbDtype.Fp8E4M3Fn || fmt == TbDtype.Fp8E4M3Fnuz;
        }

        internal static TbStatus ParseDtypeTag(string tag, out TbDtype outDtype)
        {
            outDtype = TbDtype.Unknown;
            if (tag == null) return TbStatus.ErrNullPtr;
            if (tag == "fp8" || tag == "e4m3" || tag == "FP8" || tag == "E4M3" ||
                tag == "hf8" || tag == "HF8" || tag == "fp4" || tag == "e2m1" ||
                tag == "FP4" || tag == "E2M1") {
                return TbStatus.ErrAmbiguousDtype;
            }
            switch (tag) {
                case "f32": outDtype = TbDtype.F32; return TbStatus.Ok;
                case "f16": outDtype = TbDtype.F16; return TbStatus.Ok;
                case "bf16": outDtype = TbDtype.Bf16; return TbStatus.Ok;
                case "fp8_e4m3fn": outDtype = TbDtype.Fp8E4M3Fn; return TbStatus.Ok;
                case "fp8_e4m3fnuz": outDtype = TbDtype.Fp8E4M3Fnuz; return TbStatus.Ok;
                case "fp8_e5m2": outDtype = TbDtype.Fp8E5M2; return TbStatus.Ok;
                case "ue8m0": outDtype = TbDtype.Ue8m0; return TbStatus.Ok;
                case "mxfp4": outDtype = TbDtype.Mxfp4; return TbStatus.Ok;
                case "mxfp8": outDtype = TbDtype.Mxfp8; return TbStatus.Ok;
                case "nvfp4": outDtype = TbDtype.Nvfp4; return TbStatus.Ok;
                default: return TbStatus.ErrUnknownDtype;
            }
        }

        internal static TbStatus GetFp8FormatInfo(TbDtype fmt, out TbFp8FormatInfo outInfo)
        {
            outInfo = null;
            if (fmt == TbDtype.Fp8Ambiguous) return TbStatus.ErrAmbiguousDtype;
            if (fmt == TbDtype.Fp8E4M3Fn) {
                outInfo = new TbFp8FormatInfo {
                    Dtype = TbDtype.Fp8E4M3Fn,
                    Bias = TbE4M3FnBias,
                    MaxFiniteF32Bits = 0x43E00000u,
                    MinNormalF32Bits = 0x3C800000u,
                    MinSubnormF32Bits = 0x3B000000u,
                    MaxFiniteCode = TbE4M3FnMaxCode,
                    NanCode0 = TbE4M3FnNaNPos,
                    NanCode1 = TbE4M3FnNaNNeg,
                    NumNanCodes = 2,
                    HasNegZero = true,
                    HasInf = false
                };
                return TbStatus.Ok;
            }
            if (fmt == TbDtype.Fp8E4M3Fnuz) {
                outInfo = new TbFp8FormatInfo {
                    Dtype = TbDtype.Fp8E4M3Fnuz,
                    Bias = TbE4M3FnuzBias,
                    MaxFiniteF32Bits = 0x43700000u,
                    MinNormalF32Bits = 0x3C000000u,
                    MinSubnormF32Bits = 0x3A800000u,
                    MaxFiniteCode = TbE4M3FnuzMaxCode,
                    NanCode0 = TbE4M3FnuzNaN,
                    NanCode1 = TbE4M3FnuzNaN,
                    NumNanCodes = 1,
                    HasNegZero = false,
                    HasInf = false
                };
                return TbStatus.Ok;
            }
            if (fmt == TbDtype.Fp8E5M2) return TbStatus.ErrUnsupportedDtype;
            return TbStatus.ErrUnknownDtype;
        }

        internal static TbStatus ValidateVendorDtype(TbVendor vendor, TbDtype dtype, bool allowSwarEmul)
        {
            if (dtype == TbDtype.Fp8Ambiguous || dtype == TbDtype.Fp4Ambiguous)
                return TbStatus.ErrAmbiguousDtype;
            if (dtype == TbDtype.Unknown)
                return TbStatus.ErrUnknownDtype;

            switch (vendor) {
                case TbVendor.CpuRef:
                    return (dtype == TbDtype.F32 || dtype == TbDtype.F16 || dtype == TbDtype.Bf16 ||
                            dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Fp8E4M3Fnuz ||
                            dtype == TbDtype.Mxfp4 || dtype == TbDtype.Mxfp8 ||
                            dtype == TbDtype.Nvfp4 || dtype == TbDtype.Ue8m0)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.RocmCdna3Gfx942:
                    if (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp8 || dtype == TbDtype.Nvfp4)
                        return TbStatus.ErrVendorMismatch;
                    if (dtype == TbDtype.Mxfp4)
                        return allowSwarEmul ? TbStatus.Ok : TbStatus.ErrVendorMismatch;
                    return (dtype == TbDtype.Fp8E4M3Fnuz || dtype == TbDtype.F32 ||
                            dtype == TbDtype.F16 || dtype == TbDtype.Bf16)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.RocmRdna4Gfx1200:
                    if (dtype == TbDtype.Fp8E4M3Fnuz) return TbStatus.ErrVendorMismatch;
                    if (dtype == TbDtype.Nvfp4 || dtype == TbDtype.Mxfp4)
                        return allowSwarEmul ? TbStatus.Ok : TbStatus.ErrVendorMismatch;
                    return (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp8 || dtype == TbDtype.Fp8E5M2 ||
                            dtype == TbDtype.F32 || dtype == TbDtype.F16 || dtype == TbDtype.Bf16)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.CudaSm89:
                case TbVendor.CudaSm90:
                case TbVendor.Xe3p:
                    if (dtype == TbDtype.Fp8E4M3Fnuz) return TbStatus.ErrVendorMismatch;
                    if (dtype == TbDtype.Nvfp4 || dtype == TbDtype.Mxfp4)
                        return allowSwarEmul ? TbStatus.Ok : TbStatus.ErrVendorMismatch;
                    return (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp8 || dtype == TbDtype.Fp8E5M2 ||
                            dtype == TbDtype.F32 || dtype == TbDtype.F16 || dtype == TbDtype.Bf16)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.CudaSm120:
                    if (dtype == TbDtype.Fp8E4M3Fnuz) return TbStatus.ErrVendorMismatch;
                    return (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp8 || dtype == TbDtype.Fp8E5M2 ||
                            dtype == TbDtype.Mxfp4 || dtype == TbDtype.Nvfp4 ||
                            dtype == TbDtype.F32 || dtype == TbDtype.F16 || dtype == TbDtype.Bf16)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.Xe2BmgG21:
                case TbVendor.Xe2BmgG31:
                case TbVendor.Metal:
                    if (dtype == TbDtype.Fp8E4M3Fnuz) return TbStatus.ErrVendorMismatch;
                    if (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp4 ||
                        dtype == TbDtype.Mxfp8 || dtype == TbDtype.Nvfp4) {
                        return allowSwarEmul ? TbStatus.Ok : TbStatus.ErrVendorMismatch;
                    }
                    return (dtype == TbDtype.F32 || dtype == TbDtype.F16 || dtype == TbDtype.Bf16)
                        ? TbStatus.Ok : TbStatus.ErrUnsupportedDtype;

                case TbVendor.CudaSm75:
                    if (dtype == TbDtype.Fp8E4M3Fnuz) return TbStatus.ErrVendorMismatch;
                    if (dtype == TbDtype.Fp8E4M3Fn || dtype == TbDtype.Mxfp4 ||
                        dtype == TbDtype.Mxfp8 || dtype == TbDtype.Nvfp4) {
                        return allowSwarEmul ? TbStatus.Ok : TbStatus.ErrVendorMismatch;
                    }
                    return (dtype == TbDtype.F32 || dtype == TbDtype.F16)
                        ? TbStatus.Ok : TbStatus.ErrVendorMismatch;

                default:
                    return TbStatus.ErrVendorMismatch;
            }
        }

        internal static TbStatus ValidateFormatDesc(TbFormatDesc desc)
        {
            if (desc == null) return TbStatus.ErrNullPtr;
            if (desc.Layout == TbLayout.Unknown) return TbStatus.ErrLayoutUnsupported;
            if (desc.FtzPolicy != TbFtzPolicy.PreserveSubnormals &&
                desc.FtzPolicy != TbFtzPolicy.FlushDetected &&
                desc.FtzPolicy != TbFtzPolicy.Unknown) {
                return TbStatus.ErrInvalidArg;
            }

            TbStatus st = ValidateVendorDtype(desc.Vendor, desc.Dtype, desc.AllowSwarEmul);
            if (st != TbStatus.Ok) return st;

            if (desc.Dtype == TbDtype.Mxfp4) {
                if (desc.ScaleDtype != TbDtype.Ue8m0) return TbStatus.ErrScaleDtypeMismatch;
                if (desc.BlockSize != TbMxfp4BlockElems) return TbStatus.ErrBlockSizeMismatch;
                if (desc.HasGlobalScale) return TbStatus.ErrGlobalScaleRule;
            } else if (desc.Dtype == TbDtype.Mxfp8) {
                if (desc.ScaleDtype != TbDtype.Ue8m0) return TbStatus.ErrScaleDtypeMismatch;
                if (desc.BlockSize != TbMxfp8BlockElems) return TbStatus.ErrBlockSizeMismatch;
                if (desc.HasGlobalScale) return TbStatus.ErrGlobalScaleRule;
            } else if (desc.Dtype == TbDtype.Nvfp4) {
                if (desc.ScaleDtype != TbDtype.Fp8E4M3Fn) return TbStatus.ErrScaleDtypeMismatch;
                if (desc.BlockSize != TbNvfp4BlockElems) return TbStatus.ErrBlockSizeMismatch;
                if (!desc.HasGlobalScale) return TbStatus.ErrGlobalScaleRule;
            } else {
                if (desc.BlockSize != 0u || desc.ScaleDtype != TbDtype.Unknown || desc.HasGlobalScale)
                    return TbStatus.ErrInvalidArg;
            }
            return TbStatus.Ok;
        }

        internal static TbStatus ValidatePairNoSilentCast(TbFormatDesc src, TbFormatDesc dst)
        {
            if (src == null || dst == null) return TbStatus.ErrNullPtr;
            TbStatus st = ValidateFormatDesc(src);
            if (st != TbStatus.Ok) return st;
            st = ValidateFormatDesc(dst);
            if (st != TbStatus.Ok) return st;
            if (src.Dtype != dst.Dtype) return TbStatus.ErrDialectMismatch;
            if (src.ScaleDtype != dst.ScaleDtype) return TbStatus.ErrScaleDtypeMismatch;
            if (src.BlockSize != dst.BlockSize) return TbStatus.ErrBlockSizeMismatch;
            if (src.HasGlobalScale != dst.HasGlobalScale) return TbStatus.ErrGlobalScaleRule;
            if (src.Layout != dst.Layout) return TbStatus.ErrLayoutUnsupported;
            return TbStatus.Ok;
        }

        internal static bool Fp8IsNan(byte code, TbDtype fmt)
        {
            if (fmt == TbDtype.Fp8E4M3Fn) return (code & 0x7F) == 0x7F;
            if (fmt == TbDtype.Fp8E4M3Fnuz) return code == TbE4M3FnuzNaN;
            return false;
        }

        internal static bool Fp8IsNegZero(byte code, TbDtype fmt)
        {
            return fmt == TbDtype.Fp8E4M3Fn && code == TbE4M3FnNegZero;
        }

        internal static bool Fp8IsSubnormal(byte code, TbDtype fmt)
        {
            if (fmt != TbDtype.Fp8E4M3Fn && fmt != TbDtype.Fp8E4M3Fnuz) return false;
            int e = (code >> 3) & 0x0F;
            int m = code & 0x07;
            return e == 0 && m != 0;
        }

        internal static uint Fp16BitsToFp32Bits(ushort h)
        {
            uint sign = (uint)(h >> 15) << 31;
            uint exp = (uint)((h >> 10) & 0x1F);
            uint mant = (uint)(h & 0x03FF);

            if (exp == 0u) {
                if (mant == 0u) return sign;
                exp = 1u;
                while ((mant & 0x0400u) == 0u) {
                    mant <<= 1;
                    exp--;
                }
                mant &= 0x03FFu;
                return sign | ((exp + (127u - 15u)) << 23) | (mant << 13);
            }
            if (exp == 0x1Fu) {
                if (mant == 0u) return sign | TbFp32PosInf;
                return TbFp32QNaN;
            }
            return sign | ((exp + (127u - 15u)) << 23) | (mant << 13);
        }

        internal static TbStatus Fp32BitsToFp16BitsRne(uint f32Bits, out ushort outFp16)
        {
            uint sign = (f32Bits >> 31) << 15;
            uint exp = (f32Bits >> 23) & 0xFFu;
            uint mant = f32Bits & 0x007FFFFFu;

            if (exp == 0xFFu) {
                outFp16 = mant != 0u ? TbFp16QNaN : (ushort)(sign | TbFp16PosInf);
                return TbStatus.Ok;
            }
            if (exp == 0u) {
                outFp16 = (ushort)sign;
                return TbStatus.Ok;
            }

            int unb = (int)exp - 127;
            int hExp = unb + 15;
            if (hExp >= 31) {
                outFp16 = (ushort)(sign | TbFp16PosInf);
                return TbStatus.Ok;
            }
            if (hExp >= 1) {
                uint q = mant >> 13;
                uint rem = mant & 0x1FFFu;
                if (rem > 0x1000u || (rem == 0x1000u && (q & 1u) != 0u)) {
                    q++;
                    if (q == 0x0400u) {
                        q = 0u;
                        hExp++;
                        if (hExp >= 31) {
                            outFp16 = (ushort)(sign | TbFp16PosInf);
                            return TbStatus.Ok;
                        }
                    }
                }
                outFp16 = (ushort)(sign | ((uint)hExp << 10) | q);
                return TbStatus.Ok;
            }
            uint sig24 = (1u << 23) | mant;
            int rshift = 14 - hExp;
            if (rshift > 25) {
                outFp16 = (ushort)sign;
                return TbStatus.Ok;
            }
            uint sq = sig24 >> rshift;
            uint srem = sig24 & ((1u << rshift) - 1u);
            uint half = 1u << (rshift - 1);
            if (srem > half || (srem == half && (sq & 1u) != 0u)) sq++;
            outFp16 = (ushort)(sign | sq);
            return TbStatus.Ok;
        }

        internal static TbStatus Fp8ToFp32Bits(byte code, TbDtype fmt, out uint outF32Bits)
        {
            outF32Bits = 0u;
            if (fmt == TbDtype.Fp8Ambiguous) return TbStatus.ErrAmbiguousDtype;
            if (!IsE4M3CodecFmt(fmt))
                return fmt == TbDtype.Fp8E5M2 ? TbStatus.ErrUnsupportedDtype : TbStatus.ErrUnknownDtype;

            if (Fp8IsNan(code, fmt)) {
                outF32Bits = TbFp32QNaN;
                return TbStatus.Ok;
            }

            int bias = fmt == TbDtype.Fp8E4M3Fn ? TbE4M3FnBias : TbE4M3FnuzBias;
            uint sign = (uint)(code >> 7) << 31;
            uint exp = (uint)((code >> 3) & 0x0F);
            uint mant = (uint)(code & 0x07);

            if (exp == 0u) {
                if (mant == 0u) {
                    outF32Bits = sign;
                    return TbStatus.Ok;
                }
                int eNorm = 1 - bias;
                while ((mant & 0x08u) == 0u) {
                    mant <<= 1;
                    eNorm--;
                }
                mant &= 0x07u;
                outF32Bits = sign | ((uint)(eNorm + 127) << 23) | (mant << 20);
                return TbStatus.Ok;
            }

            outF32Bits = sign | ((uint)((int)exp - bias + 127) << 23) | (mant << 20);
            return TbStatus.Ok;
        }

        internal static TbStatus Fp8ToFp16Bits(byte code, TbDtype fmt, out ushort outFp16Bits)
        {
            outFp16Bits = 0;
            uint f32;
            TbStatus st = Fp8ToFp32Bits(code, fmt, out f32);
            if (st != TbStatus.Ok) return st;
            return Fp32BitsToFp16BitsRne(f32, out outFp16Bits);
        }

        internal static TbStatus Fp32BitsToFp8(
            uint f32Bits,
            TbDtype dstFmt,
            TbConvMode mode,
            uint flags,
            out byte outCode,
            TbConvStats stats = null)
        {
            outCode = 0;
            uint allowedFlags = TbConvFlags.AllowCrossDialect |
                                TbConvFlags.RejectSubnorm |
                                TbConvFlags.RejectNegZero |
                                TbConvFlags.EmulateFtz |
                                TbConvFlags.AllowSwarEmul;
            if ((mode != TbConvMode.Saturate && mode != TbConvMode.Strict) || (flags & ~allowedFlags) != 0u)
                return TbStatus.ErrInvalidArg;

            TbFp8FormatInfo info;
            TbStatus st = GetFp8FormatInfo(dstFmt, out info);
            if (st != TbStatus.Ok) return st;

            if (stats != null) stats.TotalElems++;

            uint sign = f32Bits >> 31;
            uint exp = (f32Bits >> 23) & 0xFFu;
            uint mant = f32Bits & 0x007FFFFFu;

            // NaN
            if (exp == 0xFFu && mant != 0u) {
                if (stats != null) stats.NanCount++;
                if (mode == TbConvMode.Strict) return TbStatus.ErrNanCode;
                outCode = info.NanCode0;
                return TbStatus.Ok;
            }

            // Inf
            if (exp == 0xFFu && mant == 0u) {
                if (stats != null) stats.InfCount++;
                if (mode == TbConvMode.Strict) return TbStatus.ErrInfUnsupported;
                if (stats != null) stats.OverflowSatCount++;
                outCode = (byte)((sign << 7) | info.MaxFiniteCode);
                return TbStatus.Ok;
            }

            // Zero
            if (exp == 0u && mant == 0u) {
                if (sign != 0u && (flags & TbConvFlags.RejectNegZero) != 0u) {
                    if (stats != null) stats.NegZeroFoldedCount++;
                    return TbStatus.ErrSignedZero;
                }
                if (sign != 0u && !info.HasNegZero) {
                    if (stats != null) { stats.NegZeroFoldedCount++; stats.ExactCount++; }
                    outCode = 0x00;
                    return TbStatus.Ok;
                }
                if (stats != null) stats.ExactCount++;
                outCode = (byte)(sign << 7);
                return TbStatus.Ok;
            }

            // FP32 subnormal
            if (exp == 0u) {
                if (stats != null) stats.SubnormalInCount++;
                if ((flags & TbConvFlags.EmulateFtz) != 0u) {
                    if (stats != null) {
                        stats.FtzDetected = true;
                        stats.FtzSubnormalFlushedCount++;
                        stats.UnderflowZeroCount++;
                        stats.RoundedCount++;
                    }
                    if ((flags & TbConvFlags.RejectSubnorm) != 0u) return TbStatus.ErrFtzDetected;
                    if (sign != 0u && !info.HasNegZero) {
                        if (stats != null) stats.NegZeroFoldedCount++;
                        outCode = 0x00;
                    } else {
                        outCode = (byte)(sign << 7);
                    }
                    return TbStatus.Ok;
                }
                if ((flags & TbConvFlags.RejectSubnorm) != 0u) return TbStatus.ErrSubnormalFtzRisk;
                if (stats != null) { stats.UnderflowZeroCount++; stats.RoundedCount++; }
                if (sign != 0u && !info.HasNegZero) {
                    if (stats != null) stats.NegZeroFoldedCount++;
                    outCode = 0x00;
                } else {
                    outCode = (byte)(sign << 7);
                }
                return TbStatus.Ok;
            }

            int unb = (int)exp - 127;
            uint sig24 = (1u << 23) | mant;
            int dstE = unb + info.Bias;

            if (dstE >= 1) {
                uint qRaw = sig24 >> 20;
                uint rem = sig24 & 0x000FFFFFu;
                bool isExact = rem == 0u;
                bool isOverflow = false;

                if (dstE > 15) {
                    isOverflow = true;
                } else if (dstE == 15) {
                    if (dstFmt == TbDtype.Fp8E4M3Fn) {
                        if (qRaw > 14u || (qRaw == 14u && rem != 0u)) isOverflow = true;
                    } else {
                        if (qRaw == 15u && rem != 0u) isOverflow = true;
                    }
                }

                if (isOverflow) {
                    if (stats != null) stats.OverflowSatCount++;
                    if (mode == TbConvMode.Strict) return TbStatus.ErrOverflow;
                    outCode = (byte)((sign << 7) | info.MaxFiniteCode);
                    return TbStatus.Ok;
                }

                uint q = qRaw;
                if (rem > 0x00080000u || (rem == 0x00080000u && (q & 1u) != 0u)) {
                    q++;
                    if (q == 16u) { q = 8u; dstE++; }
                }
                if (stats != null) {
                    if (isExact) stats.ExactCount++;
                    else stats.RoundedCount++;
                }
                outCode = (byte)((sign << 7) | ((uint)dstE << 3) | (q & 0x07u));
                return TbStatus.Ok;
            }

            // FP8 subnormal or underflow
            int rshift = 21 - dstE;
            uint sq;
            bool sExact;
            if (rshift > 25) {
                sq = 0u;
                sExact = false;
            } else {
                uint mask = (1u << rshift) - 1u;
                uint half = 1u << (rshift - 1);
                sq = sig24 >> rshift;
                uint srem = sig24 & mask;
                sExact = srem == 0u;
                if (srem > half || (srem == half && (sq & 1u) != 0u)) sq++;
            }

            if (sq == 8u) {
                if (stats != null) {
                    if (sExact) stats.ExactCount++;
                    else stats.RoundedCount++;
                }
                outCode = (byte)((sign << 7) | 0x08u);
                return TbStatus.Ok;
            }
            if (sq >= 1u) {
                if ((flags & TbConvFlags.EmulateFtz) != 0u) {
                    if (stats != null) {
                        stats.FtzDetected = true;
                        stats.FtzSubnormalFlushedCount++;
                        stats.UnderflowZeroCount++;
                        stats.RoundedCount++;
                        if (sign != 0u && !info.HasNegZero) stats.NegZeroFoldedCount++;
                    }
                    if ((flags & TbConvFlags.RejectSubnorm) != 0u) return TbStatus.ErrFtzDetected;
                    outCode = info.HasNegZero ? (byte)(sign << 7) : (byte)0x00;
                    return TbStatus.Ok;
                }
                if ((flags & TbConvFlags.RejectSubnorm) != 0u) return TbStatus.ErrSubnormalFtzRisk;
                if (stats != null) {
                    stats.SubnormalOutCount++;
                    if (sExact) stats.ExactCount++;
                    else stats.RoundedCount++;
                }
                outCode = (byte)((sign << 7) | sq);
                return TbStatus.Ok;
            }

            if (stats != null) {
                stats.UnderflowZeroCount++;
                stats.RoundedCount++;
                if (sign != 0u && !info.HasNegZero) stats.NegZeroFoldedCount++;
            }
            outCode = info.HasNegZero ? (byte)(sign << 7) : (byte)0x00;
            return TbStatus.Ok;
        }

        internal static TbStatus Fp16BitsToFp8(
            ushort fp16Bits,
            TbDtype dstFmt,
            TbConvMode mode,
            uint flags,
            out byte outCode,
            TbConvStats stats = null)
        {
            uint f32 = Fp16BitsToFp32Bits(fp16Bits);
            return Fp32BitsToFp8(f32, dstFmt, mode, flags, out outCode, stats);
        }

        internal static TbStatus ConvertFp8Element(
            byte srcCode,
            TbDtype srcFmt,
            TbDtype dstFmt,
            TbConvMode mode,
            uint flags,
            out byte outCode,
            TbConvStats stats = null)
        {
            outCode = 0;
            if (srcFmt == TbDtype.Fp8Ambiguous || dstFmt == TbDtype.Fp8Ambiguous)
                return TbStatus.ErrAmbiguousDtype;
            if (!IsE4M3CodecFmt(srcFmt) || !IsE4M3CodecFmt(dstFmt)) {
                if (srcFmt == TbDtype.Fp8E5M2 || dstFmt == TbDtype.Fp8E5M2)
                    return TbStatus.ErrUnsupportedDtype;
                return TbStatus.ErrUnknownDtype;
            }
            if (srcFmt != dstFmt && (flags & TbConvFlags.AllowCrossDialect) == 0u)
                return TbStatus.ErrDialectMismatch;
            if (Fp8IsSubnormal(srcCode, srcFmt)) {
                if (stats != null) stats.SubnormalInCount++;
                if ((flags & TbConvFlags.RejectSubnorm) != 0u) return TbStatus.ErrSubnormalFtzRisk;
            }
            uint f32;
            TbStatus st = Fp8ToFp32Bits(srcCode, srcFmt, out f32);
            if (st != TbStatus.Ok) return st;
            return Fp32BitsToFp8(f32, dstFmt, mode, flags, out outCode, stats);
        }

        internal static TbFp8ConvertResult ConvertFp8Element(
            byte srcCode,
            TbDtype srcFmt,
            TbDtype dstFmt,
            TbConvMode mode = TbConvMode.Saturate,
            uint flags = TbConvFlags.None)
        {
            var stats = new TbConvStats();
            byte outCode;
            TbStatus st = ConvertFp8Element(srcCode, srcFmt, dstFmt, mode, flags, out outCode, stats);
            return new TbFp8ConvertResult { Status = st, OutputCode = outCode, Stats = stats };
        }

        internal static TbStatus ConvertFp8Buffer(
            byte[] src,
            TbFormatDesc srcDesc,
            byte[] dst,
            TbFormatDesc dstDesc,
            int count,
            TbConvMode mode,
            uint flags,
            out TbConvStats outStats)
        {
            outStats = null;
            if (srcDesc == null || dstDesc == null) return TbStatus.ErrNullPtr;
            if (count < 0) return TbStatus.ErrInvalidArg;
            if (count > 0 && (src == null || dst == null)) return TbStatus.ErrNullPtr;
            if (count > 0 && (src.Length < count || dst.Length < count)) return TbStatus.ErrBufferTooSmall;

            TbStatus st = ValidateFormatDesc(srcDesc);
            if (st != TbStatus.Ok) return st;
            st = ValidateFormatDesc(dstDesc);
            if (st != TbStatus.Ok) return st;
            if (!IsE4M3CodecFmt(srcDesc.Dtype) || !IsE4M3CodecFmt(dstDesc.Dtype))
                return TbStatus.ErrUnsupportedDtype;
            if (srcDesc.Dtype != dstDesc.Dtype && (flags & TbConvFlags.AllowCrossDialect) == 0u)
                return TbStatus.ErrDialectMismatch;
            if (srcDesc.Layout != dstDesc.Layout)
                return TbStatus.ErrLayoutUnsupported;

            // Validate entire buffer before writing dst so strict failures leave dst untouched.
            var preStats = new TbConvStats();
            for (int i = 0; i < count; i++) {
                byte tmp;
                st = ConvertFp8Element(src[i], srcDesc.Dtype, dstDesc.Dtype, mode, flags, out tmp, preStats);
                if (st != TbStatus.Ok) { outStats = preStats; return st; }
            }

            var finalStats = new TbConvStats();
            for (int i = 0; i < count; i++) {
                st = ConvertFp8Element(src[i], srcDesc.Dtype, dstDesc.Dtype, mode, flags, out dst[i], finalStats);
                if (st != TbStatus.Ok) { outStats = finalStats; return st; }
            }
            outStats = finalStats;
            return TbStatus.Ok;
        }

        internal static TbStatus CheckUe8m0SplitScale(byte e8m0, byte biasFold, out TbFoldedScale outScale)
        {
            outScale = null;
            if (biasFold > 126) return TbStatus.ErrInvalidArg;

            if (e8m0 == TbUe8m0NaN) {
                outScale = new TbFoldedScale {
                    E8m0 = e8m0,
                    BiasFold = biasFold,
                    UnbiasedExp = 0,
                    ScaleDirectBits = TbFp32QNaN,
                    ScaleS1Bits = TbFp32QNaN,
                    ScaleS2Bits = TbFp32QNaN,
                    DirectValid = false,
                    RequiresSplitScale = false,
                    IsNaN = true
                };
                return TbStatus.Ok;
            }

            int unb = (int)e8m0 - TbUe8m0Bias + (int)biasFold;
            bool directValid = unb >= -126 && unb <= 127;
            uint directBits = directValid
                ? ((uint)(unb + 127) << 23)
                : (unb > 127 ? TbFp32PosInf : 0x00400000u);

            uint sumBiased = (uint)e8m0 + 127u + (uint)biasFold;
            uint b1 = sumBiased / 2u;
            uint b2 = sumBiased - b1;

            outScale = new TbFoldedScale {
                E8m0 = e8m0,
                BiasFold = biasFold,
                UnbiasedExp = unb,
                ScaleDirectBits = directBits,
                ScaleS1Bits = b1 << 23,
                ScaleS2Bits = b2 << 23,
                DirectValid = directValid,
                RequiresSplitScale = !directValid,
                IsNaN = false
            };
            return TbStatus.Ok;
        }

        internal static TbFoldedScaleResult CheckUe8m0SplitScale(byte e8m0, byte biasFold = Ue8m0E2m1Fp32BiasFold)
        {
            TbFoldedScale fs;
            TbStatus st = CheckUe8m0SplitScale(e8m0, biasFold, out fs);
            return new TbFoldedScaleResult { Status = st, Scale = fs };
        }

        internal static uint Fp32BitsMulPow2(uint fp32Bits, int exp2Delta)
        {
            uint sign = fp32Bits & 0x80000000u;
            uint exp = (fp32Bits >> 23) & 0xFFu;
            uint mant = fp32Bits & 0x007FFFFFu;

            if (exp == 0xFFu) return mant != 0u ? TbFp32QNaN : fp32Bits;
            if (exp == 0u && mant == 0u) return sign;

            int newExp;
            if (exp == 0u) {
                int e = 1;
                while ((mant & 0x00800000u) == 0u) {
                    mant <<= 1;
                    e--;
                }
                mant &= 0x007FFFFFu;
                newExp = e + exp2Delta;
            } else {
                if (exp2Delta > 512) return sign | TbFp32PosInf;
                if (exp2Delta < -512) return sign;
                newExp = (int)exp + exp2Delta;
            }

            if (newExp >= 255) return sign | TbFp32PosInf;
            if (newExp >= 1) return sign | ((uint)newExp << 23) | mant;

            uint sig = (1u << 23) | mant;
            int rshift = 1 - newExp;
            if (rshift > 25) return sign;
            uint q = sig >> rshift;
            uint rem = sig & ((1u << rshift) - 1u);
            uint half = 1u << (rshift - 1);
            if (rem > half || (rem == half && (q & 1u) != 0u)) q++;
            return sign | q;
        }

        static readonly uint[] E2M1MagLut = {
            0x00000000u, // 0.0
            0x3F000000u, // 0.5
            0x3F800000u, // 1.0
            0x3FC00000u, // 1.5
            0x40000000u, // 2.0
            0x40400000u, // 3.0
            0x40800000u, // 4.0
            0x40C00000u  // 6.0
        };

        internal static uint E2m1ToFp32Bits(byte nibble)
        {
            return (((uint)(nibble & 0x08)) << 28) | E2M1MagLut[nibble & 0x07];
        }

        internal static TbStatus DecodeMxfp4BlockFp32Bits(
            TbFormatDesc desc,
            byte[] block,
            bool rejectNanScale,
            uint[] outFp32,
            out TbFoldedScale outFp32FoldScale)
        {
            outFp32FoldScale = null;
            if (desc == null || block == null || outFp32 == null) return TbStatus.ErrNullPtr;
            if (block.Length < TbMxfp4BlockBytes || outFp32.Length < TbMxfp4BlockElems) return TbStatus.ErrBufferTooSmall;
            TbStatus st = ValidateFormatDesc(desc);
            if (st != TbStatus.Ok) return st;
            if (desc.Dtype != TbDtype.Mxfp4) return TbStatus.ErrDialectMismatch;

            byte e8m0 = block[0];
            TbFoldedScale fs;
            st = CheckUe8m0SplitScale(e8m0, Ue8m0E2m1Fp32BiasFold, out fs);
            if (st != TbStatus.Ok) return st;
            if (fs.IsNaN && rejectNanScale) return TbStatus.ErrNanScale;

            outFp32FoldScale = fs;
            if (fs.IsNaN) {
                for (int i = 0; i < TbMxfp4BlockElems; i++) outFp32[i] = TbFp32QNaN;
                return TbStatus.Ok;
            }

            int expDelta = (int)e8m0 - TbUe8m0Bias;
            for (int i = 0; i < 16; i++) {
                byte b = block[1 + i];
                uint v0 = E2m1ToFp32Bits((byte)(b & 0x0F));
                uint v1 = E2m1ToFp32Bits((byte)((b >> 4) & 0x0F));
                outFp32[i * 2] = Fp32BitsMulPow2(v0, expDelta);
                outFp32[i * 2 + 1] = Fp32BitsMulPow2(v1, expDelta);
            }
            return TbStatus.Ok;
        }

        internal static TbStatus DecodeMxfp8BlockFp32Bits(
            TbFormatDesc desc,
            byte[] block,
            bool rejectNanScale,
            uint[] outFp32,
            out TbConvStats outStats)
        {
            outStats = null;
            if (desc == null || block == null || outFp32 == null) return TbStatus.ErrNullPtr;
            if (block.Length < TbMxfp8BlockBytes || outFp32.Length < TbMxfp8BlockElems) return TbStatus.ErrBufferTooSmall;
            TbStatus st = ValidateFormatDesc(desc);
            if (st != TbStatus.Ok) return st;
            if (desc.Dtype != TbDtype.Mxfp8) return TbStatus.ErrDialectMismatch;

            byte e8m0 = block[0];
            if (e8m0 == TbUe8m0NaN && rejectNanScale) return TbStatus.ErrNanScale;

            var stats = new TbConvStats { TotalElems = TbMxfp8BlockElems };
            if (e8m0 == TbUe8m0NaN) {
                stats.NanCount = TbMxfp8BlockElems;
                for (int i = 0; i < TbMxfp8BlockElems; i++) outFp32[i] = TbFp32QNaN;
                outStats = stats;
                return TbStatus.Ok;
            }

            int expDelta = (int)e8m0 - TbUe8m0Bias;
            for (int i = 0; i < TbMxfp8BlockElems; i++) {
                byte code = block[1 + i];
                if (Fp8IsNan(code, TbDtype.Fp8E4M3Fn)) {
                    stats.NanCount++;
                    outFp32[i] = TbFp32QNaN;
                } else {
                    if (Fp8IsSubnormal(code, TbDtype.Fp8E4M3Fn)) stats.SubnormalInCount++;
                    uint v;
                    Fp8ToFp32Bits(code, TbDtype.Fp8E4M3Fn, out v);
                    outFp32[i] = Fp32BitsMulPow2(v, expDelta);
                    if (v != 0u && (outFp32[i] & 0x7FFFFFFFu) == 0u) stats.UnderflowZeroCount++;
                    else if ((outFp32[i] & 0x7F800000u) == 0u && (outFp32[i] & 0x007FFFFFu) != 0u) stats.SubnormalOutCount++;
                    stats.ExactCount++;
                }
            }
            outStats = stats;
            return TbStatus.Ok;
        }

        internal static TbStatus DecodeNvfp4BlockFp32Bits(
            TbFormatDesc desc,
            byte[] block,
            uint globalScaleF32Bits,
            bool rejectNan,
            uint[] outFp32)
        {
            if (desc == null || block == null || outFp32 == null) return TbStatus.ErrNullPtr;
            if (block.Length < TbNvfp4BlockBytes || outFp32.Length < TbNvfp4BlockElems) return TbStatus.ErrBufferTooSmall;
            TbStatus st = ValidateFormatDesc(desc);
            if (st != TbStatus.Ok) return st;
            if (desc.Dtype != TbDtype.Nvfp4) return TbStatus.ErrDialectMismatch;

            byte scaleByte = block[0];
            if (Fp8IsNan(scaleByte, TbDtype.Fp8E4M3Fn)) {
                if (rejectNan) return TbStatus.ErrNanScale;
                for (int i = 0; i < TbNvfp4BlockElems; i++) outFp32[i] = TbFp32QNaN;
                return TbStatus.Ok;
            }
            if ((globalScaleF32Bits & 0x7F800000u) == 0x7F800000u &&
                (globalScaleF32Bits & 0x007FFFFFu) != 0u &&
                rejectNan) {
                return TbStatus.ErrNanScale;
            }

            uint scaleF32Bits;
            Fp8ToFp32Bits(scaleByte, TbDtype.Fp8E4M3Fn, out scaleF32Bits);
            float sBlock = BitsToF32(scaleF32Bits);
            float sGlobal = BitsToF32(globalScaleF32Bits);

            for (int i = 0; i < 8; i++) {
                byte b = block[1 + i];
                float v0 = BitsToF32(E2m1ToFp32Bits((byte)(b & 0x0F)));
                float v1 = BitsToF32(E2m1ToFp32Bits((byte)((b >> 4) & 0x0F)));
                outFp32[i * 2] = F32ToBits((v0 * sBlock) * sGlobal);
                outFp32[i * 2 + 1] = F32ToBits((v1 * sBlock) * sGlobal);
            }
            return TbStatus.Ok;
        }

        internal static TbStatus Nvfp4PrefoldScaleE4m3Fn(byte rawScaleE4m3Fn, out byte outPrefolded, out bool outUnderflowZero)
        {
            outPrefolded = 0;
            outUnderflowZero = false;
            if (Fp8IsNan(rawScaleE4m3Fn, TbDtype.Fp8E4M3Fn)) return TbStatus.ErrNanCode;
            if ((rawScaleE4m3Fn & 0x80) != 0) return TbStatus.ErrInvalidScale;
            if (rawScaleE4m3Fn < TbFpmaScaleMinRaw) {
                outPrefolded = 0x00;
                outUnderflowZero = true;
                return TbStatus.Ok;
            }
            outPrefolded = (byte)(rawScaleE4m3Fn - TbFpmaScalePrefoldDelta);
            outUnderflowZero = false;
            return TbStatus.Ok;
        }

        internal static TbStatus Nvfp4FpmaE2m1ToE4m3Fn(byte e2m1Nibble, byte prefoldedScale, bool groupIsZero, out byte outE4m3Fn)
        {
            outE4m3Fn = 0;
            if (prefoldedScale > TbFpmaScaleMaxPrefolded) return TbStatus.ErrInvalidScale;
            int mag = e2m1Nibble & 0x07;
            if (groupIsZero || mag == 0) {
                outE4m3Fn = 0x00;
                return TbStatus.Ok;
            }
            byte sign = (byte)((e2m1Nibble & 0x08) << 4);
            byte off = mag == 1 ? (byte)0x00 : (byte)(mag << 2);
            outE4m3Fn = (byte)(sign | (byte)(prefoldedScale + off));
            return TbStatus.Ok;
        }

        internal static TbStatus CheckFtzCanaryF32(uint observedMinSubnormBits, out bool outFtzDetected)
        {
            outFtzDetected = observedMinSubnormBits != TbFp32MinSubnorm;
            return outFtzDetected ? TbStatus.ErrFtzDetected : TbStatus.Ok;
        }

        internal static TbStatus CheckFtzCanaryFp16Subnorm(ushort observed0x0200Bits, out bool outFtzDetected)
        {
            outFtzDetected = observed0x0200Bits != TbFp16SubnormHalf;
            return outFtzDetected ? TbStatus.ErrFtzDetected : TbStatus.Ok;
        }

        internal static TbStatus DetectHostFtzF32(out bool outFtzDetected)
        {
            float a = BitsToF32(TbFp32MinSubnorm);
            float b = 1.0f;
            float prod = a * b;
            return CheckFtzCanaryF32(F32ToBits(prod), out outFtzDetected);
        }
    }
}
