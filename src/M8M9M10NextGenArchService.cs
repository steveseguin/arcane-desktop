// Pure C# 7.3 / .NET Framework 4.8 port of Wave 14 next-gen architecture oracles:
//   1. M8 NVIDIA Dory2.0-4B ("dory2"): elastic k=1..4 looped GDP, default-trap guard,
//      atomic last_loop KV guard, mini-Dory2 9L FP64 reference & loop_draft verifier
//      (m8_dory2_gdp.h / m8_dory2_gdp.c).
//   2. M9 Nemotron Cascade-3 30B-A3B ("nemotron_h" / "nemotron_h_moe"): Mamba-2 SSM
//      sequential & chunkwise SSD scan, canonical 80-byte LE CRC-32C checkpoint/restore,
//      and fail-closed bounded streaming XML tool-call parser with no-BOS prompt guard
//      (m9_nemotron_h.h / m9_nemotron_h.c).
//   3. M10 GLM-5.3-Flash ("glm5-next" / "glm5next", MIT): canonical arch alias,
//      fingerprint & MIT license validator, KDA/GDN scalar & channel-wise recurrence +
//      chunkwise WY + 80-byte LE CRC-32C checkpoint, sparse NoPE/hybrid MLA + IndexPool
//      top-K + poisoned tail-page guard, and overflow-safe 2x/4x/6x B70 footprint estimator
//      (m10_glm5next.h / m10_glm5next.c).
//
// Silicon status: N/A (CPU-only pure managed C# 7.3 reference oracle).
// Strict rules: managed C# 7.3 only, explicit NaN/Inf checks, pure ASCII.

using System;
using System.Collections.Generic;
using System.Text;

namespace ArcaneDesktop
{
    internal static class NextGenMathHelpers
    {
        internal const uint Crc32cPolyReflected = 0x82F63B78u;

        internal static bool IsFiniteF32(float x)
        {
            return !float.IsNaN(x) && !float.IsInfinity(x);
        }

        internal static bool IsFiniteF64(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }

