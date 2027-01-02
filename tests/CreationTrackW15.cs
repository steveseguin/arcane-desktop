using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;

internal static partial class Smoke
{
    static void CheckTrackW15Backend()
    {
        CheckW15K4MoeCombineAndPcieAccounting();
        CheckW15K4CtxAutoAndIssue935();
        CheckW15K4XcpuPolicyHostPinAndLazyMmproj();
        CheckW15K5GuardsTileMapAndL2Strip();
        CheckW15K5LayoutsQuantDotDpasAndGemm();
        CheckW15K5IkcVec2PackVerifier();
        CheckW15I4MathComparePoisonAndVec2();
        CheckW15I4GdnAndMla();
        CheckW15I4Gemma4LoraAndLoopedCdb();
        CheckW15I5Wht128Exl3AndFusedSlices();
        CheckW15I5MulMatIdKvDraftAndVerifyParity();
        CheckW15I6CodecsLegacyAndSoaTile16();
        CheckW15I6OcpMxNvfp4SwizzleAndVec2();
        CheckW15R14hAjax9bAndV4S0AndR14bPagefile();
        CheckW15Wave13And14ExtraEdgeCases();
        CheckW15WorkbenchFacadeAndDispose();
    }

    static bool W15Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static double[] W15SeqDoubles(int n, double seed, double scale)
    {
        var arr = new double[n];
        double s = seed;
        for (int i = 0; i < n; i++) {
            s = Math.Sin(s * 12.9898 + (i + 1) * 78.233) * 43758.5453;
            double frac = s - Math.Floor(s);
            arr[i] = (2.0 * frac - 1.0) * scale;
        }
        return arr;
    }

    static void W15MakeQ4kBlock(byte[] buf, int off, ushort dBits, ushort dminBits, byte[] sc, byte[] mn, byte seed)
    {
        buf[off] = (byte)(dBits & 0xFFu);
        buf[off + 1] = (byte)(dBits >> 8);
        buf[off + 2] = (byte)(dminBits & 0xFFu);
        buf[off + 3] = (byte)(dminBits >> 8);
        var scales12 = new byte[12];
        I4I5I6IkcOraclesService.PackScaleMinK4(sc, mn, scales12);
        Buffer.BlockCopy(scales12, 0, buf, off + 4, 12);
        for (int i = 0; i < 128; i++) buf[off + 16 + i] = (byte)((seed * 17 + i * 31) & 0xFF);
    }

    // =========================================================================
    // K4 Tests
    // =========================================================================

