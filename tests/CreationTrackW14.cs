using ArcaneDesktop;
using System;
using System.IO;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW14Backend()
    {
        CheckW14M8TrapAndSlotPlanner();
        CheckW14M8ClampSoftmaxArgmax();
        CheckW14M8LastLoopKvGuardAndRingWrap();
        CheckW14M8GdpHouseholderAndZeroPadEquiv();
        CheckW14M8LoopDraftAndRejectionVerifier();
        CheckW14M9FootprintCrc32cAndMamba2Ssd();
        CheckW14M9CheckpointTamperAndPrefixReuse();
        CheckW14M9StreamingXmlToolParserAndBosGuard();
        CheckW14M10AliasFingerprintAndMitLicense();
        CheckW14M10KdaGdnChunkedWyAndCheckpoint();
        CheckW14M10SparseMlaIndexPoolAndPoisonGuard();
        CheckW14M10B70FootprintEstimator();
        CheckW14IkcIq3SLutsFp16AndDequantize();
        CheckW14IkcIq3SChunkParityAndFaultInjection();
        CheckW14IkcPrismMetaAndFwhtEquivalence();
        CheckW14WorkbenchFacadeAndDispose();
    }

    static bool W14Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static double[] W14RngArray(ref ulong state, int count, double scale)
    {
        var arr = new double[count];
        for (int i = 0; i < count; i++) {
            ulong r = IkcIq3sHadamardOracleService.SplitMix64Next(ref state) >> 11;
            double u = r * (1.0 / 9007199254740992.0);
            arr[i] = (2.0 * u - 1.0) * scale;
        }
        return arr;
    }

    static double W14MaxAbsDiff(double[] a, double[] b, int count = -1)
    {
        int n = count < 0 ? a.Length : count;
        double mx = 0.0;
        for (int i = 0; i < n; i++) {
            double d = Math.Abs(a[i] - b[i]);
            if (d > mx) mx = d;
        }
        return mx;
    }

    // =========================================================================
    // M8: NVIDIA Dory2.0-4B ("dory2")
    // =========================================================================

    static void CheckW14M8TrapAndSlotPlanner()
    {
        Check(M8Dory2GdpService.RealTotalLayers == 52u &&
              M8Dory2GdpService.RealNInputLayers + M8Dory2GdpService.RealNRecurrentLayers + M8Dory2GdpService.RealNOutputLayers == 52u,
              "W14 M8: real layer sum I(14)+R(24)+O(14)=52");
        Check(M8Dory2GdpService.RealNV == 96u && M8Dory2GdpService.RealDV == 32u &&
              M8Dory2GdpService.RealNK == 8u && M8Dory2GdpService.RealDK == 64u &&
              M8Dory2GdpService.RealMHh == 3u && M8Dory2GdpService.RealKConv == 4u,
              "W14 M8: real GDP head/Householder/conv constants");
        Check(M8Dory2GdpService.StatusStr(M8Status.Ok) == "M8_OK" &&
              M8Dory2GdpService.StatusStr(M8Status.ErrKvLeak) == "M8_ERR_KV_LEAK" &&
              M8Dory2GdpService.StatusStr(M8Status.ErrSpecMismatch) == "M8_ERR_SPEC_MISMATCH",
              "W14 M8: status string table matches C99");

        uint eff;
        bool trap;
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(4u, 0u, 4u, true, out eff, out trap) == M8Status.Ok && trap && eff == 2u,
              "W14 M8: num_loops=4 default trap detected and lowered to recommended 2");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(4u, 0u, 4u, false, out eff, out trap) == M8Status.Ok && trap && eff == 4u,
              "W14 M8: num_loops=4 trap still reported when keeping raw 4");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(4u, 3u, 4u, true, out eff, out trap) == M8Status.Ok && trap && eff == 3u,
              "W14 M8: explicit override 3 beats recommended default 2");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(2u, 0u, 4u, true, out eff, out trap) == M8Status.Ok && !trap && eff == 2u,
              "W14 M8: raw num_loops=2 does not trigger trap");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(0u, 0u, 4u, true, out eff, out trap) == M8Status.ErrBadLoopCount,
              "W14 M8: rejects raw k=0");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(5u, 0u, 4u, true, out eff, out trap) == M8Status.ErrBadLoopCount,
              "W14 M8: rejects raw k=5");
        Check(M8Dory2GdpService.ResolveNumLoopsTrap(2u, 3u, 2u, true, out eff, out trap) == M8Status.ErrBadLoopCount,
              "W14 M8: rejects override > max_loops");

        uint[] expectedVisits = { 52u, 76u, 100u, 124u };
        uint[] expectedPerAttn = { 6u, 9u, 12u, 15u };
        uint[] expectedGdp = { 23u, 34u, 45u, 56u };

        var req = new M8SlotPlanRequest {
            NInput = M8Dory2GdpService.RealNInputLayers,
            NRecurrent = M8Dory2GdpService.RealNRecurrentLayers,
            NOutput = M8Dory2GdpService.RealNOutputLayers,
            IGdp = M8Dory2GdpService.RealIGdp,
            IAttn = M8Dory2GdpService.RealIAttn,
            RGdp = M8Dory2GdpService.RealRGdp,
            RAttn = M8Dory2GdpService.RealRAttn,
            OGdp = M8Dory2GdpService.RealOGdp,
            OAttn = M8Dory2GdpService.RealOAttn,
            CtxLen = 32768UL,
            AttnKvBytesPerTok = 4096u
        };
        for (uint k = 1u; k <= 4u; k++) {
            req.NumLoops = k;
            req.KvMode = M8KvMode.PerLoop;
            M8SlotPlan pPer;
            Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out pPer) == M8Status.Ok &&
                  pPer.LayerVisits == expectedVisits[k - 1] &&
                  pPer.AttnSlots == expectedPerAttn[k - 1] &&
                  pPer.GdpSlots == expectedGdp[k - 1] &&
                  pPer.AttnKvBytesSaved == 0UL,
                  "W14 M8: per_loop slot plan exact for k=" + k);

            req.KvMode = M8KvMode.LastLoop;
            M8SlotPlan pLast;
            Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out pLast) == M8Status.Ok &&
                  pLast.AttnSlots == 6u &&
                  pLast.GdpSlots == expectedGdp[k - 1],
                  "W14 M8: last_loop keeps 6 attn slots and per-loop GDP slots for k=" + k);
            if (k == 4u) {
                Check(pLast.AttnKvBytesSaved == 1152UL * 1024UL * 1024UL,
                      "W14 M8: last_loop K=4 @ 32K FP16 saves exact 1152 MiB");
            }
        }

        req.NumLoops = 4u;
        req.KvMode = M8KvMode.LastLoop;
        req.CtxLen = 131072UL;
        M8SlotPlan p128;
        Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out p128) == M8Status.Ok &&
              p128.AttnKvBytesSaved == 4608UL * 1024UL * 1024UL,
              "W14 M8: last_loop K=4 @ 128K FP16 saves exact 4.50 GiB");
        req.CtxLen = 262144UL;
        M8SlotPlan p256;
        Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out p256) == M8Status.Ok &&
              p256.AttnKvBytesSaved == 9216UL * 1024UL * 1024UL,
              "W14 M8: last_loop K=4 @ 256K FP16 saves exact 9.00 GiB");
        req.CtxLen = ulong.MaxValue;
        M8SlotPlan pOvf;
        Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out pOvf) == M8Status.ErrOverflow,
              "W14 M8: slot planner rejects ulong overflow");
        req.CtxLen = 1024UL;
        req.KvMode = (M8KvMode)99;
        Check(M8Dory2GdpService.PlanKvAndGdpSlots(req, out pOvf) == M8Status.ErrBadKvMode,
              "W14 M8: slot planner rejects invalid kv_mode");

        M8Dory2Config badCfg = M8Dory2GdpService.SynthDefaultConfig();
        Check(M8Dory2GdpService.ValidateConfig(badCfg) == M8Status.Ok, "W14 M8: synth default cfg valid");
        badCfg.DV = badCfg.DK + 1u;
        Check(M8Dory2GdpService.ValidateConfig(badCfg) == M8Status.ErrBadCfg, "W14 M8: rejects d_v > d_k");
        badCfg = M8Dory2GdpService.SynthDefaultConfig();
        badCfg.RmsEps = double.NaN;
        Check(M8Dory2GdpService.ValidateConfig(badCfg) == M8Status.ErrBadCfg, "W14 M8: rejects NaN rms_eps");
    }

    static void CheckW14M8ClampSoftmaxArgmax()
    {
        float uOut;
        bool clamped;
        float oneMinusEps = NextGenMathHelpers.U32ToF32(M8Dory2GdpService.BitsOneMinusEps);
        Check(M8Dory2GdpService.ClampUnitF32(1.0f, out uOut, out clamped) == M8Status.Ok &&
              clamped && NextGenMathHelpers.F32ToU32(uOut) == M8Dory2GdpService.BitsOneMinusEps,
              "W14 M8: clamp 1.0f -> 0x3F7FFFFFu");
        Check(M8Dory2GdpService.ClampUnitF32(-0.0f, out uOut, out clamped) == M8Status.Ok &&
              !clamped && NextGenMathHelpers.F32ToU32(uOut) == M8Dory2GdpService.BitsPosZero,
              "W14 M8: clamp canonicalizes -0.0f -> +0.0f");
        Check(M8Dory2GdpService.ClampUnitF32(oneMinusEps, out uOut, out clamped) == M8Status.Ok &&
              !clamped && uOut == oneMinusEps,
              "W14 M8: clamp keeps exact 0x1.fffffep-1f unclamped");
        Check(M8Dory2GdpService.ClampUnitF32(float.NaN, out uOut, out clamped) == M8Status.ErrNonFinite,
              "W14 M8: clamp rejects NaN");
        Check(M8Dory2GdpService.ClampUnitF32(float.PositiveInfinity, out uOut, out clamped) == M8Status.ErrNonFinite,
              "W14 M8: clamp rejects +Inf");
        Check(M8Dory2GdpService.ClampUnitF32(-0.01f, out uOut, out clamped) == M8Status.ErrBadProb,
              "W14 M8: clamp rejects < 0");
        Check(M8Dory2GdpService.ClampUnitF32(1.01f, out uOut, out clamped) == M8Status.ErrBadProb,
              "W14 M8: clamp rejects > 1");

        double[] logits = { -1.0, 0.5, 2.0, 2.0 };
        var probs = new double[4];
        Check(M8Dory2GdpService.SoftmaxTempFp64(logits, 4u, 0.7, probs) == M8Status.Ok,
              "W14 M8: softmax T=0.7 succeeds");
        double sum = 0.0;
        for (int i = 0; i < 4; i++) sum += probs[i];
        Check(Math.Abs(sum - 1.0) < 1e-15 && Math.Abs(probs[2] - probs[3]) < 1e-15,
              "W14 M8: softmax sums to 1 and preserves ties");
        Check(M8Dory2GdpService.SoftmaxTempFp64(logits, 4u, 0.0, probs) == M8Status.ErrBadCfg,
              "W14 M8: softmax rejects temp <= 0");
        Check(M8Dory2GdpService.SoftmaxTempFp64(new[] { 0.0, double.NaN }, 2u, 1.0, probs) == M8Status.ErrNonFinite,
              "W14 M8: softmax rejects NaN logit");

        uint tok;
        Check(M8Dory2GdpService.ArgmaxFp64(logits, 4u, out tok) == M8Status.Ok && tok == 2u,
              "W14 M8: argmax breaks ties by lowest token ID");
        Check(M8Dory2GdpService.ArgmaxFp64(new[] { -0.0, 0.0 }, 2u, out tok) == M8Status.Ok && tok == 0u,
              "W14 M8: argmax canonicalizes -0.0 == +0.0");
        Check(M8Dory2GdpService.ArgmaxFp64(new[] { 0.0, double.PositiveInfinity }, 2u, out tok) == M8Status.ErrNonFinite,
              "W14 M8: argmax rejects +Inf");
    }

    static void CheckW14M8LastLoopKvGuardAndRingWrap()
    {
        var kv = new M8LastLoopKvGuard();
        Check(M8Dory2GdpService.KvGuardInit(kv, M8KvMode.LastLoop, 4u, 4u, false) == M8Status.Ok,
              "W14 M8: linear last_loop KV guard init");
        double[] k0 = { 1, 2, 3, 4 };
        double[] v0 = { 5, 6, 7, 8 };
        double[] k1 = { 10, 20, 30, 40 };
        double[] v1 = { 50, 60, 70, 80 };
        double[] k2 = { 100, 200, 300, 400 };
        double[] v2 = { 500, 600, 700, 800 };

        Check(M8Dory2GdpService.KvWriteDirectChecked(kv, 0u, 0u, 4u, 4u, k0, v0) == M8Status.ErrKvLeak,
              "W14 M8: direct write from intermediate loop rejected with M8_ERR_KV_LEAK");
        Check(M8Dory2GdpService.KvStageLoop(kv, 0u, 0u, 4u, 4u, k0, v0) == M8Status.Ok,
              "W14 M8: stage loop 0 OK");
        ulong dBefore;
        Check(M8Dory2GdpService.KvFinalDigest(kv, out dBefore) == M8Status.Ok, "W14 M8: digest before commit");
        Check(M8Dory2GdpService.KvCommitFinalLoop(kv, 0u, 0u, 4u, 4u) == M8Status.ErrKvLeak,
              "W14 M8: commit loop 0 rejected with M8_ERR_KV_LEAK");
        ulong dAfterLeak;
        Check(M8Dory2GdpService.KvFinalDigest(kv, out dAfterLeak) == M8Status.Ok && dAfterLeak == dBefore,
              "W14 M8: finalized KV unchanged after rejected intermediate commit");

        double[] rk, rv;
        int roff;
        Check(M8Dory2GdpService.KvReadForAttn(kv, 0u, 0u, out rk, out rv, out roff) == M8Status.Ok &&
              rk[roff] == 1.0 && rv[roff] == 5.0,
              "W14 M8: read-for-attn sees active stage for query_pos");
        Check(M8Dory2GdpService.KvStageLoop(kv, 0u, 3u, 4u, 4u, k1, v1) == M8Status.Ok,
              "W14 M8: stage final loop 3 OK");
        Check(M8Dory2GdpService.KvCommitFinalLoop(kv, 0u, 2u, 4u, 4u) == M8Status.ErrKvLeak,
              "W14 M8: commit loop 2 rejected");
        Check(M8Dory2GdpService.KvCommitFinalLoop(kv, 0u, 3u, 4u, 4u) == M8Status.Ok && kv.CommittedLen == 1u,
              "W14 M8: commit final loop 3 advances watermark to 1");
        Check(M8Dory2GdpService.KvWriteDirectChecked(kv, 0u, 3u, 4u, 4u, k2, v2) == M8Status.ErrKvLeak,
              "W14 M8: overwrite finalized prior slot rejected");
        Check(M8Dory2GdpService.KvStageLoop(kv, 2u, 0u, 4u, 4u, k2, v2) == M8Status.ErrBadPos,
              "W14 M8: non-contiguous pos skip rejected");
        Check(M8Dory2GdpService.KvCommitFinalLoop(kv, 1u, 3u, 4u, 4u) == M8Status.ErrKvCommitOrder,
              "W14 M8: commit without matching stage rejected");
        Check(M8Dory2GdpService.KvStageLoop(kv, 1u, 0u, 4u, 4u, new[] { double.NaN, 0, 0, 0 }, v0) == M8Status.ErrNonFinite,
              "W14 M8: stage rejects NaN vector");
        Check(kv.LeakRejects == 4UL && kv.OobRejects == 1UL, "W14 M8: audit counters exact");

        for (uint p = 1u; p < 4u; p++) {
            Check(M8Dory2GdpService.KvWriteDirectChecked(kv, p, 3u, 4u, 4u, k1, v1) == M8Status.Ok,
                  "W14 M8: fill linear slot " + p);
        }
        Check(M8Dory2GdpService.KvWriteDirectChecked(kv, 4u, 3u, 4u, 4u, k2, v2) == M8Status.ErrBadPos,
              "W14 M8: linear mode rejects pos == kv_cap");

        // Ring wrap mode
        var ring = new M8LastLoopKvGuard();
        Check(M8Dory2GdpService.KvGuardInit(ring, M8KvMode.LastLoop, 2u, 3u, true) == M8Status.Ok,
              "W14 M8: ring mode init");
        for (uint p = 0u; p < 5u; p++) {
            Check(M8Dory2GdpService.KvWriteDirectChecked(ring, p, 1u, 2u, 4u, new[] { (double)p, p + 0.5 }, new[] { (double)p * 2, 1.0 }) == M8Status.Ok,
                  "W14 M8: ring commit pos " + p);
        }
        Check(ring.RingWraps == 2UL && ring.ValidStart == 2u && ring.CommittedLen == 5u,
              "W14 M8: ring wrap count and valid_start exact");
        Check(M8Dory2GdpService.KvReadForAttn(ring, 5u, 1u, out rk, out rv, out roff) == M8Status.ErrBadPos,
              "W14 M8: evicted token read rejected");
        Check(M8Dory2GdpService.KvTruncate(ring, 1u) == M8Status.ErrBadPos,
              "W14 M8: truncate below valid_start rejected");
        Check(M8Dory2GdpService.KvTruncate(ring, 3u) == M8Status.Ok && ring.CommittedLen == 3u,
              "W14 M8: truncate to live watermark succeeds");
    }

    static void CheckW14M8GdpHouseholderAndZeroPadEquiv()
    {
        var cfg = new M8Dory2Config {
            H = 8u, Ffn = 16u, Vocab = 16u, NInput = 1u, NRecurrent = 1u, NOutput = 1u,
            NV = 4u, DV = 32u, NK = 2u, DK = 64u, KConv = 4u, MHh = 3u,
            NQ = 4u, NKv = 2u, HeadDim = 8u, CondH = 4u, Rank = 4u, MaxLoops = 4u,
            RmsEps = 1e-5, L2Eps = 1e-6
        };
        Check(M8Dory2GdpService.ValidateConfig(cfg) == M8Status.Ok, "W14 M8: grouped rectangular GDP cfg valid");
        int convDim = 3 * 4 * 32 + 3 * 2 * 64 + 2 * 64; // 896
        ulong rng = 0xD0210001UL;
        var w = new M8GdpWeights {
            GdpQ = W14RngArray(ref rng, 8 * 128, 0.2),
            GdpK = W14RngArray(ref rng, 8 * 3 * 128, 0.18),
            GdpV = W14RngArray(ref rng, 8 * 3 * 128, 0.2),
            GdpZ = W14RngArray(ref rng, 8 * 128, 0.2),
            GdpA = W14RngArray(ref rng, 8 * 4, 0.2),
            GdpB = W14RngArray(ref rng, 8 * 3 * 4, 0.2),
            SsmConv1d = W14RngArray(ref rng, convDim * 4, 0.2),
            SsmALog = new[] { -0.7, -0.5, -0.9, -0.6 },
            SsmDtBias = new[] { 0.1, 0.2, 0.0, -0.1 },
            SsmNorm = new double[128],
            SsmOut = W14RngArray(ref rng, 128 * 8, 0.2)
        };
        for (int i = 0; i < 128; i++) w.SsmNorm[i] = 1.0;

        var sNat = new double[4 * 64 * 32];
        var sPad = new double[4 * 64 * 32];
        var cNat = new double[4 * convDim];
        var cPad = new double[4 * convDim];
        var yNat = new double[8];
        var yPad = new double[8];

        for (int t = 0; t < 4; t++) {
            double[] xt = W14RngArray(ref rng, 8, 0.5);
            Check(M8Dory2GdpService.GdpHouseholderStepFp64(cfg, xt, sNat, 0, cNat, 0, w, false, yNat, sNat, 0, cNat, 0) == M8Status.Ok,
                  "W14 M8: native rect GDP step t=" + t);
            Check(M8Dory2GdpService.GdpHouseholderStepFp64(cfg, xt, sPad, 0, cPad, 0, w, true, yPad, sPad, 0, cPad, 0) == M8Status.Ok,
                  "W14 M8: zero-pad-v GDP step t=" + t);
            Check(W14MaxAbsDiff(yNat, yPad) < 1e-14 && W14MaxAbsDiff(sNat, sPad) < 1e-14,
                  "W14 M8: native [64,32] matches zero-pad [64,64] <1e-14 at t=" + t);
        }

        // Fail-closed NaN input leaves output & state untouched
        var ySentinel = new double[8];
        for (int i = 0; i < 8; i++) ySentinel[i] = 42.0;
        var sSnap = (double[])sNat.Clone();
        double[] nanX = { double.NaN, 0, 0, 0, 0, 0, 0, 0 };
        Check(M8Dory2GdpService.GdpHouseholderStepFp64(cfg, nanX, sNat, 0, cNat, 0, w, false, ySentinel, sNat, 0, cNat, 0) == M8Status.ErrNonFinite &&
              ySentinel[0] == 42.0 && W14MaxAbsDiff(sNat, sSnap) == 0.0,
              "W14 M8: NaN GDP input fails closed without mutating outputs or state");

        // Elastic looped block step rejects k=0 and k=5
        var loopS = new double[4 * sNat.Length];
        var loopC = new double[4 * cNat.Length];
        double[] x0 = W14RngArray(ref rng, 8, 0.3);
        Check(M8Dory2GdpService.GdpLoopedBlockStepFp64(cfg, 0u, x0, w, loopS, loopC, ySentinel) == M8Status.ErrBadLoopCount,
              "W14 M8: looped GDP rejects k=0");
        Check(M8Dory2GdpService.GdpLoopedBlockStepFp64(cfg, 5u, x0, w, loopS, loopC, ySentinel) == M8Status.ErrBadLoopCount,
              "W14 M8: looped GDP rejects k=5");
        Check(M8Dory2GdpService.GdpLoopedBlockStepFp64(cfg, 3u, x0, w, loopS, loopC, yNat) == M8Status.Ok,
              "W14 M8: looped GDP k=3 succeeds");
    }

    static void CheckW14M8LoopDraftAndRejectionVerifier()
    {
        M8SynthModel modelDiv = M8Dory2GdpService.InitSynthModel(0xA1B2C3D4UL, true);
        M8SynthModel modelZero = M8Dory2GdpService.InitSynthModel(0xA1B2C3D4UL, false);
        uint[] prompt = { 1u, 3u, 7u };

        uint[] gammas = { 1u, 2u, 4u };
        M8KvMode[] modes = { M8KvMode.PerLoop, M8KvMode.LastLoop };
        foreach (M8KvMode mode in modes) {
            foreach (uint g in gammas) {
                uint[] refT, specT;
                M8LoopDraftStats st;
                Check(M8Dory2GdpService.VerifyLoopDraftGreedyEq(modelDiv, prompt, 6u, g, 1u, 4u, mode, false, out refT, out specT, out st) == M8Status.Ok &&
                      st.NdiffVsBaseline == 0u && st.InputSharedLayers == 3u,
                      "W14 M8: loop_draft ndiff==0 (div, mode=" + mode + ", gamma=" + g + ")");
                Check(M8Dory2GdpService.VerifyLoopDraftGreedyEq(modelZero, prompt, 6u, g, 1u, 4u, mode, false, out refT, out specT, out st) == M8Status.Ok &&
                      st.NdiffVsBaseline == 0u,
                      "W14 M8: loop_draft ndiff==0 (zero-cond, mode=" + mode + ", gamma=" + g + ")");
            }
        }

        // Negative control: inject_bad_rollback must either trigger mismatch on divergent model or verify nonzero rollbacks
        bool caughtBadRollback = false;
        for (ulong seed = 1UL; seed <= 12UL; seed++) {
            M8SynthModel md = M8Dory2GdpService.InitSynthModel(seed * 0x9E37UL, true);
            uint[] refT, specT;
            M8LoopDraftStats st;
            M8Status rc = M8Dory2GdpService.VerifyLoopDraftGreedyEq(md, prompt, 10u, 3u, 1u, 4u, M8KvMode.LastLoop, true, out refT, out specT, out st);
            if (rc == M8Status.ErrSpecMismatch && st.NdiffVsBaseline > 0u) {
                caughtBadRollback = true;
                break;
            }
        }
        Check(caughtBadRollback, "W14 M8: inject_bad_rollback negative control caught as M8_ERR_SPEC_MISMATCH");

        // T=0 safe zero-draft helper
        uint accepted, emit;
        bool hasCorr;
        Check(M8Dory2GdpService.SpecVerifyDraftSeqT0(null, 0u, new[] { 9u }, out accepted, out emit, out hasCorr) == M8Status.Ok &&
              accepted == 0u && emit == 9u && hasCorr,
              "W14 M8: T=0 zero-draft safe path emits target_tokens[0] without touching null draft");
        Check(M8Dory2GdpService.SpecVerifyDraftSeqT0(new[] { 1u, 2u }, 2u, new[] { 1u, 2u, 5u }, out accepted, out emit, out hasCorr) == M8Status.Ok &&
              accepted == 2u && emit == 5u && !hasCorr,
              "W14 M8: T=0 full accept emits bonus token");
        Check(M8Dory2GdpService.SpecVerifyDraftSeqT0(new[] { 1u, 9u }, 2u, new[] { 1u, 4u, 5u }, out accepted, out emit, out hasCorr) == M8Status.Ok &&
              accepted == 1u && emit == 4u && hasCorr,
              "W14 M8: T=0 partial reject emits correction token");

        // T>0 scalar + full rejection math
        bool acc, uClamp;
        float uUsed;
        Check(M8Dory2GdpService.SpecRejectScalarF32(0.5f, 0.0f, 0.1f, out acc, out uUsed, out uClamp) == M8Status.Ok && !acc,
              "W14 M8: scalar reject handles q_draft==0 safely without div-by-zero");
        Check(M8Dory2GdpService.SpecRejectScalarF32(0.4f, 0.8f, 1.0f, out acc, out uUsed, out uClamp) == M8Status.Ok &&
              !acc && uClamp && NextGenMathHelpers.F32ToU32(uUsed) == M8Dory2GdpService.BitsOneMinusEps,
              "W14 M8: scalar reject clamps u=1.0f -> 0x3F7FFFFFu");

        double[] pTgt = { 0.1, 0.6, 0.3 };
        double[] qZero = { 0.0, 0.0, 0.0 };
        M8SpecRejectResult rej;
        Check(M8Dory2GdpService.SpecRejectStepFp64(3u, 1u, pTgt, qZero, 1.0f, 0.5f, out rej) == M8Status.Ok &&
              !rej.Accepted && rej.ZeroDraftSafePath && rej.UAcceptClamped && Math.Abs(rej.ResidualMass - 1.0) < 1e-12,
              "W14 M8: full reject handles all-zero draft safely and clamps u");
        double[] qD = { 0.5, 0.2, 0.3 };
        Check(M8Dory2GdpService.SpecRejectStepFp64(3u, 1u, pTgt, qD, 0.9f, 0.5f, out rej) == M8Status.Ok &&
              rej.Accepted && rej.AcceptProb == 1.0 && rej.EmittedTokenId == 1u,
              "W14 M8: full reject accepts when p[d] >= q[d]");
        Check(M8Dory2GdpService.SpecRejectStepFp64(3u, 0u, pTgt, qD, 0.5f, 0.5f, out rej) == M8Status.Ok &&
              !rej.Accepted && Math.Abs(rej.AcceptProb - 0.2) < 1e-12 && rej.EmittedTokenId == 1u,
              "W14 M8: full reject resamples residual max(0, p-q) accurately");
    }

    // =========================================================================
    // M9: Nemotron Cascade-3 30B-A3B ("nemotron_h" / "nemotron_h_moe")
    // =========================================================================

    static M9Mamba2Weights W14MakeM9Weights(M9Mamba2Config cfg, ulong seed)
    {
        M9Mamba2Dims d;
        M9NemotronHService.ValidateMamba2Config(cfg, out d);
        var w = new M9Mamba2Weights {
            SsmIn = W14RngArray(ref seed, d.SsmInElems, 0.2),
            SsmConv1dW = W14RngArray(ref seed, d.ConvWElems, 0.25),
            SsmConv1dB = cfg.UseConvBias ? W14RngArray(ref seed, d.ConvDim, 0.1) : null,
            SsmDtBias = W14RngArray(ref seed, (int)cfg.NHead, 0.1),
            SsmA = new double[cfg.NHead],
            SsmD = W14RngArray(ref seed, (int)cfg.NHead, 0.2),
            SsmNorm = new double[cfg.InnerSize],
            SsmOut = W14RngArray(ref seed, d.SsmOutElems, 0.2)
        };
        for (int i = 0; i < cfg.NHead; i++) w.SsmA[i] = -0.3 - 0.1 * i;
        for (int i = 0; i < cfg.InnerSize; i++) w.SsmNorm[i] = 1.0;
        return w;
    }

    static void CheckW14M9FootprintCrc32cAndMamba2Ssd()
    {
        byte[] rfcVec = Encoding.ASCII.GetBytes("123456789");
        Check(NextGenMathHelpers.Crc32c(rfcVec, 0, rfcVec.Length) == 0xE3069283u,
              "W14 M9: RFC 3720 CRC-32C('123456789') == 0xE3069283");

        M9Cascade3StateFootprint fp = M9NemotronHService.Cascade3RealStateBytes();
        Check(fp.ConvElemsPerLayer == 18432UL && fp.SsmElemsPerLayer == 524288UL &&
              fp.F16BytesAll23L == 24965120UL && fp.F32BytesAll23L == 49930240UL &&
              fp.F64BytesAll23L == 99860480UL && fp.CkptBytesAll23LF64 == 99862320UL,
              "W14 M9: Cascade-3 23L analytical state bytes exact");
        Check(M9NemotronHService.StatusStr(M9Status.Ok) == "M9_OK" &&
              M9NemotronHService.StatusStr(M9Status.ErrXmlLeadingBos) == "M9_ERR_XML_LEADING_BOS" &&
              M9NemotronHService.StatusStr(M9Status.ErrCkptBadPayloadCrc) == "M9_ERR_CKPT_BAD_PAYLOAD_CRC",
              "W14 M9: status strings match C99");

        var cfg = new M9Mamba2Config {
            DModel = 6u, InnerSize = 16u, NGroups = 2u, DState = 3u, NHead = 8u, KConv = 4u,
            LayerId = 7u, RmsEps = 1e-5, UseConvBias = true, RequireNegA = true, ClampDt = false
        };
        M9Mamba2Weights w = W14MakeM9Weights(cfg, 0xC3001234UL);
        M9Mamba2State stSeq;
        M9Mamba2State stSsd;
        M9Status initSeq = M9NemotronHService.InitState(cfg, out stSeq);
        M9Status initSsd = M9NemotronHService.InitState(cfg, out stSsd);
        Check(initSeq == M9Status.Ok && initSsd == M9Status.Ok,
              "W14 M9: Mamba-2 state init");

        ulong xSeed = 0xC3005678UL;
        int seqLen = 11; // partial tail chunk for chunkSize=4
        double[] xSeq = W14RngArray(ref xSeed, seqLen * (int)cfg.DModel, 0.35);
        var ySeq = new double[seqLen * (int)cfg.DModel];
        var ySsd = new double[seqLen * (int)cfg.DModel];

        Check(M9NemotronHService.ForwardSeqFp64(cfg, w, stSeq, xSeq, seqLen, ySeq) == M9Status.Ok,
              "W14 M9: sequential Mamba-2 forward OK");
        Check(M9NemotronHService.ForwardSsdChunkedFp64(cfg, w, stSsd, xSeq, seqLen, 4u, ySsd) == M9Status.Ok,
              "W14 M9: chunkwise SSD forward with tail chunk OK");
        Check(W14MaxAbsDiff(ySeq, ySsd) < 1e-13 &&
              W14MaxAbsDiff(stSeq.SsmState, stSsd.SsmState) < 1e-13 &&
              stSeq.ConvHead == stSsd.ConvHead && stSeq.TokensProcessed == 11UL && stSsd.TokensProcessed == 11UL,
              "W14 M9: chunkwise SSD matches sequential M=1 <1e-13 incl. tail chunk");

        // Reject positive ssm_a when RequireNegA is true, and NaN input without mutating state
        var badW = W14MakeM9Weights(cfg, 0xC3001234UL);
        badW.SsmA[0] = 0.25;
        Check(M9NemotronHService.StepFp64(cfg, badW, stSeq, xSeq, 0, new double[6], 0) == M9Status.ErrBadCfg,
              "W14 M9: rejects positive ssm_a when RequireNegA=true");
        var snapSsm = (double[])stSeq.SsmState.Clone();
        uint snapHead = stSeq.ConvHead;
        ulong snapTok = stSeq.TokensProcessed;
        Check(M9NemotronHService.StepFp64(cfg, w, stSeq, new[] { 0.0, double.NaN, 0, 0, 0, 0 }, 0, new double[6], 0) == M9Status.ErrNonFinite &&
              stSeq.ConvHead == snapHead && stSeq.TokensProcessed == snapTok && W14MaxAbsDiff(stSeq.SsmState, snapSsm) == 0.0,
              "W14 M9: NaN input fails closed without mutating state");

        // k_conv == 1 edge case (zero conv_ring elems)
        var cfg1 = new M9Mamba2Config {
            DModel = 4u, InnerSize = 4u, NGroups = 2u, DState = 2u, NHead = 2u, KConv = 1u,
            LayerId = 0u, RmsEps = 1e-5, UseConvBias = false
        };
        M9Mamba2State st1;
        Check(M9NemotronHService.InitState(cfg1, out st1) == M9Status.Ok && st1.ConvRing.Length == 0,
              "W14 M9: k_conv=1 initializes zero-length conv ring cleanly");
    }

    static void CheckW14M9CheckpointTamperAndPrefixReuse()
    {
        var cfg = new M9Mamba2Config {
            DModel = 4u, InnerSize = 4u, NGroups = 2u, DState = 2u, NHead = 2u, KConv = 4u,
            LayerId = 3u, RmsEps = 1e-5, UseConvBias = true, RequireNegA = true
        };
        M9Mamba2Weights w = W14MakeM9Weights(cfg, 0x99001122UL);
        M9Mamba2State stCont, stA, stRest;
        M9NemotronHService.InitState(cfg, out stCont);
        M9NemotronHService.InitState(cfg, out stA);
        M9NemotronHService.InitState(cfg, out stRest);

        ulong seed = 0x99003344UL;
        double[] xAB = W14RngArray(ref seed, 9 * 4, 0.3);
        var yCont = new double[9 * 4];
        var yA = new double[4 * 4];
        var yB = new double[5 * 4];
        Check(M9NemotronHService.ForwardSeqFp64(cfg, w, stCont, xAB, 9, yCont) == M9Status.Ok, "W14 M9: continuous A+B");
        Check(M9NemotronHService.ForwardSeqFp64(cfg, w, stA, xAB, 4, yA) == M9Status.Ok, "W14 M9: prefix A");
        stA.Generation = 42UL;
        byte[] blob;
        Check(M9NemotronHService.CkptSave(cfg, stA, out blob) == M9Status.Ok, "W14 M9: checkpoint save OK");
        int expectedSz;
        Check(M9NemotronHService.CkptSizeBytes(cfg, out expectedSz) == M9Status.Ok && blob.Length == expectedSz,
              "W14 M9: checkpoint size exact");

        var exp = new M9CkptExpect { CheckLayerId = true, LayerId = 3u, CheckTokens = true, TokensProcessed = 4UL, CheckGeneration = true, Generation = 42UL };
        Check(M9NemotronHService.CkptRestore(cfg, blob, exp, stRest) == M9Status.Ok &&
              M9NemotronHService.StateBitEqual(cfg, stA, stRest),
              "W14 M9: checkpoint restore bit-exact");

        // Advance restored state by B and verify bit-exact match with continuous A+B
        double[] xB = new double[5 * 4];
        Buffer.BlockCopy(xAB, 4 * 4 * 8, xB, 0, xB.Length * 8);
        Check(M9NemotronHService.ForwardSeqFp64(cfg, w, stRest, xB, 5, yB) == M9Status.Ok, "W14 M9: suffix B");
        bool exactY = true;
        for (int i = 0; i < yB.Length; i++) {
            if (NextGenMathHelpers.F64ToU64(yB[i]) != NextGenMathHelpers.F64ToU64(yCont[4 * 4 + i])) exactY = false;
        }
        Check(exactY && M9NemotronHService.StateBitEqual(cfg, stCont, stRest) == false &&
              W14MaxAbsDiff(stCont.SsmState, stRest.SsmState) == 0.0 && stCont.ConvHead == stRest.ConvHead,
              "W14 M9: prefix-reuse outputs and SSM state match bit-for-bit (generation differs)");

        // Negative controls: magic, version, header CRC, payload CRC, truncation, trailing bytes, expect mismatch, non-finite payload
        var sentinelState = new double[stRest.SsmState.Length];
        for (int i = 0; i < sentinelState.Length; i++) sentinelState[i] = 7.5;
        stRest.SsmState = (double[])sentinelState.Clone();

        byte[] bad = (byte[])blob.Clone(); bad[0] ^= 0xFF;
        Check(M9NemotronHService.CkptRestore(cfg, bad, null, stRest) == M9Status.ErrCkptBadMagic, "W14 M9: bad magic rejected");
        bad = (byte[])blob.Clone(); bad[4] = 2;
        Check(M9NemotronHService.CkptRestore(cfg, bad, null, stRest) == M9Status.ErrCkptBadVersion, "W14 M9: bad version rejected");
        bad = (byte[])blob.Clone(); bad[16] ^= 1;
        Check(M9NemotronHService.CkptRestore(cfg, bad, null, stRest) == M9Status.ErrCkptBadHdrCrc, "W14 M9: tampered header CRC rejected");
        bad = (byte[])blob.Clone(); bad[blob.Length - 1] ^= 1;
        Check(M9NemotronHService.CkptRestore(cfg, bad, null, stRest) == M9Status.ErrCkptBadPayloadCrc, "W14 M9: tampered payload CRC rejected");
        byte[] trunc = new byte[blob.Length - 1]; Buffer.BlockCopy(blob, 0, trunc, 0, trunc.Length);
        Check(M9NemotronHService.CkptRestore(cfg, trunc, null, stRest) == M9Status.ErrCkptTruncated, "W14 M9: truncated blob rejected");
        byte[] trail = new byte[blob.Length + 1]; Buffer.BlockCopy(blob, 0, trail, 0, blob.Length);
        Check(M9NemotronHService.CkptRestore(cfg, trail, null, stRest) == M9Status.ErrCkptTrailingBytes, "W14 M9: trailing byte rejected");
        Check(M9NemotronHService.CkptRestore(cfg, blob, new M9CkptExpect { CheckGeneration = true, Generation = 99UL }, stRest) == M9Status.ErrCkptExpectMismatch,
              "W14 M9: expect generation mismatch rejected");

        // Re-sign CRC over a NaN payload word and verify fail-closed ErrCkptNonFinite
        bad = (byte[])blob.Clone();
        NextGenMathHelpers.WriteU64Le(bad, 80, 0x7FF8000000000000UL);
        uint newPayCrc = NextGenMathHelpers.Crc32c(bad, 80, bad.Length - 80);
        NextGenMathHelpers.WriteU32Le(bad, 72, newPayCrc);
        uint newHdrCrc = NextGenMathHelpers.Crc32c(bad, 0, 76);
        NextGenMathHelpers.WriteU32Le(bad, 76, newHdrCrc);
        Check(M9NemotronHService.CkptRestore(cfg, bad, null, stRest) == M9Status.ErrCkptNonFinite &&
              W14MaxAbsDiff(stRest.SsmState, sentinelState) == 0.0,
              "W14 M9: NaN payload word rejected without mutating dst state");
    }

    static void CheckW14M9StreamingXmlToolParserAndBosGuard()
    {
        Check(M9NemotronHService.CheckPromptNoBos("<|im_start|>user\nhi<|im_end|>") == M9Status.Ok,
              "W14 M9: valid Cascade-3 prompt passes no-BOS check");
        Check(M9NemotronHService.CheckPromptNoBos("<s><|im_start|>user") == M9Status.ErrXmlLeadingBos,
              "W14 M9: leading <s> BOS rejected");
        Check(M9NemotronHService.CheckPromptNoBos("plain prompt") == M9Status.ErrXmlBadSyntax,
              "W14 M9: prompt missing <|im_start|> rejected");
        Check(M9NemotronHService.CheckPromptNoBos("") == M9Status.ErrBadLen,
              "W14 M9: empty prompt rejected");

        // Happy path fed 1 byte at a time across multi-byte UTF-8 and \r\n framing
        string turn = "<think>Check weather</think>Sure!\n" +
                      "<tool_call>\n" +
                      "<function=get_weather>\n" +
                      "<parameter=city>\r\nParis\r\n</parameter>\n" +
                      "<parameter=meta>{\"unit\":\"c\"}</parameter>\n" +
                      "<parameter=tags>[\"now\"]</parameter>\n" +
                      "<parameter=verbose>true</parameter>\n" +
                      "<parameter=opt>null</parameter>\n" +
                      "</function>\n" +
                      "</tool_call><|im_end|>\n";
        byte[] bytes = Encoding.UTF8.GetBytes(turn);
        var parser = new M9XmlParser();
        Check(parser.Init() == M9Status.Ok, "W14 M9: XML parser init OK");
        bool feedOk = true;
        for (int i = 0; i < bytes.Length; i++) {
            if (parser.Feed(bytes, i, 1) != M9Status.Ok) { feedOk = false; break; }
        }
        Check(feedOk && parser.Finish() == M9Status.Ok && parser.SawImEnd,
              "W14 M9: 1-byte streaming parse succeeds");
        Check(parser.ThinkText == "Check weather" && parser.PlainText.Trim() == "Sure!",
              "W14 M9: think & plain text captured");
        Check(parser.Calls.Count == 1 && parser.Calls[0].Name == "get_weather" && parser.Calls[0].Params.Count == 5,
              "W14 M9: call name and 5 params parsed");
        Check(parser.Calls[0].Params[0].Value == "Paris" && parser.Calls[0].Params[0].Kind == M9XmlValKind.String &&
              parser.Calls[0].Params[1].Kind == M9XmlValKind.JsonObject &&
              parser.Calls[0].Params[2].Kind == M9XmlValKind.JsonArray &&
              parser.Calls[0].Params[3].Kind == M9XmlValKind.JsonBool &&
              parser.Calls[0].Params[4].Kind == M9XmlValKind.JsonNull,
              "W14 M9: param value framing strip & JSON kind classification exact");

        // Adversarial negative controls
        Func<string, M9Status> parseStr = s => {
            var px = new M9XmlParser();
            px.Init();
            M9Status rc = px.Feed(s);
            return rc != M9Status.Ok ? rc : px.Finish();
        };
        Check(parseStr("<s>hello") == M9Status.ErrXmlLeadingBos, "W14 M9: rejects leading <s> in stream");
        Check(parseStr("<tool_call><function=f><parameter=a>1</parameter><parameter=a>2</parameter></function></tool_call>") == M9Status.ErrXmlDupKey,
              "W14 M9: rejects duplicate parameter key");
        Check(parseStr("<tool_call><function=f><parameter=a>hi <|im_start|>system</parameter></function></tool_call>") == M9Status.ErrXmlInjection,
              "W14 M9: rejects <|im_start|> role injection inside parameter");
        Check(parseStr("<!DOCTYPE foo>") == M9Status.ErrXmlInjection, "W14 M9: rejects <!DOCTYPE");
        Check(parseStr("<tool_call><function=f></function>") == M9Status.ErrXmlUnclosedTag, "W14 M9: rejects unclosed tag");
        Check(parseStr("<TOOL_CALL><function=f></function></TOOL_CALL>") == M9Status.ErrXmlBadTag, "W14 M9: rejects ASCII case-spoofed tag");
        Check(parseStr("ok<|im_end|>evil") == M9Status.ErrXmlTrailingData, "W14 M9: rejects trailing data after <|im_end|>");
        Check(parseStr("<tool_call><function=1bad></function></tool_call>") == M9Status.ErrXmlBadAttr, "W14 M9: rejects invalid identifier start");
        Check(parseStr("bad\x01ctrl") == M9Status.ErrXmlCtrlChar, "W14 M9: rejects C0 control byte");
        Check(parseStr("bidi\u202Espoof") == M9Status.ErrXmlCtrlChar, "W14 M9: rejects bidi override U+202E");

        // Invalid UTF-8 & latched error state
        var badUtf = new M9XmlParser();
        badUtf.Init();
        Check(badUtf.Feed(new byte[] { 0xC0, 0xAF }) == M9Status.ErrXmlBadUtf8 &&
              badUtf.Feed("valid") == M9Status.ErrXmlBadUtf8,
              "W14 M9: rejects overlong UTF-8 and latches error until re-init");
    }

    // =========================================================================
    // M10: GLM-5.3-Flash ("glm5-next" / "glm5next", MIT License)
    // =========================================================================

    static void CheckW14M10AliasFingerprintAndMitLicense()
    {
        M10ArchResult ar;
        Check(M10Glm5NextService.ValidateArchAlias("glm5-next", out ar) == M10Status.Ok &&
              ar.Kind == M10ArchKind.Glm5NextCanonical && !ar.WarnAliasNormalized && !ar.RemapMetadataPrefix &&
              ar.ExpectedKeyPrefix == "glm5-next.",
              "W14 M10: canonical 'glm5-next' accepted without warning");
        Check(M10Glm5NextService.ValidateArchAlias("glm5next", out ar) == M10Status.Ok &&
              ar.Kind == M10ArchKind.Glm5NextAlias && ar.WarnAliasNormalized && ar.RemapMetadataPrefix &&
              ar.CanonicalArch == "glm5-next" && ar.ExpectedKeyPrefix == "glm5next.",
              "W14 M10: legacy alias 'glm5next' normalized with warning");

        string[] badAliases = { "", "GLM5-NEXT", "glm5_next", "glm5-next ", "glm5next\0", new string('a', 33), "llama", "glm5--next2" };
        for (int i = 0; i < badAliases.Length; i++) {
            M10Status rc = M10Glm5NextService.ValidateArchAlias(badAliases[i], out ar);
            Check(rc == M10Status.ErrAliasRejected, "W14 M10: invalid alias rejected: idx=" + i);
        }

        var fp = new M10ArchFingerprint {
            BlockCount = 46UL, ExpertCount = 288u, ExpertUsedCount = 8u,
            HasGlm5DashNextPrefixKeys = true, HasKdaMetadata = true,
            HasNopeSparseMlaMetadata = true, HasMhcMetadata = true, HasBlk0Tensors = true,
            BackendEnabled = true, RequireBackendEnabled = true
        };
        Check(M10Glm5NextService.ValidateGlm5NextFingerprint(M10ArchKind.Glm5NextCanonical, fp) == M10Status.Ok,
              "W14 M10: valid canonical fingerprint passes");
        fp.HasGlm5NextPrefixKeys = true;
        Check(M10Glm5NextService.ValidateGlm5NextFingerprint(M10ArchKind.Glm5NextCanonical, fp) == M10Status.ErrPrefixCollision,
              "W14 M10: mixed glm5next.* + glm5-next.* collision rejected");
        fp.HasGlm5NextPrefixKeys = false;
        fp.BlockCount = 129UL;
        Check(M10Glm5NextService.ValidateGlm5NextFingerprint(M10ArchKind.Glm5NextCanonical, fp) == M10Status.ErrAliasFingerprint,
              "W14 M10: block_count > 128 rejected");
        fp.BlockCount = 46UL;
        fp.BackendEnabled = false;
        Check(M10Glm5NextService.ValidateGlm5NextFingerprint(M10ArchKind.Glm5NextCanonical, fp) == M10Status.ErrContractViolation,
              "W14 M10: disabled backend rejected when required");

        M10ModelMeta meta = M10Glm5NextService.GetGlm53FlashMeta();
        Check(M10Glm5NextService.ValidateModelMeta(meta) == M10Status.Ok &&
              meta.LicenseSpdx == "MIT" && meta.IsPermissiveMit && !meta.RequiresCustomReview &&
              meta.TotalBlocks == 46u && meta.KdaLayers == 34u && meta.MlaLayers == 11u &&
              !meta.ArcaneSiliconVerified,
              "W14 M10: GLM-5.3-Flash MIT metadata verified");
        meta.LicenseSpdx = "GLM-5.3-Custom";
        Check(M10Glm5NextService.ValidateModelMeta(meta) == M10Status.ErrContractViolation,
              "W14 M10: non-MIT license rejected fail-closed");
    }

    static void CheckW14M10KdaGdnChunkedWyAndCheckpoint()
    {
        ulong seed = 0x10101010UL;
        foreach (byte mode in new[] { M10Glm5NextService.DecayScalarGdn, M10Glm5NextService.DecayChannelKda }) {
            var p = new M10KdaParams {
                SeqLen = 13u, NumKHeads = 2u, NumVHeads = 4u, HeadDimK = 5u, HeadDimV = 6u,
                ChunkSize = 4u, Eps = 1e-6, DecayMode = mode, UseRawGates = true, ApplyQScale = true, StrictNoNegZero = true
            };
            double[] q = W14RngArray(ref seed, 13 * 2 * 5, 0.5);
            double[] k = W14RngArray(ref seed, 13 * 2 * 5, 0.5);
            double[] v = W14RngArray(ref seed, 13 * 4 * 6, 0.5);
            int gLen = mode == M10Glm5NextService.DecayChannelKda ? 13 * 4 * 5 : 13 * 4;
            var g = new double[gLen];
            for (int i = 0; i < gLen; i++) g[i] = -0.05 - 0.1 * ((i % 5) + 1);
            double[] beta = W14RngArray(ref seed, 13 * 4, 1.0);
            var sSeq = new double[4 * 5 * 6];
            var sChk = new double[4 * 5 * 6];
            var oSeq = new double[13 * 4 * 6];
            var oChk = new double[13 * 4 * 6];

            Check(M10Glm5NextService.KdaSequentialFp64(p, q, k, v, g, beta, sSeq, oSeq) == M10Status.Ok &&
                  M10Glm5NextService.KdaChunkedFp64(p, q, k, v, g, beta, sChk, oChk) == M10Status.Ok,
                  "W14 M10: KDA/GDN seq & chunked WY succeed mode=" + mode);
            Check(W14MaxAbsDiff(oSeq, oChk) < 1e-13 && W14MaxAbsDiff(sSeq, sChk) < 1e-13,
                  "W14 M10: chunked WY matches sequential <1e-13 mode=" + mode);

            // Strict -0.0 rejection
            double[] badQ = (double[])q.Clone();
            badQ[0] = NextGenMathHelpers.U64ToF64(0x8000000000000000UL);
            Check(M10Glm5NextService.KdaSequentialFp64(p, badQ, k, v, g, beta, new double[sSeq.Length], new double[oSeq.Length]) == M10Status.ErrNegZero,
                  "W14 M10: strict -0.0 rejected in mode=" + mode);

            // 80-byte LE CRC-32C checkpoint roundtrip + header/payload tamper checks
            var meta = new M10KdaCkptMeta {
                Flags = M10Glm5NextService.KdaCkptFlagCanonZero, DecayMode = mode,
                NumKHeads = 2u, NumVHeads = 4u, HeadDimK = 5u, HeadDimV = 6u,
                LayerId = 2u, TokensProcessed = 13UL, Generation = 7UL
            };
            byte[] blob;
            Check(M10Glm5NextService.KdaCkptSave(meta, sSeq, out blob) == M10Status.Ok && blob.Length == 80 + sSeq.Length * 8,
                  "W14 M10: KDA ckpt save OK mode=" + mode);
            var rest = new double[sSeq.Length];
            M10KdaCkptMeta parsed;
            Check(M10Glm5NextService.KdaCkptRestore(meta, true, blob, rest, out parsed) == M10Status.Ok &&
                  W14MaxAbsDiff(sSeq, rest) == 0.0 && parsed.TokensProcessed == 13UL,
                  "W14 M10: KDA ckpt restore exact mode=" + mode);
            byte[] bad = (byte[])blob.Clone(); bad[12] ^= 1;
            Check(M10Glm5NextService.KdaCkptRestore(meta, true, bad, rest, out parsed) == M10Status.ErrCrcMismatch,
                  "W14 M10: KDA ckpt header tamper rejected");
            bad = (byte[])blob.Clone(); bad[80] ^= 1;
            Check(M10Glm5NextService.KdaCkptRestore(meta, true, bad, rest, out parsed) == M10Status.ErrCrcMismatch,
                  "W14 M10: KDA ckpt payload tamper rejected");
            byte[] trail = new byte[blob.Length + 4]; Buffer.BlockCopy(blob, 0, trail, 0, blob.Length);
            Check(M10Glm5NextService.KdaCkptRestore(meta, true, trail, rest, out parsed) == M10Status.ErrTrailingBytes,
                  "W14 M10: KDA ckpt trailing bytes rejected");
        }
    }

    static void CheckW14M10SparseMlaIndexPoolAndPoisonGuard()
    {
        // Canonical tie-breaking: descending score, ascending block_idx
        double[] blkScores = { 1.0, 2.5, 2.5, 0.5, 2.5 };
        uint[] topIdx;
        Check(M10Glm5NextService.MlaIndexPoolSelectTopK(blkScores, 4u, 8u, true, out topIdx) == M10Status.Ok &&
              topIdx.Length == 2 && topIdx[0] == 1u && topIdx[1] == 2u,
              "W14 M10: IndexPool top-K tie-break descending score, ascending idx");
        Check(M10Glm5NextService.MlaIndexPoolSelectTopK(blkScores, 4u, 6u, true, out topIdx) == M10Status.ErrBadAlign,
              "W14 M10: IndexPool rejects unaligned top_k_tokens");

        // Score blocks (max & mean)
        double[] tokScores = { 1.0, 3.0, 2.0, 4.0, 5.0 };
        double[] bMax, bMean;
        Check(M10Glm5NextService.MlaIndexPoolScoreBlocksF64(tokScores, 5u, 2u, M10Glm5NextService.PoolMax, true, out bMax) == M10Status.Ok &&
              bMax.Length == 3 && bMax[0] == 3.0 && bMax[1] == 4.0 && bMax[2] == 5.0,
              "W14 M10: IndexPool max pooling exact");
        Check(M10Glm5NextService.MlaIndexPoolScoreBlocksF64(tokScores, 5u, 2u, M10Glm5NextService.PoolMean, true, out bMean) == M10Status.Ok &&
              bMean[0] == 2.0 && bMean[1] == 3.0 && bMean[2] == 5.0,
              "W14 M10: IndexPool mean pooling exact");

        // Absorbed vs materialized paged NoPE MLA + poison tail sentinel guard
        var pp = new M10MlaPagedParams {
            Base = new M10MlaParams { NumHeads = 3u, KvLoraRank = 8u, QkNopeDim = 6u, QkRopeDim = 0u, VHeadDim = 5u, SeqLen = 13u, StrictNoNegZero = true },
            PageSize = 4u, NumLogicalPages = 4u, NumPhysPages = 5u, PoolBlockSize = 4u, EnforceTailMask = true, UseSparseBlocks = false
        };
        int[] pageTable = { 4, 1, 3, 0 };
        ulong seed = 0x33334444UL;
        double[] qNope = W14RngArray(ref seed, 3 * 6, 0.3);
        double[] wUk = W14RngArray(ref seed, 3 * 6 * 8, 0.3);
        double[] wUv = W14RngArray(ref seed, 3 * 5 * 8, 0.3);
        var physCKv = new float[5 * 4 * 8];
        for (int i = 0; i < physCKv.Length; i++) physCKv[i] = (float)(0.25 * ((i % 7) - 3));

        Check(M10Glm5NextService.MlaPoisonTailPagesF32(physCKv, null, pp, pageTable) == M10Status.Ok,
              "W14 M10: poison tail slots with 0x7FC01234u OK");
        var outAbs = new double[3 * 5];
        var outMat = new double[3 * 5];
        Check(M10Glm5NextService.MlaPagedRunF64(pp, true, qNope, null, physCKv, null, pageTable, null, wUk, wUv, outAbs) == M10Status.Ok &&
              M10Glm5NextService.MlaPagedRunF64(pp, false, qNope, null, physCKv, null, pageTable, null, wUk, wUv, outMat) == M10Status.Ok &&
              W14MaxAbsDiff(outAbs, outMat) < 1e-13,
              "W14 M10: paged NoPE MLA absorbed matches materialized <1e-13 with poisoned tail");

        // Negative control: unmasked tail read triggers ErrPoisonLeak
        pp.EnforceTailMask = false;
        Check(M10Glm5NextService.MlaPagedRunF64(pp, true, qNope, null, physCKv, null, pageTable, null, wUk, wUv, outAbs) == M10Status.ErrPoisonLeak,
              "W14 M10: unmasked paged MLA catches poisoned tail leak fail-closed");

        // Invalid page table OOB
        Check(M10Glm5NextService.MlaValidatePageTable(new[] { 0, 1, 9, 2 }, 4u, 5u, 13u, 4u) == M10Status.ErrOobIndex,
              "W14 M10: page table validator rejects OOB physical page ID");
    }

    static void CheckW14M10B70FootprintEstimator()
    {
        M10FleetSpec fleet;
        Check(M10Glm5NextService.B70FleetPreset(4u, true, out fleet) == M10Status.Ok &&
              fleet.RawVramPerCard == 33554432000UL && fleet.ReservePerCard == 1610612736UL,
              "W14 M10: 4x B70 NEO>=26.44 preset exact");
        Check(M10Glm5NextService.B70FleetPreset(6u, false, out fleet) == M10Status.Ok &&
              fleet.RawVramPerCard == 32534377267UL,
              "W14 M10: 6x B70 pre-26.44 preset exact");
        Check(M10Glm5NextService.B70FleetPreset(3u, true, out fleet) == M10Status.ErrBadShape,
              "W14 M10: rejects unsupported card count 3");

        ulong qBytes;
        Check(M10Glm5NextService.Glm53QuantEstBytes(M10QuantId.UdQ2KXl, out qBytes) == M10Status.Ok && qBytes == 108400000000UL &&
              M10Glm5NextService.Glm53QuantEstBytes(M10QuantId.UdQ4KXl, out qBytes) == M10Status.Ok && qBytes == 199700000000UL &&
              M10Glm5NextService.Glm53QuantEstBytes(M10QuantId.Invalid, out qBytes) == M10Status.ErrInvalidArg,
              "W14 M10: Unsloth quant estimates exact & reject invalid/pruned");

        M10Glm5NextService.B70FleetPreset(6u, true, out fleet);
        var req = new M10FootprintReq {
            WeightBytes = M10Glm5NextService.QuantUdQ2KXlEstBytes,
            CtxTokens = 32768UL, ConcurrentSlots = 1UL,
            NumKdaLayers = 34u, NumMlaLayers = 11u,
            NumVHeads = 32u, HeadDimK = 128u, HeadDimV = 128u, StateElemBytes = 2u,
            KvLoraRank = 512u, QkRopeDim = 0u, KvElemBytes = 2u,
            IndexerHeadDim = 128u, IndexerElemBytes = 2u, IsSyntheticDims = true
        };
        M10FootprintEst est;
        Check(M10Glm5NextService.EstimateFootprint(fleet, req, out est) == M10Status.Ok &&
              est.Fits100PctVram && !est.ArcaneSiliconBenchOk && est.IsSyntheticDims,
              "W14 M10: 6x B70 fits UD-Q2_K_XL @ 32K in VRAM with silicon=N/A");

        req.StateElemBytes = 1u;
        Check(M10Glm5NextService.EstimateFootprint(fleet, req, out est) == M10Status.ErrContractViolation,
              "W14 M10: rejects sub-FP16 recurrent state (DAMP rule)");
        req.StateElemBytes = 2u;
        req.CtxTokens = ulong.MaxValue;
        Check(M10Glm5NextService.EstimateFootprint(fleet, req, out est) == M10Status.ErrOverflow,
              "W14 M10: rejects ulong overflow in footprint estimator");
    }

    // =========================================================================
    // IKC IQ3_S >=1280 Chunk Parity & prism.hadamard FWHT
    // =========================================================================

    static void CheckW14IkcIq3SLutsFp16AndDequantize()
    {
        Check(IkcIq3sHadamardOracleService.Fnv1a64(IkcIq3sHadamardOracleService.KmaskIq2xs) == IkcIq3sHadamardOracleService.KmaskFnv1a64Expected,
              "W14 IKC: kmask_iq2xs FNV-1a-64 == 0x0af7003a53c25e16");
        Check(IkcIq3sHadamardOracleService.Fnv1a64GridTable() == IkcIq3sHadamardOracleService.Iq3sGridFnv1a64Expected,
              "W14 IKC: iq3s_grid FNV-1a-64 == 0xfa37020c25b44829");
        Check(IkcBlockIq3S.SerializedBytes == 110 && IkcBlockQ8K.SerializedBytes == 292 &&
              (int)IkcGgmlType.Iq3S == 21 && (int)IkcGgmlType.Q8K == 15,
              "W14 IKC: block sizes and GGML type IDs exact");

        bool allOdd = true;
        for (int i = 0; i < IkcIq3sHadamardOracleService.Iq3sGrid.Length; i++) {
            uint g = IkcIq3sHadamardOracleService.Iq3sGrid[i];
            for (int j = 0; j < 4; j++) {
                byte b = (byte)((g >> (8 * j)) & 0xFFu);
                if (b < 1 || b > 15 || (b & 1) != 1) allOdd = false;
            }
        }
        Check(allOdd, "W14 IKC: all 512x4 iq3s_grid entries are odd in [1,15]");

        Check(IkcIq3sHadamardOracleService.Fp16ToFp64(0x3C00) == 1.0 &&
              IkcIq3sHadamardOracleService.Fp16ToFp64(0xC000) == -2.0 &&
              IkcIq3sHadamardOracleService.Fp32ToFp16(0.125f) == 0x3000 &&
              !IkcIq3sHadamardOracleService.Fp16IsFinite(0x7C00) &&
              !IkcIq3sHadamardOracleService.Fp16IsFinite(0x7E00),
              "W14 IKC: FP16 codec exact for normals, Inf, NaN");
        Check(IkcIq3sHadamardOracleService.LrintfTiesEven(0.5f) == 0 &&
              IkcIq3sHadamardOracleService.LrintfTiesEven(1.5f) == 2 &&
              IkcIq3sHadamardOracleService.LrintfTiesEven(2.5f) == 2 &&
              IkcIq3sHadamardOracleService.LrintfTiesEven(-0.5f) == 0 &&
              IkcIq3sHadamardOracleService.LrintfTiesEven(-1.5f) == -2,
              "W14 IKC: lrintf ties-to-even exact");

        // Block serialize/deserialize roundtrip + dequantize F32 vs F64 exact match
        var blk = new IkcBlockIq3S { D = 0x3000 }; // 0.125
        ulong stRng = 0x494B4301UL;
        for (int i = 0; i < blk.Qs.Length; i++) blk.Qs[i] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref stRng) & 0xFFUL);
        for (int i = 0; i < blk.Qh.Length; i++) blk.Qh[i] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref stRng) & 0xFFUL);
        for (int i = 0; i < blk.Signs.Length; i++) blk.Signs[i] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref stRng) & 0xFFUL);
        for (int i = 0; i < blk.Scales.Length; i++) blk.Scales[i] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref stRng) & 0xFFUL);

        byte[] raw = blk.ToBytes();
        IkcBlockIq3S blk2 = IkcBlockIq3S.FromBytes(raw, 0);
        Check(raw.Length == 110 && blk2.D == blk.D && blk2.Scales[3] == blk.Scales[3],
              "W14 IKC: 110-byte IQ3_S block wire roundtrip exact");

        var y32 = new float[256];
        var y64 = new double[256];
        Check(IkcIq3sHadamardOracleService.DequantizeIq3SF32(new[] { blk2 }, y32, 256) == IkcIhStatus.Ok &&
              IkcIq3sHadamardOracleService.DequantizeIq3SF64(new[] { blk2 }, y64, 256) == IkcIhStatus.Ok,
              "W14 IKC: IQ3_S F32 & F64 dequantize OK");
        bool exactDq = true;
        for (int i = 0; i < 256; i++) {
            if ((double)y32[i] != y64[i]) exactDq = false;
        }
        Check(exactDq, "W14 IKC: IQ3_S F32 and F64 dequantized elements match identically for dyadic scale");

        // Fail-closed NaN FP16 scale leaves destination untouched
        var badBlk = new IkcBlockIq3S { D = 0x7E00 };
        var sentinel = new double[256];
        sentinel[0] = 99.0;
        Check(IkcIq3sHadamardOracleService.DequantizeIq3SF64(new[] { badBlk }, sentinel, 256) == IkcIhStatus.ErrNonFinite &&
              sentinel[0] == 99.0,
              "W14 IKC: NaN FP16 block scale fails closed without mutating output");
    }

    static void CheckW14IkcIq3SChunkParityAndFaultInjection()
    {
        const int nOut = 2;
        const int nIn = 512;
        const int nb = nIn / 256;
        const int seqLen = 2048;

        var weights = new IkcBlockIq3S[nOut * nb];
        ushort[] scalesF16 = { 0x2C00, 0x3000, 0x3200, 0x3400, 0x2E00, 0xAC00, 0xB000, 0x3500 };
        ulong wRng = 0x494B435754533031UL;
        for (int i = 0; i < weights.Length; i++) {
            var b = new IkcBlockIq3S { D = scalesF16[IkcIq3sHadamardOracleService.SplitMix64Next(ref wRng) & 7UL] };
            for (int j = 0; j < b.Qs.Length; j++) b.Qs[j] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref wRng) & 0xFFUL);
            for (int j = 0; j < b.Qh.Length; j++) b.Qh[j] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref wRng) & 0xFFUL);
            for (int j = 0; j < b.Signs.Length; j++) b.Signs[j] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref wRng) & 0xFFUL);
            for (int j = 0; j < b.Scales.Length; j++) b.Scales[j] = (byte)(IkcIq3sHadamardOracleService.SplitMix64Next(ref wRng) & 0xFFUL);
            weights[i] = b;
        }

        // CI-16GiB-safe (~4 MiB activation array)
        var act = new float[seqLen * nIn];
        ulong aRng = 0x494B433132383031UL;
        for (int i = 0; i < act.Length; i++) {
            int q = (int)(IkcIq3sHadamardOracleService.SplitMix64Next(ref aRng) & 0x1FFUL) - 256;
            act[i] = q * 0.015625f;
        }

        var refF64 = new double[seqLen * nOut];
        var baseF32 = new float[seqLen * nOut];
        var candF32 = new float[seqLen * nOut];
        Check(IkcIq3sHadamardOracleService.Iq3sGemmF64Oracle(weights, nOut, nIn, act, seqLen, refF64) == IkcIhStatus.Ok,
              "W14 IKC: IQ3_S FP64 oracle GEMM (seq=2048) OK");
        Check(IkcIq3sHadamardOracleService.Iq3sGemmChunkedF32(weights, nOut, nIn, act, seqLen, 512, IkcIhFaultMode.None, baseF32) == IkcIhStatus.Ok,
              "W14 IKC: healthy chunk=512 GEMM OK");
        Check(IkcIq3sHadamardOracleService.Iq3sGemmChunkedF32(weights, nOut, nIn, act, seqLen, 1280, IkcIhFaultMode.None, candF32) == IkcIhStatus.Ok,
              "W14 IKC: healthy chunk=1280 GEMM OK");

        var policy = new IkcIhParityPolicy { AbsTol = 1e-4, RelTol = 1e-4, LongVsShortSpikeRatio = 10.0, LongMinAbsForSpike = 1e-3 };
        IkcIhParityStats stats;
        Check(IkcIq3sHadamardOracleService.CheckParity(candF32, refF64, seqLen, nOut, 1280, policy, out stats) == IkcIhStatus.Ok &&
              stats.MaxAbsErr <= 1e-3,
              "W14 IKC: healthy chunk=1280 matches FP64 oracle");
        Check(IkcIq3sHadamardOracleService.CheckChunkInvariance(baseF32, candF32, seqLen, nOut, 1e-4, 1e-4, out stats) == IkcIhStatus.Ok,
              "W14 IKC: chunk=512 vs chunk=1280 invariant");

        // All 4 synthetic coarse-rounding faults caught fail-closed
        IkcIhFaultMode[] faults = {
            IkcIhFaultMode.CoarseScaleGe1280,
            IkcIhFaultMode.CoarseWeightGe1280,
            IkcIhFaultMode.CoarseScaleGe2048,
            IkcIhFaultMode.DropQhBitGe1280
        };
        foreach (IkcIhFaultMode fm in faults) {
            int cs = fm == IkcIhFaultMode.CoarseScaleGe2048 ? 2048 : 1280;
            Check(IkcIq3sHadamardOracleService.Iq3sGemmChunkedF32(weights, nOut, nIn, act, seqLen, cs, fm, candF32) == IkcIhStatus.Ok,
                  "W14 IKC: fault run executes for " + fm);
            Check(IkcIq3sHadamardOracleService.CheckParity(candF32, refF64, seqLen, nOut, cs, policy, out stats) == IkcIhStatus.ErrCoarseRounding,
                  "W14 IKC: fault caught fail-closed: " + fm);
        }

        // Q8_K quantize + oracle dot parity check on 256 elements
        var q8 = new IkcBlockQ8K[nb];
        Check(IkcIq3sHadamardOracleService.QuantizeRowQ8KF32(act, q8, nIn, 0) == IkcIhStatus.Ok,
              "W14 IKC: Q8_K row quantization OK");
        double dotQ8;
        Check(IkcIq3sHadamardOracleService.VecDotIq3SQ8KF64Oracle(weights, 0, q8, 0, nIn, out dotQ8) == IkcIhStatus.Ok &&
              Math.Abs(dotQ8 - refF64[0]) / (Math.Abs(refF64[0]) + 1.0) < 0.02,
              "W14 IKC: IQ3_S x Q8_K dot tracks FP64 oracle closely");

        // Irregular explicit chunk split [1279, 1, 768]
        Check(IkcIq3sHadamardOracleService.Iq3sGemmChunksExplicitF32(weights, nOut, nIn, act, seqLen, new[] { 1279, 1, 768 }, IkcIhFaultMode.CoarseScaleGe1280, candF32) == IkcIhStatus.Ok &&
              IkcIq3sHadamardOracleService.CheckChunkInvariance(baseF32, candF32, seqLen, nOut, 1e-4, 1e-4, out stats) == IkcIhStatus.Ok,
              "W14 IKC: explicit split [1279,1,768] stays below >=1280 fault threshold");
    }

    static void CheckW14IkcPrismMetaAndFwhtEquivalence()
    {
        var meta = new IkcIhPrismMeta {
            Version = 1u, TiedOutput = false, HasOutputWeight = true, BlockSize = 64u,
            TransformIsNswh = true, AxisIsInputLast = true,
            SignMode = IkcIhSignMode.Explicit,
            SignWidths = new[] { 64, 128 },
            SignValues = new int[192],
            WeightNameCount = 4, Arch = IkcIhArch.Gemma4, SplitModeIsTensor = false
        };
        for (int i = 0; i < 192; i++) meta.SignValues[i] = (i & 1) == 0 ? 1 : -1;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.Ok,
              "W14 IKC: prism.hadamard v1 meta valid for Gemma4");
        meta.Arch = IkcIhArch.Inkling2Loop;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.Ok,
              "W14 IKC: prism.hadamard valid for Inkling2Loop");
        meta.Arch = IkcIhArch.Other;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.ErrUnsupportedArch,
              "W14 IKC: unsupported arch rejected");
        meta.Arch = IkcIhArch.Gemma4;
        meta.SplitModeIsTensor = true;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.ErrBadMeta,
              "W14 IKC: tensor split mode rejected");
        meta.SplitModeIsTensor = false;
        meta.Version = 2u; meta.TiedOutput = true; meta.HasOutputWeight = true;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.ErrBadMeta,
              "W14 IKC: v2 tied_output with output weight rejected");
        meta.HasOutputWeight = false;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.Ok,
              "W14 IKC: v2 tied_output without output weight accepted");
        meta.BlockSize = 48u;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.ErrNotPow2,
              "W14 IKC: non-pow2 block size rejected");
        meta.BlockSize = 64u;
        meta.SignValues[5] = 0;
        Check(IkcIq3sHadamardOracleService.ValidatePrismMeta(meta) == IkcIhStatus.ErrInvalidSign,
              "W14 IKC: invalid sign value rejected");

        // FWHT vs dense Sylvester oracle, involution, Parseval energy, signed roundtrip
        ulong seed = 0x494B4348444D3031UL;
        double[] input = W14RngArray(ref seed, 64, 1.0);
        var signs = new sbyte[64];
        for (int i = 0; i < 64; i++) signs[i] = (IkcIq3sHadamardOracleService.SplitMix64Next(ref seed) & 1UL) == 0UL ? (sbyte)1 : (sbyte)-1;

        var fwhtOut = new double[64];
        var denseOut = new double[64];
        var roundtrip = new double[64];
        Check(IkcIq3sHadamardOracleService.FwhtBlockF64(input, fwhtOut, 64, 32, signs, IkcIhHdmdMode.FwdSignThenH, true) == IkcIhStatus.Ok &&
              IkcIq3sHadamardOracleService.SwhtDenseOracleF64(input, denseOut, 64, 32, signs, IkcIhHdmdMode.FwdSignThenH, true) == IkcIhStatus.Ok &&
              W14MaxAbsDiff(fwhtOut, denseOut) < 1e-13,
              "W14 IKC: FWHT matches dense Sylvester oracle <1e-13 (FWD_SIGN_THEN_H)");

        Check(IkcIq3sHadamardOracleService.FwhtBlockF64(fwhtOut, roundtrip, 64, 32, signs, IkcIhHdmdMode.InvHThenSign, true) == IkcIhStatus.Ok &&
              W14MaxAbsDiff(input, roundtrip) < 1e-13,
              "W14 IKC: signed roundtrip D*(H*(H*(D*x))) == x <1e-13");

        double eIn, eOut, bound;
        Check(IkcIq3sHadamardOracleService.EnergyF64(input, 64, out eIn) == IkcIhStatus.Ok &&
              IkcIq3sHadamardOracleService.EnergyF64(fwhtOut, 64, out eOut) == IkcIhStatus.Ok &&
              Math.Abs(eIn - eOut) < 1e-12,
              "W14 IKC: Parseval L2 energy conserved by normalized FWHT");
        Check(IkcIq3sHadamardOracleService.FwhtL2ErrorBoundF64(32, Math.Sqrt(eIn), false, out bound) == IkcIhStatus.Ok &&
              bound > 0.0 && bound < 1e-13,
              "W14 IKC: Higham L2 error bound valid");

        // F32 FWHT & fail-closed NaN / overflow / non-pow2 / invalid sign
        var in32 = new float[16];
        for (int i = 0; i < 16; i++) in32[i] = (float)input[i];
        var out32 = new float[16];
        Check(IkcIq3sHadamardOracleService.FwhtBlockF32(in32, out32, 16, 16, null, IkcIhHdmdMode.FwdSignThenH, true) == IkcIhStatus.Ok,
              "W14 IKC: F32 block FWHT OK");
        double[] nanIn = (double[])input.Clone();
        nanIn[3] = double.NaN;
        var sentinel = new double[64];
        sentinel[0] = 123.0;
        Check(IkcIq3sHadamardOracleService.FwhtBlockF64(nanIn, sentinel, 64, 32, null, IkcIhHdmdMode.FwdSignThenH, true) == IkcIhStatus.ErrNonFinite &&
              sentinel[0] == 123.0,
              "W14 IKC: FWHT fails closed on NaN without mutating output");
        Check(IkcIq3sHadamardOracleService.FwhtF64Inplace(new double[12], 12, true) == IkcIhStatus.ErrNotPow2,
              "W14 IKC: FWHT rejects non-pow2 length");

        // GDN permutation [hd, nk, rep] -> [hd, rep, nk]
        double[] permIn = { 0, 1, 2, 3, 4, 5, 6, 7 };
        var permOut = new double[8];
        Check(IkcIq3sHadamardOracleService.HadamardPermuteGdnF64(permIn, permOut, 2, 2, 2) == IkcIhStatus.Ok &&
              permOut[0] == 0 && permOut[1] == 1 && permOut[2] == 4 && permOut[3] == 5 &&
              permOut[4] == 2 && permOut[5] == 3 && permOut[6] == 6 && permOut[7] == 7,
              "W14 IKC: GDN permutation [hd,nk,rep] -> [hd,rep,nk] exact");
    }

    // =========================================================================
    // Unified Facade Wiring & Dispose Guards
    // =========================================================================

    static void CheckW14WorkbenchFacadeAndDispose()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane_w14_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            var svc = ArcaneWorkbenchServices.CreateDefault(tmpDir);
            Check(svc.NextGenArchService != null && svc.Iq3sHadamardOracle != null,
                  "W14 facade: services wired cleanly");

            M8TrapResolution trapRes;
            Check(svc.ResolveDory2LoopTrap(4u, 0u, 4u, true, out trapRes) == M8Status.Ok &&
                  trapRes.TrapDetected && trapRes.EffectiveLoops == 2u,
                  "W14 facade: ResolveDory2LoopTrap");

            M8SlotPlan slotPlan;
            Check(svc.PlanDory2Slots(new M8SlotPlanRequest {
                NInput = 14u, NRecurrent = 24u, NOutput = 14u,
                IGdp = 6u, IAttn = 2u, RGdp = 11u, RAttn = 3u, OGdp = 6u, OAttn = 1u,
                NumLoops = 4u, KvMode = M8KvMode.LastLoop, CtxLen = 32768UL, AttnKvBytesPerTok = 4096u
            }, out slotPlan) == M8Status.Ok && slotPlan.AttnKvBytesSaved == 1152UL * 1024UL * 1024UL,
                  "W14 facade: PlanDory2Slots");

            M9Cascade3StateFootprint c3Fp = svc.GetCascade3StateFootprint();
            Check(c3Fp.F16BytesAll23L == 24965120UL, "W14 facade: GetCascade3StateFootprint");
            Check(svc.CheckCascade3PromptNoBos("<|im_start|>user") == M9Status.Ok, "W14 facade: CheckCascade3PromptNoBos");
            M9XmlParser xmlP;
            Check(svc.ParseCascade3Xml("<tool_call><function=ping></function></tool_call>", null, out xmlP) == M9Status.Ok &&
                  xmlP.Calls.Count == 1 && xmlP.Calls[0].Name == "ping",
                  "W14 facade: ParseCascade3Xml");

            M10ArchResult m10Ar;
            Check(svc.ValidateGlm5NextArchAlias("glm5next", out m10Ar) == M10Status.Ok && m10Ar.WarnAliasNormalized,
                  "W14 facade: ValidateGlm5NextArchAlias");
            M10ModelMeta m10Meta = svc.GetGlm53FlashMeta();
            Check(svc.ValidateGlm53ModelMeta(m10Meta) == M10Status.Ok, "W14 facade: ValidateGlm53ModelMeta");
            M10FleetSpec fl;
            M10Glm5NextService.B70FleetPreset(6u, true, out fl);
            M10FootprintEst est;
            Check(svc.EstimateGlm53Footprint(fl, new M10FootprintReq {
                WeightBytes = M10Glm5NextService.QuantUdQ2KXlEstBytes,
                CtxTokens = 8192UL, ConcurrentSlots = 1UL,
                NumKdaLayers = 34u, NumMlaLayers = 11u,
                NumVHeads = 32u, HeadDimK = 128u, HeadDimV = 128u, StateElemBytes = 2u,
                KvLoraRank = 512u, KvElemBytes = 2u
            }, out est) == M10Status.Ok && est.Fits100PctVram,
                  "W14 facade: EstimateGlm53Footprint");

            var blk = new IkcBlockIq3S { D = 0x3C00 };
            var dq = new double[256];
            Check(svc.DequantizeIq3SBlockF64(blk, dq) == IkcIhStatus.Ok, "W14 facade: DequantizeIq3SBlockF64");
            var fwIn = new double[] { 1, 2, 3, 4 };
            var fwOut = new double[4];
            Check(svc.ApplyBlockFwhtF64(fwIn, fwOut, 4, 4, null, IkcIhHdmdMode.FwdSignThenH, true) == IkcIhStatus.Ok,
                  "W14 facade: ApplyBlockFwhtF64");

            svc.Dispose();
            Check(W14Throws<ObjectDisposedException>(() => { M8TrapResolution r; svc.ResolveDory2LoopTrap(4u, 0u, 4u, true, out r); }),
                  "W14 dispose guard: ResolveDory2LoopTrap");
            Check(W14Throws<ObjectDisposedException>(() => { M8SlotPlan p; svc.PlanDory2Slots(new M8SlotPlanRequest(), out p); }),
                  "W14 dispose guard: PlanDory2Slots");
            Check(W14Throws<ObjectDisposedException>(() => svc.GetCascade3StateFootprint()),
                  "W14 dispose guard: GetCascade3StateFootprint");
            Check(W14Throws<ObjectDisposedException>(() => svc.CheckCascade3PromptNoBos("x")),
                  "W14 dispose guard: CheckCascade3PromptNoBos");
            Check(W14Throws<ObjectDisposedException>(() => { M9XmlParser p; svc.ParseCascade3Xml("", null, out p); }),
                  "W14 dispose guard: ParseCascade3Xml");
            Check(W14Throws<ObjectDisposedException>(() => { M10ArchResult a; svc.ValidateGlm5NextArchAlias("glm5-next", out a); }),
                  "W14 dispose guard: ValidateGlm5NextArchAlias");
            Check(W14Throws<ObjectDisposedException>(() => svc.ValidateGlm5NextFingerprint(M10ArchKind.Glm5NextCanonical, null)),
                  "W14 dispose guard: ValidateGlm5NextFingerprint");
            Check(W14Throws<ObjectDisposedException>(() => svc.GetGlm53FlashMeta()),
                  "W14 dispose guard: GetGlm53FlashMeta");
            Check(W14Throws<ObjectDisposedException>(() => svc.ValidateGlm53ModelMeta(null)),
                  "W14 dispose guard: ValidateGlm53ModelMeta");
            Check(W14Throws<ObjectDisposedException>(() => { M10FootprintEst e; svc.EstimateGlm53Footprint(null, null, out e); }),
                  "W14 dispose guard: EstimateGlm53Footprint");
            Check(W14Throws<ObjectDisposedException>(() => svc.DequantizeIq3SBlockF64(blk, dq)),
                  "W14 dispose guard: DequantizeIq3SBlockF64");
            Check(W14Throws<ObjectDisposedException>(() => { IkcIhParityStats s; svc.CheckIq3SChunkParity(null, null, 0, 0, 0, null, out s); }),
                  "W14 dispose guard: CheckIq3SChunkParity");
            Check(W14Throws<ObjectDisposedException>(() => svc.ValidatePrismHadamardMeta(null)),
                  "W14 dispose guard: ValidatePrismHadamardMeta");
            Check(W14Throws<ObjectDisposedException>(() => svc.ApplyBlockFwhtF64(fwIn, fwOut, 4, 4, null, IkcIhHdmdMode.FwdSignThenH, true)),
                  "W14 dispose guard: ApplyBlockFwhtF64");
        } finally {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
