// Pure C# 7.3 / .NET Framework 4.x port of kvqsa_routing.{h,c} (MIT-0 reference oracle)
// Backlog K15: KVQSA (arXiv:2612.38596v1, Dec 23-24, 2026) 128K-1M routing-head
// quantized dot-product scoring & deterministic top-K sparse page selection.
//
// Canonical academic naming: KVQSA (arXiv:2612.38596v1).
// Zero external dependencies, zero unsafe code, bit-level IEEE-754 helpers
// (C# 7.3 / .NET Framework 4.x compatible).
// Fail-closed validation completes BEFORE writing any element to destination buffers.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ArcaneDesktop
{
    internal enum KvqStatus
    {
        Ok = 0,
        ErrInvalidArg = -1,
        ErrNullPtr = -2,
        ErrInvalidPRecent = -3,
        ErrNotPow2 = -4,
        ErrDimOutOfRange = -5,
        ErrNonFinite = -6,
        ErrOverflow = -7,
        ErrBufTooSmall = -8,
        ErrKOutOfBounds = -9,
        ErrStaleGeneration = -10,
        ErrAbaMismatch = -11,
        ErrLayerMismatch = -12,
        ErrShapeMismatch = -13,
        ErrBadSign = -14,
        ErrGateDisabled = -15,
        ErrBadOrder = -16,
        ErrAliasScratch = -17
    }

    internal enum KvqGateReason
    {
        OffCtxBelow128K = 0,
        OffNonGlobal = 1,
        OffNoHostKv = 2,
        OffGpuKvBelow1M = 3,
        OnHostKv = 4,
        OnGpuKv1MOptIn = 5
    }

    internal enum KvqFwhtMode
    {
        Unnorm = 0,
        Ortho = 1,
        InvN = 2
    }

    internal enum KvqSelectOrder
    {
        AscPageId = 0,
        ScoreDescThenPinned = 1
    }

    internal struct KvqGateConfig
    {
        internal uint CtxLen { get; set; }
        internal uint SlotCount { get; set; }
        internal bool HostKvActive { get; set; }
        internal bool GpuKv1mOptIn { get; set; }
        internal bool IsSwaLayer { get; set; }
        internal bool IsRecurrentLayer { get; set; }
        internal uint PRecentTokens { get; set; }
        internal uint WorkingBlocks { get; set; }
        internal bool DFlashActive { get; set; }
        internal bool Lm4Active { get; set; }
    }

    internal struct KvqGateDecision
    {
        internal bool Enabled { get; set; }
        internal bool SplitKRequired { get; set; }
        internal KvqGateReason Reason { get; set; }
        internal bool DFlashLm4AcceptanceWarning { get; set; }
        internal string WarningMessage { get; set; }
    }

    internal sealed class KvqGateEvaluation
    {
        internal KvqStatus Status { get; set; }
        internal KvqGateDecision Decision { get; set; }
        internal string StatusText { get; set; } = "";
        internal string ReasonText { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["status"] = StatusText,
                ["enabled"] = Decision.Enabled,
                ["reason"] = ReasonText,
                ["split_k_required"] = Decision.SplitKRequired,
                ["dflash_lm4_acceptance_warning"] = Decision.DFlashLm4AcceptanceWarning,
                ["warning_message"] = Decision.WarningMessage
            };
        }
    }

    internal struct KvqPinRange
    {
        internal uint TotalPages { get; set; }
        internal uint FirstPinnedPage { get; set; }
        internal uint PinnedCount { get; set; }
        internal uint OlderCount { get; set; }
    }

    // ggml-compatible Q8_0 block (34 bytes wire layout: 2-byte FP16 scale + 32 signed int8 quants).
    internal struct KvqBlockQ8_0
    {
        internal const int ByteSize = 34;

        internal ushort DF16 { get; set; }
        internal sbyte[] Qs { get; set; }

        internal static KvqBlockQ8_0 CreateZero()
        {
            return new KvqBlockQ8_0 {
                DF16 = 0,
                Qs = new sbyte[K15KvqsaRoutingService.QuantBlockSize]
            };
        }

        internal byte[] ToBytes()
        {
            var buf = new byte[ByteSize];
            WriteTo(buf, 0);
            return buf;
        }

        internal void WriteTo(byte[] dest, int offset)
        {
            if (dest == null) throw new ArgumentNullException(nameof(dest));
            if (offset < 0 || dest.Length - offset < ByteSize)
                throw new ArgumentException("Destination buffer too small for 34-byte Q8_0 block.");
            if (Qs == null || Qs.Length != K15KvqsaRoutingService.QuantBlockSize)
                throw new ArgumentException("Q8_0 block Qs array must have length 32.");
            dest[offset] = (byte)(DF16 & 0xFFu);
            dest[offset + 1] = (byte)((DF16 >> 8) & 0xFFu);
            for (int j = 0; j < K15KvqsaRoutingService.QuantBlockSize; j++) {
                dest[offset + 2 + j] = unchecked((byte)Qs[j]);
            }
        }

        internal static KvqBlockQ8_0 FromBytes(byte[] src, int offset)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (offset < 0 || src.Length - offset < ByteSize)
                throw new ArgumentException("Source buffer too small for 34-byte Q8_0 block.");
            ushort d = (ushort)(src[offset] | (src[offset + 1] << 8));
            var qs = new sbyte[K15KvqsaRoutingService.QuantBlockSize];
            for (int j = 0; j < K15KvqsaRoutingService.QuantBlockSize; j++) {
                qs[j] = unchecked((sbyte)src[offset + 2 + j]);
            }
            return new KvqBlockQ8_0 { DF16 = d, Qs = qs };
        }
    }

    // ggml-compatible Q4_0 block (18 bytes wire layout: 2-byte FP16 scale + 16 packed nibble bytes).
    // lo nibble = elements [0..15], hi nibble = elements [16..31], biased by q + 8.
    internal struct KvqBlockQ4_0
    {
        internal const int ByteSize = 18;
        internal const int PackedQsLength = K15KvqsaRoutingService.QuantBlockSize / 2;

        internal ushort DF16 { get; set; }
        internal byte[] Qs { get; set; }

        internal static KvqBlockQ4_0 CreateZero()
        {
            var qs = new byte[PackedQsLength];
            for (int j = 0; j < PackedQsLength; j++) qs[j] = 0x88;
            return new KvqBlockQ4_0 { DF16 = 0, Qs = qs };
        }

        internal byte[] ToBytes()
        {
            var buf = new byte[ByteSize];
            WriteTo(buf, 0);
            return buf;
        }

        internal void WriteTo(byte[] dest, int offset)
        {
            if (dest == null) throw new ArgumentNullException(nameof(dest));
            if (offset < 0 || dest.Length - offset < ByteSize)
                throw new ArgumentException("Destination buffer too small for 18-byte Q4_0 block.");
            if (Qs == null || Qs.Length != PackedQsLength)
                throw new ArgumentException("Q4_0 block Qs array must have length 16.");
            dest[offset] = (byte)(DF16 & 0xFFu);
            dest[offset + 1] = (byte)((DF16 >> 8) & 0xFFu);
            Buffer.BlockCopy(Qs, 0, dest, offset + 2, PackedQsLength);
        }

        internal static KvqBlockQ4_0 FromBytes(byte[] src, int offset)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (offset < 0 || src.Length - offset < ByteSize)
                throw new ArgumentException("Source buffer too small for 18-byte Q4_0 block.");
            ushort d = (ushort)(src[offset] | (src[offset + 1] << 8));
            var qs = new byte[PackedQsLength];
            Buffer.BlockCopy(src, offset + 2, qs, 0, PackedQsLength);
            return new KvqBlockQ4_0 { DF16 = d, Qs = qs };
        }
    }

    internal struct KvqIndexTag
    {
        internal ulong Generation { get; set; }
        internal uint AbaTag { get; set; }
        internal uint LayerId { get; set; }
        internal uint CtxLen { get; set; }
        internal uint PageSize { get; set; }
        internal uint NumPages { get; set; }
        internal uint PRecentTokens { get; set; }
    }

    internal struct KvqSelectMeta
    {
        internal uint TotalSelected { get; set; }
        internal uint OlderSelected { get; set; }
        internal uint PinnedCount { get; set; }
        internal uint FirstPinnedPage { get; set; }
        internal bool SplitKRequired { get; set; }
    }

    internal sealed class KvqTopKResult
    {
        internal bool Succeeded { get; set; }
        internal KvqStatus Status { get; set; }
        internal string StatusText { get; set; } = "";
        internal KvqGateDecision GateDecision { get; set; }
        internal KvqSelectMeta Meta { get; set; }
        internal uint[] SelectedPageIds { get; set; } = Array.Empty<uint>();
        internal float[] SelectedScores { get; set; } = Array.Empty<float>();

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["status"] = StatusText,
                ["gate_enabled"] = GateDecision.Enabled,
                ["gate_reason"] = K15KvqsaRoutingService.GateReasonStr(GateDecision.Reason),
                ["dflash_lm4_acceptance_warning"] = GateDecision.DFlashLm4AcceptanceWarning,
                ["warning_message"] = GateDecision.WarningMessage,
                ["total_selected"] = Meta.TotalSelected,
                ["older_selected"] = Meta.OlderSelected,
                ["pinned_count"] = Meta.PinnedCount,
                ["first_pinned_page"] = Meta.FirstPinnedPage,
                ["split_k_required"] = Meta.SplitKRequired
            };
        }
    }

    internal static class K15KvqsaRoutingService
    {
        internal const string CanonicalMethodName = "KVQSA";
        internal const string PaperArxivId = "arXiv:2612.38596v1";

        internal const uint MinCtxLen = 131072u;           // 128K strict lower gate
        internal const uint GpuOptInMinCtx = 1048576u;     // 1M GPU-KV opt-in override floor

        // Mandatory recent-window pin P_recent bounds [MODEL_ASSUMPTION policy]
        internal const uint PRecentMinTokens = 2048u;
        internal const uint PRecentMaxTokens = 4096u;
        internal const uint PRecentDefaultTokens = 2048u;

        // Paper geometry (arXiv:2612.38596v1 Figure 1 & Section 3)
        internal const int PoolFactorR = 4;
        internal const uint SplitKBlockThreshold = 1024u;

        // Quantization & transform geometry
        internal const int QuantBlockSize = 32;
        internal const int QuantQ4PackedBytes = 16;
        internal const int MaxHeadDim = 1024;
        internal const int MaxFwhtLen = 4096;
        internal const uint MaxPages = 16777216u;

        internal const int Q8_0BlockBytes = KvqBlockQ8_0.ByteSize;
        internal const int Q4_0BlockBytes = KvqBlockQ4_0.ByteSize;

        internal const int DFlashLm4AcceptanceDeltaPct = -30;
        internal const string DFlashLm4AcceptanceWarningMessage =
            "KVQSA (arXiv:2612.38596v1) is active alongside DFlash/LM4 speculative decoding; " +
            "expect approximately -30% acceptance rate. Run paired live ablations before enabling by default.";

        const double Sqrt2F64 = 1.4142135623730950488016887242097;
        const double InvSqrt2F64 = 0.70710678118654752440084436210485;

        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)]
            internal float F;
            [FieldOffset(0)]
            internal uint U;
        }

        // =====================================================================
        // Internal Bit-Level Helpers (Zero Unsafe, C# 7.3 Safe)
        // =====================================================================
        internal static uint F32ToBits(float f)
        {
            var fb = default(FloatBits);
            fb.F = f;
            return fb.U;
        }

        internal static float BitsToF32(uint u)
        {
            var fb = default(FloatBits);
            fb.U = u;
            return fb.F;
        }

        static ulong F64ToBits(double d)
        {
            return unchecked((ulong)BitConverter.DoubleToInt64Bits(d));
        }

        static double BitsToF64(ulong u)
        {
            return BitConverter.Int64BitsToDouble(unchecked((long)u));
        }

        static double AbsF64(double x)
        {
            return BitsToF64(F64ToBits(x) & 0x7FFFFFFFFFFFFFFFUL);
        }

        static bool IsPow2(int n)
        {
            return n > 0 && (n & (n - 1)) == 0;
        }

        static int Log2Pow2(int n)
        {
            int k = 0;
            while (n > 1) {
                n >>= 1;
                k++;
            }
            return k;
        }

        static double Pow2NormalF64(int exp)
        {
            ulong bits = ((ulong)(exp + 1023)) << 52;
            return BitsToF64(bits);
        }

        static double InvSqrtPow2(int n)
        {
            int k = Log2Pow2(n);
            int half = k / 2;
            double s = Pow2NormalF64(-half);
            if ((k % 2) != 0) s *= InvSqrt2F64;
            return s;
        }

        // Order-preserving bijection from finite IEEE-754 float32 -> uint32.
        // Canonicalizes -0.0f and +0.0f to 0x80000000u.
        internal static uint CanonicalFloatKey(float f)
        {
            if (f == 0.0f) return 0x80000000u;
            uint u = F32ToBits(f);
            if ((u & 0x80000000u) != 0u) return ~u;
            return u ^ 0x80000000u;
        }

        static int RoundTiesAwayClamped(double x, double lo, double hi)
        {
            if (x < lo) x = lo;
            else if (x > hi) x = hi;
            if (x >= 0.0) return (int)(x + 0.5);
            return (int)(x - 0.5);
        }

        static ulong SplitMix64(ref ulong state)
        {
            unchecked {
                ulong z = (state += 0x9E3779B97F4A7C15UL);
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        static bool MulOverflowInt(long a, long b, out long result)
        {
            result = 0;
            if (a < 0 || b < 0) return true;
            if (a != 0 && b > long.MaxValue / a) return true;
            result = a * b;
            return false;
        }

        // =====================================================================
        // Status & Gate Strings
        // =====================================================================
        internal static string StatusStr(KvqStatus status)
        {
            switch (status) {
                case KvqStatus.Ok: return "KVQ_OK";
                case KvqStatus.ErrInvalidArg: return "KVQ_ERR_INVALID_ARG";
                case KvqStatus.ErrNullPtr: return "KVQ_ERR_NULL_PTR";
                case KvqStatus.ErrInvalidPRecent: return "KVQ_ERR_INVALID_P_RECENT";
                case KvqStatus.ErrNotPow2: return "KVQ_ERR_NOT_POW2";
                case KvqStatus.ErrDimOutOfRange: return "KVQ_ERR_DIM_OUT_OF_RANGE";
                case KvqStatus.ErrNonFinite: return "KVQ_ERR_NON_FINITE";
                case KvqStatus.ErrOverflow: return "KVQ_ERR_OVERFLOW";
                case KvqStatus.ErrBufTooSmall: return "KVQ_ERR_BUF_TOO_SMALL";
                case KvqStatus.ErrKOutOfBounds: return "KVQ_ERR_K_OUT_OF_BOUNDS";
                case KvqStatus.ErrStaleGeneration: return "KVQ_ERR_STALE_GENERATION";
                case KvqStatus.ErrAbaMismatch: return "KVQ_ERR_ABA_MISMATCH";
                case KvqStatus.ErrLayerMismatch: return "KVQ_ERR_LAYER_MISMATCH";
                case KvqStatus.ErrShapeMismatch: return "KVQ_ERR_SHAPE_MISMATCH";
                case KvqStatus.ErrBadSign: return "KVQ_ERR_BAD_SIGN";
                case KvqStatus.ErrGateDisabled: return "KVQ_ERR_GATE_DISABLED";
                case KvqStatus.ErrBadOrder: return "KVQ_ERR_BAD_ORDER";
                case KvqStatus.ErrAliasScratch: return "KVQ_ERR_ALIAS_SCRATCH";
                default: return "KVQ_ERR_UNKNOWN";
            }
        }

        internal static string GateReasonStr(KvqGateReason reason)
        {
            switch (reason) {
                case KvqGateReason.OffCtxBelow128K: return "OFF_CTX_BELOW_128K";
                case KvqGateReason.OffNonGlobal: return "OFF_NON_GLOBAL_LAYER";
                case KvqGateReason.OffNoHostKv: return "OFF_NO_HOST_KV";
                case KvqGateReason.OffGpuKvBelow1M: return "OFF_GPU_KV_BELOW_1M";
                case KvqGateReason.OnHostKv: return "ON_HOST_KV";
                case KvqGateReason.OnGpuKv1MOptIn: return "ON_GPU_KV_1M_OPT_IN";
                default: return "UNKNOWN";
            }
        }

        // =====================================================================
        // IEEE-754 Binary16 & Scalar Helpers (Zero libm)
        // =====================================================================
        internal static bool IsFiniteF32(float f)
        {
            return (F32ToBits(f) & 0x7F800000u) != 0x7F800000u;
        }

        internal static bool IsFiniteF64(double d)
        {
            return (F64ToBits(d) & 0x7FF0000000000000UL) != 0x7FF0000000000000UL;
        }

        internal static bool Fp16IsFinite(ushort h)
        {
            return (h & 0x7C00u) != 0x7C00u;
        }

        internal static ushort Fp32ToFp16(float f)
        {
            uint u = F32ToBits(f);
            ushort sign = (ushort)((u >> 16) & 0x8000u);
            uint exp = (u >> 23) & 0xFFu;
            uint mant = u & 0x007FFFFFu;

            if (exp == 0xFFu) {
                if (mant != 0u) return (ushort)(sign | 0x7E00u); // quiet NaN
                return (ushort)(sign | 0x7C00u); // +/- Inf
            }
            if (exp == 0u) return sign; // +/- 0 or f32 subnormal -> f16 zero

            int newExp = (int)exp - 127 + 15;
            if (newExp >= 31) return (ushort)(sign | 0x7C00u); // overflow -> +/- Inf
            if (newExp <= 0) {
                if (newExp < -10) return sign; // underflow -> +/- 0
                uint fullMant = mant | 0x00800000u;
                int shift = 14 - newExp; // [14..24]
                uint hMant = fullMant >> shift;
                uint roundBit = (fullMant >> (shift - 1)) & 1u;
                uint sticky = (fullMant & ((1u << (shift - 1)) - 1u)) != 0u ? 1u : 0u;
                if (roundBit != 0u && (sticky != 0u || (hMant & 1u) != 0u)) hMant++;
                return (ushort)(sign | hMant);
            }
            {
                uint hExp = (uint)newExp;
                uint hMant = mant >> 13;
                uint roundBit = (mant >> 12) & 1u;
                uint sticky = (mant & 0x0FFFu) != 0u ? 1u : 0u;
                if (roundBit != 0u && (sticky != 0u || (hMant & 1u) != 0u)) {
                    hMant++;
                    if (hMant == 0x0400u) {
                        hMant = 0u;
                        hExp++;
                        if (hExp >= 31u) return (ushort)(sign | 0x7C00u);
                    }
                }
                return (ushort)(sign | (hExp << 10) | hMant);
            }
        }

        internal static float Fp16ToFp32(ushort h)
        {
            uint sign = ((uint)(h & 0x8000u)) << 16;
            uint exp = (uint)((h >> 10) & 0x1Fu);
            uint mant = (uint)(h & 0x03FFu);

            if (exp == 0x1Fu) {
                if (mant != 0u) return BitsToF32(sign | 0x7FC00000u); // quiet NaN
                return BitsToF32(sign | 0x7F800000u); // +/- Inf
            }
            if (exp == 0u) {
                if (mant == 0u) return BitsToF32(sign); // +/- 0
                exp = 1u;
                while ((mant & 0x0400u) == 0u) {
                    mant <<= 1;
                    exp--;
                }
                mant &= 0x03FFu;
                exp = exp + (127u - 15u);
                return BitsToF32(sign | (exp << 23) | (mant << 13));
            }
            exp = exp + (127u - 15u);
            return BitsToF32(sign | (exp << 23) | (mant << 13));
        }

        // Full 53-bit IEEE-754 square root via range reduction + 6-iter Newton-Raphson.
        // Returns 0.0 for x <= 0.0 or non-finite inputs.
        internal static double SqrtF64(double x)
        {
            if (!IsFiniteF64(x) || x <= 0.0) return 0.0;

            ulong u = F64ToBits(x);
            ulong expBits = (u >> 52) & 0x7FFu;
            bool isSub = false;
            if (expBits == 0u) {
                x *= 18014398509481984.0; // 2^54
                u = F64ToBits(x);
                expBits = (u >> 52) & 0x7FFu;
                isSub = true;
            }

            int e = (int)expBits - 1023;
            double m = BitsToF64((u & 0x000FFFFFFFFFFFFFUL) | 0x3FF0000000000000UL);
            double g = 1.0 + 0.5 * (m - 1.0);
            for (int iter = 0; iter < 6; iter++) {
                g = 0.5 * (g + m / g);
            }

            int halfE = (e >= 0) ? (e / 2) : ((e - 1) / 2);
            if ((e - 2 * halfE) != 0) g *= Sqrt2F64;
            g *= Pow2NormalF64(halfE);
            if (isSub) g *= Pow2NormalF64(-27);
            return g;
        }

        // =====================================================================
        // P_recent Pin Range & Strict Activation Gate
        // =====================================================================
        internal static KvqStatus ComputePinRange(
            uint ctxLen,
            uint pageSize,
            uint pRecentTokens,
            ref KvqPinRange outRange)
        {
            if (pRecentTokens < PRecentMinTokens || pRecentTokens > PRecentMaxTokens)
                return KvqStatus.ErrInvalidPRecent;
            if (ctxLen == 0u || pageSize == 0u)
                return KvqStatus.ErrInvalidArg;

            uint totalPages = ((ctxLen - 1u) / pageSize) + 1u;
            if (totalPages > MaxPages) return KvqStatus.ErrOverflow;

            uint firstPinned;
            if (ctxLen <= pRecentTokens) {
                firstPinned = 0u;
            } else {
                uint recentStart = ctxLen - pRecentTokens;
                // Floor division guarantees AT LEAST pRecentTokens are pinned even when unaligned.
                firstPinned = recentStart / pageSize;
            }
            uint pinnedCount = totalPages - firstPinned;

            outRange = new KvqPinRange {
                TotalPages = totalPages,
                FirstPinnedPage = firstPinned,
                PinnedCount = pinnedCount,
                OlderCount = firstPinned
            };
            return KvqStatus.Ok;
        }

        internal static KvqStatus EvaluateGate(
            in KvqGateConfig cfg,
            ref KvqGateDecision outDecision)
        {
            if (cfg.SlotCount == 0u) return KvqStatus.ErrInvalidArg;
            if (cfg.PRecentTokens < PRecentMinTokens || cfg.PRecentTokens > PRecentMaxTokens)
                return KvqStatus.ErrInvalidPRecent;

            bool enabled = false;
            KvqGateReason reason;
            if (cfg.IsSwaLayer || cfg.IsRecurrentLayer) {
                reason = KvqGateReason.OffNonGlobal;
            } else if (cfg.CtxLen < MinCtxLen) {
                reason = KvqGateReason.OffCtxBelow128K;
            } else if (cfg.HostKvActive) {
                enabled = true;
                reason = KvqGateReason.OnHostKv;
            } else if (cfg.GpuKv1mOptIn) {
                if (cfg.CtxLen >= GpuOptInMinCtx) {
                    enabled = true;
                    reason = KvqGateReason.OnGpuKv1MOptIn;
                } else {
                    reason = KvqGateReason.OffGpuKvBelow1M;
                }
            } else {
                reason = KvqGateReason.OffNoHostKv;
            }

            bool warnDflash = enabled && (cfg.DFlashActive || cfg.Lm4Active);
            outDecision = new KvqGateDecision {
                Enabled = enabled,
                SplitKRequired = cfg.WorkingBlocks > SplitKBlockThreshold,
                Reason = reason,
                DFlashLm4AcceptanceWarning = warnDflash,
                WarningMessage = warnDflash ? DFlashLm4AcceptanceWarningMessage : null
            };
            return KvqStatus.Ok;
        }

        internal static KvqGateEvaluation EvaluateGateResult(in KvqGateConfig cfg)
        {
            var dec = default(KvqGateDecision);
            KvqStatus st = EvaluateGate(in cfg, ref dec);
            return new KvqGateEvaluation {
                Status = st,
                Decision = dec,
                StatusText = StatusStr(st),
                ReasonText = st == KvqStatus.Ok ? GateReasonStr(dec.Reason) : ""
            };
        }

        // =====================================================================
        // FWHT / Deterministic Rademacher RHT & r = 4 Mean-Pool + RMSNorm
        // =====================================================================
        static KvqStatus ValidateFwhtLen(int n)
        {
            if (n <= 0 || !IsPow2(n)) return KvqStatus.ErrNotPow2;
            if (n > MaxFwhtLen) return KvqStatus.ErrDimOutOfRange;
            return KvqStatus.Ok;
        }

        internal static KvqStatus ValidateQuantHeadDim(int headDim)
        {
            if (headDim <= 0 || !IsPow2(headDim)) return KvqStatus.ErrNotPow2;
            if (headDim < QuantBlockSize || headDim > MaxHeadDim) return KvqStatus.ErrDimOutOfRange;
            return KvqStatus.Ok;
        }

        static KvqStatus ValidateSigns(sbyte[] signs, int n)
        {
            if (signs == null) return KvqStatus.Ok;
            if (signs.Length < n) return KvqStatus.ErrBufTooSmall;
            for (int i = 0; i < n; i++) {
                if (signs[i] != 1 && signs[i] != -1) return KvqStatus.ErrBadSign;
            }
            return KvqStatus.Ok;
        }

        static void FwhtButterflyInplace(double[] buf, int n)
        {
            for (int len = 1; len < n; len <<= 1) {
                int step = len << 1;
                for (int i = 0; i < n; i += step) {
                    for (int j = 0; j < len; j++) {
                        double u = buf[i + j];
                        double v = buf[i + j + len];
                        buf[i + j] = u + v;
                        buf[i + j + len] = u - v;
                    }
                }
            }
        }

        static double FwhtModeScale(int n, KvqFwhtMode mode)
        {
            switch (mode) {
                case KvqFwhtMode.Unnorm: return 1.0;
                case KvqFwhtMode.Ortho: return InvSqrtPow2(n);
                case KvqFwhtMode.InvN: return Pow2NormalF64(-Log2Pow2(n));
                default: return 0.0;
            }
        }

        internal static KvqStatus GenerateRhtSigns(ulong seed, sbyte[] outSigns, int n)
        {
            if (outSigns == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateFwhtLen(n);
            if (rc != KvqStatus.Ok) return rc;
            if (outSigns.Length < n) return KvqStatus.ErrBufTooSmall;

            ulong st = seed;
            for (int i = 0; i < n; i++) {
                ulong r = SplitMix64(ref st);
                outSigns[i] = ((r & 1UL) != 0UL) ? (sbyte)(-1) : (sbyte)1;
            }
            return KvqStatus.Ok;
        }

        internal static KvqStatus FwhtF64(
            double[] src,
            double[] dst,
            int n,
            KvqFwhtMode mode,
            double[] scratch)
        {
            if (src == null || dst == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateFwhtLen(n);
            if (rc != KvqStatus.Ok) return rc;
            if (mode != KvqFwhtMode.Unnorm && mode != KvqFwhtMode.Ortho && mode != KvqFwhtMode.InvN)
                return KvqStatus.ErrInvalidArg;
            if (src.Length < n || dst.Length < n || scratch.Length < n)
                return KvqStatus.ErrBufTooSmall;
            if (ReferenceEquals(scratch, src) || ReferenceEquals(scratch, dst))
                return KvqStatus.ErrAliasScratch;

            for (int i = 0; i < n; i++) {
                if (!IsFiniteF64(src[i])) return KvqStatus.ErrNonFinite;
            }
            for (int i = 0; i < n; i++) scratch[i] = src[i];
            FwhtButterflyInplace(scratch, n);

            double scale = FwhtModeScale(n, mode);
            if (scale != 1.0) {
                for (int i = 0; i < n; i++) scratch[i] *= scale;
            }
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF64(scratch[i])) return KvqStatus.ErrOverflow;
            }
            for (int i = 0; i < n; i++) dst[i] = scratch[i];
            return KvqStatus.Ok;
        }

        internal static KvqStatus FwhtF32(
            float[] src,
            float[] dst,
            int n,
            KvqFwhtMode mode,
            double[] scratch)
        {
            if (src == null || dst == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateFwhtLen(n);
            if (rc != KvqStatus.Ok) return rc;
            if (mode != KvqFwhtMode.Unnorm && mode != KvqFwhtMode.Ortho && mode != KvqFwhtMode.InvN)
                return KvqStatus.ErrInvalidArg;
            if (src.Length < n || dst.Length < n || scratch.Length < n)
                return KvqStatus.ErrBufTooSmall;

            for (int i = 0; i < n; i++) {
                if (!IsFiniteF32(src[i])) return KvqStatus.ErrNonFinite;
            }
            for (int i = 0; i < n; i++) scratch[i] = src[i];
            FwhtButterflyInplace(scratch, n);

            double scale = FwhtModeScale(n, mode);
            if (scale != 1.0) {
                for (int i = 0; i < n; i++) scratch[i] *= scale;
            }
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF32((float)scratch[i])) return KvqStatus.ErrOverflow;
            }
            for (int i = 0; i < n; i++) dst[i] = (float)scratch[i];
            return KvqStatus.Ok;
        }

        static KvqStatus RhtApplyF32(
            float[] src,
            sbyte[] rhtSigns,
            float[] dst,
            int n,
            bool inverse,
            double[] scratch)
        {
            if (src == null || dst == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateFwhtLen(n);
            if (rc != KvqStatus.Ok) return rc;
            if (src.Length < n || dst.Length < n || scratch.Length < n)
                return KvqStatus.ErrBufTooSmall;
            rc = ValidateSigns(rhtSigns, n);
            if (rc != KvqStatus.Ok) return rc;
            for (int i = 0; i < n; i++) {
                if (!IsFiniteF32(src[i])) return KvqStatus.ErrNonFinite;
            }

            if (!inverse && rhtSigns != null) {
                for (int i = 0; i < n; i++) scratch[i] = (double)src[i] * rhtSigns[i];
            } else {
                for (int i = 0; i < n; i++) scratch[i] = src[i];
            }

            FwhtButterflyInplace(scratch, n);
            double scale = InvSqrtPow2(n);
            for (int i = 0; i < n; i++) scratch[i] *= scale;
            if (inverse && rhtSigns != null) {
                for (int i = 0; i < n; i++) scratch[i] *= rhtSigns[i];
            }

            for (int i = 0; i < n; i++) {
                if (!IsFiniteF32((float)scratch[i])) return KvqStatus.ErrOverflow;
            }
            for (int i = 0; i < n; i++) dst[i] = (float)scratch[i];
            return KvqStatus.Ok;
        }

        internal static KvqStatus RhtForwardF32(
            float[] src,
            sbyte[] rhtSigns,
            float[] dst,
            int n,
            double[] scratch)
        {
            return RhtApplyF32(src, rhtSigns, dst, n, inverse: false, scratch: scratch);
        }

        internal static KvqStatus RhtInverseF32(
            float[] src,
            sbyte[] rhtSigns,
            float[] dst,
            int n,
            double[] scratch)
        {
            return RhtApplyF32(src, rhtSigns, dst, n, inverse: true, scratch: scratch);
        }

        internal static KvqStatus PoolR4RmsNormF32(
            float[] keysRaw,
            int count,
            int headDim,
            float eps,
            float[] outPooled,
            double[] scratch)
        {
            if (keysRaw == null || outPooled == null || scratch == null) return KvqStatus.ErrNullPtr;
            if (count <= 0 || count > PoolFactorR) return KvqStatus.ErrInvalidArg;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            if (!IsFiniteF32(eps) || eps < 0.0f) return KvqStatus.ErrInvalidArg;
            if (outPooled.Length < headDim || scratch.Length < headDim)
                return KvqStatus.ErrBufTooSmall;
            long totalElems;
            if (MulOverflowInt(count, headDim, out totalElems)) return KvqStatus.ErrOverflow;
            if (keysRaw.Length < totalElems) return KvqStatus.ErrBufTooSmall;

            for (int t = 0; t < totalElems; t++) {
                if (!IsFiniteF32(keysRaw[t])) return KvqStatus.ErrNonFinite;
            }

            double invCount = 1.0 / count;
            double meanSq = 0.0;
            for (int d = 0; d < headDim; d++) {
                double acc = 0.0;
                for (int t = 0; t < count; t++) acc += keysRaw[t * headDim + d];
                scratch[d] = acc * invCount;
                meanSq += scratch[d] * scratch[d];
            }
            meanSq = (meanSq / headDim) + eps;
            if (!IsFiniteF64(meanSq)) return KvqStatus.ErrOverflow;

            double rms = SqrtF64(meanSq);
            double invRms = rms > 0.0 ? (1.0 / rms) : 0.0;
            for (int d = 0; d < headDim; d++) {
                if (!IsFiniteF32((float)(scratch[d] * invRms))) return KvqStatus.ErrOverflow;
            }
            for (int d = 0; d < headDim; d++) {
                outPooled[d] = (float)(scratch[d] * invRms);
            }
            return KvqStatus.Ok;
        }

        // =====================================================================
        // ggml-Compatible Q8_0 (34 B) & Q4_0 (18 B) Quantizers & Dequantizers
        // =====================================================================
        static KvqStatus QuantizeQ8_0FromF64(double[] src, int nBlocks, KvqBlockQ8_0[] dstBlocks)
        {
            // Pass 1: validate all binary16 scales before mutating dstBlocks (atomic commit).
            for (int b = 0; b < nBlocks; b++) {
                int baseIdx = b * QuantBlockSize;
                double amax = 0.0;
                for (int j = 0; j < QuantBlockSize; j++) {
                    double av = AbsF64(src[baseIdx + j]);
                    if (av > amax) amax = av;
                }
                ushort dF16 = Fp32ToFp16((float)(amax / 127.0));
                if (!Fp16IsFinite(dF16)) return KvqStatus.ErrOverflow;
            }

            // Pass 2: commit quantized blocks.
            for (int b = 0; b < nBlocks; b++) {
                int baseIdx = b * QuantBlockSize;
                double amax = 0.0;
                for (int j = 0; j < QuantBlockSize; j++) {
                    double av = AbsF64(src[baseIdx + j]);
                    if (av > amax) amax = av;
                }
                ushort dF16 = Fp32ToFp16((float)(amax / 127.0));
                double dEff = Fp16ToFp32(dF16);
                var qs = new sbyte[QuantBlockSize];
                if (dEff != 0.0) {
                    double invD = 1.0 / dEff;
                    for (int j = 0; j < QuantBlockSize; j++) {
                        qs[j] = (sbyte)RoundTiesAwayClamped(src[baseIdx + j] * invD, -127.0, 127.0);
                    }
                }
                dstBlocks[b] = new KvqBlockQ8_0 { DF16 = dF16, Qs = qs };
            }
            return KvqStatus.Ok;
        }

        static KvqStatus QuantizeQ4_0FromF64(double[] src, int nBlocks, KvqBlockQ4_0[] dstBlocks)
        {
            // Pass 1: validate all binary16 scales before mutating dstBlocks (atomic commit).
            for (int b = 0; b < nBlocks; b++) {
                int baseIdx = b * QuantBlockSize;
                double bestAbs = 0.0;
                double maxSigned = 0.0;
                for (int j = 0; j < QuantBlockSize; j++) {
                    double v = src[baseIdx + j];
                    double av = AbsF64(v);
                    if (av > bestAbs) {
                        bestAbs = av;
                        maxSigned = v;
                    }
                }
                ushort dF16 = Fp32ToFp16((float)(maxSigned / -8.0));
                if (!Fp16IsFinite(dF16)) return KvqStatus.ErrOverflow;
            }

            // Pass 2: commit ggml Q4_0 blocks (lo nibble=[0..15], hi nibble=[16..31], q + 8).
            for (int b = 0; b < nBlocks; b++) {
                int baseIdx = b * QuantBlockSize;
                double bestAbs = 0.0;
                double maxSigned = 0.0;
                for (int j = 0; j < QuantBlockSize; j++) {
                    double v = src[baseIdx + j];
                    double av = AbsF64(v);
                    if (av > bestAbs) {
                        bestAbs = av;
                        maxSigned = v;
                    }
                }
                ushort dF16 = Fp32ToFp16((float)(maxSigned / -8.0));
                double dEff = Fp16ToFp32(dF16);
                var qs = new byte[QuantQ4PackedBytes];
                if (dEff == 0.0) {
                    for (int j = 0; j < QuantQ4PackedBytes; j++) qs[j] = 0x88;
                } else {
                    double invD = 1.0 / dEff;
                    for (int j = 0; j < QuantQ4PackedBytes; j++) {
                        double v0 = src[baseIdx + j] * invD + 8.5;
                        double v1 = src[baseIdx + j + QuantQ4PackedBytes] * invD + 8.5;
                        if (v0 < 0.0) v0 = 0.0;
                        else if (v0 > 15.0) v0 = 15.0;
                        if (v1 < 0.0) v1 = 0.0;
                        else if (v1 > 15.0) v1 = 15.0;
                        byte u0 = (byte)(int)v0;
                        byte u1 = (byte)(int)v1;
                        qs[j] = (byte)(u0 | (u1 << 4));
                    }
                }
                dstBlocks[b] = new KvqBlockQ4_0 { DF16 = dF16, Qs = qs };
            }
            return KvqStatus.Ok;
        }

        static KvqStatus PrepareRhtScratch(
            float[] src,
            int headDim,
            sbyte[] rhtSigns,
            double[] scratch)
        {
            if (src == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            if (src.Length < headDim || scratch.Length < headDim) return KvqStatus.ErrBufTooSmall;
            rc = ValidateSigns(rhtSigns, headDim);
            if (rc != KvqStatus.Ok) return rc;
            for (int i = 0; i < headDim; i++) {
                if (!IsFiniteF32(src[i])) return KvqStatus.ErrNonFinite;
            }

            if (rhtSigns != null) {
                for (int i = 0; i < headDim; i++) scratch[i] = (double)src[i] * rhtSigns[i];
            } else {
                for (int i = 0; i < headDim; i++) scratch[i] = src[i];
            }
            FwhtButterflyInplace(scratch, headDim);
            double scale = InvSqrtPow2(headDim);
            for (int i = 0; i < headDim; i++) {
                scratch[i] *= scale;
                if (!IsFiniteF64(scratch[i])) return KvqStatus.ErrOverflow;
            }
            return KvqStatus.Ok;
        }

        static KvqStatus ValidateQ8_0Array(KvqBlockQ8_0[] blocks, int start, int count)
        {
            if (blocks == null) return KvqStatus.ErrNullPtr;
            if (start < 0 || count < 0 || blocks.Length - start < count) return KvqStatus.ErrShapeMismatch;
            for (int i = 0; i < count; i++) {
                var blk = blocks[start + i];
                if (blk.Qs == null || blk.Qs.Length != QuantBlockSize) return KvqStatus.ErrShapeMismatch;
                if (!Fp16IsFinite(blk.DF16)) return KvqStatus.ErrNonFinite;
            }
            return KvqStatus.Ok;
        }

        static KvqStatus ValidateQ4_0Array(KvqBlockQ4_0[] blocks, int start, int count)
        {
            if (blocks == null) return KvqStatus.ErrNullPtr;
            if (start < 0 || count < 0 || blocks.Length - start < count) return KvqStatus.ErrShapeMismatch;
            for (int i = 0; i < count; i++) {
                var blk = blocks[start + i];
                if (blk.Qs == null || blk.Qs.Length != QuantQ4PackedBytes) return KvqStatus.ErrShapeMismatch;
                if (!Fp16IsFinite(blk.DF16)) return KvqStatus.ErrNonFinite;
            }
            return KvqStatus.Ok;
        }

        internal static KvqStatus QuantizeQ8_0(
            float[] src,
            int headDim,
            KvqBlockQ8_0[] dstBlocks,
            int dstOffset = 0)
        {
            if (src == null || dstBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (src.Length < headDim || dstOffset < 0 || dstBlocks.Length - dstOffset < nBlocks)
                return KvqStatus.ErrBufTooSmall;
            for (int i = 0; i < headDim; i++) {
                if (!IsFiniteF32(src[i])) return KvqStatus.ErrNonFinite;
            }

            var buf = new double[headDim];
            for (int i = 0; i < headDim; i++) buf[i] = src[i];
            if (dstOffset == 0) return QuantizeQ8_0FromF64(buf, nBlocks, dstBlocks);

            var tmp = new KvqBlockQ8_0[nBlocks];
            rc = QuantizeQ8_0FromF64(buf, nBlocks, tmp);
            if (rc != KvqStatus.Ok) return rc;
            Array.Copy(tmp, 0, dstBlocks, dstOffset, nBlocks);
            return KvqStatus.Ok;
        }

        internal static KvqStatus QuantizeQ8_0Had(
            float[] src,
            int headDim,
            sbyte[] rhtSigns,
            KvqBlockQ8_0[] dstBlocks,
            double[] scratch,
            int dstOffset = 0)
        {
            if (dstBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (dstOffset < 0 || dstBlocks.Length - dstOffset < nBlocks)
                return KvqStatus.ErrBufTooSmall;
            rc = PrepareRhtScratch(src, headDim, rhtSigns, scratch);
            if (rc != KvqStatus.Ok) return rc;

            if (dstOffset == 0) return QuantizeQ8_0FromF64(scratch, nBlocks, dstBlocks);
            var tmp = new KvqBlockQ8_0[nBlocks];
            rc = QuantizeQ8_0FromF64(scratch, nBlocks, tmp);
            if (rc != KvqStatus.Ok) return rc;
            Array.Copy(tmp, 0, dstBlocks, dstOffset, nBlocks);
            return KvqStatus.Ok;
        }

        internal static KvqStatus DequantizeQ8_0(
            KvqBlockQ8_0[] srcBlocks,
            int headDim,
            int srcBlockCount,
            float[] dst,
            int srcOffset = 0)
        {
            if (srcBlocks == null || dst == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (srcBlockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (dst.Length < headDim) return KvqStatus.ErrBufTooSmall;
            rc = ValidateQ8_0Array(srcBlocks, srcOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            for (int b = 0; b < nBlocks; b++) {
                var blk = srcBlocks[srcOffset + b];
                double d = Fp16ToFp32(blk.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantBlockSize; j++) {
                    dst[baseIdx + j] = (float)(d * blk.Qs[j]);
                }
            }
            return KvqStatus.Ok;
        }

        internal static KvqStatus DequantizeQ8_0Had(
            KvqBlockQ8_0[] srcBlocks,
            int headDim,
            int srcBlockCount,
            sbyte[] rhtSigns,
            float[] dst,
            double[] scratch,
            int srcOffset = 0)
        {
            if (srcBlocks == null || dst == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (srcBlockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (dst.Length < headDim || scratch.Length < headDim) return KvqStatus.ErrBufTooSmall;
            rc = ValidateSigns(rhtSigns, headDim);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ8_0Array(srcBlocks, srcOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            for (int b = 0; b < nBlocks; b++) {
                var blk = srcBlocks[srcOffset + b];
                double d = Fp16ToFp32(blk.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantBlockSize; j++) {
                    scratch[baseIdx + j] = d * blk.Qs[j];
                }
            }
            FwhtButterflyInplace(scratch, headDim);
            double scale = InvSqrtPow2(headDim);
            for (int i = 0; i < headDim; i++) {
                double v = scratch[i] * scale;
                if (rhtSigns != null) v *= rhtSigns[i];
                scratch[i] = v;
                if (!IsFiniteF32((float)v)) return KvqStatus.ErrOverflow;
            }
            for (int i = 0; i < headDim; i++) dst[i] = (float)scratch[i];
            return KvqStatus.Ok;
        }

        internal static KvqStatus QuantizeQ4_0Raw(
            float[] src,
            int headDim,
            KvqBlockQ4_0[] dstBlocks,
            int dstOffset = 0)
        {
            if (src == null || dstBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (src.Length < headDim || dstOffset < 0 || dstBlocks.Length - dstOffset < nBlocks)
                return KvqStatus.ErrBufTooSmall;
            for (int i = 0; i < headDim; i++) {
                if (!IsFiniteF32(src[i])) return KvqStatus.ErrNonFinite;
            }

            var buf = new double[headDim];
            for (int i = 0; i < headDim; i++) buf[i] = src[i];
            if (dstOffset == 0) return QuantizeQ4_0FromF64(buf, nBlocks, dstBlocks);

            var tmp = new KvqBlockQ4_0[nBlocks];
            rc = QuantizeQ4_0FromF64(buf, nBlocks, tmp);
            if (rc != KvqStatus.Ok) return rc;
            Array.Copy(tmp, 0, dstBlocks, dstOffset, nBlocks);
            return KvqStatus.Ok;
        }

        internal static KvqStatus QuantizeQ4_0Had(
            float[] src,
            int headDim,
            sbyte[] rhtSigns,
            KvqBlockQ4_0[] dstBlocks,
            double[] scratch,
            int dstOffset = 0)
        {
            if (dstBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (dstOffset < 0 || dstBlocks.Length - dstOffset < nBlocks)
                return KvqStatus.ErrBufTooSmall;
            rc = PrepareRhtScratch(src, headDim, rhtSigns, scratch);
            if (rc != KvqStatus.Ok) return rc;

            if (dstOffset == 0) return QuantizeQ4_0FromF64(scratch, nBlocks, dstBlocks);
            var tmp = new KvqBlockQ4_0[nBlocks];
            rc = QuantizeQ4_0FromF64(scratch, nBlocks, tmp);
            if (rc != KvqStatus.Ok) return rc;
            Array.Copy(tmp, 0, dstBlocks, dstOffset, nBlocks);
            return KvqStatus.Ok;
        }

        internal static KvqStatus DequantizeQ4_0Raw(
            KvqBlockQ4_0[] srcBlocks,
            int headDim,
            int srcBlockCount,
            float[] dst,
            int srcOffset = 0)
        {
            if (srcBlocks == null || dst == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (srcBlockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (dst.Length < headDim) return KvqStatus.ErrBufTooSmall;
            rc = ValidateQ4_0Array(srcBlocks, srcOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            for (int b = 0; b < nBlocks; b++) {
                var blk = srcBlocks[srcOffset + b];
                double d = Fp16ToFp32(blk.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantQ4PackedBytes; j++) {
                    byte bt = blk.Qs[j];
                    int q0 = (bt & 0x0F) - 8;
                    int q1 = (bt >> 4) - 8;
                    dst[baseIdx + j] = (float)(d * q0);
                    dst[baseIdx + j + QuantQ4PackedBytes] = (float)(d * q1);
                }
            }
            return KvqStatus.Ok;
        }

        internal static KvqStatus DequantizeQ4_0Had(
            KvqBlockQ4_0[] srcBlocks,
            int headDim,
            int srcBlockCount,
            sbyte[] rhtSigns,
            float[] dst,
            double[] scratch,
            int srcOffset = 0)
        {
            if (srcBlocks == null || dst == null || scratch == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (srcBlockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (dst.Length < headDim || scratch.Length < headDim) return KvqStatus.ErrBufTooSmall;
            rc = ValidateSigns(rhtSigns, headDim);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ4_0Array(srcBlocks, srcOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            for (int b = 0; b < nBlocks; b++) {
                var blk = srcBlocks[srcOffset + b];
                double d = Fp16ToFp32(blk.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantQ4PackedBytes; j++) {
                    byte bt = blk.Qs[j];
                    int q0 = (bt & 0x0F) - 8;
                    int q1 = (bt >> 4) - 8;
                    scratch[baseIdx + j] = d * q0;
                    scratch[baseIdx + j + QuantQ4PackedBytes] = d * q1;
                }
            }
            FwhtButterflyInplace(scratch, headDim);
            double scale = InvSqrtPow2(headDim);
            for (int i = 0; i < headDim; i++) {
                double v = scratch[i] * scale;
                if (rhtSigns != null) v *= rhtSigns[i];
                scratch[i] = v;
                if (!IsFiniteF32((float)v)) return KvqStatus.ErrOverflow;
            }
            for (int i = 0; i < headDim; i++) dst[i] = (float)scratch[i];
            return KvqStatus.Ok;
        }

        // =====================================================================
        // Dot-Product Scorers (Exact Integer Block Accumulation + FP64 Scaling)
        // =====================================================================
        internal static KvqStatus DotQ8K8(
            KvqBlockQ8_0[] qBlocks,
            KvqBlockQ8_0[] kBlocks,
            int headDim,
            int blockCount,
            ref float outDot,
            int qOffset = 0,
            int kOffset = 0)
        {
            if (qBlocks == null || kBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (blockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            rc = ValidateQ8_0Array(qBlocks, qOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ8_0Array(kBlocks, kOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            double sum = 0.0;
            for (int b = 0; b < nBlocks; b++) {
                var qb = qBlocks[qOffset + b];
                var kb = kBlocks[kOffset + b];
                int acc = 0;
                double dq = Fp16ToFp32(qb.DF16);
                double dk = Fp16ToFp32(kb.DF16);
                for (int j = 0; j < QuantBlockSize; j++) {
                    acc += qb.Qs[j] * kb.Qs[j];
                }
                sum += (dq * dk) * acc;
            }
            float outV = (float)sum;
            if (!IsFiniteF32(outV)) return KvqStatus.ErrOverflow;
            outDot = outV;
            return KvqStatus.Ok;
        }

        internal static KvqStatus DotF32K8(
            float[] qVec,
            KvqBlockQ8_0[] kBlocks,
            int headDim,
            int blockCount,
            ref float outDot,
            int kOffset = 0)
        {
            if (qVec == null || kBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (blockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (qVec.Length < headDim) return KvqStatus.ErrBufTooSmall;
            for (int i = 0; i < headDim; i++) {
                if (!IsFiniteF32(qVec[i])) return KvqStatus.ErrNonFinite;
            }
            rc = ValidateQ8_0Array(kBlocks, kOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            double sum = 0.0;
            for (int b = 0; b < nBlocks; b++) {
                var kb = kBlocks[kOffset + b];
                double bsum = 0.0;
                double dk = Fp16ToFp32(kb.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantBlockSize; j++) {
                    bsum += (double)qVec[baseIdx + j] * kb.Qs[j];
                }
                sum += dk * bsum;
            }
            float outV = (float)sum;
            if (!IsFiniteF32(outV)) return KvqStatus.ErrOverflow;
            outDot = outV;
            return KvqStatus.Ok;
        }

        internal static KvqStatus DotQ4K4(
            KvqBlockQ4_0[] qBlocks,
            KvqBlockQ4_0[] kBlocks,
            int headDim,
            int blockCount,
            ref float outDot,
            int qOffset = 0,
            int kOffset = 0)
        {
            if (qBlocks == null || kBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (blockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            rc = ValidateQ4_0Array(qBlocks, qOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ4_0Array(kBlocks, kOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            double sum = 0.0;
            for (int b = 0; b < nBlocks; b++) {
                var qb = qBlocks[qOffset + b];
                var kb = kBlocks[kOffset + b];
                int acc = 0;
                double dq = Fp16ToFp32(qb.DF16);
                double dk = Fp16ToFp32(kb.DF16);
                for (int j = 0; j < QuantQ4PackedBytes; j++) {
                    byte qbt = qb.Qs[j];
                    byte kbt = kb.Qs[j];
                    int q0 = (qbt & 0x0F) - 8;
                    int q1 = (qbt >> 4) - 8;
                    int k0 = (kbt & 0x0F) - 8;
                    int k1 = (kbt >> 4) - 8;
                    acc += q0 * k0 + q1 * k1;
                }
                sum += (dq * dk) * acc;
            }
            float outV = (float)sum;
            if (!IsFiniteF32(outV)) return KvqStatus.ErrOverflow;
            outDot = outV;
            return KvqStatus.Ok;
        }

        internal static KvqStatus DotF32K4(
            float[] qVec,
            KvqBlockQ4_0[] kBlocks,
            int headDim,
            int blockCount,
            ref float outDot,
            int kOffset = 0)
        {
            if (qVec == null || kBlocks == null) return KvqStatus.ErrNullPtr;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;
            int nBlocks = headDim / QuantBlockSize;
            if (blockCount != nBlocks) return KvqStatus.ErrShapeMismatch;
            if (qVec.Length < headDim) return KvqStatus.ErrBufTooSmall;
            for (int i = 0; i < headDim; i++) {
                if (!IsFiniteF32(qVec[i])) return KvqStatus.ErrNonFinite;
            }
            rc = ValidateQ4_0Array(kBlocks, kOffset, nBlocks);
            if (rc != KvqStatus.Ok) return rc;

            double sum = 0.0;
            for (int b = 0; b < nBlocks; b++) {
                var kb = kBlocks[kOffset + b];
                double bsum = 0.0;
                double dk = Fp16ToFp32(kb.DF16);
                int baseIdx = b * QuantBlockSize;
                for (int j = 0; j < QuantQ4PackedBytes; j++) {
                    byte kbt = kb.Qs[j];
                    int k0 = (kbt & 0x0F) - 8;
                    int k1 = (kbt >> 4) - 8;
                    bsum += (double)qVec[baseIdx + j] * k0;
                    bsum += (double)qVec[baseIdx + j + QuantQ4PackedBytes] * k1;
                }
                sum += dk * bsum;
            }
            float outV = (float)sum;
            if (!IsFiniteF32(outV)) return KvqStatus.ErrOverflow;
            outDot = outV;
            return KvqStatus.Ok;
        }

        // =====================================================================
        // Multi-Head MQA/GQA Page Scorers
        // =====================================================================
        static KvqStatus ValidateScorerShape(
            int numQHeads,
            int numPages,
            int numKvHeads,
            int headDim,
            int outScoresLen,
            out int nBlocks,
            out int totalQBlocks,
            out int totalKBlocks)
        {
            nBlocks = 0;
            totalQBlocks = 0;
            totalKBlocks = 0;
            if (numQHeads <= 0 || numKvHeads <= 0 || numPages <= 0) return KvqStatus.ErrInvalidArg;
            if ((numQHeads % numKvHeads) != 0) return KvqStatus.ErrShapeMismatch;
            if ((uint)numPages > MaxPages) return KvqStatus.ErrOverflow;
            KvqStatus rc = ValidateQuantHeadDim(headDim);
            if (rc != KvqStatus.Ok) return rc;

            nBlocks = headDim / QuantBlockSize;
            long qLong, tmpLong, kLong;
            if (MulOverflowInt(numQHeads, nBlocks, out qLong) || qLong > int.MaxValue)
                return KvqStatus.ErrOverflow;
            if (MulOverflowInt(numPages, numKvHeads, out tmpLong) ||
                MulOverflowInt(tmpLong, nBlocks, out kLong) || kLong > int.MaxValue)
                return KvqStatus.ErrOverflow;
            if (outScoresLen < numPages) return KvqStatus.ErrBufTooSmall;

            totalQBlocks = (int)qLong;
            totalKBlocks = (int)kLong;
            return KvqStatus.Ok;
        }

        internal static KvqStatus ScorePagesQ8_0(
            KvqBlockQ8_0[] qHeads,
            int numQHeads,
            KvqBlockQ8_0[] kPages,
            int numPages,
            int numKvHeads,
            int headDim,
            bool useRelu,
            float[] outScores)
        {
            if (qHeads == null || kPages == null || outScores == null) return KvqStatus.ErrNullPtr;
            int nBlocks, totalQBlocks, totalKBlocks;
            KvqStatus rc = ValidateScorerShape(
                numQHeads, numPages, numKvHeads, headDim, outScores.Length,
                out nBlocks, out totalQBlocks, out totalKBlocks);
            if (rc != KvqStatus.Ok) return rc;

            rc = ValidateQ8_0Array(qHeads, 0, totalQBlocks);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ8_0Array(kPages, 0, totalKBlocks);
            if (rc != KvqStatus.Ok) return rc;

            int group = numQHeads / numKvHeads;
            double invSqrtD = InvSqrtPow2(headDim);
            var temp = new float[numPages];

            // Compute & validate all finite float32 scores before mutating outScores.
            for (int p = 0; p < numPages; p++) {
                double pageScore = 0.0;
                for (int h = 0; h < numQHeads; h++) {
                    int kvh = h / group;
                    int qBase = h * nBlocks;
                    int kBase = (p * numKvHeads + kvh) * nBlocks;
                    double dot = 0.0;
                    for (int b = 0; b < nBlocks; b++) {
                        var qb = qHeads[qBase + b];
                        var kb = kPages[kBase + b];
                        int acc = 0;
                        double dq = Fp16ToFp32(qb.DF16);
                        double dk = Fp16ToFp32(kb.DF16);
                        for (int j = 0; j < QuantBlockSize; j++) {
                            acc += qb.Qs[j] * kb.Qs[j];
                        }
                        dot += (dq * dk) * acc;
                    }
                    dot *= invSqrtD;
                    if (useRelu && dot < 0.0) dot = 0.0;
                    pageScore += dot;
                }
                float fv = (float)pageScore;
                if (!IsFiniteF32(fv)) return KvqStatus.ErrOverflow;
                temp[p] = fv;
            }

            Array.Copy(temp, 0, outScores, 0, numPages);
            return KvqStatus.Ok;
        }

        internal static KvqStatus ScorePagesQ4_0(
            KvqBlockQ4_0[] qHeads,
            int numQHeads,
            KvqBlockQ4_0[] kPages,
            int numPages,
            int numKvHeads,
            int headDim,
            bool useRelu,
            float[] outScores)
        {
            if (qHeads == null || kPages == null || outScores == null) return KvqStatus.ErrNullPtr;
            int nBlocks, totalQBlocks, totalKBlocks;
            KvqStatus rc = ValidateScorerShape(
                numQHeads, numPages, numKvHeads, headDim, outScores.Length,
                out nBlocks, out totalQBlocks, out totalKBlocks);
            if (rc != KvqStatus.Ok) return rc;

            rc = ValidateQ4_0Array(qHeads, 0, totalQBlocks);
            if (rc != KvqStatus.Ok) return rc;
            rc = ValidateQ4_0Array(kPages, 0, totalKBlocks);
            if (rc != KvqStatus.Ok) return rc;

            int group = numQHeads / numKvHeads;
            double invSqrtD = InvSqrtPow2(headDim);
            var temp = new float[numPages];

            for (int p = 0; p < numPages; p++) {
                double pageScore = 0.0;
                for (int h = 0; h < numQHeads; h++) {
                    int kvh = h / group;
                    int qBase = h * nBlocks;
                    int kBase = (p * numKvHeads + kvh) * nBlocks;
                    double dot = 0.0;
                    for (int b = 0; b < nBlocks; b++) {
                        var qb = qHeads[qBase + b];
                        var kb = kPages[kBase + b];
                        int acc = 0;
                        double dq = Fp16ToFp32(qb.DF16);
                        double dk = Fp16ToFp32(kb.DF16);
                        for (int j = 0; j < QuantQ4PackedBytes; j++) {
                            byte qbt = qb.Qs[j];
                            byte kbt = kb.Qs[j];
                            int q0 = (qbt & 0x0F) - 8;
                            int q1 = (qbt >> 4) - 8;
                            int k0 = (kbt & 0x0F) - 8;
                            int k1 = (kbt >> 4) - 8;
                            acc += q0 * k0 + q1 * k1;
                        }
                        dot += (dq * dk) * acc;
                    }
                    dot *= invSqrtD;
                    if (useRelu && dot < 0.0) dot = 0.0;
                    pageScore += dot;
                }
                float fv = (float)pageScore;
                if (!IsFiniteF32(fv)) return KvqStatus.ErrOverflow;
                temp[p] = fv;
            }

            Array.Copy(temp, 0, outScores, 0, numPages);
            return KvqStatus.Ok;
        }

        // =====================================================================
        // ABA / Generation-Tagged Deterministic Top-K Sparse Page Selector
        // =====================================================================
        static bool PageWorse(float[] scores, uint idA, uint idB)
        {
            uint ka = CanonicalFloatKey(scores[idA]);
            uint kb = CanonicalFloatKey(scores[idB]);
            if (ka != kb) return ka < kb;
            // Ascending page_id wins ties, so larger page_id is strictly worse.
            return idA > idB;
        }

        static void MinHeapSiftUp(uint[] heap, int idx, float[] scores)
        {
            while (idx > 0) {
                int parent = (idx - 1) / 2;
                if (PageWorse(scores, heap[idx], heap[parent])) {
                    uint tmp = heap[idx];
                    heap[idx] = heap[parent];
                    heap[parent] = tmp;
                    idx = parent;
                } else {
                    break;
                }
            }
        }

        static void MinHeapSiftDown(uint[] heap, int size, int idx, float[] scores)
        {
            for (;;) {
                int left = 2 * idx + 1;
                int right = left + 1;
                int worst = idx;
                if (left < size && PageWorse(scores, heap[left], heap[worst])) worst = left;
                if (right < size && PageWorse(scores, heap[right], heap[worst])) worst = right;
                if (worst == idx) break;
                uint tmp = heap[idx];
                heap[idx] = heap[worst];
                heap[worst] = tmp;
                idx = worst;
            }
        }

        static void IdMaxHeapSiftDown(uint[] arr, int size, int idx)
        {
            for (;;) {
                int left = 2 * idx + 1;
                int right = left + 1;
                int largest = idx;
                if (left < size && arr[left] > arr[largest]) largest = left;
                if (right < size && arr[right] > arr[largest]) largest = right;
                if (largest == idx) break;
                uint tmp = arr[idx];
                arr[idx] = arr[largest];
                arr[largest] = tmp;
                idx = largest;
            }
        }

        static void HeapSortAscId(uint[] arr, int n)
        {
            if (n <= 1) return;
            for (int i = n / 2 - 1; i >= 0; i--) {
                IdMaxHeapSiftDown(arr, n, i);
            }
            for (int i = n - 1; i > 0; i--) {
                uint tmp = arr[0];
                arr[0] = arr[i];
                arr[i] = tmp;
                IdMaxHeapSiftDown(arr, i, 0);
            }
        }

        static void HeapSortScoreDesc(uint[] arr, int n, float[] scores)
        {
            if (n <= 1) return;
            for (int i = n / 2 - 1; i >= 0; i--) {
                MinHeapSiftDown(arr, n, i, scores);
            }
            for (int i = n - 1; i > 0; i--) {
                uint tmp = arr[0];
                arr[0] = arr[i];
                arr[i] = tmp;
                MinHeapSiftDown(arr, i, 0, scores);
            }
        }

        internal static KvqStatus SelectTopKPages(
            in KvqIndexTag tableTag,
            in KvqIndexTag expectedTag,
            float[] scores,
            int scoresCount,
            uint kOlder,
            KvqSelectOrder order,
            uint[] outPageIds,
            float[] outScores,
            ref KvqSelectMeta outMeta,
            uint[] scratchIds)
        {
            if (scores == null || outPageIds == null) return KvqStatus.ErrNullPtr;
            if (order != KvqSelectOrder.AscPageId && order != KvqSelectOrder.ScoreDescThenPinned)
                return KvqStatus.ErrBadOrder;

            // Fail-closed generation / ABA / layer / shape tag checks.
            if (tableTag.Generation != expectedTag.Generation) return KvqStatus.ErrStaleGeneration;
            if (tableTag.AbaTag != expectedTag.AbaTag) return KvqStatus.ErrAbaMismatch;
            if (tableTag.LayerId != expectedTag.LayerId) return KvqStatus.ErrLayerMismatch;
            if (tableTag.CtxLen != expectedTag.CtxLen ||
                tableTag.PageSize != expectedTag.PageSize ||
                tableTag.NumPages != expectedTag.NumPages ||
                tableTag.PRecentTokens != expectedTag.PRecentTokens) {
                return KvqStatus.ErrShapeMismatch;
            }

            var pin = default(KvqPinRange);
            KvqStatus rc = ComputePinRange(tableTag.CtxLen, tableTag.PageSize, tableTag.PRecentTokens, ref pin);
            if (rc != KvqStatus.Ok) return rc;
            if (tableTag.NumPages != pin.TotalPages || scoresCount != (int)pin.TotalPages || scores.Length < scoresCount)
                return KvqStatus.ErrShapeMismatch;
            if (kOlder > pin.OlderCount) return KvqStatus.ErrKOutOfBounds;

            uint totalSelected = pin.PinnedCount + kOlder;
            if ((uint)outPageIds.Length < totalSelected) return KvqStatus.ErrBufTooSmall;
            if (outScores != null && (uint)outScores.Length < totalSelected) return KvqStatus.ErrBufTooSmall;
            if (kOlder > 0u) {
                if (scratchIds == null) return KvqStatus.ErrNullPtr;
                if ((uint)scratchIds.Length < kOlder) return KvqStatus.ErrBufTooSmall;
                if (ReferenceEquals(scratchIds, outPageIds)) return KvqStatus.ErrAliasScratch;
            }

            // Validate EVERY score (including pinned tail) is finite before mutating scratch or outputs.
            for (int p = 0; p < (int)pin.TotalPages; p++) {
                if (!IsFiniteF32(scores[p])) return KvqStatus.ErrNonFinite;
            }

            // Step 1: bounded min-heap over older pages [0, pin.OlderCount).
            if (kOlder > 0u) {
                int kInt = (int)kOlder;
                for (uint p = 0u; p < kOlder; p++) {
                    scratchIds[p] = p;
                    MinHeapSiftUp(scratchIds, (int)p, scores);
                }
                for (uint p = kOlder; p < pin.OlderCount; p++) {
                    if (PageWorse(scores, scratchIds[0], p)) {
                        scratchIds[0] = p;
                        MinHeapSiftDown(scratchIds, kInt, 0, scores);
                    }
                }
                if (order == KvqSelectOrder.AscPageId) {
                    HeapSortAscId(scratchIds, kInt);
                } else {
                    HeapSortScoreDesc(scratchIds, kInt, scores);
                }
                for (int i = 0; i < kInt; i++) {
                    outPageIds[i] = scratchIds[i];
                }
            }

            // Step 2: unconditionally append ALL pinned P_recent tail pages ascending.
            for (uint p = 0u; p < pin.PinnedCount; p++) {
                outPageIds[kOlder + p] = pin.FirstPinnedPage + p;
            }
            if (outScores != null) {
                for (uint i = 0u; i < totalSelected; i++) {
                    outScores[i] = scores[outPageIds[i]];
                }
            }

            outMeta = new KvqSelectMeta {
                TotalSelected = totalSelected,
                OlderSelected = kOlder,
                PinnedCount = pin.PinnedCount,
                FirstPinnedPage = pin.FirstPinnedPage,
                SplitKRequired = totalSelected > SplitKBlockThreshold
            };
            return KvqStatus.Ok;
        }

        internal static KvqStatus RunGatedTopK(
            in KvqGateConfig gateCfg,
            in KvqIndexTag tableTag,
            in KvqIndexTag expectedTag,
            float[] scores,
            int scoresCount,
            uint kOlder,
            KvqSelectOrder order,
            ref KvqGateDecision outDecision,
            uint[] outPageIds,
            float[] outScores,
            ref KvqSelectMeta outMeta,
            uint[] scratchIds)
        {
            var dec = default(KvqGateDecision);
            KvqStatus rc = EvaluateGate(in gateCfg, ref dec);
            if (rc != KvqStatus.Ok) return rc;
            if (!dec.Enabled) return KvqStatus.ErrGateDisabled;
            if (gateCfg.CtxLen != tableTag.CtxLen || gateCfg.PRecentTokens != tableTag.PRecentTokens)
                return KvqStatus.ErrShapeMismatch;

            rc = SelectTopKPages(
                in tableTag, in expectedTag, scores, scoresCount, kOlder, order,
                outPageIds, outScores, ref outMeta, scratchIds);
            if (rc != KvqStatus.Ok) return rc;

            if (outMeta.SplitKRequired) dec.SplitKRequired = true;
            outDecision = dec;
            return KvqStatus.Ok;
        }
    }
}