        internal static uint F32ToU32(float x)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(x), 0);
        }

        internal static float U32ToF32(uint u)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(u), 0);
        }

        internal static ulong F64ToU64(double x)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(x));
        }

        internal static double U64ToF64(ulong u)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)u));
        }

        internal static bool IsNegZeroF64(double x)
        {
            return F64ToU64(x) == 0x8000000000000000UL;
        }

        internal static bool IsPosFiniteF64(double x)
        {
            return IsFiniteF64(x) && x > 0.0;
        }

        internal static double CanonZeroF64(double x)
        {
            return IsNegZeroF64(x) ? 0.0 : x;
        }

        internal static double SigmoidF64(double x)
        {
            if (double.IsNaN(x)) return double.NaN;
            if (double.IsInfinity(x)) return x > 0.0 ? 1.0 : 0.0;
            if (x >= 0.0) {
                return 1.0 / (1.0 + Math.Exp(-x));
            }
            double e = Math.Exp(x);
            return e / (1.0 + e);
        }

        internal static double SoftplusF64(double x)
        {
            if (double.IsNaN(x)) return double.NaN;
            if (x >= 40.0) return x;
            if (x <= -745.0) return 0.0;
            if (x > 0.0) return x + Log1p(Math.Exp(-x));
            return Log1p(Math.Exp(x));
        }

        internal static double Log1p(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            if (x < -1.0) return double.NaN;
            if (x == -1.0) return double.NegativeInfinity;
            if (x == 0.0) return x;
            if (Math.Abs(x) < 0.25) {
                double s = x / (2.0 + x);
                double z = s * s;
                double acc = 1.0 / 35.0;
                for (int denom = 33; denom >= 1; denom -= 2) {
                    acc = (1.0 / denom) + z * acc;
                }
                return 2.0 * s * acc;
            }
            return Math.Log(1.0 + x);
        }

        internal static double SiluF64(double x)
        {
            if (double.IsNaN(x) || x == 0.0) return x;
            if (x >= 0.0) {
                if (double.IsInfinity(x)) return x;
                return x / (1.0 + Math.Exp(-x));
            }
            if (double.IsInfinity(x)) return U64ToF64(0x8000000000000000UL);
            double e = Math.Exp(x);
            return (x * e) / (1.0 + e);
        }

        internal static bool AllFiniteF64(double[] arr, int offset, int count)
        {
            for (int i = 0; i < count; i++) {
                if (!IsFiniteF64(arr[offset + i])) return false;
            }
            return true;
        }

        internal static uint Crc32cUpdate(uint crcState, byte[] data, int offset, int len)
        {
            uint c = ~crcState;
            if (len > 0 && data == null) return crcState;
            for (int i = 0; i < len; i++) {
                c ^= data[offset + i];
                for (int bit = 0; bit < 8; bit++) {
                    c = (c & 1u) != 0u ? (c >> 1) ^ Crc32cPolyReflected : (c >> 1);
                }
            }
            return ~c;
        }

        internal static uint Crc32c(byte[] data, int offset, int len)
        {
            return Crc32cUpdate(0u, data, offset, len);
        }

        internal static void WriteU32Le(byte[] dst, int off, uint v)
        {
            dst[off + 0] = (byte)(v & 0xFFu);
            dst[off + 1] = (byte)((v >> 8) & 0xFFu);
            dst[off + 2] = (byte)((v >> 16) & 0xFFu);
            dst[off + 3] = (byte)((v >> 24) & 0xFFu);
        }

        internal static uint ReadU32Le(byte[] src, int off)
        {
            return (uint)src[off + 0] |
                   ((uint)src[off + 1] << 8) |
                   ((uint)src[off + 2] << 16) |
                   ((uint)src[off + 3] << 24);
        }

        internal static void WriteU64Le(byte[] dst, int off, ulong v)
        {
            WriteU32Le(dst, off, (uint)(v & 0xFFFFFFFFUL));
            WriteU32Le(dst, off + 4, (uint)((v >> 32) & 0xFFFFFFFFUL));
        }

        internal static ulong ReadU64Le(byte[] src, int off)
        {
            return (ulong)ReadU32Le(src, off) | ((ulong)ReadU32Le(src, off + 4) << 32);
        }

        internal static bool AddU32(uint a, uint b, out uint sum)
        {
            if (b > uint.MaxValue - a) {
                sum = 0u;
                return false;
            }
            sum = a + b;
            return true;
        }

        internal static bool MulU32(uint a, uint b, out uint prod)
        {
            if (a != 0u && b > uint.MaxValue / a) {
                prod = 0u;
                return false;
            }
            prod = a * b;
            return true;
        }

        internal static bool AddU64(ulong a, ulong b, out ulong sum)
        {
            if (b > ulong.MaxValue - a) {
                sum = 0UL;
                return false;
            }
            sum = a + b;
            return true;
        }

        internal static bool MulU64(ulong a, ulong b, out ulong prod)
        {
            if (a != 0UL && b > ulong.MaxValue / a) {
                prod = 0UL;
                return false;
            }
            prod = a * b;
            return true;
        }

        internal static void MatvecGgml(double[] x, double[] w, int ne0, int ne1, double[] output)
        {
            for (int j = 0; j < ne1; j++) {
                int off = j * ne0;
                double acc = 0.0;
                for (int i = 0; i < ne0; i++) {
                    acc += x[i] * w[off + i];
                }
                output[j] = acc;
            }
        }

        internal static void RmsNorm(double[] x, double[] w, int len, double eps, double[] output)
        {
            double ss = 0.0;
            for (int i = 0; i < len; i++) ss += x[i] * x[i];
            double inv = 1.0 / Math.Sqrt(ss / len + eps);
            for (int i = 0; i < len; i++) output[i] = x[i] * inv * w[i];
        }

        internal static void GroupRmsNormGated(double[] y, double[] z, double[] w, int len, int nGroups, double eps, double[] output)
        {
            int gsize = len / nGroups;
            for (int g = 0; g < nGroups; g++) {
                int s = g * gsize;
                double ss = 0.0;
                for (int i = 0; i < gsize; i++) {
                    double gv = y[s + i] * SiluF64(z[s + i]);
                    output[s + i] = gv;
                    ss += gv * gv;
                }
                double inv = 1.0 / Math.Sqrt(ss / gsize + eps);
                for (int i = 0; i < gsize; i++) {
                    output[s + i] = output[s + i] * inv * w[s + i];
                }
            }
        }

        internal static void L2Norm(double[] v, int vOff, int len, double eps, double[] output)
        {
            double ss = 0.0;
            for (int i = 0; i < len; i++) {
                double val = v[vOff + i];
                ss += val * val;
            }
            double inv = 1.0 / Math.Sqrt(ss + eps);
            for (int i = 0; i < len; i++) output[i] = v[vOff + i] * inv;
        }
    }

    // =========================================================================
    // Subsystem M8: NVIDIA Dory2.0-4B ("dory2")
    // =========================================================================

    internal enum M8Status
    {
        Ok = 0,
        ErrNull = 1,
        ErrNotInit = 2,
        ErrBadCfg = 3,
        ErrBadLoopCount = 4,
        ErrBadLoopIdx = 5,
        ErrBadKvMode = 6,
        ErrBadToken = 7,
        ErrBadPos = 8,
        ErrKvLeak = 9,
        ErrKvCommitOrder = 10,
        ErrOverflow = 11,
        ErrBufferTooSmall = 12,
        ErrNonFinite = 13,
        ErrBadProb = 14,
        ErrBadGamma = 15,
        ErrSpecMismatch = 16
    }

    internal enum M8KvMode
    {
        PerLoop = 0,
        LastLoop = 1
    }

    internal sealed class M8Dory2Config
    {
        internal uint H { get; set; }
        internal uint Ffn { get; set; }
        internal uint Vocab { get; set; }
        internal uint NInput { get; set; }
        internal uint NRecurrent { get; set; }
        internal uint NOutput { get; set; }
        internal uint NV { get; set; }
        internal uint DV { get; set; }
        internal uint NK { get; set; }
        internal uint DK { get; set; }
        internal uint KConv { get; set; }
        internal uint MHh { get; set; }
        internal uint NQ { get; set; }
        internal uint NKv { get; set; }
        internal uint HeadDim { get; set; }
        internal uint CondH { get; set; }
        internal uint Rank { get; set; }
        internal uint MaxLoops { get; set; }
        internal double RmsEps { get; set; }
        internal double L2Eps { get; set; }
    }

    internal sealed class M8SlotPlanRequest
    {
        internal uint NInput { get; set; }
        internal uint NRecurrent { get; set; }
        internal uint NOutput { get; set; }
        internal uint IGdp { get; set; }
        internal uint IAttn { get; set; }
        internal uint RGdp { get; set; }
        internal uint RAttn { get; set; }
        internal uint OGdp { get; set; }
        internal uint OAttn { get; set; }
        internal uint NumLoops { get; set; }
        internal M8KvMode KvMode { get; set; }
        internal ulong CtxLen { get; set; }
        internal uint AttnKvBytesPerTok { get; set; }
    }

    internal sealed class M8SlotPlan
    {
        internal uint LayerVisits { get; set; }
        internal uint AttnSlots { get; set; }
        internal uint AttnSlotsPerLoopRef { get; set; }
        internal uint GdpSlots { get; set; }
        internal ulong AttnKvBytesTotal { get; set; }
        internal ulong AttnKvBytesSaved { get; set; }
    }

    internal sealed class M8TrapResolution
    {
        internal uint EffectiveLoops { get; set; }
        internal bool TrapDetected { get; set; }
    }

    internal sealed class M8GdpWeights
    {
        internal double[] GdpQ { get; set; }
        internal double[] GdpK { get; set; }
        internal double[] GdpV { get; set; }
        internal double[] GdpZ { get; set; }
        internal double[] GdpA { get; set; }
        internal double[] GdpB { get; set; }
        internal double[] SsmConv1d { get; set; }
        internal double[] SsmALog { get; set; }
        internal double[] SsmDtBias { get; set; }
        internal double[] SsmNorm { get; set; }
        internal double[] SsmOut { get; set; }
    }

    internal sealed class M8LastLoopKvGuard
    {
        internal uint Magic { get; set; }
        internal M8KvMode KvMode { get; set; }
        internal uint KvDim { get; set; }
        internal uint KvCap { get; set; }
        internal bool AllowRingWrap { get; set; }
        internal double[] KFinal { get; set; }
        internal double[] VFinal { get; set; }
        internal ulong[] SlotPosTag { get; set; }
        internal byte[] SlotValid { get; set; }
        internal double[] KStage { get; set; }
        internal double[] VStage { get; set; }
        internal bool StageActive { get; set; }
        internal uint StagePos { get; set; }
        internal uint StageLoopIdx { get; set; }
        internal uint StageKLoops { get; set; }
        internal uint CommittedLen { get; set; }
        internal uint ValidStart { get; set; }
        internal ulong TotalStagedWrites { get; set; }
        internal ulong TotalFinalCommits { get; set; }
        internal ulong RingWraps { get; set; }
        internal ulong LeakRejects { get; set; }
        internal ulong OobRejects { get; set; }
    }

    internal sealed class M8SynthAttnWeights
    {
        internal double[] AttnQ { get; set; }
        internal double[] AttnK { get; set; }
        internal double[] AttnV { get; set; }
        internal double[] AttnO { get; set; }
    }

    internal sealed class M8SynthMlpWeights
    {
        internal double[] FfnUp { get; set; }
        internal double[] FfnDown { get; set; }
    }

    internal sealed class M8SynthLoopCondWeights
    {
        internal double[] BetaW { get; set; }
        internal double[] BetaB { get; set; }
        internal double[] GammaW { get; set; }
        internal double[] GammaB { get; set; }
        internal double[] GateW { get; set; }
        internal double[] GateB { get; set; }
        internal double[] UpProj { get; set; }
        internal double[] DownProj { get; set; }
        internal double[] AdapterGateW { get; set; }
        internal double[] AdapterGateB { get; set; }
    }

    internal sealed class M8SynthModel
    {
        internal uint Magic { get; set; }
        internal M8Dory2Config Cfg { get; set; }
        internal double[] TokenEmbd { get; set; }
        internal double[][] AttnNorm { get; set; }
        internal M8GdpWeights[] Gdp { get; set; }
        internal M8SynthAttnWeights[] Attn { get; set; }
        internal M8SynthMlpWeights[] Mlp { get; set; }
        internal M8SynthLoopCondWeights[] LoopCond { get; set; }
        internal double[] CondFc1W { get; set; }
        internal double[] CondFc1B { get; set; }
        internal double[] CondFc2W { get; set; }
        internal double[] CondFc2B { get; set; }
        internal double[] SeamEntryNorm { get; set; }
        internal double[] SeamInputMix { get; set; }
        internal double[] StateGateW { get; set; }
        internal double[] StateGateB { get; set; }
        internal double StateBaseAlphaRaw { get; set; }
        internal double[] OutputNorm { get; set; }
        internal double[] OutputHead { get; set; }
    }

    internal sealed class M8SynthGdpSlot
    {
        internal double[] S { get; set; } = new double[M8Dory2GdpService.SynthNV * M8Dory2GdpService.SynthDK * M8Dory2GdpService.SynthDV];
        internal double[] Conv { get; set; } = new double[M8Dory2GdpService.SynthKConv * M8Dory2GdpService.SynthConvDim];

        internal void Clear()
        {
            Array.Clear(S, 0, S.Length);
            Array.Clear(Conv, 0, Conv.Length);
        }

        internal void CopyFrom(M8SynthGdpSlot src)
        {
            Buffer.BlockCopy(src.S, 0, S, 0, S.Length * 8);
            Buffer.BlockCopy(src.Conv, 0, Conv, 0, Conv.Length * 8);
        }
    }

    internal sealed class M8SynthCache
    {
        internal uint Magic { get; set; }
        internal M8KvMode KvMode { get; set; }
        internal M8SynthGdpSlot GdpIn { get; } = new M8SynthGdpSlot();
        internal M8SynthGdpSlot[] GdpRec { get; } = new M8SynthGdpSlot[M8Dory2GdpService.MaxLoops];
        internal M8SynthGdpSlot GdpOut { get; } = new M8SynthGdpSlot();
        internal M8LastLoopKvGuard KvIn { get; } = new M8LastLoopKvGuard();
        internal M8LastLoopKvGuard[] KvRec { get; } = new M8LastLoopKvGuard[M8Dory2GdpService.MaxLoops];
        internal M8LastLoopKvGuard KvOut { get; } = new M8LastLoopKvGuard();
        internal uint ActiveAttnSlots { get; set; }
        internal uint ActiveGdpSlots { get; set; }
        internal uint MaxSeenLoops { get; set; }

        internal M8SynthCache()
        {
            for (int i = 0; i < M8Dory2GdpService.MaxLoops; i++) {
                GdpRec[i] = new M8SynthGdpSlot();
                KvRec[i] = new M8LastLoopKvGuard();
            }
        }
    }

    internal sealed class M8LoopDraftStats
    {
        internal uint TokensOut { get; set; }
        internal uint DraftsTotal { get; set; }
        internal uint DraftsAccepted { get; set; }
        internal uint Rollbacks { get; set; }
        internal uint BonusTokens { get; set; }
        internal uint InputSharedLayers { get; set; }
        internal uint NdiffVsBaseline { get; set; }
    }

    internal sealed class M8SpecRejectResult
    {
        internal bool Accepted { get; set; }
        internal bool ZeroDraftSafePath { get; set; }
        internal bool UAcceptClamped { get; set; }
        internal bool UResampleClamped { get; set; }
        internal float UAcceptUsed { get; set; }
        internal float UResampleUsed { get; set; }
        internal double AcceptProb { get; set; }
        internal double ResidualMass { get; set; }
        internal uint EmittedTokenId { get; set; }
    }

    internal static class M8Dory2GdpService
    {
        // Real NVIDIA Dory2.0-4B architectural constants (Spec Sec. 3.1 - 3.5)
        internal const uint RealNInputLayers = 14u;
        internal const uint RealNRecurrentLayers = 24u;
        internal const uint RealNOutputLayers = 14u;
        internal const uint RealTotalLayers = 52u;
        internal const uint RealIGdp = 6u;
        internal const uint RealIAttn = 2u;
        internal const uint RealRGdp = 11u;
        internal const uint RealRAttn = 3u;
        internal const uint RealOGdp = 6u;
        internal const uint RealOAttn = 1u;
        internal const uint RealDefaultTrapLoops = 4u;
        internal const uint RealRecommendedLoops = 2u;
        internal const uint RealMaxLoops = 4u;
        internal const uint RealNV = 96u;
        internal const uint RealDV = 32u;
        internal const uint RealNK = 8u;
        internal const uint RealDK = 64u;
        internal const uint RealMHh = 3u;
        internal const uint RealKConv = 4u;
        internal const uint RealNKv = 8u;
        internal const uint RealHeadDim = 128u;

        // Freestanding bounds
        internal const int MaxLoops = 4;
        internal const uint MaxH = 16u;
        internal const uint MaxFfn = 32u;
        internal const uint MaxNV = 8u;
        internal const uint MaxNK = 4u;
        internal const uint MaxDK = 64u;
        internal const uint MaxDV = 64u;
        internal const uint MaxMHh = 4u;
        internal const uint MaxKConv = 8u;
        internal const uint MaxConvDim = 2048u;
        internal const uint MaxNQ = 8u;
        internal const uint MaxNKv = 4u;
        internal const uint MaxHeadDim = 16u;
        internal const uint MaxCondH = 16u;
        internal const uint MaxRank = 16u;
        internal const uint MaxVocab = 64u;
        internal const uint MaxKvCap = 128u;
        internal const uint MaxGamma = 8u;
        internal const uint MaxSeq = 64u;

        // Synthetic 9L mini-Dory2 dimensions [MODEL_ASSUMPTION]
        internal const int SynthNInput = 3;
        internal const int SynthNRecurrent = 3;
        internal const int SynthNOutput = 3;
        internal const int SynthTotalLayers = 9;
        internal const int SynthH = 4;
        internal const int SynthFfn = 8;
        internal const int SynthVocab = 16;
        internal const int SynthNQ = 2;
        internal const int SynthNKv = 1;
        internal const int SynthHeadDim = 2;
        internal const int SynthKvDim = 2;
        internal const int SynthQDim = 4;
        internal const int SynthNV = 1;
        internal const int SynthDV = 32;
        internal const int SynthNK = 1;
        internal const int SynthDK = 64;
        internal const int SynthMHh = 3;
        internal const int SynthKConv = 4;
        internal const int SynthConvDim = 352;
        internal const int SynthVDim = 32;
        internal const int SynthKDim = 64;
        internal const int SynthCondH = 4;
        internal const int SynthRank = 4;
        internal const int SynthKvCap = 64;

        internal const uint BitsPosZero = 0x00000000u;
        internal const uint BitsNegZero = 0x80000000u;
        internal const uint BitsOneMinusEps = 0x3F7FFFFFu;
        internal const uint MagicKv = 0x4D384B56u;
        internal const uint MagicModel = 0x4D384D44u;
        internal const uint MagicCache = 0x4D384348u;

        internal static string StatusStr(M8Status st)
        {
            switch (st) {
                case M8Status.Ok: return "M8_OK";
                case M8Status.ErrNull: return "M8_ERR_NULL";
                case M8Status.ErrNotInit: return "M8_ERR_NOT_INIT";
                case M8Status.ErrBadCfg: return "M8_ERR_BAD_CFG";
                case M8Status.ErrBadLoopCount: return "M8_ERR_BAD_LOOP_COUNT";
                case M8Status.ErrBadLoopIdx: return "M8_ERR_BAD_LOOP_IDX";
                case M8Status.ErrBadKvMode: return "M8_ERR_BAD_KV_MODE";
                case M8Status.ErrBadToken: return "M8_ERR_BAD_TOKEN";
                case M8Status.ErrBadPos: return "M8_ERR_BAD_POS";
                case M8Status.ErrKvLeak: return "M8_ERR_KV_LEAK";
                case M8Status.ErrKvCommitOrder: return "M8_ERR_KV_COMMIT_ORDER";
                case M8Status.ErrOverflow: return "M8_ERR_OVERFLOW";
                case M8Status.ErrBufferTooSmall: return "M8_ERR_BUFFER_TOO_SMALL";
                case M8Status.ErrNonFinite: return "M8_ERR_NON_FINITE";
                case M8Status.ErrBadProb: return "M8_ERR_BAD_PROB";
                case M8Status.ErrBadGamma: return "M8_ERR_BAD_GAMMA";
                case M8Status.ErrSpecMismatch: return "M8_ERR_SPEC_MISMATCH";
                default: return "M8_ERR_UNKNOWN";
            }
        }

        internal static M8Status ClampUnitF32(float uRaw, out float outU, out bool outClamped)
        {
            outU = 0.0f;
            outClamped = false;
            if (!NextGenMathHelpers.IsFiniteF32(uRaw)) return M8Status.ErrNonFinite;
            uint bits = NextGenMathHelpers.F32ToU32(uRaw);
            if (bits == BitsNegZero) {
                outU = NextGenMathHelpers.U32ToF32(BitsPosZero);
                outClamped = false;
                return M8Status.Ok;
            }
            if (uRaw < 0.0f || uRaw > 1.0f) return M8Status.ErrBadProb;
            float uMax = NextGenMathHelpers.U32ToF32(BitsOneMinusEps);
            if (uRaw > uMax) {
                outU = uMax;
                outClamped = true;
            } else {
                outU = uRaw;
                outClamped = false;
            }
            return M8Status.Ok;
        }

        static ulong Fnv1a64Update(ulong h, byte[] data, int off, int len)
        {
            unchecked {
                for (int i = 0; i < len; i++) {
                    h ^= data[off + i];
                    h *= 0x100000001B3UL;
                }
            }
            return h;
        }

        static ulong Fnv1a64UpdateF64(ulong h, double[] data, int count)
        {
            unchecked {
                for (int i = 0; i < count; i++) {
                    ulong bits = NextGenMathHelpers.F64ToU64(data[i]);
                    for (int b = 0; b < 8; b++) {
                        h ^= (bits >> (b * 8)) & 0xFFUL;
                        h *= 0x100000001B3UL;
                    }
                }
            }
            return h;
        }

        static ulong Fnv1a64UpdateU64(ulong h, ulong[] data, int count)
        {
            unchecked {
                for (int i = 0; i < count; i++) {
                    ulong v = data[i];
                    for (int b = 0; b < 8; b++) {
                        h ^= (v >> (b * 8)) & 0xFFUL;
                        h *= 0x100000001B3UL;
                    }
                }
            }
            return h;
        }

        static ulong Fnv1a64UpdateU32(ulong h, uint v)
        {
            unchecked {
                for (int b = 0; b < 4; b++) {
                    h ^= (v >> (b * 8)) & 0xFFUL;
                    h *= 0x100000001B3UL;
                }
            }
            return h;
        }

        internal static M8Status SoftmaxTempFp64(double[] logits, uint vocabSize, double temperature, double[] outProbs)
        {
            if (logits == null || outProbs == null) return M8Status.ErrNull;
            if (vocabSize == 0u || vocabSize > MaxVocab || logits.Length < vocabSize || outProbs.Length < vocabSize)
                return M8Status.ErrBadCfg;
            if (!NextGenMathHelpers.IsFiniteF64(temperature) || temperature <= 0.0)
                return M8Status.ErrBadCfg;
            if (!NextGenMathHelpers.AllFiniteF64(logits, 0, (int)vocabSize))
                return M8Status.ErrNonFinite;

            double maxV = logits[0];
            for (int i = 1; i < vocabSize; i++) {
                if (logits[i] > maxV) maxV = logits[i];
            }
            double sum = 0.0;
            for (int i = 0; i < vocabSize; i++) {
                double scaled = (logits[i] - maxV) / temperature;
                if (!NextGenMathHelpers.IsFiniteF64(scaled)) return M8Status.ErrNonFinite;
                double e = Math.Exp(scaled);
                if (!NextGenMathHelpers.IsFiniteF64(e)) return M8Status.ErrNonFinite;
                sum += e;
            }
            if (!NextGenMathHelpers.IsFiniteF64(sum) || sum <= 0.0) return M8Status.ErrNonFinite;
            for (int i = 0; i < vocabSize; i++) {
                outProbs[i] = Math.Exp((logits[i] - maxV) / temperature) / sum;
            }
            return M8Status.Ok;
        }

        static bool ComputeConvDim(M8Dory2Config cfg, out uint convDim)
        {
            convDim = 0u;
            uint nvDv, mv, nkDk, mk, tmp;
            if (!NextGenMathHelpers.MulU32(cfg.NV, cfg.DV, out nvDv)) return false;
            if (!NextGenMathHelpers.MulU32(cfg.MHh, nvDv, out mv)) return false;
            if (!NextGenMathHelpers.MulU32(cfg.NK, cfg.DK, out nkDk)) return false;
            if (!NextGenMathHelpers.MulU32(cfg.MHh, nkDk, out mk)) return false;
            if (!NextGenMathHelpers.AddU32(mv, mk, out tmp)) return false;
            if (!NextGenMathHelpers.AddU32(tmp, nkDk, out convDim)) return false;
            return true;
        }

        internal static M8Dory2Config SynthDefaultConfig()
        {
            return new M8Dory2Config {
                H = SynthH,
                Ffn = SynthFfn,
                Vocab = SynthVocab,
                NInput = SynthNInput,
                NRecurrent = SynthNRecurrent,
                NOutput = SynthNOutput,
                NV = SynthNV,
                DV = SynthDV,
                NK = SynthNK,
                DK = SynthDK,
                KConv = SynthKConv,
                MHh = SynthMHh,
                NQ = SynthNQ,
                NKv = SynthNKv,
                HeadDim = SynthHeadDim,
                CondH = SynthCondH,
                Rank = SynthRank,
                MaxLoops = MaxLoops,
                RmsEps = 1.0e-5,
                L2Eps = 1.0e-6
            };
        }

        internal static M8Status ValidateConfig(M8Dory2Config cfg)
        {
            if (cfg == null) return M8Status.ErrNull;
            if (cfg.H == 0u || cfg.H > MaxH) return M8Status.ErrBadCfg;
            if (cfg.Ffn == 0u || cfg.Ffn > MaxFfn) return M8Status.ErrBadCfg;
            if (cfg.Vocab == 0u || cfg.Vocab > MaxVocab) return M8Status.ErrBadCfg;
            if (cfg.NInput == 0u || cfg.NRecurrent == 0u || cfg.NOutput == 0u) return M8Status.ErrBadCfg;
            if (cfg.NV == 0u || cfg.NV > MaxNV) return M8Status.ErrBadCfg;
            if (cfg.NK == 0u || cfg.NK > MaxNK) return M8Status.ErrBadCfg;
            if ((cfg.NV % cfg.NK) != 0u) return M8Status.ErrBadCfg;
            if (cfg.DK == 0u || cfg.DK > MaxDK) return M8Status.ErrBadCfg;
            if (cfg.DV == 0u || cfg.DV > MaxDV || cfg.DV > cfg.DK) return M8Status.ErrBadCfg;
            if (cfg.KConv == 0u || cfg.KConv > MaxKConv) return M8Status.ErrBadCfg;
            if (cfg.MHh == 0u || cfg.MHh > MaxMHh) return M8Status.ErrBadCfg;
            if (cfg.NQ == 0u || cfg.NQ > MaxNQ) return M8Status.ErrBadCfg;
            if (cfg.NKv == 0u || cfg.NKv > MaxNKv) return M8Status.ErrBadCfg;
            if ((cfg.NQ % cfg.NKv) != 0u) return M8Status.ErrBadCfg;
            if (cfg.HeadDim == 0u || cfg.HeadDim > MaxHeadDim) return M8Status.ErrBadCfg;
            if (cfg.CondH == 0u || cfg.CondH > MaxCondH) return M8Status.ErrBadCfg;
            if (cfg.Rank == 0u || cfg.Rank > MaxRank) return M8Status.ErrBadCfg;
            if (cfg.MaxLoops == 0u || cfg.MaxLoops > MaxLoops) return M8Status.ErrBadLoopCount;
            if (!NextGenMathHelpers.IsFiniteF64(cfg.RmsEps) || cfg.RmsEps <= 0.0) return M8Status.ErrBadCfg;
            if (!NextGenMathHelpers.IsFiniteF64(cfg.L2Eps) || cfg.L2Eps <= 0.0) return M8Status.ErrBadCfg;
            uint convDim, tmp;
            if (!ComputeConvDim(cfg, out convDim) || convDim > MaxConvDim) return M8Status.ErrOverflow;
            if (!NextGenMathHelpers.MulU32(cfg.KConv, convDim, out tmp)) return M8Status.ErrOverflow;
            return M8Status.Ok;
        }

        internal static M8Status ValidateLoopCount(uint kLoops, uint maxLoops)
        {
            if (maxLoops == 0u || maxLoops > MaxLoops) return M8Status.ErrBadLoopCount;
            if (kLoops == 0u || kLoops > maxLoops) return M8Status.ErrBadLoopCount;
            return M8Status.Ok;
        }

        internal static M8Status ResolveNumLoopsTrap(
            uint rawGgufNumLoops,
            uint overrideLoops,
            uint maxLoops,
            bool useRecommendedDefault,
            out uint outEffectiveLoops,
            out bool outTrapDetected)
        {
            outEffectiveLoops = 0u;
            outTrapDetected = false;
            M8Status st = ValidateLoopCount(rawGgufNumLoops, maxLoops);
            if (st != M8Status.Ok) return st;

            uint eff;
            if (overrideLoops != 0u) {
                st = ValidateLoopCount(overrideLoops, maxLoops);
                if (st != M8Status.Ok) return st;
                eff = overrideLoops;
            } else if (useRecommendedDefault &&
                       rawGgufNumLoops == RealDefaultTrapLoops &&
                       RealRecommendedLoops <= maxLoops) {
                eff = RealRecommendedLoops;
            } else {
                eff = rawGgufNumLoops;
            }
            outEffectiveLoops = eff;
            outTrapDetected = (rawGgufNumLoops == RealDefaultTrapLoops);
            return M8Status.Ok;
        }

        internal static M8Status PlanKvAndGdpSlots(M8SlotPlanRequest req, out M8SlotPlan plan)
        {
            plan = null;
            if (req == null) return M8Status.ErrNull;
            M8Status st = ValidateLoopCount(req.NumLoops, MaxLoops);
            if (st != M8Status.Ok) return st;
            if (req.KvMode != M8KvMode.PerLoop && req.KvMode != M8KvMode.LastLoop)
                return M8Status.ErrBadKvMode;
            if (req.NInput == 0u || req.NRecurrent == 0u || req.NOutput == 0u)
                return M8Status.ErrBadCfg;

            uint rk, t0, visits;
            if (!NextGenMathHelpers.MulU32(req.NRecurrent, req.NumLoops, out rk) ||
                !NextGenMathHelpers.AddU32(req.NInput, rk, out t0) ||
                !NextGenMathHelpers.AddU32(t0, req.NOutput, out visits))
                return M8Status.ErrOverflow;

            uint rAttnK, attnPerLoop, attnEff;
            if (!NextGenMathHelpers.MulU32(req.RAttn, req.NumLoops, out rAttnK) ||
                !NextGenMathHelpers.AddU32(req.IAttn, rAttnK, out t0) ||
                !NextGenMathHelpers.AddU32(t0, req.OAttn, out attnPerLoop))
                return M8Status.ErrOverflow;

            if (req.KvMode == M8KvMode.LastLoop) {
                if (!NextGenMathHelpers.AddU32(req.IAttn, req.RAttn, out t0) ||
                    !NextGenMathHelpers.AddU32(t0, req.OAttn, out attnEff))
                    return M8Status.ErrOverflow;
            } else {
                attnEff = attnPerLoop;
            }

            uint rGdpK, gdpEff;
            if (!NextGenMathHelpers.MulU32(req.RGdp, req.NumLoops, out rGdpK) ||
                !NextGenMathHelpers.AddU32(req.IGdp, rGdpK, out t0) ||
                !NextGenMathHelpers.AddU32(t0, req.OGdp, out gdpEff))
                return M8Status.ErrOverflow;

            ulong bytesPerSlot, bytesPerLoop, bytesEff;
            if (!NextGenMathHelpers.MulU64(req.CtxLen, req.AttnKvBytesPerTok, out bytesPerSlot) ||
                !NextGenMathHelpers.MulU64(attnPerLoop, bytesPerSlot, out bytesPerLoop) ||
                !NextGenMathHelpers.MulU64(attnEff, bytesPerSlot, out bytesEff))
                return M8Status.ErrOverflow;

            plan = new M8SlotPlan {
                LayerVisits = visits,
                AttnSlots = attnEff,
                AttnSlotsPerLoopRef = attnPerLoop,
                GdpSlots = gdpEff,
                AttnKvBytesTotal = bytesEff,
                AttnKvBytesSaved = bytesPerLoop - bytesEff
            };
            return M8Status.Ok;
        }

        // ---- Subsystem 2: Atomic last_loop KV Guard ----

        static M8Status KvCheckInit(M8LastLoopKvGuard kv)
        {
            if (kv == null) return M8Status.ErrNull;
            if (kv.Magic != MagicKv) return M8Status.ErrNotInit;
            if (kv.KFinal == null || kv.VFinal == null || kv.SlotPosTag == null ||
                kv.SlotValid == null || kv.KStage == null || kv.VStage == null)
                return M8Status.ErrNotInit;
            if (kv.KvDim == 0u || kv.KvCap == 0u) return M8Status.ErrNotInit;
            return M8Status.Ok;
        }

        internal static M8Status KvGuardInit(
            M8LastLoopKvGuard kv,
            M8KvMode kvMode,
            uint kvDim,
            uint kvCap,
            bool allowRingWrap)
        {
            if (kv == null) return M8Status.ErrNull;
            kv.Magic = 0u;
            if (kvMode != M8KvMode.PerLoop && kvMode != M8KvMode.LastLoop) return M8Status.ErrBadKvMode;
            if (kvDim == 0u || kvDim > MaxNKv * MaxHeadDim) return M8Status.ErrBadCfg;
            if (kvCap == 0u || kvCap > MaxKvCap) return M8Status.ErrBadCfg;
            uint totalElems;
            if (!NextGenMathHelpers.MulU32(kvCap, kvDim, out totalElems)) return M8Status.ErrOverflow;

            kv.KFinal = new double[totalElems];
            kv.VFinal = new double[totalElems];
            kv.SlotPosTag = new ulong[kvCap];
            kv.SlotValid = new byte[kvCap];
            kv.KStage = new double[kvDim];
            kv.VStage = new double[kvDim];
            kv.KvMode = kvMode;
            kv.KvDim = kvDim;
            kv.KvCap = kvCap;
            kv.AllowRingWrap = allowRingWrap;
            kv.StageActive = false;
            kv.StagePos = 0u;
            kv.StageLoopIdx = 0u;
            kv.StageKLoops = 0u;
            kv.CommittedLen = 0u;
            kv.ValidStart = 0u;
            kv.TotalStagedWrites = 0UL;
            kv.TotalFinalCommits = 0UL;
            kv.RingWraps = 0UL;
            kv.LeakRejects = 0UL;
            kv.OobRejects = 0UL;
            kv.Magic = MagicKv;
            return M8Status.Ok;
        }

        static M8Status KvCheckPosForWrite(M8LastLoopKvGuard kv, uint pos)
        {
            if (!kv.AllowRingWrap && pos >= kv.KvCap) {
                kv.OobRejects += 1UL;
                return M8Status.ErrBadPos;
            }
            if (pos < kv.CommittedLen) {
                kv.LeakRejects += 1UL;
                return M8Status.ErrKvLeak;
            }
            if (pos != kv.CommittedLen) {
                kv.OobRejects += 1UL;
                return M8Status.ErrBadPos;
            }
            return M8Status.Ok;
        }

        internal static M8Status KvStageLoop(
            M8LastLoopKvGuard kv,
            uint pos,
            uint loopIdx,
            uint kLoops,
            uint maxLoops,
            double[] kVec,
            double[] vVec)
        {
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            if (kVec == null || vVec == null) return M8Status.ErrNull;
            st = ValidateLoopCount(kLoops, maxLoops);
            if (st != M8Status.Ok) return st;
            if (loopIdx >= kLoops) return M8Status.ErrBadLoopIdx;
            if (kv.KvMode == M8KvMode.PerLoop && kLoops != 1u) return M8Status.ErrBadLoopCount;
            st = KvCheckPosForWrite(kv, pos);
            if (st != M8Status.Ok) return st;
            if (kVec.Length < kv.KvDim || vVec.Length < kv.KvDim) return M8Status.ErrBufferTooSmall;
            if (!NextGenMathHelpers.AllFiniteF64(kVec, 0, (int)kv.KvDim) ||
                !NextGenMathHelpers.AllFiniteF64(vVec, 0, (int)kv.KvDim))
                return M8Status.ErrNonFinite;

            Buffer.BlockCopy(kVec, 0, kv.KStage, 0, (int)kv.KvDim * 8);
            Buffer.BlockCopy(vVec, 0, kv.VStage, 0, (int)kv.KvDim * 8);
            kv.StageActive = true;
            kv.StagePos = pos;
            kv.StageLoopIdx = loopIdx;
            kv.StageKLoops = kLoops;
            kv.TotalStagedWrites += 1UL;
            return M8Status.Ok;
        }

        static M8Status KvCommitInternal(M8LastLoopKvGuard kv, uint pos, double[] kSrc, double[] vSrc)
        {
            if (!kv.AllowRingWrap && pos >= kv.KvCap) {
                kv.OobRejects += 1UL;
                return M8Status.ErrBadPos;
            }
            if (pos == uint.MaxValue) return M8Status.ErrOverflow;
            uint slot = pos % kv.KvCap;
            int off = (int)(slot * kv.KvDim);

            if (kv.AllowRingWrap && kv.SlotValid[slot] != 0 && kv.SlotPosTag[slot] != pos)
                kv.RingWraps += 1UL;

            Buffer.BlockCopy(kSrc, 0, kv.KFinal, off * 8, (int)kv.KvDim * 8);
            Buffer.BlockCopy(vSrc, 0, kv.VFinal, off * 8, (int)kv.KvDim * 8);
            kv.SlotPosTag[slot] = pos;
            kv.SlotValid[slot] = 1;
            kv.CommittedLen = pos + 1u;
            // Issue #937: keep valid_start monotonic on append so truncate+refill can never expose evicted slots.
            if (kv.CommittedLen > kv.KvCap) {
                uint minValid = kv.CommittedLen - kv.KvCap;
                if (minValid > kv.ValidStart) kv.ValidStart = minValid;
            }
            kv.StageActive = false;
            kv.StagePos = 0u;
            kv.StageLoopIdx = 0u;
            kv.StageKLoops = 0u;
            kv.TotalFinalCommits += 1UL;
            return M8Status.Ok;
        }

        internal static M8Status KvCommitFinalLoop(
            M8LastLoopKvGuard kv,
            uint pos,
            uint loopIdx,
            uint kLoops,
            uint maxLoops)
        {
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            st = ValidateLoopCount(kLoops, maxLoops);
            if (st != M8Status.Ok) return st;
            if (loopIdx >= kLoops) return M8Status.ErrBadLoopIdx;
            if (kv.KvMode == M8KvMode.LastLoop && loopIdx < kLoops - 1u) {
                kv.LeakRejects += 1UL;
                return M8Status.ErrKvLeak;
            }
            st = KvCheckPosForWrite(kv, pos);
            if (st != M8Status.Ok) return st;
            if (!kv.StageActive || kv.StagePos != pos ||
                kv.StageLoopIdx != loopIdx || kv.StageKLoops != kLoops)
                return M8Status.ErrKvCommitOrder;
            return KvCommitInternal(kv, pos, kv.KStage, kv.VStage);
        }

        internal static M8Status KvWriteDirectChecked(
            M8LastLoopKvGuard kv,
            uint pos,
            uint loopIdx,
            uint kLoops,
            uint maxLoops,
            double[] kVec,
            double[] vVec)
        {
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            if (kVec == null || vVec == null) return M8Status.ErrNull;
            st = ValidateLoopCount(kLoops, maxLoops);
            if (st != M8Status.Ok) return st;
            if (loopIdx >= kLoops) return M8Status.ErrBadLoopIdx;
            if (kv.KvMode == M8KvMode.LastLoop && loopIdx < kLoops - 1u) {
                kv.LeakRejects += 1UL;
                return M8Status.ErrKvLeak;
            }
            if (kv.KvMode == M8KvMode.PerLoop && kLoops != 1u) return M8Status.ErrBadLoopCount;
            st = KvCheckPosForWrite(kv, pos);
            if (st != M8Status.Ok) return st;
            if (kVec.Length < kv.KvDim || vVec.Length < kv.KvDim) return M8Status.ErrBufferTooSmall;
            if (!NextGenMathHelpers.AllFiniteF64(kVec, 0, (int)kv.KvDim) ||
                !NextGenMathHelpers.AllFiniteF64(vVec, 0, (int)kv.KvDim))
                return M8Status.ErrNonFinite;
            return KvCommitInternal(kv, pos, kVec, vVec);
        }

        internal static M8Status KvReadForAttn(
            M8LastLoopKvGuard kv,
            uint queryPos,
            uint t,
            out double[] kBuf,
            out double[] vBuf,
            out int offset)
        {
            kBuf = null;
            vBuf = null;
            offset = 0;
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            if (t > queryPos) return M8Status.ErrBadPos;
            if (!kv.AllowRingWrap && t >= kv.KvCap) return M8Status.ErrBadPos;
            if (t == queryPos && kv.StageActive && kv.StagePos == queryPos) {
                kBuf = kv.KStage;
                vBuf = kv.VStage;
                offset = 0;
                return M8Status.Ok;
            }
            if (t < kv.ValidStart || t >= kv.CommittedLen) return M8Status.ErrBadPos;
            uint slot = t % kv.KvCap;
            if (kv.SlotValid[slot] == 0 || kv.SlotPosTag[slot] != t) return M8Status.ErrBadPos;
            kBuf = kv.KFinal;
            vBuf = kv.VFinal;
            offset = (int)(slot * kv.KvDim);
            return M8Status.Ok;
        }

        internal static M8Status KvTruncate(M8LastLoopKvGuard kv, uint keepLen)
        {
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            if (keepLen < kv.ValidStart || keepLen > kv.CommittedLen) return M8Status.ErrBadPos;
            for (uint t = keepLen; t < kv.CommittedLen; t++) {
                uint slot = t % kv.KvCap;
                if (kv.SlotPosTag[slot] == t) {
                    kv.SlotValid[slot] = 0;
                    kv.SlotPosTag[slot] = 0UL;
                    int off = (int)(slot * kv.KvDim);
                    Array.Clear(kv.KFinal, off, (int)kv.KvDim);
                    Array.Clear(kv.VFinal, off, (int)kv.KvDim);
                }
            }
            kv.CommittedLen = keepLen;
            kv.StageActive = false;
            kv.StagePos = 0u;
            kv.StageLoopIdx = 0u;
            kv.StageKLoops = 0u;
            return M8Status.Ok;
        }

        internal static M8Status KvFinalDigest(M8LastLoopKvGuard kv, out ulong hashOut)
        {
            hashOut = 0UL;
            M8Status st = KvCheckInit(kv);
            if (st != M8Status.Ok) return st;
            int totalElems = (int)(kv.KvCap * kv.KvDim);
            ulong h = 0xCBF29CE484222325UL;
            h = Fnv1a64UpdateF64(h, kv.KFinal, totalElems);
            h = Fnv1a64UpdateF64(h, kv.VFinal, totalElems);
            h = Fnv1a64UpdateU64(h, kv.SlotPosTag, (int)kv.KvCap);
            h = Fnv1a64Update(h, kv.SlotValid, 0, (int)kv.KvCap);
            h = Fnv1a64UpdateU32(h, kv.CommittedLen);
            h = Fnv1a64UpdateU32(h, kv.ValidStart);
            hashOut = h;
            return M8Status.Ok;
        }

        // ---- Subsystem 3: GDP Householder Kernel & Mini-Dory2 9L Reference ----

        internal static M8Status GdpHouseholderStepFp64(
            M8Dory2Config cfg,
            double[] x,
            double[] stateS,
            int stateSOff,
            double[] convState,
            int convStateOff,
            M8GdpWeights w,
            bool zeroPadVToDk,
            double[] outY,
            double[] outS,
            int outSOff,
            double[] outConv,
            int outConvOff)
        {
            if (cfg == null || x == null || stateS == null || convState == null ||
                w == null || outY == null || outS == null || outConv == null)
                return M8Status.ErrNull;
            if (w.GdpQ == null || w.GdpK == null || w.GdpV == null || w.GdpZ == null ||
                w.GdpA == null || w.GdpB == null || w.SsmConv1d == null ||
                w.SsmALog == null || w.SsmDtBias == null || w.SsmNorm == null || w.SsmOut == null)
                return M8Status.ErrNull;

            M8Status st = ValidateConfig(cfg);
            if (st != M8Status.Ok) return st;

            int h = (int)cfg.H;
            int nV = (int)cfg.NV;
            int dV = (int)cfg.DV;
            int nK = (int)cfg.NK;
            int dK = (int)cfg.DK;
            int mHh = (int)cfg.MHh;
            int kConv = (int)cfg.KConv;
            int vDim = nV * dV;
            int kDim = nK * dK;
            int mVDim = mHh * vDim;
            int mKDim = mHh * kDim;
            int convDim = mVDim + mKDim + kDim;
            int mNv = mHh * nV;
            int vPerGrp = nV / nK;
            int dVEff = zeroPadVToDk ? dK : dV;
            int sElems = nV * dK * dV;
            int sWorkElems = nV * dK * dVEff;
            int cElems = kConv * convDim;

            if (!NextGenMathHelpers.AllFiniteF64(x, 0, h) ||
                !NextGenMathHelpers.AllFiniteF64(stateS, stateSOff, sElems) ||
                !NextGenMathHelpers.AllFiniteF64(convState, convStateOff, cElems))
                return M8Status.ErrNonFinite;

            var qRaw = new double[kDim];
            var kRaw = new double[mKDim];
            var vRaw = new double[mVDim];
            var z = new double[vDim];
            var aRaw = new double[nV];
            var bRaw = new double[mNv];
            var convIn = new double[convDim];
            var convOut = new double[convDim];
            var nextConv = new double[cElems];
            var stateWork = new double[sWorkElems];
            var qNorm = new double[dK];
            var kNorm = new double[dK];
            var vJ = new double[dVEff];
            var stK = new double[dVEff];
            var err = new double[dVEff];
            var logDecay = new double[nV];
            var betas = new double[mNv];
            var yAll = new double[vDim];
            var yg = new double[vDim];
            var outTmp = new double[h];

            NextGenMathHelpers.MatvecGgml(x, w.GdpQ, h, kDim, qRaw);
            NextGenMathHelpers.MatvecGgml(x, w.GdpK, h, mKDim, kRaw);
            NextGenMathHelpers.MatvecGgml(x, w.GdpV, h, mVDim, vRaw);
            NextGenMathHelpers.MatvecGgml(x, w.GdpZ, h, vDim, z);
            NextGenMathHelpers.MatvecGgml(x, w.GdpA, h, nV, aRaw);
            NextGenMathHelpers.MatvecGgml(x, w.GdpB, h, mNv, bRaw);

            // Exact conv1d channel order: [v_0..v_{m-1}, k_0..k_{m-1}, q]
            Buffer.BlockCopy(vRaw, 0, convIn, 0, mVDim * 8);
            Buffer.BlockCopy(kRaw, 0, convIn, mVDim * 8, mKDim * 8);
            Buffer.BlockCopy(qRaw, 0, convIn, (mVDim + mKDim) * 8, kDim * 8);

            for (int tap = 0; tap + 1 < kConv; tap++) {
                Buffer.BlockCopy(convState, (convStateOff + (tap + 1) * convDim) * 8,
                    nextConv, tap * convDim * 8, convDim * 8);
            }
            Buffer.BlockCopy(convIn, 0, nextConv, (kConv - 1) * convDim * 8, convDim * 8);

            for (int ch = 0; ch < convDim; ch++) {
                double acc = 0.0;
                int wbase = ch * kConv;
                for (int tap = 0; tap < kConv; tap++) {
                    acc += nextConv[tap * convDim + ch] * w.SsmConv1d[wbase + tap];
                }
                convOut[ch] = NextGenMathHelpers.SiluF64(acc);
            }

            for (int hv = 0; hv < nV; hv++) {
                logDecay[hv] = -Math.Exp(w.SsmALog[hv]) * NextGenMathHelpers.SoftplusF64(aRaw[hv] + w.SsmDtBias[hv]);
            }
            for (int j = 0; j < mNv; j++) {
                betas[j] = NextGenMathHelpers.SigmoidF64(bRaw[j]);
            }

            for (int hv = 0; hv < nV; hv++) {
                int sSrcBase = stateSOff + hv * dK * dV;
                int sDstBase = hv * dK * dVEff;
                for (int r = 0; r < dK; r++) {
                    int rowSrc = sSrcBase + r * dV;
                    int rowDst = sDstBase + r * dVEff;
                    for (int c = 0; c < dV; c++) stateWork[rowDst + c] = stateS[rowSrc + c];
                }
            }

            double invSqrtDk = 1.0 / Math.Sqrt(dK);
            int kBase = mVDim;
            int qBase = mVDim + mKDim;

            for (int hv = 0; hv < nV; hv++) {
                int sBase = hv * dK * dVEff;
                int hk = hv / vPerGrp;
                NextGenMathHelpers.L2Norm(convOut, qBase + hk * dK, dK, cfg.L2Eps, qNorm);

                for (int j = 0; j < mHh; j++) {
                    int kOff = kBase + (j * nK + hk) * dK;
                    int vOff = (j * nV + hv) * dV;
                    double betaJ = betas[j * nV + hv];

                    // Decay exp(g) applied ONLY on Householder step j == 0
                    if (j == 0) {
                        double dec = Math.Exp(logDecay[hv]);
                        for (int r = 0; r < dK; r++) {
                            int rowOff = sBase + r * dVEff;
                            for (int c = 0; c < dVEff; c++) stateWork[rowOff + c] *= dec;
                        }
                    }

                    NextGenMathHelpers.L2Norm(convOut, kOff, dK, cfg.L2Eps, kNorm);
                    for (int c = 0; c < dV; c++) vJ[c] = convOut[vOff + c];
                    for (int c = dV; c < dVEff; c++) vJ[c] = 0.0;

                    Array.Clear(stK, 0, dVEff);
                    for (int r = 0; r < dK; r++) {
                        double kr = kNorm[r];
                        int rowOff = sBase + r * dVEff;
                        for (int c = 0; c < dVEff; c++) stK[c] += stateWork[rowOff + c] * kr;
                    }
                    for (int c = 0; c < dVEff; c++) err[c] = betaJ * (vJ[c] - stK[c]);

                    for (int r = 0; r < dK; r++) {
                        double kr = kNorm[r];
                        int rowOff = sBase + r * dVEff;
                        for (int c = 0; c < dVEff; c++) stateWork[rowOff + c] += kr * err[c];
                    }

                    // Output read y = S^T q * d_k^(-0.5) ONLY on j == m_hh - 1
                    if (j == mHh - 1) {
                        for (int c = 0; c < dV; c++) {
                            double acc = 0.0;
                            for (int r = 0; r < dK; r++) acc += stateWork[sBase + r * dVEff + c] * qNorm[r];
                            yAll[hv * dV + c] = acc * invSqrtDk;
                        }
                    }
                }
            }

            int nGroups = (vDim % 8) == 0 ? 8 : 1;
            NextGenMathHelpers.GroupRmsNormGated(yAll, z, w.SsmNorm, vDim, nGroups, cfg.RmsEps, yg);
            NextGenMathHelpers.MatvecGgml(yg, w.SsmOut, vDim, h, outTmp);

            if (!NextGenMathHelpers.AllFiniteF64(outTmp, 0, h) ||
                !NextGenMathHelpers.AllFiniteF64(stateWork, 0, sWorkElems) ||
                !NextGenMathHelpers.AllFiniteF64(nextConv, 0, cElems))
                return M8Status.ErrNonFinite;

            Buffer.BlockCopy(outTmp, 0, outY, 0, h * 8);
            for (int hv = 0; hv < nV; hv++) {
                int sSrcBase = hv * dK * dVEff;
                int sDstBase = outSOff + hv * dK * dV;
                for (int r = 0; r < dK; r++) {
                    Buffer.BlockCopy(stateWork, (sSrcBase + r * dVEff) * 8,
                        outS, (sDstBase + r * dV) * 8, dV * 8);
                }
            }
            Buffer.BlockCopy(nextConv, 0, outConv, outConvOff * 8, cElems * 8);
            return M8Status.Ok;
        }

        internal static M8Status GdpLoopedBlockStepFp64(
            M8Dory2Config cfg,
            uint kLoops,
            double[] xIn,
            M8GdpWeights w,
            double[] perLoopS,
            double[] perLoopConv,
            double[] outY)
        {
            if (cfg == null || xIn == null || w == null || perLoopS == null || perLoopConv == null || outY == null)
                return M8Status.ErrNull;
            M8Status st = ValidateConfig(cfg);
            if (st != M8Status.Ok) return st;
            st = ValidateLoopCount(kLoops, cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            uint convDim;
            if (!ComputeConvDim(cfg, out convDim)) return M8Status.ErrOverflow;
            int sStride = (int)(cfg.NV * cfg.DK * cfg.DV);
            int cStride = (int)(cfg.KConv * convDim);
            int h = (int)cfg.H;
            var cur = new double[h];
            var sub = new double[h];
            Buffer.BlockCopy(xIn, 0, cur, 0, h * 8);

            for (int li = 0; li < kLoops; li++) {
                st = GdpHouseholderStepFp64(cfg, cur, perLoopS, li * sStride, perLoopConv, li * cStride,
                    w, false, sub, perLoopS, li * sStride, perLoopConv, li * cStride);
                if (st != M8Status.Ok) return st;
                for (int i = 0; i < h; i++) cur[i] += sub[i];
            }
            Buffer.BlockCopy(cur, 0, outY, 0, h * 8);
            return M8Status.Ok;
        }

        static ulong Sm64Next(ref ulong state)
        {
            unchecked {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        static double[] AllocSym(ref ulong rng, int n, double scale)
        {
            var arr = new double[n];
            for (int i = 0; i < n; i++) {
                ulong r = Sm64Next(ref rng) >> 11;
                double u = r * (1.0 / 9007199254740992.0);
                arr[i] = (2.0 * u - 1.0) * scale;
            }
            return arr;
        }

        static double[] AllocConst(int n, double val)
        {
            var arr = new double[n];
            for (int i = 0; i < n; i++) arr[i] = val;
            return arr;
        }

        internal static M8SynthModel InitSynthModel(ulong seed, bool nonzeroLoopCond)
        {
            ulong rng = seed;
            var m = new M8SynthModel {
                Cfg = SynthDefaultConfig(),
                TokenEmbd = AllocSym(ref rng, SynthVocab * SynthH, 0.45),
                AttnNorm = new double[SynthTotalLayers][],
                Gdp = new M8GdpWeights[3],
                Attn = new M8SynthAttnWeights[3],
                Mlp = new M8SynthMlpWeights[3],
                LoopCond = new M8SynthLoopCondWeights[6]
            };
            for (int l = 0; l < SynthTotalLayers; l++) m.AttnNorm[l] = AllocConst(SynthH, 1.0);
            for (int s = 0; s < 3; s++) {
                m.Gdp[s] = new M8GdpWeights {
                    GdpQ = AllocSym(ref rng, SynthH * SynthKDim, 0.25),
                    GdpK = AllocSym(ref rng, SynthH * SynthMHh * SynthKDim, 0.20),
                    GdpV = AllocSym(ref rng, SynthH * SynthMHh * SynthVDim, 0.25),
                    GdpZ = AllocSym(ref rng, SynthH * SynthVDim, 0.25),
                    GdpA = AllocSym(ref rng, SynthH * SynthNV, 0.25),
                    GdpB = AllocSym(ref rng, SynthH * SynthMHh * SynthNV, 0.25),
                    SsmConv1d = AllocSym(ref rng, SynthConvDim * SynthKConv, 0.25),
                    SsmALog = AllocConst(SynthNV, -0.7),
                    SsmDtBias = AllocConst(SynthNV, 0.1),
                    SsmNorm = AllocConst(SynthVDim, 1.0),
                    SsmOut = AllocSym(ref rng, SynthVDim * SynthH, 0.25)
                };
                m.Attn[s] = new M8SynthAttnWeights {
                    AttnQ = AllocSym(ref rng, SynthH * SynthQDim, 0.35),
                    AttnK = AllocSym(ref rng, SynthH * SynthKvDim, 0.35),
                    AttnV = AllocSym(ref rng, SynthH * SynthKvDim, 0.35),
                    AttnO = AllocSym(ref rng, SynthQDim * SynthH, 0.35)
                };
                m.Mlp[s] = new M8SynthMlpWeights {
                    FfnUp = AllocSym(ref rng, SynthH * SynthFfn, 0.35),
                    FfnDown = AllocSym(ref rng, SynthFfn * SynthH, 0.35)
                };
            }
            for (int l = 0; l < 6; l++) {
                if (nonzeroLoopCond) {
                    m.LoopCond[l] = new M8SynthLoopCondWeights {
                        BetaW = AllocSym(ref rng, SynthCondH * SynthH, 0.18),
                        BetaB = AllocSym(ref rng, SynthH, 0.05),
                        GammaW = AllocSym(ref rng, SynthCondH * SynthH, 0.18),
                        GammaB = AllocSym(ref rng, SynthH, 0.05),
                        GateW = AllocSym(ref rng, SynthCondH * SynthH, 0.18),
                        GateB = AllocSym(ref rng, SynthH, 0.05),
                        UpProj = AllocSym(ref rng, SynthH * SynthRank, 0.20),
                        DownProj = AllocSym(ref rng, SynthRank * SynthH, 0.20),
                        AdapterGateW = AllocSym(ref rng, SynthCondH * SynthRank, 0.25),
                        AdapterGateB = AllocSym(ref rng, SynthRank, 0.05)
                    };
                } else {
                    m.LoopCond[l] = new M8SynthLoopCondWeights {
                        BetaW = new double[SynthCondH * SynthH],
                        BetaB = new double[SynthH],
                        GammaW = new double[SynthCondH * SynthH],
                        GammaB = new double[SynthH],
                        GateW = new double[SynthCondH * SynthH],
                        GateB = new double[SynthH],
                        UpProj = AllocSym(ref rng, SynthH * SynthRank, 0.15),
                        DownProj = AllocSym(ref rng, SynthRank * SynthH, 0.15),
                        AdapterGateW = new double[SynthCondH * SynthRank],
                        AdapterGateB = new double[SynthRank]
                    };
                }
            }
            m.CondFc1W = AllocSym(ref rng, 4 * SynthCondH, 0.35);
            m.CondFc1B = new double[SynthCondH];
            m.CondFc2W = AllocSym(ref rng, SynthCondH * SynthCondH, 0.35);
            m.CondFc2B = new double[SynthCondH];
            m.SeamEntryNorm = AllocConst(SynthH, 1.0);
            if (nonzeroLoopCond) {
                m.SeamInputMix = AllocSym(ref rng, SynthCondH * SynthH, 0.20);
                m.StateGateW = AllocSym(ref rng, SynthH * SynthH, 0.25);
                m.StateGateB = AllocSym(ref rng, SynthH, 0.10);
            } else {
                m.SeamInputMix = new double[SynthCondH * SynthH];
                m.StateGateW = new double[SynthH * SynthH];
                m.StateGateB = new double[SynthH];
            }
            m.StateBaseAlphaRaw = 0.54132485461291802;
            m.OutputNorm = AllocConst(SynthH, 1.0);
            m.OutputHead = AllocSym(ref rng, SynthH * SynthVocab, 0.45);
            m.Magic = MagicModel;
            return m;
        }

        internal static M8Status InitSynthCache(M8SynthCache cache, M8KvMode kvMode)
        {
            if (cache == null) return M8Status.ErrNull;
            cache.Magic = 0u;
            if (kvMode != M8KvMode.PerLoop && kvMode != M8KvMode.LastLoop) return M8Status.ErrBadKvMode;
            cache.GdpIn.Clear();
            cache.GdpOut.Clear();
            for (int li = 0; li < MaxLoops; li++) cache.GdpRec[li].Clear();

            M8Status st = KvGuardInit(cache.KvIn, M8KvMode.PerLoop, SynthKvDim, SynthKvCap, false);
            if (st != M8Status.Ok) return st;
            for (int li = 0; li < MaxLoops; li++) {
                st = KvGuardInit(cache.KvRec[li], kvMode, SynthKvDim, SynthKvCap, false);
                if (st != M8Status.Ok) return st;
            }
            st = KvGuardInit(cache.KvOut, M8KvMode.PerLoop, SynthKvDim, SynthKvCap, false);
            if (st != M8Status.Ok) return st;

            cache.KvMode = kvMode;
            cache.ActiveAttnSlots = 0u;
            cache.ActiveGdpSlots = 0u;
            cache.MaxSeenLoops = 0u;
            cache.Magic = MagicCache;
            return M8Status.Ok;
        }

        static double[] LoopConditioner(M8SynthModel m, double progress, double budget)
        {
            var feats = new double[4];
            feats[0] = Math.Cos(100.0 * progress);
            feats[1] = Math.Sin(100.0 * progress);
            feats[2] = Math.Cos(100.0 * budget);
            feats[3] = Math.Sin(100.0 * budget);
            var h1 = new double[SynthCondH];
            var outCond = new double[SynthCondH];
            NextGenMathHelpers.MatvecGgml(feats, m.CondFc1W, 4, SynthCondH, h1);
            for (int i = 0; i < SynthCondH; i++) h1[i] = NextGenMathHelpers.SiluF64(h1[i] + m.CondFc1B[i]);
            NextGenMathHelpers.MatvecGgml(h1, m.CondFc2W, SynthCondH, SynthCondH, outCond);
            for (int i = 0; i < SynthCondH; i++) outCond[i] += m.CondFc2B[i];
            return outCond;
        }

        static M8Status NopeAttnStep(
            double[] x,
            M8SynthAttnWeights aw,
            M8LastLoopKvGuard kv,
            uint pos,
            uint loopIdx,
            uint kLoops,
            uint maxLoops,
            double[] outSub)
        {
            var q = new double[SynthQDim];
            var k = new double[SynthKvDim];
            var v = new double[SynthKvDim];
            var scores = new double[SynthKvCap];
            var attnOut = new double[SynthQDim];
            double invSqrt = 1.0 / Math.Sqrt(SynthHeadDim);
            int qPerKv = SynthNQ / SynthNKv;

            NextGenMathHelpers.MatvecGgml(x, aw.AttnQ, SynthH, SynthQDim, q);
            NextGenMathHelpers.MatvecGgml(x, aw.AttnK, SynthH, SynthKvDim, k);
            NextGenMathHelpers.MatvecGgml(x, aw.AttnV, SynthH, SynthKvDim, v);

            M8Status st = KvStageLoop(kv, pos, loopIdx, kLoops, maxLoops, k, v);
            if (st != M8Status.Ok) return st;

            for (int hq = 0; hq < SynthNQ; hq++) {
                int hkv = hq / qPerKv;
                int qOff = hq * SynthHeadDim;
                int kOff = hkv * SynthHeadDim;
                double maxS = 0.0;
                double denom = 0.0;

                for (uint t = 0u; t <= pos; t++) {
                    double[] kt, vt;
                    int off;
                    st = KvReadForAttn(kv, pos, t, out kt, out vt, out off);
                    if (st != M8Status.Ok) return st;
                    double dot = 0.0;
                    for (int i = 0; i < SynthHeadDim; i++) dot += q[qOff + i] * kt[off + kOff + i];
                    scores[t] = dot * invSqrt;
                    if (t == 0u || scores[t] > maxS) maxS = scores[t];
                }
                for (uint t = 0u; t <= pos; t++) {
                    scores[t] = Math.Exp(scores[t] - maxS);
                    denom += scores[t];
                }
                for (uint t = 0u; t <= pos; t++) {
                    double[] kt, vt;
                    int off;
                    double p = scores[t] / denom;
                    st = KvReadForAttn(kv, pos, t, out kt, out vt, out off);
                    if (st != M8Status.Ok) return st;
                    for (int i = 0; i < SynthHeadDim; i++) attnOut[qOff + i] += p * vt[off + kOff + i];
                }
            }

            if (kv.KvMode == M8KvMode.PerLoop || loopIdx == kLoops - 1u) {
                st = KvCommitFinalLoop(kv, pos, loopIdx, kLoops, maxLoops);
                if (st != M8Status.Ok) return st;
            }
            NextGenMathHelpers.MatvecGgml(attnOut, aw.AttnO, SynthQDim, SynthH, outSub);
            return M8Status.Ok;
        }

        static M8Status ApplySynthBlock(
            M8SynthModel m,
            double[] x,
            int layerIdx,
            int stageIdx,
            int loopIdx,
            uint kLoops,
            uint pos,
            double[] cond,
            M8SynthCache cache,
            double[] outX)
        {
            var xn = new double[SynthH];
            var gateOut = new double[SynthH];
            var sub = new double[SynthH];
            NextGenMathHelpers.RmsNorm(x, m.AttnNorm[layerIdx], SynthH, m.Cfg.RmsEps, xn);
            for (int i = 0; i < SynthH; i++) gateOut[i] = 1.0;

            if (cond != null && layerIdx >= SynthNInput) {
                M8SynthLoopCondWeights lc = m.LoopCond[layerIdx - SynthNInput];
                var gam = new double[SynthH];
                var bet = new double[SynthH];
                var gat = new double[SynthH];
                var ua = new double[SynthRank];
                var ag = new double[SynthRank];
                var ad = new double[SynthH];

                NextGenMathHelpers.MatvecGgml(cond, lc.GammaW, SynthCondH, SynthH, gam);
                NextGenMathHelpers.MatvecGgml(cond, lc.BetaW, SynthCondH, SynthH, bet);
                NextGenMathHelpers.MatvecGgml(cond, lc.GateW, SynthCondH, SynthH, gat);
                for (int i = 0; i < SynthH; i++) xn[i] = xn[i] * (1.0 + gam[i] + lc.GammaB[i]) + (bet[i] + lc.BetaB[i]);
                NextGenMathHelpers.MatvecGgml(xn, lc.UpProj, SynthH, SynthRank, ua);
                NextGenMathHelpers.MatvecGgml(cond, lc.AdapterGateW, SynthCondH, SynthRank, ag);
                for (int i = 0; i < SynthRank; i++) ua[i] = NextGenMathHelpers.SiluF64(ua[i]) * (ag[i] + lc.AdapterGateB[i]);
                NextGenMathHelpers.MatvecGgml(ua, lc.DownProj, SynthRank, SynthH, ad);
                for (int i = 0; i < SynthH; i++) {
                    xn[i] += ad[i];
                    gateOut[i] = 1.0 + gat[i] + lc.GateB[i];
                }
            }

            int kind = layerIdx % 3;
            M8Status st;
            if (kind == 0) {
                M8SynthGdpSlot gs = stageIdx == 0 ? cache.GdpIn : (stageIdx == 1 ? cache.GdpRec[loopIdx] : cache.GdpOut);
                st = GdpHouseholderStepFp64(m.Cfg, xn, gs.S, 0, gs.Conv, 0, m.Gdp[stageIdx], false, sub, gs.S, 0, gs.Conv, 0);
                if (st != M8Status.Ok) return st;
            } else if (kind == 1) {
                M8LastLoopKvGuard kv;
                uint effLoop = 0u;
                uint effK = 1u;
                if (stageIdx == 0) {
                    kv = cache.KvIn;
                } else if (stageIdx == 1) {
                    if (cache.KvMode == M8KvMode.LastLoop) {
                        kv = cache.KvRec[0];
                        effLoop = (uint)loopIdx;
                        effK = kLoops;
                    } else {
                        kv = cache.KvRec[loopIdx];
                    }
                } else {
                    kv = cache.KvOut;
                }
                st = NopeAttnStep(xn, m.Attn[stageIdx], kv, pos, effLoop, effK, m.Cfg.MaxLoops, sub);
                if (st != M8Status.Ok) return st;
            } else {
                var mid = new double[SynthFfn];
                NextGenMathHelpers.MatvecGgml(xn, m.Mlp[stageIdx].FfnUp, SynthH, SynthFfn, mid);
                for (int i = 0; i < SynthFfn; i++) {
                    double v = mid[i] > 0.0 ? mid[i] : 0.0;
                    mid[i] = v * v;
                }
                NextGenMathHelpers.MatvecGgml(mid, m.Mlp[stageIdx].FfnDown, SynthFfn, SynthH, sub);
            }

            for (int i = 0; i < SynthH; i++) outX[i] = x[i] + gateOut[i] * sub[i];
            return M8Status.Ok;
        }

        internal static M8Status InputStepFp64(M8SynthModel model, uint tokenId, uint pos, M8SynthCache cache, double[] outHIn)
        {
            if (model == null || cache == null || outHIn == null) return M8Status.ErrNull;
            if (model.Magic != MagicModel || cache.Magic != MagicCache) return M8Status.ErrNotInit;
            if (tokenId >= model.Cfg.Vocab) return M8Status.ErrBadToken;
            if (pos >= SynthKvCap) return M8Status.ErrBadPos;

            var x = new double[SynthH];
            var nextX = new double[SynthH];
            Buffer.BlockCopy(model.TokenEmbd, (int)(tokenId * SynthH) * 8, x, 0, SynthH * 8);
            for (int l = 0; l < SynthNInput; l++) {
                M8Status st = ApplySynthBlock(model, x, l, 0, 0, 1u, pos, null, cache, nextX);
                if (st != M8Status.Ok) return st;
                Buffer.BlockCopy(nextX, 0, x, 0, SynthH * 8);
            }
            Buffer.BlockCopy(x, 0, outHIn, 0, SynthH * 8);
            return M8Status.Ok;
        }

        internal static M8Status RecurrentOutputStepFp64(
            M8SynthModel model,
            double[] hIn,
            uint pos,
            uint kLoops,
            M8SynthCache cache,
            double[] outLogits)
        {
            if (model == null || hIn == null || cache == null || outLogits == null) return M8Status.ErrNull;
            if (model.Magic != MagicModel || cache.Magic != MagicCache) return M8Status.ErrNotInit;
            M8Status st = ValidateLoopCount(kLoops, model.Cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            if (pos >= SynthKvCap) return M8Status.ErrBadPos;
            if (!NextGenMathHelpers.AllFiniteF64(hIn, 0, SynthH)) return M8Status.ErrNonFinite;

            double budget = (double)kLoops / model.Cfg.MaxLoops;
            double alpha = NextGenMathHelpers.SoftplusF64(model.StateBaseAlphaRaw);
            var state = new double[SynthH];
            var cur = new double[SynthH];
            var nextCur = new double[SynthH];
            var mix = new double[SynthH];
            var mixedIn = new double[SynthH];
            var gl = new double[SynthH];
            Buffer.BlockCopy(hIn, 0, state, 0, SynthH * 8);

            for (int li = 0; li < kLoops; li++) {
                double progress = (double)(li + 1) / kLoops;
                double[] cond = LoopConditioner(model, progress, budget);
                if (li > 0) {
                    NextGenMathHelpers.MatvecGgml(cond, model.SeamInputMix, SynthCondH, SynthH, mix);
                    for (int i = 0; i < SynthH; i++) mixedIn[i] = state[i] + mix[i] * hIn[i];
                    NextGenMathHelpers.RmsNorm(mixedIn, model.SeamEntryNorm, SynthH, model.Cfg.RmsEps, cur);
                } else {
                    Buffer.BlockCopy(state, 0, cur, 0, SynthH * 8);
                }
                for (int l = SynthNInput; l < SynthNInput + SynthNRecurrent; l++) {
                    st = ApplySynthBlock(model, cur, l, 1, li, kLoops, pos, cond, cache, nextCur);
                    if (st != M8Status.Ok) return st;
                    Buffer.BlockCopy(nextCur, 0, cur, 0, SynthH * 8);
                }
                NextGenMathHelpers.MatvecGgml(cur, model.StateGateW, SynthH, SynthH, gl);
                for (int i = 0; i < SynthH; i++) {
                    state[i] += NextGenMathHelpers.SigmoidF64(gl[i] + model.StateGateB[i]) * alpha * (cur[i] - state[i]);
                }
            }

            double[] outCond = LoopConditioner(model, 1.0, budget);
            Buffer.BlockCopy(state, 0, cur, 0, SynthH * 8);
            for (int l = SynthNInput + SynthNRecurrent; l < SynthTotalLayers; l++) {
                st = ApplySynthBlock(model, cur, l, 2, 0, 1u, pos, outCond, cache, nextCur);
                if (st != M8Status.Ok) return st;
                Buffer.BlockCopy(nextCur, 0, cur, 0, SynthH * 8);
            }

            var xn = new double[SynthH];
            var logitsTmp = new double[SynthVocab];
            NextGenMathHelpers.RmsNorm(cur, model.OutputNorm, SynthH, model.Cfg.RmsEps, xn);
            NextGenMathHelpers.MatvecGgml(xn, model.OutputHead, SynthH, SynthVocab, logitsTmp);
            if (!NextGenMathHelpers.AllFiniteF64(logitsTmp, 0, SynthVocab)) return M8Status.ErrNonFinite;

            if (kLoops > cache.MaxSeenLoops) cache.MaxSeenLoops = kLoops;
            cache.ActiveGdpSlots = 1u + cache.MaxSeenLoops + 1u;
            cache.ActiveAttnSlots = cache.KvMode == M8KvMode.LastLoop ? 3u : (1u + cache.MaxSeenLoops + 1u);
            Buffer.BlockCopy(logitsTmp, 0, outLogits, 0, SynthVocab * 8);
            return M8Status.Ok;
        }

        internal static M8Status ForwardTokenFp64(
            M8SynthModel model,
            uint tokenId,
            uint pos,
            uint kLoops,
            M8SynthCache cache,
            double[] outLogits)
        {
            if (model == null || cache == null || outLogits == null) return M8Status.ErrNull;
            if (model.Magic != MagicModel || cache.Magic != MagicCache) return M8Status.ErrNotInit;
            M8Status st = ValidateLoopCount(kLoops, model.Cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            var hIn = new double[SynthH];
            st = InputStepFp64(model, tokenId, pos, cache, hIn);
            if (st != M8Status.Ok) return st;
            return RecurrentOutputStepFp64(model, hIn, pos, kLoops, cache, outLogits);
        }

        internal static M8Status ArgmaxFp64(double[] logits, uint vocabSize, out uint outTokenId)
        {
            outTokenId = 0u;
            if (logits == null) return M8Status.ErrNull;
            if (vocabSize == 0u || vocabSize > MaxVocab || logits.Length < vocabSize) return M8Status.ErrBadCfg;
            if (!NextGenMathHelpers.IsFiniteF64(logits[0])) return M8Status.ErrNonFinite;
            uint bestI = 0u;
            double bestV = NextGenMathHelpers.CanonZeroF64(logits[0]);
            for (uint i = 1u; i < vocabSize; i++) {
                if (!NextGenMathHelpers.IsFiniteF64(logits[i])) return M8Status.ErrNonFinite;
                double v = NextGenMathHelpers.CanonZeroF64(logits[i]);
                if (v > bestV) {
                    bestV = v;
                    bestI = i;
                }
            }
            outTokenId = bestI;
            return M8Status.Ok;
        }

        // ---- Subsystem 4: loop_draft Self-Speculation Verifier ----

        static M8Status TruncateRoKv(M8SynthCache c, uint keepLen)
        {
            int nRec = c.KvMode == M8KvMode.LastLoop ? 1 : MaxLoops;
            for (int li = 0; li < nRec; li++) {
                if (keepLen < c.KvRec[li].CommittedLen) {
                    M8Status st = KvTruncate(c.KvRec[li], keepLen);
                    if (st != M8Status.Ok) return st;
                }
            }
            if (keepLen < c.KvOut.CommittedLen) {
                M8Status st = KvTruncate(c.KvOut, keepLen);
                if (st != M8Status.Ok) return st;
            }
            return M8Status.Ok;
        }

        internal static M8Status DecodeGreedyFp64(
            M8SynthModel model,
            uint[] promptTokens,
            uint nNew,
            uint kTarget,
            M8KvMode kvMode,
            M8SynthCache cache,
            uint[] outTokens)
        {
            if (model == null || promptTokens == null || cache == null || outTokens == null) return M8Status.ErrNull;
            if (model.Magic != MagicModel) return M8Status.ErrNotInit;
            uint promptLen = (uint)promptTokens.Length;
            if (promptLen == 0u || nNew == 0u) return M8Status.ErrBadCfg;
            if (promptLen > MaxSeq || nNew > MaxSeq || promptLen + nNew > SynthKvCap) return M8Status.ErrBadPos;
            M8Status st = ValidateLoopCount(kTarget, model.Cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            st = InitSynthCache(cache, kvMode);
            if (st != M8Status.Ok) return st;

            var logits = new double[SynthVocab];
            uint pos = 0u;
            uint generated = 0u;
            uint tok = 0u;
            for (uint p = 0u; p < promptLen; p++) {
                st = ForwardTokenFp64(model, promptTokens[p], pos, kTarget, cache, logits);
                if (st != M8Status.Ok) return st;
                pos += 1u;
            }
            st = ArgmaxFp64(logits, model.Cfg.Vocab, out tok);
            if (st != M8Status.Ok) return st;
            outTokens[generated++] = tok;

            while (generated < nNew) {
                st = ForwardTokenFp64(model, outTokens[generated - 1u], pos, kTarget, cache, logits);
                if (st != M8Status.Ok) return st;
                st = ArgmaxFp64(logits, model.Cfg.Vocab, out tok);
                if (st != M8Status.Ok) return st;
                outTokens[generated++] = tok;
                pos += 1u;
            }
            return M8Status.Ok;
        }

        internal static M8Status LoopDraftDecodeGreedyFp64(
            M8SynthModel model,
            uint[] promptTokens,
            uint nNew,
            uint gamma,
            uint kDraft,
            uint kTarget,
            M8KvMode kvMode,
            bool injectBadRollback,
            uint[] outTokens,
            out M8LoopDraftStats outStats)
        {
            outStats = null;
            if (model == null || promptTokens == null || outTokens == null) return M8Status.ErrNull;
            if (model.Magic != MagicModel) return M8Status.ErrNotInit;
            uint promptLen = (uint)promptTokens.Length;
            if (promptLen == 0u || nNew == 0u) return M8Status.ErrBadCfg;
            if (gamma == 0u || gamma > MaxGamma) return M8Status.ErrBadGamma;
            M8Status st = ValidateLoopCount(kDraft, model.Cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            st = ValidateLoopCount(kTarget, model.Cfg.MaxLoops);
            if (st != M8Status.Ok) return st;
            if (kDraft >= kTarget) return M8Status.ErrBadLoopCount;
            if (promptLen > MaxSeq || nNew > MaxSeq || promptLen + nNew + gamma + 1u > SynthKvCap) return M8Status.ErrBadPos;

            var inputCache = new M8SynthCache();
            var draftCache = new M8SynthCache();
            var verifyCache = new M8SynthCache();
            st = InitSynthCache(inputCache, kvMode); if (st != M8Status.Ok) return st;
            st = InitSynthCache(draftCache, kvMode); if (st != M8Status.Ok) return st;
            st = InitSynthCache(verifyCache, kvMode); if (st != M8Status.Ok) return st;

            var stats = new M8LoopDraftStats { InputSharedLayers = SynthNInput };
            var logits = new double[SynthVocab];
            var hIn = new double[SynthH];
            var draftHIn = new double[gamma][];
            for (int i = 0; i < gamma; i++) draftHIn[i] = new double[SynthH];
            var draftToks = new uint[gamma];

            uint pos = 0u;
            uint generated = 0u;
            uint tok = 0u;
            for (uint p = 0u; p < promptLen; p++) {
                st = InputStepFp64(model, promptTokens[p], pos, inputCache, hIn); if (st != M8Status.Ok) return st;
                st = RecurrentOutputStepFp64(model, hIn, pos, kDraft, draftCache, logits); if (st != M8Status.Ok) return st;
                st = RecurrentOutputStepFp64(model, hIn, pos, kTarget, verifyCache, logits); if (st != M8Status.Ok) return st;
                pos += 1u;
            }
            st = ArgmaxFp64(logits, model.Cfg.Vocab, out tok); if (st != M8Status.Ok) return st;
            outTokens[generated++] = tok;

            var inSnap = new M8SynthGdpSlot();
            var draftRecSnap = new M8SynthGdpSlot[MaxLoops];
            for (int i = 0; i < MaxLoops; i++) draftRecSnap[i] = new M8SynthGdpSlot();
            var draftOutSnap = new M8SynthGdpSlot();

            while (generated < nNew) {
                uint basePos = pos;
                uint baseTok = outTokens[generated - 1u];
                inSnap.CopyFrom(inputCache.GdpIn);
                for (int i = 0; i < MaxLoops; i++) draftRecSnap[i].CopyFrom(draftCache.GdpRec[i]);
                draftOutSnap.CopyFrom(draftCache.GdpOut);

                uint curTok = baseTok;
                for (uint step = 0u; step < gamma; step++) {
                    uint nxt;
                    st = InputStepFp64(model, curTok, basePos + step, inputCache, draftHIn[step]); if (st != M8Status.Ok) return st;
                    st = RecurrentOutputStepFp64(model, draftHIn[step], basePos + step, kDraft, draftCache, logits); if (st != M8Status.Ok) return st;
                    st = ArgmaxFp64(logits, model.Cfg.Vocab, out nxt); if (st != M8Status.Ok) return st;
                    draftToks[step] = nxt;
                    curTok = nxt;
                }
                stats.DraftsTotal += gamma;

                uint accepted = 0u;
                uint correctionTok = 0u;
                bool hasCorrection = false;
                for (uint step = 0u; step < gamma; step++) {
                    uint vTok;
                    st = RecurrentOutputStepFp64(model, draftHIn[step], basePos + step, kTarget, verifyCache, logits); if (st != M8Status.Ok) return st;
                    st = ArgmaxFp64(logits, model.Cfg.Vocab, out vTok); if (st != M8Status.Ok) return st;
                    if (vTok == draftToks[step]) {
                        accepted += 1u;
                    } else {
                        correctionTok = vTok;
                        hasCorrection = true;
                        break;
                    }
                }

                if (hasCorrection) {
                    stats.Rollbacks += 1u;
                    if (!injectBadRollback) {
                        inputCache.GdpIn.CopyFrom(inSnap);
                        for (int i = 0; i < MaxLoops; i++) draftCache.GdpRec[i].CopyFrom(draftRecSnap[i]);
                        draftCache.GdpOut.CopyFrom(draftOutSnap);
                        st = KvTruncate(inputCache.KvIn, basePos); if (st != M8Status.Ok) return st;
                        st = TruncateRoKv(draftCache, basePos); if (st != M8Status.Ok) return st;
                        for (uint s = 0u; s <= accepted; s++) {
                            uint tokS = s == 0u ? baseTok : draftToks[s - 1u];
                            st = InputStepFp64(model, tokS, basePos + s, inputCache, hIn); if (st != M8Status.Ok) return st;
                            st = RecurrentOutputStepFp64(model, hIn, basePos + s, kDraft, draftCache, logits); if (st != M8Status.Ok) return st;
                        }
                    } else {
                        st = KvTruncate(inputCache.KvIn, basePos + accepted + 1u); if (st != M8Status.Ok) return st;
                        st = TruncateRoKv(draftCache, basePos + accepted + 1u); if (st != M8Status.Ok) return st;
                    }
                    for (uint s = 0u; s < accepted && generated < nNew; s++) outTokens[generated++] = draftToks[s];
                    if (generated < nNew) outTokens[generated++] = correctionTok;
                    pos = basePos + accepted + 1u;
                    stats.DraftsAccepted += accepted;
                } else {
                    uint bonusTok;
                    st = InputStepFp64(model, draftToks[gamma - 1u], basePos + gamma, inputCache, hIn); if (st != M8Status.Ok) return st;
                    st = RecurrentOutputStepFp64(model, hIn, basePos + gamma, kDraft, draftCache, logits); if (st != M8Status.Ok) return st;
                    st = RecurrentOutputStepFp64(model, hIn, basePos + gamma, kTarget, verifyCache, logits); if (st != M8Status.Ok) return st;
                    st = ArgmaxFp64(logits, model.Cfg.Vocab, out bonusTok); if (st != M8Status.Ok) return st;
                    for (uint s = 0u; s < gamma && generated < nNew; s++) outTokens[generated++] = draftToks[s];
                    if (generated < nNew) {
                        outTokens[generated++] = bonusTok;
                        stats.BonusTokens += 1u;
                    }
                    pos = basePos + gamma + 1u;
                    stats.DraftsAccepted += gamma;
                }
            }

            stats.TokensOut = generated;
            outStats = stats;
            return M8Status.Ok;
        }

        internal static M8Status VerifyLoopDraftGreedyEq(
            M8SynthModel model,
            uint[] promptTokens,
            uint nNew,
            uint gamma,
            uint kDraft,
            uint kTarget,
            M8KvMode kvMode,
            bool injectBadRollback,
            out uint[] refTokens,
            out uint[] specTokens,
            out M8LoopDraftStats outStats)
        {
            refTokens = new uint[nNew];
            specTokens = new uint[nNew];
            outStats = null;
            var refCache = new M8SynthCache();
            M8Status st = DecodeGreedyFp64(model, promptTokens, nNew, kTarget, kvMode, refCache, refTokens);
            if (st != M8Status.Ok) return st;
            st = LoopDraftDecodeGreedyFp64(model, promptTokens, nNew, gamma, kDraft, kTarget, kvMode, injectBadRollback, specTokens, out outStats);
            if (st != M8Status.Ok) return st;
            uint ndiff = 0u;
            for (uint i = 0u; i < nNew; i++) {
                if (refTokens[i] != specTokens[i]) ndiff += 1u;
            }
            outStats.NdiffVsBaseline = ndiff;
            return ndiff != 0u ? M8Status.ErrSpecMismatch : M8Status.Ok;
        }

        internal static M8Status SpecVerifyDraftSeqT0(
            uint[] draftTokens,
            uint draftCount,
            uint[] targetTokens,
            out uint outAccepted,
            out uint outEmitToken,
            out bool outHasCorrection)
        {
            outAccepted = 0u;
            outEmitToken = 0u;
            outHasCorrection = false;
            if (targetTokens == null) return M8Status.ErrNull;
            if (draftCount > MaxGamma) return M8Status.ErrBadGamma;
            if (draftCount > 0u && (draftTokens == null || draftTokens.Length < draftCount)) return M8Status.ErrNull;
            if (targetTokens.Length < draftCount + 1u) return M8Status.ErrBadCfg;

            if (draftCount == 0u) {
                outAccepted = 0u;
                outEmitToken = targetTokens[0];
                outHasCorrection = true;
                return M8Status.Ok;
            }
            uint accepted = 0u;
            for (uint s = 0u; s < draftCount; s++) {
                if (draftTokens[s] == targetTokens[s]) {
                    accepted += 1u;
                } else {
                    outAccepted = accepted;
                    outEmitToken = targetTokens[s];
                    outHasCorrection = true;
                    return M8Status.Ok;
                }
            }
            outAccepted = draftCount;
            outEmitToken = targetTokens[draftCount];
            outHasCorrection = false;
            return M8Status.Ok;
        }

        internal static M8Status SpecRejectScalarF32(
            float pTargetDraft,
            float qDraft,
            float uRaw,
            out bool outAccept,
            out float outUUsed,
            out bool outUClamped)
        {
            outAccept = false;
            outUUsed = 0.0f;
            outUClamped = false;
            if (!NextGenMathHelpers.IsFiniteF32(pTargetDraft) || !NextGenMathHelpers.IsFiniteF32(qDraft))
                return M8Status.ErrNonFinite;
            if (pTargetDraft < 0.0f || pTargetDraft > 1.0f || qDraft < 0.0f || qDraft > 1.0f)
                return M8Status.ErrBadProb;
            M8Status st = ClampUnitF32(uRaw, out outUUsed, out outUClamped);
            if (st != M8Status.Ok) return st;
            if (qDraft == 0.0f) {
                outAccept = false;
                return M8Status.Ok;
            }
            if (pTargetDraft >= qDraft) {
                outAccept = true;
                return M8Status.Ok;
            }
            outAccept = outUUsed < (pTargetDraft / qDraft);
            return M8Status.Ok;
        }

        internal static M8Status SpecRejectStepFp64(
            uint vocabSize,
            uint draftTok,
            double[] pTarget,
            double[] qDraft,
            float uAcceptRaw,
            float uResampleRaw,
            out M8SpecRejectResult outRes)
        {
            outRes = null;
            if (pTarget == null || qDraft == null) return M8Status.ErrNull;
            if (vocabSize == 0u || vocabSize > MaxVocab || pTarget.Length < vocabSize || qDraft.Length < vocabSize)
                return M8Status.ErrBadCfg;
            if (draftTok >= vocabSize) return M8Status.ErrBadToken;

            float uAcc, uRes;
            bool uAccClamped, uResClamped;
            M8Status st = ClampUnitF32(uAcceptRaw, out uAcc, out uAccClamped);
            if (st != M8Status.Ok) return st;
            st = ClampUnitF32(uResampleRaw, out uRes, out uResClamped);
            if (st != M8Status.Ok) return st;

            double sumP = 0.0;
            double sumQ = 0.0;
            for (int i = 0; i < vocabSize; i++) {
                if (!NextGenMathHelpers.IsFiniteF64(pTarget[i]) || !NextGenMathHelpers.IsFiniteF64(qDraft[i]))
                    return M8Status.ErrNonFinite;
                if (pTarget[i] < 0.0 || pTarget[i] > 1.0 || qDraft[i] < 0.0 || qDraft[i] > 1.0)
                    return M8Status.ErrBadProb;
                sumP += pTarget[i];
                sumQ += qDraft[i];
            }
            if (Math.Abs(sumP - 1.0) > 1.0e-5) return M8Status.ErrBadProb;
            if (sumQ != 0.0 && Math.Abs(sumQ - 1.0) > 1.0e-5) return M8Status.ErrBadProb;

            var residual = new double[vocabSize];
            double zMass = 0.0;
            for (int i = 0; i < vocabSize; i++) {
                double d = pTarget[i] - qDraft[i];
                double r = d > 0.0 ? d : 0.0;
                residual[i] = r;
                zMass += r;
            }

            bool zeroDraft = false;
            bool accepted;
            double accProb;
            if (sumQ == 0.0 || qDraft[draftTok] == 0.0) {
                zeroDraft = true;
                accProb = 0.0;
                accepted = false;
            } else if (pTarget[draftTok] >= qDraft[draftTok]) {
                accProb = 1.0;
                accepted = true;
            } else {
                accProb = pTarget[draftTok] / qDraft[draftTok];
                accepted = (double)uAcc < accProb;
            }

            uint emitted;
            if (accepted) {
                emitted = draftTok;
            } else {
                double[] dist = residual;
                double norm = zMass;
                if (norm <= 0.0) {
                    dist = pTarget;
                    norm = sumP;
                }
                double targetU = (double)uRes * norm;
                double cdf = 0.0;
                emitted = vocabSize - 1u;
                for (uint i = 0u; i < vocabSize; i++) {
                    cdf += dist[i];
                    if (dist[i] > 0.0 && cdf > targetU) {
                        emitted = i;
                        break;
                    }
                }
                if (dist[emitted] == 0.0) {
                    for (uint i = vocabSize; i > 0u; i--) {
                        if (dist[i - 1u] > 0.0) {
                            emitted = i - 1u;
                            break;
                        }
                    }
                }
            }

            outRes = new M8SpecRejectResult {
                Accepted = accepted,
                ZeroDraftSafePath = zeroDraft,
                UAcceptClamped = uAccClamped,
                UResampleClamped = uResClamped,
                UAcceptUsed = uAcc,
                UResampleUsed = uRes,
                AcceptProb = accProb,
                ResidualMass = zMass,
                EmittedTokenId = emitted
            };
            return M8Status.Ok;
        }
    }

    // =========================================================================
    // Subsystem M9: Nemotron Cascade-3 30B-A3B ("nemotron_h" / "nemotron_h_moe")
    // =========================================================================

    internal enum M9Status
    {
        Ok = 0,
        ErrNull = -1,
        ErrBadCfg = -2,
        ErrBadLen = -3,
        ErrOverflow = -4,
        ErrNonFinite = -5,
        ErrStateRange = -6,
        ErrCkptTruncated = -10,
        ErrCkptBadMagic = -11,
        ErrCkptBadVersion = -12,
        ErrCkptBadHeader = -13,
        ErrCkptBadHdrCrc = -14,
        ErrCkptShapeMismatch = -15,
        ErrCkptBadSize = -16,
        ErrCkptBadPayloadCrc = -17,
        ErrCkptNonFinite = -18,
        ErrCkptExpectMismatch = -19,
        ErrCkptTrailingBytes = -20,
        ErrXmlBadLimit = -30,
        ErrXmlOverflow = -31,
        ErrXmlUnclosedTag = -32,
        ErrXmlBadTag = -33,
        ErrXmlBadAttr = -34,
        ErrXmlBadSyntax = -35,
        ErrXmlDupKey = -36,
        ErrXmlInjection = -37,
        ErrXmlCtrlChar = -38,
        ErrXmlBadUtf8 = -39,
        ErrXmlTrailingData = -40,
        ErrXmlLeadingBos = -41
    }

    internal enum M9XmlValKind
    {
        String = 0,
        JsonObject = 1,
        JsonArray = 2,
        JsonBool = 3,
        JsonNull = 4
    }

    internal sealed class M9Mamba2Config
    {
        internal uint DModel { get; set; }
        internal uint InnerSize { get; set; }
        internal uint NGroups { get; set; }
        internal uint DState { get; set; }
        internal uint NHead { get; set; }
        internal uint KConv { get; set; }
        internal uint LayerId { get; set; }
        internal double RmsEps { get; set; }
        internal bool UseConvBias { get; set; }
        internal bool RequireNegA { get; set; }
        internal bool ClampDt { get; set; }
        internal double DtMin { get; set; }
        internal double DtMax { get; set; }
    }

    internal sealed class M9Mamba2Dims
    {
        internal int DHead { get; set; }
        internal int DGroup { get; set; }
        internal int HeadsPerGroup { get; set; }
        internal int ConvHistTaps { get; set; }
        internal int ConvDim { get; set; }
        internal int InProj { get; set; }
        internal int ConvElems { get; set; }
        internal int SsmElems { get; set; }
        internal int SsmInElems { get; set; }
        internal int ConvWElems { get; set; }
        internal int SsmOutElems { get; set; }
    }

    internal sealed class M9Mamba2Weights
    {
        internal double[] SsmIn { get; set; }
        internal double[] SsmConv1dW { get; set; }
        internal double[] SsmConv1dB { get; set; }
        internal double[] SsmDtBias { get; set; }
        internal double[] SsmA { get; set; }
        internal double[] SsmD { get; set; }
        internal double[] SsmNorm { get; set; }
        internal double[] SsmOut { get; set; }
    }

    internal sealed class M9Mamba2State
    {
        internal uint LayerId { get; set; }
        internal uint ConvHead { get; set; }
        internal ulong TokensProcessed { get; set; }
        internal ulong Generation { get; set; }
        internal double[] ConvRing { get; set; }
        internal double[] SsmState { get; set; }
    }

    internal sealed class M9Cascade3StateFootprint
    {
        internal ulong ConvElemsPerLayer { get; set; }
        internal ulong SsmElemsPerLayer { get; set; }
        internal ulong F16BytesAll23L { get; set; }
        internal ulong F32BytesAll23L { get; set; }
        internal ulong F64BytesAll23L { get; set; }
        internal ulong CkptBytesPerLayerF64 { get; set; }
        internal ulong CkptBytesAll23LF64 { get; set; }
    }

    internal sealed class M9CkptExpect
    {
        internal bool CheckLayerId { get; set; }
        internal uint LayerId { get; set; }
        internal bool CheckTokens { get; set; }
        internal ulong TokensProcessed { get; set; }
        internal bool CheckGeneration { get; set; }
        internal ulong Generation { get; set; }
    }

    internal sealed class M9XmlLimits
    {
        internal uint MaxFuncName { get; set; } = 64u;
        internal uint MaxParamName { get; set; } = 64u;
        internal uint MaxParamValue { get; set; } = 4096u;
        internal uint MaxParamsPerCall { get; set; } = 16u;
        internal uint MaxCalls { get; set; } = 8u;
        internal uint MaxThinkBytes { get; set; } = 4096u;
        internal uint MaxTextBytes { get; set; } = 4096u;
        internal uint MaxTotalBytes { get; set; } = 65536u;
        internal bool AllowThinking { get; set; } = true;
        internal bool RequireImEnd { get; set; }
        internal bool RejectLeadingBos { get; set; } = true;
    }

    internal sealed class M9XmlParam
    {
        internal string Name { get; set; } = "";
        internal string Value { get; set; } = "";
        internal M9XmlValKind Kind { get; set; }
    }

    internal sealed class M9XmlCall
    {
        internal string Name { get; set; } = "";
        internal List<M9XmlParam> Params { get; } = new List<M9XmlParam>();
    }

    internal sealed class M9XmlParser
    {
        const int StText = 0;
        const int StInThink = 1;
        const int StInToolCall = 2;
        const int StFuncName = 3;
        const int StInFunction = 4;
        const int StParamName = 5;
        const int StParamValue = 6;
        const int StAfterFunction = 7;
        const int StDoneImEnd = 8;

        const int TokNone = 0;
        const int TokImStart = 1;
        const int TokImEnd = 2;
        const int TokToolCallO = 3;
        const int TokToolCallC = 4;
        const int TokFuncO = 5;
        const int TokFuncC = 6;
        const int TokParamO = 7;
        const int TokParamC = 8;
        const int TokThinkO = 9;
        const int TokThinkC = 10;
        const int TokToolRespO = 11;
        const int TokToolRespC = 12;
        const int TokInjection = 13;

        struct TagPat
        {
            internal string Lit;
            internal bool NeedsDelim;
            internal int Id;
            internal TagPat(string lit, bool needsDelim, int id)
            {
                Lit = lit;
                NeedsDelim = needsDelim;
                Id = id;
            }
        }

        static readonly TagPat[] Pats = {
            new TagPat("<|im_start|>", false, TokImStart),
            new TagPat("<|im_end|>", false, TokImEnd),
            new TagPat("<|endoftext|>", false, TokInjection),
            new TagPat("<|eot_id|>", false, TokInjection),
            new TagPat("<!doctype", false, TokInjection),
            new TagPat("<!entity", false, TokInjection),
            new TagPat("<![cdata[", false, TokInjection),
            new TagPat("<?", false, TokInjection),
            new TagPat("<tool_call", true, TokToolCallO),
            new TagPat("</tool_call", true, TokToolCallC),
            new TagPat("<function", true, TokFuncO),
            new TagPat("</function", true, TokFuncC),
            new TagPat("<parameter", true, TokParamO),
            new TagPat("</parameter", true, TokParamC),
            new TagPat("<think", true, TokThinkO),
            new TagPat("</think", true, TokThinkC),
            new TagPat("<tool_response", true, TokToolRespO),
            new TagPat("</tool_response", true, TokToolRespC)
        };

        M9XmlLimits limits;
        M9Status err;
        bool initialized;
        bool finished;
        int state;
        bool sawThinkOpen;
        bool sawImEnd;
        bool sawAnyContent;
        bool inTagProbe;
        long totalBytes;

        int utf8Need;
        int utf8Have;
        uint utf8Cp;
        uint utf8MinCp;

        readonly List<byte> tagBuf = new List<byte>(32);
        readonly List<byte> nameBuf = new List<byte>(128);
        readonly List<byte> paramBytes = new List<byte>(256);
        readonly List<byte> thinkBytes = new List<byte>(256);
        readonly List<byte> textBytes = new List<byte>(256);
        readonly byte[] bosBuf = new byte[3];
        int bosHave;
        bool bosChecked;

        M9XmlCall activeCall;
        string activeParamName;

        internal List<M9XmlCall> Calls { get; } = new List<M9XmlCall>();
        internal M9Status Error => err;
        internal bool SawImEnd => sawImEnd;
        internal string ThinkText => Encoding.UTF8.GetString(thinkBytes.ToArray());
        internal string PlainText => Encoding.UTF8.GetString(textBytes.ToArray());

        static bool IsWs(byte b) { return b == ' ' || b == '\t' || b == '\n' || b == '\r'; }
        static bool IsTagDelim(byte b) { return b == '>' || IsWs(b) || b == '/' || b == '='; }
        static bool IsIdentStart(byte b) { return (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') || b == '_'; }
        static bool IsIdentChar(byte b) { return IsIdentStart(b) || (b >= '0' && b <= '9') || b == '-' || b == '.'; }

        static byte AsciiLower(byte b) { return (b >= 'A' && b <= 'Z') ? (byte)(b + 32) : b; }

        static bool BytesEqLit(List<byte> buf, string lit)
        {
            if (buf.Count != lit.Length) return false;
            for (int i = 0; i < lit.Length; i++) {
                if (buf[i] != (byte)lit[i]) return false;
            }
            return true;
        }

        static bool BytesEqCi(List<byte> buf, string lowerLit, int len)
        {
            if (buf.Count < len) return false;
            for (int i = 0; i < len; i++) {
                if (AsciiLower(buf[i]) != (byte)lowerLit[i]) return false;
            }
            return true;
        }

        static bool IsPrefixOfLit(List<byte> buf, string lit)
        {
            if (buf.Count > lit.Length) return false;
            for (int i = 0; i < buf.Count; i++) {
                if (buf[i] != (byte)lit[i]) return false;
            }
            return true;
        }

        static bool IsAnyPrefix(List<byte> buf)
        {
            for (int i = 0; i < Pats.Length; i++) {
                string lit = Pats[i].Lit;
                if (buf.Count <= lit.Length && BytesEqCi(buf, lit, buf.Count)) return true;
            }
            return false;
        }

        static bool IsBlockedCodepoint(uint cp)
        {
            if (cp < 0x20u) return !(cp == 0x09u || cp == 0x0Au || cp == 0x0Du);
            if (cp == 0x7Fu) return true;
            if (cp >= 0x80u && cp <= 0x9Fu) return true;
            if (cp == 0x200Eu || cp == 0x200Fu) return true;
            if (cp >= 0x202Au && cp <= 0x202Eu) return true;
            if (cp >= 0x2066u && cp <= 0x2069u) return true;
            return false;
        }

        M9Status Fail(M9Status e)
        {
            if (err == M9Status.Ok) err = e;
            return err;
        }

        internal M9Status Init(M9XmlLimits customLimits = null)
        {
            M9XmlLimits lim = customLimits ?? new M9XmlLimits();
            initialized = false;
            finished = false;
            err = M9Status.Ok;
            state = StText;
            sawThinkOpen = false;
            sawImEnd = false;
            sawAnyContent = false;
            inTagProbe = false;
            totalBytes = 0;
            utf8Need = 0;
            utf8Have = 0;
            utf8Cp = 0u;
            utf8MinCp = 0u;
            bosHave = 0;
            bosChecked = false;
            tagBuf.Clear();
            nameBuf.Clear();
            paramBytes.Clear();
            thinkBytes.Clear();
            textBytes.Clear();
            Calls.Clear();
            activeCall = null;
            activeParamName = null;

            if (lim.MaxFuncName == 0u || lim.MaxFuncName > M9NemotronHService.XmlHardMaxFuncName ||
                lim.MaxParamName == 0u || lim.MaxParamName > M9NemotronHService.XmlHardMaxParamName ||
                lim.MaxParamValue > M9NemotronHService.XmlHardMaxParamValue ||
                lim.MaxParamsPerCall > M9NemotronHService.XmlHardMaxParams ||
                lim.MaxCalls > M9NemotronHService.XmlHardMaxCalls ||
                lim.MaxThinkBytes > M9NemotronHService.XmlHardMaxThinkBytes ||
                lim.MaxTextBytes > M9NemotronHService.XmlHardMaxTextBytes ||
                lim.MaxTotalBytes == 0u || lim.MaxTotalBytes > M9NemotronHService.XmlHardMaxTotalBytes) {
                return Fail(M9Status.ErrXmlBadLimit);
            }
            limits = lim;
            initialized = true;
            return M9Status.Ok;
        }

        M9Status CheckUtf8AndCtrl(byte b)
        {
            if (utf8Need == 0) {
                if (b < 0x80) return IsBlockedCodepoint(b) ? Fail(M9Status.ErrXmlCtrlChar) : M9Status.Ok;
                if (b >= 0xC2 && b <= 0xDF) { utf8Need = 2; utf8Have = 1; utf8Cp = (uint)(b & 0x1F); utf8MinCp = 0x80u; return M9Status.Ok; }
                if (b >= 0xE0 && b <= 0xEF) { utf8Need = 3; utf8Have = 1; utf8Cp = (uint)(b & 0x0F); utf8MinCp = 0x800u; return M9Status.Ok; }
                if (b >= 0xF0 && b <= 0xF4) { utf8Need = 4; utf8Have = 1; utf8Cp = (uint)(b & 0x07); utf8MinCp = 0x10000u; return M9Status.Ok; }
                return Fail(M9Status.ErrXmlBadUtf8);
            }
            if ((b & 0xC0) != 0x80) return Fail(M9Status.ErrXmlBadUtf8);
            utf8Cp = (utf8Cp << 6) | (uint)(b & 0x3F);
            utf8Have += 1;
            if (utf8Have == utf8Need) {
                uint cp = utf8Cp;
                uint minCp = utf8MinCp;
                utf8Need = 0; utf8Have = 0; utf8Cp = 0u; utf8MinCp = 0u;
                if (cp < minCp || cp > 0x10FFFFu || (cp >= 0xD800u && cp <= 0xDFFFu))
                    return Fail(M9Status.ErrXmlBadUtf8);
                if (IsBlockedCodepoint(cp)) return Fail(M9Status.ErrXmlCtrlChar);
            }
            return M9Status.Ok;
        }

        M9Status EmitToSink(byte ch)
        {
            if (state == StText) {
                if (!IsWs(ch)) sawAnyContent = true;
                if (textBytes.Count >= limits.MaxTextBytes) return Fail(M9Status.ErrXmlOverflow);
                textBytes.Add(ch);
                return M9Status.Ok;
            }
            if (state == StInThink) {
                if (thinkBytes.Count >= limits.MaxThinkBytes) return Fail(M9Status.ErrXmlOverflow);
                thinkBytes.Add(ch);
                return M9Status.Ok;
            }
            if (state == StParamValue) {
                long rawCap = (long)limits.MaxParamValue + 4L;
                if (paramBytes.Count >= rawCap) return Fail(M9Status.ErrXmlOverflow);
                paramBytes.Add(ch);
                return M9Status.Ok;
            }
            return Fail(M9Status.ErrXmlBadSyntax);
        }

        M9Status FlushProbe()
        {
            for (int i = 0; i < tagBuf.Count; i++) {
                M9Status rc = EmitToSink(tagBuf[i]);
                if (rc != M9Status.Ok) return rc;
            }
            tagBuf.Clear();
            inTagProbe = false;
            return M9Status.Ok;
        }

        static M9XmlValKind ClassifyVal(byte[] buf, int off, int len)
        {
            if (len == 4 && buf[off] == 't' && buf[off + 1] == 'r' && buf[off + 2] == 'u' && buf[off + 3] == 'e')
                return M9XmlValKind.JsonBool;
            if (len == 5 && buf[off] == 'f' && buf[off + 1] == 'a' && buf[off + 2] == 'l' && buf[off + 3] == 's' && buf[off + 4] == 'e')
                return M9XmlValKind.JsonBool;
            if (len == 4 && buf[off] == 'n' && buf[off + 1] == 'u' && buf[off + 2] == 'l' && buf[off + 3] == 'l')
                return M9XmlValKind.JsonNull;
            if (len >= 2 && buf[off] == '{' && buf[off + len - 1] == '}')
                return M9XmlValKind.JsonObject;
            if (len >= 2 && buf[off] == '[' && buf[off + len - 1] == ']')
                return M9XmlValKind.JsonArray;
            return M9XmlValKind.String;
        }

        M9Status FinishParam()
        {
            byte[] raw = paramBytes.ToArray();
            int off = 0;
            int len = raw.Length;
            if (len >= 2 && raw[off] == '\r' && raw[off + 1] == '\n') { off += 2; len -= 2; }
            else if (len >= 1 && raw[off] == '\n') { off += 1; len -= 1; }
            if (len >= 2 && raw[off + len - 2] == '\r' && raw[off + len - 1] == '\n') { len -= 2; }
            else if (len >= 1 && raw[off + len - 1] == '\n') { len -= 1; }
            if (len > limits.MaxParamValue) return Fail(M9Status.ErrXmlOverflow);

            activeCall.Params.Add(new M9XmlParam {
                Name = activeParamName,
                Value = Encoding.UTF8.GetString(raw, off, len),
                Kind = ClassifyVal(raw, off, len)
            });
            paramBytes.Clear();
            activeParamName = null;
            state = StInFunction;
            return M9Status.Ok;
        }

        int FindDelimPat(out string exactLit)
        {
            exactLit = null;
            for (int i = 0; i < Pats.Length; i++) {
                if (Pats[i].NeedsDelim && Pats[i].Lit.Length == tagBuf.Count &&
                    BytesEqCi(tagBuf, Pats[i].Lit, tagBuf.Count)) {
                    exactLit = Pats[i].Lit;
                    return Pats[i].Id;
                }
            }
            return TokNone;
        }

        int FindExactPat(out string exactLit)
        {
            exactLit = null;
            for (int i = 0; i < Pats.Length; i++) {
                if (!Pats[i].NeedsDelim && Pats[i].Lit.Length == tagBuf.Count &&
                    BytesEqCi(tagBuf, Pats[i].Lit, tagBuf.Count)) {
                    exactLit = Pats[i].Lit;
                    return Pats[i].Id;
                }
            }
            return TokNone;
        }

        M9Status HandleDelimToken(int tokId, string exactLit, byte delim)
        {
            bool exactCase = BytesEqLit(tagBuf, exactLit);
            tagBuf.Clear();
            inTagProbe = false;

            if (state == StParamValue) {
                if (tokId == TokParamC) {
                    if (!exactCase) return Fail(M9Status.ErrXmlBadTag);
                    if (delim != '>') return Fail(M9Status.ErrXmlBadAttr);
                    return FinishParam();
                }
                return Fail(M9Status.ErrXmlInjection);
            }
            if (state == StInThink) {
                if (tokId == TokThinkC) {
                    if (!exactCase) return Fail(M9Status.ErrXmlBadTag);
                    if (delim != '>') return Fail(M9Status.ErrXmlBadAttr);
                    state = StText;
                    return M9Status.Ok;
                }
                if (tokId == TokThinkO) return Fail(M9Status.ErrXmlBadTag);
                return Fail(M9Status.ErrXmlInjection);
            }
            if (tokId == TokThinkO) {
                if (!exactCase || !limits.AllowThinking || sawThinkOpen || sawAnyContent || Calls.Count > 0)
                    return Fail(M9Status.ErrXmlBadTag);
                if (delim != '>') return Fail(M9Status.ErrXmlBadAttr);
                sawThinkOpen = true;
                state = StInThink;
                return M9Status.Ok;
            }
            if (tokId == TokToolCallO) {
                if (!exactCase) return Fail(M9Status.ErrXmlBadTag);
                if (delim != '>') return Fail(M9Status.ErrXmlBadAttr);
                sawAnyContent = true;
                state = StInToolCall;
                return M9Status.Ok;
            }
            if (tokId == TokToolRespO || tokId == TokToolRespC) return Fail(M9Status.ErrXmlInjection);
            if (tokId == TokToolCallC || tokId == TokThinkC || tokId == TokFuncO ||
                tokId == TokFuncC || tokId == TokParamO || tokId == TokParamC) {
                return delim != '>' ? Fail(M9Status.ErrXmlBadAttr) : Fail(M9Status.ErrXmlBadTag);
            }
            return Fail(M9Status.ErrXmlInjection);
        }

        M9Status StepProbe(byte ch)
        {
            if (!inTagProbe) {
                if (ch == '<') {
                    inTagProbe = true;
                    tagBuf.Clear();
                    tagBuf.Add(ch);
                    return M9Status.Ok;
                }
                return EmitToSink(ch);
            }

            string exactLit;
            int tokId = FindDelimPat(out exactLit);
            if (tokId != TokNone && IsTagDelim(ch)) {
                return HandleDelimToken(tokId, exactLit, ch);
            }

            if (ch == '<') {
                M9Status rc = FlushProbe();
                if (rc != M9Status.Ok) return rc;
                inTagProbe = true;
                tagBuf.Add(ch);
                return M9Status.Ok;
            }

            if (tagBuf.Count + 1 >= M9NemotronHService.XmlTagBufCap) return Fail(M9Status.ErrXmlOverflow);
            tagBuf.Add(ch);

            tokId = FindExactPat(out exactLit);
            if (tokId != TokNone) {
                bool exactCase = BytesEqLit(tagBuf, exactLit);
                tagBuf.Clear();
                inTagProbe = false;
                if (tokId == TokImEnd && state == StText && exactCase) {
                    sawImEnd = true;
                    state = StDoneImEnd;
                    return M9Status.Ok;
                }
                return Fail(M9Status.ErrXmlInjection);
            }
            if (IsAnyPrefix(tagBuf)) return M9Status.Ok;
            return FlushProbe();
        }

        M9Status StepStructural(byte ch)
        {
            if (state == StDoneImEnd) {
                return IsWs(ch) ? M9Status.Ok : Fail(M9Status.ErrXmlTrailingData);
            }
            if (state == StFuncName) {
                if (ch == '>') {
                    if (nameBuf.Count == 0) return Fail(M9Status.ErrXmlBadAttr);
                    if (Calls.Count >= limits.MaxCalls) return Fail(M9Status.ErrXmlOverflow);
                    activeCall = new M9XmlCall { Name = Encoding.ASCII.GetString(nameBuf.ToArray()) };
                    Calls.Add(activeCall);
                    nameBuf.Clear();
                    state = StInFunction;
                    return M9Status.Ok;
                }
                if (nameBuf.Count == 0) {
                    if (!IsIdentStart(ch)) return Fail(ch == '<' ? M9Status.ErrXmlInjection : M9Status.ErrXmlBadAttr);
                } else {
                    if (!IsIdentChar(ch)) return Fail(ch == '<' ? M9Status.ErrXmlInjection : M9Status.ErrXmlBadAttr);
                }
                if (nameBuf.Count >= limits.MaxFuncName) return Fail(M9Status.ErrXmlOverflow);
                nameBuf.Add(ch);
                return M9Status.Ok;
            }
            if (state == StParamName) {
                if (ch == '>') {
                    if (nameBuf.Count == 0) return Fail(M9Status.ErrXmlBadAttr);
                    string pname = Encoding.ASCII.GetString(nameBuf.ToArray());
                    for (int j = 0; j < activeCall.Params.Count; j++) {
                        if (string.Equals(activeCall.Params[j].Name, pname, StringComparison.Ordinal))
                            return Fail(M9Status.ErrXmlDupKey);
                    }
                    if (activeCall.Params.Count >= limits.MaxParamsPerCall) return Fail(M9Status.ErrXmlOverflow);
                    activeParamName = pname;
                    paramBytes.Clear();
                    nameBuf.Clear();
                    state = StParamValue;
                    return M9Status.Ok;
                }
                if (nameBuf.Count == 0) {
                    if (!IsIdentStart(ch)) return Fail(ch == '<' ? M9Status.ErrXmlInjection : M9Status.ErrXmlBadAttr);
                } else {
                    if (!IsIdentChar(ch)) return Fail(ch == '<' ? M9Status.ErrXmlInjection : M9Status.ErrXmlBadAttr);
                }
                if (nameBuf.Count >= limits.MaxParamName) return Fail(M9Status.ErrXmlOverflow);
                nameBuf.Add(ch);
                return M9Status.Ok;
            }

            if (!inTagProbe) {
                if (IsWs(ch)) return M9Status.Ok;
                if (ch == '<') {
                    inTagProbe = true;
                    tagBuf.Clear();
                    tagBuf.Add(ch);
                    return M9Status.Ok;
                }
                return Fail(M9Status.ErrXmlBadSyntax);
            }

            if (tagBuf.Count + 1 >= M9NemotronHService.XmlTagBufCap) return Fail(M9Status.ErrXmlOverflow);
            tagBuf.Add(ch);

            if (state == StInToolCall) {
                const string lit = "<function=";
                if (IsPrefixOfLit(tagBuf, lit)) {
                    if (tagBuf.Count == lit.Length) {
                        tagBuf.Clear(); inTagProbe = false; nameBuf.Clear(); state = StFuncName;
                    }
                    return M9Status.Ok;
                }
                if (tagBuf.Count == 10 && BytesEqCi(tagBuf, "<function", 9)) return Fail(M9Status.ErrXmlBadAttr);
                if (tagBuf.Count >= 2 && (tagBuf[1] == '|' || tagBuf[1] == '!' || tagBuf[1] == '?')) return Fail(M9Status.ErrXmlInjection);
                return Fail(M9Status.ErrXmlBadTag);
            }
            if (state == StInFunction) {
                const string pLit = "<parameter=";
                const string fLit = "</function>";
                if (IsPrefixOfLit(tagBuf, pLit)) {
                    if (tagBuf.Count == pLit.Length) {
                        tagBuf.Clear(); inTagProbe = false; nameBuf.Clear(); state = StParamName;
                    }
                    return M9Status.Ok;
                }
                if (IsPrefixOfLit(tagBuf, fLit)) {
                    if (tagBuf.Count == fLit.Length) {
                        tagBuf.Clear(); inTagProbe = false; state = StAfterFunction;
                    }
                    return M9Status.Ok;
                }
                if (tagBuf.Count >= 10 && (BytesEqCi(tagBuf, "<parameter", 10) || BytesEqCi(tagBuf, "</function", 10)))
                    return Fail(M9Status.ErrXmlBadAttr);
                if (tagBuf.Count >= 2 && (tagBuf[1] == '|' || tagBuf[1] == '!' || tagBuf[1] == '?'))
                    return Fail(M9Status.ErrXmlInjection);
                return Fail(M9Status.ErrXmlBadTag);
            }
            const string tcLit = "</tool_call>";
            if (IsPrefixOfLit(tagBuf, tcLit)) {
                if (tagBuf.Count == tcLit.Length) {
                    tagBuf.Clear(); inTagProbe = false; state = StText;
                }
                return M9Status.Ok;
            }
            if (tagBuf.Count >= 11 && BytesEqCi(tagBuf, "</tool_call", 11)) return Fail(M9Status.ErrXmlBadAttr);
            if (tagBuf.Count >= 2 && (tagBuf[1] == '|' || tagBuf[1] == '!' || tagBuf[1] == '?')) return Fail(M9Status.ErrXmlInjection);
            return Fail(M9Status.ErrXmlBadTag);
        }

        internal M9Status Feed(string text)
        {
            if (text == null) return Fail(M9Status.ErrNull);
            return Feed(Encoding.UTF8.GetBytes(text));
        }

        internal M9Status Feed(byte[] chunk, int offset = 0, int count = -1)
        {
            if (!initialized) return M9Status.ErrBadCfg;
            if (err != M9Status.Ok) return err;
            if (finished) return Fail(M9Status.ErrXmlBadSyntax);
            if (count == 0) return M9Status.Ok;
            if (chunk == null) return Fail(M9Status.ErrNull);
            int len = count < 0 ? chunk.Length - offset : count;
            if (offset < 0 || len < 0 || chunk.Length - offset < len) return Fail(M9Status.ErrBadLen);
            if (len == 0) return M9Status.Ok;

            for (int i = 0; i < len; i++) {
                byte ub = chunk[offset + i];
                if (totalBytes >= limits.MaxTotalBytes) return Fail(M9Status.ErrXmlOverflow);
                totalBytes += 1;

                if (limits.RejectLeadingBos && !bosChecked) {
                    bosBuf[bosHave++] = ub;
                    if (bosHave == 3) {
                        bosChecked = true;
                        if (bosBuf[0] == '<' && bosBuf[1] == 's' && bosBuf[2] == '>')
                            return Fail(M9Status.ErrXmlLeadingBos);
                    }
                }

                M9Status rc = CheckUtf8AndCtrl(ub);
                if (rc != M9Status.Ok) return rc;

                rc = (state == StText || state == StInThink || state == StParamValue)
                    ? StepProbe(ub)
                    : StepStructural(ub);
                if (rc != M9Status.Ok) return rc;
            }
            return M9Status.Ok;
        }

        internal M9Status Finish()
        {
            if (!initialized) return M9Status.ErrBadCfg;
            if (err != M9Status.Ok) return err;
            if (finished) return M9Status.Ok;
            if (utf8Need != 0) return Fail(M9Status.ErrXmlBadUtf8);
            if (state != StText && state != StDoneImEnd) return Fail(M9Status.ErrXmlUnclosedTag);
            if (inTagProbe) return Fail(M9Status.ErrXmlUnclosedTag);
            if (limits.RequireImEnd && !sawImEnd) return Fail(M9Status.ErrXmlUnclosedTag);
            finished = true;
            return M9Status.Ok;
        }
    }

    internal static class M9NemotronHService
    {
        // Real Nemotron Cascade-3 30B-A3B spec constants
        internal const uint C3NumLayers = 52u;
        internal const uint C3NumMambaLayers = 23u;
        internal const uint C3NumMoeLayers = 23u;
        internal const uint C3NumAttnLayers = 6u;
        internal const uint C3DModel = 2688u;
        internal const uint C3VocabSize = 131072u;
        internal const uint C3InnerSize = 4096u;
        internal const uint C3NHead = 64u;
        internal const uint C3DHead = 64u;
        internal const uint C3NGroups = 8u;
        internal const uint C3DGroup = 512u;
        internal const uint C3DState = 128u;
        internal const uint C3ConvKernel = 4u;
        internal const uint C3ConvHistTaps = 3u;
        internal const uint C3ConvDim = 6144u;
        internal const uint C3InProj = 10304u;
        internal const uint C3ChunkSize = 256u;
        internal const double C3RmsEps = 1e-5;
        internal const double C3DtMin = 0.001;
        internal const double C3DtMax = 0.1;
        internal const uint C3AttnHeadQ = 32u;
        internal const uint C3AttnHeadKv = 2u;
        internal const uint C3AttnHeadDim = 128u;
        internal const uint C3RopeDim = 84u;
        internal const double C3RopeBase = 10000.0;
        internal const uint C3ExpertCount = 128u;
        internal const uint C3ExpertUsed = 6u;
        internal const uint C3ExpertFfn = 1856u;
        internal const uint C3SharedFfn = 3712u;
        internal const double C3ExpertWeightsScale = 2.5;
        internal const uint MaxChunkSize = 256u;

        // Checkpoint wire format constants (canonical LE + CRC-32C)
        internal const uint CkptMagic = 0x5453394Du; // "M9ST"
        internal const uint CkptVersion = 1u;
        internal const uint CkptHeaderBytes = 80u;
        internal const uint CkptFlagFp64Exact = 1u << 0;
        internal const uint CkptFlagConvBias = 1u << 1;
        internal const uint CkptFlagsKnown = CkptFlagFp64Exact | CkptFlagConvBias;

        // Streaming XML hard caps
        internal const uint XmlHardMaxFuncName = 128u;
        internal const uint XmlHardMaxParamName = 128u;
        internal const uint XmlHardMaxParamValue = 16384u;
        internal const uint XmlHardMaxParams = 64u;
        internal const uint XmlHardMaxCalls = 32u;
        internal const uint XmlHardMaxThinkBytes = 16384u;
        internal const uint XmlHardMaxTextBytes = 16384u;
        internal const uint XmlHardMaxTotalBytes = 262144u;
        internal const int XmlTagBufCap = 32;

        internal static string StatusStr(M9Status st)
        {
            switch (st) {
                case M9Status.Ok: return "M9_OK";
                case M9Status.ErrNull: return "M9_ERR_NULL";
                case M9Status.ErrBadCfg: return "M9_ERR_BAD_CFG";
                case M9Status.ErrBadLen: return "M9_ERR_BAD_LEN";
                case M9Status.ErrOverflow: return "M9_ERR_OVERFLOW";
                case M9Status.ErrNonFinite: return "M9_ERR_NON_FINITE";
                case M9Status.ErrStateRange: return "M9_ERR_STATE_RANGE";
                case M9Status.ErrCkptTruncated: return "M9_ERR_CKPT_TRUNCATED";
                case M9Status.ErrCkptBadMagic: return "M9_ERR_CKPT_BAD_MAGIC";
                case M9Status.ErrCkptBadVersion: return "M9_ERR_CKPT_BAD_VERSION";
                case M9Status.ErrCkptBadHeader: return "M9_ERR_CKPT_BAD_HEADER";
                case M9Status.ErrCkptBadHdrCrc: return "M9_ERR_CKPT_BAD_HDR_CRC";
                case M9Status.ErrCkptShapeMismatch: return "M9_ERR_CKPT_SHAPE_MISMATCH";
                case M9Status.ErrCkptBadSize: return "M9_ERR_CKPT_BAD_SIZE";
                case M9Status.ErrCkptBadPayloadCrc: return "M9_ERR_CKPT_BAD_PAYLOAD_CRC";
                case M9Status.ErrCkptNonFinite: return "M9_ERR_CKPT_NON_FINITE";
                case M9Status.ErrCkptExpectMismatch: return "M9_ERR_CKPT_EXPECT_MISMATCH";
                case M9Status.ErrCkptTrailingBytes: return "M9_ERR_CKPT_TRAILING_BYTES";
                case M9Status.ErrXmlBadLimit: return "M9_ERR_XML_BAD_LIMIT";
                case M9Status.ErrXmlOverflow: return "M9_ERR_XML_OVERFLOW";
                case M9Status.ErrXmlUnclosedTag: return "M9_ERR_XML_UNCLOSED_TAG";
                case M9Status.ErrXmlBadTag: return "M9_ERR_XML_BAD_TAG";
                case M9Status.ErrXmlBadAttr: return "M9_ERR_XML_BAD_ATTR";
                case M9Status.ErrXmlBadSyntax: return "M9_ERR_XML_BAD_SYNTAX";
                case M9Status.ErrXmlDupKey: return "M9_ERR_XML_DUP_KEY";
                case M9Status.ErrXmlInjection: return "M9_ERR_XML_INJECTION";
                case M9Status.ErrXmlCtrlChar: return "M9_ERR_XML_CTRL_CHAR";
                case M9Status.ErrXmlBadUtf8: return "M9_ERR_XML_BAD_UTF8";
                case M9Status.ErrXmlTrailingData: return "M9_ERR_XML_TRAILING_DATA";
                case M9Status.ErrXmlLeadingBos: return "M9_ERR_XML_LEADING_BOS";
                default: return "M9_ERR_UNKNOWN";
            }
        }

        internal static M9Cascade3StateFootprint Cascade3RealStateBytes()
        {
            ulong convEl = (ulong)C3ConvHistTaps * C3ConvDim;
            ulong ssmEl = (ulong)C3NHead * C3DHead * C3DState;
            ulong perLayerEl = convEl + ssmEl;
            ulong allEl = perLayerEl * C3NumMambaLayers;
            ulong ckptPerLayer = CkptHeaderBytes + perLayerEl * 8UL;
            return new M9Cascade3StateFootprint {
                ConvElemsPerLayer = convEl,
                SsmElemsPerLayer = ssmEl,
                F16BytesAll23L = allEl * 2UL,
                F32BytesAll23L = allEl * 4UL,
                F64BytesAll23L = allEl * 8UL,
                CkptBytesPerLayerF64 = ckptPerLayer,
                CkptBytesAll23LF64 = ckptPerLayer * C3NumMambaLayers
            };
        }

        internal static M9Status ValidateMamba2Config(M9Mamba2Config cfg, out M9Mamba2Dims outDims)
        {
            outDims = null;
            if (cfg == null) return M9Status.ErrNull;
            if (cfg.DModel == 0u || cfg.InnerSize == 0u || cfg.NGroups == 0u ||
                cfg.DState == 0u || cfg.NHead == 0u || cfg.KConv == 0u)
                return M9Status.ErrBadCfg;
            if ((cfg.InnerSize % cfg.NHead) != 0u ||
                (cfg.NHead % cfg.NGroups) != 0u ||
                (cfg.InnerSize % cfg.NGroups) != 0u)
                return M9Status.ErrBadCfg;
            if (!NextGenMathHelpers.IsFiniteF64(cfg.RmsEps) || cfg.RmsEps <= 0.0)
                return M9Status.ErrBadCfg;
            if (cfg.ClampDt && (!NextGenMathHelpers.IsFiniteF64(cfg.DtMin) ||
                !NextGenMathHelpers.IsFiniteF64(cfg.DtMax) ||
                cfg.DtMin < 0.0 || cfg.DtMax < cfg.DtMin))
                return M9Status.ErrBadCfg;

            ulong gs, twoGs, convDim, twoInner, tmp, inProj, convEl, ssmEl, ssmInEl, convWEl, ssmOutEl;
            ulong hist = cfg.KConv - 1u;
            if (!NextGenMathHelpers.MulU64(cfg.NGroups, cfg.DState, out gs) ||
                !NextGenMathHelpers.MulU64(2UL, gs, out twoGs) ||
                !NextGenMathHelpers.AddU64(cfg.InnerSize, twoGs, out convDim) ||
                !NextGenMathHelpers.MulU64(2UL, cfg.InnerSize, out twoInner) ||
                !NextGenMathHelpers.AddU64(twoInner, twoGs, out tmp) ||
                !NextGenMathHelpers.AddU64(tmp, cfg.NHead, out inProj) ||
                !NextGenMathHelpers.MulU64(hist, convDim, out convEl) ||
                !NextGenMathHelpers.MulU64(cfg.InnerSize, cfg.DState, out ssmEl) ||
                !NextGenMathHelpers.MulU64(cfg.DModel, inProj, out ssmInEl) ||
                !NextGenMathHelpers.MulU64(cfg.KConv, convDim, out convWEl) ||
                !NextGenMathHelpers.MulU64(cfg.InnerSize, cfg.DModel, out ssmOutEl))
                return M9Status.ErrOverflow;
            if (convDim > int.MaxValue || inProj > int.MaxValue || convEl > int.MaxValue ||
                ssmEl > int.MaxValue || ssmInEl > int.MaxValue || convWEl > int.MaxValue || ssmOutEl > int.MaxValue)
                return M9Status.ErrOverflow;

            outDims = new M9Mamba2Dims {
                DHead = (int)(cfg.InnerSize / cfg.NHead),
                DGroup = (int)(cfg.InnerSize / cfg.NGroups),
                HeadsPerGroup = (int)(cfg.NHead / cfg.NGroups),
                ConvHistTaps = (int)hist,
                ConvDim = (int)convDim,
                InProj = (int)inProj,
                ConvElems = (int)convEl,
                SsmElems = (int)ssmEl,
                SsmInElems = (int)ssmInEl,
                ConvWElems = (int)convWEl,
                SsmOutElems = (int)ssmOutEl
            };
            return M9Status.Ok;
        }

        internal static M9Status InitState(M9Mamba2Config cfg, out M9Mamba2State st)
        {
            st = null;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            st = new M9Mamba2State {
                LayerId = cfg.LayerId,
                ConvHead = 0u,
                TokensProcessed = 0UL,
                Generation = 0UL,
                ConvRing = d.ConvElems > 0 ? new double[d.ConvElems] : new double[0],
                SsmState = new double[d.SsmElems]
            };
            return M9Status.Ok;
        }

        internal static bool StateBitEqual(M9Mamba2Config cfg, M9Mamba2State a, M9Mamba2State b)
        {
            if (a == null || b == null) return false;
            M9Mamba2Dims d;
            if (ValidateMamba2Config(cfg, out d) != M9Status.Ok) return false;
            if (a.LayerId != b.LayerId || a.ConvHead != b.ConvHead ||
                a.TokensProcessed != b.TokensProcessed || a.Generation != b.Generation)
                return false;
            if (a.SsmState == null || b.SsmState == null || a.SsmState.Length < d.SsmElems || b.SsmState.Length < d.SsmElems)
                return false;
            if (d.ConvElems > 0) {
                if (a.ConvRing == null || b.ConvRing == null || a.ConvRing.Length < d.ConvElems || b.ConvRing.Length < d.ConvElems)
                    return false;
                for (int i = 0; i < d.ConvElems; i++) {
                    if (NextGenMathHelpers.F64ToU64(a.ConvRing[i]) != NextGenMathHelpers.F64ToU64(b.ConvRing[i]))
                        return false;
                }
            }
            for (int i = 0; i < d.SsmElems; i++) {
                if (NextGenMathHelpers.F64ToU64(a.SsmState[i]) != NextGenMathHelpers.F64ToU64(b.SsmState[i]))
                    return false;
            }
            return true;
        }

        static M9Status ValidateWeightsAndState(M9Mamba2Config cfg, M9Mamba2Dims d, M9Mamba2Weights w, M9Mamba2State st)
        {
            if (w == null || st == null) return M9Status.ErrNull;
            if (w.SsmIn == null || w.SsmConv1dW == null || w.SsmDtBias == null ||
                w.SsmA == null || w.SsmD == null || w.SsmNorm == null || w.SsmOut == null || st.SsmState == null)
                return M9Status.ErrNull;
            if (cfg.UseConvBias && w.SsmConv1dB == null) return M9Status.ErrNull;
            if (d.ConvElems > 0 && (st.ConvRing == null || st.ConvRing.Length < d.ConvElems)) return M9Status.ErrBadLen;
            if (st.SsmState.Length < d.SsmElems) return M9Status.ErrBadLen;
            uint maxHead = d.ConvHistTaps > 0 ? (uint)d.ConvHistTaps : 1u;
            if (st.ConvHead >= maxHead || st.LayerId != cfg.LayerId) return M9Status.ErrStateRange;
            if (!NextGenMathHelpers.AllFiniteF64(w.SsmIn, 0, d.SsmInElems) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmConv1dW, 0, d.ConvWElems) ||
                (cfg.UseConvBias && !NextGenMathHelpers.AllFiniteF64(w.SsmConv1dB, 0, d.ConvDim)) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmDtBias, 0, (int)cfg.NHead) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmA, 0, (int)cfg.NHead) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmD, 0, (int)cfg.NHead) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmNorm, 0, (int)cfg.InnerSize) ||
                !NextGenMathHelpers.AllFiniteF64(w.SsmOut, 0, d.SsmOutElems) ||
                (d.ConvElems > 0 && !NextGenMathHelpers.AllFiniteF64(st.ConvRing, 0, d.ConvElems)) ||
                !NextGenMathHelpers.AllFiniteF64(st.SsmState, 0, d.SsmElems))
                return M9Status.ErrNonFinite;
            if (cfg.RequireNegA) {
                for (int hd = 0; hd < cfg.NHead; hd++) {
                    if (w.SsmA[hd] > 0.0) return M9Status.ErrBadCfg;
                }
            }
            return M9Status.Ok;
        }

        static void Conv1dRingStep(
            M9Mamba2Config cfg,
            M9Mamba2Dims d,
            M9Mamba2Weights w,
            double[] proj,
            int xRawOff,
            double[] convRing,
            uint convHead,
            double[] xbcOut,
            int xbcOff)
        {
            int hist = d.ConvHistTaps;
            int kConv = (int)cfg.KConv;
            for (int ch = 0; ch < d.ConvDim; ch++) {
                double acc = cfg.UseConvBias ? w.SsmConv1dB[ch] : 0.0;
                int wBase = ch * kConv;
                for (int tap = 0; tap < hist; tap++) {
                    int slot = (int)(((uint)convHead + (uint)tap) % (uint)hist);
                    acc += convRing[slot * d.ConvDim + ch] * w.SsmConv1dW[wBase + tap];
                }
                acc += proj[xRawOff + ch] * w.SsmConv1dW[wBase + hist];
                xbcOut[xbcOff + ch] = NextGenMathHelpers.SiluF64(acc);
            }
        }

        static M9Status ComputeDtG(M9Mamba2Config cfg, M9Mamba2Weights w, double[] proj, int dtRawOff, double[] dtOut, int dtOff, double[] gOut, int gOff)
        {
            for (int hd = 0; hd < cfg.NHead; hd++) {
                double dt = NextGenMathHelpers.SoftplusF64(proj[dtRawOff + hd] + w.SsmDtBias[hd]);
                if (cfg.ClampDt) {
                    if (dt < cfg.DtMin) dt = cfg.DtMin;
                    if (dt > cfg.DtMax) dt = cfg.DtMax;
                }
                double g = dt * w.SsmA[hd];
                if (!NextGenMathHelpers.IsFiniteF64(dt) || !NextGenMathHelpers.IsFiniteF64(g) || g > 700.0)
                    return M9Status.ErrNonFinite;
                dtOut[dtOff + hd] = dt;
                gOut[gOff + hd] = g;
            }
            return M9Status.Ok;
        }

        internal static M9Status StepFp64(M9Mamba2Config cfg, M9Mamba2Weights w, M9Mamba2State st, double[] xIn, int xOff, double[] yOut, int yOff)
        {
            if (xIn == null || yOut == null) return M9Status.ErrNull;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            rc = ValidateWeightsAndState(cfg, d, w, st);
            if (rc != M9Status.Ok) return rc;
            int dModel = (int)cfg.DModel;
            if (!NextGenMathHelpers.AllFiniteF64(xIn, xOff, dModel)) return M9Status.ErrNonFinite;
            if (st.TokensProcessed == ulong.MaxValue) return M9Status.ErrOverflow;

            int inner = (int)cfg.InnerSize;
            int nHead = (int)cfg.NHead;
            int sSz = (int)cfg.DState;
            int gs = (int)cfg.NGroups * sSz;
            var xTok = new double[dModel];
            Buffer.BlockCopy(xIn, xOff * 8, xTok, 0, dModel * 8);

            var proj = new double[d.InProj];
            NextGenMathHelpers.MatvecGgml(xTok, w.SsmIn, dModel, d.InProj, proj);
            if (!NextGenMathHelpers.AllFiniteF64(proj, 0, d.InProj)) return M9Status.ErrNonFinite;

            var xbc = new double[d.ConvDim];
            Conv1dRingStep(cfg, d, w, proj, inner, st.ConvRing, st.ConvHead, xbc, 0);
            if (!NextGenMathHelpers.AllFiniteF64(xbc, 0, d.ConvDim)) return M9Status.ErrNonFinite;

            var dt = new double[nHead];
            var g = new double[nHead];
            rc = ComputeDtG(cfg, w, proj, inner + d.ConvDim, dt, 0, g, 0);
            if (rc != M9Status.Ok) return rc;

            var nextSsm = new double[d.SsmElems];
            var yRaw = new double[inner];
            for (int hd = 0; hd < nHead; hd++) {
                int grp = hd / d.HeadsPerGroup;
                double decay = Math.Exp(g[hd]);
                if (!NextGenMathHelpers.IsFiniteF64(decay)) return M9Status.ErrNonFinite;
                double dtH = dt[hd];
                double dSkip = w.SsmD[hd];
                int bOff = inner + grp * sSz;
                int cOff = inner + gs + grp * sSz;
                for (int p = 0; p < d.DHead; p++) {
                    int rowOff = (hd * d.DHead + p) * sSz;
                    double xP = xbc[hd * d.DHead + p];
                    double acc = dSkip * xP;
                    for (int n = 0; n < sSz; n++) {
                        double sn = decay * st.SsmState[rowOff + n] + dtH * xP * xbc[bOff + n];
                        nextSsm[rowOff + n] = sn;
                        acc += sn * xbc[cOff + n];
                    }
                    yRaw[hd * d.DHead + p] = acc;
                }
            }
            if (!NextGenMathHelpers.AllFiniteF64(nextSsm, 0, d.SsmElems) ||
                !NextGenMathHelpers.AllFiniteF64(yRaw, 0, inner))
                return M9Status.ErrNonFinite;

            var zVec = new double[inner];
            Buffer.BlockCopy(proj, 0, zVec, 0, inner * 8);
            var yg = new double[inner];
            NextGenMathHelpers.GroupRmsNormGated(yRaw, zVec, w.SsmNorm, inner, (int)cfg.NGroups, cfg.RmsEps, yg);
            if (!NextGenMathHelpers.AllFiniteF64(yg, 0, inner)) return M9Status.ErrNonFinite;

            var yTmp = new double[dModel];
            NextGenMathHelpers.MatvecGgml(yg, w.SsmOut, inner, dModel, yTmp);
            if (!NextGenMathHelpers.AllFiniteF64(yTmp, 0, dModel)) return M9Status.ErrNonFinite;

            // Atomic commit
            if (d.ConvHistTaps > 0) {
                int slotOff = (int)st.ConvHead * d.ConvDim;
                Buffer.BlockCopy(proj, inner * 8, st.ConvRing, slotOff * 8, d.ConvDim * 8);
                st.ConvHead = (uint)(((uint)st.ConvHead + 1u) % (uint)d.ConvHistTaps);
            }
            Buffer.BlockCopy(nextSsm, 0, st.SsmState, 0, d.SsmElems * 8);
            st.TokensProcessed += 1UL;
            Buffer.BlockCopy(yTmp, 0, yOut, yOff * 8, dModel * 8);
            return M9Status.Ok;
        }

        internal static M9Status ForwardSeqFp64(M9Mamba2Config cfg, M9Mamba2Weights w, M9Mamba2State st, double[] xSeq, int seqLen, double[] ySeq)
        {
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            rc = ValidateWeightsAndState(cfg, d, w, st);
            if (rc != M9Status.Ok) return rc;
            if (seqLen == 0) return M9Status.Ok;
            if (xSeq == null || ySeq == null || seqLen < 0) return M9Status.ErrNull;
            int dModel = (int)cfg.DModel;
            if (!NextGenMathHelpers.AllFiniteF64(xSeq, 0, seqLen * dModel)) return M9Status.ErrNonFinite;

            for (int t = 0; t < seqLen; t++) {
                rc = StepFp64(cfg, w, st, xSeq, t * dModel, ySeq, t * dModel);
                if (rc != M9Status.Ok) return rc;
            }
            return M9Status.Ok;
        }

        internal static M9Status ForwardSsdChunkedFp64(
            M9Mamba2Config cfg,
            M9Mamba2Weights w,
            M9Mamba2State st,
            double[] xSeq,
            int seqLen,
            uint chunkSize,
            double[] ySeq)
        {
            if (chunkSize == 0u || chunkSize > MaxChunkSize) return M9Status.ErrBadCfg;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            rc = ValidateWeightsAndState(cfg, d, w, st);
            if (rc != M9Status.Ok) return rc;
            if (seqLen == 0) return M9Status.Ok;
            if (xSeq == null || ySeq == null || seqLen < 0) return M9Status.ErrNull;

            int dModel = (int)cfg.DModel;
            int inner = (int)cfg.InnerSize;
            int nHead = (int)cfg.NHead;
            int sSz = (int)cfg.DState;
            int gs = (int)cfg.NGroups * sSz;
            int lCap = (int)chunkSize;
            if (!NextGenMathHelpers.AllFiniteF64(xSeq, 0, seqLen * dModel)) return M9Status.ErrNonFinite;

            var zs = new double[lCap * inner];
            var xbcs = new double[lCap * d.ConvDim];
            var dts = new double[lCap * nHead];
            var gsArr = new double[lCap * nHead];
            var gCum = new double[lCap];
            var chunkY = new double[lCap * inner];
            var proj = new double[d.InProj];
            var xTok = new double[dModel];
            var yRawTau = new double[inner];
            var zTau = new double[inner];
            var yg = new double[inner];
            var yTok = new double[dModel];

            for (int c0 = 0; c0 < seqLen; c0 += lCap) {
                int L = Math.Min(seqLen - c0, lCap);
                for (int tau = 0; tau < L; tau++) {
                    Buffer.BlockCopy(xSeq, (c0 + tau) * dModel * 8, xTok, 0, dModel * 8);
                    NextGenMathHelpers.MatvecGgml(xTok, w.SsmIn, dModel, d.InProj, proj);
                    if (!NextGenMathHelpers.AllFiniteF64(proj, 0, d.InProj)) return M9Status.ErrNonFinite;
                    Buffer.BlockCopy(proj, 0, zs, tau * inner * 8, inner * 8);
                    Conv1dRingStep(cfg, d, w, proj, inner, st.ConvRing, st.ConvHead, xbcs, tau * d.ConvDim);
                    if (!NextGenMathHelpers.AllFiniteF64(xbcs, tau * d.ConvDim, d.ConvDim)) return M9Status.ErrNonFinite;
                    if (d.ConvHistTaps > 0) {
                        int slotOff = (int)st.ConvHead * d.ConvDim;
                        Buffer.BlockCopy(proj, inner * 8, st.ConvRing, slotOff * 8, d.ConvDim * 8);
                        st.ConvHead = (uint)(((uint)st.ConvHead + 1u) % (uint)d.ConvHistTaps);
                    }
                    rc = ComputeDtG(cfg, w, proj, inner + d.ConvDim, dts, tau * nHead, gsArr, tau * nHead);
                    if (rc != M9Status.Ok) return rc;
                }

                for (int hd = 0; hd < nHead; hd++) {
                    int grp = hd / d.HeadsPerGroup;
                    double dSkip = w.SsmD[hd];
                    double accG = 0.0;
                    for (int tau = 0; tau < L; tau++) {
                        accG += gsArr[tau * nHead + hd];
                        gCum[tau] = accG;
                    }
                    for (int tau = 0; tau < L; tau++) {
                        int xbcTau = tau * d.ConvDim;
                        int cTau = xbcTau + inner + gs + grp * sSz;
                        double decTau = Math.Exp(gCum[tau]);
                        if (!NextGenMathHelpers.IsFiniteF64(decTau)) return M9Status.ErrNonFinite;
                        for (int p = 0; p < d.DHead; p++) {
                            int rowOff = (hd * d.DHead + p) * sSz;
                            double val = dSkip * xbcs[xbcTau + hd * d.DHead + p];
                            double inter = 0.0;
                            for (int n = 0; n < sSz; n++) inter += st.SsmState[rowOff + n] * xbcs[cTau + n];
                            val += decTau * inter;
                            for (int s = 0; s <= tau; s++) {
                                int xbcS = s * d.ConvDim;
                                int bS = xbcS + inner + grp * sSz;
                                double wTs = Math.Exp(gCum[tau] - gCum[s]);
                                if (!NextGenMathHelpers.IsFiniteF64(wTs)) return M9Status.ErrNonFinite;
                                double cb = 0.0;
                                for (int n = 0; n < sSz; n++) cb += xbcs[cTau + n] * xbcs[bS + n];
                                val += wTs * cb * dts[s * nHead + hd] * xbcs[xbcS + hd * d.DHead + p];
                            }
                            chunkY[tau * inner + hd * d.DHead + p] = val;
                        }
                    }

                    double decEnd = Math.Exp(gCum[L - 1]);
                    if (!NextGenMathHelpers.IsFiniteF64(decEnd)) return M9Status.ErrNonFinite;
                    for (int p = 0; p < d.DHead; p++) {
                        int rowOff = (hd * d.DHead + p) * sSz;
                        for (int n = 0; n < sSz; n++) {
                            double newSn = decEnd * st.SsmState[rowOff + n];
                            for (int s = 0; s < L; s++) {
                                int xbcS = s * d.ConvDim;
                                int bS = xbcS + inner + grp * sSz;
                                double wEnd = Math.Exp(gCum[L - 1] - gCum[s]);
                                if (!NextGenMathHelpers.IsFiniteF64(wEnd)) return M9Status.ErrNonFinite;
                                newSn += wEnd * dts[s * nHead + hd] * xbcs[xbcS + hd * d.DHead + p] * xbcs[bS + n];
                            }
                            if (!NextGenMathHelpers.IsFiniteF64(newSn)) return M9Status.ErrNonFinite;
                            st.SsmState[rowOff + n] = newSn;
                        }
                    }
                }

                for (int tau = 0; tau < L; tau++) {
                    if (!NextGenMathHelpers.AllFiniteF64(chunkY, tau * inner, inner)) return M9Status.ErrNonFinite;
                    Buffer.BlockCopy(chunkY, tau * inner * 8, yRawTau, 0, inner * 8);
                    Buffer.BlockCopy(zs, tau * inner * 8, zTau, 0, inner * 8);
                    NextGenMathHelpers.GroupRmsNormGated(yRawTau, zTau, w.SsmNorm, inner, (int)cfg.NGroups, cfg.RmsEps, yg);
                    if (!NextGenMathHelpers.AllFiniteF64(yg, 0, inner)) return M9Status.ErrNonFinite;
                    NextGenMathHelpers.MatvecGgml(yg, w.SsmOut, inner, dModel, yTok);
                    if (!NextGenMathHelpers.AllFiniteF64(yTok, 0, dModel)) return M9Status.ErrNonFinite;
                    Buffer.BlockCopy(yTok, 0, ySeq, (c0 + tau) * dModel * 8, dModel * 8);
                }
                st.TokensProcessed += (ulong)L;
            }
            return M9Status.Ok;
        }

        internal static M9Status CkptSizeBytes(M9Mamba2Config cfg, out int outBytes)
        {
            outBytes = 0;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            ulong total = CkptHeaderBytes + ((ulong)d.ConvElems + (ulong)d.SsmElems) * 8UL;
            if (total > int.MaxValue) return M9Status.ErrOverflow;
            outBytes = (int)total;
            return M9Status.Ok;
        }

        internal static M9Status CkptSave(M9Mamba2Config cfg, M9Mamba2State st, out byte[] blob)
        {
            blob = null;
            if (st == null) return M9Status.ErrNull;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            if (st.SsmState == null || st.SsmState.Length < d.SsmElems) return M9Status.ErrBadLen;
            if (d.ConvElems > 0 && (st.ConvRing == null || st.ConvRing.Length < d.ConvElems)) return M9Status.ErrBadLen;
            uint maxHead = d.ConvHistTaps > 0 ? (uint)d.ConvHistTaps : 1u;
            if (st.ConvHead >= maxHead || st.LayerId != cfg.LayerId) return M9Status.ErrStateRange;
            if ((d.ConvElems > 0 && !NextGenMathHelpers.AllFiniteF64(st.ConvRing, 0, d.ConvElems)) ||
                !NextGenMathHelpers.AllFiniteF64(st.SsmState, 0, d.SsmElems))
                return M9Status.ErrNonFinite;

            ulong payloadBytes = ((ulong)d.ConvElems + (ulong)d.SsmElems) * 8UL;
            ulong totalBytes = CkptHeaderBytes + payloadBytes;
            if (totalBytes > int.MaxValue) return M9Status.ErrOverflow;
            var dst = new byte[(int)totalBytes];
            int pos = (int)CkptHeaderBytes;
            for (int i = 0; i < d.ConvElems; i++) {
                NextGenMathHelpers.WriteU64Le(dst, pos, NextGenMathHelpers.F64ToU64(st.ConvRing[i]));
                pos += 8;
            }
            for (int i = 0; i < d.SsmElems; i++) {
                NextGenMathHelpers.WriteU64Le(dst, pos, NextGenMathHelpers.F64ToU64(st.SsmState[i]));
                pos += 8;
            }
            uint payloadCrc = NextGenMathHelpers.Crc32c(dst, (int)CkptHeaderBytes, (int)payloadBytes);
            uint flags = CkptFlagFp64Exact | (cfg.UseConvBias ? CkptFlagConvBias : 0u);
            NextGenMathHelpers.WriteU32Le(dst, 0, CkptMagic);
            NextGenMathHelpers.WriteU32Le(dst, 4, CkptVersion);
            NextGenMathHelpers.WriteU32Le(dst, 8, CkptHeaderBytes);
            NextGenMathHelpers.WriteU32Le(dst, 12, flags);
            NextGenMathHelpers.WriteU32Le(dst, 16, cfg.DModel);
            NextGenMathHelpers.WriteU32Le(dst, 20, cfg.InnerSize);
            NextGenMathHelpers.WriteU32Le(dst, 24, cfg.NGroups);
            NextGenMathHelpers.WriteU32Le(dst, 28, cfg.DState);
            NextGenMathHelpers.WriteU32Le(dst, 32, cfg.NHead);
            NextGenMathHelpers.WriteU32Le(dst, 36, cfg.KConv);
            NextGenMathHelpers.WriteU32Le(dst, 40, st.ConvHead);
            NextGenMathHelpers.WriteU32Le(dst, 44, st.LayerId);
            NextGenMathHelpers.WriteU64Le(dst, 48, st.TokensProcessed);
            NextGenMathHelpers.WriteU64Le(dst, 56, st.Generation);
            NextGenMathHelpers.WriteU64Le(dst, 64, payloadBytes);
            NextGenMathHelpers.WriteU32Le(dst, 72, payloadCrc);
            uint hdrCrc = NextGenMathHelpers.Crc32c(dst, 0, 76);
            NextGenMathHelpers.WriteU32Le(dst, 76, hdrCrc);
            blob = dst;
            return M9Status.Ok;
        }

        internal static M9Status CkptRestore(M9Mamba2Config cfg, byte[] src, M9CkptExpect expect, M9Mamba2State dstSt)
        {
            if (src == null || dstSt == null || dstSt.SsmState == null) return M9Status.ErrNull;
            M9Mamba2Dims d;
            M9Status rc = ValidateMamba2Config(cfg, out d);
            if (rc != M9Status.Ok) return rc;
            if (dstSt.SsmState.Length < d.SsmElems) return M9Status.ErrBadLen;
            if (d.ConvElems > 0 && (dstSt.ConvRing == null || dstSt.ConvRing.Length < d.ConvElems)) return M9Status.ErrBadLen;
            if (src.Length < (int)CkptHeaderBytes) return M9Status.ErrCkptTruncated;

            if (NextGenMathHelpers.ReadU32Le(src, 0) != CkptMagic) return M9Status.ErrCkptBadMagic;
            if (NextGenMathHelpers.ReadU32Le(src, 4) != CkptVersion) return M9Status.ErrCkptBadVersion;
            if (NextGenMathHelpers.ReadU32Le(src, 8) != CkptHeaderBytes) return M9Status.ErrCkptBadHeader;
            if (NextGenMathHelpers.ReadU32Le(src, 76) != NextGenMathHelpers.Crc32c(src, 0, 76))
                return M9Status.ErrCkptBadHdrCrc;

            uint flags = NextGenMathHelpers.ReadU32Le(src, 12);
            uint dm = NextGenMathHelpers.ReadU32Le(src, 16);
            uint inner = NextGenMathHelpers.ReadU32Le(src, 20);
            uint ng = NextGenMathHelpers.ReadU32Le(src, 24);
            uint ds = NextGenMathHelpers.ReadU32Le(src, 28);
            uint nh = NextGenMathHelpers.ReadU32Le(src, 32);
            uint kc = NextGenMathHelpers.ReadU32Le(src, 36);
            uint convHead = NextGenMathHelpers.ReadU32Le(src, 40);
            uint layerId = NextGenMathHelpers.ReadU32Le(src, 44);
            ulong tokens = NextGenMathHelpers.ReadU64Le(src, 48);
            ulong gen = NextGenMathHelpers.ReadU64Le(src, 56);
            ulong payBytes = NextGenMathHelpers.ReadU64Le(src, 64);
            uint payCrcStored = NextGenMathHelpers.ReadU32Le(src, 72);

            uint expectedFlags = CkptFlagFp64Exact | (cfg.UseConvBias ? CkptFlagConvBias : 0u);
            if ((flags & ~CkptFlagsKnown) != 0u || flags != expectedFlags) return M9Status.ErrCkptBadHeader;
            if (dm != cfg.DModel || inner != cfg.InnerSize || ng != cfg.NGroups ||
                ds != cfg.DState || nh != cfg.NHead || kc != cfg.KConv || layerId != cfg.LayerId)
                return M9Status.ErrCkptShapeMismatch;
            uint maxHead = d.ConvHistTaps > 0 ? (uint)d.ConvHistTaps : 1u;
            if (convHead >= maxHead) return M9Status.ErrCkptBadHeader;

            ulong expectedPay = ((ulong)d.ConvElems + (ulong)d.SsmElems) * 8UL;
            ulong expectedTotal = CkptHeaderBytes + expectedPay;
            if (payBytes != expectedPay) return M9Status.ErrCkptBadSize;
            if ((ulong)src.Length < expectedTotal) return M9Status.ErrCkptTruncated;
            if ((ulong)src.Length > expectedTotal) return M9Status.ErrCkptTrailingBytes;

            if (expect != null) {
                if ((expect.CheckLayerId && layerId != expect.LayerId) ||
                    (expect.CheckTokens && tokens != expect.TokensProcessed) ||
                    (expect.CheckGeneration && gen != expect.Generation))
                    return M9Status.ErrCkptExpectMismatch;
            }
            if (payCrcStored != NextGenMathHelpers.Crc32c(src, (int)CkptHeaderBytes, (int)expectedPay))
                return M9Status.ErrCkptBadPayloadCrc;

            int pos = (int)CkptHeaderBytes;
            for (int i = 0; i < d.ConvElems + d.SsmElems; i++) {
                ulong word = NextGenMathHelpers.ReadU64Le(src, pos);
                if ((word & 0x7FF0000000000000UL) == 0x7FF0000000000000UL)
                    return M9Status.ErrCkptNonFinite;
                pos += 8;
            }

            pos = (int)CkptHeaderBytes;
            for (int i = 0; i < d.ConvElems; i++) {
                dstSt.ConvRing[i] = NextGenMathHelpers.U64ToF64(NextGenMathHelpers.ReadU64Le(src, pos));
                pos += 8;
            }
            for (int i = 0; i < d.SsmElems; i++) {
                dstSt.SsmState[i] = NextGenMathHelpers.U64ToF64(NextGenMathHelpers.ReadU64Le(src, pos));
                pos += 8;
            }
            dstSt.LayerId = layerId;
            dstSt.ConvHead = convHead;
            dstSt.TokensProcessed = tokens;
            dstSt.Generation = gen;
            return M9Status.Ok;
        }

        internal static M9Status CheckPromptNoBos(string prompt)
        {
            if (string.IsNullOrEmpty(prompt)) return M9Status.ErrBadLen;
            if (prompt.StartsWith("<s>", StringComparison.Ordinal)) return M9Status.ErrXmlLeadingBos;
            if (!prompt.StartsWith("<|im_start|>", StringComparison.Ordinal)) return M9Status.ErrXmlBadSyntax;
            return M9Status.Ok;
        }
    }

    // =========================================================================
    // Subsystem M10: GLM-5.3-Flash ("glm5-next" / "glm5next", MIT License)
    // =========================================================================

    internal enum M10Status
    {
        Ok = 0,
        ErrNullPtr = -1,
        ErrInvalidArg = -2,
        ErrBadShape = -3,
        ErrBadAlign = -4,
        ErrOverflow = -5,
        ErrBufferTooSmall = -6,
        ErrNonFinite = -7,
        ErrNegZero = -8,
        ErrPoisonLeak = -9,
        ErrOobIndex = -10,
        ErrCrcMismatch = -11,
        ErrTolerance = -12,
        ErrContractViolation = -13,
        ErrBadMagic = -14,
        ErrBadVersion = -15,
        ErrCkptMismatch = -16,
        ErrAliasRejected = -17,
        ErrAliasFingerprint = -18,
        ErrPrefixCollision = -19,
        ErrCapacityOverflow = -20,
        ErrAliasing = -21,
        ErrTruncated = -22,
        ErrTrailingBytes = -23
    }

    internal enum M10ArchKind
    {
        Invalid = 0,
        Glm5NextCanonical = 1,
        Glm5NextAlias = 2
    }

    internal enum M10QuantId
    {
        Invalid = 0,
        UdQ2KXl = 1,
        UdIq3Xxs = 2,
        UdQ3KXl = 3,
        UdIq4Xs = 4,
        UdQ4KXl = 5
    }

    internal sealed class M10ArchResult
    {
        internal M10ArchKind Kind { get; set; }
        internal string CanonicalArch { get; set; } = "";
        internal string ExpectedKeyPrefix { get; set; } = "";
        internal uint InputLen { get; set; }
        internal bool WarnAliasNormalized { get; set; }
        internal bool RemapMetadataPrefix { get; set; }
    }

    internal sealed class M10ArchFingerprint
    {
        internal ulong BlockCount { get; set; }
        internal uint ExpertCount { get; set; }
        internal uint ExpertUsedCount { get; set; }
        internal bool HasGlm5NextPrefixKeys { get; set; }
        internal bool HasGlm5DashNextPrefixKeys { get; set; }
        internal bool HasKdaMetadata { get; set; }
        internal bool HasNopeSparseMlaMetadata { get; set; }
        internal bool HasMhcMetadata { get; set; }
        internal bool HasBlk0Tensors { get; set; }
        internal bool BackendEnabled { get; set; }
        internal bool RequireBackendEnabled { get; set; }
    }

    internal sealed class M10ModelMeta
    {
        internal string ModelName { get; set; } = "";
        internal string UpstreamRepo { get; set; } = "";
        internal string CanonicalArch { get; set; } = "";
        internal string LegacyAlias { get; set; } = "";
        internal string LicenseSpdx { get; set; } = "";
        internal uint TotalParamsBillions { get; set; }
        internal uint ActiveParamsBillions { get; set; }
        internal uint TrunkLayers { get; set; }
        internal uint MtpLayers { get; set; }
        internal uint TotalBlocks { get; set; }
        internal uint DenseStemLayers { get; set; }
        internal uint KdaLayers { get; set; }
        internal uint MlaLayers { get; set; }
        internal uint MhcStreams { get; set; }
        internal uint HiddenDim { get; set; }
        internal uint NumHeads { get; set; }
        internal uint VocabSize { get; set; }
        internal uint KvLoraRank { get; set; }
        internal uint IndexerHeads { get; set; }
        internal uint IndexerHeadDim { get; set; }
        internal uint SparseTopkTokens { get; set; }
        internal uint RoutedExperts { get; set; }
        internal uint ActiveRoutedExperts { get; set; }
        internal uint SharedExperts { get; set; }
        internal uint ExpertFfnDim { get; set; }
        internal uint MaxCtxTokens { get; set; }
        internal uint VitLayers { get; set; }
        internal uint VitImagePx { get; set; }
        internal uint VitPatchPx { get; set; }
        internal uint VitMerge { get; set; }
        internal bool IsPermissiveMit { get; set; }
        internal bool IsCommercialAllowed { get; set; }
        internal bool RequiresCustomReview { get; set; }
        internal bool FlagshipLicenseWarning { get; set; }
        internal bool ArcaneSiliconVerified { get; set; }
    }

    internal sealed class M10KdaParams
    {
        internal uint SeqLen { get; set; }
        internal uint NumKHeads { get; set; }
        internal uint NumVHeads { get; set; }
        internal uint HeadDimK { get; set; }
        internal uint HeadDimV { get; set; }
        internal uint ChunkSize { get; set; }
        internal double Eps { get; set; } = 1e-6;
        internal byte DecayMode { get; set; }
        internal bool VHeadTiled { get; set; }
        internal bool UseRawGates { get; set; }
        internal bool ApplyQScale { get; set; }
        internal bool StrictNoNegZero { get; set; }
    }

    internal sealed class M10KdaCkptMeta
    {
        internal uint Flags { get; set; }
        internal uint DecayMode { get; set; }
        internal uint NumKHeads { get; set; }
        internal uint NumVHeads { get; set; }
        internal uint HeadDimK { get; set; }
        internal uint HeadDimV { get; set; }
        internal uint LayerId { get; set; }
        internal ulong TokensProcessed { get; set; }
        internal ulong Generation { get; set; }
    }

    internal sealed class M10MlaParams
    {
        internal uint NumHeads { get; set; }
        internal uint KvLoraRank { get; set; }
        internal uint QkNopeDim { get; set; }
        internal uint QkRopeDim { get; set; }
        internal uint VHeadDim { get; set; }
        internal uint SeqLen { get; set; }
        internal double Scale { get; set; }
        internal bool StrictNoNegZero { get; set; }
    }

    internal sealed class M10MlaPagedParams
    {
        internal M10MlaParams Base { get; set; } = new M10MlaParams();
        internal uint PageSize { get; set; }
        internal uint NumLogicalPages { get; set; }
        internal uint NumPhysPages { get; set; }
        internal uint PoolBlockSize { get; set; }
        internal uint MaxSparseBlocks { get; set; }
        internal bool EnforceTailMask { get; set; } = true;
        internal bool UseSparseBlocks { get; set; }
    }

    internal sealed class M10FleetSpec
    {
        internal uint NumCards { get; set; }
        internal ulong RawVramPerCard { get; set; }
        internal ulong ReservePerCard { get; set; }
        internal ulong HostRamFloorBytes { get; set; }
        internal bool Neo2644OrNewer { get; set; }
    }

    internal sealed class M10FootprintReq
    {
        internal ulong WeightBytes { get; set; }
        internal ulong CtxTokens { get; set; }
        internal ulong ConcurrentSlots { get; set; }
        internal uint NumKdaLayers { get; set; }
        internal uint NumMlaLayers { get; set; }
        internal uint NumVHeads { get; set; }
        internal uint HeadDimK { get; set; }
        internal uint HeadDimV { get; set; }
        internal uint StateElemBytes { get; set; }
        internal uint KvLoraRank { get; set; }
        internal uint QkRopeDim { get; set; }
        internal uint KvElemBytes { get; set; }
        internal uint IndexerHeadDim { get; set; }
        internal uint IndexerElemBytes { get; set; }
        internal ulong ExtraOverheadBytes { get; set; }
        internal bool IsSyntheticDims { get; set; }
    }

    internal sealed class M10FootprintEst
    {
        internal ulong WeightBytes { get; set; }
        internal ulong KvLatentBytes { get; set; }
        internal ulong IndexerKvBytes { get; set; }
        internal ulong KdaStateBytes { get; set; }
        internal ulong ExtraOverheadBytes { get; set; }
        internal ulong TotalRequiredBytes { get; set; }
        internal ulong RawFleetVramBytes { get; set; }
        internal ulong ReserveFleetBytes { get; set; }
        internal ulong SafeFleetVramBytes { get; set; }
        internal ulong PerCardAvgBytes { get; set; }
        internal ulong HeadroomBytes { get; set; }
        internal ulong OverflowRamBytes { get; set; }
        internal ulong MinHostRamBytes { get; set; }
        internal bool Fits100PctVram { get; set; }
        internal bool IsSyntheticDims { get; set; }
        internal bool ArcaneSiliconBenchOk { get; set; }
    }

    internal static class M10Glm5NextService
    {
        internal const uint PoisonU32 = 0x7FC01234u;
        internal const uint DirtyU32 = 0xA5A55A5Au;
        internal const uint NoIndexU32 = 0xFFFFFFFFu;
        internal const int ArchMaxLen = 32;
        internal const int LicenseMaxLen = 32;

        internal const uint KdaCkptMagicU32 = 0x4B30314Du; // "M10K"
        internal const uint KdaCkptVersion = 1u;
        internal const uint KdaCkptHeaderBytes = 80u;
        internal const uint KdaCkptFlagCanonZero = 1u << 0;

        internal const byte DecayScalarGdn = 0;
        internal const byte DecayChannelKda = 1;
        internal const byte PoolMax = 0;
        internal const byte PoolMean = 1;

        internal const uint Glm53TotalParamsB = 320u;
        internal const uint Glm53ActiveParamsB = 18u;
        internal const uint Glm53TrunkLayers = 45u;
        internal const uint Glm53MtpLayers = 1u;
        internal const uint Glm53TotalBlocks = 46u;
        internal const uint Glm53DenseStemLayers = 3u;
        internal const uint Glm53KdaLayers = 34u;
        internal const uint Glm53MlaLayers = 11u;
        internal const uint Glm53MhcStreams = 4u;
        internal const uint Glm53HiddenDim = 4096u;
        internal const uint Glm53NumHeads = 64u;
        internal const uint Glm53VocabSize = 154880u;
        internal const uint Glm53KvLoraRank = 512u;
        internal const uint Glm53IndexerHeads = 32u;
        internal const uint Glm53IndexerHeadDim = 128u;
        internal const uint Glm53SparseTopkTokens = 2048u;
        internal const uint Glm53RoutedExperts = 288u;
        internal const uint Glm53ActiveRouted = 8u;
        internal const uint Glm53SharedExperts = 1u;
        internal const uint Glm53ExpertFfnDim = 2048u;
        internal const uint Glm53MaxCtxTokens = 1048576u;
        internal const uint Glm53VitLayers = 24u;
        internal const uint Glm53VitImagePx = 448u;
        internal const uint Glm53VitPatchPx = 14u;
        internal const uint Glm53VitMerge = 2u;
        internal const ulong Glm53MaxFingerprintBlks = 128UL;

        internal const ulong B70Pre2644RawBytes = 32534377267UL;
        internal const ulong B70Neo2644RawBytes = 33554432000UL;
        internal const ulong B70DefaultReserveBytes = 1610612736UL;
        internal const ulong B70HostFloorBytes = 4831838208UL;

        internal const ulong QuantUdQ2KXlEstBytes = 108400000000UL;
        internal const ulong QuantUdIq3XxsEstBytes = 120400000000UL;
        internal const ulong QuantUdQ3KXlEstBytes = 147500000000UL;
        internal const ulong QuantUdIq4XsEstBytes = 156800000000UL;
        internal const ulong QuantUdQ4KXlEstBytes = 199700000000UL;

        internal static string StatusStr(M10Status st)
        {
            switch (st) {
                case M10Status.Ok: return "M10_OK";
                case M10Status.ErrNullPtr: return "M10_ERR_NULL_PTR";
                case M10Status.ErrInvalidArg: return "M10_ERR_INVALID_ARG";
                case M10Status.ErrBadShape: return "M10_ERR_BAD_SHAPE";
                case M10Status.ErrBadAlign: return "M10_ERR_BAD_ALIGN";
                case M10Status.ErrOverflow: return "M10_ERR_OVERFLOW";
                case M10Status.ErrBufferTooSmall: return "M10_ERR_BUFFER_TOO_SMALL";
                case M10Status.ErrNonFinite: return "M10_ERR_NONFINITE";
                case M10Status.ErrNegZero: return "M10_ERR_NEG_ZERO";
                case M10Status.ErrPoisonLeak: return "M10_ERR_POISON_LEAK";
                case M10Status.ErrOobIndex: return "M10_ERR_OOB_INDEX";
                case M10Status.ErrCrcMismatch: return "M10_ERR_CRC_MISMATCH";
                case M10Status.ErrTolerance: return "M10_ERR_TOLERANCE";
                case M10Status.ErrContractViolation: return "M10_ERR_CONTRACT_VIOLATION";
                case M10Status.ErrBadMagic: return "M10_ERR_BAD_MAGIC";
                case M10Status.ErrBadVersion: return "M10_ERR_BAD_VERSION";
                case M10Status.ErrCkptMismatch: return "M10_ERR_CKPT_MISMATCH";
                case M10Status.ErrAliasRejected: return "M10_ERR_ALIAS_REJECTED";
                case M10Status.ErrAliasFingerprint: return "M10_ERR_ALIAS_FINGERPRINT";
                case M10Status.ErrPrefixCollision: return "M10_ERR_PREFIX_COLLISION";
                case M10Status.ErrCapacityOverflow: return "M10_ERR_CAPACITY_OVERFLOW";
                case M10Status.ErrAliasing: return "M10_ERR_ALIASING";
                case M10Status.ErrTruncated: return "M10_ERR_TRUNCATED";
                case M10Status.ErrTrailingBytes: return "M10_ERR_TRAILING_BYTES";
                default: return "M10_ERR_UNKNOWN";
            }
        }

        static bool IsAllowedArchChar(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-';
        }

        static bool IsSafeAscii(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length >= maxLen) return false;
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                if (c < 0x20 || c >= 0x7F) return false;
            }
            return true;
        }

        internal static M10Status ValidateArchAlias(string arch, out M10ArchResult result)
        {
            result = null;
            if (arch == null) return M10Status.ErrNullPtr;
            if (arch.Length == 0 || arch.Length > ArchMaxLen) return M10Status.ErrAliasRejected;
            for (int i = 0; i < arch.Length; i++) {
                if (!IsAllowedArchChar(arch[i])) return M10Status.ErrAliasRejected;
            }
            if (string.Equals(arch, "glm5-next", StringComparison.Ordinal)) {
                result = new M10ArchResult {
                    Kind = M10ArchKind.Glm5NextCanonical,
                    CanonicalArch = "glm5-next",
                    ExpectedKeyPrefix = "glm5-next.",
                    InputLen = 9u,
                    WarnAliasNormalized = false,
                    RemapMetadataPrefix = false
                };
                return M10Status.Ok;
            }
            if (string.Equals(arch, "glm5next", StringComparison.Ordinal)) {
                result = new M10ArchResult {
                    Kind = M10ArchKind.Glm5NextAlias,
                    CanonicalArch = "glm5-next",
                    ExpectedKeyPrefix = "glm5next.",
                    InputLen = 8u,
                    WarnAliasNormalized = true,
                    RemapMetadataPrefix = true
                };
                return M10Status.Ok;
            }
            return M10Status.ErrAliasRejected;
        }

        internal static M10Status ValidateGlm5NextFingerprint(M10ArchKind archKind, M10ArchFingerprint fp)
        {
            if (fp == null) return M10Status.ErrNullPtr;
            if (archKind != M10ArchKind.Glm5NextCanonical && archKind != M10ArchKind.Glm5NextAlias)
                return M10Status.ErrAliasRejected;
            if (fp.HasGlm5NextPrefixKeys && fp.HasGlm5DashNextPrefixKeys)
                return M10Status.ErrPrefixCollision;
            if (archKind == M10ArchKind.Glm5NextAlias && !fp.HasGlm5NextPrefixKeys)
                return M10Status.ErrAliasFingerprint;
            if (archKind == M10ArchKind.Glm5NextCanonical && !fp.HasGlm5DashNextPrefixKeys)
                return M10Status.ErrAliasFingerprint;
            if (fp.BlockCount < 1UL || fp.BlockCount > Glm53MaxFingerprintBlks)
                return M10Status.ErrAliasFingerprint;
            if (fp.ExpertCount == 0u || fp.ExpertUsedCount == 0u || fp.ExpertUsedCount > fp.ExpertCount)
                return M10Status.ErrAliasFingerprint;
            if (!fp.HasKdaMetadata || !fp.HasNopeSparseMlaMetadata || !fp.HasMhcMetadata || !fp.HasBlk0Tensors)
                return M10Status.ErrAliasFingerprint;
            if (fp.RequireBackendEnabled && !fp.BackendEnabled)
                return M10Status.ErrContractViolation;
            return M10Status.Ok;
        }

        internal static M10ModelMeta GetGlm53FlashMeta()
        {
            return new M10ModelMeta {
                ModelName = "GLM-5.3-Flash",
                UpstreamRepo = "zai-org/GLM-5.3-Flash",
                CanonicalArch = "glm5-next",
                LegacyAlias = "glm5next",
                LicenseSpdx = "MIT",
                TotalParamsBillions = Glm53TotalParamsB,
                ActiveParamsBillions = Glm53ActiveParamsB,
                TrunkLayers = Glm53TrunkLayers,
                MtpLayers = Glm53MtpLayers,
                TotalBlocks = Glm53TotalBlocks,
                DenseStemLayers = Glm53DenseStemLayers,
                KdaLayers = Glm53KdaLayers,
                MlaLayers = Glm53MlaLayers,
                MhcStreams = Glm53MhcStreams,
                HiddenDim = Glm53HiddenDim,
                NumHeads = Glm53NumHeads,
                VocabSize = Glm53VocabSize,
                KvLoraRank = Glm53KvLoraRank,
                IndexerHeads = Glm53IndexerHeads,
                IndexerHeadDim = Glm53IndexerHeadDim,
                SparseTopkTokens = Glm53SparseTopkTokens,
                RoutedExperts = Glm53RoutedExperts,
                ActiveRoutedExperts = Glm53ActiveRouted,
                SharedExperts = Glm53SharedExperts,
                ExpertFfnDim = Glm53ExpertFfnDim,
                MaxCtxTokens = Glm53MaxCtxTokens,
                VitLayers = Glm53VitLayers,
                VitImagePx = Glm53VitImagePx,
                VitPatchPx = Glm53VitPatchPx,
                VitMerge = Glm53VitMerge,
                IsPermissiveMit = true,
                IsCommercialAllowed = true,
                RequiresCustomReview = false,
                FlagshipLicenseWarning = true,
                ArcaneSiliconVerified = false
            };
        }

        internal static M10Status ValidateModelMeta(M10ModelMeta meta)
        {
            if (meta == null) return M10Status.ErrNullPtr;
            if (meta.ModelName == null || meta.UpstreamRepo == null ||
                meta.CanonicalArch == null || meta.LegacyAlias == null || meta.LicenseSpdx == null)
                return M10Status.ErrNullPtr;
            if (!IsSafeAscii(meta.ModelName, 64) || !IsSafeAscii(meta.UpstreamRepo, 128))
                return M10Status.ErrInvalidArg;
            M10ArchResult ar;
            if (ValidateArchAlias(meta.CanonicalArch, out ar) != M10Status.Ok || ar.Kind != M10ArchKind.Glm5NextCanonical)
                return M10Status.ErrAliasRejected;
            if (ValidateArchAlias(meta.LegacyAlias, out ar) != M10Status.Ok || ar.Kind != M10ArchKind.Glm5NextAlias)
                return M10Status.ErrAliasRejected;
            if (!string.Equals(meta.LicenseSpdx, "MIT", StringComparison.Ordinal) || meta.LicenseSpdx.Length >= LicenseMaxLen)
                return M10Status.ErrContractViolation;
            if (!meta.IsPermissiveMit || !meta.IsCommercialAllowed || meta.RequiresCustomReview)
                return M10Status.ErrContractViolation;
            if (meta.TotalParamsBillions == 0u || meta.ActiveParamsBillions == 0u ||
                meta.ActiveParamsBillions > meta.TotalParamsBillions)
                return M10Status.ErrBadShape;
            if (meta.TrunkLayers == 0u || (ulong)meta.TrunkLayers + meta.MtpLayers != meta.TotalBlocks ||
                meta.TotalBlocks > Glm53MaxFingerprintBlks)
                return M10Status.ErrBadShape;
            if ((ulong)meta.KdaLayers + meta.MlaLayers != meta.TrunkLayers || meta.DenseStemLayers > meta.TrunkLayers)
                return M10Status.ErrBadShape;
            if (meta.RoutedExperts == 0u || meta.ActiveRoutedExperts == 0u || meta.ActiveRoutedExperts > meta.RoutedExperts)
                return M10Status.ErrBadShape;
            if (meta.HiddenDim == 0u || meta.NumHeads == 0u || meta.VocabSize == 0u ||
                meta.KvLoraRank == 0u || meta.MaxCtxTokens == 0u || meta.MhcStreams == 0u)
                return M10Status.ErrBadShape;
            return M10Status.Ok;
        }

        // ---- Module 2: KDA / GDN Oracle & 80-Byte LE CRC-32C Checkpoint ----

        static M10Status CheckF64Array(double[] arr, int count, bool rejectNegZero)
        {
            if (arr == null && count > 0) return M10Status.ErrNullPtr;
            if (arr != null && arr.Length < count) return M10Status.ErrBadShape;
            for (int i = 0; i < count; i++) {
                if (!NextGenMathHelpers.IsFiniteF64(arr[i])) return M10Status.ErrNonFinite;
                if (rejectNegZero && NextGenMathHelpers.IsNegZeroF64(arr[i])) return M10Status.ErrNegZero;
            }
            return M10Status.Ok;
        }

        internal static M10Status ValidateKda(M10KdaParams p)
        {
            if (p == null) return M10Status.ErrNullPtr;
            if (p.SeqLen == 0u || p.NumKHeads == 0u || p.NumVHeads == 0u ||
                p.HeadDimK == 0u || p.HeadDimV == 0u || p.ChunkSize == 0u)
                return M10Status.ErrBadShape;
            if (p.NumVHeads < p.NumKHeads || (p.NumVHeads % p.NumKHeads) != 0u)
                return M10Status.ErrBadShape;
            if (p.ChunkSize > 256u) return M10Status.ErrBadShape;
            if (!NextGenMathHelpers.IsPosFiniteF64(p.Eps)) return M10Status.ErrInvalidArg;
            if (p.DecayMode != DecayScalarGdn && p.DecayMode != DecayChannelKda) return M10Status.ErrInvalidArg;
            return M10Status.Ok;
        }

        static M10Status ActivateDecay(M10KdaParams p, double rawG, out double alpha)
        {
            alpha = 0.0;
            if (!NextGenMathHelpers.IsFiniteF64(rawG)) return M10Status.ErrNonFinite;
            if (p.StrictNoNegZero && NextGenMathHelpers.IsNegZeroF64(rawG)) return M10Status.ErrNegZero;
            if (p.UseRawGates) {
                if (rawG > 0.0) return M10Status.ErrInvalidArg;
                alpha = Math.Exp(NextGenMathHelpers.CanonZeroF64(rawG));
                if (!NextGenMathHelpers.IsPosFiniteF64(alpha) || alpha > 1.0) return M10Status.ErrNonFinite;
            } else {
                alpha = rawG;
                if (!NextGenMathHelpers.IsPosFiniteF64(alpha) || alpha > 1.0) return M10Status.ErrInvalidArg;
            }
            return M10Status.Ok;
        }

        static M10Status ActivateBeta(M10KdaParams p, double rawB, out double beta)
        {
            beta = 0.0;
            if (!NextGenMathHelpers.IsFiniteF64(rawB)) return M10Status.ErrNonFinite;
            if (p.StrictNoNegZero && NextGenMathHelpers.IsNegZeroF64(rawB)) return M10Status.ErrNegZero;
            if (p.UseRawGates) {
                beta = NextGenMathHelpers.SigmoidF64(NextGenMathHelpers.CanonZeroF64(rawB));
                if (!NextGenMathHelpers.IsFiniteF64(beta) || beta < 0.0 || beta > 1.0) return M10Status.ErrNonFinite;
            } else {
                beta = NextGenMathHelpers.CanonZeroF64(rawB);
                if (beta < 0.0 || beta > 1.0) return M10Status.ErrInvalidArg;
            }
            beta = NextGenMathHelpers.CanonZeroF64(beta);
            return M10Status.Ok;
        }

        static M10Status KdaL2Norm(double[] src, int srcOff, int dim, double eps, double extraScale, double[] dst, int dstOff)
        {
            double ss = 0.0;
            for (int i = 0; i < dim; i++) {
                double v = NextGenMathHelpers.CanonZeroF64(src[srcOff + i]);
                ss += v * v;
            }
            if (!NextGenMathHelpers.IsPosFiniteF64(ss + eps)) return M10Status.ErrNonFinite;
            double inv = extraScale / Math.Sqrt(ss + eps);
            if (!NextGenMathHelpers.IsFiniteF64(inv)) return M10Status.ErrNonFinite;
            for (int i = 0; i < dim; i++) {
                double ov = NextGenMathHelpers.CanonZeroF64(NextGenMathHelpers.CanonZeroF64(src[srcOff + i]) * inv);
                if (!NextGenMathHelpers.IsFiniteF64(ov)) return M10Status.ErrNonFinite;
                dst[dstOff + i] = ov;
            }
            return M10Status.Ok;
        }

        static int MapVToK(int hv, int hkCnt, int hvCnt, bool tiled)
        {
            return tiled ? (hv % hkCnt) : (hv / (hvCnt / hkCnt));
        }

        static M10Status ValidateKdaBuffers(
            M10KdaParams p,
            double[] q,
            double[] k,
            double[] v,
            double[] gIn,
            double[] betaIn,
            double[] ioState,
            double[] outF64,
            out int sElems,
            out int oElems)
        {
            sElems = 0;
            oElems = 0;
            if (q == null || k == null || v == null || gIn == null || betaIn == null || ioState == null || outF64 == null)
                return M10Status.ErrNullPtr;
            int qkElems = (int)(p.SeqLen * p.NumKHeads * p.HeadDimK);
            int bElems = (int)(p.SeqLen * p.NumVHeads);
            oElems = (int)(p.SeqLen * p.NumVHeads * p.HeadDimV);
            sElems = (int)(p.NumVHeads * p.HeadDimK * p.HeadDimV);
            int gElems = p.DecayMode == DecayChannelKda ? (int)(p.SeqLen * p.NumVHeads * p.HeadDimK) : bElems;

            if (ReferenceEquals(outF64, ioState) || ReferenceEquals(outF64, q) || ReferenceEquals(outF64, k) ||
                ReferenceEquals(outF64, v) || ReferenceEquals(outF64, gIn) || ReferenceEquals(outF64, betaIn))
                return M10Status.ErrAliasing;

            M10Status st;
            st = CheckF64Array(q, qkElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(k, qkElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(v, oElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(gIn, gElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(betaIn, bElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(ioState, sElems, p.StrictNoNegZero); if (st != M10Status.Ok) return st;
            if (outF64.Length < oElems) return M10Status.ErrBadShape;
            return M10Status.Ok;
        }

        internal static M10Status KdaStepFp64(M10KdaParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] ioState, double[] outF64)
        {
            M10Status st = ValidateKda(p);
            if (st != M10Status.Ok) return st;
            if (p.SeqLen != 1u) return M10Status.ErrBadShape;
            return KdaSequentialFp64(p, q, k, v, gIn, betaIn, ioState, outF64);
        }

        internal static M10Status KdaSequentialFp64(M10KdaParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] ioState, double[] outF64)
        {
            M10Status st = ValidateKda(p);
            if (st != M10Status.Ok) return st;
            int sElems, oElems;
            st = ValidateKdaBuffers(p, q, k, v, gIn, betaIn, ioState, outF64, out sElems, out oElems);
            if (st != M10Status.Ok) return st;

            int hkCnt = (int)p.NumKHeads;
            int hvCnt = (int)p.NumVHeads;
            int dk = (int)p.HeadDimK;
            int dv = (int)p.HeadDimV;
            double qScale = p.ApplyQScale ? 1.0 / Math.Sqrt(dk) : 1.0;

            var nextState = new double[sElems];
            var nextOut = new double[oElems];
            var qn = new double[dk];
            var kn = new double[dk];
            var alphaVec = new double[dk];
            var deltaVec = new double[dv];
            for (int i = 0; i < sElems; i++) nextState[i] = NextGenMathHelpers.CanonZeroF64(ioState[i]);

            for (int t = 0; t < p.SeqLen; t++) {
                for (int hv = 0; hv < hvCnt; hv++) {
                    int hk = MapVToK(hv, hkCnt, hvCnt, p.VHeadTiled);
                    st = KdaL2Norm(q, (t * hkCnt + hk) * dk, dk, p.Eps, qScale, qn, 0); if (st != M10Status.Ok) return st;
                    st = KdaL2Norm(k, (t * hkCnt + hk) * dk, dk, p.Eps, 1.0, kn, 0); if (st != M10Status.Ok) return st;

                    if (p.DecayMode == DecayScalarGdn) {
                        double a;
                        st = ActivateDecay(p, gIn[t * hvCnt + hv], out a); if (st != M10Status.Ok) return st;
                        for (int ik = 0; ik < dk; ik++) alphaVec[ik] = a;
                    } else {
                        int gOff = (t * hvCnt + hv) * dk;
                        for (int ik = 0; ik < dk; ik++) {
                            st = ActivateDecay(p, gIn[gOff + ik], out alphaVec[ik]); if (st != M10Status.Ok) return st;
                        }
                    }
                    double beta;
                    st = ActivateBeta(p, betaIn[t * hvCnt + hv], out beta); if (st != M10Status.Ok) return st;

                    int sH = hv * dk * dv;
                    int vOff = (t * hvCnt + hv) * dv;
                    int oOff = vOff;

                    for (int ik = 0; ik < dk; ik++) {
                        double aIk = alphaVec[ik];
                        int row = sH + ik * dv;
                        for (int iv = 0; iv < dv; iv++) {
                            double nv = NextGenMathHelpers.CanonZeroF64(aIk * nextState[row + iv]);
                            if (!NextGenMathHelpers.IsFiniteF64(nv)) return M10Status.ErrNonFinite;
                            nextState[row + iv] = nv;
                        }
                    }
                    for (int iv = 0; iv < dv; iv++) {
                        double kv = 0.0;
                        for (int ik = 0; ik < dk; ik++) kv += nextState[sH + ik * dv + iv] * kn[ik];
                        double dVal = NextGenMathHelpers.CanonZeroF64(NextGenMathHelpers.CanonZeroF64(v[vOff + iv]) - kv);
                        if (!NextGenMathHelpers.IsFiniteF64(dVal)) return M10Status.ErrNonFinite;
                        deltaVec[iv] = dVal;
                    }
                    for (int ik = 0; ik < dk; ik++) {
                        double bk = beta * kn[ik];
                        int row = sH + ik * dv;
                        for (int iv = 0; iv < dv; iv++) {
                            double nv = NextGenMathHelpers.CanonZeroF64(nextState[row + iv] + bk * deltaVec[iv]);
                            if (!NextGenMathHelpers.IsFiniteF64(nv)) return M10Status.ErrNonFinite;
                            nextState[row + iv] = nv;
                        }
                    }
                    for (int iv = 0; iv < dv; iv++) {
                        double acc = 0.0;
                        for (int ik = 0; ik < dk; ik++) acc += nextState[sH + ik * dv + iv] * qn[ik];
                        acc = NextGenMathHelpers.CanonZeroF64(acc);
                        if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                        nextOut[oOff + iv] = acc;
                    }
                }
            }

            Buffer.BlockCopy(nextState, 0, ioState, 0, sElems * 8);
            Buffer.BlockCopy(nextOut, 0, outF64, 0, oElems * 8);
            return M10Status.Ok;
        }

        internal static M10Status KdaChunkedFp64(M10KdaParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] ioState, double[] outF64)
        {
            M10Status st = ValidateKda(p);
            if (st != M10Status.Ok) return st;
            int sElems, oElems;
            st = ValidateKdaBuffers(p, q, k, v, gIn, betaIn, ioState, outF64, out sElems, out oElems);
            if (st != M10Status.Ok) return st;

            int hkCnt = (int)p.NumKHeads;
            int hvCnt = (int)p.NumVHeads;
            int dk = (int)p.HeadDimK;
            int dv = (int)p.HeadDimV;
            int cCap = (int)p.ChunkSize;
            double qScale = p.ApplyQScale ? 1.0 / Math.Sqrt(dk) : 1.0;

            var nextState = new double[sElems];
            var nextOut = new double[oElems];
            for (int i = 0; i < sElems; i++) nextState[i] = NextGenMathHelpers.CanonZeroF64(ioState[i]);

            var qC = new double[cCap * dk];
            var kC = new double[cCap * dk];
            var vC = new double[cCap * dv];
            var alphaC = new double[cCap * dk];
            var gCum = new double[cCap * dk];
            var betaC = new double[cCap];
            var aMat = new double[cCap * cCap];
            var tMat = new double[cCap * cCap];
            var uMat = new double[cCap * dv];
            var wMat = new double[cCap * dk];
            var uTilde = new double[cCap * dv];
            var dVec = new double[dk];
            var kG = new double[dk];

            for (int t0 = 0; t0 < p.SeqLen; t0 += cCap) {
                int len = Math.Min((int)p.SeqLen - t0, cCap);
                for (int hv = 0; hv < hvCnt; hv++) {
                    int hk = MapVToK(hv, hkCnt, hvCnt, p.VHeadTiled);
                    int sH = hv * dk * dv;

                    for (int r = 0; r < len; r++) {
                        int t = t0 + r;
                        st = KdaL2Norm(q, (t * hkCnt + hk) * dk, dk, p.Eps, qScale, qC, r * dk); if (st != M10Status.Ok) return st;
                        st = KdaL2Norm(k, (t * hkCnt + hk) * dk, dk, p.Eps, 1.0, kC, r * dk); if (st != M10Status.Ok) return st;
                        int vSrc = (t * hvCnt + hv) * dv;
                        for (int iv = 0; iv < dv; iv++) vC[r * dv + iv] = NextGenMathHelpers.CanonZeroF64(v[vSrc + iv]);

                        if (p.DecayMode == DecayScalarGdn) {
                            double a;
                            st = ActivateDecay(p, gIn[t * hvCnt + hv], out a); if (st != M10Status.Ok) return st;
                            for (int ik = 0; ik < dk; ik++) alphaC[r * dk + ik] = a;
                        } else {
                            int gSrc = (t * hvCnt + hv) * dk;
                            for (int ik = 0; ik < dk; ik++) {
                                st = ActivateDecay(p, gIn[gSrc + ik], out alphaC[r * dk + ik]); if (st != M10Status.Ok) return st;
                            }
                        }
                        for (int ik = 0; ik < dk; ik++) {
                            double prev = r == 0 ? 1.0 : gCum[(r - 1) * dk + ik];
                            double cur = prev * alphaC[r * dk + ik];
                            if (!NextGenMathHelpers.IsFiniteF64(cur) || cur < 0.0) return M10Status.ErrNonFinite;
                            gCum[r * dk + ik] = cur;
                        }
                        st = ActivateBeta(p, betaIn[t * hvCnt + hv], out betaC[r]); if (st != M10Status.Ok) return st;
                    }

                    for (int r = 0; r < len; r++) {
                        for (int s = 0; s < len; s++) {
                            aMat[r * len + s] = 0.0;
                            tMat[r * len + s] = r == s ? 1.0 : 0.0;
                        }
                    }
                    for (int r = 1; r < len; r++) {
                        for (int ik = 0; ik < dk; ik++) dVec[ik] = alphaC[r * dk + ik];
                        for (int s = r - 1; s >= 0; s--) {
                            double dot = 0.0;
                            for (int ik = 0; ik < dk; ik++) dot += (dVec[ik] * kC[s * dk + ik]) * kC[r * dk + ik];
                            aMat[r * len + s] = betaC[r] * dot;
                            if (!NextGenMathHelpers.IsFiniteF64(aMat[r * len + s])) return M10Status.ErrNonFinite;
                            if (s > 0) {
                                for (int ik = 0; ik < dk; ik++) dVec[ik] *= alphaC[s * dk + ik];
                            }
                        }
                    }
                    for (int r = 1; r < len; r++) {
                        for (int s = 0; s < r; s++) {
                            double acc = 0.0;
                            for (int m = s; m < r; m++) acc += aMat[r * len + m] * tMat[m * len + s];
                            tMat[r * len + s] = -acc;
                            if (!NextGenMathHelpers.IsFiniteF64(tMat[r * len + s])) return M10Status.ErrNonFinite;
                        }
                    }
                    for (int r = 0; r < len; r++) {
                        for (int iv = 0; iv < dv; iv++) {
                            double acc = 0.0;
                            for (int s = 0; s <= r; s++) acc += (tMat[r * len + s] * betaC[s]) * vC[s * dv + iv];
                            if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                            uMat[r * dv + iv] = acc;
                        }
                        for (int ik = 0; ik < dk; ik++) {
                            double acc = 0.0;
                            for (int s = 0; s <= r; s++) acc += (tMat[r * len + s] * betaC[s]) * (gCum[s * dk + ik] * kC[s * dk + ik]);
                            if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                            wMat[r * dk + ik] = acc;
                        }
                    }
                    for (int r = 0; r < len; r++) {
                        for (int iv = 0; iv < dv; iv++) {
                            double ws = 0.0;
                            for (int ik = 0; ik < dk; ik++) ws += wMat[r * dk + ik] * nextState[sH + ik * dv + iv];
                            double val = NextGenMathHelpers.CanonZeroF64(uMat[r * dv + iv] - ws);
                            if (!NextGenMathHelpers.IsFiniteF64(val)) return M10Status.ErrNonFinite;
                            uTilde[r * dv + iv] = val;
                        }
                    }
                    for (int r = 0; r < len; r++) {
                        int oOff = ((t0 + r) * hvCnt + hv) * dv;
                        for (int ik = 0; ik < dk; ik++) {
                            kG[ik] = gCum[r * dk + ik] * qC[r * dk + ik];
                            dVec[ik] = 1.0;
                        }
                        for (int iv = 0; iv < dv; iv++) {
                            double acc = 0.0;
                            for (int ik = 0; ik < dk; ik++) acc += nextState[sH + ik * dv + iv] * kG[ik];
                            nextOut[oOff + iv] = acc;
                        }
                        for (int s = r; s >= 0; s--) {
                            double cRs = 0.0;
                            for (int ik = 0; ik < dk; ik++) cRs += (dVec[ik] * kC[s * dk + ik]) * qC[r * dk + ik];
                            for (int iv = 0; iv < dv; iv++) {
                                nextOut[oOff + iv] += cRs * uTilde[s * dv + iv];
                            }
                            if (s > 0) {
                                for (int ik = 0; ik < dk; ik++) dVec[ik] *= alphaC[s * dk + ik];
                            }
                        }
                        for (int iv = 0; iv < dv; iv++) {
                            double vOut = NextGenMathHelpers.CanonZeroF64(nextOut[oOff + iv]);
                            if (!NextGenMathHelpers.IsFiniteF64(vOut)) return M10Status.ErrNonFinite;
                            nextOut[oOff + iv] = vOut;
                        }
                    }

                    // Final chunk state update: S = diag(gCum[len-1]) S + sum_s diag(D[len-1,s]) k_s uTilde_s^T
                    for (int ik = 0; ik < dk; ik++) {
                        double gEnd = gCum[(len - 1) * dk + ik];
                        int row = sH + ik * dv;
                        for (int iv = 0; iv < dv; iv++) {
                            double nv = gEnd * nextState[row + iv];
                            if (!NextGenMathHelpers.IsFiniteF64(nv)) return M10Status.ErrNonFinite;
                            nextState[row + iv] = nv;
                        }
                        dVec[ik] = 1.0;
                    }
                    for (int s = len - 1; s >= 0; s--) {
                        for (int ik = 0; ik < dk; ik++) {
                            double dkS = dVec[ik] * kC[s * dk + ik];
                            int row = sH + ik * dv;
                            for (int iv = 0; iv < dv; iv++) {
                                double nv = nextState[row + iv] + dkS * uTilde[s * dv + iv];
                                if (!NextGenMathHelpers.IsFiniteF64(nv)) return M10Status.ErrNonFinite;
                                nextState[row + iv] = nv;
                            }
                        }
                        if (s > 0) {
                            for (int ik = 0; ik < dk; ik++) dVec[ik] *= alphaC[s * dk + ik];
                        }
                    }
                    for (int ik = 0; ik < dk; ik++) {
                        int row = sH + ik * dv;
                        for (int iv = 0; iv < dv; iv++) nextState[row + iv] = NextGenMathHelpers.CanonZeroF64(nextState[row + iv]);
                    }
                }
            }

            Buffer.BlockCopy(nextState, 0, ioState, 0, sElems * 8);
            Buffer.BlockCopy(nextOut, 0, outF64, 0, oElems * 8);
            return M10Status.Ok;
        }

        static M10Status KdaCkptValidateMeta(M10KdaCkptMeta meta, out int elems, out ulong payloadBytes, out int totalBytes)
        {
            elems = 0;
            payloadBytes = 0UL;
            totalBytes = 0;
            if (meta == null) return M10Status.ErrNullPtr;
            if ((meta.Flags & ~KdaCkptFlagCanonZero) != 0u) return M10Status.ErrInvalidArg;
            if (meta.DecayMode != DecayScalarGdn && meta.DecayMode != DecayChannelKda) return M10Status.ErrInvalidArg;
            if (meta.NumKHeads == 0u || meta.NumVHeads == 0u || meta.HeadDimK == 0u || meta.HeadDimV == 0u)
                return M10Status.ErrBadShape;
            if (meta.NumVHeads < meta.NumKHeads || (meta.NumVHeads % meta.NumKHeads) != 0u)
                return M10Status.ErrBadShape;
            ulong e, pb, tb;
            if (!NextGenMathHelpers.MulU64(meta.NumVHeads, meta.HeadDimK, out e) ||
                !NextGenMathHelpers.MulU64(e, meta.HeadDimV, out e) ||
                !NextGenMathHelpers.MulU64(e, 8UL, out pb) ||
                !NextGenMathHelpers.AddU64(KdaCkptHeaderBytes, pb, out tb) ||
                e > int.MaxValue || tb > int.MaxValue)
                return M10Status.ErrOverflow;
            elems = (int)e;
            payloadBytes = pb;
            totalBytes = (int)tb;
            return M10Status.Ok;
        }

        internal static M10Status KdaCkptSave(M10KdaCkptMeta meta, double[] srcState, out byte[] dstBlob)
        {
            dstBlob = null;
            if (meta == null || srcState == null) return M10Status.ErrNullPtr;
            int needElems, totalBytes;
            ulong payloadBytes;
            M10Status st = KdaCkptValidateMeta(meta, out needElems, out payloadBytes, out totalBytes);
            if (st != M10Status.Ok) return st;
            if (srcState.Length != needElems) return M10Status.ErrBadShape;
            bool rejectNz = (meta.Flags & KdaCkptFlagCanonZero) != 0u;
            st = CheckF64Array(srcState, needElems, rejectNz);
            if (st != M10Status.Ok) return st;

            var blob = new byte[totalBytes];
            for (int i = 0; i < needElems; i++) {
                NextGenMathHelpers.WriteU64Le(blob, (int)KdaCkptHeaderBytes + i * 8, NextGenMathHelpers.F64ToU64(srcState[i]));
            }
            uint payloadCrc = NextGenMathHelpers.Crc32c(blob, (int)KdaCkptHeaderBytes, (int)payloadBytes);
            var hdr = new byte[KdaCkptHeaderBytes];
            NextGenMathHelpers.WriteU32Le(hdr, 0, KdaCkptMagicU32);
            NextGenMathHelpers.WriteU32Le(hdr, 4, KdaCkptVersion);
            NextGenMathHelpers.WriteU32Le(hdr, 8, KdaCkptHeaderBytes);
            NextGenMathHelpers.WriteU32Le(hdr, 12, meta.Flags);
            NextGenMathHelpers.WriteU32Le(hdr, 16, meta.DecayMode);
            NextGenMathHelpers.WriteU32Le(hdr, 20, meta.NumKHeads);
            NextGenMathHelpers.WriteU32Le(hdr, 24, meta.NumVHeads);
            NextGenMathHelpers.WriteU32Le(hdr, 28, meta.HeadDimK);
            NextGenMathHelpers.WriteU32Le(hdr, 32, meta.HeadDimV);
            NextGenMathHelpers.WriteU32Le(hdr, 36, meta.LayerId);
            NextGenMathHelpers.WriteU64Le(hdr, 40, meta.TokensProcessed);
            NextGenMathHelpers.WriteU64Le(hdr, 48, meta.Generation);
            NextGenMathHelpers.WriteU64Le(hdr, 56, payloadBytes);
            NextGenMathHelpers.WriteU32Le(hdr, 64, payloadCrc);
            // Note: M10 header CRC covers ALL 80 bytes with [76..80) zeroed
            uint hdrCrc = NextGenMathHelpers.Crc32c(hdr, 0, (int)KdaCkptHeaderBytes);
            NextGenMathHelpers.WriteU32Le(hdr, 76, hdrCrc);
            Buffer.BlockCopy(hdr, 0, blob, 0, (int)KdaCkptHeaderBytes);
            dstBlob = blob;
            return M10Status.Ok;
        }

        internal static M10Status KdaCkptRestore(
            M10KdaCkptMeta expectedMeta,
            bool verifyTokensAndGen,
            byte[] srcBlob,
            double[] dstState,
            out M10KdaCkptMeta parsedMeta)
        {
            parsedMeta = null;
            if (expectedMeta == null || srcBlob == null || dstState == null) return M10Status.ErrNullPtr;
            int expElems, expTotal;
            ulong expPayloadBytes;
            M10Status st = KdaCkptValidateMeta(expectedMeta, out expElems, out expPayloadBytes, out expTotal);
            if (st != M10Status.Ok) return st;
            if (dstState.Length != expElems) return M10Status.ErrBadShape;
            if (srcBlob.Length < (int)KdaCkptHeaderBytes) return M10Status.ErrTruncated;
            if (NextGenMathHelpers.ReadU32Le(srcBlob, 0) != KdaCkptMagicU32) return M10Status.ErrBadMagic;
            if (NextGenMathHelpers.ReadU32Le(srcBlob, 4) != KdaCkptVersion) return M10Status.ErrBadVersion;
            if (NextGenMathHelpers.ReadU32Le(srcBlob, 8) != KdaCkptHeaderBytes) return M10Status.ErrBadVersion;

            var hdrCopy = new byte[KdaCkptHeaderBytes];
            Buffer.BlockCopy(srcBlob, 0, hdrCopy, 0, (int)KdaCkptHeaderBytes);
            uint storedHcrc = NextGenMathHelpers.ReadU32Le(hdrCopy, 76);
            NextGenMathHelpers.WriteU32Le(hdrCopy, 76, 0u);
            if (NextGenMathHelpers.Crc32c(hdrCopy, 0, (int)KdaCkptHeaderBytes) != storedHcrc)
                return M10Status.ErrCrcMismatch;

            var parsed = new M10KdaCkptMeta {
                Flags = NextGenMathHelpers.ReadU32Le(srcBlob, 12),
                DecayMode = NextGenMathHelpers.ReadU32Le(srcBlob, 16),
                NumKHeads = NextGenMathHelpers.ReadU32Le(srcBlob, 20),
                NumVHeads = NextGenMathHelpers.ReadU32Le(srcBlob, 24),
                HeadDimK = NextGenMathHelpers.ReadU32Le(srcBlob, 28),
                HeadDimV = NextGenMathHelpers.ReadU32Le(srcBlob, 32),
                LayerId = NextGenMathHelpers.ReadU32Le(srcBlob, 36),
                TokensProcessed = NextGenMathHelpers.ReadU64Le(srcBlob, 40),
                Generation = NextGenMathHelpers.ReadU64Le(srcBlob, 48)
            };
            ulong payBytes = NextGenMathHelpers.ReadU64Le(srcBlob, 56);
            uint storedPcrc = NextGenMathHelpers.ReadU32Le(srcBlob, 64);
            uint res0 = NextGenMathHelpers.ReadU32Le(srcBlob, 68);
            uint res1 = NextGenMathHelpers.ReadU32Le(srcBlob, 72);

            if (res0 != 0u || res1 != 0u || (parsed.Flags & ~KdaCkptFlagCanonZero) != 0u)
                return M10Status.ErrInvalidArg;
            if (parsed.DecayMode != expectedMeta.DecayMode ||
                parsed.NumKHeads != expectedMeta.NumKHeads ||
                parsed.NumVHeads != expectedMeta.NumVHeads ||
                parsed.HeadDimK != expectedMeta.HeadDimK ||
                parsed.HeadDimV != expectedMeta.HeadDimV ||
                parsed.LayerId != expectedMeta.LayerId ||
                payBytes != expPayloadBytes)
                return M10Status.ErrCkptMismatch;
            if (verifyTokensAndGen &&
                (parsed.TokensProcessed != expectedMeta.TokensProcessed ||
                 parsed.Generation != expectedMeta.Generation))
                return M10Status.ErrCkptMismatch;
            if (srcBlob.Length < expTotal) return M10Status.ErrTruncated;
            if (srcBlob.Length > expTotal) return M10Status.ErrTrailingBytes;
            if (NextGenMathHelpers.Crc32c(srcBlob, (int)KdaCkptHeaderBytes, (int)expPayloadBytes) != storedPcrc)
                return M10Status.ErrCrcMismatch;

            bool rejectNz = ((parsed.Flags | expectedMeta.Flags) & KdaCkptFlagCanonZero) != 0u;
            for (int i = 0; i < expElems; i++) {
                double d = NextGenMathHelpers.U64ToF64(NextGenMathHelpers.ReadU64Le(srcBlob, (int)KdaCkptHeaderBytes + i * 8));
                if (!NextGenMathHelpers.IsFiniteF64(d)) return M10Status.ErrNonFinite;
                if (rejectNz && NextGenMathHelpers.IsNegZeroF64(d)) return M10Status.ErrNegZero;
            }
            for (int i = 0; i < expElems; i++) {
                dstState[i] = NextGenMathHelpers.U64ToF64(NextGenMathHelpers.ReadU64Le(srcBlob, (int)KdaCkptHeaderBytes + i * 8));
            }
            parsedMeta = parsed;
            return M10Status.Ok;
        }

        // ---- Module 3: Sparse MLA + IndexPool Top-K + Poisoned Tail Pages ----

        internal static M10Status ValidateMla(M10MlaParams p)
        {
            if (p == null) return M10Status.ErrNullPtr;
            if (p.NumHeads == 0u || p.KvLoraRank == 0u || p.QkNopeDim == 0u || p.VHeadDim == 0u || p.SeqLen == 0u)
                return M10Status.ErrBadShape;
            if (!NextGenMathHelpers.IsFiniteF64(p.Scale) || p.Scale < 0.0) return M10Status.ErrInvalidArg;
            return M10Status.Ok;
        }

        static double ResolveMlaScale(M10MlaParams p)
        {
            return p.Scale > 0.0 ? p.Scale : 1.0 / Math.Sqrt((double)p.QkNopeDim + p.QkRopeDim);
        }

        static M10Status SoftmaxProbsF64(double[] scores, int len, double[] probs)
        {
            double maxV = scores[0];
            for (int i = 1; i < len; i++) {
                if (scores[i] > maxV) maxV = scores[i];
            }
            double sum = 0.0;
            for (int i = 0; i < len; i++) {
                double e = Math.Exp(scores[i] - maxV);
                if (!NextGenMathHelpers.IsFiniteF64(e)) return M10Status.ErrNonFinite;
                probs[i] = e;
                sum += e;
            }
            if (!NextGenMathHelpers.IsPosFiniteF64(sum)) return M10Status.ErrNonFinite;
            for (int i = 0; i < len; i++) probs[i] /= sum;
            return M10Status.Ok;
        }

        internal static M10Status MlaProjectLatentF64(
            uint seqLen,
            uint hiddenDim,
            uint kvLoraRank,
            uint qkRopeDim,
            bool strictNoNegZero,
            double[] x,
            double[] wDkv,
            double[] wDpeOpt,
            double[] outCKv,
            double[] outKPeOpt)
        {
            if (seqLen == 0u || hiddenDim == 0u || kvLoraRank == 0u) return M10Status.ErrBadShape;
            if (x == null || wDkv == null || outCKv == null) return M10Status.ErrNullPtr;
            if (qkRopeDim > 0u && (wDpeOpt == null || outKPeOpt == null)) return M10Status.ErrNullPtr;
            int tLen = (int)seqLen;
            int hDim = (int)hiddenDim;
            int rDim = (int)kvLoraRank;
            int pDim = (int)qkRopeDim;
            M10Status st;
            st = CheckF64Array(x, tLen * hDim, strictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(wDkv, rDim * hDim, strictNoNegZero); if (st != M10Status.Ok) return st;
            if (pDim > 0) {
                st = CheckF64Array(wDpeOpt, pDim * hDim, strictNoNegZero); if (st != M10Status.Ok) return st;
            }
            var tmpC = new double[tLen * rDim];
            var tmpP = pDim > 0 ? new double[tLen * pDim] : null;
            for (int t = 0; t < tLen; t++) {
                for (int r = 0; r < rDim; r++) {
                    double acc = 0.0;
                    for (int d = 0; d < hDim; d++) acc += NextGenMathHelpers.CanonZeroF64(x[t * hDim + d]) * NextGenMathHelpers.CanonZeroF64(wDkv[r * hDim + d]);
                    if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                    tmpC[t * rDim + r] = NextGenMathHelpers.CanonZeroF64(acc);
                }
                for (int r = 0; r < pDim; r++) {
                    double acc = 0.0;
                    for (int d = 0; d < hDim; d++) acc += NextGenMathHelpers.CanonZeroF64(x[t * hDim + d]) * NextGenMathHelpers.CanonZeroF64(wDpeOpt[r * hDim + d]);
                    if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                    tmpP[t * pDim + r] = NextGenMathHelpers.CanonZeroF64(acc);
                }
            }
            Buffer.BlockCopy(tmpC, 0, outCKv, 0, tmpC.Length * 8);
            if (pDim > 0) Buffer.BlockCopy(tmpP, 0, outKPeOpt, 0, tmpP.Length * 8);
            return M10Status.Ok;
        }

        internal static M10Status MlaLightningScoreF64(
            uint numIdxHeads,
            uint idxHeadDim,
            uint numTokens,
            bool useReluAgg,
            bool strictNoNegZero,
            double[] qIdx,
            double[] kIdx,
            double[] wIdxOpt,
            double[] outTokenScores)
        {
            if (numIdxHeads == 0u || idxHeadDim == 0u || numTokens == 0u) return M10Status.ErrBadShape;
            if (qIdx == null || kIdx == null || outTokenScores == null) return M10Status.ErrNullPtr;
            int nH = (int)numIdxHeads;
            int dH = (int)idxHeadDim;
            int nT = (int)numTokens;
            M10Status st;
            st = CheckF64Array(qIdx, nH * dH, strictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(kIdx, nT * dH, strictNoNegZero); if (st != M10Status.Ok) return st;
            if (wIdxOpt != null) {
                st = CheckF64Array(wIdxOpt, nH, strictNoNegZero); if (st != M10Status.Ok) return st;
            }
            var tmp = new double[nT];
            for (int t = 0; t < nT; t++) {
                double total = 0.0;
                for (int h = 0; h < nH; h++) {
                    double wt = wIdxOpt != null ? NextGenMathHelpers.CanonZeroF64(wIdxOpt[h]) : 1.0;
                    double dot = 0.0;
                    for (int d = 0; d < dH; d++) dot += NextGenMathHelpers.CanonZeroF64(qIdx[h * dH + d]) * NextGenMathHelpers.CanonZeroF64(kIdx[t * dH + d]);
                    if (!NextGenMathHelpers.IsFiniteF64(dot)) return M10Status.ErrNonFinite;
                    if (useReluAgg && dot < 0.0) dot = 0.0;
                    total += wt * dot;
                    if (!NextGenMathHelpers.IsFiniteF64(total)) return M10Status.ErrNonFinite;
                }
                tmp[t] = NextGenMathHelpers.CanonZeroF64(total);
            }
            Buffer.BlockCopy(tmp, 0, outTokenScores, 0, tmp.Length * 8);
            return M10Status.Ok;
        }

        internal static M10Status MlaIndexPoolScoreBlocksF64(
            double[] tokenScores,
            uint numTokens,
            uint blockSize,
            byte poolMode,
            bool strictNoNegZero,
            out double[] outBlockScores)
        {
            outBlockScores = null;
            if (tokenScores == null) return M10Status.ErrNullPtr;
            if (numTokens == 0u || blockSize == 0u) return M10Status.ErrBadShape;
            if (poolMode != PoolMax && poolMode != PoolMean) return M10Status.ErrInvalidArg;
            M10Status st = CheckF64Array(tokenScores, (int)numTokens, strictNoNegZero);
            if (st != M10Status.Ok) return st;
            int nBlk = (int)(((ulong)numTokens + blockSize - 1UL) / blockSize);
            var res = new double[nBlk];
            for (int b = 0; b < nBlk; b++) {
                int start = b * (int)blockSize;
                int cnt = Math.Min((int)numTokens - start, (int)blockSize);
                double acc;
                if (poolMode == PoolMax) {
                    acc = NextGenMathHelpers.CanonZeroF64(tokenScores[start]);
                    for (int j = 1; j < cnt; j++) {
                        double v = NextGenMathHelpers.CanonZeroF64(tokenScores[start + j]);
                        if (v > acc) acc = v;
                    }
                } else {
                    double sum = 0.0;
                    for (int j = 0; j < cnt; j++) sum += NextGenMathHelpers.CanonZeroF64(tokenScores[start + j]);
                    acc = NextGenMathHelpers.CanonZeroF64(sum / cnt);
                }
                if (!NextGenMathHelpers.IsFiniteF64(acc)) return M10Status.ErrNonFinite;
                res[b] = acc;
            }
            outBlockScores = res;
            return M10Status.Ok;
        }

        internal static M10Status MlaIndexPoolSelectTopK(
            double[] blockScores,
            uint blockSize,
            uint topKTokens,
            bool strictNoNegZero,
            out uint[] selectedBlockIndices)
        {
            selectedBlockIndices = null;
            if (blockScores == null) return M10Status.ErrNullPtr;
            if (blockScores.Length == 0 || blockSize == 0u) return M10Status.ErrBadShape;
            if (topKTokens < blockSize || (topKTokens % blockSize) != 0u) return M10Status.ErrBadAlign;
            M10Status st = CheckF64Array(blockScores, blockScores.Length, strictNoNegZero);
            if (st != M10Status.Ok) return st;

            int nBlk = blockScores.Length;
            int kBlocks = (int)(topKTokens / blockSize);
            int sel = Math.Min(kBlocks, nBlk);
            var order = new uint[nBlk];
            for (int i = 0; i < nBlk; i++) order[i] = (uint)i;
            Array.Sort(order, (a, b) => {
                double sa = blockScores[a];
                double sb = blockScores[b];
                if (sa > sb) return -1;
                if (sa < sb) return 1;
                return a.CompareTo(b);
            });
            selectedBlockIndices = new uint[sel];
            Array.Copy(order, selectedBlockIndices, sel);
            return M10Status.Ok;
        }

        internal static M10Status MlaValidatePageTable(int[] pageTable, uint numLogicalPages, uint numPhysPages, uint validLen, uint pageSize)
        {
            if (pageTable == null) return M10Status.ErrNullPtr;
            if (numLogicalPages == 0u || numPhysPages == 0u || pageSize == 0u || pageTable.Length < numLogicalPages)
                return M10Status.ErrBadShape;
            ulong cap = (ulong)numLogicalPages * pageSize;
            if (cap < validLen) return M10Status.ErrBadShape;
            for (uint lp = 0u; lp < numLogicalPages; lp++) {
                int phys = pageTable[lp];
                if (phys < 0 || (uint)phys >= numPhysPages) return M10Status.ErrOobIndex;
            }
            return M10Status.Ok;
        }

        internal static M10Status MlaPoisonTailPagesF32(
            float[] physCKv,
            float[] physKPeOpt,
            M10MlaPagedParams pp,
            int[] pageTable,
            uint sentinelU32 = PoisonU32)
        {
            if (pp == null || physCKv == null || pageTable == null) return M10Status.ErrNullPtr;
            if (pp.Base.QkRopeDim > 0u && physKPeOpt == null) return M10Status.ErrNullPtr;
            M10Status st = MlaValidatePageTable(pageTable, pp.NumLogicalPages, pp.NumPhysPages, pp.Base.SeqLen, pp.PageSize);
            if (st != M10Status.Ok) return st;

            float poisonF = NextGenMathHelpers.U32ToF32(sentinelU32);
            ulong lcap = (ulong)pp.NumLogicalPages * pp.PageSize;
            uint tailLp = pp.Base.SeqLen / pp.PageSize;
            for (uint lp = 0u; lp < tailLp; lp++) {
                if (pp.Base.SeqLen < lcap && pageTable[lp] == pageTable[tailLp])
                    return M10Status.ErrAliasing;
            }
            for (ulong pos = pp.Base.SeqLen; pos < lcap; pos++) {
                uint lp = (uint)(pos / pp.PageSize);
                uint off = (uint)(pos % pp.PageSize);
                uint phys = (uint)pageTable[lp];
                int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
                for (int r = 0; r < pp.Base.KvLoraRank; r++) physCKv[cBase + r] = poisonF;
                if (pp.Base.QkRopeDim > 0u) {
                    int pBase = (int)((phys * pp.PageSize + off) * pp.Base.QkRopeDim);
                    for (int d = 0; d < pp.Base.QkRopeDim; d++) physKPeOpt[pBase + d] = poisonF;
                }
            }
            return M10Status.Ok;
        }

        static M10Status CheckSlotF32(float[] physCKv, float[] physKPeOpt, M10MlaPagedParams pp, int[] pageTable, ulong pos, bool isTail)
        {
            uint lp = (uint)(pos / pp.PageSize);
            uint off = (uint)(pos % pp.PageSize);
            uint phys = (uint)pageTable[lp];
            int cBase = (int)((phys * pp.PageSize + off) * pp.Base.KvLoraRank);
            for (int r = 0; r < pp.Base.KvLoraRank; r++) {
                float v = physCKv[cBase + r];
                if (!NextGenMathHelpers.IsFiniteF32(v) || NextGenMathHelpers.F32ToU32(v) == PoisonU32)
                    return isTail ? M10Status.ErrPoisonLeak : M10Status.ErrNonFinite;
            }
            if (pp.Base.QkRopeDim > 0u) {
                int pBase = (int)((phys * pp.PageSize + off) * pp.Base.QkRopeDim);
                for (int d = 0; d < pp.Base.QkRopeDim; d++) {
                    float v = physKPeOpt[pBase + d];
                    if (!NextGenMathHelpers.IsFiniteF32(v) || NextGenMathHelpers.F32ToU32(v) == PoisonU32)
                        return isTail ? M10Status.ErrPoisonLeak : M10Status.ErrNonFinite;
                }
            }
            return M10Status.Ok;
        }

        internal static M10Status MlaPagedRunF64(
            M10MlaPagedParams pp,
            bool useAbsorbed,
            double[] qNope,
            double[] qRopeOpt,
            float[] physCKv,
            float[] physKPeOpt,
            int[] pageTable,
            uint[] selectedBlocksOpt,
            double[] wUk,
            double[] wUv,
            double[] outF64)
        {
            if (pp == null || qNope == null || physCKv == null || pageTable == null || wUk == null || wUv == null || outF64 == null)
                return M10Status.ErrNullPtr;
            M10Status st = ValidateMla(pp.Base); if (st != M10Status.Ok) return st;
            if (pp.PageSize == 0u || pp.NumLogicalPages == 0u || pp.NumPhysPages == 0u || pp.PoolBlockSize == 0u)
                return M10Status.ErrBadShape;
            st = MlaValidatePageTable(pageTable, pp.NumLogicalPages, pp.NumPhysPages, pp.Base.SeqLen, pp.PageSize);
            if (st != M10Status.Ok) return st;
            if (pp.Base.QkRopeDim > 0u && (qRopeOpt == null || physKPeOpt == null)) return M10Status.ErrNullPtr;

            int H = (int)pp.Base.NumHeads;
            int R = (int)pp.Base.KvLoraRank;
            int Dn = (int)pp.Base.QkNopeDim;
            int Dr = (int)pp.Base.QkRopeDim;
            int Dv = (int)pp.Base.VHeadDim;
            st = CheckF64Array(qNope, H * Dn, pp.Base.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(wUk, H * Dn * R, pp.Base.StrictNoNegZero); if (st != M10Status.Ok) return st;
            st = CheckF64Array(wUv, H * Dv * R, pp.Base.StrictNoNegZero); if (st != M10Status.Ok) return st;
            if (Dr > 0) {
                st = CheckF64Array(qRopeOpt, H * Dr, pp.Base.StrictNoNegZero); if (st != M10Status.Ok) return st;
            }

            ulong lcap = (ulong)pp.NumLogicalPages * pp.PageSize;
            uint nblk = (uint)(((ulong)pp.Base.SeqLen + pp.PoolBlockSize - 1UL) / pp.PoolBlockSize);
            var tokList = new List<uint>();

            if (pp.UseSparseBlocks) {
                if (selectedBlocksOpt == null) return M10Status.ErrNullPtr;
                if (selectedBlocksOpt.Length == 0) return M10Status.ErrBadShape;
                if (pp.MaxSparseBlocks > 0u && selectedBlocksOpt.Length > pp.MaxSparseBlocks) return M10Status.ErrCapacityOverflow;
                var seen = new bool[nblk];
                for (int bi = 0; bi < selectedBlocksOpt.Length; bi++) {
                    uint blk = selectedBlocksOpt[bi];
                    if (blk >= nblk) return M10Status.ErrOobIndex;
                    if (seen[blk]) return M10Status.ErrInvalidArg;
                    seen[blk] = true;
                    ulong bstart = (ulong)blk * pp.PoolBlockSize;
                    ulong bend = bstart + pp.PoolBlockSize;
                    for (ulong pos = bstart; pos < bend; pos++) {
                        if (pos >= pp.Base.SeqLen) {
                            if (!pp.EnforceTailMask && pos < lcap) {
                                st = CheckSlotF32(physCKv, physKPeOpt, pp, pageTable, pos, true);
                                if (st != M10Status.Ok) return st;
                            }
                            continue;
                        }
                        st = CheckSlotF32(physCKv, physKPeOpt, pp, pageTable, pos, false);
                        if (st != M10Status.Ok) return st;
                        tokList.Add((uint)pos);
                    }
                }
            } else {
                for (ulong pos = 0UL; pos < pp.Base.SeqLen; pos++) {
                    st = CheckSlotF32(physCKv, physKPeOpt, pp, pageTable, pos, false);
                    if (st != M10Status.Ok) return st;
                    tokList.Add((uint)pos);
                }
                if (!pp.EnforceTailMask) {
                    for (ulong pos = pp.Base.SeqLen; pos < lcap; pos++) {
                        st = CheckSlotF32(physCKv, physKPeOpt, pp, pageTable, pos, true);
                        if (st != M10Status.Ok) return st;
                    }
                }
            }
            if (tokList.Count == 0) return M10Status.ErrBadShape;

            double scale = ResolveMlaScale(pp.Base);
            var nextOut = new double[H * Dv];
            var scores = new double[tokList.Count];
            var probs = new double[tokList.Count];
            var vecA = new double[Math.Max(Dn, R)];
            var vecB = new double[Math.Max(Dv, R)];

            for (int h = 0; h < H; h++) {
                int qhN = h * Dn;
                int wukH = h * Dn * R;
                int wuvH = h * Dv * R;
                int oh = h * Dv;

                if (useAbsorbed) {
                    for (int r = 0; r < R; r++) {
                        double acc = 0.0;
                        for (int d = 0; d < Dn; d++) {
                            acc += NextGenMathHelpers.CanonZeroF64(wUk[wukH + d * R + r]) * NextGenMathHelpers.CanonZeroF64(qNope[qhN + d]);
                        }
                        vecA[r] = acc;
                    }
                }
                for (int ti = 0; ti < tokList.Count; ti++) {
                    uint pos = tokList[ti];
                    uint lp = pos / pp.PageSize;
                    uint off = pos % pp.PageSize;
                    uint phys = (uint)pageTable[lp];
                    int cBase = (int)((phys * pp.PageSize + off) * R);
                    double dot = 0.0;
                    if (useAbsorbed) {
                        for (int r = 0; r < R; r++) dot += vecA[r] * NextGenMathHelpers.CanonZeroF64(physCKv[cBase + r]);
                    } else {
                        for (int d = 0; d < Dn; d++) {
                            double kd = 0.0;
                            for (int r = 0; r < R; r++) kd += NextGenMathHelpers.CanonZeroF64(wUk[wukH + d * R + r]) * NextGenMathHelpers.CanonZeroF64(physCKv[cBase + r]);
                            vecA[d] = kd;
                        }
                        for (int d = 0; d < Dn; d++) dot += NextGenMathHelpers.CanonZeroF64(qNope[qhN + d]) * vecA[d];
                    }
                    if (Dr > 0) {
                        int pBase = (int)((phys * pp.PageSize + off) * Dr);
                        for (int d = 0; d < Dr; d++) dot += NextGenMathHelpers.CanonZeroF64(qRopeOpt[h * Dr + d]) * NextGenMathHelpers.CanonZeroF64(physKPeOpt[pBase + d]);
                    }
                    scores[ti] = scale * dot;
                    if (!NextGenMathHelpers.IsFiniteF64(scores[ti])) return M10Status.ErrNonFinite;
                }
                st = SoftmaxProbsF64(scores, tokList.Count, probs);
                if (st != M10Status.Ok) return st;

                if (useAbsorbed) {
                    Array.Clear(vecB, 0, R);
                    for (int ti = 0; ti < tokList.Count; ti++) {
                        uint pos = tokList[ti];
                        uint lp = pos / pp.PageSize;
                        uint off = pos % pp.PageSize;
                        uint phys = (uint)pageTable[lp];
                        int cBase = (int)((phys * pp.PageSize + off) * R);
                        double pt = probs[ti];
                        for (int r = 0; r < R; r++) vecB[r] += pt * NextGenMathHelpers.CanonZeroF64(physCKv[cBase + r]);
                    }
                    for (int d = 0; d < Dv; d++) {
                        double acc = 0.0;
                        for (int r = 0; r < R; r++) acc += NextGenMathHelpers.CanonZeroF64(wUv[wuvH + d * R + r]) * vecB[r];
                        nextOut[oh + d] = NextGenMathHelpers.CanonZeroF64(acc);
                        if (!NextGenMathHelpers.IsFiniteF64(nextOut[oh + d])) return M10Status.ErrNonFinite;
                    }
                } else {
                    for (int ti = 0; ti < tokList.Count; ti++) {
                        uint pos = tokList[ti];
                        uint lp = pos / pp.PageSize;
                        uint off = pos % pp.PageSize;
                        uint phys = (uint)pageTable[lp];
                        int cBase = (int)((phys * pp.PageSize + off) * R);
                        double pt = probs[ti];
                        for (int d = 0; d < Dv; d++) {
                            double vd = 0.0;
                            for (int r = 0; r < R; r++) vd += NextGenMathHelpers.CanonZeroF64(wUv[wuvH + d * R + r]) * NextGenMathHelpers.CanonZeroF64(physCKv[cBase + r]);
                            nextOut[oh + d] += pt * vd;
                        }
                    }
                    for (int d = 0; d < Dv; d++) {
                        nextOut[oh + d] = NextGenMathHelpers.CanonZeroF64(nextOut[oh + d]);
                        if (!NextGenMathHelpers.IsFiniteF64(nextOut[oh + d])) return M10Status.ErrNonFinite;
                    }
                }
            }
            Buffer.BlockCopy(nextOut, 0, outF64, 0, nextOut.Length * 8);
            return M10Status.Ok;
        }

        // ---- Module 4: Overflow-Safe Multi-Card VRAM / KV / State Estimator ----

        internal static M10Status B70FleetPreset(uint numCards, bool neo2644OrNewer, out M10FleetSpec outFleet)
        {
            outFleet = null;
            if (numCards != 2u && numCards != 4u && numCards != 6u) return M10Status.ErrBadShape;
            outFleet = new M10FleetSpec {
                NumCards = numCards,
                RawVramPerCard = neo2644OrNewer ? B70Neo2644RawBytes : B70Pre2644RawBytes,
                ReservePerCard = B70DefaultReserveBytes,
                HostRamFloorBytes = B70HostFloorBytes,
                Neo2644OrNewer = neo2644OrNewer
            };
            return M10Status.Ok;
        }

        internal static M10Status Glm53QuantEstBytes(M10QuantId qid, out ulong outBytes)
        {
            outBytes = 0UL;
            switch (qid) {
                case M10QuantId.UdQ2KXl: outBytes = QuantUdQ2KXlEstBytes; return M10Status.Ok;
                case M10QuantId.UdIq3Xxs: outBytes = QuantUdIq3XxsEstBytes; return M10Status.Ok;
                case M10QuantId.UdQ3KXl: outBytes = QuantUdQ3KXlEstBytes; return M10Status.Ok;
                case M10QuantId.UdIq4Xs: outBytes = QuantUdIq4XsEstBytes; return M10Status.Ok;
                case M10QuantId.UdQ4KXl: outBytes = QuantUdQ4KXlEstBytes; return M10Status.Ok;
                default: return M10Status.ErrInvalidArg;
            }
        }

        internal static M10Status EstimateFootprint(M10FleetSpec fleet, M10FootprintReq req, out M10FootprintEst outEst)
        {
            outEst = null;
            if (fleet == null || req == null) return M10Status.ErrNullPtr;
            if (fleet.NumCards == 0u || fleet.NumCards > 64u ||
                fleet.RawVramPerCard == 0UL || fleet.ReservePerCard >= fleet.RawVramPerCard)
                return M10Status.ErrInvalidArg;
            if (req.CtxTokens == 0UL || req.ConcurrentSlots == 0UL) return M10Status.ErrBadShape;

            if (req.NumKdaLayers > 0u) {
                if (req.NumVHeads == 0u || req.HeadDimK == 0u || req.HeadDimV == 0u) return M10Status.ErrBadShape;
                if (req.StateElemBytes != 2u && req.StateElemBytes != 4u && req.StateElemBytes != 8u)
                    return M10Status.ErrContractViolation;
            }
            if (req.NumMlaLayers > 0u) {
                if (req.KvLoraRank == 0u) return M10Status.ErrBadShape;
                if (req.KvElemBytes != 1u && req.KvElemBytes != 2u && req.KvElemBytes != 4u && req.KvElemBytes != 8u)
                    return M10Status.ErrInvalidArg;
                if ((req.IndexerHeadDim == 0u) != (req.IndexerElemBytes == 0u)) return M10Status.ErrInvalidArg;
                if (req.IndexerElemBytes != 0u && req.IndexerElemBytes != 1u && req.IndexerElemBytes != 2u && req.IndexerElemBytes != 4u)
                    return M10Status.ErrInvalidArg;
            }

            ulong kvBytes = 0UL;
            ulong idxBytes = 0UL;
            if (req.NumMlaLayers > 0u) {
                ulong kvDim, kvPerTok;
                if (!NextGenMathHelpers.AddU64(req.KvLoraRank, req.QkRopeDim, out kvDim) ||
                    !NextGenMathHelpers.MulU64(kvDim, req.NumMlaLayers, out kvPerTok) ||
                    !NextGenMathHelpers.MulU64(kvPerTok, req.KvElemBytes, out kvPerTok) ||
                    !NextGenMathHelpers.MulU64(kvPerTok, req.CtxTokens, out kvBytes) ||
                    !NextGenMathHelpers.MulU64(kvBytes, req.ConcurrentSlots, out kvBytes))
                    return M10Status.ErrOverflow;
                if (req.IndexerHeadDim > 0u) {
                    ulong idxPerTok;
                    if (!NextGenMathHelpers.MulU64(req.NumMlaLayers, req.IndexerHeadDim, out idxPerTok) ||
                        !NextGenMathHelpers.MulU64(idxPerTok, req.IndexerElemBytes, out idxPerTok) ||
                        !NextGenMathHelpers.MulU64(idxPerTok, req.CtxTokens, out idxBytes) ||
                        !NextGenMathHelpers.MulU64(idxBytes, req.ConcurrentSlots, out idxBytes))
                        return M10Status.ErrOverflow;
                }
            }

            ulong stateBytes = 0UL;
            if (req.NumKdaLayers > 0u) {
                ulong perSlot;
                if (!NextGenMathHelpers.MulU64(req.NumKdaLayers, req.NumVHeads, out perSlot) ||
                    !NextGenMathHelpers.MulU64(perSlot, req.HeadDimK, out perSlot) ||
                    !NextGenMathHelpers.MulU64(perSlot, req.HeadDimV, out perSlot) ||
                    !NextGenMathHelpers.MulU64(perSlot, req.StateElemBytes, out perSlot) ||
                    !NextGenMathHelpers.MulU64(perSlot, req.ConcurrentSlots, out stateBytes))
                    return M10Status.ErrOverflow;
            }

            ulong total;
            if (!NextGenMathHelpers.AddU64(req.WeightBytes, kvBytes, out total) ||
                !NextGenMathHelpers.AddU64(total, idxBytes, out total) ||
                !NextGenMathHelpers.AddU64(total, stateBytes, out total) ||
                !NextGenMathHelpers.AddU64(total, req.ExtraOverheadBytes, out total))
                return M10Status.ErrOverflow;

            ulong rawFleet, resFleet;
            if (!NextGenMathHelpers.MulU64(fleet.NumCards, fleet.RawVramPerCard, out rawFleet) ||
                !NextGenMathHelpers.MulU64(fleet.NumCards, fleet.ReservePerCard, out resFleet))
                return M10Status.ErrOverflow;
            ulong safeFleet = rawFleet - resFleet;

            ulong remDiv = total % fleet.NumCards;
            ulong perCardAvg = (total / fleet.NumCards) + (remDiv != 0UL ? 1UL : 0UL);
            bool fits = total <= safeFleet;
            ulong headroom = fits ? safeFleet - total : 0UL;
            ulong overflow = fits ? 0UL : total - safeFleet;
            ulong minHostRam = fleet.HostRamFloorBytes;
            if (!fits && !NextGenMathHelpers.AddU64(overflow, fleet.HostRamFloorBytes, out minHostRam))
                return M10Status.ErrOverflow;

            outEst = new M10FootprintEst {
                WeightBytes = req.WeightBytes,
                KvLatentBytes = kvBytes,
                IndexerKvBytes = idxBytes,
                KdaStateBytes = stateBytes,
                ExtraOverheadBytes = req.ExtraOverheadBytes,
                TotalRequiredBytes = total,
                RawFleetVramBytes = rawFleet,
                ReserveFleetBytes = resFleet,
                SafeFleetVramBytes = safeFleet,
                PerCardAvgBytes = perCardAvg,
                HeadroomBytes = headroom,
                OverflowRamBytes = overflow,
                MinHostRamBytes = minHostRam,
                Fits100PctVram = fits,
                IsSyntheticDims = req.IsSyntheticDims,
                ArcaneSiliconBenchOk = false
            };
            return M10Status.Ok;
        }
    }

    // Unified service facade for M8/M9/M10 next-gen architecture oracles.
    internal sealed class M8M9M10NextGenArchService
    {
        internal M8Status ResolveDory2LoopTrap(
            uint rawGgufNumLoops,
            uint overrideLoops,
            uint maxLoops,
            bool useRecommendedDefault,
            out M8TrapResolution resolution)
        {
            uint eff;
            bool trap;
            M8Status st = M8Dory2GdpService.ResolveNumLoopsTrap(rawGgufNumLoops, overrideLoops, maxLoops, useRecommendedDefault, out eff, out trap);
            resolution = st == M8Status.Ok ? new M8TrapResolution { EffectiveLoops = eff, TrapDetected = trap } : null;
            return st;
        }

        internal M8Status PlanDory2Slots(M8SlotPlanRequest req, out M8SlotPlan plan)
        {
            return M8Dory2GdpService.PlanKvAndGdpSlots(req, out plan);
        }

        internal M9Cascade3StateFootprint GetCascade3StateFootprint()
        {
            return M9NemotronHService.Cascade3RealStateBytes();
        }

        internal M9Status CheckCascade3PromptNoBos(string prompt)
        {
            return M9NemotronHService.CheckPromptNoBos(prompt);
        }

        internal M9Status ParseCascade3Xml(string text, M9XmlLimits limits, out M9XmlParser parser)
        {
            parser = new M9XmlParser();
            M9Status st = parser.Init(limits);
            if (st != M9Status.Ok) return st;
            st = parser.Feed(text);
            if (st != M9Status.Ok) return st;
            return parser.Finish();
        }

        internal M10Status ValidateGlm5NextArchAlias(string arch, out M10ArchResult result)
        {
            return M10Glm5NextService.ValidateArchAlias(arch, out result);
        }

        internal M10Status ValidateGlm5NextFingerprint(M10ArchKind archKind, M10ArchFingerprint fp)
        {
            return M10Glm5NextService.ValidateGlm5NextFingerprint(archKind, fp);
        }

        internal M10ModelMeta GetGlm53FlashMeta()
        {
            return M10Glm5NextService.GetGlm53FlashMeta();
        }

        internal M10Status ValidateGlm53ModelMeta(M10ModelMeta meta)
        {
            return M10Glm5NextService.ValidateModelMeta(meta);
        }

        internal M10Status EstimateGlm53Footprint(M10FleetSpec fleet, M10FootprintReq req, out M10FootprintEst est)
        {
            return M10Glm5NextService.EstimateFootprint(fleet, req, out est);
        }
    }
}
