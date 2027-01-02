using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackV2Backend()
    {
        CheckTrackV2KvqsaLayoutAndScalarHelpers();
        CheckTrackV2KvqsaActivationGate();
        CheckTrackV2KvqsaPRecentPinEnforcement();
        CheckTrackV2KvqsaFwhtRhtAndPooling();
        CheckTrackV2KvqsaQuantPackingDotsAndScorers();
        CheckTrackV2KvqsaDeterministicTieBreaking();
        CheckTrackV2KvqsaFailClosedSentinels();
        CheckTrackV2WorkbenchFacadeIntegration();
    }

    static ulong V2SplitMix64(ref ulong state)
    {
        unchecked {
            ulong z = (state += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    static double V2Normal01(ref ulong state)
    {
        double u1 = ((V2SplitMix64(ref state) >> 11) + 0.5) * (1.0 / 9007199254740992.0);
        double u2 = ((V2SplitMix64(ref state) >> 11) + 0.5) * (1.0 / 9007199254740992.0);
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(6.28318530717958647692 * u2);
    }

    static double V2CosSimF64(double[] a, double[] b)
    {
        double dot = 0.0, na = 0.0, nb = 0.0;
        for (int i = 0; i < a.Length; i++) {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0.0 || nb == 0.0) return 0.0;
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    static void V2FillSentinel(uint[] buf)
    {
        for (int i = 0; i < buf.Length; i++) buf[i] = 0xA5A5A5A5u;
    }

    static bool V2IsSentinel(uint[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i] != 0xA5A5A5A5u) return false;
        }
        return true;
    }

    static void V2FillSentinel(float[] buf)
    {
        float s = K15KvqsaRoutingService.BitsToF32(0xA5A5A5A5u);
        for (int i = 0; i < buf.Length; i++) buf[i] = s;
    }

    static bool V2IsSentinel(float[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (K15KvqsaRoutingService.F32ToBits(buf[i]) != 0xA5A5A5A5u) return false;
        }
        return true;
    }

    static void V2FillSentinel(KvqBlockQ8_0[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            buf[i] = new KvqBlockQ8_0 { DF16 = 0xA5A5, Qs = null };
        }
    }

    static bool V2IsSentinel(KvqBlockQ8_0[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i].DF16 != 0xA5A5 || buf[i].Qs != null) return false;
        }
        return true;
    }

    static void V2FillSentinel(KvqBlockQ4_0[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            buf[i] = new KvqBlockQ4_0 { DF16 = 0xA5A5, Qs = null };
        }
    }

    static bool V2IsSentinel(KvqBlockQ4_0[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i].DF16 != 0xA5A5 || buf[i].Qs != null) return false;
        }
        return true;
    }

    static void CheckTrackV2KvqsaLayoutAndScalarHelpers()
    {
        Check(K15KvqsaRoutingService.CanonicalMethodName == "KVQSA", "V2 K15 canonical method name is KVQSA");
        Check(K15KvqsaRoutingService.PaperArxivId == "arXiv:2612.38596v1", "V2 K15 cites arXiv:2612.38596v1");
        Check(K15KvqsaRoutingService.Q8_0BlockBytes == 34 && KvqBlockQ8_0.ByteSize == 34, "V2 K15 Q8_0 wire size is 34 bytes");
        Check(K15KvqsaRoutingService.Q4_0BlockBytes == 18 && KvqBlockQ4_0.ByteSize == 18, "V2 K15 Q4_0 wire size is 18 bytes");
        Check(K15KvqsaRoutingService.MinCtxLen == 131072u, "V2 K15 MinCtxLen is 128K");
        Check(K15KvqsaRoutingService.GpuOptInMinCtx == 1048576u, "V2 K15 GpuOptInMinCtx is 1M");
        Check(K15KvqsaRoutingService.PRecentMinTokens == 2048u && K15KvqsaRoutingService.PRecentMaxTokens == 4096u, "V2 K15 P_recent bounds [2048, 4096]");
        Check(K15KvqsaRoutingService.PoolFactorR == 4 && K15KvqsaRoutingService.SplitKBlockThreshold == 1024u, "V2 K15 r=4 and split-K=1024");

        // All status and gate reason strings match C99 oracle.
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.Ok) == "KVQ_OK", "V2 status OK");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrInvalidArg) == "KVQ_ERR_INVALID_ARG", "V2 status INVALID_ARG");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrNullPtr) == "KVQ_ERR_NULL_PTR", "V2 status NULL_PTR");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrInvalidPRecent) == "KVQ_ERR_INVALID_P_RECENT", "V2 status INVALID_P_RECENT");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrNotPow2) == "KVQ_ERR_NOT_POW2", "V2 status NOT_POW2");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrDimOutOfRange) == "KVQ_ERR_DIM_OUT_OF_RANGE", "V2 status DIM_OUT_OF_RANGE");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrNonFinite) == "KVQ_ERR_NON_FINITE", "V2 status NON_FINITE");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrOverflow) == "KVQ_ERR_OVERFLOW", "V2 status OVERFLOW");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrBufTooSmall) == "KVQ_ERR_BUF_TOO_SMALL", "V2 status BUF_TOO_SMALL");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrKOutOfBounds) == "KVQ_ERR_K_OUT_OF_BOUNDS", "V2 status K_OUT_OF_BOUNDS");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrStaleGeneration) == "KVQ_ERR_STALE_GENERATION", "V2 status STALE_GENERATION");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrAbaMismatch) == "KVQ_ERR_ABA_MISMATCH", "V2 status ABA_MISMATCH");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrLayerMismatch) == "KVQ_ERR_LAYER_MISMATCH", "V2 status LAYER_MISMATCH");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrShapeMismatch) == "KVQ_ERR_SHAPE_MISMATCH", "V2 status SHAPE_MISMATCH");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrBadSign) == "KVQ_ERR_BAD_SIGN", "V2 status BAD_SIGN");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrGateDisabled) == "KVQ_ERR_GATE_DISABLED", "V2 status GATE_DISABLED");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrBadOrder) == "KVQ_ERR_BAD_ORDER", "V2 status BAD_ORDER");
        Check(K15KvqsaRoutingService.StatusStr(KvqStatus.ErrAliasScratch) == "KVQ_ERR_ALIAS_SCRATCH", "V2 status ALIAS_SCRATCH");

        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OffCtxBelow128K) == "OFF_CTX_BELOW_128K", "V2 gate reason below 128K");
        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OffNonGlobal) == "OFF_NON_GLOBAL_LAYER", "V2 gate reason non-global");
        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OffNoHostKv) == "OFF_NO_HOST_KV", "V2 gate reason no host kv");
        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OffGpuKvBelow1M) == "OFF_GPU_KV_BELOW_1M", "V2 gate reason gpu below 1M");
        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OnHostKv) == "ON_HOST_KV", "V2 gate reason on host kv");
        Check(K15KvqsaRoutingService.GateReasonStr(KvqGateReason.OnGpuKv1MOptIn) == "ON_GPU_KV_1M_OPT_IN", "V2 gate reason gpu 1M opt-in");

        // SqrtF64 exactness vs Math.Sqrt including subnormals & huge doubles.
        double[] vals = {
            0.0, 1e-320, 1e-308, 1e-100, 1e-7, 0.25, 0.5, 0.75, 1.0, 1.5, 2.0,
            3.0, 7.0, 16.0, 128.0, 256.0, 1e50, 1e200, double.MaxValue * 0.25
        };
        bool sqrtOk = true;
        for (int i = 0; i < vals.Length; i++) {
            double got = K15KvqsaRoutingService.SqrtF64(vals[i]);
            double refV = Math.Sqrt(vals[i]);
            double rel = refV == 0.0 ? Math.Abs(got) : Math.Abs(got - refV) / refV;
            if (rel > 1e-14) { sqrtOk = false; break; }
        }
        Check(sqrtOk, "V2 K15 SqrtF64 matches Math.Sqrt to <= 1e-14 rel across subnormal..DBL_MAX/4");
        Check(K15KvqsaRoutingService.SqrtF64(-1.0) == 0.0 && K15KvqsaRoutingService.SqrtF64(double.NaN) == 0.0 &&
              K15KvqsaRoutingService.SqrtF64(double.PositiveInfinity) == 0.0,
              "V2 K15 SqrtF64 returns 0.0 for negative/NaN/Inf");

        // Binary16 encode/decode parity with C99.
        Check(K15KvqsaRoutingService.Fp32ToFp16(0.0f) == 0x0000, "V2 fp16 +0");
        Check(K15KvqsaRoutingService.Fp32ToFp16(-0.0f) == 0x8000, "V2 fp16 -0");
        Check(K15KvqsaRoutingService.Fp16ToFp32(K15KvqsaRoutingService.Fp32ToFp16(1.0f)) == 1.0f, "V2 fp16 1.0");
        Check(K15KvqsaRoutingService.Fp16ToFp32(K15KvqsaRoutingService.Fp32ToFp16(-65504.0f)) == -65504.0f, "V2 fp16 -max");
        Check(!K15KvqsaRoutingService.Fp16IsFinite(K15KvqsaRoutingService.Fp32ToFp16(70000.0f)), "V2 fp16 overflow -> Inf");
        Check(!K15KvqsaRoutingService.Fp16IsFinite(0x7E00), "V2 fp16 NaN non-finite");
        Check(Math.Abs((double)K15KvqsaRoutingService.Fp16ToFp32(0x0001) - 5.9604644775390625e-8) < 1e-14, "V2 fp16 min subnormal exact");
        Check(K15KvqsaRoutingService.Fp16IsFinite(K15KvqsaRoutingService.Fp32ToFp16(0.5f)), "V2 fp16 0.5 finite");
        Check(K15KvqsaRoutingService.Fp32ToFp16(float.PositiveInfinity) == 0x7C00, "V2 fp16 encodes +Inf");
        Check(K15KvqsaRoutingService.Fp32ToFp16(float.NegativeInfinity) == 0xFC00, "V2 fp16 encodes -Inf");
        Check(K15KvqsaRoutingService.Fp32ToFp16(K15KvqsaRoutingService.BitsToF32(0x7FC00000u)) == 0x7E00,
              "V2 fp16 encodes positive qNaN to 0x7E00");
        ushort nanF16 = K15KvqsaRoutingService.Fp32ToFp16(float.NaN);
        Check((nanF16 & 0x7FFFu) == 0x7E00u && !K15KvqsaRoutingService.Fp16IsFinite(nanF16),
              "V2 fp16 encodes float.NaN to non-finite quiet NaN preserving sign bit");
        Check(float.IsNaN(K15KvqsaRoutingService.Fp16ToFp32(0x7E00)), "V2 fp16 decodes qNaN to float NaN");
        Check(float.IsPositiveInfinity(K15KvqsaRoutingService.Fp16ToFp32(0x7C00)), "V2 fp16 decodes +Inf");
        Check(float.IsNegativeInfinity(K15KvqsaRoutingService.Fp16ToFp32(0xFC00)), "V2 fp16 decodes -Inf");
        Check(K15KvqsaRoutingService.Fp16ToFp32(0x0000) == 0.0f &&
              K15KvqsaRoutingService.F32ToBits(K15KvqsaRoutingService.Fp16ToFp32(0x8000)) == 0x80000000u,
              "V2 fp16 preserves +0.0f and -0.0f sign bit");

        // Wire round-trip Q8_0 (34 B) and Q4_0 (18 B).
        var q8 = KvqBlockQ8_0.CreateZero();
        q8.DF16 = K15KvqsaRoutingService.Fp32ToFp16(-0.125f);
        for (int j = 0; j < 32; j++) q8.Qs[j] = (sbyte)(j * 4 - 64);
        byte[] q8Wire = q8.ToBytes();
        var q8Rt = KvqBlockQ8_0.FromBytes(q8Wire, 0);
        Check(q8Wire.Length == 34 && q8Rt.DF16 == q8.DF16 && q8Rt.Qs.SequenceEqual(q8.Qs), "V2 Q8_0 34-byte wire round-trip exact");

        var q4 = KvqBlockQ4_0.CreateZero();
        q4.DF16 = K15KvqsaRoutingService.Fp32ToFp16(0.25f);
        for (int j = 0; j < 16; j++) q4.Qs[j] = (byte)((j & 0x0F) | (((15 - j) & 0x0F) << 4));
        byte[] q4Wire = q4.ToBytes();
        var q4Rt = KvqBlockQ4_0.FromBytes(q4Wire, 0);
        Check(q4Wire.Length == 18 && q4Rt.DF16 == q4.DF16 && q4Rt.Qs.SequenceEqual(q4.Qs), "V2 Q4_0 18-byte wire round-trip exact");

        // CanonicalFloatKey order bijection & -0.0f == +0.0f.
        Check(K15KvqsaRoutingService.CanonicalFloatKey(-0.0f) == 0x80000000u &&
              K15KvqsaRoutingService.CanonicalFloatKey(0.0f) == 0x80000000u,
              "V2 CanonicalFloatKey canonicalizes -0.0f == +0.0f");
        float[] ordered = { -float.MaxValue, -100.0f, -1.0f, -float.Epsilon, 0.0f, float.Epsilon, 1.0f, 100.0f, float.MaxValue };
        bool mono = true;
        for (int i = 1; i < ordered.Length; i++) {
            if (K15KvqsaRoutingService.CanonicalFloatKey(ordered[i - 1]) >=
                K15KvqsaRoutingService.CanonicalFloatKey(ordered[i])) {
                mono = false;
                break;
            }
        }
        Check(mono, "V2 CanonicalFloatKey strictly preserves IEEE-754 order");
    }

    static void CheckTrackV2KvqsaActivationGate()
    {
        var cfg = new KvqGateConfig { SlotCount = 1u, PRecentTokens = 2048u };
        var dec = default(KvqGateDecision);

        // 32K single-slot strictly OFF even with flags forced on.
        cfg.CtxLen = 32768u;
        cfg.HostKvActive = false;
        cfg.GpuKv1mOptIn = false;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffCtxBelow128K,
              "V2 gate OFF at 32K single-slot");

        cfg.HostKvActive = true;
        cfg.DFlashActive = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffCtxBelow128K && !dec.DFlashLm4AcceptanceWarning,
              "V2 gate OFF at 32K even with HostKvActive=true and suppresses DFlash warning");

        cfg.HostKvActive = false;
        cfg.GpuKv1mOptIn = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffCtxBelow128K,
              "V2 gate OFF at 32K even with GpuKv1mOptIn=true");

        // 64K and 131071 strictly OFF.
        cfg.HostKvActive = true;
        cfg.GpuKv1mOptIn = false;
        cfg.CtxLen = 65536u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffCtxBelow128K, "V2 gate OFF at 64K");
        cfg.CtxLen = 131071u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffCtxBelow128K, "V2 gate OFF at 131071");

        // 128K Host-KV ON; without Host-KV OFF.
        cfg.CtxLen = 131072u;
        cfg.HostKvActive = false;
        cfg.DFlashActive = false;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffNoHostKv, "V2 gate OFF at 128K without Host-KV");

        cfg.HostKvActive = true;
        cfg.WorkingBlocks = 1024u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              dec.Enabled && dec.Reason == KvqGateReason.OnHostKv && !dec.SplitKRequired && !dec.DFlashLm4AcceptanceWarning,
              "V2 gate ON at 128K Host-KV with 1024 blocks -> no split-K");

        // DFlash / LM4 acceptance warning emitted honestly when enabled.
        cfg.DFlashActive = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              dec.Enabled && dec.DFlashLm4AcceptanceWarning && dec.WarningMessage != null &&
              dec.WarningMessage.Contains("-30%"),
              "V2 gate emits DFlash -30% acceptance warning when active");
        cfg.DFlashActive = false;
        cfg.Lm4Active = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              dec.Enabled && dec.DFlashLm4AcceptanceWarning && dec.WarningMessage.Contains("-30%"),
              "V2 gate emits LM4 -30% acceptance warning when active");
        cfg.Lm4Active = false;

        // Split-K threshold (> 1024).
        cfg.CtxLen = 524288u;
        cfg.WorkingBlocks = 1025u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              dec.Enabled && dec.SplitKRequired, "V2 gate emits SplitKRequired when WorkingBlocks == 1025");

        // 1M GPU-KV opt-in floor.
        cfg.HostKvActive = false;
        cfg.GpuKv1mOptIn = true;
        cfg.CtxLen = 131072u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffGpuKvBelow1M, "V2 gate OFF at 128K GPU opt-in");
        cfg.CtxLen = 1048575u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffGpuKvBelow1M, "V2 gate OFF at 1048575 GPU opt-in");
        cfg.CtxLen = 1048576u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              dec.Enabled && dec.Reason == KvqGateReason.OnGpuKv1MOptIn, "V2 gate ON at 1M GPU opt-in");
        cfg.GpuKv1mOptIn = false;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffNoHostKv, "V2 gate OFF at 1M GPU without opt-in");

        // Non-global layers strictly skipped.
        cfg.HostKvActive = true;
        cfg.IsSwaLayer = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffNonGlobal, "V2 gate skips SWA layer");
        cfg.IsSwaLayer = false;
        cfg.IsRecurrentLayer = true;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok &&
              !dec.Enabled && dec.Reason == KvqGateReason.OffNonGlobal, "V2 gate skips recurrent/GDN layer");
        cfg.IsRecurrentLayer = false;

        // SlotCount == 0 rejected leaving dec untouched.
        var badSlotCfg = cfg;
        badSlotCfg.SlotCount = 0u;
        var sentinelDec = new KvqGateDecision { Enabled = true, SplitKRequired = true, Reason = KvqGateReason.OnHostKv };
        Check(K15KvqsaRoutingService.EvaluateGate(in badSlotCfg, ref sentinelDec) == KvqStatus.ErrInvalidArg &&
              sentinelDec.Enabled && sentinelDec.SplitKRequired && sentinelDec.Reason == KvqGateReason.OnHostKv,
              "V2 gate rejects SlotCount=0 without mutating output decision");

        // Invalid P_recent rejected leaving dec untouched.
        uint[] badP = { 0u, 1u, 1024u, 2047u, 4097u, 8192u, 12288u };
        bool badPOk = true;
        for (int i = 0; i < badP.Length; i++) {
            cfg.PRecentTokens = badP[i];
            sentinelDec = new KvqGateDecision { Enabled = true, Reason = KvqGateReason.OnGpuKv1MOptIn };
            if (K15KvqsaRoutingService.EvaluateGate(in cfg, ref sentinelDec) != KvqStatus.ErrInvalidPRecent ||
                !sentinelDec.Enabled || sentinelDec.Reason != KvqGateReason.OnGpuKv1MOptIn) {
                badPOk = false;
                break;
            }
        }
        Check(badPOk, "V2 gate rejects all out-of-range P_recent values fail-closed without mutating output");

        // Boundary valid P_recent values 2048, 3072, 4096.
        cfg.PRecentTokens = 2048u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok, "V2 gate accepts P_recent=2048");
        cfg.PRecentTokens = 3072u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok, "V2 gate accepts P_recent=3072");
        cfg.PRecentTokens = 4096u;
        Check(K15KvqsaRoutingService.EvaluateGate(in cfg, ref dec) == KvqStatus.Ok, "V2 gate accepts P_recent=4096");

        // EvaluateGateResult public JSON serialization & warning fields.
        cfg.CtxLen = 131072u;
        cfg.SlotCount = 1u;
        cfg.HostKvActive = true;
        cfg.IsSwaLayer = false;
        cfg.IsRecurrentLayer = false;
        cfg.WorkingBlocks = 2048u;
        cfg.DFlashActive = true;
        cfg.PRecentTokens = 2048u;
        var eval = K15KvqsaRoutingService.EvaluateGateResult(in cfg);
        var evalJson = eval.ToPublicJsonObject() as IDictionary<string, object>;
        Check(eval.Status == KvqStatus.Ok && eval.StatusText == "KVQ_OK" && eval.ReasonText == "ON_HOST_KV",
              "V2 EvaluateGateResult exposes status and reason strings");
        Check(evalJson != null && (bool)evalJson["enabled"] && (bool)evalJson["split_k_required"] &&
              (bool)evalJson["dflash_lm4_acceptance_warning"],
              "V2 EvaluateGateResult.ToPublicJsonObject includes gate, split-K, and DFlash warning");
        var badEval = K15KvqsaRoutingService.EvaluateGateResult(new KvqGateConfig {
            CtxLen = 131072u, SlotCount = 1u, HostKvActive = true, PRecentTokens = 1024u
        });
        Check(badEval.Status == KvqStatus.ErrInvalidPRecent && badEval.ReasonText == "",
              "V2 EvaluateGateResult returns empty reason on validation error");
    }

    static void CheckTrackV2KvqsaPRecentPinEnforcement()
    {
        var pin = default(KvqPinRange);
        Check(K15KvqsaRoutingService.ComputePinRange(131072u, 64u, 2050u, ref pin) == KvqStatus.Ok &&
              pin.TotalPages == 2048u && pin.FirstPinnedPage == 2015u && pin.PinnedCount == 33u &&
              pin.PinnedCount * 64u >= 2050u,
              "V2 unaligned P_recent=2050 rounds FirstPinnedPage down to cover >= 2050 tokens");

        Check(K15KvqsaRoutingService.ComputePinRange(1024u, 64u, 2048u, ref pin) == KvqStatus.Ok &&
              pin.FirstPinnedPage == 0u && pin.PinnedCount == 16u && pin.OlderCount == 0u,
              "V2 short ctx < P_recent pins all 16 pages");

        Check(K15KvqsaRoutingService.ComputePinRange(131072u, 0u, 2048u, ref pin) == KvqStatus.ErrInvalidArg, "V2 pin rejects pageSize=0");
        Check(K15KvqsaRoutingService.ComputePinRange(0u, 64u, 2048u, ref pin) == KvqStatus.ErrInvalidArg, "V2 pin rejects ctxLen=0");
        Check(K15KvqsaRoutingService.ComputePinRange(131072u, 64u, 2047u, ref pin) == KvqStatus.ErrInvalidPRecent, "V2 pin rejects P_recent=2047");
        Check(K15KvqsaRoutingService.ComputePinRange(131072u, 64u, 4097u, ref pin) == KvqStatus.ErrInvalidPRecent, "V2 pin rejects P_recent=4097");
        Check(K15KvqsaRoutingService.ComputePinRange(K15KvqsaRoutingService.MaxPages + 1u, 1u, 2048u, ref pin) == KvqStatus.ErrOverflow,
              "V2 pin rejects > MaxPages overflow");

        // Pinned tail scored -100.0f survives unconditionally against +100.0f older pages.
        var tag = new KvqIndexTag {
            Generation = 42UL, AbaTag = 7u, LayerId = 3u, CtxLen = 4096u, PageSize = 64u, NumPages = 64u, PRecentTokens = 2048u
        };
        var scores = new float[64];
        for (int p = 0; p < 32; p++) scores[p] = 100.0f + p;
        for (int p = 32; p < 64; p++) scores[p] = -100.0f;
        var outIds = new uint[64];
        var outSc = new float[64];
        var scratch = new uint[64];
        var meta = default(KvqSelectMeta);

        Check(K15KvqsaRoutingService.SelectTopKPages(
            in tag, in tag, scores, 64, 4u, KvqSelectOrder.ScoreDescThenPinned,
            outIds, outSc, ref meta, scratch) == KvqStatus.Ok,
            "V2 select with -100 pinned tail succeeds");
        Check(meta.TotalSelected == 36u && meta.OlderSelected == 4u && meta.PinnedCount == 32u &&
              meta.FirstPinnedPage == 32u && !meta.SplitKRequired,
              "V2 select meta exact for 4 older + 32 pinned");
        Check(outIds[0] == 31u && outIds[1] == 30u && outIds[2] == 29u && outIds[3] == 28u,
              "V2 ScoreDescThenPinned ranks top 4 older descending");
        bool pinnedKept = true;
        for (uint p = 0; p < 32u; p++) {
            if (outIds[4 + p] != 32u + p || outSc[4 + p] != -100.0f) { pinnedKept = false; break; }
        }
        Check(pinnedKept, "V2 all 32 pinned tail pages retained unconditionally despite -100.0f score");

        // End-to-end RunGatedTopK: OFF at 32K (sentinel intact), ON at 128K Host-KV (1024 vs 1025 split-K).
        const int N128 = 32768; // 131072 / 4
        var s128 = new float[N128];
        for (int p = 0; p < N128; p++) s128[p] = p >= (N128 - 512) ? -100.0f : (p % 97);
        var t128 = new KvqIndexTag {
            Generation = 9UL, AbaTag = 3u, LayerId = 11u, CtxLen = 131072u, PageSize = 4u, NumPages = N128, PRecentTokens = 2048u
        };
        var gcfg = new KvqGateConfig { CtxLen = 32768u, SlotCount = 1u, PRecentTokens = 2048u };
        var ids128 = new uint[1025];
        var scr128 = new uint[513];
        var gdec = new KvqGateDecision { Enabled = true };
        V2FillSentinel(ids128);
        Check(K15KvqsaRoutingService.RunGatedTopK(
            in gcfg, in t128, in t128, s128, N128, 512u, KvqSelectOrder.AscPageId,
            ref gdec, ids128, null, ref meta, scr128) == KvqStatus.ErrGateDisabled &&
            gdec.Enabled && V2IsSentinel(ids128),
            "V2 RunGatedTopK OFF at 32K preserves sentinel outputs untouched");

        gcfg.CtxLen = 131072u;
        gcfg.HostKvActive = true;
        Check(K15KvqsaRoutingService.RunGatedTopK(
            in gcfg, in t128, in t128, s128, N128, 512u, KvqSelectOrder.AscPageId,
            ref gdec, ids128, null, ref meta, scr128) == KvqStatus.Ok &&
            gdec.Enabled && !gdec.SplitKRequired && !meta.SplitKRequired &&
            meta.TotalSelected == 1024u && meta.PinnedCount == 512u,
            "V2 RunGatedTopK ON at 128K Host-KV with 1024 selected -> SplitKRequired=false");

        bool ascDma = true;
        for (int i = 1; i < 1024; i++) {
            if (ids128[i - 1] >= ids128[i]) { ascDma = false; break; }
        }
        Check(ascDma && ids128[512] == (uint)(N128 - 512) && ids128[1023] == (uint)(N128 - 1),
              "V2 AscPageId produces strict ascending coalesced DMA order including all 512 pinned pages");

        Check(K15KvqsaRoutingService.RunGatedTopK(
            in gcfg, in t128, in t128, s128, N128, 513u, KvqSelectOrder.AscPageId,
            ref gdec, ids128, null, ref meta, scr128) == KvqStatus.Ok &&
            gdec.SplitKRequired && meta.SplitKRequired && meta.TotalSelected == 1025u,
            "V2 RunGatedTopK with 1025 selected triggers SplitKRequired=true");

        var mismatchGate = gcfg;
        mismatchGate.PRecentTokens = 4096u;
        V2FillSentinel(ids128);
        Check(K15KvqsaRoutingService.RunGatedTopK(
            in mismatchGate, in t128, in t128, s128, N128, 4u, KvqSelectOrder.AscPageId,
            ref gdec, ids128, null, ref meta, scr128) == KvqStatus.ErrShapeMismatch &&
            V2IsSentinel(ids128),
            "V2 RunGatedTopK rejects P_recent mismatch between gate and tableTag leaving sentinel intact");

        mismatchGate = gcfg;
        mismatchGate.CtxLen = 262144u;
        V2FillSentinel(ids128);
        Check(K15KvqsaRoutingService.RunGatedTopK(
            in mismatchGate, in t128, in t128, s128, N128, 4u, KvqSelectOrder.AscPageId,
            ref gdec, ids128, null, ref meta, scr128) == KvqStatus.ErrShapeMismatch &&
            V2IsSentinel(ids128),
            "V2 RunGatedTopK rejects CtxLen mismatch between gate and tableTag leaving sentinel intact");
    }

    static void CheckTrackV2KvqsaFwhtRhtAndPooling()
    {
        int[] lens = { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 4096 };
        var x64 = new double[4096];
        var y64 = new double[4096];
        var z64 = new double[4096];
        var scr = new double[4096];
        var xf = new float[4096];
        var yf = new float[4096];
        var zf = new float[4096];
        var kf = new float[4096];
        var krf = new float[4096];
        var signs = new sbyte[4096];
        ulong rng = 0x123456789ABCDEF0UL;

        bool fp64InvOk = true, fp32InvOk = true, orthoOk = true, rhtOk = true, dotPreserved = true;
        for (int li = 0; li < lens.Length; li++) {
            int n = lens[li];
            for (int i = 0; i < n; i++) {
                x64[i] = V2Normal01(ref rng);
                xf[i] = (float)x64[i];
                kf[i] = (float)V2Normal01(ref rng);
            }

            if (K15KvqsaRoutingService.FwhtF64(x64, y64, n, KvqFwhtMode.Unnorm, scr) != KvqStatus.Ok ||
                K15KvqsaRoutingService.FwhtF64(y64, z64, n, KvqFwhtMode.Unnorm, scr) != KvqStatus.Ok) {
                fp64InvOk = false;
            }
            for (int i = 0; i < n; i++) {
                if (Math.Abs(z64[i] / n - x64[i]) > 1e-12) fp64InvOk = false;
            }

            // FP32 unnorm + InvN in-place.
            if (K15KvqsaRoutingService.FwhtF32(xf, yf, n, KvqFwhtMode.Unnorm, scr) != KvqStatus.Ok ||
                K15KvqsaRoutingService.FwhtF32(yf, yf, n, KvqFwhtMode.InvN, scr) != KvqStatus.Ok) {
                fp32InvOk = false;
            }
            for (int i = 0; i < n; i++) {
                if (Math.Abs((double)yf[i] - xf[i]) > 1e-5) fp32InvOk = false;
            }

            // FP32 orthonormal involution.
            if (K15KvqsaRoutingService.FwhtF32(xf, yf, n, KvqFwhtMode.Ortho, scr) != KvqStatus.Ok ||
                K15KvqsaRoutingService.FwhtF32(yf, zf, n, KvqFwhtMode.Ortho, scr) != KvqStatus.Ok) {
                orthoOk = false;
            }
            for (int i = 0; i < n; i++) {
                if (Math.Abs((double)zf[i] - xf[i]) > 1e-5) orthoOk = false;
            }

            // RHT forward/inverse & inner-product preservation.
            ulong seed = 0xCAFEBABEUL ^ (ulong)n;
            if (K15KvqsaRoutingService.GenerateRhtSigns(seed, signs, n) != KvqStatus.Ok ||
                K15KvqsaRoutingService.RhtForwardF32(xf, signs, yf, n, scr) != KvqStatus.Ok ||
                K15KvqsaRoutingService.RhtForwardF32(kf, signs, krf, n, scr) != KvqStatus.Ok ||
                K15KvqsaRoutingService.RhtInverseF32(yf, signs, zf, n, scr) != KvqStatus.Ok) {
                rhtOk = false;
            }
            double dotOrig = 0.0, dotRot = 0.0;
            for (int i = 0; i < n; i++) {
                if (Math.Abs((double)zf[i] - xf[i]) > 1e-5) rhtOk = false;
                dotOrig += (double)xf[i] * kf[i];
                dotRot += (double)yf[i] * krf[i];
            }
            if (Math.Abs(dotRot - dotOrig) > 1e-4 * (1.0 + Math.Abs(dotOrig))) dotPreserved = false;
        }
        Check(fp64InvOk, "V2 FWHT FP64 unnorm involution <= 1e-12 across pow2 [1..4096]");
        Check(fp32InvOk, "V2 FWHT FP32 unnorm + InvN in-place <= 1e-5 across pow2 [1..4096]");
        Check(orthoOk, "V2 FWHT FP32 Ortho involution <= 1e-5 across pow2 [1..4096]");
        Check(rhtOk, "V2 RHT forward/inverse round-trip <= 1e-5 across pow2 [1..4096]");
        Check(dotPreserved, "V2 RHT preserves inner product across pow2 [1..4096]");

        // SplitMix64 sign generator parity with C99 oracle.
        var gotSigns = new sbyte[64];
        ulong smState = 0xCAFEBABEUL;
        Check(K15KvqsaRoutingService.GenerateRhtSigns(0xCAFEBABEUL, gotSigns, 64) == KvqStatus.Ok, "V2 GenerateRhtSigns ok");
        bool smMatch = true;
        for (int i = 0; i < 64; i++) {
            sbyte exp = ((V2SplitMix64(ref smState) & 1UL) != 0UL) ? (sbyte)(-1) : (sbyte)1;
            if (gotSigns[i] != exp) { smMatch = false; break; }
        }
        Check(smMatch, "V2 GenerateRhtSigns matches C99 SplitMix64 Rademacher sign sequence bit-for-bit");

        var nullSignOut = new float[64];
        var orthoOut = new float[64];
        Check(K15KvqsaRoutingService.RhtForwardF32(xf, null, nullSignOut, 64, scr) == KvqStatus.Ok &&
              K15KvqsaRoutingService.FwhtF32(xf, orthoOut, 64, KvqFwhtMode.Ortho, scr) == KvqStatus.Ok &&
              nullSignOut.SequenceEqual(orthoOut),
              "V2 RhtForwardF32 with null signs equals pure Ortho FWHT");

        // r = 4 incremental mean-pool + RMSNorm vs FP64 oracle for count = 1..4.
        var raw = new float[4 * 128];
        var pooled = new float[128];
        for (int i = 0; i < raw.Length; i++) raw[i] = (float)V2Normal01(ref rng);
        bool poolAllOk = true;
        for (int cnt = 1; cnt <= 4; cnt++) {
            if (K15KvqsaRoutingService.PoolR4RmsNormF32(raw, cnt, 128, 1e-6f, pooled, scr) != KvqStatus.Ok) {
                poolAllOk = false;
                break;
            }
            double meanSq = 0.0;
            for (int d = 0; d < 128; d++) {
                double m = 0.0;
                for (int t = 0; t < cnt; t++) m += raw[t * 128 + d];
                m /= cnt;
                meanSq += m * m;
            }
            double invRms = 1.0 / Math.Sqrt(meanSq / 128.0 + 1e-6);
            for (int d = 0; d < 128; d++) {
                double m = 0.0;
                for (int t = 0; t < cnt; t++) m += raw[t * 128 + d];
                double refV = (m / cnt) * invRms;
                if (Math.Abs((double)pooled[d] - refV) > 1e-5) poolAllOk = false;
            }
        }
        Check(poolAllOk, "V2 PoolR4RmsNormF32 matches FP64 oracle for count=1..4");

        var zeros = new float[4 * 128];
        Check(K15KvqsaRoutingService.PoolR4RmsNormF32(zeros, 4, 128, 0.0f, pooled, scr) == KvqStatus.Ok &&
              pooled.All(v => v == 0.0f),
              "V2 PoolR4RmsNormF32 keeps zero vector safely zero at eps=0");
        Check(K15KvqsaRoutingService.PoolR4RmsNormF32(raw, 0, 128, 1e-6f, pooled, scr) == KvqStatus.ErrInvalidArg &&
              K15KvqsaRoutingService.PoolR4RmsNormF32(raw, 5, 128, 1e-6f, pooled, scr) == KvqStatus.ErrInvalidArg &&
              K15KvqsaRoutingService.PoolR4RmsNormF32(raw, 4, 128, -1e-6f, pooled, scr) == KvqStatus.ErrInvalidArg,
              "V2 PoolR4RmsNormF32 rejects count=0, count=5, and negative eps");

        // RhtInverseF32 with null signs equals pure Ortho FWHT; non-finite input to PoolR4RmsNormF32 fails atomically.
        var invNullOut = new float[64];
        Check(K15KvqsaRoutingService.RhtInverseF32(xf, null, invNullOut, 64, scr) == KvqStatus.Ok &&
              invNullOut.SequenceEqual(orthoOut),
              "V2 RhtInverseF32 with null signs equals pure Ortho FWHT");
        var badRaw = (float[])raw.Clone();
        badRaw[19] = float.PositiveInfinity;
        V2FillSentinel(pooled);
        Check(K15KvqsaRoutingService.PoolR4RmsNormF32(badRaw, 4, 128, 1e-6f, pooled, scr) == KvqStatus.ErrNonFinite &&
              V2IsSentinel(pooled),
              "V2 PoolR4RmsNormF32 rejects non-finite input leaving sentinel intact");
        // Distinct seeds produce distinct SplitMix64 sign vectors.
        var otherSigns = new sbyte[64];
        Check(K15KvqsaRoutingService.GenerateRhtSigns(0x11112222UL, otherSigns, 64) == KvqStatus.Ok &&
              !otherSigns.SequenceEqual(gotSigns) && otherSigns.All(s => s == 1 || s == -1),
              "V2 GenerateRhtSigns produces distinct valid {-1,+1} vectors for distinct seeds");
    }

    static void CheckTrackV2KvqsaQuantPackingDotsAndScorers()
    {
        // Direct ggml block-32 layout verification for Q4_0 (lo=[0..15], hi=[16..31], q+8, signed max / -8.0).
        var hand = new float[32];
        hand[0] = -8.0f;  // max magnitude is -8.0 => scale d = -8.0 / -8.0 = +1.0
        hand[16] = 7.0f;  // (7.0 / 1.0) + 8.5 = 15.5 => clamped 15
        var b4Hand = new KvqBlockQ4_0[1];
        Check(K15KvqsaRoutingService.QuantizeQ4_0Raw(hand, 32, b4Hand) == KvqStatus.Ok, "V2 Q4_0 hand pack ok");
        float dHand = K15KvqsaRoutingService.Fp16ToFp32(b4Hand[0].DF16);
        int q0 = b4Hand[0].Qs[0] & 0x0F;
        int q16 = b4Hand[0].Qs[0] >> 4;
        Check(dHand == 1.0f && q0 == 0 && q16 == 15, "V2 Q4_0 exact signed max/-8 scale and lo/hi nibble layout");

        var zeroVec = new float[32];
        var b4Zero = new KvqBlockQ4_0[1];
        var b8Zero = new KvqBlockQ8_0[1];
        Check(K15KvqsaRoutingService.QuantizeQ4_0Raw(zeroVec, 32, b4Zero) == KvqStatus.Ok &&
              b4Zero[0].DF16 == 0x8000 &&
              K15KvqsaRoutingService.Fp16ToFp32(b4Zero[0].DF16) == 0.0f &&
              b4Zero[0].Qs.All(bt => bt == 0x88),
              "V2 Q4_0 zero block packs IEEE-754 -0.0 scale (0x8000) and 0x88 biased nibbles");
        Check(K15KvqsaRoutingService.QuantizeQ8_0(zeroVec, 32, b8Zero) == KvqStatus.Ok &&
              b8Zero[0].DF16 == 0 && b8Zero[0].Qs.All(qv => qv == 0),
              "V2 Q8_0 zero block packs zero scale and quants");

        // Multi-head MQA (HQ=4, HKV=1) and GQA (HQ=4, HKV=2) scoring parity vs FP64 oracle.
        const int D = 256, NB = D / 32, HQ = 4, HKV_MQA = 1, HKV_GQA = 2, NP = 16;
        var q = new float[HQ * D];
        var k = new float[NP * D];
        var kGqa = new float[NP * HKV_GQA * D];
        var qd = new float[D];
        var kd = new float[D];
        var q8 = new KvqBlockQ8_0[HQ * NB];
        var k8 = new KvqBlockQ8_0[NP * NB];
        var q4 = new KvqBlockQ4_0[HQ * NB];
        var k4 = new KvqBlockQ4_0[NP * NB];
        var k8Gqa = new KvqBlockQ8_0[NP * HKV_GQA * NB];
        var k4Gqa = new KvqBlockQ4_0[NP * HKV_GQA * NB];
        var scGot = new float[NP];
        var signs = new sbyte[D];
        var scr = new double[D];
        ulong rng = 0x55AA112233447788UL;

        Check(K15KvqsaRoutingService.GenerateRhtSigns(0x900DF00DUL, signs, D) == KvqStatus.Ok, "V2 quant test signs D=256");
        for (int i = 0; i < q.Length; i++) q[i] = (float)V2Normal01(ref rng);
        for (int i = 0; i < k.Length; i++) k[i] = (float)V2Normal01(ref rng);
        for (int i = 0; i < kGqa.Length; i++) kGqa[i] = (float)V2Normal01(ref rng);

        for (int h = 0; h < HQ; h++) {
            var qSlice = new float[D];
            Array.Copy(q, h * D, qSlice, 0, D);
            K15KvqsaRoutingService.QuantizeQ8_0Had(qSlice, D, signs, q8, scr, h * NB);
            K15KvqsaRoutingService.QuantizeQ4_0Had(qSlice, D, signs, q4, scr, h * NB);
        }
        for (int p = 0; p < NP; p++) {
            var kSlice = new float[D];
            Array.Copy(k, p * D, kSlice, 0, D);
            K15KvqsaRoutingService.QuantizeQ8_0Had(kSlice, D, signs, k8, scr, p * NB);
            K15KvqsaRoutingService.QuantizeQ4_0Had(kSlice, D, signs, k4, scr, p * NB);
            for (int kvh = 0; kvh < HKV_GQA; kvh++) {
                Array.Copy(kGqa, (p * HKV_GQA + kvh) * D, kSlice, 0, D);
                K15KvqsaRoutingService.QuantizeQ8_0Had(kSlice, D, signs, k8Gqa, scr, (p * HKV_GQA + kvh) * NB);
                K15KvqsaRoutingService.QuantizeQ4_0Had(kSlice, D, signs, k4Gqa, scr, (p * HKV_GQA + kvh) * NB);
            }
        }

        // Exact integer dot vs unrotated dequantized dot (Q8K8, F32K8, Q4K4, F32K4).
        float dot8 = 0.0f, dotF8 = 0.0f, dot4 = 0.0f, dotF4 = 0.0f;
        double ref8 = 0.0, refF8 = 0.0, ref4 = 0.0, refF4 = 0.0;
        var q0Slice = new float[D];
        Array.Copy(q, 0, q0Slice, 0, D);
        var q0Rot = new float[D];
        K15KvqsaRoutingService.RhtForwardF32(q0Slice, signs, q0Rot, D, scr);

        Check(K15KvqsaRoutingService.DotQ8K8(q8, k8, D, NB, ref dot8) == KvqStatus.Ok, "V2 DotQ8K8 ok");
        Check(K15KvqsaRoutingService.DotF32K8(q0Rot, k8, D, NB, ref dotF8) == KvqStatus.Ok, "V2 DotF32K8 ok");
        K15KvqsaRoutingService.DequantizeQ8_0Had(q8, D, NB, signs, qd, scr);
        K15KvqsaRoutingService.DequantizeQ8_0Had(k8, D, NB, signs, kd, scr);
        for (int i = 0; i < D; i++) { ref8 += (double)qd[i] * kd[i]; refF8 += (double)q0Slice[i] * kd[i]; }
        Check(Math.Abs(dot8 - ref8) <= 1e-4 * (1.0 + Math.Abs(ref8)), "V2 DotQ8K8 matches FP64 dequantized dot");
        Check(Math.Abs(dotF8 - refF8) <= 1e-4 * (1.0 + Math.Abs(refF8)), "V2 DotF32K8 matches FP64 dequantized dot");

        Check(K15KvqsaRoutingService.DotQ4K4(q4, k4, D, NB, ref dot4) == KvqStatus.Ok, "V2 DotQ4K4 ok");
        Check(K15KvqsaRoutingService.DotF32K4(q0Rot, k4, D, NB, ref dotF4) == KvqStatus.Ok, "V2 DotF32K4 ok");
        K15KvqsaRoutingService.DequantizeQ4_0Had(q4, D, NB, signs, qd, scr);
        K15KvqsaRoutingService.DequantizeQ4_0Had(k4, D, NB, signs, kd, scr);
        for (int i = 0; i < D; i++) { ref4 += (double)qd[i] * kd[i]; refF4 += (double)q0Slice[i] * kd[i]; }
        Check(Math.Abs(dot4 - ref4) <= 1e-4 * (1.0 + Math.Abs(ref4)), "V2 DotQ4K4 matches FP64 dequantized dot");
        Check(Math.Abs(dotF4 - refF4) <= 1e-4 * (1.0 + Math.Abs(refF4)), "V2 DotF32K4 matches FP64 dequantized dot");

        // MQA ReLU=true and ReLU=false parity for Q4_0 and Q8_0.
        bool q4ReluOk = true, q4RawOk = true, q8ReluOk = true, q8GqaOk = true;
        Check(K15KvqsaRoutingService.ScorePagesQ4_0(q4, HQ, k4, NP, HKV_MQA, D, true, scGot) == KvqStatus.Ok, "V2 ScorePagesQ4_0 ReLU ok");
        for (int p = 0; p < NP; p++) {
            K15KvqsaRoutingService.DequantizeQ4_0Had(k4, D, NB, signs, kd, scr, p * NB);
            double refSum = 0.0;
            for (int h = 0; h < HQ; h++) {
                K15KvqsaRoutingService.DequantizeQ4_0Had(q4, D, NB, signs, qd, scr, h * NB);
                double dv = 0.0;
                for (int i = 0; i < D; i++) dv += (double)qd[i] * kd[i];
                dv /= Math.Sqrt(D);
                if (dv > 0.0) refSum += dv;
            }
            if (Math.Abs(scGot[p] - refSum) > 1e-4 * (1.0 + Math.Abs(refSum))) q4ReluOk = false;
        }
        Check(K15KvqsaRoutingService.ScorePagesQ4_0(q4, HQ, k4, NP, HKV_MQA, D, false, scGot) == KvqStatus.Ok, "V2 ScorePagesQ4_0 unclipped ok");
        for (int p = 0; p < NP; p++) {
            K15KvqsaRoutingService.DequantizeQ4_0Had(k4, D, NB, signs, kd, scr, p * NB);
            double refSum = 0.0;
            for (int h = 0; h < HQ; h++) {
                K15KvqsaRoutingService.DequantizeQ4_0Had(q4, D, NB, signs, qd, scr, h * NB);
                double dv = 0.0;
                for (int i = 0; i < D; i++) dv += (double)qd[i] * kd[i];
                refSum += dv / Math.Sqrt(D);
            }
            if (Math.Abs(scGot[p] - refSum) > 1e-4 * (1.0 + Math.Abs(refSum))) q4RawOk = false;
        }
        Check(K15KvqsaRoutingService.ScorePagesQ8_0(q8, HQ, k8, NP, HKV_MQA, D, true, scGot) == KvqStatus.Ok, "V2 ScorePagesQ8_0 ReLU ok");
        for (int p = 0; p < NP; p++) {
            K15KvqsaRoutingService.DequantizeQ8_0Had(k8, D, NB, signs, kd, scr, p * NB);
            double refSum = 0.0;
            for (int h = 0; h < HQ; h++) {
                K15KvqsaRoutingService.DequantizeQ8_0Had(q8, D, NB, signs, qd, scr, h * NB);
                double dv = 0.0;
                for (int i = 0; i < D; i++) dv += (double)qd[i] * kd[i];
                dv /= Math.Sqrt(D);
                if (dv > 0.0) refSum += dv;
            }
            if (Math.Abs(scGot[p] - refSum) > 1e-4 * (1.0 + Math.Abs(refSum))) q8ReluOk = false;
        }
        Check(K15KvqsaRoutingService.ScorePagesQ8_0(q8, HQ, k8Gqa, NP, HKV_GQA, D, true, scGot) == KvqStatus.Ok, "V2 ScorePagesQ8_0 GQA ok");
        for (int p = 0; p < NP; p++) {
            double refSum = 0.0;
            for (int h = 0; h < HQ; h++) {
                int kvh = h / (HQ / HKV_GQA);
                K15KvqsaRoutingService.DequantizeQ8_0Had(k8Gqa, D, NB, signs, kd, scr, (p * HKV_GQA + kvh) * NB);
                K15KvqsaRoutingService.DequantizeQ8_0Had(q8, D, NB, signs, qd, scr, h * NB);
                double dv = 0.0;
                for (int i = 0; i < D; i++) dv += (double)qd[i] * kd[i];
                dv /= Math.Sqrt(D);
                if (dv > 0.0) refSum += dv;
            }
            if (Math.Abs(scGot[p] - refSum) > 1e-4 * (1.0 + Math.Abs(refSum))) q8GqaOk = false;
        }
        Check(q4ReluOk && q4RawOk && q8ReluOk && q8GqaOk, "V2 MQA/GQA ReLU and unclipped scorers match FP64 oracle");

        // Honest synthetic outlier-regime cos_sim check (Q8_0+RHT >= 0.9990, Q4_0+RHT beats Q4_0 raw).
        const int BenchPages = 256;
        var bias = new double[D];
        var scale = new double[D];
        for (int d = 0; d < D; d++) {
            bias[d] = 0.8 * V2Normal01(ref rng);
            scale[d] = (d == 3 || d == 37 || d == 71 || d == 113) ? 15.0 : 1.0;
        }
        var qTest = new float[D];
        for (int d = 0; d < D; d++) qTest[d] = (float)(V2Normal01(ref rng) * (d == 3 || d == 71 ? 4.0 : 1.0));
        var qq8Rht = new KvqBlockQ8_0[NB];
        var qq4Raw = new KvqBlockQ4_0[NB];
        var qq4Rht = new KvqBlockQ4_0[NB];
        K15KvqsaRoutingService.QuantizeQ8_0Had(qTest, D, signs, qq8Rht, scr);
        K15KvqsaRoutingService.QuantizeQ4_0Raw(qTest, D, qq4Raw);
        K15KvqsaRoutingService.QuantizeQ4_0Had(qTest, D, signs, qq4Rht, scr);

        var sRef = new double[BenchPages];
        var sQ8Rht = new double[BenchPages];
        var sQ4Raw = new double[BenchPages];
        var sQ4Rht = new double[BenchPages];
        var kVec = new float[D];
        var k8Rht = new KvqBlockQ8_0[NB];
        var k4Raw = new KvqBlockQ4_0[NB];
        var k4Rht = new KvqBlockQ4_0[NB];
        for (int p = 0; p < BenchPages; p++) {
            double dotR = 0.0;
            for (int d = 0; d < D; d++) {
                kVec[d] = (float)(V2Normal01(ref rng) * scale[d] + bias[d]);
                dotR += (double)qTest[d] * kVec[d];
            }
            sRef[p] = dotR;
            K15KvqsaRoutingService.QuantizeQ8_0Had(kVec, D, signs, k8Rht, scr);
            K15KvqsaRoutingService.QuantizeQ4_0Raw(kVec, D, k4Raw);
            K15KvqsaRoutingService.QuantizeQ4_0Had(kVec, D, signs, k4Rht, scr);
            float dv = 0.0f;
            K15KvqsaRoutingService.DotQ8K8(qq8Rht, k8Rht, D, NB, ref dv); sQ8Rht[p] = dv;
            K15KvqsaRoutingService.DotQ4K4(qq4Raw, k4Raw, D, NB, ref dv); sQ4Raw[p] = dv;
            K15KvqsaRoutingService.DotQ4K4(qq4Rht, k4Rht, D, NB, ref dv); sQ4Rht[p] = dv;
        }
        double cQ8 = V2CosSimF64(sRef, sQ8Rht);
        double cQ4Raw = V2CosSimF64(sRef, sQ4Raw);
        double cQ4Rht = V2CosSimF64(sRef, sQ4Rht);
        Check(cQ8 >= 0.9990 && cQ4Rht > cQ4Raw,
              "V2 synthetic outlier regime: Q8_0+RHT cos_sim >= 0.9990 and Q4_0+RHT beats raw Q4_0");
    }

    static void CheckTrackV2KvqsaDeterministicTieBreaking()
    {
        const int NP = 128, OLDER = 96, K = 12;
        var tag = new KvqIndexTag {
            Generation = 1UL, AbaTag = 1u, LayerId = 0u, CtxLen = 8192u, PageSize = 64u, NumPages = NP, PRecentTokens = 2048u
        };
        var scores = new float[NP];
        var outAsc = new uint[64];
        var outDesc = new uint[64];
        var outSc = new float[64];
        var scratch = new uint[64];
        var meta = default(KvqSelectMeta);

        for (int i = 0; i < NP; i++) scores[i] = (i & 1) != 0 ? -0.0f : 0.0f;
        Check(K15KvqsaRoutingService.SelectTopKPages(
            in tag, in tag, scores, NP, K, KvqSelectOrder.ScoreDescThenPinned,
            outDesc, outSc, ref meta, scratch) == KvqStatus.Ok, "V2 all-tied +-0.0f desc ok");
        Check(K15KvqsaRoutingService.SelectTopKPages(
            in tag, in tag, scores, NP, K, KvqSelectOrder.AscPageId,
            outAsc, null, ref meta, scratch) == KvqStatus.Ok, "V2 all-tied +-0.0f asc ok");
        bool tiedAscOk = true;
        for (uint i = 0; i < K; i++) {
            if (outDesc[i] != i || outAsc[i] != i) tiedAscOk = false;
        }
        Check(tiedAscOk, "V2 interleaved -0.0f/+0.0f ties pick lowest ascending page IDs [0..11]");

        // Boundary tie cluster straddling K=12 cutoff with +/-float.MaxValue.
        for (int i = 0; i < OLDER; i++) scores[i] = -float.MaxValue;
        scores[90] = float.MaxValue;
        scores[10] = float.MaxValue;
        scores[70] = 5.0f;
        scores[5] = 5.0f;
        scores[50] = 5.0f;
        uint[] tieIds = { 80u, 15u, 60u, 22u, 44u, 3u, 88u, 19u, 31u, 7u, 95u, 12u };
        for (int i = 0; i < tieIds.Length; i++) scores[tieIds[i]] = 2.0f;
        uint[] expDesc = { 10u, 90u, 5u, 50u, 70u, 3u, 7u, 12u, 15u, 19u, 22u, 31u };
        Check(K15KvqsaRoutingService.SelectTopKPages(
            in tag, in tag, scores, NP, K, KvqSelectOrder.ScoreDescThenPinned,
            outDesc, null, ref meta, scratch) == KvqStatus.Ok &&
            outDesc.Take(K).SequenceEqual(expDesc),
            "V2 exact boundary tie-break matches C99 oracle order");

        // kOlder == 0 with null scratch succeeds.
        Check(K15KvqsaRoutingService.SelectTopKPages(
            in tag, in tag, scores, NP, 0u, KvqSelectOrder.AscPageId,
            outAsc, null, ref meta, null) == KvqStatus.Ok &&
            meta.TotalSelected == 32u && meta.OlderSelected == 0u && outAsc[0] == 96u && outAsc[31] == 127u,
            "V2 kOlder=0 with null scratch returns pinned tail [96..127]");
    }

    static void CheckTrackV2KvqsaFailClosedSentinels()
    {
        const int NP = 64, D = 128, NB = D / 32;
        var tag = new KvqIndexTag {
            Generation = 100UL, AbaTag = 55u, LayerId = 7u, CtxLen = 4096u, PageSize = 64u, NumPages = NP, PRecentTokens = 2048u
        };
        var scores = new float[NP];
        for (int i = 0; i < NP; i++) scores[i] = i * 0.25f;
        var outIds = new uint[40];
        var outSc = new float[40];
        var scratch = new uint[32];

        var v = new float[D];
        var outV = new float[D];
        var dIn = new double[D];
        var dOut = new double[D];
        var scr = new double[D];
        var b8 = new KvqBlockQ8_0[NB];
        var b8b = new KvqBlockQ8_0[NB];
        var b4 = new KvqBlockQ4_0[NB];
        var b4b = new KvqBlockQ4_0[NB];
        var signs = new sbyte[D];
        for (int i = 0; i < D; i++) { v[i] = 0.5f; dIn[i] = 0.5; signs[i] = 1; }

        float qnan = K15KvqsaRoutingService.BitsToF32(0x7FC00000u);
        float snan = K15KvqsaRoutingService.BitsToF32(0x7F800001u);
        float pinf = K15KvqsaRoutingService.BitsToF32(0x7F800000u);
        float ninf = K15KvqsaRoutingService.BitsToF32(0xFF800000u);

        // Non-pow2 and out-of-range FWHT / quant dimensions.
        int[] badPow2 = { 0, 3, 6, 48, 96, 127, 129, 192, 255, 384 };
        bool pow2AllRejected = true;
        for (int i = 0; i < badPow2.Length; i++) {
            V2FillSentinel(outV);
            if (K15KvqsaRoutingService.FwhtF32(v, outV, badPow2[i], KvqFwhtMode.Ortho, scr) != KvqStatus.ErrNotPow2 ||
                !V2IsSentinel(outV)) {
                pow2AllRejected = false;
            }
        }
        Check(pow2AllRejected, "V2 FWHT rejects all non-power-of-2 lengths keeping sentinel intact");

        V2FillSentinel(outV);
        Check(K15KvqsaRoutingService.FwhtF32(v, outV, 8192, KvqFwhtMode.Ortho, scr) == KvqStatus.ErrDimOutOfRange &&
              V2IsSentinel(outV), "V2 FWHT rejects len=8192");

        V2FillSentinel(b4);
        Check(K15KvqsaRoutingService.QuantizeQ4_0Had(v, 16, null, b4, scr) == KvqStatus.ErrDimOutOfRange &&
              K15KvqsaRoutingService.QuantizeQ4_0Had(v, 2048, null, b4, scr) == KvqStatus.ErrDimOutOfRange &&
              V2IsSentinel(b4), "V2 Q4_0 rejects head_dim=16 and 2048 keeping sentinel intact");

        // NaN / sNaN / +Inf / -Inf rejected atomically.
        float[] badFloats = { qnan, snan, pinf, ninf };
        bool nonFiniteOk = true;
        for (int i = 0; i < badFloats.Length; i++) {
            v[17] = badFloats[i];
            V2FillSentinel(outV); V2FillSentinel(b8); V2FillSentinel(b4);
            if (K15KvqsaRoutingService.FwhtF32(v, outV, D, KvqFwhtMode.Ortho, scr) != KvqStatus.ErrNonFinite || !V2IsSentinel(outV))
                nonFiniteOk = false;
            if (K15KvqsaRoutingService.QuantizeQ8_0Had(v, D, null, b8, scr) != KvqStatus.ErrNonFinite || !V2IsSentinel(b8))
                nonFiniteOk = false;
            if (K15KvqsaRoutingService.QuantizeQ4_0Had(v, D, null, b4, scr) != KvqStatus.ErrNonFinite || !V2IsSentinel(b4))
                nonFiniteOk = false;
        }
        v[17] = 0.5f;
        Check(nonFiniteOk, "V2 FWHT/Q8_0/Q4_0 reject qNaN/sNaN/+Inf/-Inf leaving sentinels intact");

        // Float32 FWHT overflow and FP16 scale overflow.
        v[0] = float.MaxValue;
        v[1] = float.MaxValue;
        V2FillSentinel(outV);
        Check(K15KvqsaRoutingService.FwhtF32(v, outV, D, KvqFwhtMode.Unnorm, scr) == KvqStatus.ErrOverflow &&
              V2IsSentinel(outV), "V2 FWHT FLT_MAX overflow fails atomically");
        v[1] = 0.5f;

        v[0] = 1e10f;
        V2FillSentinel(b4); V2FillSentinel(b8);
        Check(K15KvqsaRoutingService.QuantizeQ4_0Had(v, D, null, b4, scr) == KvqStatus.ErrOverflow && V2IsSentinel(b4) &&
              K15KvqsaRoutingService.QuantizeQ8_0Had(v, D, null, b8, scr) == KvqStatus.ErrOverflow && V2IsSentinel(b8),
              "V2 Q4_0 and Q8_0 reject FP16 scale overflow atomically");
        v[0] = 0.5f;

        // Bad RHT sign and scratch aliasing.
        signs[5] = 0;
        V2FillSentinel(b4);
        Check(K15KvqsaRoutingService.QuantizeQ4_0Had(v, D, signs, b4, scr) == KvqStatus.ErrBadSign && V2IsSentinel(b4),
              "V2 bad RHT sign=0 rejected");
        signs[5] = 1;

        var dSentinel = new double[D];
        for (int i = 0; i < D; i++) dSentinel[i] = 123.456;
        Array.Copy(dSentinel, dOut, D);
        Check(K15KvqsaRoutingService.FwhtF64(dIn, dOut, D, KvqFwhtMode.Ortho, dOut) == KvqStatus.ErrAliasScratch &&
              dOut.SequenceEqual(dSentinel), "V2 FwhtF64 rejects scratch aliased to dst");
        Check(K15KvqsaRoutingService.FwhtF64(dIn, dOut, D, KvqFwhtMode.Ortho, dIn) == KvqStatus.ErrAliasScratch &&
              dOut.SequenceEqual(dSentinel), "V2 FwhtF64 rejects scratch aliased to src");

        // Corrupt FP16 Inf/NaN scale in dot products.
        K15KvqsaRoutingService.QuantizeQ8_0(v, D, b8);
        K15KvqsaRoutingService.QuantizeQ8_0(v, D, b8b);
        b8b[1] = new KvqBlockQ8_0 { DF16 = 0x7C00, Qs = b8b[1].Qs };
        float dot = 77.7f;
        Check(K15KvqsaRoutingService.DotQ8K8(b8, b8b, D, NB, ref dot) == KvqStatus.ErrNonFinite && dot == 77.7f,
              "V2 DotQ8K8 rejects corrupt +Inf FP16 scale");

        K15KvqsaRoutingService.QuantizeQ4_0Raw(v, D, b4);
        K15KvqsaRoutingService.QuantizeQ4_0Raw(v, D, b4b);
        b4b[2] = new KvqBlockQ4_0 { DF16 = 0x7E00, Qs = b4b[2].Qs };
        dot = 88.8f;
        Check(K15KvqsaRoutingService.DotQ4K4(b4, b4b, D, NB, ref dot) == KvqStatus.ErrNonFinite && dot == 88.8f,
              "V2 DotQ4K4 rejects corrupt NaN FP16 scale");

        // Top-K fail-closed matrix with sentinel checks.
        bool CheckFail(KvqIndexTag tt, KvqIndexTag et, int scCnt, uint kArg, KvqSelectOrder ord, uint[] oid, float[] osc, uint[] scrIds, KvqStatus exp)
        {
            V2FillSentinel(oid);
            if (osc != null) V2FillSentinel(osc);
            var m = new KvqSelectMeta { TotalSelected = 999u, PinnedCount = 888u };
            var rc = K15KvqsaRoutingService.SelectTopKPages(in tt, in et, scores, scCnt, kArg, ord, oid, osc, ref m, scrIds);
            return rc == exp && V2IsSentinel(oid) && (osc == null || V2IsSentinel(osc)) && m.TotalSelected == 999u;
        }

        var bad = tag; bad.Generation = 99UL;
        Check(CheckFail(bad, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrStaleGeneration), "V2 stale generation rejected");
        bad = tag; bad.AbaTag = 56u;
        Check(CheckFail(bad, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrAbaMismatch), "V2 ABA mismatch rejected");
        bad = tag; bad.LayerId = 8u;
        Check(CheckFail(bad, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrLayerMismatch), "V2 layer mismatch rejected");
        bad = tag; bad.PageSize = 0u;
        Check(CheckFail(bad, bad, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrInvalidArg), "V2 pageSize=0 rejected");
        bad = tag; bad.PRecentTokens = 1024u;
        Check(CheckFail(bad, bad, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrInvalidPRecent), "V2 P_recent<2048 rejected");
        bad = tag; bad.NumPages = 63u;
        Check(CheckFail(bad, bad, 63, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrShapeMismatch), "V2 numPages mismatch rejected");
        Check(CheckFail(tag, tag, NP - 1, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrShapeMismatch), "V2 scoresCount mismatch rejected");
        Check(CheckFail(tag, tag, NP, 33u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrKOutOfBounds), "V2 kOlder > olderCount rejected");
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, new uint[35], outSc, scratch, KvqStatus.ErrBufTooSmall), "V2 outPageIds cap-1 rejected");
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, new float[35], scratch, KvqStatus.ErrBufTooSmall), "V2 outScores cap-1 rejected");
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, new uint[3], KvqStatus.ErrBufTooSmall), "V2 scratch cap-1 rejected");
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, outIds, KvqStatus.ErrAliasScratch), "V2 scratch aliased to outPageIds rejected");
        Check(CheckFail(tag, tag, NP, 4u, (KvqSelectOrder)99, outIds, outSc, scratch, KvqStatus.ErrBadOrder), "V2 bad select order rejected");

        // NaN in older page and -Inf in pinned tail page.
        scores[5] = qnan;
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrNonFinite), "V2 NaN in older page score rejected");
        scores[5] = 1.0f;
        scores[63] = ninf;
        Check(CheckFail(tag, tag, NP, 4u, KvqSelectOrder.AscPageId, outIds, outSc, scratch, KvqStatus.ErrNonFinite), "V2 -Inf in pinned tail score rejected");
        scores[63] = 1.0f;

        // GQA divisibility mismatch.
        V2FillSentinel(outSc);
        Check(K15KvqsaRoutingService.ScorePagesQ4_0(b4, 3, b4b, 1, 2, D, true, outSc) == KvqStatus.ErrShapeMismatch &&
              V2IsSentinel(outSc), "V2 scorer rejects GQA 3 % 2 != 0");
        V2FillSentinel(outSc);
        Check(K15KvqsaRoutingService.ScorePagesQ8_0(b8, 3, b8b, 1, 2, D, true, outSc) == KvqStatus.ErrShapeMismatch &&
              V2IsSentinel(outSc), "V2 Q8_0 scorer rejects GQA 3 % 2 != 0");

        // Corrupt FP16 scale rejected by DequantizeQ8_0 / DequantizeQ4_0Raw and scorers.
        V2FillSentinel(outV);
        Check(K15KvqsaRoutingService.DequantizeQ8_0(b8b, D, NB, outV) == KvqStatus.ErrNonFinite && V2IsSentinel(outV),
              "V2 DequantizeQ8_0 rejects corrupt +Inf FP16 scale");
        V2FillSentinel(outV);
        Check(K15KvqsaRoutingService.DequantizeQ4_0Raw(b4b, D, NB, outV) == KvqStatus.ErrNonFinite && V2IsSentinel(outV),
              "V2 DequantizeQ4_0Raw rejects corrupt NaN FP16 scale");

        // Null pointer & invalid scratch checks.
        var validMeta = default(KvqSelectMeta);
        Check(K15KvqsaRoutingService.SelectTopKPages(in tag, in tag, null, NP, 4u, KvqSelectOrder.AscPageId, outIds, null, ref validMeta, scratch) == KvqStatus.ErrNullPtr,
              "V2 SelectTopKPages rejects null scores");
        Check(K15KvqsaRoutingService.SelectTopKPages(in tag, in tag, scores, NP, 4u, KvqSelectOrder.AscPageId, outIds, null, ref validMeta, null) == KvqStatus.ErrNullPtr,
              "V2 SelectTopKPages rejects null scratch when kOlder > 0");
        Check(K15KvqsaRoutingService.GenerateRhtSigns(1UL, null, 64) == KvqStatus.ErrNullPtr,
              "V2 GenerateRhtSigns rejects null output");
        Check(K15KvqsaRoutingService.GenerateRhtSigns(1UL, new sbyte[32], 64) == KvqStatus.ErrBufTooSmall,
              "V2 GenerateRhtSigns rejects undersized output");
        Check(K15KvqsaRoutingService.GenerateRhtSigns(1UL, new sbyte[48], 48) == KvqStatus.ErrNotPow2,
              "V2 GenerateRhtSigns rejects non-pow2 length");
        Check(K15KvqsaRoutingService.QuantizeQ8_0(v, D, new KvqBlockQ8_0[NB - 1]) == KvqStatus.ErrBufTooSmall,
              "V2 QuantizeQ8_0 rejects undersized block array");
        Check(K15KvqsaRoutingService.QuantizeQ4_0Raw(v, D, new KvqBlockQ4_0[NB - 1]) == KvqStatus.ErrBufTooSmall,
              "V2 QuantizeQ4_0Raw rejects undersized block array");
        float okDot = 0.0f;
        Check(K15KvqsaRoutingService.DotF32K8(v, b8, D, NB, ref okDot) == KvqStatus.Ok &&
              K15KvqsaRoutingService.IsFiniteF32(okDot),
              "V2 DotF32K8 computes finite dot for valid vector and blocks");
        var badQ = (float[])v.Clone();
        badQ[0] = qnan;
        float sentinelDot = 42.25f;
        Check(K15KvqsaRoutingService.DotF32K8(badQ, b8, D, NB, ref sentinelDot) == KvqStatus.ErrNonFinite && sentinelDot == 42.25f,
              "V2 DotF32K8 rejects NaN query preserving output");
        Check(K15KvqsaRoutingService.DotF32K4(badQ, b4, D, NB, ref sentinelDot) == KvqStatus.ErrNonFinite && sentinelDot == 42.25f,
              "V2 DotF32K4 rejects NaN query preserving output");
    }

    static void WriteMinimalValidGgufV3(string path)
    {
        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs, Encoding.ASCII)) {
            void WriteStr(string s) {
                byte[] b = Encoding.UTF8.GetBytes(s);
                w.Write((ulong)b.Length);
                w.Write(b);
            }
            w.Write(GgufM2CompatOracleService.GgufMagic);
            w.Write(3u);      // version
            w.Write(1UL);     // tensorCount
            w.Write(1UL);     // kvCount
            WriteStr("general.architecture");
            w.Write(8u);      // string type
            WriteStr("qwen2");
            WriteStr("blk.0.attn_norm.weight");
            w.Write(1u);      // nDims
            w.Write(32UL);    // ne[0] = 32 F32 => 128 bytes
            w.Write(0u);      // GGML_TYPE_F32
            w.Write(0UL);     // offset
            w.Flush();
            long pos = fs.Position;
            long aligned = (pos + 31L) & ~31L;
            if (aligned > pos) fs.Write(new byte[aligned - pos], 0, (int)(aligned - pos));
            fs.Write(new byte[128], 0, 128);
        }
    }

    static Dictionary<string, object> V2MakePeerCap(
        string peerId,
        string modelId = "qwen3-30b-a3b",
        double decodeTokS = 40.0,
        long queueDepth = 0,
        long vramTotalMb = 32768,
        string[] warmPrefixes = null)
    {
        return V1MakeCap(
            peerId: peerId,
            vramTotalMb: vramTotalMb,
            models: new object[] {
                V1MakeModel(
                    modelId: modelId,
                    decodeTokS: decodeTokS,
                    queueDepth: queueDepth,
                    warmPrefixes: warmPrefixes)
            });
    }

    static void CheckTrackV2WorkbenchFacadeIntegration()
    {
        string ws = Path.Combine(Path.GetTempPath(), "arcane-v2-" + Guid.NewGuid().ToString("N"));
        string home = Path.Combine(ws, "home");
        string modelsDir = Path.Combine(ws, "models");
        string bundleDir = Path.Combine(ws, "bundle");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(modelsDir);

        string secretOpenAi = "sk-proj-V2CanarySecret0123456789ABCDEF";
        string secretGithub = "ghp_V2GithubCanary0123456789ABCDEFGH";
        string secretAws = "AKIAIOSFODNN7EXAMPLE";
        string secretSession = "sess-raw-secret-v2-canary-987654";

        try {
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["ARCANE_API_KEY"] = secretOpenAi,
                ["B70_HOST_CACHE_MB"] = "2048"
            };
            byte[] fixedSalt = Encoding.UTF8.GetBytes("v2-fixed-hmac-salt-0123456789abc");
            double fakeClock = 100.0;
            var customRouter = new H6ParallaxStickyRouterService(sessionHashSalt: fixedSalt, clock: () => fakeClock);
            var svc = ArcaneWorkbenchServices.CreateDefault(
                workspaceRoot: ws,
                env: env,
                baseHomeDir: home,
                stickyRouter: customRouter);

            // Accessors wired.
            Check(svc.IkcVerifier != null && svc.TurnCoordinator != null && svc.HopAdvisor != null &&
                  svc.SupportBundleExporter != null && svc.StickyRouter == customRouter,
                  "V2 facade wires S4/T2/U1/U2/V1/V2 services on CreateDefault");

            // Preflight snapshot captured for support bundle enrichment.
            var preflight = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                IncludeCacheScan = false,
                FitRequest = new FitCheckRequest {
                    Model = "ajax-9b",
                    VramMb = 8000,
                    Ctx = 32768,
                    PhysTotalMb = 32768,
                    CommitLimitMb = 40960,
                    PagefileSystemManaged = true
                }
            });
            Check(svc.LastPreflight == preflight, "V2 facade retains LastPreflight");

            // 1. K2 Never-OOM budget checks.
            var k2Ok = svc.EvaluateNeverOomBudget(new FitCheckRequest {
                VramMb = 12000, Ctx = 32768, PhysTotalMb = 32768, CommitLimitMb = 40960, PagefileSystemManaged = true
            });
            Check(k2Ok.Status == K2Status.Ok && k2Ok.Verdict == K2GovernorVerdict.Ok && k2Ok.FitStatus == "ok",
                  "V2 EvaluateNeverOomBudget OK when commit fits with headroom");

            var k2AutoGrow = svc.EvaluateNeverOomBudget(new FitCheckRequest {
                VramMb = 24000, Ctx = 32768, PhysTotalMb = 32768, CommitLimitMb = 20000, PagefileSystemManaged = true
            });
            Check(k2AutoGrow.Verdict == K2GovernorVerdict.Throttle && k2AutoGrow.FitStatus == "warn",
                  "V2 EvaluateNeverOomBudget warns on Win11 system-managed pagefile auto-grow");

            var k2Refuse = svc.EvaluateNeverOomBudget(new FitCheckRequest {
                VramMb = 24000, Ctx = 32768, PhysTotalMb = 32768, CommitLimitMb = 20000, PagefileSystemManaged = false
            });
            Check(k2Refuse.Verdict == K2GovernorVerdict.Refuse && k2Refuse.FitStatus == "no_fit",
                  "V2 EvaluateNeverOomBudget refuses fixed pagefile limit overrun");

            var k2Null = svc.EvaluateNeverOomBudget(null);
            Check(k2Null.Status == K2Status.ErrNullArg && k2Null.Verdict == K2GovernorVerdict.Refuse,
                  "V2 EvaluateNeverOomBudget fails closed on null request");

            // 2. H4 + H1 combined hybrid asymmetric MoE plan.
            var model = new H4ModelSpec {
                NumLayers = 2,
                ExpertsPerLayer = 4,
                TopK = 2,
                HiddenDim = 2048,
                DenseSpineBytes = 1024UL * 1024,
                RouterBytes = 256UL * 1024,
                HotKvBytes = 512UL * 1024,
                Tier1KvBytes = 256UL * 1024,
                RouterDtype = H4Dtype.Fp16,
                ExpertDtype = H4Dtype.Q4_K,
                ActivationDtype = H4Dtype.Fp16
            };
            var budget = new H4BudgetSpec {
                Tier0TotalBytes = 16UL * 1024 * 1024,
                Tier0ReserveBytes = 2UL * 1024 * 1024,
                Tier1TotalBytes = 16UL * 1024 * 1024,
                Tier1ReserveBytes = 1024UL * 1024,
                Tier2TotalBytes = 32UL * 1024 * 1024,
                Tier2ReserveBytes = 1024UL * 1024
            };
            var experts = new H4ExpertEntry[8];
            for (uint l = 0; l < 2; l++) {
                for (uint e = 0; e < 4; e++) {
                    experts[l * 4 + e] = new H4ExpertEntry {
                        LayerId = l, ExpertId = e, WeightBytes = 4UL * 1024 * 1024, Freq = 10.0 - (l * 4 + e)
                    };
                }
            }
            var hybridOk = svc.PlanHybridAsymmetricMoE(in model, in budget, experts, coResidentServerDetected: true, secondaryGpuFreeVramMiB: 16384.0);
            Check(hybridOk.Accepted && hybridOk.ResidencyStatus == H4Status.Ok &&
                  hybridOk.ResidencySummary.Tier0Experts == 3 &&
                  hybridOk.ResidencySummary.Tier1Experts == 3 &&
                  hybridOk.ResidencySummary.Tier2Experts == 2 &&
                  hybridOk.HopTransportPlan != null && hybridOk.HopTransportPlan.Accepted &&
                  hybridOk.HopTransportPlan.Lane == H1TransportLane.OpenClPalPinnedHostPtr,
                  "V2 PlanHybridAsymmetricMoE combines H4 3-tier residency and H1 OpenCL PAL fast path");

            // Combined H4 + H1 Q8_0 cliff rescue via explicit hopSpecOverride (M=16, d=4096 FP16 = 128 KiB raw -> Q8_0 fits <= 64 KiB? Wait: 16*128*34 = 69632; M=12 -> 52224 <= 65536!).
            var hybridRescue = svc.PlanHybridAsymmetricMoE(
                in model, in budget, experts,
                hopSpecOverride: new HopPayloadSpec { BatchTokens = 12, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16 });
            Check(hybridRescue.Accepted && hybridRescue.HopTransportPlan.Q80RescuedPalCliff &&
                  hybridRescue.HopTransportPlan.Encoding == H1PayloadEncoding.GpuQ80Packed,
                  "V2 PlanHybridAsymmetricMoE supports H1 Q8_0 PAL cliff rescue");

            // Reject bad H4 router dtype (BF16).
            var badModel = model;
            badModel.RouterDtype = H4Dtype.Bf16;
            var hybridBadRouter = svc.PlanHybridAsymmetricMoE(in badModel, in budget, experts);
            Check(!hybridBadRouter.Accepted && hybridBadRouter.ResidencyStatus == H4Status.ErrRouterDtypeRejected &&
                  hybridBadRouter.RejectionCode == "h4_residency_failed",
                  "V2 PlanHybridAsymmetricMoE rejects BF16 router fail-closed");

            // Reject co-resident VRAM overflow in H1.
            var hybridVramFail = svc.PlanHybridAsymmetricMoE(
                in model, in budget, experts,
                hopSpecOverride: new HopPayloadSpec {
                    BatchTokens = 16, HiddenDim = 4096, ActivationDtype = H1ActivationDtype.Fp16,
                    CoResidentServerDetected = true, RequestedAdditionalAllocationMiB = 1500.0
                });
            Check(!hybridVramFail.Accepted && hybridVramFail.RejectionCode == "co_resident_vram_budget_exceeded",
                  "V2 PlanHybridAsymmetricMoE rejects H1 co-resident VRAM budget overrun");

            // Reject Q8_0 derived hop activation dtype without hopSpecOverride.
            var q8ActModel = model;
            q8ActModel.ActivationDtype = H4Dtype.Q8_0;
            var hybridBadAct = svc.PlanHybridAsymmetricMoE(in q8ActModel, in budget, experts);
            Check(!hybridBadAct.Accepted && hybridBadAct.RejectionCode == "unsupported_hop_activation_dtype",
                  "V2 PlanHybridAsymmetricMoE fails closed when H4 activation dtype cannot map to H1");

            // 3. M2 GGUF compatibility oracle with safe path validation.
            string ggufPath = Path.Combine(modelsDir, "valid-v2.gguf");
            WriteMinimalValidGgufV3(ggufPath);
            var gm2Ok = svc.AuditGgufModelCompatibility(ggufPath, allowedBaseDirectory: modelsDir);
            Check(gm2Ok.Verdict == Gm2PreflightVerdict.Pass && gm2Ok.Architecture == "qwen2",
                  "V2 AuditGgufModelCompatibility passes valid GGUF v3 file inside allowedBaseDirectory");

            Check(svc.AuditGgufModelCompatibility(Path.Combine(modelsDir, "..\\escape.gguf")).Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects path traversal");
            Check(svc.AuditGgufModelCompatibility(@"\\server\share\model.gguf").Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects UNC path");
            Check(svc.AuditGgufModelCompatibility(@"\\?\C:\models\m.gguf").Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects Windows device path");
            Check(svc.AuditGgufModelCompatibility(ggufPath + ":stream").Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects NTFS ADS path");
            Check(svc.AuditGgufModelCompatibility(ggufPath + "\0bad").Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects control chars in path");
            Check(svc.AuditGgufModelCompatibility(ggufPath, allowedBaseDirectory: bundleDir).Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects path escaping allowedBaseDirectory");
            Check(svc.AuditGgufModelCompatibility("").Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects empty path");

            // 4. K15 KVQSA routing gate & top-K via facade.
            var k15Off = svc.EvaluateKvqsaRoutingGate(new KvqGateConfig {
                CtxLen = 32768u, SlotCount = 1u, HostKvActive = true, PRecentTokens = 2048u
            });
            Check(k15Off.Status == KvqStatus.Ok && !k15Off.Decision.Enabled,
                  "V2 facade EvaluateKvqsaRoutingGate keeps 32K single-slot strictly OFF");

            var k15On = svc.EvaluateKvqsaRoutingGate(new KvqGateConfig {
                CtxLen = 131072u, SlotCount = 1u, HostKvActive = true, PRecentTokens = 2048u, WorkingBlocks = 1025u, DFlashActive = true
            });
            Check(k15On.Status == KvqStatus.Ok && k15On.Decision.Enabled && k15On.Decision.SplitKRequired &&
                  k15On.Decision.DFlashLm4AcceptanceWarning,
                  "V2 facade EvaluateKvqsaRoutingGate enables >=128K Host-KV with SplitK and DFlash warning");

            var fTag = new KvqIndexTag {
                Generation = 5UL, AbaTag = 2u, LayerId = 0u, CtxLen = 131072u, PageSize = 64u, NumPages = 2048u, PRecentTokens = 2048u
            };
            var fScores = new float[2048];
            for (int i = 0; i < 2048; i++) fScores[i] = i >= 2016 ? -50.0f : i * 0.5f;
            var fGate = new KvqGateConfig { CtxLen = 131072u, SlotCount = 1u, HostKvActive = true, PRecentTokens = 2048u };
            var k15Sel = svc.SelectKvqsaTopKPages(in fGate, in fTag, in fTag, fScores, 10u, KvqSelectOrder.AscPageId, includeSelectedScores: true);
            Check(k15Sel.Succeeded && k15Sel.Meta.TotalSelected == 42u && k15Sel.Meta.PinnedCount == 32u &&
                  k15Sel.SelectedPageIds.Length == 42 && k15Sel.SelectedScores.Length == 42 &&
                  k15Sel.SelectedPageIds[41] == 2047u && k15Sel.SelectedScores[41] == -50.0f,
                  "V2 facade SelectKvqsaTopKPages selects top older + unconditionally pinned tail");

            var staleTag = fTag; staleTag.Generation = 4UL;
            var k15Stale = svc.SelectKvqsaTopKPages(in fGate, in staleTag, in fTag, fScores, 10u);
            Check(!k15Stale.Succeeded && k15Stale.Status == KvqStatus.ErrStaleGeneration && k15Stale.SelectedPageIds.Length == 0,
                  "V2 facade SelectKvqsaTopKPages fails closed on stale generation");

            var k15BadLen = svc.SelectKvqsaTopKPages(in fGate, in fTag, in fTag, new float[10], 2u);
            Check(!k15BadLen.Succeeded && k15BadLen.Status == KvqStatus.ErrShapeMismatch,
                  "V2 facade SelectKvqsaTopKPages rejects mismatched score length before allocating");

            // 5. H6 Parallax sticky fleet router via facade with redaction.
            svc.StickyRouter.RegisterPeer(V2MakePeerCap("peer-fast", decodeTokS: 60.0), rttMs: 2.0, now: fakeClock);
            svc.StickyRouter.RegisterPeer(V2MakePeerCap("peer-slow", decodeTokS: 20.0), rttMs: 4.0, now: fakeClock);
            var h6Req = new H6RoutingRequest {
                ModelId = "qwen3-30b-a3b",
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    ["X-Arcane-Session-Id"] = secretSession
                }
            };
            var r1 = svc.RouteStickyFleetRequest(h6Req, now: fakeClock);
            var r2 = svc.RouteStickyFleetRequest(h6Req, now: fakeClock + 1.0);
            Check(r1.Succeeded && r1.Decision.PeerId == "peer-fast" && !r1.RedactedDiagnostic.Contains(secretSession) &&
                  r2.Succeeded && r2.Decision.PeerId == "peer-fast" && r2.Decision.StickyHit &&
                  !r2.RedactedDiagnostic.Contains(secretSession) && r2.RedactedDiagnostic.Contains("session_digest=sha256:"),
                  "V2 RouteStickyFleetRequest pins session via HMAC digest without leaking raw session ID");

            var rMiss = svc.RouteStickyFleetRequest(new H6RoutingRequest {
                ModelId = "missing-model-" + secretOpenAi,
                ClientSessionKey = secretSession
            }, now: fakeClock);
            Check(!rMiss.Succeeded && rMiss.ErrorCode == "no_eligible_peer" &&
                  !rMiss.ErrorMessage.Contains(secretOpenAi) && !rMiss.RedactedDiagnostic.Contains(secretOpenAi) &&
                  !rMiss.RedactedDiagnostic.Contains(secretSession),
                  "V2 RouteStickyFleetRequest scrubs secrets from failure diagnostics");

            // 6. IKC receipt verifier via facade.
            string goodScanJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":0,\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
            var ikcOk = svc.VerifyIkcReceipt(goodScanJson);
            Check(ikcOk.Verified && ikcOk.EffectiveStatus == "pass", "V2 VerifyIkcReceipt accepts clean zero-spill scan");

            string badScanJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":2,\"sgpr_spills\":0,\"spill_bytes\":16,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
            var ikcFail = svc.VerifyIkcReceipt(badScanJson);
            Check(!ikcFail.Verified && ikcFail.EffectiveStatus == "fail", "V2 VerifyIkcReceipt rejects non-zero spill despite pass status");

            string sha = H6ParallaxStickyRouterService.Sha256Hex("ikc-v2");
            string goodXvJson = "{\"suite_id\":\"IKCXV01\",\"manifest_sha256\":\"" + sha + "\",\"cases\":[" +
                "{\"case_id\":\"strict_fp32_same_vendor\",\"vendor\":\"intel\",\"status\":\"pass\",\"nonfinite_count\":0,\"sqnr_db\":60.0,\"bound_ratio\":0.1}," +
                "{\"case_id\":\"xe2_dpas\",\"vendor\":\"intel\",\"status\":\"pass\",\"nonfinite_count\":0,\"sqnr_db\":42.0,\"bound_ratio\":0.2}," +
                "{\"case_id\":\"rdna4_wmma\",\"vendor\":\"amd\",\"status\":\"pass\",\"nonfinite_count\":0,\"sqnr_db\":40.0,\"bound_ratio\":0.3}," +
                "{\"case_id\":\"cuda_mma_sm75\",\"vendor\":\"nvidia\",\"status\":\"pass\",\"nonfinite_count\":0,\"sqnr_db\":41.0,\"bound_ratio\":0.25}" +
                "]}";
            var xvOk = svc.VerifyIkcCrossVendorReceipt(goodXvJson);
            Check(xvOk.Verified && xvOk.PassedCases == 4, "V2 VerifyIkcCrossVendorReceipt accepts compliant IKCXV01 receipt");

            // 7. Secret-redacted SupportBundle export enriched with LastPreflight + BuildDiagnosticSummary.
            var bundle = svc.ExportRedactedSupportBundle(new SupportBundleExportRequest {
                IkcKernelScan = ikcOk,
                HopPlan = hybridRescue.HopTransportPlan,
                CustomNotes = new[] {
                    @"User path C:\Users\SecretAlice\models\a.gguf token=" + secretOpenAi,
                    "github=" + secretGithub + " aws=" + secretAws + " postgres://admin:SuperPw99@db.local/app"
                },
                LocalUserNameOverride = "SecretAlice"
            });
            Check(bundle.SecretLeakAuditPassed &&
                  bundle.PreflightSummary.Contains("status=") &&
                  bundle.IkcSummary.Contains("kernel_scan: verified=true") &&
                  bundle.HopAdvisorSummary.Contains("q80_rescue=true") &&
                  bundle.CanonicalSha256 == SupportBundleExporterService.ComputeCanonicalSha256(bundle),
                  "V2 ExportRedactedSupportBundle enriches with LastPreflight, IKC, H1 hop plan, and valid SHA-256");

            string combinedBundle = bundle.BundleJson + "\n" + bundle.BundleMarkdown;
            Check(!combinedBundle.Contains(secretOpenAi) &&
                  !combinedBundle.Contains(secretGithub) &&
                  !combinedBundle.Contains(secretAws) &&
                  !combinedBundle.Contains("SuperPw99") &&
                  !combinedBundle.Contains("SecretAlice"),
                  "V2 ExportRedactedSupportBundle has zero canary or username leakage");

            var writeRes = svc.WriteRedactedSupportBundle(bundleDir, new SupportBundleExportRequest {
                IkcKernelScan = ikcOk,
                CustomNotes = new[] { "note with " + secretOpenAi }
            }, allowedBaseDirectory: ws, fileStem: "v2-bundle");
            Check(writeRes.Written && File.Exists(writeRes.JsonPath) && File.Exists(writeRes.MarkdownPath) &&
                  !File.ReadAllText(writeRes.JsonPath).Contains(secretOpenAi),
                  "V2 WriteRedactedSupportBundle atomically writes redacted JSON + Markdown inside allowed root");

            var badWrite = svc.WriteRedactedSupportBundle(Path.Combine(ws, "..\\escape"), allowedBaseDirectory: ws);
            Check(!badWrite.Written && badWrite.ErrorCode == "blocked_path_traversal",
                  "V2 WriteRedactedSupportBundle rejects path traversal");

            // 8. Public JSON serialization & optional constructor injection check.
            var hybridJson = hybridRescue.ToPublicJsonObject() as IDictionary<string, object>;
            var routeJson = r2.ToPublicJsonObject() as IDictionary<string, object>;
            var selJson = k15Sel.ToPublicJsonObject() as IDictionary<string, object>;
            Check(hybridJson != null && (bool)hybridJson["accepted"] && hybridJson["hop_transport"] != null,
                  "V2 WorkbenchHybridMoEPlan.ToPublicJsonObject serializes combined H4+H1 summary");
            Check(routeJson != null && (bool)routeJson["sticky_hit"] && routeJson["session_digest"] != null &&
                  !((string)routeJson["redacted_diagnostic"]).Contains(secretSession),
                  "V2 WorkbenchStickyRouteResult.ToPublicJsonObject exposes digest without raw session secret");
            Check(selJson != null && (bool)selJson["succeeded"] && (uint)selJson["pinned_count"] == 32u,
                  "V2 KvqTopKResult.ToPublicJsonObject serializes selection metadata");

            // Check BiDi char rejection & missing file handling in AuditGgufModelCompatibility.
            Check(svc.AuditGgufModelCompatibility(Path.Combine(modelsDir, "bad\u202E.gguf")).Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility rejects BiDi override character in path");
            Check(svc.AuditGgufModelCompatibility(Path.Combine(modelsDir, "does-not-exist.gguf")).Verdict == Gm2PreflightVerdict.Fail,
                  "V2 AuditGgufModelCompatibility fails cleanly on missing file");

            // Check custom injection via constructor.
            var customIkc = new IkcReceiptVerifierService();
            var customHop = new H1HybridHopTransportAdvisor();
            var customBundle = new SupportBundleExporterService();
            using (var injected = new ArcaneWorkbenchServices(
                workspaceRoot: ws,
                ikcVerifier: customIkc,
                hopAdvisor: customHop,
                supportBundleExporter: customBundle,
                stickyRouter: customRouter)) {
                Check(injected.IkcVerifier == customIkc && injected.HopAdvisor == customHop &&
                      injected.SupportBundleExporter == customBundle && injected.StickyRouter == customRouter &&
                      injected.TurnCoordinator != null,
                      "V2 constructor preserves optional dependency injection for all new services");
            }

            // 9. Disposal guard across all new facade methods.
            svc.Dispose();
            svc.Dispose();
            Check(V1Throws<ObjectDisposedException>(() => svc.EvaluateNeverOomBudget(null)), "V2 Dispose guards EvaluateNeverOomBudget");
            Check(V1Throws<ObjectDisposedException>(() => svc.PlanHybridAsymmetricMoE(in model, in budget, experts)), "V2 Dispose guards PlanHybridAsymmetricMoE");
            Check(V1Throws<ObjectDisposedException>(() => svc.AuditGgufModelCompatibility(ggufPath)), "V2 Dispose guards AuditGgufModelCompatibility");
            Check(V1Throws<ObjectDisposedException>(() => svc.EvaluateKvqsaRoutingGate(in fGate)), "V2 Dispose guards EvaluateKvqsaRoutingGate");
            Check(V1Throws<ObjectDisposedException>(() => svc.SelectKvqsaTopKPages(in fGate, in fTag, in fTag, fScores, 1u)), "V2 Dispose guards SelectKvqsaTopKPages");
            Check(V1Throws<ObjectDisposedException>(() => svc.RouteStickyFleetRequest(h6Req)), "V2 Dispose guards RouteStickyFleetRequest");
            Check(V1Throws<ObjectDisposedException>(() => svc.VerifyIkcReceipt(goodScanJson)), "V2 Dispose guards VerifyIkcReceipt");
            Check(V1Throws<ObjectDisposedException>(() => svc.VerifyIkcCrossVendorReceipt(goodXvJson)), "V2 Dispose guards VerifyIkcCrossVendorReceipt");
            Check(V1Throws<ObjectDisposedException>(() => svc.ExportRedactedSupportBundle()), "V2 Dispose guards ExportRedactedSupportBundle");
            Check(V1Throws<ObjectDisposedException>(() => svc.WriteRedactedSupportBundle(bundleDir)), "V2 Dispose guards WriteRedactedSupportBundle");
        } finally {
            try { if (Directory.Exists(ws)) Directory.Delete(ws, recursive: true); } catch { }
        }
    }
}