    static void CheckW15K4MoeCombineAndPcieAccounting()
    {
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.Ok) == "K4_OK" &&
              K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrInsufficientVram) == "K4_ERR_INSUFFICIENT_VRAM" &&
              K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrNonFinite) == "K4_ERR_NON_FINITE",
              "W15 K4: status string table matches C99");

        // Neumaier catastrophic cancellation recovery vs sequential FP64
        double[] exOut = { 1.0, 1e16, 1.0, -1e16 };
        double[] rWeights = { 1.0, 1.0, 1.0, 1.0 };
        var outSeq = new double[1];
        var outNeu = new double[1];
        K4CombineStats stSeq, stNeu;
        var seqOpts = new K4CombineOpts { AccumMode = K4AccumMode.Fp64Seq };
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(exOut, rWeights, 4u, 1u, null, 0.0, seqOpts, outSeq, out stSeq) == K4Status.Ok &&
              K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(exOut, rWeights, 4u, 1u, null, 0.0, null, outNeu, out stNeu) == K4Status.Ok &&
              outSeq[0] == 0.0 && outNeu[0] == 2.0 && stNeu.RouterWeightSum == 4.0 && stNeu.MaxAbsOutput == 2.0,
              "W15 K4: Neumaier combine recovers exact sum 2.0 where sequential loses both 1.0 terms to 0.0");

        // Shared expert + zero-weight skip + anti-poisoning even when weight == 0
        double[] e2 = { 2.0, 3.0, 100.0, 200.0 };
        double[] w2 = { 0.5, 0.0 };
        double[] sh = { 4.0, 6.0 };
        var outSh = new double[2];
        var normOpts = new K4CombineOpts { AccumMode = K4AccumMode.Fp64Neumaier, RequireNonnegWeights = 1, CheckWeightSum = 1, WeightSumTol = 1e-12 };
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(e2, w2, 2u, 2u, sh, 0.5, normOpts, outSh, out stNeu) == K4Status.Ok &&
              outSh[0] == 3.0 && outSh[1] == 4.5 && stNeu.ZeroWeightSkipped == 1u,
              "W15 K4: shared expert combine with weight sum check and zero-weight skip");

        double[] ePoison = { 2.0, 3.0, double.NaN, 200.0 };
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(ePoison, w2, 2u, 2u, null, 0.0, null, outSh, out stNeu) == K4Status.ErrNonFinite,
              "W15 K4: NaN rejected even when router weight is exactly 0.0");

        double[] wNeg = { 1.5, -0.5 };
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(e2, wNeg, 2u, 2u, null, 0.0, normOpts, outSh, out stNeu) == K4Status.ErrInvalidArg,
              "W15 K4: negative router weight rejected when RequireNonnegWeights=1");

        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(null, w2, 2u, 2u, null, 0.0, null, outSh, out stNeu) == K4Status.ErrNullArg,
              "W15 K4: null expertOutputs returns ErrNullArg");

        // Weight sum tolerance violation
        double[] wBadSum = { 0.3, 0.3 };
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF64Oracle(e2, wBadSum, 2u, 2u, null, 0.0, normOpts, outSh, out stNeu) == K4Status.ErrInvalidArg,
              "W15 K4: weight sum mismatch outside tol rejected");

        // FP32 -> FP64 combine + compare
        float[] e32 = { 1.5f, -2.5f, 4.0f, 8.0f };
        float[] w32 = { 0.25f, 0.75f };
        var out32 = new double[2];
        Check(K4K5MoeAndPrefillGuardService.K4MoeCombineF32ToF64Oracle(e32, w32, 2u, 2u, new[] { 1.0f, -1.0f }, 0.5f, null, out32, out stNeu) == K4Status.Ok &&
              out32[0] == 3.875 && out32[1] == 4.875,
              "W15 K4: F32->F64 combine matches exact widened arithmetic");

        double maxAbs, maxRel;
        Check(K4K5MoeAndPrefillGuardService.K4MoeCompareF64(out32, new[] { 3.875, 4.875 + 0.5 }, 2u, out maxAbs, out maxRel) == K4Status.Ok &&
              maxAbs == 0.5 && Math.Abs(maxRel - 0.5 / 4.875) < 1e-15,
              "W15 K4: compare_f64 reports exact max_abs and max_rel error");
        Check(K4K5MoeAndPrefillGuardService.K4MoeCompareF64(out32, new[] { double.PositiveInfinity, 0.0 }, 2u, out maxAbs, out maxRel) == K4Status.ErrNonFinite,
              "W15 K4: compare_f64 rejects Inf");

        // PCIe byte accounting [MODEL_ASSUMPTION]
        var pcieIn = new K4PcieAccountingInput {
            TopK = 8u, NSharedCpuExperts = 1u, HiddenDim = 2048u, ActElemBytes = 2u,
            ExpertIdBytes = 4u, RouterWeightBytes = 4u, NaiveInputCopies = 1u, GpuAppliesWeights = 1,
            ExpertWeightBytes = 4UL * 1024UL * 1024UL, MissExpertsPerLayer = 2u, NTokens = 10UL, NLayers = 40UL
        };
        K4PcieAccountingResult pcieOut;
        Check(K4K5MoeAndPrefillGuardService.K4PcieCalcMoeBytes(pcieIn, out pcieOut) == K4Status.Ok &&
              pcieOut.ProvenanceTag == K4K5MoeAndPrefillGuardService.K4ProvenanceModelAssumption &&
              pcieOut.Pr2901H2dBytesPerTl == 4096UL &&
              pcieOut.Pr2901D2hBytesPerTl == 4160UL &&
              pcieOut.Pr2901TotalBytesPerTl == 8256UL &&
              pcieOut.GpuCombH2dBytesPerTl == 9UL * 4096UL + 32UL &&
              pcieOut.H2dReductionPermille == 9007UL &&
              pcieOut.GpuStreamH2dBytesPerTl == 8UL * 1024UL * 1024UL &&
              pcieOut.Pr2901TotalBytes == 8256UL * 400UL,
              "W15 K4: PR 2901 PCIe accounting proves ~9x H2D reduction and tags MODEL_ASSUMPTION");

        pcieIn.NaiveInputCopies = 9u;
        Check(K4K5MoeAndPrefillGuardService.K4PcieCalcMoeBytes(pcieIn, out pcieOut) == K4Status.ErrInvalidArg,
              "W15 K4: rejects naive_input_copies > top_k");

        ulong roofNs;
        Check(K4K5MoeAndPrefillGuardService.K4PcieRooflineNs(56970UL, 56970UL, out roofNs) == K4Status.Ok && roofNs == 1000UL &&
              K4K5MoeAndPrefillGuardService.K4PcieRooflineNs(1UL, 1000UL, out roofNs) == K4Status.Ok && roofNs == 1UL &&
              K4K5MoeAndPrefillGuardService.K4PcieRooflineNs(100UL, 0UL, out roofNs) == K4Status.ErrInvalidArg,
              "W15 K4: roofline_ns computes exact ceiling ns and rejects 0 BW");
    }

    static void CheckW15K4CtxAutoAndIssue935()
    {
        Check(K4K5MoeAndPrefillGuardService.K4CardReserveMib(12288UL) == 640UL &&
              K4K5MoeAndPrefillGuardService.K4CardReserveMib(16384UL) == 640UL &&
              K4K5MoeAndPrefillGuardService.K4CardReserveMib(24576UL) == 1536UL &&
              K4K5MoeAndPrefillGuardService.K4CardReserveMib(32768UL) == 1536UL,
              "W15 K4: card reserve floor is 640 MiB <= 16 GiB and 1536 MiB > 16 GiB");

        // B580 12 GiB MoE conservation invariant
        var cfg = new K4CtxAutoConfig {
            TotalVramMib = 12288UL, FreeVramMib = 12288UL, DenseWeightsMib = 2000UL,
            ScratchMib = 512UL, LmheadMib = 300UL, MtpOptMib = 0UL, KvMinMib = 512UL,
            AllExpertsMib = 16384UL, ExpertFloorPermille = 500u, BytesPerKvTok = 65536UL,
            CtxAlign = 256UL, MmprojMib = K4K5MoeAndPrefillGuardService.K4DefaultMmprojMib, MmprojActive = 0
        };
        K4CtxAutoPlan plan;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out plan) == K4Status.Ok &&
              plan.CardReserveMib == 640UL &&
              plan.UsableVramMib == 11648UL &&
              plan.FixedMib == 2812UL &&
              plan.AfterDenseMib == 8324UL &&
              plan.ReservedMoeMib == 8192UL &&
              plan.LazyMmprojSavedMib == 1434UL &&
              plan.AllExpertsFit == 0 &&
              plan.ExpertFloorClamped == 0 &&
              (plan.FixedMib + plan.ReservedMoeMib + plan.KvBudgetMib + plan.UnallocatedMib) == plan.UsableVramMib &&
              (plan.CtxTokens % 256UL) == 0UL && plan.CtxTokens > 0UL,
              "W15 K4: B580 12 GiB --ctx auto preserves exact VRAM conservation invariant and lazy mmproj savings");

        // Active mmproj reduces usable VRAM by 1434 MiB
        cfg.MmprojActive = 1;
        K4CtxAutoPlan activePlan;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out activePlan) == K4Status.Ok &&
              activePlan.UsableVramMib == plan.UsableVramMib - 1434UL &&
              activePlan.LazyMmprojSavedMib == 0UL &&
              (activePlan.FixedMib + activePlan.ReservedMoeMib + activePlan.KvBudgetMib + activePlan.UnallocatedMib) == activePlan.UsableVramMib,
              "W15 K4: active mmproj deducts 1434 MiB from usable VRAM");

        // Strict expert floor vs soft clamp
        cfg.MmprojActive = 0;
        cfg.ExpertFloorPermille = 900u;
        cfg.StrictExpertFloor = 0;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out plan) == K4Status.Ok &&
              plan.ExpertFloorClamped == 1 && plan.ReservedMoeMib == plan.AfterDenseMib,
              "W15 K4: soft expert floor clamps cleanly to after_dense_mib");
        cfg.StrictExpertFloor = 1;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out plan) == K4Status.ErrInsufficientVram,
              "W15 K4: strict expert floor fails closed when exceeding after_dense_mib");

        // Win11 DXGI clamp
        cfg.ExpertFloorPermille = 100u;
        cfg.StrictExpertFloor = 0;
        cfg.UseWin11Dxgi = 1;
        cfg.DxgiBudgetMib = 11000UL;
        cfg.DxgiCurrentUsageMib = 1000UL;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out plan) == K4Status.Ok &&
              plan.UsableVramMib == 10000UL - 640UL,
              "W15 K4: Win11 DXGI budget-usage clamps effective free VRAM");
        cfg.DxgiCurrentUsageMib = 12000UL;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(cfg, out plan) == K4Status.ErrUnderflow,
              "W15 K4: DXGI usage > budget fails closed with ErrUnderflow");

        // Issue #935: ctx_tokens == 0 after alignment down MUST fail closed even when min_ctx_tokens == 0
        var zeroCtxCfg = new K4CtxAutoConfig {
            TotalVramMib = 12288UL, FreeVramMib = 12288UL, DenseWeightsMib = 10000UL,
            KvMinMib = 1UL, AllExpertsMib = 0UL, BytesPerKvTok = 1024UL * 1024UL * 8UL,
            CtxAlign = 256UL, MinCtxTokens = 0UL
        };
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(zeroCtxCfg, out plan) == K4Status.ErrInsufficientVram,
              "W15 K4 (#935): rejects aligned ctx_tokens == 0 even when min_ctx_tokens == 0");

        // Issue #935: explicit max_ctx_tokens supersedes kv_min_mib, moving delta to unallocated_mib
        var capCfg = new K4CtxAutoConfig {
            TotalVramMib = 32768UL, FreeVramMib = 32768UL, DenseWeightsMib = 8000UL,
            KvMinMib = 2048UL, AllExpertsMib = 0UL, BytesPerKvTok = 1024UL * 1024UL,
            CtxAlign = 256UL, MaxCtxTokens = 512UL
        };
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(capCfg, out plan) == K4Status.Ok &&
              plan.CtxTokens == 512UL &&
              plan.KvBudgetMib == 512UL &&
              plan.KvBudgetMib < capCfg.KvMinMib &&
              plan.UnallocatedMib == (plan.UsableVramMib - plan.FixedMib - 512UL) &&
              (plan.FixedMib + plan.ReservedMoeMib + plan.KvBudgetMib + plan.UnallocatedMib) == plan.UsableVramMib,
              "W15 K4 (#935): max_ctx_tokens supersedes kv_min_mib and moves remainder to unallocated_mib");

        // Overflow guard on MiB -> bytes
        capCfg.TotalVramMib = ulong.MaxValue;
        capCfg.FreeVramMib = ulong.MaxValue;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlan(capCfg, out plan) == K4Status.ErrOverflow,
              "W15 K4: rejects MiB overflow in total_vram_mib");
    }

    static void CheckW15K4XcpuPolicyHostPinAndLazyMmproj()
    {
        // Fast B70 NEO link -> XCPU=0
        var inp = new K4LinkPolicyInput {
            LinkBwKnown = 1,
            H2dBwMbps = K4K5MoeAndPrefillGuardService.K4RefB70NeoH2dMbps,
            D2hBwMbps = K4K5MoeAndPrefillGuardService.K4RefB70NeoD2hMbps,
            PcieGen = 5u, PcieLanes = 16u,
            ExpertBytes = 4UL * 1024UL * 1024UL, TotalMoeBytes = 8UL * 1024UL * 1024UL * 1024UL,
            UsableVramMib = 30000UL, GpuDecodeBwMbps = 608000UL, ExpertsResidentInRam = 1,
            FreeRamMib = 24000UL, HostTierMib = 12000UL, PleTableBytes = 4UL * 1024UL * 1024UL * 1024UL,
            UserXcpuOverride = -1
        };
        K4LinkPolicyDecision dec;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.LinkClass == K4LinkClass.Fast && dec.XcpuMode == 0 && dec.UsePr2901CpuCombine == 0 &&
              dec.KeepWcRingOffNarrowLink == 0 && dec.XbufEnabled == 1 && dec.PleWarmEnabled == 1 &&
              (dec.ReasonFlags & K4ReasonFlags.DefaultGpuCopy) != 0 &&
              (dec.ReasonFlags & K4ReasonFlags.XbufEnabled) != 0 &&
              (dec.ReasonFlags & K4ReasonFlags.PleWarmEnabled) != 0,
              "W15 K4: fast Gen5 x16 B70 link defaults to XCPU=0 with XBUF and PLE_WARM enabled");

        // Wave U / V3-GPU narrow-capped nominal Gen4 x16 slot -> platform cap override + XCPU=1 + WC ring off
        inp.H2dBwMbps = K4K5MoeAndPrefillGuardService.K4RefRx9060XtCapH2dMbps;
        inp.D2hBwMbps = K4K5MoeAndPrefillGuardService.K4RefRx9060XtCapD2hMbps;
        inp.PcieGen = 4u; inp.PcieLanes = 16u;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.LinkClass == K4LinkClass.NarrowCapped && dec.XcpuMode == 1 && dec.UsePr2901CpuCombine == 1 &&
              dec.KeepWcRingOffNarrowLink == 1 &&
              (dec.ReasonFlags & K4ReasonFlags.MeasuredLinkCap) != 0 &&
              (dec.ReasonFlags & K4ReasonFlags.PlatformCapOverride) != 0,
              "W15 K4: narrow-capped Gen4 x16 triggers PlatformCapOverride, XCPU=1, PR 2901, and keeps WC ring off");

        // Trap #11 warning when forcing XCPU=1 on fast link
        inp.H2dBwMbps = 50000UL; inp.D2hBwMbps = 40000UL; inp.UserXcpuOverride = 1;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.XcpuMode == 1 && (dec.ReasonFlags & K4ReasonFlags.WarnTrap11FastLink) != 0,
              "W15 K4: user override XCPU=1 on fast link emits Trap #11 warning");

        // Slow link spec gate: B580 passes, fast GPU (>480 GB/s) skips, small expert skips
        inp.UserXcpuOverride = -1; inp.H2dBwMbps = 5000UL; inp.D2hBwMbps = 5000UL;
        inp.GpuDecodeBwMbps = 456000UL; inp.ExpertBytes = 2UL * 1024UL * 1024UL;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.LinkClass == K4LinkClass.Slow && dec.XcpuMode == 1 &&
              (dec.ReasonFlags & K4ReasonFlags.SlowLinkSpecGate) != 0,
              "W15 K4: slow link + B580 + >=1.5 MiB expert engages XCPU=1 spec gate");

        inp.GpuDecodeBwMbps = 608000UL;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.XcpuMode == 0 && (dec.ReasonFlags & K4ReasonFlags.FastGpuSkip) != 0,
              "W15 K4: slow link + fast GPU skips XCPU=1");

        inp.GpuDecodeBwMbps = 456000UL; inp.ExpertBytes = 512UL * 1024UL;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.XcpuMode == 0 && (dec.ReasonFlags & K4ReasonFlags.SmallExpertSkip) != 0,
              "W15 K4: slow link + small expert skips XCPU=1");

        // Massive host MoE >= 4x usable VRAM triggers XCPU=1 even on fast link
        inp.H2dBwMbps = 50000UL; inp.D2hBwMbps = 50000UL;
        inp.ExpertBytes = 4UL * 1024UL * 1024UL;
        inp.TotalMoeBytes = 64UL * 1024UL * 1024UL * 1024UL;
        inp.UsableVramMib = 12000UL;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.XcpuMode == 1 && (dec.ReasonFlags & K4ReasonFlags.MassiveHostMoe) != 0,
              "W15 K4: massive host MoE >= 4x usable VRAM engages XCPU=1");

        // Dense model & unknown link
        inp.ExpertBytes = 0UL; inp.TotalMoeBytes = 0UL; inp.LinkBwKnown = 0;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(inp, out dec) == K4Status.Ok &&
              dec.LinkClass == K4LinkClass.Unknown && dec.XcpuMode == 0 &&
              (dec.ReasonFlags & K4ReasonFlags.DenseModel) != 0 &&
              (dec.ReasonFlags & K4ReasonFlags.LinkUnknown) != 0,
              "W15 K4: unknown link + dense model defaults safely to XCPU=0");

        // HostPinBudget (CI-16GiB-safe pure math, never queries live machine RAM)
        ulong resMib, budMib;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeHostPinBudgetMib(16384UL, 32768UL, 0UL, out resMib, out budMib) == K4Status.Ok &&
              resMib == 12288UL && budMib == 4096UL,
              "W15 K4: 16 GiB RAM reserves 12 GiB and caps HostPinBudget at 4 GiB");
        Check(K4K5MoeAndPrefillGuardService.K4ComputeHostPinBudgetMib(65536UL, 60000UL, 0UL, out resMib, out budMib) == K4Status.Ok &&
              resMib == 14418UL && budMib == 50176UL,
              "W15 K4: 64 GiB RAM uses ceil(22%) reserve and GiB-aligned HostPinBudget");
        Check(K4K5MoeAndPrefillGuardService.K4ComputeHostPinBudgetMib(65536UL, 60000UL, 8192UL, out resMib, out budMib) == K4Status.Ok &&
              budMib == 8192UL,
              "W15 K4: WDDM desktop cap bounds HostPinBudget");
        Check(K4K5MoeAndPrefillGuardService.K4ComputeHostPinBudgetMib(0UL, 1024UL, 0UL, out resMib, out budMib) == K4Status.ErrInvalidArg,
              "W15 K4: 0 RAM returns ErrInvalidArg");

        // Lazy mmproj state machine
        K4LazyMmproj mm;
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojInit(out mm, 0UL, 0UL) == K4Status.Ok &&
              mm.State == K4MmprojLifecycle.Disabled && K4K5MoeAndPrefillGuardService.K4LazyMmprojActiveVramMib(mm) == 0UL,
              "W15 K4: text-only model initializes mmproj Disabled");
        int didAttach, didDetach;
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mm, K4RequestModality.Image, 4096UL, out didAttach) == K4Status.ErrInvalidState,
              "W15 K4: image request on Disabled mmproj returns ErrInvalidState");

        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojInit(out mm, 1434UL, 10UL) == K4Status.Ok &&
              mm.State == K4MmprojLifecycle.Detached &&
              K4K5MoeAndPrefillGuardService.K4LazyMmprojSavedVramMib(mm) == 1434UL &&
              K4K5MoeAndPrefillGuardService.K4LazyMmprojTryDetach(ref mm) == K4Status.ErrNotAttached,
              "W15 K4: lazy mmproj starts Detached saving 1434 MiB");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mm, K4RequestModality.TextOnly, 0UL, out didAttach) == K4Status.Ok &&
              didAttach == 0 && mm.State == K4MmprojLifecycle.Detached && mm.TextRequestsServed == 1UL,
              "W15 K4: text request does not attach lazy mmproj");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mm, K4RequestModality.Image, 1000UL, out didAttach) == K4Status.ErrInsufficientVram,
              "W15 K4: attach fails closed when available VRAM < mmproj_mib");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mm, K4RequestModality.Image, 2000UL, out didAttach) == K4Status.Ok &&
              didAttach == 1 && mm.State == K4MmprojLifecycle.Attached && mm.ActiveMultimodalInflight == 1UL &&
              K4K5MoeAndPrefillGuardService.K4LazyMmprojActiveVramMib(mm) == 1434UL,
              "W15 K4: image request attaches lazy mmproj and sets inflight=1");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojTryDetach(ref mm) == K4Status.ErrInvalidState,
              "W15 K4: cannot detach while multimodal request is inflight");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnIdleTick(ref mm, 20UL, 1, out didDetach) == K4Status.Ok &&
              didDetach == 0 && mm.State == K4MmprojLifecycle.Attached,
              "W15 K4: pressure detach waits while inflight > 0");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestEnd(ref mm, K4RequestModality.Image) == K4Status.Ok &&
              mm.ActiveMultimodalInflight == 0UL,
              "W15 K4: request end decrements inflight to 0");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnIdleTick(ref mm, 9UL, 0, out didDetach) == K4Status.Ok && didDetach == 0 &&
              K4K5MoeAndPrefillGuardService.K4LazyMmprojOnIdleTick(ref mm, 1UL, 0, out didDetach) == K4Status.Ok && didDetach == 1 &&
              mm.State == K4MmprojLifecycle.Detached && mm.DetachCount == 1UL,
              "W15 K4: idle detach triggers cleanly at threshold 10 ticks");
    }

    // =========================================================================
    // K5 Tests
    // =========================================================================

    static K5KernelDesc W15ValidK5Kernel(uint target)
    {
        return new K5KernelDesc {
            Target = target, GrfSize = 256u, SimdSize = 16u, WgSize = 512u,
            NumSg = 32u, SgMCount = 8u, SgNCount = 4u,
            SlmBytes = 0u, SpillBytes = 0u, PrivateBytes = 0u, ScratchBytes = 0u,
            ExtraWeightVramBytes = 0UL, UsesShortAOperand = 1u, UsesW4a4 = 0u, UsesFp64Spv = 0u
        };
    }

    static void CheckW15K5GuardsTileMapAndL2Strip()
    {
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.Ok) == "K5_OK" &&
              K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrXe2Grf256Wg512Crash) == "K5_ERR_XE2_GRF256_WG512_CRASH" &&
              K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrLocal256Rejected) == "K5_ERR_LOCAL256_REJECTED",
              "W15 K5: status string table matches C99");

        K5TargetInfo b70, b580, b50, badSku;
        Check(K4K5MoeAndPrefillGuardService.K5TargetGetInfo((uint)K5TargetSku.BmgG31B70, out b70) == K5Status.Ok &&
              b70.DieIsG31 == 1u && b70.XeCoreCount == 32u && b70.L2StripCapBytes == 8u * 1024u * 1024u && b70.IsSiliconVerified == 1u &&
              K4K5MoeAndPrefillGuardService.K5TargetGetInfo((uint)K5TargetSku.BmgG21B580, out b580) == K5Status.Ok &&
              b580.DieIsG31 == 0u && b580.XeCoreCount == 20u && b580.L2StripCapBytes == 6u * 1024u * 1024u && b580.IsSiliconVerified == 0u &&
              K4K5MoeAndPrefillGuardService.K5TargetGetInfo((uint)K5TargetSku.BmgG21B50, out b50) == K5Status.Ok &&
              b50.XeCoreCount == 16u && b50.PinBwGbps == 224u && b50.IsSiliconVerified == 0u &&
              K4K5MoeAndPrefillGuardService.K5TargetGetInfo(99u, out badSku) == K5Status.ErrBadTarget,
              "W15 K5: target SKU table honors silicon verification honesty");

        uint hz;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(256u, 16u, 512u, out hz) == K5Status.Ok && hz == 0u &&
              K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(256u, 16u, 528u, out hz) == K5Status.ErrXe2Grf256Wg512Crash &&
              hz == K4K5MoeAndPrefillGuardService.K5ZeErrLoad0x78000013 &&
              K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(128u, 16u, 1040u, out hz) == K5Status.ErrXe2Grf128Wg1024 &&
              K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(64u, 16u, 256u, out hz) == K5Status.ErrBadGrfSize &&
              K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(256u, 32u, 512u, out hz) == K5Status.ErrBadSimdSize &&
              K4K5MoeAndPrefillGuardService.K5ValidateGrfWg(256u, 16u, 500u, out hz) == K5Status.ErrBadWgSize,
              "W15 K5: GRF/SIMD/WG guard catches Trap #5 0x78000013 and invalid geometries");

        uint ws, kf;
        Check(K4K5MoeAndPrefillGuardService.K5ComputeWaveSlots((uint)K5TargetSku.BmgG31B70, 256u, 16u, 512u, 48u, out ws, out kf) == K5Status.Ok &&
              ws == 32u && kf == 2u &&
              K4K5MoeAndPrefillGuardService.K5ComputeWaveSlots((uint)K5TargetSku.BmgG21B580, 256u, 16u, 512u, 16u, out ws, out kf) == K5Status.Ok &&
              ws == 20u && kf == 1u,
              "W15 K5: wave slots and 2-K-slice wave folding match G31=32 / G21=20");

        K5GuardReport rep;
        K5KernelDesc d = W15ValidK5Kernel((uint)K5TargetSku.BmgG31B70);
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(d, 40u, out rep) == K5Status.Ok &&
              rep.AccGrfsPerSg == 64u && rep.HeadroomGrfsPerSg == 192u && rep.WaveSlots == 32u && rep.KFoldSuggested == 2u,
              "W15 K5: accepts valid Local=512 (8x4) zero-SLM zero-spill zero-extra-VRAM descriptor");

        K5KernelDesc bad = d; bad.WgSize = 1024u; bad.NumSg = 64u; bad.SgMCount = 8u; bad.SgNCount = 8u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrXe2Grf256Wg512Crash &&
              rep.ZeHazardCode == 0x78000013u,
              "W15 K5: descriptor guard catches Trap #5");
        bad = d; bad.WgSize = 256u; bad.NumSg = 16u; bad.SgMCount = 4u; bad.SgNCount = 4u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrLocal256Rejected,
              "W15 K5: rejects Local=256 (4x4 SGs, Trap #16)");
        bad = d; bad.SlmBytes = 16u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrSlmForbidden,
              "W15 K5: rejects SLM > 0");
        bad = d; bad.SpillBytes = 4u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrSpillNonZero,
              "W15 K5: rejects spill > 0");
        bad = d; bad.ExtraWeightVramBytes = 64UL;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrExtraVramForbidden,
              "W15 K5: rejects extra permanent weight VRAM > 0");
        bad = d; bad.UsesShortAOperand = 0u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrBadDpasAOperand,
              "W15 K5: rejects non-short8 DPAS A operand");
        bad = d; bad.UsesW4a4 = 1u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrW4a4Forbidden,
              "W15 K5: rejects W4A4 (Trap #13)");
        bad = d; bad.UsesFp64Spv = 1u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(bad, 1u, out rep) == K5Status.ErrFp64SpvForbidden,
              "W15 K5: rejects OpCapability Float64 .spv");

        // L2 strip planner
        K5L2StripPlan sp;
        Check(K4K5MoeAndPrefillGuardService.K5PlanL2Strip((uint)K5TargetSku.BmgG21B580, 1024u, 4096u, out sp) == K5Status.Ok &&
              sp.WeightsI8Bytes == 4194304UL && sp.ScalesF32Bytes == 4096UL &&
              sp.PermanentExtraVramBytes == 0UL && sp.FitsL2Cap == 1u &&
              K4K5MoeAndPrefillGuardService.K5PlanL2Strip((uint)K5TargetSku.BmgG21B580, 2048u, 4096u, out sp) == K5Status.ErrL2StripTooLarge &&
              K4K5MoeAndPrefillGuardService.K5PlanL2Strip((uint)K5TargetSku.BmgG31B70, 1920u, 4096u, out sp) == K5Status.Ok,
              "W15 K5: L2 strip planner enforces 6 MiB G21 and 8 MiB G31 caps with 0 permanent VRAM");

        // Local=512 tile map with GROUP_SIZE_M swizzle & tail clamping
        var req = new K5TileMapReq {
            Target = (uint)K5TargetSku.BmgG21B580, M = 300u, N = 200u, K = 64u, GroupSizeM = 8u,
            SgMCount = 8u, SgNCount = 4u, WgSize = 512u, SimdSize = 16u, GrfSize = 256u,
            Pid = 3u, SgId = 31u, LdaBytes = 64UL, LdbBytes = 64UL, LdcElems = 200UL,
            AlignMode = (uint)K5AlignMode.Hw2dBlock
        };
        K5TileMapOut tm;
        Check(K4K5MoeAndPrefillGuardService.K5TileMap(req, out tm) == K5Status.Ok &&
              tm.NumMTiles == 2u && tm.NumNTiles == 2u && tm.TotalWgs == 4u &&
              tm.TileM == 1u && tm.TileN == 1u && tm.SgM == 7u && tm.SgN == 3u &&
              tm.M0 == 480u && tm.ValidM == 0u && tm.IsTailM == 1u && tm.N0 == 224u && tm.ValidN == 0u,
              "W15 K5: tile_map swizzles GROUP_SIZE_M and clamps tail SGs cleanly");
        req.BaseAAddr = 8UL;
        Check(K4K5MoeAndPrefillGuardService.K5TileMap(req, out tm) == K5Status.ErrBadAlign,
              "W15 K5: tile_map rejects unaligned HW_2D_BLOCK base address");
        req.BaseAAddr = 0UL; req.AlignMode = (uint)K5AlignMode.Any; req.Pid = 4u;
        Check(K4K5MoeAndPrefillGuardService.K5TileMap(req, out tm) == K5Status.ErrOobTile,
              "W15 K5: tile_map rejects OOB pid");
    }

    static void CheckW15K5LayoutsQuantDotDpasAndGemm()
    {
        // Odd matrix pack/unpack round-trip (16r8x1c B + 8r16x1c A)
        const uint m = 11u, n = 19u, k = 37u;
        var a = new sbyte[m * k];
        var b = new sbyte[n * k];
        for (int i = 0; i < a.Length; i++) a[i] = unchecked((sbyte)((i * 37 + 13) % 251 - 125));
        for (int i = 0; i < b.Length; i++) b[i] = unchecked((sbyte)((i * 53 + 7) % 247 - 123));

        var bTiles = new K5VnniB16r8x1c[4];
        int numTiles;
        Check(K4K5MoeAndPrefillGuardService.K5BPack16r8x1cMatrix(b, n, k, (int)k, bTiles, out numTiles) == K5Status.Ok && numTiles == 4,
              "W15 K5: 16r8x1c full matrix pack produces 4 tiles for 19x37");
        var bOut = new sbyte[n * k];
        Check(K4K5MoeAndPrefillGuardService.K5BUnpack16r8x1cMatrix(bTiles, numTiles, bOut, n, k, (int)k) == K5Status.Ok &&
              bOut.SequenceEqual(b),
              "W15 K5: 16r8x1c pack/unpack round-trip is bit-exact on odd shapes");
        sbyte ext;
        Check(K4K5MoeAndPrefillGuardService.K5BExtractI816r8x1c(bTiles[0], 3u, 15u, out ext) == K5Status.Ok && ext == b[3 * k + 15],
              "W15 K5: extract_i8_16r8x1c reads exact element");

        var aTile = new K5VnniA8r16x1c();
        var aOut = new sbyte[m * k];
        Check(K4K5MoeAndPrefillGuardService.K5APack8r16x1cTile(a, m, k, (int)k, 8u, 32u, (uint)K5AlignMode.Any, 0UL, aTile) == K5Status.Ok &&
              K4K5MoeAndPrefillGuardService.K5AUnpack8r16x1cTile(aTile, aOut, m, k, (int)k, 8u, 32u) == K5Status.Ok,
              "W15 K5: 8r16x1c A-operand tail tile pack/unpack succeeds");
        bool aTailOk = true;
        for (int r = 8; r < (int)m; r++) for (int c = 32; c < (int)k; c++) if (aOut[r * (int)k + c] != a[r * (int)k + c]) aTailOk = false;
        Check(aTailOk, "W15 K5: 8r16x1c A-operand tail bytes match identically");

        // Symmetric per-row INT8 quant (including zero row & NaN fail-closed)
        double[] srcQ = { 0.0, 0.0, 0.0, 0.0, -12.7, 6.35, 0.0, 12.7 };
        var dstQ = new sbyte[8];
        var scQ = new double[2];
        Check(K4K5MoeAndPrefillGuardService.K5QuantRowsSymI8F64(srcQ, 2u, 4u, 4, dstQ, 4, scQ) == K5Status.Ok &&
              scQ[0] == 1.0 && dstQ[0] == 0 && dstQ[3] == 0 &&
              Math.Abs(scQ[1] - 0.1) < 1e-12 && dstQ[4] == -127 && dstQ[5] == 64 && dstQ[7] == 127,
              "W15 K5: symmetric INT8 quant clamps to [-127,127] and handles zero rows");
        srcQ[0] = double.NaN;
        dstQ[4] = 99;
        Check(K4K5MoeAndPrefillGuardService.K5QuantRowsSymI8F64(srcQ, 2u, 4u, 4, dstQ, 4, scQ) == K5Status.ErrNonFinite && dstQ[4] == 99,
              "W15 K5: symmetric INT8 quant is two-pass fail-closed on NaN");

        // Int32 overflow vs saturate dot product (131072 * (-128)*(-128) = 2^31 = INT32_MAX + 1)
        const int bigK = 131072;
        var neg128 = new sbyte[bigK];
        for (int i = 0; i < bigK; i++) neg128[i] = -128;
        long acc64;
        int acc32;
        uint didSat;
        Check(K4K5MoeAndPrefillGuardService.K5DotS8S8I64(neg128, 0, neg128, 0, (uint)bigK, out acc64) == K5Status.Ok && acc64 == 2147483648L &&
              K4K5MoeAndPrefillGuardService.K5DotS8S8I32(neg128, 0, neg128, 0, (uint)bigK, (uint)K5AccMode.FailClosedI32, out acc32, out didSat) == K5Status.ErrInt32Overflow &&
              K4K5MoeAndPrefillGuardService.K5DotS8S8I32(neg128, 0, neg128, 0, (uint)bigK, (uint)K5AccMode.SaturateI32, out acc32, out didSat) == K5Status.Ok &&
              acc32 == int.MaxValue && didSat == 1u,
              "W15 K5: dot s8xs8 catches exact INT32_MAX+1 overflow and saturates cleanly");

        // Bit-exact ref GEMM vs 16r8x1c tiled DPAS GEMM on odd 11x19x37 shape
        double[] aSc = W15SeqDoubles((int)m, 1.0, 0.5);
        double[] bSc = W15SeqDoubles((int)n, 2.0, 0.5);
        var cRef = new double[m * n];
        var cTile = new double[m * n];
        K5GemmStats stRef, stTile;
        K5Status refStatus = K4K5MoeAndPrefillGuardService.K5GemmS8S8RefF64(a, b, aSc, bSc, m, n, k, (int)k, (int)k, (int)n, (uint)K5AccMode.FailClosedI32, cRef, 0, out stRef);
        K5Status tileStatus = K4K5MoeAndPrefillGuardService.K5GemmS8S816r8x1cF64(a, b, aSc, bSc, m, n, k, (int)k, (int)k, (int)n, (uint)K5AlignMode.Any, 0UL, 0UL, (uint)K5AccMode.FailClosedI32, cTile, 0, out stTile);
        Check(refStatus == K5Status.Ok, "W15 K5: ref GEMM succeeds on odd 11x19x37");
        Check(tileStatus == K5Status.Ok, "W15 K5: 16r8x1c DPAS GEMM succeeds on odd 11x19x37");
        bool bitExact = true;
        for (int i = 0; i < cRef.Length; i++) if (BitConverter.DoubleToInt64Bits(cRef[i]) != BitConverter.DoubleToInt64Bits(cTile[i])) bitExact = false;
        Check(bitExact, "W15 K5: 16r8x1c GEMM matches naive ref GEMM bit-for-bit");
        Check(stRef.MinAccI64 == stTile.MinAccI64, "W15 K5: ref and 16r8x1c GEMM match exact MinAccI64");
        Check(stRef.MaxAccI64 == stTile.MaxAccI64, "W15 K5: ref and 16r8x1c GEMM match exact MaxAccI64");

        // Fail-closed leaves C_out untouched on bad scale
        cTile[0] = 12345.0;
        bSc[0] = double.PositiveInfinity;
        Check(K4K5MoeAndPrefillGuardService.K5GemmS8S816r8x1cF64(a, b, aSc, bSc, m, n, k, (int)k, (int)k, (int)n, (uint)K5AlignMode.Any, 0UL, 0UL, (uint)K5AccMode.FailClosedI32, cTile, 0, out stTile) == K5Status.ErrNonFinite &&
              cTile[0] == 12345.0,
              "W15 K5: 16r8x1c GEMM leaves C_out untouched on non-finite scale");
    }

    static void CheckW15K5IkcVec2PackVerifier()
    {
        // Build a synthetic IKCVEC2 blob with 1 dot positive case + 1 guard negative control (Local=256 Trap #16)
        // Layout: [0..64) hdr | [64..128) c0 desc | [128..192) c0 in | [192..256) c0 gold |
        //         [256..384) c1 desc | [384..448) c1 gold | [448..576) TOC (2*64)
        var blob = new byte[576];
        byte[] magic = { (byte)'I', (byte)'K', (byte)'C', (byte)'V', (byte)'E', (byte)'C', (byte)'2', 0 };
        Buffer.BlockCopy(magic, 0, blob, 0, 8);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 8, 2u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 12, K4K5MoeAndPrefillGuardService.K5VecEndianTag);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 16, K4K5MoeAndPrefillGuardService.K5VecPackS8x8Prefill);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 20, 2u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 24, K4K5MoeAndPrefillGuardService.K5VecFlagHasNegControl);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 32, (ulong)(blob.Length - 64));
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 40, 448UL);
        uint hdrCrc = K4K5MoeAndPrefillGuardService.K5Crc32c(0u, blob, 0, 64);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 28, hdrCrc);

        // Case 0: Dot K=4, a=[1,2,3,4], b=[5,6,7,8] -> 70
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 64, 4u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 68, (uint)K5AccMode.FailClosedI32);
        blob[128] = 1; blob[129] = 2; blob[130] = 3; blob[131] = 4;
        blob[132] = 5; blob[133] = 6; blob[134] = 7; blob[135] = 8;
        K4K5MoeAndPrefillGuardService.K5WrI32Le(blob, 192, 70);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 196, 0u);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 200, 70UL);
        uint g0Crc = K4K5MoeAndPrefillGuardService.K5Crc32c(0u, blob, 192, 16);

        // Case 1: GuardCheck Local=256 (4x4 SGs) -> ErrLocal256Rejected (-17)
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 0, (uint)K5TargetSku.BmgG31B70);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 4, 256u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 8, 16u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 12, 256u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 16, 16u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 20, 4u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 24, 4u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 44, 1u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 256 + 56, 1u);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(blob, 384 + 0, (int)K5Status.ErrLocal256Rejected);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 384 + 8, 32u);
        uint g1Crc = K4K5MoeAndPrefillGuardService.K5Crc32c(0u, blob, 384, 28);

        // TOC 0 at 448
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 448 + 0, 10u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 448 + 4, (uint)K5VecOp.DotS8S8I32);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(blob, 448 + 8, 0);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 448 + 16, 64UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 448 + 24, 128UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 448 + 32, 8UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 448 + 40, 192UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 448 + 48, 16UL);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 448 + 56, g0Crc);
        // TOC 1 at 512
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 512 + 0, 11u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 512 + 4, (uint)K5VecOp.GuardCheck);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(blob, 512 + 8, (int)K5Status.ErrLocal256Rejected);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 512 + 16, 256UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 512 + 24, 0UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 512 + 32, 0UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 512 + 40, 384UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(blob, 512 + 48, 28UL);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(blob, 512 + 56, g1Crc);

        K5VecReport vrep;
        Check(K4K5MoeAndPrefillGuardService.K5VecVerifyPack(blob, K4K5MoeAndPrefillGuardService.K5VecPackS8x8Prefill, new double[64], new sbyte[64], out vrep) == K5Status.Ok &&
              vrep.CasesTotal == 2u && vrep.CasesPassed == 2u && vrep.PositiveCases == 1u && vrep.NegativeCases == 1u,
              "W15 K5: IKCVEC2 verifier passes positive dot and negative Local=256 guard control");

        blob[192] ^= 1;
        Check(K4K5MoeAndPrefillGuardService.K5VecVerifyPack(blob, K4K5MoeAndPrefillGuardService.K5VecPackS8x8Prefill, new double[64], new sbyte[64], out vrep) == K5Status.ErrVecBadCrc &&
              vrep.FirstFailedCaseId == 0u,
              "W15 K5: IKCVEC2 verifier catches tampered golden CRC-32C (reports TOC index 0 matching C99)");
        blob[192] ^= 1;
        blob[0] = (byte)'X';
        Check(K4K5MoeAndPrefillGuardService.K5VecVerifyPack(blob, K4K5MoeAndPrefillGuardService.K5VecPackS8x8Prefill, new double[64], new sbyte[64], out vrep) == K5Status.ErrVecBadMagic,
              "W15 K5: IKCVEC2 verifier catches bad magic");
    }

    // =========================================================================
    // I4 Tests (ikc_flagship_ops)
    // =========================================================================

    static void CheckW15I4MathComparePoisonAndVec2()
    {
        Check(I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.Ok) == "IKC_FOP_OK" &&
              I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrPoisonLeak) == "IKC_FOP_ERR_POISON_LEAK" &&
              I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrContractViolation) == "IKC_FOP_ERR_CONTRACT_VIOLATION",
              "W15 I4: status string table matches C99");

        Check(I4I5I6IkcOraclesService.SqrtF64(2.0) == Math.Sqrt(2.0) &&
              I4I5I6IkcOraclesService.SqrtF64(0.0) == 0.0 &&
              double.IsNaN(I4I5I6IkcOraclesService.SqrtF64(-1.0)) &&
              Math.Abs(I4I5I6IkcOraclesService.ExpF64(1.0) - Math.E) < 1e-15 &&
              Math.Abs(I4I5I6IkcOraclesService.LnF64(Math.E) - 1.0) < 1e-15 &&
              Math.Abs(I4I5I6IkcOraclesService.SinF64(0.7) - Math.Sin(0.7)) < 1e-15 &&
              Math.Abs(I4I5I6IkcOraclesService.CosF64(0.7) - Math.Cos(0.7)) < 1e-15 &&
              I4I5I6IkcOraclesService.SigmoidF64(50.0) == 1.0 &&
              I4I5I6IkcOraclesService.SiluF64(0.0) == 0.0,
              "W15 I4: freestanding IEEE-754 math matches System.Math to <=1e-15 (0-ULP sqrt)");

        // Poison fill & check
        var pbuf = new byte[16];
        I4I5I6IkcOraclesService.FopPoisonFillU32(pbuf, I4I5I6IkcOraclesService.FopPoisonU32);
        uint[] words = { I4I5I6IkcOraclesService.FopPoisonU32, I4I5I6IkcOraclesService.FopPoisonU32, 0u };
        int badIdx;
        Check(BitConverter.ToUInt32(pbuf, 0) == I4I5I6IkcOraclesService.FopPoisonU32 &&
              I4I5I6IkcOraclesService.FopPoisonCheckWords(words, 2, I4I5I6IkcOraclesService.FopPoisonU32, out badIdx) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopPoisonCheckWords(words, 3, I4I5I6IkcOraclesService.FopPoisonU32, out badIdx) == IkcFopStatus.ErrPoisonLeak && badIdx == 2,
              "W15 I4: poison fill and sentinel leak detector work");

        // .ikcvec v2 round-trip
        var vec = new byte[192];
        var hdrIn = new IkcFopVecHdr { PackId = I4I5I6IkcOraclesService.FopPackGdn, NumCases = 1u, PayloadBytes = 128UL, TocOffset = 128UL };
        Check(I4I5I6IkcOraclesService.FopVecEncodeHdr(hdrIn, vec) == IkcFopStatus.Ok,
              "W15 I4: .ikcvec v2 header encode succeeds");
        var caseBuf = new byte[64];
        var cIn = new IkcFopVecCase { CaseId = 7u, Op = 5u, ExpectedStatus = 0, DescOffset = 64UL, InputOffset = 64UL, InputBytes = 8UL, GoldenF64Offset = 72UL, GoldenF64Bytes = 8UL, GoldenCrc32c = I4I5I6IkcOraclesService.Crc32c(0u, vec, 72, 8) };
        I4I5I6IkcOraclesService.FopVecEncodeCase(cIn, caseBuf);
        Buffer.BlockCopy(caseBuf, 0, vec, 128, 64);
        IkcFopVecHdr hdrOut;
        IkcFopVecCase cOut;
        Check(I4I5I6IkcOraclesService.FopVecParseHdr(vec, I4I5I6IkcOraclesService.FopPackGdn, out hdrOut) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopVecGetCase(vec, hdrOut, 0u, out cOut) == IkcFopStatus.Ok && cOut.CaseId == 7u,
              "W15 I4: .ikcvec v2 header and case round-trip cleanly");
        vec[24] ^= 1;
        Check(I4I5I6IkcOraclesService.FopVecParseHdr(vec, I4I5I6IkcOraclesService.FopPackGdn, out hdrOut) == IkcFopStatus.ErrCrcMismatch,
              "W15 I4: .ikcvec v2 header CRC catches tamper");

        // Compare exact & f32-vs-f64
        IkcFopCmpMetrics cm;
        Check(I4I5I6IkcOraclesService.FopCompareExactBitF64(new[] { 1.0, 2.0 }, new[] { 1.0, 2.0 }, 2, out cm) == IkcFopStatus.Ok && cm.BitExact == 1 &&
              I4I5I6IkcOraclesService.FopCompareF32VsF64(new[] { 1.0, 2.0 }, new[] { 1.0f, 2.0f }, 2, 0UL, 0.0, 0.0, 100.0, out cm) == IkcFopStatus.Ok && cm.SqnrDb == 300.0,
              "W15 I4: exact bit and f32-vs-f64 comparators pass");
    }

    static void CheckW15I4GdnAndMla()
    {
        // GDN V-head 128-block permute involution
        double[] vhIn = W15SeqDoubles(4 * 128, 3.0, 1.0);
        var vhTiled = new double[4 * 128];
        var vhBack = new double[4 * 128];
        Check(I4I5I6IkcOraclesService.GdnPermuteVHeadsF64(2u, 4u, 128u, 1, 1, vhIn, vhTiled) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.GdnPermuteVHeadsF64(2u, 4u, 128u, 1, 0, vhTiled, vhBack) == IkcFopStatus.Ok &&
              vhBack.SequenceEqual(vhIn) &&
              I4I5I6IkcOraclesService.GdnPermuteVHeadsF64(2u, 4u, 64u, 1, 1, vhIn, vhTiled) == IkcFopStatus.ErrBadAlign,
              "W15 I4 GDN: V-head 128-block grouped<->tiled permutation is exact involution and enforces 128");

        // GDN sequential vs chunkwise WY parity + raw gate guard
        var gp = new IkcFopGdnParams { SeqLen = 5u, NumKHeads = 2u, NumVHeads = 4u, HeadDimK = 4u, HeadDimV = 3u, ConvKernel = 0u, ChunkSize = 3u, Eps = 1e-6, VHeadTiled = 1, UseRawGates = 1, ApplyQScale = 1 };
        double[] q = W15SeqDoubles(5 * 2 * 4, 1.1, 1.0);
        double[] k = W15SeqDoubles(5 * 2 * 4, 2.2, 1.0);
        double[] v = W15SeqDoubles(5 * 4 * 3, 3.3, 1.0);
        double[] gRaw = Enumerable.Range(0, 20).Select(i => -0.05 * (i % 5 + 1)).ToArray();
        double[] bRaw = Enumerable.Range(0, 20).Select(i => -0.5 + 0.1 * i).ToArray();
        double[] s0 = W15SeqDoubles(4 * 4 * 3, 4.4, 0.2);
        var sSeq = (double[])s0.Clone();
        var sWy = (double[])s0.Clone();
        var oSeq = new double[5 * 4 * 3];
        var oWy = new double[5 * 4 * 3];
        ulong scrBytes;
        I4I5I6IkcOraclesService.GdnWyScratchBytes(gp, out scrBytes);
        var scr = new double[(scrBytes + 7UL) / 8UL];
        IkcFopCmpMetrics gdnMet, gdnStateMet;
        Check(I4I5I6IkcOraclesService.GdnSequentialF64(gp, q, k, v, gRaw, bRaw, sSeq, oSeq) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.GdnChunkWyF64(gp, q, k, v, gRaw, bRaw, sWy, oWy, scr) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareF64VsF64(oSeq, oWy, oSeq.Length, 1e-12, 1e-12, out gdnMet) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareF64VsF64(sSeq, sWy, sSeq.Length, 1e-12, 1e-12, out gdnStateMet) == IkcFopStatus.Ok,
              "W15 I4 GDN: chunkwise WY matches sequential recurrence to <=1e-12 on outputs and state");

        var gBad = (double[])gRaw.Clone(); gBad[0] = 0.01;
        Check(I4I5I6IkcOraclesService.GdnSequentialF64(gp, q, k, v, gBad, bRaw, (double[])s0.Clone(), oSeq) == IkcFopStatus.ErrInvalidArg,
              "W15 I4 GDN: positive log-decay gate rejected fail-closed");

        // Snapshot/restore + CRC tamper + tree-verify rollback bit-exact match
        var snap = new double[sSeq.Length];
        uint sCrc;
        Check(I4I5I6IkcOraclesService.GdnStateSnapshot(sSeq, sSeq.Length, snap, out sCrc) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.GdnStateRestore(snap, snap.Length, sCrc, sWy) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.GdnStateRestore(snap, snap.Length, sCrc ^ 1u, sWy) == IkcFopStatus.ErrCrcMismatch,
              "W15 I4 GDN: state snapshot/restore CRC check works");

        // Tree with 4 nodes: 0 -> 1 -> 3 (accepted), 0 -> 2 (rejected branch)
        int[] parents = { -1, 0, 0, 1 };
        uint[] accept = { 0u, 1u, 3u };
        gp.SeqLen = 4u; gp.ConvKernel = 0u;
        ulong tScrBytes;
        I4I5I6IkcOraclesService.GdnTreeScratchBytes(gp, 4u, out tScrBytes);
        var sTree = (double[])s0.Clone();
        var oTree = new double[4 * 4 * 3];
        Check(I4I5I6IkcOraclesService.GdnTreeVerifyRollbackF64(gp, 4u, parents, accept, 3u, q, k, v, gRaw, bRaw, null, null, null, sTree, oTree, new double[(tScrBytes + 7UL) / 8UL]) == IkcFopStatus.Ok,
              "W15 I4 GDN: tree-verify rollback succeeds");
        var sAccept = (double[])s0.Clone();
        var oAcc = new double[3 * 4 * 3];
        var qAcc = new double[3 * 8]; var kAcc = new double[3 * 8]; var vAcc = new double[3 * 12];
        var gAcc = new double[3 * 4]; var bAcc = new double[3 * 4];
        for (int i = 0; i < 3; i++) {
            Array.Copy(q, (int)accept[i] * 8, qAcc, i * 8, 8);
            Array.Copy(k, (int)accept[i] * 8, kAcc, i * 8, 8);
            Array.Copy(v, (int)accept[i] * 12, vAcc, i * 12, 12);
            Array.Copy(gRaw, (int)accept[i] * 4, gAcc, i * 4, 4);
            Array.Copy(bRaw, (int)accept[i] * 4, bAcc, i * 4, 4);
        }
        gp.SeqLen = 3u;
        I4I5I6IkcOraclesService.GdnSequentialF64(gp, qAcc, kAcc, vAcc, gAcc, bAcc, sAccept, oAcc);
        Check(I4I5I6IkcOraclesService.FopCompareExactBitF64(sAccept, sTree, sAccept.Length, out gdnStateMet) == IkcFopStatus.Ok,
              "W15 I4 GDN: tree-verify rollback final state is bit-identical to accepted path");

        // MLA materialized vs absorbed + block-4 top-k + poisoned tail page guard
        var mp = new IkcFopMlaParams { NumHeads = 2u, KvLoraRank = 6u, QkNopeDim = 4u, QkRopeDim = 2u, VHeadDim = 5u, SeqLen = 5u, Scale = 0.0 };
        double[] qn = W15SeqDoubles(2 * 4, 1.0, 0.5), qr = W15SeqDoubles(2 * 2, 2.0, 0.5);
        double[] ckv = W15SeqDoubles(5 * 6, 3.0, 0.5), kpe = W15SeqDoubles(5 * 2, 4.0, 0.5);
        double[] wuk = W15SeqDoubles(2 * 4 * 6, 5.0, 0.3), wuv = W15SeqDoubles(2 * 5 * 6, 6.0, 0.3);
        var oMat = new double[2 * 5]; var oAbs = new double[2 * 5];
        ulong mScr; I4I5I6IkcOraclesService.MlaScratchBytes(mp, out mScr);
        var mBuf = new double[(mScr + 7UL) / 8UL];
        IkcFopCmpMetrics mMet;
        Check(I4I5I6IkcOraclesService.MlaMaterializedF64(mp, qn, qr, ckv, kpe, wuk, wuv, oMat, mBuf) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.MlaAbsorbedF64(mp, qn, qr, ckv, kpe, wuk, wuv, oAbs, mBuf) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareF64VsF64(oMat, oAbs, oMat.Length, 1e-12, 1e-12, out mMet) == IkcFopStatus.Ok,
              "W15 I4 MLA: absorbed decode matches materialized prefill to <=1e-12");

        double[] tokSc = { 1.0, 3.0, 2.0, 0.5, 4.0, 4.0, 1.0, 2.0, 4.0, 0.0 };
        var blkSc = new double[3]; uint nBlk;
        var selIdx = new uint[2]; uint nSel;
        Check(I4I5I6IkcOraclesService.MlaScoreBlocks4F64(tokSc, 10u, blkSc, 3u, out nBlk) == IkcFopStatus.Ok && nBlk == 3u &&
              blkSc[0] == 3.0 && blkSc[1] == 4.0 && blkSc[2] == 4.0 &&
              I4I5I6IkcOraclesService.MlaSelectBlock4TopK(blkSc, 3u, 8u, selIdx, out nSel) == IkcFopStatus.Ok &&
              nSel == 2u && selIdx[0] == 1u && selIdx[1] == 2u,
              "W15 I4 MLA: block-4 max-pool and top-K canonical tie-break select lower block index");

        var pp = new IkcFopMlaPagedParams { Base = mp, PageSize = 4u, NumLogicalPages = 2u, NumPhysPages = 3u, EnforceTailMask = 1 };
        int[] pt = { 2, 0 };
        var pCKv = new float[3 * 4 * 6];
        var pKPe = new float[3 * 4 * 2];
        for (int t = 0; t < 5; t++) {
            int phys = pt[t / 4], off = t % 4;
            for (int r = 0; r < 6; r++) pCKv[(phys * 4 + off) * 6 + r] = (float)ckv[t * 6 + r];
            for (int dr = 0; dr < 2; dr++) pKPe[(phys * 4 + off) * 2 + dr] = (float)kpe[t * 2 + dr];
        }
        var oPaged = new double[2 * 5];
        Check(I4I5I6IkcOraclesService.MlaPoisonTailPagesF32(pCKv, pKPe, pp, pt, I4I5I6IkcOraclesService.FopPoisonU32) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.MlaPagedAbsorbedF64(pp, qn, qr, pCKv, pKPe, pt, wuk, wuv, oPaged, new double[64]) == IkcFopStatus.Ok,
              "W15 I4 MLA: masked paged absorbed skips poisoned tail slots cleanly");
        pp.EnforceTailMask = 0;
        Check(I4I5I6IkcOraclesService.MlaPagedAbsorbedF64(pp, qn, qr, pCKv, pKPe, pt, wuk, wuv, oPaged, new double[64]) == IkcFopStatus.ErrPoisonLeak,
              "W15 I4 MLA: unmasked paged absorbed catches poisoned tail slot leak");
        Check(I4I5I6IkcOraclesService.MlaValidatePageTable(new[] { 0, 5 }, 2u, 3u, 5u, 4u) == IkcFopStatus.ErrOobIndex,
              "W15 I4 MLA: page table validator catches OOB physical page");
    }

    static void CheckW15I4Gemma4LoraAndLoopedCdb()
    {
        // Gemma 4 SWA 256 / Global 512 / shared KV / ckpt save+restore
        var swaP = new IkcFopGemma4AttnParams {
            LayerIdx = 3u, SharedKvSrcLayer = 1u, NumQHeads = 2u, NumKvHeads = 1u,
            HeadDim = 256u, SwaWindow = 3u, KvCapacity = 3u, RopeTheta = 10000.0, RopePartialFactor = 1.0,
            IsSwa = 1, ApplyRope = 1
        };
        IkcFopGemma4AttnParams badShared = swaP; badShared.SharedKvSrcLayer = 3u;
        Check(I4I5I6IkcOraclesService.Gemma4AttnValidate(badShared) == IkcFopStatus.ErrContractViolation,
              "W15 I4 Gemma4: rejects shared_kv_src_layer >= layer_idx");
        IkcFopGemma4AttnParams badHd = swaP; badHd.HeadDim = 128u;
        Check(I4I5I6IkcOraclesService.Gemma4AttnValidate(badHd) == IkcFopStatus.ErrBadShape,
              "W15 I4 Gemma4: rejects head_dim not in {256, 512}");

        IkcFopGemma4KvCache cache, cache2;
        I4I5I6IkcOraclesService.Gemma4CacheInit(swaP, new double[768], new double[768], new int[3], out cache);
        I4I5I6IkcOraclesService.Gemma4CacheInit(swaP, new double[768], new double[768], new int[3], out cache2);
        for (int t = 0; t < 4; t++)
            I4I5I6IkcOraclesService.Gemma4CacheAppendF64(swaP, cache, W15SeqDoubles(256, t + 1.0, 0.2), W15SeqDoubles(256, t + 10.0, 0.2), t);
        var ks = new double[768]; var vs = new double[768]; var ps = new int[3];
        IkcFopGemma4Ckpt ckpt;
        Check(I4I5I6IkcOraclesService.Gemma4CkptSave(cache, ks, vs, ps, out ckpt) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.Gemma4CkptRestore(swaP, ckpt, cache2) == IkcFopStatus.Ok,
              "W15 I4 Gemma4: checkpoint save/restore succeeds on wrapped SWA ring");
        var qTok = W15SeqDoubles(512, 9.0, 0.2);
        var oa = new double[512]; var ob = new double[512];
        IkcFopCmpMetrics g4m;
        Check(I4I5I6IkcOraclesService.Gemma4AttendTokenF64(swaP, cache, qTok, 3, oa) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.Gemma4AttendTokenF64(swaP, cache2, qTok, 3, ob) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareExactBitF64(oa, ob, 512, out g4m) == IkcFopStatus.Ok,
              "W15 I4 Gemma4: restored SWA ring matches bit-for-bit");
        ks[0] += 1.0;
        Check(I4I5I6IkcOraclesService.Gemma4CkptRestore(swaP, ckpt, cache2) == IkcFopStatus.ErrCrcMismatch,
              "W15 I4 Gemma4: checkpoint restore rejects tampered CRC");

        // PLE gating invariance with is_ple_host_mapped
        var pleP = new IkcFopGemma4PleParams { HiddenDim = 4u, PleDim = 4u, RmsEps = 1e-6, IncludeHiddenResidual = 1, IsPleHostMapped = 0 };
        double[] hIn = W15SeqDoubles(4, 1.0, 0.5), pleE = W15SeqDoubles(4, 2.0, 0.5), pleW = W15SeqDoubles(16, 3.0, 0.3), rmsW = { 1, 1, 1, 1 };
        var p0 = new double[4]; var p1 = new double[4];
        I4I5I6IkcOraclesService.Gemma4PleF64(pleP, hIn, pleE, pleW, rmsW, p0, new double[4]);
        pleP.IsPleHostMapped = 1;
        I4I5I6IkcOraclesService.Gemma4PleF64(pleP, hIn, pleE, pleW, rmsW, p1, new double[4]);
        Check(p0.SequenceEqual(p1), "W15 I4 Gemma4 PLE: is_ple_host_mapped flag does not alter math");

        // LoRA-GGUF: preserve_flash_attn == 1 + shared merge vs separate parity (FP64 & Q4_K)
        var lp = new IkcFopLoraParams { BatchM = 3u, InK = 256u, Rank = 2u, Alpha = 4.0, NumAdapters = 2u, NumSlices = 2u, BaseIsQ4k = 1, PreserveFlashAttn = 0 };
        lp.SliceN[0] = 2u; lp.SliceN[1] = 3u;
        Check(I4I5I6IkcOraclesService.LoraValidate(lp) == IkcFopStatus.ErrContractViolation,
              "W15 I4 LoRA: preserve_flash_attn != 1 fails closed");
        lp.PreserveFlashAttn = 1;
        var wS0 = new byte[2 * 144]; var wS1 = new byte[3 * 144]; var wMerged = new byte[5 * 144];
        byte[] sc = { 1, 2, 3, 4, 5, 6, 7, 8 }, mn = { 0, 1, 0, 1, 0, 1, 0, 1 };
        ushort h1 = I4I5I6IkcOraclesService.F32ToFp16Rne(0.25f), h2 = I4I5I6IkcOraclesService.F32ToFp16Rne(0.125f);
        for (int r = 0; r < 2; r++) W15MakeQ4kBlock(wS0, r * 144, h1, h2, sc, mn, (byte)(r + 1));
        for (int r = 0; r < 3; r++) W15MakeQ4kBlock(wS1, r * 144, h1, h2, sc, mn, (byte)(r + 10));
        Buffer.BlockCopy(wS0, 0, wMerged, 0, wS0.Length);
        Buffer.BlockCopy(wS1, 0, wMerged, wS0.Length, wS1.Length);
        double[] xL = W15SeqDoubles(3 * 256, 7.0, 0.2);
        double[] aShared = W15SeqDoubles(2 * 2 * 256, 8.0, 0.1);
        double[] bS0 = W15SeqDoubles(2 * 2 * 2, 9.0, 0.2), bS1 = W15SeqDoubles(2 * 3 * 2, 10.0, 0.2);
        var bMerged = new double[2 * 5 * 2];
        for (int ad = 0; ad < 2; ad++) {
            Array.Copy(bS0, ad * 4, bMerged, ad * 10, 4);
            Array.Copy(bS1, ad * 6, bMerged, ad * 10 + 4, 6);
        }
        uint[] reqAd = { 0u, I4I5I6IkcOraclesService.FopLoraNoAdapter, 1u };
        var oSep = new double[3 * 5]; var oMrg = new double[3 * 5];
        IkcFopCmpMetrics lMet;
        Check(I4I5I6IkcOraclesService.LoraSeparateF64(lp, xL, new object[] { wS0, wS1 }, new[] { aShared, aShared }, new[] { bS0, bS1 }, reqAd, oSep, new double[2]) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.LoraSharedMergeF64(lp, xL, wMerged, aShared, bMerged, reqAd, oMrg, new double[2]) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareExactBitF64(oSep, oMrg, 15, out lMet) == IkcFopStatus.Ok,
              "W15 I4 LoRA: shared-input Q4_K merge with heterogeneous NO_ADAPTER batch matches bit-for-bit");

        // Looped-CDB bit-exact equivalence + replay deltas
        var loopP = new IkcFopLoopParams { NumTokens = 4u, HiddenDim = 3u, FfnDim = 5u, NumLoops = 3u };
        loopP.ReuseKvFromLoop[2] = 0u;
        uint[] stL = { 0u, 1u, 0u, 2u }, enL = { 3u, 3u, 1u, 2u };
        double[] hInit = W15SeqDoubles(12, 1.0, 0.3), wIn = W15SeqDoubles(15, 2.0, 0.2), bIn = W15SeqDoubles(5, 3.0, 0.1);
        double[] wOut = W15SeqDoubles(15, 4.0, 0.2), wGate = W15SeqDoubles(9, 5.0, 0.2), bGate = { -0.1, 0.2, 0.0 };
        var hSeq = new double[12]; var hCdb = new double[12]; var hRep = new double[12]; var deltas = new double[4 * 3 * 3];
        ulong lScr; I4I5I6IkcOraclesService.LoopScratchBytes(loopP, out lScr);
        var lBuf = new double[(lScr + 7UL) / 8UL];
        IkcFopCmpMetrics cdbM;
        Check(I4I5I6IkcOraclesService.LoopSequentialF64(loopP, stL, enL, hInit, wIn, bIn, wOut, wGate, bGate, hSeq, lBuf) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.LoopCdbF64(loopP, stL, enL, hInit, wIn, bIn, wOut, wGate, bGate, hCdb, deltas, lBuf) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareExactBitF64(hSeq, hCdb, 12, out cdbM) == IkcFopStatus.Ok && cdbM.MaxAbs == 0.0 &&
              I4I5I6IkcOraclesService.LoopReplayDeltasF64(loopP, stL, enL, hInit, deltas, hRep) == IkcFopStatus.Ok &&
              I4I5I6IkcOraclesService.FopCompareExactBitF64(hSeq, hRep, 12, out cdbM) == IkcFopStatus.Ok,
              "W15 I4 LOOPED-CDB: CDB and checkpoint delta replay match sequential bit-for-bit (max_abs == 0.0)");
        loopP.ReuseKvFromLoop[1] = 1u;
        Check(I4I5I6IkcOraclesService.LoopValidate(loopP, stL, enL) == IkcFopStatus.ErrContractViolation,
              "W15 I4 LOOPED-CDB: rejects self/forward KV reuse");
    }

    // =========================================================================
    // I5 Tests (ikc_exl3_verify)
    // =========================================================================

    static void CheckW15I5Wht128Exl3AndFusedSlices()
    {
        Check(I4I5I6IkcOraclesService.Ikc5StatusStr(Ikc5Status.Ok) == "OK" &&
              I4I5I6IkcOraclesService.Ikc5StatusStr(Ikc5Status.ErrUnsupportedCodebook) == "ERR_UNSUPPORTED_CODEBOOK" &&
              I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.QuantCollapse) == "QUANT_COLLAPSE",
              "W15 I5: status and flip class strings match C99");

        byte gt32k;
        ushort bf = I4I5I6IkcOraclesService.F32ToBf16RneBits(40000.0f, out gt32k);
        Check(gt32k == 1 && I4I5I6IkcOraclesService.Bf16BitsToF64(bf) > 32768.0 &&
              I4I5I6IkcOraclesService.Ikc5LocalUlpF64(1.0, I4I5I6IkcOraclesService.Ikc5DtypeFp16) == (1.0 / 1024.0),
              "W15 I5: BF16 gt_32768 guard and FP16 local ULP exact");

        // WHT128 butterfly vs naive + involution + signed
        double[] xW = W15SeqDoubles(128, 2.5, 1.0);
        var bOut = new double[128]; var nOut = new double[128];
        double invErr;
        Check(I4I5I6IkcOraclesService.Wht128ButterflyF64(xW, bOut, true) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.Wht128NaiveRefF64(xW, nOut, true) == Ikc5Status.Ok &&
              bOut.Zip(nOut, (u, v) => Math.Abs(u - v)).Max() < 1e-12 &&
              I4I5I6IkcOraclesService.Wht128CheckInvolutionF64(xW, out invErr) == Ikc5Status.Ok && invErr < 1e-12,
              "W15 I5 WHT128: butterfly matches O(N^2) ref and satisfies involution");

        var signs = new sbyte[128];
        uint[] packed = { 0xAAAAAAAAu, 0x55555555u, 0x0F0F0F0Fu, 0xF0F0F0F0u };
        Check(I4I5I6IkcOraclesService.Wht128UnpackSignBits(packed, signs) == Ikc5Status.Ok &&
              signs[0] == 1 && signs[1] == -1 &&
              I4I5I6IkcOraclesService.Wht128ApplySignedF64(xW, signs, true, bOut, true) == Ikc5Status.Ok,
              "W15 I5 WHT128: sign bit unpack and pre-signed suh transform pass");

        // EXL3 mul1 cfg & unsupported codebooks
        Ikc5Exl3Mul1Cfg cfg = I4I5I6IkcOraclesService.Exl3InitSynthMul1Cfg();
        Check(I4I5I6IkcOraclesService.Exl3ValidateCfg(cfg) == Ikc5Status.Ok && cfg.IsSyntheticDemo == 1u,
              "W15 I5 EXL3: synth mul1 config valid and tagged synthetic");
        cfg.CodebookId = (uint)Ikc5Exl3Codebook.Mcg;
        Check(I4I5I6IkcOraclesService.Exl3ValidateCfg(cfg) == Ikc5Status.ErrUnsupportedCodebook,
              "W15 I5 EXL3: mcg codebook rejected fail-closed");
        cfg.CodebookId = (uint)Ikc5Exl3Codebook.ThreeInst;
        Check(I4I5I6IkcOraclesService.Exl3ValidateCfg(cfg) == Ikc5Status.ErrUnsupportedCodebook,
              "W15 I5 EXL3: 3inst codebook rejected fail-closed");
        cfg = I4I5I6IkcOraclesService.Exl3InitSynthMul1Cfg();

        // Integer 4 bpw & fractional 2.50 bpw pack/unpack round-trips
        var symsU8 = Enumerable.Range(0, 256).Select(i => (byte)(i & 15)).ToArray();
        var tile4 = new byte[128];
        var back4 = new byte[256];
        Check(I4I5I6IkcOraclesService.Exl3PackTile16x16U8(4u, symsU8, tile4) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.Exl3UnpackTile16x16U8(4u, tile4, back4) == Ikc5Status.Ok && back4.SequenceEqual(symsU8),
              "W15 I5 EXL3: 4 bpw integer tile round-trip exact");

        uint tb; int tbytes;
        I4I5I6IkcOraclesService.Exl3TileBitsAndBytes(250u, out tb, out tbytes);
        var symsF = Enumerable.Range(0, 256).Select(i => (ushort)(i & 3)).ToArray();
        var tileF = new byte[tbytes];
        var backF = new ushort[256];
        Check(tb == 640u && tbytes == 80 &&
              I4I5I6IkcOraclesService.Exl3PackTile16x16Frac(250u, symsF, tileF) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.Exl3UnpackTile16x16Frac(250u, tileF, backF) == Ikc5Status.Ok && backF.SequenceEqual(symsF),
              "W15 I5 EXL3: fractional 2.50 bpw tile round-trip exact");

        var wDec = new double[256];
        var aG = W15SeqDoubles(32, 4.0, 0.5);
        var cG = new double[32];
        Check(I4I5I6IkcOraclesService.Exl3Mul1DecodeTile16x16F64(cfg, 400u, tile4, 0x1234u, wDec) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.Exl3Tile16x16GemmF64(2u, aG, wDec, cG) == Ikc5Status.Ok &&
              cG.All(I4I5I6IkcOraclesService.IsFiniteF64),
              "W15 I5 EXL3: tile decode and 16x16 GEMM produce finite outputs");

        // Fused QKV slice validator
        var fd = new Ikc5Exl3FusedDesc { NumSlices = 3u, TotalN = 384u, AlignN = 128u };
        fd.SliceN[0] = 128u; fd.SliceN[1] = 128u; fd.SliceN[2] = 128u;
        Ikc5Exl3FusedLayout fl;
        Check(I4I5I6IkcOraclesService.Exl3ValidateFusedSlices(fd, out fl) == Ikc5Status.Ok &&
              fl.SvhOffset[0] == 0u && fl.SvhOffset[1] == 128u && fl.SvhOffset[2] == 256u &&
              fl.TileColOffset[2] == 16u,
              "W15 I5 EXL3: fused QKV slice offsets align cleanly");
        fd.SliceN[2] = 64u;
        Check(I4I5I6IkcOraclesService.Exl3ValidateFusedSlices(fd, out fl) == Ikc5Status.ErrBadAlign,
              "W15 I5 EXL3: rejects unaligned fused slice");
    }

    static void CheckW15I5MulMatIdKvDraftAndVerifyParity()
    {
        var md = new Ikc5MulMatIdDesc {
            NumTokens = 2u, TopK = 3u, NumExperts = 8u, HiddenK = 64u, OutN = 32u,
            AlignK = 16u, AlignN = 16u, Src2ElemStride = 1UL, Src2RowStrideBytes = 12UL,
            WeightRowStrideBytes = 64UL, WeightExpertStrideBytes = 2048UL, WeightAlignBytes = 64u,
            MinRowBytes = 64UL, MinExpertBytes = 2048UL, Src2TotalBytes = 24UL, WeightsTotalBytes = 8UL * 2048UL,
            RejectDuplicates = 1, AllowNeg1Sentinel = 1
        };
        var src2 = new byte[24];
        int[] ids = { 0, 3, -1, 1, 2, 7 };
        for (int i = 0; i < 6; i++) K4K5MoeAndPrefillGuardService.K5WrI32Le(src2, i * 4, ids[i]);
        Ikc5MulMatIdReport mr;
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdSrc2(md, src2, new byte[2], out mr) == Ikc5Status.Ok &&
              mr.ActivePairs == 5u && mr.MaskedCount == 1u && mr.UniqueExpertsUsed == 5u,
              "W15 I5 MUL_MAT_ID: accepts valid src[2] with -1 sentinel and counts unique experts");
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2, 8, 0);
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdSrc2(md, src2, new byte[2], out mr) == Ikc5Status.ErrDupTokenExpert && mr.BadSlot == 2u,
              "W15 I5 MUL_MAT_ID: rejects duplicate (token, expert)");
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2, 8, 99);
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdSrc2(md, src2, new byte[2], out mr) == Ikc5Status.ErrOobExpert,
              "W15 I5 MUL_MAT_ID: rejects OOB expert");
        uint badPair;
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdDstMap(2u, 2u, 4u, new[] { 0, 1, 2, 3 }, 1, new byte[1], out badPair) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.ValidateMulMatIdDstMap(2u, 2u, 4u, new[] { 0, 1, 1, 3 }, 1, new byte[1], out badPair) == Ikc5Status.ErrDstCollision && badPair == 2u,
              "W15 I5 MUL_MAT_ID: dst_row_map catches overwrite collision");

        // KV page descriptor K8V4 serialize/deserialize + metrics
        var kv = new Ikc5KvPageDesc {
            Version = 1u, Format = (uint)Ikc5KvFormat.K8v4,
            Flags = I4I5I6IkcOraclesService.Ikc5KvFlagKScales | I4I5I6IkcOraclesService.Ikc5KvFlagVScales,
            NumKvHeads = 2u, HeadDim = 64u, PageTokens = 16u, GroupSize = 32u, ValidTokens = 10u,
            KBits = 8u, VBits = 4u, ScaleElemBytes = 2u,
            KDataOffset = 0u, VDataOffset = 2048u, KScaleOffset = 3072u, VScaleOffset = 3200u, PageTotalBytes = 3328u
        };
        var kvWire = new byte[I4I5I6IkcOraclesService.Ikc5KvPageWireBytes];
        uint kvCrc; Ikc5KvPageDesc kvBack;
        ulong actB; double bpt, ratio;
        Check(I4I5I6IkcOraclesService.KvPageSerializeLe(kv, kvWire, out kvCrc) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.KvPageDeserializeLe(kvWire, out kvBack) == Ikc5Status.Ok && kvBack.Crc32c == kvCrc &&
              I4I5I6IkcOraclesService.KvPageMetrics(kv, out actB, out bpt, out ratio) == Ikc5Status.Ok &&
              actB == 3328UL && ratio < 0.45,
              "W15 I5 KV Page: K8V4 LE wire round-trip and compression ratio exact");
        kvWire[20] ^= 1;
        Check(I4I5I6IkcOraclesService.KvPageDeserializeLe(kvWire, out kvBack) == Ikc5Status.ErrCrcMismatch,
              "W15 I5 KV Page: detects CRC32C tamper");

        // DFlash-2 4-tap draft ABI + warnings
        var dr = new Ikc5Draft4TapDesc {
            Version = 1u, DrafterKind = (uint)Ikc5DrafterKind.DFlash2,
            Flags = I4I5I6IkcOraclesService.Ikc5DraftFlagMoeTarget,
            TargetNumLayers = 32u, HiddenDim = 256u, DraftBlockSize = 4u, MaxBatchGate = 8u,
            TapDtype = I4I5I6IkcOraclesService.Ikc5DtypeBf16, TapStrideBytes = 512u,
            Lm4PleActive = 1u, ConfGateX1000 = 850u
        };
        dr.TapLayers[0] = 0u; dr.TapLayers[1] = 8u; dr.TapLayers[2] = 16u; dr.TapLayers[3] = 24u;
        var drWire = new byte[I4I5I6IkcOraclesService.Ikc5Draft4TapWireBytes];
        uint drCrc, drWarns; Ikc5Draft4TapDesc drBack;
        Check(I4I5I6IkcOraclesService.Draft4TapSerializeLe(dr, drWire, out drCrc) == Ikc5Status.Ok &&
              I4I5I6IkcOraclesService.Draft4TapDeserializeLe(drWire, out drBack, out drWarns) == Ikc5Status.Ok &&
              (drWarns & I4I5I6IkcOraclesService.Ikc5DraftWarnLm4PleDflash2) != 0u &&
              (drWarns & I4I5I6IkcOraclesService.Ikc5DraftWarnMoeTreeFanout) != 0u &&
              (drWarns & I4I5I6IkcOraclesService.Ikc5DraftWarnHighBatchGate) != 0u,
              "W15 I5 Draft4Tap: LE round-trip emits all 3 advisory warning bits");

        // Verify parity checker (stable, quant collapse, near-tie flip, hard divergence, non-finite, batch)
        var vpCfg = new Ikc5VerifyParityCfg { AbsMarginTol = 1e-3, RelUlpMult = 2.0, VerifyDtype = I4I5I6IkcOraclesService.Ikc5DtypeFp16 };
        Ikc5VerifyParityReport vp;
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpCfg, 3u, new[] { 1.0f, 5.0f, 2.0f }, 0, new[] { 1.0f, 4.9f, 2.0f }, 0, out vp) == Ikc5Status.Ok &&
              vp.FlipClass == Ikc5FlipClass.NoneStable && vp.Passed == 1,
              "W15 I5 Parity: classifies stable argmax match");
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpCfg, 3u, new[] { 10.0f, 10.002f, 0.0f }, 0, new[] { 10.0f, 10.002f, 0.0f }, 0, out vp) == Ikc5Status.Ok &&
              vp.FlipClass == Ikc5FlipClass.QuantCollapse && vp.Fp16CastWouldFlipOrTie == 1,
              "W15 I5 Parity: catches FP16 quant collapse");
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpCfg, 3u, new[] { 1.0f, 5.0f, 2.0f }, 0, new[] { 1.0f, 2.0f, 5.0f }, 0, out vp) == Ikc5Status.Ok &&
              vp.FlipClass == Ikc5FlipClass.HardDivergence && vp.Passed == 0,
              "W15 I5 Parity: catches hard divergence");
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpCfg, 2u, new[] { float.NaN, 1.0f }, 0, new[] { 0.0f, 1.0f }, 0, out vp) == Ikc5Status.ErrNonFinite &&
              vp.FlipClass == Ikc5FlipClass.NonFinite,
              "W15 I5 Parity: catches NaN logits fail-closed");

        Ikc5VerifyBatchSummary bsum;
        float[] r1Batch = { 1.0f, 5.0f, 1.0f, 5.0f };
        float[] rmBatch = { 1.0f, 5.0f, 5.0f, 1.0f };
        Check(I4I5I6IkcOraclesService.CheckVerifyParityBatchF32(vpCfg, 2u, 2u, 2, r1Batch, 2, rmBatch, out bsum) == Ikc5Status.Ok &&
              bsum.FlipCount == 1u && bsum.FirstFlipRow == 1u && bsum.WorstClass == Ikc5FlipClass.HardDivergence && bsum.Passed == 0,
              "W15 I5 Parity: batch summary reports first flip row and worst class");
    }

    // =========================================================================
    // I6 Tests (ikc_legacy_ocpmx)
    // =========================================================================

    static void CheckW15I6CodecsLegacyAndSoaTile16()
    {
        uint xeId, ggId;
        Check(I4I5I6IkcOraclesService.LoDtypeToXeTile16Type(IkcLoDtype.OcpMxfp8, out xeId) == IkcLoStatus.Ok && xeId == 44u &&
              I4I5I6IkcOraclesService.LoDtypeToGgmlType(IkcLoDtype.OcpMxfp8, out ggId) == IkcLoStatus.Ok && ggId == 43u,
              "W15 I6: preserves distinct MXFP8 namespace IDs (xetile16=44 vs GGML=43)");

        IkcLoTolEnvelope env;
        Check(I4I5I6IkcOraclesService.GetTolEnvelope(IkcLoTolProfile.OcpMxCpuRef, out env) == IkcLoStatus.Ok && env.IsModelAssumption == 1,
              "W15 I6: tolerance envelope tagged MODEL_ASSUMPTION");

        // Explicit FP8 dialects
        double dv;
        Check(I4I5I6IkcOraclesService.Fp8DecodeF64(0x7E, IkcLoDtype.Fp8E4m3fn, false, out dv) == IkcLoStatus.Ok && dv == 448.0 &&
              I4I5I6IkcOraclesService.Fp8DecodeF64(0x7F, IkcLoDtype.Fp8E4m3fn, false, out dv) == IkcLoStatus.ErrNanPoison &&
              I4I5I6IkcOraclesService.Fp8DecodeF64(0x7F, IkcLoDtype.Fp8E4m3fnuz, false, out dv) == IkcLoStatus.Ok && dv == 240.0 &&
              I4I5I6IkcOraclesService.Fp8DecodeF64(0x80, IkcLoDtype.Fp8E4m3fnuz, false, out dv) == IkcLoStatus.ErrNanPoison &&
              I4I5I6IkcOraclesService.Fp8DecodeF64(0x7B, IkcLoDtype.Fp8E5m2, false, out dv) == IkcLoStatus.Ok && dv == 57344.0 &&
              I4I5I6IkcOraclesService.Fp8DecodeF64(0x7C, IkcLoDtype.Fp8E5m2, false, out dv) == IkcLoStatus.ErrNanPoison,
              "W15 I6: explicit E4M3FN(448), E4M3FNUZ(240/0x80 NaN), and E5M2(57344) dialects exact");

        Check(I4I5I6IkcOraclesService.E2m1ToF64(7) == 6.0 && I4I5I6IkcOraclesService.E2m1ToF64(15) == -6.0 &&
              I4I5I6IkcOraclesService.Ue8m0ToF64(127) == 1.0 && I4I5I6IkcOraclesService.Ue8m0ToF64(128) == 2.0 &&
              I4I5I6IkcOraclesService.Ue8m0IsNan(0xFF),
              "W15 I6: E2M1 and UE8M0 codecs exact");

        // Q4_K scale_min_k4 round-trip & MLX affine match
        byte[] sc = { 1, 15, 31, 63, 17, 35, 49, 62 };
        byte[] mn = { 2, 14, 30, 61, 19, 33, 51, 60 };
        var s12 = new byte[12]; var scB = new byte[8]; var mnB = new byte[8];
        Check(I4I5I6IkcOraclesService.PackScaleMinK4(sc, mn, s12) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.UnpackScaleMinK4(s12, 0, scB, mnB) == IkcLoStatus.Ok &&
              scB.SequenceEqual(sc) && mnB.SequenceEqual(mn) &&
              I4I5I6IkcOraclesService.UnpackScaleMinK4(s12, 0, s12, mnB) == IkcLoStatus.ErrAliasing,
              "W15 I6: scale_min_k4 pack/unpack round-trips and rejects aliasing");

        var q4k = new byte[144];
        W15MakeQ4kBlock(q4k, 0, I4I5I6IkcOraclesService.F32ToFp16Rne(0.5f), I4I5I6IkcOraclesService.F32ToFp16Rne(0.25f), sc, mn, 5);
        IkcQ4kMlxAffine aff;
        var dqG = new double[256]; var dqM = new double[256];
        Check(I4I5I6IkcOraclesService.DequantQ4kBlockF64(q4k, 0, dqG, 0) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.Q4kToMlxAffine(q4k, 0, out aff) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.MlxAffineDequantF64(aff, dqM) == IkcLoStatus.Ok &&
              dqG.SequenceEqual(dqM),
              "W15 I6: Q4_K -> MLX affine transform matches GGML decode exactly");

        // All legacy decoders + Q8_1 sum check + IQ4_NL
        ushort oneH = I4I5I6IkcOraclesService.F32ToFp16Rne(1.0f);
        var q50 = new byte[22]; q50[0] = (byte)(oneH & 0xFF); q50[1] = (byte)(oneH >> 8);
        var q51 = new byte[24]; q51[0] = (byte)(oneH & 0xFF); q51[1] = (byte)(oneH >> 8);
        var q6k = new byte[210]; q6k[208] = (byte)(oneH & 0xFF); q6k[209] = (byte)(oneH >> 8); q6k[192] = 1;
        var q80 = new byte[34]; q80[0] = (byte)(oneH & 0xFF); q80[1] = (byte)(oneH >> 8); q80[2] = 7;
        var q81 = new byte[36]; q81[0] = (byte)(oneH & 0xFF); q81[1] = (byte)(oneH >> 8);
        ushort s7 = I4I5I6IkcOraclesService.F32ToFp16Rne(7.0f); q81[2] = (byte)(s7 & 0xFF); q81[3] = (byte)(s7 >> 8); q81[4] = 7;
        var iq4 = new byte[18]; iq4[0] = (byte)(oneH & 0xFF); iq4[1] = (byte)(oneH >> 8); iq4[2] = 0xF0;
        var d32 = new double[32]; var d256 = new double[256];
        double expS, stoS, absE;
        Check(I4I5I6IkcOraclesService.DequantQ50BlockF64(q50, 0, d32, 0) == IkcLoStatus.Ok && d32[0] == -16.0 &&
              I4I5I6IkcOraclesService.DequantQ51BlockF64(q51, 0, d32, 0) == IkcLoStatus.Ok && d32[0] == 0.0 &&
              I4I5I6IkcOraclesService.DequantQ6kBlockF64(q6k, 0, d256, 0) == IkcLoStatus.Ok && d256[0] == -32.0 &&
              I4I5I6IkcOraclesService.DequantQ80BlockF64(q80, 0, d32, 0) == IkcLoStatus.Ok && d32[0] == 7.0 &&
              I4I5I6IkcOraclesService.Q81CheckSumF64(q81, 0, out expS, out stoS, out absE) == IkcLoStatus.Ok && expS == 7.0 && absE == 0.0 &&
              I4I5I6IkcOraclesService.DequantIq4nlBlockF64(iq4, 0, d32, 0) == IkcLoStatus.Ok && d32[0] == -127.0 && d32[16] == 113.0,
              "W15 I6: Q5_0, Q5_1, Q6_K, Q8_0, Q8_1, and IQ4_NL single-block decoders exact");

        // Planar soatile16 pack/unpack/dequant + strict zero-pad tamper check on odd 17 rows
        ulong rawBytes, tileBytes;
        I4I5I6IkcOraclesService.GgmlRawBytes(IkcLoDtype.Q80, 17u, 32u, out rawBytes);
        I4I5I6IkcOraclesService.SoaTile16Bytes(IkcLoDtype.Q80, 17u, 32u, out tileBytes);
        var rawMat = new byte[rawBytes];
        for (int r = 0; r < 17; r++) {
            rawMat[r * 34] = (byte)(oneH & 0xFF);
            rawMat[r * 34 + 1] = (byte)(oneH >> 8);
            rawMat[r * 34 + 2] = (byte)(r + 1);
        }
        var planar = new byte[tileBytes];
        var unpacked = new byte[rawBytes];
        var dqRaw = new double[17 * 32];
        var dqPlanar = new double[17 * 32];
        Check(I4I5I6IkcOraclesService.SoaTile16Pack(IkcLoDtype.Q80, 17u, 32u, rawMat, planar) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.SoaTile16Unpack(IkcLoDtype.Q80, 17u, 32u, planar, unpacked, I4I5I6IkcOraclesService.LoSoaTileFlagStrictZeroPad) == IkcLoStatus.Ok &&
              unpacked.SequenceEqual(rawMat) &&
              I4I5I6IkcOraclesService.DequantGgmlMatrixF64(IkcLoDtype.Q80, 17u, 32u, rawMat, dqRaw) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.SoaTile16DequantF64(IkcLoDtype.Q80, 17u, 32u, planar, dqPlanar, I4I5I6IkcOraclesService.LoSoaTileFlagStrictZeroPad) == IkcLoStatus.Ok &&
              dqPlanar.SequenceEqual(dqRaw),
              "W15 I6 soatile16: odd-row pack/unpack/dequant matches GGML raw exactly");
        planar[planar.Length - 1] = 0xAA;
        Check(I4I5I6IkcOraclesService.SoaTile16Unpack(IkcLoDtype.Q80, 17u, 32u, planar, unpacked, I4I5I6IkcOraclesService.LoSoaTileFlagStrictZeroPad) == IkcLoStatus.ErrBadPad,
              "W15 I6 soatile16: strict zero-pad catches dirty tail byte");
    }

    static void CheckW15I6OcpMxNvfp4SwizzleAndVec2()
    {
        // 128x4 swizzle interleave / deinterleave / verify / shuffle / batched
        const uint rows = 5u, kb = 6u;
        ulong swizBytes;
        I4I5I6IkcOraclesService.MxSwizzledScaleBytes2D(rows, kb, out swizBytes);
        var rm = Enumerable.Range(0, (int)(rows * kb)).Select(i => (byte)(120 + (i % 16))).ToArray();
        var swiz = new byte[swizBytes];
        var back = new byte[rows * kb];
        int badOff;
        Check(swizBytes == 1024UL &&
              I4I5I6IkcOraclesService.OcpMxInterleaveScales128x4(rows, kb, rm, 0, swiz, 0, 0, 0u) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.OcpMxVerifyInterleave128x4(rows, kb, rm, swiz, 0, I4I5I6IkcOraclesService.LoMxFlagStrictZeroPad, out badOff) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.OcpMxDeinterleaveScales128x4(rows, kb, swiz, 0, back, 0, 0, I4I5I6IkcOraclesService.LoMxFlagStrictZeroPad) == IkcLoStatus.Ok &&
              back.SequenceEqual(rm),
              "W15 I6 OCP-MX: 128x4 swizzle interleave/verify/deinterleave round-trips");

        swiz[0] ^= 1;
        Check(I4I5I6IkcOraclesService.OcpMxVerifyInterleave128x4(rows, kb, rm, swiz, 0, I4I5I6IkcOraclesService.LoMxFlagStrictZeroPad, out badOff) == IkcLoStatus.ErrLayoutMismatch && badOff == 0,
              "W15 I6 OCP-MX: verify detects layout mismatch");

        // Row shuffle bijection (FlashInfer#4087)
        var shuf = new byte[swizBytes];
        Check(I4I5I6IkcOraclesService.OcpMxShuffleRowsScales128x4(rows, kb, rm, new uint[] { 4, 3, 2, 1, 0 }, shuf, 0, 0u) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.OcpMxShuffleRowsScales128x4(rows, kb, rm, new uint[] { 0, 0, 2, 3, 4 }, shuf, 0, 0u) == IkcLoStatus.ErrInvalidArg,
              "W15 I6 OCP-MX: row shuffle enforces bijection permutation");

        // Batched 3D (FlashInfer#3604)
        ulong swiz3d;
        I4I5I6IkcOraclesService.MxSwizzledScaleBytes3D(2u, rows, kb, out swiz3d);
        var rm3 = new byte[2 * rows * kb]; rm3.SetValue((byte)127, 0);
        for (int i = 0; i < rm3.Length; i++) rm3[i] = (byte)(120 + (i % 10));
        var sw3 = new byte[swiz3d]; var back3 = new byte[rm3.Length];
        Check(I4I5I6IkcOraclesService.OcpMxInterleaveScalesBatched128x4(2u, rows, kb, rm3, sw3, 0, 0u) == IkcLoStatus.Ok &&
              I4I5I6IkcOraclesService.OcpMxDeinterleaveScalesBatched128x4(2u, rows, kb, sw3, back3, 0, I4I5I6IkcOraclesService.LoMxFlagStrictZeroPad) == IkcLoStatus.Ok &&
              back3.SequenceEqual(rm3),
              "W15 I6 OCP-MX: batched 3D 128x4 round-trip exact on odd M%128!=0");

        // MoE K=2880 -> 2944 padding (vllm-torchtpu#3895)
        var swW = new byte[2 * 1440]; var swS = new byte[2 * 90];
        var dwW = new byte[2 * 1472]; var dwS = new byte[2 * 92];
        for (int i = 0; i < swW.Length; i++) swW[i] = 0x22;
        for (int i = 0; i < swS.Length; i++) swS[i] = 127;
        Check(I4I5I6IkcOraclesService.OcpMxPadMoeK(IkcLoDtype.OcpMxfp4, 2u, 2880u, 2944u, swW, swS, dwW, dwS, 0, 0u) == IkcLoStatus.Ok &&
              dwW[1439] == 0x22 && dwW[1440] == 0 && dwS[89] == 127 && dwS[90] == 0 && dwS[91] == 0,
              "W15 I6 OCP-MX: MoE K=2880->2944 zero-pads weights and writes pad byte to new scale cols");

        // MXFP4, MXFP8 (rejects FNUZ!), NVFP4 (rejects UE8M0!) decoders
        var mx4W = new byte[16]; mx4W[0] = 0x72; // lo=1.0, hi=6.0
        var mx4S = new byte[] { 128 }; // 2.0
        var out32 = new double[32];
        Check(I4I5I6IkcOraclesService.Mxfp4DequantF64(1u, 32u, mx4W, mx4S, IkcLoLayout.RowMajor, IkcLoDtype.Ue8m0, 0u, out32) == IkcLoStatus.Ok &&
              out32[0] == 2.0 && out32[1] == 12.0,
              "W15 I6: MXFP4 E2M1 + UE8M0 decode exact");
        mx4S[0] = 0xFF;
        Check(I4I5I6IkcOraclesService.Mxfp4DequantF64(1u, 32u, mx4W, mx4S, IkcLoLayout.RowMajor, IkcLoDtype.Ue8m0, 0u, out32) == IkcLoStatus.ErrNanPoison,
              "W15 I6: MXFP4 fails closed on UE8M0 NaN (0xFF)");

        var fp8 = new byte[32]; fp8[0] = 0x38; // 1.0 in E4M3FN
        var sc8 = new byte[] { 127 };
        Check(I4I5I6IkcOraclesService.Mxfp8DequantF64(1u, 32u, IkcLoDtype.Fp8E4m3fn, fp8, sc8, IkcLoLayout.RowMajor, IkcLoDtype.Ue8m0, 0u, out32) == IkcLoStatus.Ok && out32[0] == 1.0 &&
              I4I5I6IkcOraclesService.Mxfp8DequantF64(1u, 32u, IkcLoDtype.Fp8E4m3fnuz, fp8, sc8, IkcLoLayout.RowMajor, IkcLoDtype.Ue8m0, 0u, out32) == IkcLoStatus.ErrBadDtype,
              "W15 I6: MXFP8 accepts E4M3FN and rejects CDNA3 E4M3FNUZ");

        var nv4W = new byte[8]; nv4W[0] = 0x42; // lo=1.0, hi=2.0
        var nv4S = new byte[] { 0x40 }; // 2.0 in E4M3FN
        var out16 = new double[16];
        Check(I4I5I6IkcOraclesService.Nvfp4DequantF64(1u, 16u, nv4W, nv4S, IkcLoLayout.RowMajor, IkcLoDtype.Fp8E4m3fn, 3.0f, 0u, out16) == IkcLoStatus.Ok &&
              out16[0] == 6.0 && out16[1] == 12.0 &&
              I4I5I6IkcOraclesService.Nvfp4DequantF64(1u, 16u, nv4W, nv4S, IkcLoLayout.RowMajor, IkcLoDtype.Ue8m0, 3.0f, 0u, out16) == IkcLoStatus.ErrBadDtype,
              "W15 I6: NVFP4 applies E4M3FN block * FP32 global scale and rejects UE8M0");

        // IKCVEC2 validator
        var vBlob = new byte[64 + 64 + 64]; // hdr + 64B payload + 1 TOC entry
        byte[] magic = { (byte)'I', (byte)'K', (byte)'C', (byte)'V', (byte)'E', (byte)'C', (byte)'2', 0 };
        Buffer.BlockCopy(magic, 0, vBlob, 0, 8);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBlob, 8, 2u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBlob, 12, 0x01020304u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBlob, 16, I4I5I6IkcOraclesService.LoPackIdOcpMx);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBlob, 20, 1u);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 32, 64UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 40, 128UL);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBlob, 28, I4I5I6IkcOraclesService.Crc32c(0u, vBlob, 0, 64));
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 128 + 16, 64UL); // desc_offset
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 128 + 24, 64UL); // input_offset
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 128 + 32, 8UL);  // input_bytes
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 128 + 40, 0UL);  // golden_offset
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBlob, 128 + 48, 0UL);  // golden_bytes
        IkcLoVecPackHdr lh;
        Check(I4I5I6IkcOraclesService.LoVecValidatePack(vBlob, I4I5I6IkcOraclesService.LoPackIdOcpMx, out lh) == IkcLoStatus.Ok &&
              lh.NumCases == 1u &&
              I4I5I6IkcOraclesService.LoVecValidatePack(vBlob, I4I5I6IkcOraclesService.LoPackIdQGgufLegacy, out lh) == IkcLoStatus.ErrBadHeader,
              "W15 I6: IKCVEC2 validator accepts matching pack_id and rejects wrong pack_id");
    }

    // =========================================================================
    // Astra Add-ons: R14H Ajax-9B, r14b v1.1 Explicit-None Pagefile, V4 s0_fp16
    // =========================================================================

    static void CheckW15R14hAjax9bAndV4S0AndR14bPagefile()
    {
        // R14H Ajax-9B default advisory
        var opt = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("Ajax-9B-Q8_0", 1, "f16", "lossless", true);
        Check(opt.Applies && opt.IsOptimal && opt.Severity == "ok" &&
              opt.RecommendedSlots == 1 && opt.RecommendedKv == "f16" && opt.RecommendedMode == "lossless" &&
              opt.WarningCodes.Length == 0,
              "W15 R14H: Ajax-9B slots=1 --kv f16 --mode lossless is optimal default");

        var sub = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("qwen35-9b", 4, "q8_0", "balanced", true);
        Check(sub.Applies && !sub.IsOptimal && sub.Severity == "warn" &&
              sub.WarningCodes.Contains(R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bMultiSlot) &&
              sub.WarningCodes.Contains(R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bNonLosslessKv) &&
              sub.WarningCodes.Contains(R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bBalancedMode),
              "W15 R14H: warns on Ajax-9B / qwen35 multi-slot + non-lossless KV + balanced mode");

        var other = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("llama-3.1-8b", 4, "q8_0", "balanced", true);
        Check(!other.Applies && other.IsOptimal && other.WarningCodes.Length == 0,
              "W15 R14H: non-Ajax-9B model does not trigger Ajax-9B advisory");

        // r14b v1.1 explicit-None pagefile probe parity
        Check(DoctorProbeService.ClassifyPagefileProbeState(true, null, null) == "unavailable" &&
              DoctorProbeService.ClassifyPagefileProbeState(true, 0L, null) == "disabled_zero" &&
              DoctorProbeService.ClassifyPagefileProbeState(true, 16L * 1024L * 1024L * 1024L, null) == "measured" &&
              DoctorProbeService.ClassifyPagefileProbeState(true, null, true) == "system_managed" &&
              DoctorProbeService.ClassifyPagefileProbeState(false, null, null) == "not_probed",
              "W15 r14b v1.1: ClassifyPagefileProbeState cleanly separates null unavailable vs 0 disabled");

        var docSvc = new DoctorProbeService();
        var pfNoneCheck = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 12000, CommitAvailMb = 10000,
            PhysTotalMb = 16384, VramMb = 12288, HasPagefileProbe = true, PagefileBytes = null, PagefileSystemManaged = null
        }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_wddm_commit_budget"];
        Check(pfNoneCheck.Status == "skip" &&
              Equals(pfNoneCheck.Details["pagefile_probe_status"], "unavailable") &&
              Equals(pfNoneCheck.Details["pagefile_probe_unavailable"], true) &&
              Equals(pfNoneCheck.Details["pagefile_disabled"], false) &&
              Equals(pfNoneCheck.Details["severity_note"], "pagefile_probe_unavailable") &&
              !pfNoneCheck.Summary.Contains("FAIL") &&
              !pfNoneCheck.Summary.Contains("0 bytes"),
              "W15 r14b v1.1: explicit-null pagefile probe skips calmly with zero false scary alarm");

        var pfNoneFormatted = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(pfNoneCheck);
        Check(pfNoneFormatted.DisplayStatus == "Not Checked" &&
              pfNoneFormatted.PlainEnglishSummary.Contains("probe unavailable"),
              "W15 r14b v1.1: K7 formatter preserves calm Not Checked message on null pagefile probe");

        var pfZeroCheck = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 12000, CommitAvailMb = 10000,
            PhysTotalMb = 16384, VramMb = 12288, HasPagefileProbe = true, PagefileBytes = 0L, PagefileSystemManaged = null
        }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_wddm_commit_budget"];
        Check(pfZeroCheck.Status == "fail" &&
              Equals(pfZeroCheck.Details["pagefile_probe_status"], "disabled_zero") &&
              Equals(pfZeroCheck.Details["pagefile_disabled"], true) &&
              Equals(pfZeroCheck.Details["pagefile_probe_unavailable"], false) &&
              Equals(pfZeroCheck.Details["severity_note"], "fixed_or_disabled_pagefile_oom_risk"),
              "W15 r14b v1.1: explicit 0-byte pagefile is flagged as disabled OOM risk");

        var pfAutoCheck = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 12000, CommitAvailMb = 10000,
            PhysTotalMb = 16384, VramMb = 12288, HasPagefileProbe = true, PagefileBytes = 4096L * 1024L * 1024L, PagefileSystemManaged = true
        }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_wddm_commit_budget"];
        Check(pfAutoCheck.Status == "warn" &&
              Equals(pfAutoCheck.Details["severity_note"], "auto_grow_expected"),
              "W15 r14b v1.1: system-managed pagefile emits calm auto_grow_expected warn");

        // V4 hybrid adaptive s0 boundary-ring codec selector
        var below = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(2747268UL);
        Check(below.Valid && below.SelectedCodec == "s0_fp32" && !below.UsedOverride &&
              below.WireReductionFactor == 1.0 && below.Ndiff == 0 && below.EstimatedWireBytes == 2747268UL,
              "W15 V4: chunk_bytes just below 2.62 MiB (2,747,268 B) recommends s0_fp32");

        var at = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(2747269UL);
        Check(at.Valid && at.SelectedCodec == "s0_fp16" && !at.UsedOverride &&
              at.WireReductionFactor == 2.0 && at.Ndiff == 0 && at.EstimatedWireBytes == 1373635UL &&
              at.ExpectedBndDeltaRange.Contains("-10% to -24%"),
              "W15 V4: chunk_bytes at 2.62 MiB (2,747,269 B) recommends s0_fp16 (2x reduction, ndiff=0)");

        var ovFp32 = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(4UL * 1024UL * 1024UL, "fp32");
        var ovFp16 = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(1024UL * 1024UL, "fp16");
        var ovQ8 = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(4UL * 1024UL * 1024UL, "q8_0");
        Check(ovFp32.Valid && ovFp32.UsedOverride && ovFp32.SelectedCodec == "s0_fp32" && !ovFp32.MatchesAdaptiveRecommendation &&
              ovFp16.Valid && ovFp16.UsedOverride && ovFp16.SelectedCodec == "s0_fp16" && !ovFp16.MatchesAdaptiveRecommendation &&
              ovQ8.Valid && ovQ8.UsedOverride && ovQ8.SelectedCodec == "s0_q8_0" && ovQ8.Ndiff == -1,
              "W15 V4: honors explicit fp32 / fp16 / q8_0 overrides cleanly");

        var badOv = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(1024UL, "int3");
        var zeroChunk = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(0UL);
        Check(!badOv.Valid && badOv.ErrorCode == "INVALID_S0_CODEC_OVERRIDE" &&
              !zeroChunk.Valid && zeroChunk.ErrorCode == "INVALID_CHUNK_BYTES",
              "W15 V4: rejects unsupported codec override and 0-byte chunk");
    }

    // =========================================================================
    // Extra Edge-Case Coverage (Wave 13 + Wave 14 + Astra Add-Ons)
    // =========================================================================

    static void CheckW15Wave13And14ExtraEdgeCases()
    {
        // --- K4 Extra Status Strings & Combine / PCIe / CtxAuto / Mmproj ---
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrNullArg) == "K4_ERR_NULL_ARG", "W15 K4x: status string ErrNullArg");
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrInvalidArg) == "K4_ERR_INVALID_ARG", "W15 K4x: status string ErrInvalidArg");
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrOverflow) == "K4_ERR_OVERFLOW", "W15 K4x: status string ErrOverflow");
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrUnderflow) == "K4_ERR_UNDERFLOW", "W15 K4x: status string ErrUnderflow");
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrInvalidState) == "K4_ERR_INVALID_STATE", "W15 K4x: status string ErrInvalidState");
        Check(K4K5MoeAndPrefillGuardService.K4StatusStr(K4Status.ErrNotAttached) == "K4_ERR_NOT_ATTACHED", "W15 K4x: status string ErrNotAttached");

        // K4 PCIe StreamVsPr2901Permille and overflow guard
        var pcieBase = new K4PcieAccountingInput {
            TopK = 8u, NSharedCpuExperts = 1u, HiddenDim = 2048u, ActElemBytes = 2u,
            ExpertIdBytes = 4u, RouterWeightBytes = 4u, NaiveInputCopies = 1u, GpuAppliesWeights = 1,
            ExpertWeightBytes = 4UL * 1024UL * 1024UL, MissExpertsPerLayer = 2u, NTokens = 10UL, NLayers = 40UL
        };
        K4PcieAccountingResult pcieRes;
        K4Status pcieSt = K4K5MoeAndPrefillGuardService.K4PcieCalcMoeBytes(pcieBase, out pcieRes);
        Check(pcieSt == K4Status.Ok, "W15 K4x: PCIe accounting baseline succeeds");
        Check(pcieRes.StreamVsPr2901Permille > 1000000UL, "W15 K4x: streaming experts costs >1000x PR 2901 bytes");
        Check(pcieRes.TotalReductionPermille > 0UL, "W15 K4x: PCIe TotalReductionPermille populated");
        pcieBase.NTokens = ulong.MaxValue;
        pcieBase.NLayers = 2UL;
        Check(K4K5MoeAndPrefillGuardService.K4PcieCalcMoeBytes(pcieBase, out pcieRes) == K4Status.ErrOverflow, "W15 K4x: PCIe accounting catches NTokens*NLayers overflow");

        // K4 CtxAuto with lazy mmproj lifecycle integration
        K4LazyMmproj mmDet, mmAtt;
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojInit(out mmDet, 1434UL, 5UL) == K4Status.Ok, "W15 K4x: init detached mmproj");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojInit(out mmAtt, 1434UL, 5UL) == K4Status.Ok, "W15 K4x: init mmproj for attach");
        int attachedFlag;
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mmAtt, K4RequestModality.Audio, 4096UL, out attachedFlag) == K4Status.Ok, "W15 K4x: audio request attaches lazy mmproj");
        Check(attachedFlag == 1, "W15 K4x: audio attach reports attached=1");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestEnd(ref mmAtt, K4RequestModality.Audio) == K4Status.Ok, "W15 K4x: audio request end succeeds");
        Check(K4K5MoeAndPrefillGuardService.K4LazyMmprojOnRequestBegin(ref mmAtt, K4RequestModality.Omni, 4096UL, out attachedFlag) == K4Status.Ok, "W15 K4x: omni request reuses attached mmproj");
        Check(attachedFlag == 0, "W15 K4x: already-attached mmproj reports attached=0");

        var mmCfg = new K4CtxAutoConfig {
            TotalVramMib = 12288UL, FreeVramMib = 12288UL, DenseWeightsMib = 2000UL,
            ScratchMib = 512UL, LmheadMib = 300UL, KvMinMib = 512UL, AllExpertsMib = 16384UL,
            ExpertFloorPermille = 500u, BytesPerKvTok = 65536UL, CtxAlign = 256UL
        };
        K4CtxAutoPlan planDet, planAtt;
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlanWithMmproj(mmCfg, mmDet, out planDet) == K4Status.Ok, "W15 K4x: CtxAutoWithMmproj detached succeeds");
        Check(K4K5MoeAndPrefillGuardService.K4ComputeCtxAutoPlanWithMmproj(mmCfg, mmAtt, out planAtt) == K4Status.Ok, "W15 K4x: CtxAutoWithMmproj attached succeeds");
        Check(planDet.UsableVramMib - planAtt.UsableVramMib == 1434UL, "W15 K4x: CtxAutoWithMmproj reflects exact 1434 MiB delta");
        Check(planDet.LazyMmprojSavedMib == 1434UL, "W15 K4x: CtxAutoWithMmproj detached saves 1434 MiB");
        Check(planAtt.LazyMmprojSavedMib == 0UL, "W15 K4x: CtxAutoWithMmproj attached saves 0 MiB");

        // K4 XCPU policy extra branches: PleTableBytes == 0, ExpertsResidentInRam == 0, FreeRamMib < HostTierMib
        var xp = new K4LinkPolicyInput {
            LinkBwKnown = 1, H2dBwMbps = 50000UL, D2hBwMbps = 40000UL, PcieGen = 5u, PcieLanes = 16u,
            ExpertBytes = 4UL * 1024UL * 1024UL, TotalMoeBytes = 8UL * 1024UL * 1024UL * 1024UL,
            UsableVramMib = 30000UL, GpuDecodeBwMbps = 608000UL, ExpertsResidentInRam = 1,
            FreeRamMib = 24000UL, HostTierMib = 12000UL, PleTableBytes = 0UL, UserXcpuOverride = -1
        };
        K4LinkPolicyDecision xd;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(xp, out xd) == K4Status.Ok, "W15 K4x: XCPU eval with 0 PLE bytes succeeds");
        Check(xd.PleWarmEnabled == 0, "W15 K4x: PLE_WARM disabled when PleTableBytes == 0");
        xp.ExpertsResidentInRam = 0;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(xp, out xd) == K4Status.Ok, "W15 K4x: XCPU eval with non-resident experts succeeds");
        Check(xd.XcpuMode == 0, "W15 K4x: non-resident experts default XCPU=0");
        xp.ExpertsResidentInRam = 1;
        xp.FreeRamMib = 4096UL;
        xp.HostTierMib = 12000UL;
        xp.TotalMoeBytes = 64UL * 1024UL * 1024UL * 1024UL;
        xp.UsableVramMib = 12000UL;
        Check(K4K5MoeAndPrefillGuardService.K4XcpuLinkPolicyEval(xp, out xd) == K4Status.Ok, "W15 K4x: XCPU eval with tight RAM succeeds");
        Check(xd.XbufEnabled == 0, "W15 K4x: XBUF disabled when FreeRamMib < HostTierMib");

        // --- K5 Extra Status Strings, Tile/Pack & Alignment Edge Cases ---
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrBadWgSize) == "K5_ERR_BAD_WG_SIZE", "W15 K5x: status string ErrBadWgSize");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrBadAlign) == "K5_ERR_BAD_ALIGN", "W15 K5x: status string ErrBadAlign");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrSlmForbidden) == "K5_ERR_SLM_FORBIDDEN", "W15 K5x: status string ErrSlmForbidden");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrSpillNonZero) == "K5_ERR_SPILL_NONZERO", "W15 K5x: status string ErrSpillNonZero");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrW4a4Forbidden) == "K5_ERR_W4A4_FORBIDDEN", "W15 K5x: status string ErrW4a4Forbidden");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrFp64SpvForbidden) == "K5_ERR_FP64_SPV_FORBIDDEN", "W15 K5x: status string ErrFp64SpvForbidden");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrInt32Overflow) == "K5_ERR_INT32_OVERFLOW", "W15 K5x: status string ErrInt32Overflow");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrL2StripTooLarge) == "K5_ERR_L2_STRIP_TOO_LARGE", "W15 K5x: status string ErrL2StripTooLarge");
        Check(K4K5MoeAndPrefillGuardService.K5StatusStr(K5Status.ErrVecBadCrc) == "K5_ERR_VEC_BAD_CRC", "W15 K5x: status string ErrVecBadCrc");

        var bSmall = new sbyte[16 * 64];
        for (int i = 0; i < bSmall.Length; i++) bSmall[i] = unchecked((sbyte)((i * 7) - 50));
        var bt0 = new K5VnniB16r8x1c();
        Check(K4K5MoeAndPrefillGuardService.K5BPack16r8x1cTile(bSmall, 16u, 64u, 64, 0u, 0u, (uint)K5AlignMode.Hw2dBlock, 0UL, bt0) == K5Status.Ok, "W15 K5x: B tile pack aligned 64B pitch succeeds");
        Check(K4K5MoeAndPrefillGuardService.K5BPack16r8x1cTile(bSmall, 16u, 32u, 32, 0u, 0u, (uint)K5AlignMode.Hw2dBlock, 0UL, bt0) == K5Status.ErrBadAlign, "W15 K5x: B tile pack rejects <64B HW_2D_BLOCK pitch");
        Check(K4K5MoeAndPrefillGuardService.K5BPack16r8x1cTile(bSmall, 16u, 64u, 64, 0u, 0u, (uint)K5AlignMode.Hw2dBlock, 8UL, bt0) == K5Status.ErrBadAlign, "W15 K5x: B tile pack rejects unaligned HW_2D_BLOCK base");
        var aSmall = new sbyte[8 * 64];
        var at0 = new K5VnniA8r16x1c();
        Check(K4K5MoeAndPrefillGuardService.K5APack8r16x1cTile(aSmall, 8u, 64u, 64, 0u, 0u, (uint)K5AlignMode.Hw2dBlock, 0UL, at0) == K5Status.Ok, "W15 K5x: A tile pack aligned 64B pitch succeeds");
        Check(K4K5MoeAndPrefillGuardService.K5APack8r16x1cTile(aSmall, 8u, 64u, 64, 0u, 0u, (uint)K5AlignMode.Hw2dBlock, 4UL, at0) == K5Status.ErrBadAlign, "W15 K5x: A tile pack rejects unaligned HW_2D_BLOCK base");

        K5L2StripPlan l2Zero;
        Check(K4K5MoeAndPrefillGuardService.K5PlanL2Strip((uint)K5TargetSku.BmgG21B50, 0u, 4096u, out l2Zero) == K5Status.ErrBadShape, "W15 K5x: L2 strip rejects 0 rows");
        Check(K4K5MoeAndPrefillGuardService.K5PlanL2Strip(99u, 128u, 256u, out l2Zero) == K5Status.ErrBadTarget, "W15 K5x: L2 strip rejects unknown SKU");
        K5GuardReport k5r;
        K5KernelDesc kdBadSimd = W15ValidK5Kernel((uint)K5TargetSku.BmgG31B70);
        kdBadSimd.PrivateBytes = 4u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(kdBadSimd, 1u, out k5r) == K5Status.ErrSpillNonZero, "W15 K5x: rejects non-zero PrivateBytes");
        K5KernelDesc kdScratch = W15ValidK5Kernel((uint)K5TargetSku.BmgG31B70);
        kdScratch.ScratchBytes = 8u;
        Check(K4K5MoeAndPrefillGuardService.K5ValidateKernelDesc(kdScratch, 1u, out k5r) == K5Status.ErrSpillNonZero, "W15 K5x: rejects non-zero ScratchBytes");

        // --- I4 Extra Edge Cases: GDN Conv1dSiLU, MLA Validate, Gemma4 Global 512 + Partial RoPE ---
        Check(I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrBadShape) == "IKC_FOP_ERR_BAD_SHAPE", "W15 I4x: status string ErrBadShape");
        Check(I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrBadAlign) == "IKC_FOP_ERR_BAD_ALIGN", "W15 I4x: status string ErrBadAlign");
        Check(I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrCrcMismatch) == "IKC_FOP_ERR_CRC_MISMATCH", "W15 I4x: status string ErrCrcMismatch");
        Check(I4I5I6IkcOraclesService.FopStatusStr(IkcFopStatus.ErrOobIndex) == "IKC_FOP_ERR_OOB_INDEX", "W15 I4x: status string ErrOobIndex");

        double[] convX = { 1.0, 2.0, 3.0, 4.0 };
        double[] convW = { 0.5, 0.5, 1.0, -1.0 };
        double[] convSt = { 0.0, 0.0 };
        double[] convOut = new double[4];
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, convX, convW, null, convSt, convOut) == IkcFopStatus.Ok, "W15 I4x GDN: Conv1dSiLU succeeds with kernel=2");
        Check(Math.Abs(convOut[0] - I4I5I6IkcOraclesService.SiluF64(0.5)) < 1e-15, "W15 I4x GDN: Conv1dSiLU t=0 c=0 matches exact SiLU(0.5)");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, convX, convW, null, convSt, convX) == IkcFopStatus.ErrAliasing, "W15 I4x GDN: Conv1dSiLU rejects aliased input/output");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 9u, convX, convW, null, convSt, convOut) == IkcFopStatus.ErrBadShape, "W15 I4x GDN: Conv1dSiLU rejects kernel > 8");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, convX, convW, null, null, convOut) == IkcFopStatus.ErrNullPtr, "W15 I4x GDN: Conv1dSiLU rejects null state for kernel > 1");

        var mlaBad = new IkcFopMlaParams { NumHeads = 0u, KvLoraRank = 6u, QkNopeDim = 4u, QkRopeDim = 2u, VHeadDim = 5u, SeqLen = 5u };
        Check(I4I5I6IkcOraclesService.MlaValidate(mlaBad) == IkcFopStatus.ErrBadShape, "W15 I4x MLA: rejects NumHeads == 0");
        mlaBad.NumHeads = 2u; mlaBad.SeqLen = 0u;
        Check(I4I5I6IkcOraclesService.MlaValidate(mlaBad) == IkcFopStatus.ErrBadShape, "W15 I4x MLA: rejects SeqLen == 0");
        mlaBad.SeqLen = 5u; mlaBad.Scale = -1.0;
        Check(I4I5I6IkcOraclesService.MlaValidate(mlaBad) == IkcFopStatus.ErrInvalidArg, "W15 I4x MLA: rejects negative attention scale");
        mlaBad.Scale = 0.0;
        Check(I4I5I6IkcOraclesService.MlaValidate(mlaBad) == IkcFopStatus.Ok, "W15 I4x MLA: accepts valid default-scale config");

        var g4Glob = new IkcFopGemma4AttnParams {
            LayerIdx = 5u, SharedKvSrcLayer = I4I5I6IkcOraclesService.FopGemma4Unshared,
            NumQHeads = 2u, NumKvHeads = 1u, HeadDim = 512u, SwaWindow = 0u, KvCapacity = 8u,
            RopeTheta = 1000000.0, RopePartialFactor = 0.25, IsSwa = 0, ApplyRope = 1
        };
        Check(I4I5I6IkcOraclesService.Gemma4AttnValidate(g4Glob) == IkcFopStatus.Ok, "W15 I4x Gemma4: accepts Global 512 with partial RoPE 0.25");
        var ropeIn = W15SeqDoubles(512, 1.5, 0.4);
        var ropeOut = new double[512];
        Check(I4I5I6IkcOraclesService.Gemma4ApplyRopeF64(ropeIn, 0, 512u, 7, 1000000.0, 0.25, ropeOut, 0) == IkcFopStatus.Ok, "W15 I4x Gemma4: proportional RoPE succeeds on dim 512");
        bool ropeTailUntouched = true;
        for (int i = 128; i < 512; i++) if (ropeOut[i] != ropeIn[i]) ropeTailUntouched = false;
        Check(ropeTailUntouched, "W15 I4x Gemma4: proportional RoPE 0.25 leaves upper 384 dims unchanged");
        Check(I4I5I6IkcOraclesService.Gemma4ApplyRopeF64(ropeIn, 0, 512u, -1, 1000000.0, 0.25, ropeOut, 0) == IkcFopStatus.ErrInvalidArg, "W15 I4x Gemma4: rejects negative RoPE position");
        Check(I4I5I6IkcOraclesService.Gemma4ApplyRopeF64(ropeIn, 0, 511u, 1, 1000000.0, 0.25, ropeOut, 0) == IkcFopStatus.ErrBadShape, "W15 I4x Gemma4: rejects odd headDim in RoPE");

        // --- I5 Extra Edge Cases: seenScratch null fallback, NearTie flip classes, Draft/KV errors ---
        Check(I4I5I6IkcOraclesService.Ikc5StatusStr(Ikc5Status.ErrDupTokenExpert) == "ERR_DUP_TOKEN_EXPERT", "W15 I5x: status string ErrDupTokenExpert");
        Check(I4I5I6IkcOraclesService.Ikc5StatusStr(Ikc5Status.ErrDstCollision) == "ERR_DST_COLLISION", "W15 I5x: status string ErrDstCollision");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.NoneStable) == "NONE_STABLE", "W15 I5x: flip class NoneStable");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.NearTieStable) == "NEAR_TIE_STABLE", "W15 I5x: flip class NearTieStable");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.NearTieExact) == "NEAR_TIE_EXACT", "W15 I5x: flip class NearTieExact");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.NearTiePrecision) == "NEAR_TIE_PRECISION", "W15 I5x: flip class NearTiePrecision");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.HardDivergence) == "HARD_DIVERGENCE", "W15 I5x: flip class HardDivergence");
        Check(I4I5I6IkcOraclesService.Ikc5FlipClassStr(Ikc5FlipClass.NonFinite) == "NON_FINITE", "W15 I5x: flip class NonFinite");

        var mdNoScr = new Ikc5MulMatIdDesc {
            NumTokens = 2u, TopK = 2u, NumExperts = 4u, HiddenK = 64u, OutN = 32u,
            AlignK = 16u, AlignN = 16u, Src2ElemStride = 1UL, Src2RowStrideBytes = 8UL,
            WeightRowStrideBytes = 64UL, WeightExpertStrideBytes = 2048UL, WeightAlignBytes = 64u,
            MinRowBytes = 64UL, MinExpertBytes = 2048UL, Src2TotalBytes = 16UL, WeightsTotalBytes = 4UL * 2048UL,
            RejectDuplicates = 1, AllowNeg1Sentinel = 0
        };
        var src2NoScr = new byte[16];
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2NoScr, 0, 0);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2NoScr, 4, 1);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2NoScr, 8, 2);
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2NoScr, 12, 3);
        Ikc5MulMatIdReport mrNoScr;
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdSrc2(mdNoScr, src2NoScr, null, out mrNoScr) == Ikc5Status.Ok, "W15 I5x MUL_MAT_ID: null seenScratch accepts valid unique pairs");
        K4K5MoeAndPrefillGuardService.K5WrI32Le(src2NoScr, 12, -1);
        Check(I4I5I6IkcOraclesService.ValidateMulMatIdSrc2(mdNoScr, src2NoScr, null, out mrNoScr) == Ikc5Status.ErrNegExpert, "W15 I5x MUL_MAT_ID: rejects -1 when AllowNeg1Sentinel==0");

        var vpNear = new Ikc5VerifyParityCfg { AbsMarginTol = 1e-2, RelUlpMult = 4.0, VerifyDtype = I4I5I6IkcOraclesService.Ikc5DtypeFp32 };
        Ikc5VerifyParityReport rNear;
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpNear, 2u, new[] { 1.0f, 1.001f }, 0, new[] { 1.0f, 1.001f }, 0, out rNear) == Ikc5Status.Ok, "W15 I5x Parity: NearTieStable returns Ok");
        Check(rNear.FlipClass == Ikc5FlipClass.NearTieStable, "W15 I5x Parity: classifies NearTieStable");
        Check(rNear.Passed == 1, "W15 I5x Parity: NearTieStable passes when FailOnNearTieStable==0");
        vpNear.FailOnNearTieStable = 1;
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpNear, 2u, new[] { 1.0f, 1.001f }, 0, new[] { 1.0f, 1.001f }, 0, out rNear) == Ikc5Status.Ok && rNear.Passed == 0, "W15 I5x Parity: NearTieStable fails when FailOnNearTieStable==1");
        vpNear.FailOnNearTieStable = 0;
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpNear, 2u, new[] { 1.0f, 1.0f }, 0, new[] { 1.0f, 1.001f }, 0, out rNear) == Ikc5Status.Ok && rNear.FlipClass == Ikc5FlipClass.NearTieExact, "W15 I5x Parity: classifies NearTieExact swap");
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpNear, 2u, new[] { 1.0f, 1.001f }, 0, new[] { 1.002f, 1.0f }, 0, out rNear) == Ikc5Status.Ok && rNear.FlipClass == Ikc5FlipClass.NearTiePrecision, "W15 I5x Parity: classifies NearTiePrecision flip");
        vpNear.FailOnAnyFlip = 1;
        Check(I4I5I6IkcOraclesService.CheckVerifyParityF32(vpNear, 2u, new[] { 1.0f, 1.001f }, 0, new[] { 1.002f, 1.0f }, 0, out rNear) == Ikc5Status.Ok && rNear.Passed == 0, "W15 I5x Parity: FailOnAnyFlip rejects NearTiePrecision");

        // --- I6 Extra Edge Cases: MXFP8 MoE K padding, LoVecParseHeader bad CRC & trailing garbage ---
        var swW8 = new byte[2 * 2880]; var swS8 = new byte[2 * 90];
        var dwW8 = new byte[2 * 2944]; var dwS8 = new byte[2 * 92];
        for (int i = 0; i < swW8.Length; i++) swW8[i] = 0x38;
        for (int i = 0; i < swS8.Length; i++) swS8[i] = 127;
        Check(I4I5I6IkcOraclesService.OcpMxPadMoeK(IkcLoDtype.OcpMxfp8, 2u, 2880u, 2944u, swW8, swS8, dwW8, dwS8, 0, 0u) == IkcLoStatus.Ok, "W15 I6x OCP-MX: MXFP8 MoE K=2880->2944 succeeds");
        Check(dwW8[2879] == 0x38, "W15 I6x OCP-MX: MXFP8 preserves last original byte");
        Check(dwW8[2880] == 0, "W15 I6x OCP-MX: MXFP8 zero-pads first added byte");
        Check(dwS8[89] == 127, "W15 I6x OCP-MX: MXFP8 preserves last original scale");
        Check(dwS8[90] == 0, "W15 I6x OCP-MX: MXFP8 writes pad byte to new scale column");

        IkcLoVecPackHdr badHdr;
        Check(I4I5I6IkcOraclesService.LoVecParseHeader(new byte[32], out badHdr) == IkcLoStatus.ErrTruncated, "W15 I6x: LoVecParseHeader catches truncated blob");
        var vBadCrc = new byte[64 + 64 + 64];
        byte[] magic = { (byte)'I', (byte)'K', (byte)'C', (byte)'V', (byte)'E', (byte)'C', (byte)'2', 0 };
        Buffer.BlockCopy(magic, 0, vBadCrc, 0, 8);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 8, 2u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 12, 0x01020304u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 16, I4I5I6IkcOraclesService.LoPackIdOcpMx);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 20, 1u);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBadCrc, 32, 64UL);
        K4K5MoeAndPrefillGuardService.K5WrU64Le(vBadCrc, 40, 128UL);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 28, I4I5I6IkcOraclesService.Crc32c(0u, vBadCrc, 0, 64) ^ 0xFFu);
        Check(I4I5I6IkcOraclesService.LoVecParseHeader(vBadCrc, out badHdr) == IkcLoStatus.ErrCrcMismatch, "W15 I6x: LoVecParseHeader catches corrupted CRC-32C");
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 28, 0u);
        K4K5MoeAndPrefillGuardService.K5WrU32Le(vBadCrc, 28, I4I5I6IkcOraclesService.Crc32c(0u, vBadCrc, 0, 64));
        var vTrail = new byte[vBadCrc.Length + 8];
        Buffer.BlockCopy(vBadCrc, 0, vTrail, 0, vBadCrc.Length);
        Check(I4I5I6IkcOraclesService.LoVecParseHeader(vTrail, out badHdr) == IkcLoStatus.ErrBadHeader, "W15 I6x: LoVecParseHeader catches trailing garbage bytes");

        // --- R14H + V4 + r14b Extra Individual Checks ---
        var r14hSlot2 = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("Ajax-9B", 2, "f16", "lossless", true);
        Check(r14hSlot2.Applies, "W15 R14Hx: Ajax-9B applies on exact name");
        Check(!r14hSlot2.IsOptimal, "W15 R14Hx: slots=2 is non-optimal");
        Check(r14hSlot2.WarningCodes.Length == 1 && r14hSlot2.WarningCodes[0] == R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bMultiSlot, "W15 R14Hx: slots=2 emits only multi-slot warning");

        var r14hKvOnly = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("qwen35", 1, "q4_0", "lossless", true);
        Check(r14hKvOnly.WarningCodes.Length == 1 && r14hKvOnly.WarningCodes[0] == R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bNonLosslessKv, "W15 R14Hx: q4_0 emits only non-lossless KV warning");

        var r14hNonArc = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("Ajax-9B", 4, "f16", "lossless", false);
        Check(!r14hNonArc.IsOptimal && r14hNonArc.Summary.Contains("this device"), "W15 R14Hx: isWindowsArc=false uses generic target label and still warns on slots=4");
        Check(r14hNonArc.WarningCodes.Length == 1 && r14hNonArc.WarningCodes[0] == R14HAjaxAndV4HybridAdvisoryService.WarnAjax9bMultiSlot, "W15 R14Hx: non-Arc slots=4 warns only on multi-slot");
        var r14hJson = (System.Collections.Generic.IDictionary<string, object>)r14hSlot2.ToPublicJsonObject();
        Check(r14hJson.ContainsKey("vision_ocr_note") && Equals(r14hJson["recommended_flags"], "--slots 1 --kv f16 --mode lossless"), "W15 R14Hx: ToPublicJsonObject exposes vision_ocr_note and recommended_flags");
        var v4Json = (System.Collections.Generic.IDictionary<string, object>)R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(2747269UL).ToPublicJsonObject();
        Check(Equals(v4Json["selected_codec"], "s0_fp16") && Equals(v4Json["ndiff"], 0), "W15 V4x: ToPublicJsonObject exposes selected_codec and ndiff");
        Check(R14HAjaxAndV4HybridAdvisoryService.EstimateS0BoundaryWireBytes(0UL, "s0_fp16") == 0UL, "W15 V4x: EstimateS0BoundaryWireBytes(0) returns 0");
        Check(R14HAjaxAndV4HybridAdvisoryService.EstimateS0BoundaryWireBytes(128UL, "s0_q8_0") == 34UL, "W15 V4x: EstimateS0BoundaryWireBytes q8_0 uses 34/128 ratio");
        Check(R14HAjaxAndV4HybridAdvisoryService.EstimateS0BoundaryWireBytes(1000UL, "s0_fp32") == 1000UL, "W15 V4x: EstimateS0BoundaryWireBytes fp32 is identity");
        Check(R14HAjaxAndV4HybridAdvisoryService.EstimateS0BoundaryWireBytes(1001UL, "s0_fp16") == 501UL, "W15 V4x: EstimateS0BoundaryWireBytes fp16 rounds up odd byte");
        Check(R14HAjaxAndV4HybridAdvisoryService.IsAjax9bOrQwen35("Qwen3.5-9B-Q4_K_M"), "W15 R14Hx: IsAjax9bOrQwen35 matches Qwen3.5");
        Check(R14HAjaxAndV4HybridAdvisoryService.IsAjax9bOrQwen35("ajax_9b_instruct"), "W15 R14Hx: IsAjax9bOrQwen35 matches ajax_9b");
        Check(!R14HAjaxAndV4HybridAdvisoryService.IsAjax9bOrQwen35(""), "W15 R14Hx: IsAjax9bOrQwen35 rejects empty string");
        Check(r14hSlot2.VisionOcrNote.Contains("coarse shapes") &&
              r14hSlot2.VisionOcrNote.Contains("Venus") &&
              r14hSlot2.VisionOcrNote.Contains("Agnes") &&
              r14hSlot2.VisionOcrNote.Contains("A1/A10/Aa/AIA"),
              "W15 R14Hx: Ajax-9B carries honest R14L-Win11 vision/OCR advisory recommending Venus/Agnes for fine OCR");
        var r14hNonAjax = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bDefault("llama-3.1-8b", 4, "q8_0", "balanced", true);
        Check(r14hNonAjax.VisionOcrNote == "", "W15 R14Hx: non-Ajax-9B model omits Ajax-9B vision/OCR note");

        var v4Exact2 = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(2747269UL);
        Check(v4Exact2.ThresholdBytes == 2747269UL, "W15 V4x: threshold equals exact 2,747,269 B (2.62 MiB)");
        Check(v4Exact2.SelectedCodec == "s0_fp16", "W15 V4x: exact threshold selects s0_fp16");
        var v4OneBelow = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(2747268UL);
        Check(v4OneBelow.SelectedCodec == "s0_fp32", "W15 V4x: 1 byte below threshold selects s0_fp32");
        var v4S0Prefix = R14HAjaxAndV4HybridAdvisoryService.SelectAdaptiveS0BoundaryCodec(1000UL, "s0_fp16");
        Check(v4S0Prefix.Valid && v4S0Prefix.SelectedCodec == "s0_fp16" && v4S0Prefix.UsedOverride, "W15 V4x: accepts s0_fp16 override spelling");

        Check(DoctorProbeService.ClassifyPagefileProbeState(true, 1L, false) == "measured", "W15 r14bx: 1-byte pagefile classifies as measured");
        Check(DoctorProbeService.ClassifyPagefileProbeState(true, 0L, true) == "system_managed", "W15 r14bx: system_managed overrides 0L");
        Check(DoctorProbeService.ClassifyPagefileProbeState(true, null, false) == "unavailable", "W15 r14bx: null with systemManaged=false is unavailable");
        Check(DoctorProbeService.ClassifyPagefileProbeState(true, -5L, null) == "unavailable", "W15 r14bx: negative bytes treated defensively as unavailable");
        Check(DoctorProbeService.ClassifyPagefileProbeState(false, 0L, false) == "not_probed", "W15 r14bx: HasPagefileProbe=false always returns not_probed");
    }

    // =========================================================================
    // Facade Wiring & ThrowIfDisposed()
    // =========================================================================

    static void CheckW15WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane_w15_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(tmp)) {
                Check(svc.K4K5GuardService != null && svc.I4I5I6OraclesService != null && svc.R14HV4AdvisoryService != null,
                      "W15 Facade: exposes K4/K5, I4/I5/I6, and R14H/V4 services");

                K4CtxAutoPlan plan;
                Check(svc.ComputeK4CtxAutoPlan(new K4CtxAutoConfig {
                    TotalVramMib = 12288UL, FreeVramMib = 12288UL, DenseWeightsMib = 2000UL,
                    KvMinMib = 512UL, BytesPerKvTok = 65536UL
                }, out plan) == K4Status.Ok && plan.CtxTokens > 0UL,
                "W15 Facade: ComputeK4CtxAutoPlan wired");

                K4LinkPolicyDecision dec;
                Check(svc.EvaluateK4XcpuLinkPolicy(new K4LinkPolicyInput {
                    LinkBwKnown = 1, H2dBwMbps = 50000UL, D2hBwMbps = 40000UL, UserXcpuOverride = -1
                }, out dec) == K4Status.Ok && dec.XcpuMode == 0,
                "W15 Facade: EvaluateK4XcpuLinkPolicy wired");

                ulong rM, bM;
                Check(svc.ComputeK4HostPinBudgetMib(16384UL, 8192UL, 0UL, out rM, out bM) == K4Status.Ok && bM == 4096UL,
                      "W15 Facade: ComputeK4HostPinBudgetMib wired");

                K4PcieAccountingResult pr;
                Check(svc.CalcK4MoePcieBytes(new K4PcieAccountingInput {
                    TopK = 4u, HiddenDim = 128u, ActElemBytes = 2u, NaiveInputCopies = 1u, NTokens = 1UL, NLayers = 1UL
                }, out pr) == K4Status.Ok && pr.Pr2901H2dBytesPerTl == 256UL,
                "W15 Facade: CalcK4MoePcieBytes wired");

                K5GuardReport gr;
                Check(svc.ValidateK5PrefillKernel(W15ValidK5Kernel((uint)K5TargetSku.BmgG31B70), 32u, out gr) == K5Status.Ok,
                      "W15 Facade: ValidateK5PrefillKernel wired");

                K5L2StripPlan l2;
                Check(svc.PlanK5L2Strip((uint)K5TargetSku.BmgG21B580, 512u, 2048u, out l2) == K5Status.Ok,
                      "W15 Facade: PlanK5L2Strip wired");

                K5TileMapOut tm;
                Check(svc.MapK5PrefillTile(new K5TileMapReq {
                    Target = (uint)K5TargetSku.BmgG31B70, M = 256u, N = 128u, K = 32u,
                    SgMCount = 8u, SgNCount = 4u, WgSize = 512u, SimdSize = 16u, GrfSize = 256u,
                    LdaBytes = 32UL, LdbBytes = 32UL, LdcElems = 128UL
                }, out tm) == K5Status.Ok,
                "W15 Facade: MapK5PrefillTile wired");

                K5VecReport vr;
                Check(svc.VerifyK5PrefillVectorPack(new byte[10], 105u, Array.Empty<double>(), Array.Empty<sbyte>(), out vr) == K5Status.ErrVecBadFormat,
                      "W15 Facade: VerifyK5PrefillVectorPack wired");

                IkcFopCmpMetrics fm;
                var gp = new IkcFopGdnParams { SeqLen = 2u, NumKHeads = 1u, NumVHeads = 1u, HeadDimK = 2u, HeadDimV = 2u, ChunkSize = 2u, Eps = 1e-6 };
                Check(svc.VerifyI4GdnChunkWyParity(gp, new[] { 1.0, 0, 0, 1 }, new[] { 0.5, 0.5, 1, 0 }, new[] { 1.0, 2, 3, 4 }, new[] { 0.9, 0.8 }, new[] { 0.5, 0.5 }, new double[4], 1e-12, 1e-12, out fm) == IkcFopStatus.Ok,
                      "W15 Facade: VerifyI4GdnChunkWyParity wired");

                Ikc5VerifyParityReport vpr;
                Check(svc.CheckI5Exl3VerifyParity(new Ikc5VerifyParityCfg { AbsMarginTol = 1e-3, VerifyDtype = I4I5I6IkcOraclesService.Ikc5DtypeFp16 }, 2u, new[] { 1.0f, 3.0f }, new[] { 1.0f, 3.0f }, out vpr) == Ikc5Status.Ok,
                      "W15 Facade: CheckI5Exl3VerifyParity wired");

                var out32 = new double[32]; var out16 = new double[16];
                Check(svc.DecodeI6OcpMxfp4(1u, 32u, new byte[16], new byte[] { 127 }, IkcLoLayout.RowMajor, 0u, out32) == IkcLoStatus.Ok &&
                      svc.DecodeI6OcpMxfp8(1u, 32u, IkcLoDtype.Fp8E4m3fn, new byte[32], new byte[] { 127 }, IkcLoLayout.RowMajor, 0u, out32) == IkcLoStatus.Ok &&
                      svc.DecodeI6Nvfp4(1u, 16u, new byte[8], new byte[] { 0x38 }, IkcLoLayout.RowMajor, 1.0f, 0u, out16) == IkcLoStatus.Ok,
                      "W15 Facade: DecodeI6OcpMxfp4 / Mxfp8 / Nvfp4 wired");

                Check(svc.EvaluateAjax9bDefaultAdvisory("Ajax-9B", 1, "f16", "lossless").IsOptimal &&
                      svc.SelectAdaptiveS0BoundaryCodec(4UL * 1024UL * 1024UL).SelectedCodec == "s0_fp16" &&
                      svc.ClassifyPagefileProbeState(true, null, null) == "unavailable",
                      "W15 Facade: R14H Ajax-9B, V4 s0_fp16, and r14b pagefile probe wired");
            }

            // Disposed guards across all 16 W15 facade methods (individual checks)
            Check(W15Throws<ObjectDisposedException>(() => { K4CtxAutoPlan p; svc.ComputeK4CtxAutoPlan(default(K4CtxAutoConfig), out p); }), "W15 dispose guard: ComputeK4CtxAutoPlan");
            Check(W15Throws<ObjectDisposedException>(() => { K4LinkPolicyDecision d; svc.EvaluateK4XcpuLinkPolicy(default(K4LinkPolicyInput), out d); }), "W15 dispose guard: EvaluateK4XcpuLinkPolicy");
            Check(W15Throws<ObjectDisposedException>(() => { ulong r, b; svc.ComputeK4HostPinBudgetMib(1, 1, 0, out r, out b); }), "W15 dispose guard: ComputeK4HostPinBudgetMib");
            Check(W15Throws<ObjectDisposedException>(() => { K4PcieAccountingResult r; svc.CalcK4MoePcieBytes(default(K4PcieAccountingInput), out r); }), "W15 dispose guard: CalcK4MoePcieBytes");
            Check(W15Throws<ObjectDisposedException>(() => { K5GuardReport r; svc.ValidateK5PrefillKernel(default(K5KernelDesc), 1, out r); }), "W15 dispose guard: ValidateK5PrefillKernel");
            Check(W15Throws<ObjectDisposedException>(() => { K5L2StripPlan p; svc.PlanK5L2Strip(1, 1, 1, out p); }), "W15 dispose guard: PlanK5L2Strip");
            Check(W15Throws<ObjectDisposedException>(() => { K5TileMapOut o; svc.MapK5PrefillTile(default(K5TileMapReq), out o); }), "W15 dispose guard: MapK5PrefillTile");
            Check(W15Throws<ObjectDisposedException>(() => { K5VecReport r; svc.VerifyK5PrefillVectorPack(null, 0, null, null, out r); }), "W15 dispose guard: VerifyK5PrefillVectorPack");
            Check(W15Throws<ObjectDisposedException>(() => { IkcFopCmpMetrics m; svc.VerifyI4GdnChunkWyParity(default(IkcFopGdnParams), null, null, null, null, null, null, 0, 0, out m); }), "W15 dispose guard: VerifyI4GdnChunkWyParity");
            Check(W15Throws<ObjectDisposedException>(() => { Ikc5VerifyParityReport r; svc.CheckI5Exl3VerifyParity(default(Ikc5VerifyParityCfg), 2, null, null, out r); }), "W15 dispose guard: CheckI5Exl3VerifyParity");
            Check(W15Throws<ObjectDisposedException>(() => svc.DecodeI6OcpMxfp4(1, 32, null, null, IkcLoLayout.RowMajor, 0, null)), "W15 dispose guard: DecodeI6OcpMxfp4");
            Check(W15Throws<ObjectDisposedException>(() => svc.DecodeI6OcpMxfp8(1, 32, IkcLoDtype.Fp8E4m3fn, null, null, IkcLoLayout.RowMajor, 0, null)), "W15 dispose guard: DecodeI6OcpMxfp8");
            Check(W15Throws<ObjectDisposedException>(() => svc.DecodeI6Nvfp4(1, 16, null, null, IkcLoLayout.RowMajor, 1f, 0, null)), "W15 dispose guard: DecodeI6Nvfp4");
            Check(W15Throws<ObjectDisposedException>(() => svc.EvaluateAjax9bDefaultAdvisory("Ajax-9B", 1)), "W15 dispose guard: EvaluateAjax9bDefaultAdvisory");
            Check(W15Throws<ObjectDisposedException>(() => svc.SelectAdaptiveS0BoundaryCodec(1024UL)), "W15 dispose guard: SelectAdaptiveS0BoundaryCodec");
            Check(W15Throws<ObjectDisposedException>(() => svc.ClassifyPagefileProbeState(true, null, null)), "W15 dispose guard: ClassifyPagefileProbeState");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
