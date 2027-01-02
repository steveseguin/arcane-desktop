using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static partial class Smoke
{
    static readonly string W2FpA = "sha256:" + string.Concat(Enumerable.Repeat("a1", 32));
    static readonly string W2FpB = "sha256:" + string.Concat(Enumerable.Repeat("b2", 32));
    static readonly string W2FpC = "sha256:" + string.Concat(Enumerable.Repeat("c3", 32));
    static readonly string W2FpAColon = string.Join(":", Enumerable.Repeat("A1", 32));

    static void CheckTrackW2Backend()
    {
        CheckTrackW2H8PartitioningAndConservation();
        CheckTrackW2H8LatencyGate();
        CheckTrackW2H8GPipeAndActivationBudget();
        CheckTrackW2H8FailoverAndCircuitBreaker();
        CheckTrackW2H8TrustTiersAndPrivacyHonesty();
        CheckTrackW2H8AdversarialNegativeCases();
        CheckTrackW2H8SimulatorParity();

        CheckTrackW2K8ChecksumsHelpersAndCoupon();
        CheckTrackW2K8PlateauTreePruningAndModes();
        CheckTrackW2K8PlateauTreeFailClosedAndTileCliff();
        CheckTrackW2K8WideMtpBatchGate();
        CheckTrackW2K8ConfGateHysteresisAndEma();
        CheckTrackW2K8GdnBitExactRollbackAndReplay();
        CheckTrackW2K8GdnFailClosedSentinelProtection();

        CheckTrackW2WorkbenchFacadeIntegration();
    }

    static H8PeerSpec W2Peer(
        string peerId,
        double vramFreeGib,
        double bwGbps,
        double prefillTflops,
        string ip = "192.168.10.10",
        double rttMs = 0.45,
        double vramReserveGib = 0.5,
        double scratchGib = 0.0,
        string fpPres = null,
        string fpPin = null,
        bool useDefaultFpA = true,
        bool isRelayTurn = false,
        double? roomEntropyBits = null,
        string modelSha256 = "",
        string weightDtypeTag = "",
        bool pipelineWorker = true,
        int wireVersion = 2)
    {
        return new H8PeerSpec {
            PeerId = peerId,
            VramFreeGib = vramFreeGib,
            VramReserveGib = vramReserveGib,
            ScratchGib = scratchGib,
            DecodeBwGbps = bwGbps,
            PrefillTflops = prefillTflops,
            IpAddress = ip,
            RttMs = rttMs,
            IsRelayTurn = isRelayTurn,
            PipelineWorker = pipelineWorker,
            WireVersion = wireVersion,
            ModelSha256 = modelSha256,
            WeightDtypeTag = weightDtypeTag,
            RoomEntropyBits = roomEntropyBits,
            DtlsFingerprintPresented = useDefaultFpA && fpPres == null ? W2FpA : fpPres,
            DtlsFingerprintPinned = useDefaultFpA && fpPin == null ? W2FpA : fpPin
        };
    }

    static bool W2ExpectH8<TEx>(Action act, string expectedCode) where TEx : H8SchedulerException
    {
        try {
            act();
            return false;
        } catch (TEx ex) {
            return expectedCode == null || ex.Code == expectedCode;
        }
    }

    static double W2BruteForceOptimalMaxLoad(int totalLayers, int[] caps, double[] weights, double[] ovhEquiv)
    {
        int n = caps.Length;
        double best = double.PositiveInfinity;
        Action<int, int, double> rec = null;
        rec = (idx, rem, curMax) => {
            if (curMax >= best) return;
            if (idx == n - 1) {
                if (rem >= 0 && rem <= caps[idx]) {
                    double ld = rem == 0 ? 0.0 : (ovhEquiv[idx] + rem) / weights[idx];
                    double mx = Math.Max(curMax, ld);
                    if (mx < best) best = mx;
                }
                return;
            }
            int lim = Math.Min(rem, caps[idx]);
            for (int c = 0; c <= lim; c++) {
                double ld = c == 0 ? 0.0 : (ovhEquiv[idx] + c) / weights[idx];
                rec(idx + 1, rem - c, Math.Max(curMax, ld));
            }
        };
        rec(0, totalLayers, 0.0);
        return best;
    }

    static bool W2IntSeqEqual(int[] a, params int[] b)
    {
        if (a == null || a.Length != b.Length) return false;
        for (int i = 0; i < b.Length; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    // =========================================================================
    // H8 Tests
    // =========================================================================

    static void CheckTrackW2H8PartitioningAndConservation()
    {
        // Spec 1.6.4 worked example (54, 26).
        H8PeerSpec b70 = W2Peer("b70", 30.0, 608.0, 183.5, "192.168.10.10", 0.4, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec rx = W2Peer("rx9060", 15.0, 320.0, 96.0, "192.168.10.11", 0.5, fpPres: W2FpB, fpPin: W2FpB);
        var model = new H8ModelSpec {
            ModelId = "spec-70b-q4",
            NumLayers = 80,
            HiddenDim = 5120,
            PerLayerWeightGib = 0.50,
            EmbedGib = 0.45,
            LmHeadGib = 0.50,
            KvPerTokenPerLayerBytes = 6553.6,
            TargetCtxTokens = 4096
        };
        H8PartitionPlan plan = H8LanPpWaterfillService.PlanLanPp(new[] { rx, b70 }, model, null, 0.0);
        Check(plan.Stages.Length == 2, "W2 H8 spec 1.6.4 produces 2 stages");
        Check(plan.Stages[0].PeerId == "b70" && plan.Stages[1].PeerId == "rx9060", "W2 H8 spec 1.6.4 orders stages descending usable VRAM");
        Check(W2IntSeqEqual(plan.WaterfillHamiltonCounts, 54, 26), "W2 H8 spec 1.6.4 waterfill+Hamilton counts == (54,26)");
        Check(W2IntSeqEqual(plan.DpOptimalCounts, 54, 26), "W2 H8 spec 1.6.4 DP optimal counts == (54,26)");
        Check(plan.Stages[0].LayerStart == 0 && plan.Stages[0].LayerEnd == 54, "W2 H8 spec 1.6.4 stage 0 range [0,54)");
        Check(plan.Stages[1].LayerStart == 54 && plan.Stages[1].LayerEnd == 80, "W2 H8 spec 1.6.4 stage 1 range [54,80)");
        Check(plan.Stages[0].HostsEmbed && !plan.Stages[0].HostsLmHead, "W2 H8 spec 1.6.4 stage 0 hosts embed only");
        Check(!plan.Stages[1].HostsEmbed && plan.Stages[1].HostsLmHead, "W2 H8 spec 1.6.4 stage 1 hosts lm_head only");
        Check(Math.Abs(plan.Stages[0].EstDecodeMs - ((0.45 + 27.0) / 608.0 * 1000.0)) < 1e-3, "W2 H8 spec 1.6.4 stage 0 decode ms matches");
        Check(Math.Abs(plan.Stages[1].EstDecodeMs - ((0.50 + 13.0) / 320.0 * 1000.0)) < 1e-3, "W2 H8 spec 1.6.4 stage 1 decode ms matches");
        Check(plan.Stages.All(s => s.UsedVramGib <= s.EffectiveVramGib + 1e-9 && s.HeadroomGib >= -1e-9), "W2 H8 spec 1.6.4 VRAM headroom non-negative");

        // 16G + 32G 70B Q4 GQA-8 conservation (53, 27).
        H8PeerSpec p32 = W2Peer("p32", 30.0, 608.0, 183.5, "10.1.0.10", 0.35, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec p16 = W2Peer("p16", 15.0, 320.0, 96.0, "10.1.0.11", 0.45, fpPres: W2FpB, fpPin: W2FpB);
        var m70 = new H8ModelSpec {
            ModelId = "llama3-70b-q4",
            NumLayers = 80,
            HiddenDim = 8192,
            PerLayerWeightGib = 0.50,
            EmbedGib = 0.45,
            LmHeadGib = 0.50,
            KvPerTokenPerLayerBytes = 4096.0,
            TargetCtxTokens = 4096
        };
        H8PartitionPlan plan70 = H8LanPpWaterfillService.PlanLanPp(new[] { p32, p16 }, m70);
        Check(plan70.Stages.Sum(s => s.LayerCount) == 80, "W2 H8 70B layer conservation sum == 80");
        Check(plan70.Stages[0].LayerStart == 0 && plan70.Stages[0].LayerEnd == plan70.Stages[1].LayerStart && plan70.Stages[1].LayerEnd == 80, "W2 H8 70B contiguous ranges");
        Check(W2IntSeqEqual(plan70.DpOptimalCounts, 53, 27), "W2 H8 70B DP counts == (53,27)");
        Check(plan70.DpOptimalMaxStageMs <= plan70.WaterfillMaxStageMs + 1e-9, "W2 H8 70B DP max ms <= waterfill max ms");
        Check(Math.Abs(plan70.Stages[0].OverheadGib - 0.45) < 1e-12 && Math.Abs(plan70.Stages[1].OverheadGib - 0.50) < 1e-12, "W2 H8 70B embed/lm_head overhead accounting");

        // 3-peer heterogeneous 125B conservation and Hamilton tie-break.
        H8PeerSpec p48 = W2Peer("n48", 46.0, 1008.0, 330.0, "172.16.0.10", 0.4, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec p32b = W2Peer("n32", 30.0, 608.0, 183.5, "172.16.0.11", 0.5, fpPres: W2FpB, fpPin: W2FpB);
        H8PeerSpec p24 = W2Peer("n24", 22.5, 672.0, 130.0, "172.16.0.12", 0.6, fpPres: W2FpC, fpPin: W2FpC);
        var m125 = new H8ModelSpec {
            ModelId = "dense-125b-q4",
            NumLayers = 96,
            HiddenDim = 12288,
            PerLayerWeightGib = 0.72,
            EmbedGib = 0.60,
            LmHeadGib = 0.60,
            KvPerTokenPerLayerBytes = 4096.0,
            TargetCtxTokens = 4096
        };
        H8PartitionPlan plan125 = H8LanPpWaterfillService.PlanLanPp(new[] { p24, p48, p32b }, m125, null, 0.25);
        Check(plan125.Stages.Length == 3 && plan125.Stages[0].PeerId == "n48" && plan125.Stages[1].PeerId == "n32" && plan125.Stages[2].PeerId == "n24", "W2 H8 125B 3-peer deterministic ordering");
        Check(plan125.Stages.Sum(s => s.LayerCount) == 96 && plan125.Stages[0].LayerStart == 0 && plan125.Stages[2].LayerEnd == 96, "W2 H8 125B layer conservation == 96");
        Check(plan125.Stages[0].LayerEnd == plan125.Stages[1].LayerStart && plan125.Stages[1].LayerEnd == plan125.Stages[2].LayerStart, "W2 H8 125B zero gaps zero overlap");
        Check(plan125.Stages.All(s => s.UsedVramGib <= s.EffectiveVramGib + 1e-9 && s.LayerCount <= s.VramCapLayers), "W2 H8 125B all stages within VRAM caps");
        Check(plan125.Stages[1].OverheadGib == 0.0 && Math.Abs(plan125.Stages[0].OverheadGib - 0.60) < 1e-12 && Math.Abs(plan125.Stages[2].OverheadGib - 0.60) < 1e-12, "W2 H8 125B middle stage has zero overhead");

        int[] wfTie = H8LanPpWaterfillService.WaterfillHamiltonAllocate(
            new[] { "a", "b", "c" },
            10,
            new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 10, ["b"] = 10, ["c"] = 10 },
            new Dictionary<string, double>(StringComparer.Ordinal) { ["a"] = 1.0, ["b"] = 1.0, ["c"] = 1.0 });
        int[] wfSorted = (int[])wfTie.Clone();
        Array.Sort(wfSorted);
        Check(wfTie.Sum() == 10 && W2IntSeqEqual(wfSorted, 3, 3, 4) && wfTie[2] == 4, "W2 H8 Hamilton tie-break matches Python reverse ordinal order");

        // Waterfill solver explicit selection & single-peer warning.
        H8PartitionPlan hamPlan = H8LanPpWaterfillService.PlanLanPp(new[] { p32, p16 }, m70, null, 0.0, "hamilton");
        Check(hamPlan.SolverUsed == "hamilton" && W2IntSeqEqual(hamPlan.WaterfillHamiltonCounts, 53, 27), "W2 H8 explicit hamilton solver works");
        H8PartitionPlan onePeer = H8LanPpWaterfillService.PlanLanPp(
            new[] { W2Peer("solo", 64.0, 600.0, 180.0) },
            new H8ModelSpec { ModelId = "small", NumLayers = 8, HiddenDim = 2048, PerLayerWeightGib = 0.5, EmbedGib = 0.5, LmHeadGib = 0.5 });
        Check(onePeer.Stages.Length == 1 && onePeer.Warnings.Contains(H8LanPpWaterfillService.SinglePeerWarning) &&
              onePeer.Stages[0].HostsEmbed && onePeer.Stages[0].HostsLmHead, "W2 H8 single peer hosts embed+lm_head and emits warning");

        // DP optimality vs brute force with large overheads.
        string[] ids = { "p0", "p1", "p2" };
        int[] caps = { 20, 20, 20 };
        double[] weights = { 0.5, 0.3, 0.2 };
        double[] ovh = { 6.0, 0.0, 4.0 };
        int[] wfOvh = H8LanPpWaterfillService.WaterfillHamiltonAllocate(
            ids, 24,
            new Dictionary<string, int>(StringComparer.Ordinal) { ["p0"] = 20, ["p1"] = 20, ["p2"] = 20 },
            new Dictionary<string, double>(StringComparer.Ordinal) { ["p0"] = 0.5, ["p1"] = 0.3, ["p2"] = 0.2 });
        int[] dpOvh = H8LanPpWaterfillService.ParallaxDpAllocate(ids, 24, caps, weights, ovh);
        double bfOpt = W2BruteForceOptimalMaxLoad(24, caps, weights, ovh);
        Func<int[], double> maxLd = cnts => {
            double mx = 0.0;
            for (int i = 0; i < cnts.Length; i++) {
                double ld = cnts[i] == 0 ? 0.0 : (ovh[i] + cnts[i]) / weights[i];
                if (ld > mx) mx = ld;
            }
            return mx;
        };
        Check(Math.Abs(maxLd(dpOvh) - bfOpt) < 1e-9, "W2 H8 DP optimality matches brute-force exact minimum");
        Check(maxLd(dpOvh) < maxLd(wfOvh), "W2 H8 DP strictly beats pure Hamilton when stage overheads are large");

        // Insufficient pooled VRAM & reserve enforcement.
        H8PeerSpec sm1 = W2Peer("p1", 10.0, 320.0, 90.0, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec sm2 = W2Peer("p2", 10.0, 320.0, 90.0, "192.168.10.11", fpPres: W2FpB, fpPin: W2FpB);
        var big = new H8ModelSpec { ModelId = "too-big-70b", NumLayers = 80, HiddenDim = 8192, PerLayerWeightGib = 0.50 };
        Check(W2ExpectH8<H8InsufficientVramException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { sm1, sm2 }, big), "insufficient_pooled_vram"),
            "W2 H8 insufficient pooled VRAM fails closed");

        H8PeerSpec resPeer = W2Peer("p1", 10.0, 500.0, 100.0, vramReserveGib: 1.0);
        var exact10 = new H8ModelSpec { ModelId = "exact-10l", NumLayers = 10, HiddenDim = 4096, PerLayerWeightGib = 1.0 };
        Check(W2ExpectH8<H8InsufficientVramException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { resPeer }, exact10), "insufficient_pooled_vram"),
            "W2 H8 reserve enforced strictly (10 - 1 = 9 < 10)");
    }

    static void CheckTrackW2H8LatencyGate()
    {
        var model = new H8ModelSpec { ModelId = "m8", NumLayers = 16, HiddenDim = 4096, PerLayerWeightGib = 0.25 };

        H8PeerSpec p1 = W2Peer("p1", 16.0, 500.0, 100.0, "192.168.1.1", 4.99, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec p2 = W2Peer("p2", 16.0, 500.0, 100.0, "192.168.1.2", 4.99, fpPres: W2FpB, fpPin: W2FpB);
        H8PartitionPlan okPlan = H8LanPpWaterfillService.PlanLanPp(new[] { p1, p2 }, model);
        Check(!okPlan.Warnings.Contains(H8LanPpWaterfillService.WanOverrideWarning) && Math.Abs(okPlan.MaxRttMs - 4.99) < 1e-9,
            "W2 H8 RTT 4.99 ms passes strict LAN gate");

        H8PeerSpec pSlow = W2Peer("p2", 16.0, 500.0, 100.0, "192.168.1.2", 5.0, fpPres: W2FpB, fpPin: W2FpB);
        Check(W2ExpectH8<H8LatencyGateException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { p1, pSlow }, model), "wan_rtt_rejected"),
            "W2 H8 RTT == 5.0 ms rejected fail-closed");

        H8PeerSpec pWan = W2Peer("p2", 16.0, 500.0, 100.0, "192.168.1.2", 28.5, fpPres: W2FpB, fpPin: W2FpB);
        Check(W2ExpectH8<H8LatencyGateException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { p1, pWan }, model), "wan_rtt_rejected"),
            "W2 H8 RTT 28.5 ms rejected without override");

        H8PartitionPlan wanPlan = H8LanPpWaterfillService.PlanLanPp(
            new[] { p1, pWan }, model, new H8TrustPolicy { AllowWanOverride = true });
        Check(wanPlan.Warnings.Contains(H8LanPpWaterfillService.WanOverrideWarning),
            "W2 H8 explicit WAN override emits WAN_PP_OVERRIDE_HIGH_LATENCY");
        var wanTelWarnings = (object[])wanPlan.Telemetry["warnings"];
        Check(wanTelWarnings.Any(w => Equals(w, H8LanPpWaterfillService.WanOverrideWarning)),
            "W2 H8 WAN override warning propagated to telemetry");
    }

    static void CheckTrackW2H8GPipeAndActivationBudget()
    {
        H8ActivationFrameBudget b1 = H8LanPpWaterfillService.EstimateActivationFrameBudget(1, 5120, "int8_absmax");
        Check(b1.TensorBytes == 5124L && b1.TotalMessageBytes == 5148L && b1.ChunkCount == 1 && b1.FitsSingleFrame &&
              b1.MaxWireChunkBytes <= 61440 && b1.AssumptionTag == "[MODEL_ASSUMPTION]",
            "W2 H8 INT8 M=1 H=5120 fits single frame 5148 B <= 61440 B");

        H8ActivationFrameBudget bInt8 = H8LanPpWaterfillService.EstimateActivationFrameBudget(512, 5120, "int8_absmax");
        H8ActivationFrameBudget bBf16 = H8LanPpWaterfillService.EstimateActivationFrameBudget(512, 5120, "bf16");
        H8ActivationFrameBudget bFp32 = H8LanPpWaterfillService.EstimateActivationFrameBudget(64, 5120, "fp32");
        long expInt8Chunks = (24L + 512L * 5124L + 61407L) / 61408L;
        long expBf16Chunks = (24L + 512L * 5120L * 2L + 61407L) / 61408L;
        Check(bInt8.TensorBytes == 512L * 5124L && bInt8.ChunkCount == expInt8Chunks && bInt8.MaxWireChunkBytes == 61440,
            "W2 H8 INT8 M=512 chunk count exact and capped at 61440 B");
        Check(bBf16.ChunkCount == expBf16Chunks && bBf16.MaxWireChunkBytes == 61440,
            "W2 H8 BF16 M=512 chunk count exact and capped at 61440 B");
        Check(bInt8.EstTransferMsWebrtc < bBf16.EstTransferMsWebrtc * 0.55,
            "W2 H8 INT8 transfer time < 55% of BF16");
        Check(bFp32.TensorBytes == 64L * 5120L * 4L && bFp32.MaxWireChunkBytes <= 61440,
            "W2 H8 FP32 activation budget exact and <= 61440 B");

        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.EstimateActivationFrameBudget(1, 5120, "int8_absmax", 61441), "out_of_range"),
            "W2 H8 wire frame cap > 61440 B rejected fail-closed");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.EstimateActivationFrameBudget(16384, 8192, "fp32"), "activation_exceeds_max_chunks"),
            "W2 H8 activation exceeding 1024 SCTP chunks rejected fail-closed");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.EstimateActivationFrameBudget(4, 5120, "int3_magic"), "invalid_act_dtype"),
            "W2 H8 unsupported activation dtype rejected fail-closed");

        // GPipe bubble fraction and speedup.
        H8PeerSpec p32 = W2Peer("p32", 30.0, 608.0, 183.5, "192.168.10.10", 0.4, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec p16 = W2Peer("p16", 15.0, 320.0, 96.0, "192.168.10.11", 0.5, fpPres: W2FpB, fpPin: W2FpB);
        var m70 = new H8ModelSpec {
            ModelId = "70b",
            NumLayers = 80,
            HiddenDim = 8192,
            PerLayerWeightGib = 0.50,
            EmbedGib = 0.45,
            LmHeadGib = 0.50,
            KvPerTokenPerLayerBytes = 4096.0,
            TargetCtxTokens = 4096
        };
        H8PartitionPlan plan = H8LanPpWaterfillService.PlanLanPp(new[] { p32, p16 }, m70);
        H8GPipeScheduleEstimate sched = H8LanPpWaterfillService.EstimateGPipeSchedule(
            plan,
            new Dictionary<string, H8PeerSpec>(StringComparer.Ordinal) { [p32.PeerId] = p32, [p16.PeerId] = p16 },
            m70, 2048, 256, "int8_absmax");
        Check(sched.NumStages == 2 && sched.NumMicrobatches == 8 && Math.Abs(sched.BubbleFraction - (1.0 / 9.0)) < 1e-9,
            "W2 H8 GPipe bubble fraction == 1/9 for p=2 M=8");
        Check(sched.PipelineSpeedupVsSerial > 1.0 && sched.ActivationBudget.MaxWireChunkBytes <= 61440 && sched.AssumptionTag == "[MODEL_ASSUMPTION]",
            "W2 H8 GPipe speedup > 1.0 and wire chunk <= 61440 B");
    }

    static void CheckTrackW2H8FailoverAndCircuitBreaker()
    {
        H8PeerSpec p48 = W2Peer("n48", 46.0, 1008.0, 330.0, "10.0.1.10", 0.4, fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec p32 = W2Peer("n32", 30.0, 608.0, 183.5, "10.0.1.11", 0.5, fpPres: W2FpB, fpPin: W2FpB);
        H8PeerSpec p24 = W2Peer("n24", 22.5, 672.0, 130.0, "10.0.1.12", 0.6, fpPres: W2FpC, fpPin: W2FpC);
        var m125 = new H8ModelSpec {
            ModelId = "125b",
            NumLayers = 96,
            HiddenDim = 12288,
            PerLayerWeightGib = 0.72,
            EmbedGib = 0.60,
            LmHeadGib = 0.60,
            KvPerTokenPerLayerBytes = 4096.0,
            TargetCtxTokens = 4096
        };

        H8FailoverResult okFail = H8LanPpWaterfillService.ReplanOnPeerDisconnect(new[] { p48, p32, p24 }, "n24", m125);
        Check(okFail.Ok && okFail.Status == "repartitioned" && okFail.LiveStreamAction == "pre_commit_replan" &&
              okFail.NewPlan != null && okFail.NewPlan.Stages.Length == 2 &&
              okFail.NewPlan.Stages.Sum(s => s.LayerCount) == 96 &&
              okFail.Warnings.Contains(H8LanPpWaterfillService.FailoverRepartitionWarning),
            "W2 H8 disconnect replans cleanly when remaining VRAM suffices");

        H8FailoverResult abortFail = H8LanPpWaterfillService.ReplanOnPeerDisconnect(
            new[] { p48, p32, p24 }, "n32", m125, null, null, true);
        Check(!abortFail.Ok && abortFail.Status == "aborted_fail_closed" && abortFail.ReasonCode == "insufficient_pooled_vram" &&
              abortFail.LiveStreamAction == "abort_stream_do_not_splice" && abortFail.NewPlan == null &&
              abortFail.Warnings.Contains(H8LanPpWaterfillService.FailoverLiveStreamWarning),
            "W2 H8 disconnect aborts fail-closed when remaining VRAM insufficient");

        H8FailoverResult postTokOk = H8LanPpWaterfillService.ReplanOnPeerDisconnect(
            new[] { p48, p32, p24 }, "n24", m125, null, null, true);
        Check(postTokOk.Ok && postTokOk.LiveStreamAction == "abort_stream_do_not_splice" &&
              postTokOk.Warnings.Contains(H8LanPpWaterfillService.FailoverLiveStreamWarning),
            "W2 H8 post-first-token disconnect never splices active stream");

        H8FailoverResult noSurv = H8LanPpWaterfillService.ReplanOnPeerDisconnect(new[] { p48 }, "n48", m125);
        Check(!noSurv.Ok && noSurv.ReasonCode == "no_surviving_peers" && noSurv.Status == "aborted_fail_closed",
            "W2 H8 zero surviving peers aborts fail-closed");

        var cb = new H8CircuitBreaker(3);
        Check(!cb.CheckStall(p48, 2, 250.0) && !cb.IsTripped("n48"), "W2 H8 circuit breaker below thresholds stays closed");
        Check(cb.CheckStall(p48, 0, 250.1) && cb.IsTripped("n48"), "W2 H8 circuit breaker trips on xbin idle > max(250, 4*rtt)");
        Check(cb.CheckStall(p32, 3, 0.0) && cb.IsTripped("n32"), "W2 H8 circuit breaker trips on missed_heartbeats >= 3");
        Check(cb.TrippedPeers().SetEquals(new[] { "n48", "n32" }), "W2 H8 circuit breaker tracks tripped set accurately");
    }

    static void CheckTrackW2H8TrustTiersAndPrivacyHonesty()
    {
        var model = new H8ModelSpec {
            ModelId = "m80",
            NumLayers = 80,
            HiddenDim = 5120,
            PerLayerWeightGib = 0.50,
            EmbedGib = 0.45,
            LmHeadGib = 0.50,
            KvPerTokenPerLayerBytes = 4096.0,
            TargetCtxTokens = 4096
        };

        // Tier 0 colon normalization & zero raw FP leak.
        H8PeerSpec p1 = W2Peer("p1", 30.0, 608.0, 180.0, "192.168.1.5", fpPres: W2FpAColon, fpPin: W2FpA);
        H8PeerSpec p2 = W2Peer("p2", 15.0, 320.0, 96.0, "10.20.30.40", fpPres: W2FpB, fpPin: W2FpB);
        H8PartitionPlan t0Plan = H8LanPpWaterfillService.PlanLanPp(
            new[] { p1, p2 }, model, new H8TrustPolicy { TrustTier = H8TrustTier.Tier0PinnedLan });
        Check(t0Plan.Stages.All(s => s.FpPinned && s.IsRfc1918), "W2 H8 Tier 0 accepts colon FP + RFC1918 LAN");
        string rawBlob = (Json.Write(t0Plan.Telemetry) + p1.ToString() + p2.ToString() + t0Plan.ToString()).ToLowerInvariant();
        Check(!rawBlob.Contains("a1a1a1a1") && !rawBlob.Contains("b2b2b2b2") && !rawBlob.Contains("sha256:"),
            "W2 H8 Tier 0 telemetry and ToString leak zero raw DTLS fingerprint hex");

        // Tier 0 rejections.
        H8PeerSpec pOk = W2Peer("ok", 30.0, 608.0, 180.0, "192.168.1.5", fpPres: W2FpA, fpPin: W2FpA);
        H8PeerSpec pNoFp = W2Peer("nofp", 15.0, 320.0, 96.0, "192.168.1.6", useDefaultFpA: false);
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { pOk, pNoFp }, model), "tier0_dtls_pin_required"),
            "W2 H8 Tier 0 rejects missing DTLS fingerprint pin");

        H8PeerSpec pBadFp = W2Peer("badfp", 15.0, 320.0, 96.0, "192.168.1.6", fpPres: W2FpC, fpPin: W2FpB);
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { pOk, pBadFp }, model), "dtls_fp_mismatch"),
            "W2 H8 Tier 0 rejects mismatched DTLS fingerprint");

        string[] nonRfc = { "8.8.8.8", "100.64.0.5", "127.0.0.1", "fd00::1" };
        for (int i = 0; i < nonRfc.Length; i++) {
            H8PeerSpec pExt = W2Peer("ext", 15.0, 320.0, 96.0, nonRfc[i], fpPres: W2FpB, fpPin: W2FpB);
            Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { pOk, pExt }, model), "tier0_non_rfc1918_rejected"),
                "W2 H8 Tier 0 rejects non-RFC1918 IP " + nonRfc[i]);
        }

        H8PeerSpec pCgnat = W2Peer("pub", 15.0, 320.0, 96.0, "100.64.0.5", fpPres: W2FpB, fpPin: W2FpB);
        H8PartitionPlan dgPlan = H8LanPpWaterfillService.PlanLanPp(
            new[] { pOk, pCgnat }, model, new H8TrustPolicy { AllowNonRfc1918Downgrade = true });
        Check(dgPlan.Warnings.Contains(H8LanPpWaterfillService.Tier0NonRfc1918Warning) &&
              dgPlan.Stages[1].EffectiveTrustTier == H8TrustTier.Tier1TrustedRoom,
            "W2 H8 Tier 0 explicit non-RFC1918 downgrade warns and demotes effective tier to Tier 1");

        H8PeerSpec pRelay = W2Peer("rel", 15.0, 320.0, 96.0, "192.168.1.6", fpPres: W2FpB, fpPin: W2FpB, isRelayTurn: true);
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(
            new[] { pOk, pRelay }, model, new H8TrustPolicy { AllowRelayTurn = true }), "relay_turn_forbidden"),
            "W2 H8 Tier 0 unconditionally blocks TURN relay even with AllowRelayTurn=true");

        // Tier 1 entropy gate & no plaintext passwords.
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.ValidateTier1RoomEntropy(
            128.0, 128.0, new Dictionary<string, object>(StringComparer.Ordinal) { ["room_password"] = "super-secret" }), "raw_password_forbidden"),
            "W2 H8 Tier 1 rejects raw password arguments");
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.ValidateTier1RoomEntropy(128.0, 64.0), "tier1_policy_too_weak"),
            "W2 H8 Tier 1 rejects entropy policy floor < 128 bits");

        var t1Pol = new H8TrustPolicy { TrustTier = H8TrustTier.Tier1TrustedRoom };
        H8PeerSpec t1Low = W2Peer("p1", 30.0, 608.0, 180.0, useDefaultFpA: false, roomEntropyBits: 127.9);
        H8PeerSpec t1Ok2 = W2Peer("p2", 15.0, 320.0, 96.0, "192.168.10.11", useDefaultFpA: false, roomEntropyBits: 128.0);
        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { t1Low, t1Ok2 }, model, t1Pol), "tier1_entropy_insufficient"),
            "W2 H8 Tier 1 rejects entropy 127.9 bits");

        H8PeerSpec t1Ok1 = W2Peer("p1", 30.0, 608.0, 180.0, useDefaultFpA: false, roomEntropyBits: 128.0);
        H8PartitionPlan t1Plan = H8LanPpWaterfillService.PlanLanPp(new[] { t1Ok1, t1Ok2 }, model, t1Pol);
        Check(Equals(t1Plan.Telemetry["entropy_sufficient"], true) &&
              !Json.Write(t1Plan.Telemetry).ToLowerInvariant().Contains("password") &&
              t1Plan.PrivacyDisclosure.ToLowerInvariant().Contains("spoofable"),
            "W2 H8 Tier 1 accepts 128.0 bits and discloses spoofable peerId");

        // Tier 2 U-split k>=4, no raw tokens on wire, honest warning.
        H8PeerSpec t2A = W2Peer("p1", 30.0, 608.0, 180.0, useDefaultFpA: false);
        H8PeerSpec t2B = W2Peer("p2", 15.0, 320.0, 96.0, "192.168.10.11", useDefaultFpA: false);
        int?[] badKs = { null, 0, 1, 2, 3 };
        for (int i = 0; i < badKs.Length; i++) {
            int? bk = badKs[i];
            Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(
                new[] { t2A, t2B }, model, new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = bk }), "usplit_k_too_small"),
                "W2 H8 Tier 2 rejects k=" + (bk.HasValue ? bk.Value.ToString() : "null"));
        }

        Check(W2ExpectH8<H8TrustPolicyException>(() => H8LanPpWaterfillService.PlanLanPp(
            new[] { t2A, t2B }, model, new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = 4, RawTokensOnWire = true }), "raw_tokens_forbidden"),
            "W2 H8 Tier 2 rejects raw_tokens_on_wire=true");

        H8PartitionPlan t2Plan = H8LanPpWaterfillService.PlanLanPp(
            new[] { t2A, t2B }, model, new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = 4, RawTokensOnWire = false, LocalClientVramGib = 8.0 });
        Check(t2Plan.LocalUSplit != null &&
              t2Plan.LocalUSplit.InputLayerStart == 0 && t2Plan.LocalUSplit.InputLayerEnd == 4 &&
              t2Plan.LocalUSplit.OutputLayerStart == 76 && t2Plan.LocalUSplit.OutputLayerEnd == 80 &&
              t2Plan.LocalUSplit.MiddleLayerStart == 4 && t2Plan.LocalUSplit.MiddleLayerEnd == 76 &&
              !t2Plan.LocalUSplit.RawTokensOnWire,
            "W2 H8 Tier 2 k=4 keeps [0,4) + [76,80) local and [4,76) remote");
        Check(t2Plan.Stages.Sum(s => s.LayerCount) == 72 && t2Plan.Stages[0].LayerStart == 4 && t2Plan.Stages[t2Plan.Stages.Length - 1].LayerEnd == 76,
            "W2 H8 Tier 2 remote stages conserve 72 middle layers");
        Check(t2Plan.Warnings.Contains(H8LanPpWaterfillService.Tier2InversionWarning) && t2Plan.PrivacyDisclosure.Contains("35-44%"),
            "W2 H8 Tier 2 emits verbatim inversion warning disclosing 35-44%");

        Check(W2ExpectH8<H8InsufficientVramException>(() => H8LanPpWaterfillService.PlanLanPp(
            new[] { t2A, t2B }, model, new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = 4, LocalClientVramGib = 2.0 }), "local_usplit_vram_insufficient"),
            "W2 H8 Tier 2 rejects insufficient local VRAM for k=4");

        // Zero-knowledge / FHE / MPC claims strictly absent.
        string simJson = Json.Write(H8LanPpWaterfillService.SimulateReferenceScenarios()).ToLowerInvariant();
        string combined = (simJson + " " + H8LanPpWaterfillService.Tier2InversionWarning + " " +
                           H8LanPpWaterfillService.WanOverrideWarning + " " +
                           H8LanPpWaterfillService.Tier0NonRfc1918Warning).ToLowerInvariant();
        string[] banned = { "zero-knowledge", "zero knowledge", "homomorphic", "fhe", "mpc", "unbreakable" };
        for (int i = 0; i < banned.Length; i++) {
            Check(!combined.Contains(banned[i]), "W2 H8 strictly avoids banned privacy claim: " + banned[i]);
        }

        // ScrubTelemetry redacts injected secrets recursively while preserving safe flags.
        var dirty = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["room_password"] = "correct horse battery staple",
            ["dtls_fingerprint"] = W2FpA,
            ["raw_token_ids"] = new[] { 1, 2, 3 },
            ["nested"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["api_key"] = "sk-1234",
                ["hex"] = string.Concat(Enumerable.Repeat("ab", 32))
            },
            ["fp_pinned"] = true,
            ["raw_tokens_on_wire"] = false
        };
        var cleaned = (Dictionary<string, object>)H8LanPpWaterfillService.ScrubTelemetry(dirty);
        string dumped = Json.Write(cleaned);
        Check(!dumped.Contains("correct horse") && !dumped.ToLowerInvariant().Contains("a1a1a1") &&
              !dumped.Contains("sk-1234") && !dumped.ToLowerInvariant().Contains("ababab") &&
              Equals(cleaned["fp_pinned"], true) && Equals(cleaned["raw_tokens_on_wire"], false),
            "W2 H8 ScrubTelemetry redacts secrets/FP/hex while preserving safe booleans");
    }

    static void CheckTrackW2H8AdversarialNegativeCases()
    {
        double[] badPos = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0, 0.0 };
        for (int i = 0; i < badPos.Length; i++) {
            double v = badPos[i];
            Check(W2ExpectH8<H8ValidationException>(() => W2Peer("p1", v, 500.0, 100.0).Validate(), null),
                "W2 H8 rejects invalid vram_free_gib=" + v);
            Check(W2ExpectH8<H8ValidationException>(() => W2Peer("p1", 16.0, v, 100.0).Validate(), null),
                "W2 H8 rejects invalid decode_bw_gbps=" + v);
        }
        double[] badRtt = { double.NaN, double.PositiveInfinity, -0.01 };
        for (int i = 0; i < badRtt.Length; i++) {
            double r = badRtt[i];
            Check(W2ExpectH8<H8ValidationException>(() => W2Peer("p1", 16.0, 500.0, 100.0, rttMs: r).Validate(), null),
                "W2 H8 rejects invalid rtt_ms=" + r);
        }

        var m = new H8ModelSpec { ModelId = "m", NumLayers = 10, HiddenDim = 4096, PerLayerWeightGib = 0.5 };
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(
            new[] { W2Peer("dup", 20.0, 500.0, 100.0), W2Peer("dup", 20.0, 500.0, 100.0, "192.168.10.11") }, m), "duplicate_peer_id"),
            "W2 H8 rejects duplicate peer_id");
        Check(W2ExpectH8<H8ValidationException>(() => W2Peer("bad\nid", 16.0, 500.0, 100.0).Validate(), "control_char_rejected"),
            "W2 H8 rejects control char in peer_id");
        Check(W2ExpectH8<H8ValidationException>(() => new H8ModelSpec { ModelId = "bad\0model", NumLayers = 10, HiddenDim = 4096, PerLayerWeightGib = 0.5 }.Validate(), "control_char_rejected"),
            "W2 H8 rejects NUL char in model_id");
        Check(W2ExpectH8<H8ValidationException>(() => new H8ModelSpec { ModelId = "zero-l", NumLayers = 0, HiddenDim = 4096, PerLayerWeightGib = 0.5 }.Validate(), "out_of_range"),
            "W2 H8 rejects num_layers == 0");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.IsStrictRfc1918Ipv4("fe80::1%eth0"), "invalid_ip"),
            "W2 H8 rejects IPv6 zone identifier");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.IsStrictRfc1918Ipv4("010.0.0.1"), "invalid_ip"),
            "W2 H8 rejects ambiguous leading-zero IPv4 octet");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(Array.Empty<H8PeerSpec>(), m), "no_peers"),
            "W2 H8 rejects empty peer list");

        string sha1 = string.Concat(Enumerable.Repeat("11", 32));
        string sha2 = string.Concat(Enumerable.Repeat("22", 32));
        H8PeerSpec mp1 = W2Peer("p1", 20.0, 500.0, 100.0, modelSha256: sha1, weightDtypeTag: "fp8_e4m3fn");
        H8PeerSpec mp2Sha = W2Peer("p2", 20.0, 500.0, 100.0, "192.168.10.11", fpPres: W2FpB, fpPin: W2FpB, modelSha256: sha2);
        H8PeerSpec mp2Dt = W2Peer("p2", 20.0, 500.0, 100.0, "192.168.10.11", fpPres: W2FpB, fpPin: W2FpB, weightDtypeTag: "fp8_e4m3fnuz");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { mp1, mp2Sha }, m), "model_sha_mismatch"),
            "W2 H8 rejects model_sha256 mismatch");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { mp1, mp2Dt }, m), "weight_dtype_mismatch"),
            "W2 H8 rejects weight_dtype_tag mismatch (fp8_e4m3fn vs fp8_e4m3fnuz)");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { mp1 }, m, null, 0.0, "bogus"), "invalid_solver"),
            "W2 H8 rejects invalid solver");
        Check(W2ExpectH8<H8ValidationException>(() => W2Peer("p1", 20.0, 500.0, 100.0, wireVersion: 1).Validate(), "out_of_range") == false,
            "W2 H8 peer Validate allows wireVersion=1 until admission gate");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { W2Peer("p1", 20.0, 500.0, 100.0, wireVersion: 1) }, m), "wire_version_unsupported"),
            "W2 H8 rejects wireVersion < 2");
        Check(W2ExpectH8<H8ValidationException>(() => H8LanPpWaterfillService.PlanLanPp(new[] { W2Peer("p1", 20.0, 500.0, 100.0, pipelineWorker: false) }, m), "not_pipeline_worker"),
            "W2 H8 rejects peer with pipelineWorker == false");
    }

    static void CheckTrackW2H8SimulatorParity()
    {
        Dictionary<string, object> sim = H8LanPpWaterfillService.SimulateReferenceScenarios();
        var s1 = (Dictionary<string, object>)sim["scenario_1_70b_16g_32g"];
        var s1Plan = (Dictionary<string, object>)s1["plan"];
        var s1Stages = (object[])s1Plan["stages"];
        var s1Gpipe = (Dictionary<string, object>)s1["gpipe_2048_mb256_int8"];
        var s1Disc = (Dictionary<string, object>)s1["disconnect_16g"];
        Check(Equals(s1Plan["est_decode_step_ms"], 45.1105), "W2 H8 sim1 est_decode_step_ms == 45.1105 (exact Python parity)");
        Check(Equals(((Dictionary<string, object>)s1Stages[0])["fp_pin_id"], "pin_dd4c7b047e"), "W2 H8 sim1 stage0 pin_id == pin_dd4c7b047e");
        Check(Equals(((Dictionary<string, object>)s1Stages[1])["fp_pin_id"], "pin_5a5622f00a"), "W2 H8 sim1 stage1 pin_id == pin_5a5622f00a");
        Check(Equals(s1Gpipe["est_total_prefill_ms"], 1266.899) && Equals(s1Gpipe["sctp_chunk_count"], 35) && Equals(s1Gpipe["max_wire_chunk_bytes"], 61440),
            "W2 H8 sim1 gpipe prefill ms, 35 chunks, and 61440 B match Python");
        Check(Equals(s1Disc["status"], "aborted_fail_closed") && Equals(s1Disc["live_stream_action"], "abort_stream_do_not_splice"),
            "W2 H8 sim1 disconnect_16g aborted_fail_closed");

        var s2 = (Dictionary<string, object>)sim["scenario_2_125b_3peer"];
        var s2Plan = (Dictionary<string, object>)s2["plan"];
        var s2Stages = (object[])s2Plan["stages"];
        var s2Gpipe = (Dictionary<string, object>)s2["gpipe_2048_mb256_int8"];
        var s2Disc = (Dictionary<string, object>)s2["disconnect_24g"];
        Check(Equals(s2Plan["est_decode_step_ms"], 32.7966) && Equals(((Dictionary<string, object>)s2Stages[2])["fp_pin_id"], "pin_207a2f4018"),
            "W2 H8 sim2 est_decode_step_ms == 32.7966 and pin_207a2f4018 match Python");
        Check(Equals(s2Gpipe["est_total_prefill_ms"], 1516.089) && Equals(s2Gpipe["sctp_chunk_count"], 52) && Equals(s2Gpipe["max_wire_chunk_bytes"], 61440),
            "W2 H8 sim2 gpipe prefill ms, 52 chunks, and 61440 B match Python");
        Check(Equals(s2Disc["status"], "repartitioned") && Equals(s2Disc["new_stage_count"], 2),
            "W2 H8 sim2 disconnect_24g repartitioned to 2 stages");

        var s3 = (Dictionary<string, object>)sim["scenario_3_tier2_usplit_k4"];
        var s3Plan = (Dictionary<string, object>)s3["plan"];
        Check(Equals(s3Plan["est_decode_step_ms"], 41.4171) && Equals(s3["local_vram_required_gib"], 5.075),
            "W2 H8 sim3 Tier 2 U-split est_decode_step_ms == 41.4171 and local VRAM == 5.075 GiB");
    }

    // =========================================================================
    // K8 Helpers
    // =========================================================================

    static void W2PutLe32(byte[] dst, int off, uint v)
    {
        dst[off] = (byte)(v & 0xFFu);
        dst[off + 1] = (byte)((v >> 8) & 0xFFu);
        dst[off + 2] = (byte)((v >> 16) & 0xFFu);
        dst[off + 3] = (byte)((v >> 24) & 0xFFu);
    }

    static void W2PutLe64(byte[] dst, int off, ulong v)
    {
        W2PutLe32(dst, off, (uint)(v & 0xFFFFFFFFUL));
        W2PutLe32(dst, off + 4, (uint)(v >> 32));
    }

    static void W2RecomputeHdrCrc(byte[] frame)
    {
        W2PutLe32(frame, 60, K8PlateauTreeGdnService.Crc32c(frame, 0, 60));
    }

    static void W2FillSentinel(float[] buf)
    {
        float sent = K8PlateauTreeGdnService.U32ToF32(0xA5A5A5A5u);
        for (int i = 0; i < buf.Length; i++) buf[i] = sent;
    }

    static bool W2IsAllSentinel(float[] buf)
    {
        for (int i = 0; i < buf.Length; i++) {
            if (K8PlateauTreeGdnService.F32ToU32(buf[i]) != 0xA5A5A5A5u) return false;
        }
        return true;
    }

    static bool W2FloatBitsEqual(float[] a, float[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) {
            if (K8PlateauTreeGdnService.F32ToU32(a[i]) != K8PlateauTreeGdnService.F32ToU32(b[i])) return false;
        }
        return true;
    }

    static void W2FillGdnPattern(float[] st, uint seed)
    {
        for (uint i = 0u; i < (uint)K8PlateauTreeGdnService.GdnRecordFloats; i++) {
            if (i == 0u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x80000000u);      // -0.0f
            else if (i == 1u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x00000000u); // +0.0f
            else if (i == 2u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x00000001u); // smallest +subn
            else if (i == 3u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x80000001u); // smallest -subn
            else if (i == 4u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x007FFFFFu); // largest +subn
            else if (i == 5u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x807FFFFFu); // largest -subn
            else if (i == 6u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x00800000u); // FLT_MIN
            else if (i == 7u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x3F7FFFFEu); // 1 - 2^-24
            else if (i == 8u) st[i] = K8PlateauTreeGdnService.U32ToF32(0x7F7FFFFFu); // FLT_MAX
            else if (i == 9u) st[i] = K8PlateauTreeGdnService.U32ToF32(0xFF7FFFFFu); // -FLT_MAX
            else {
                unchecked {
                    uint x = seed ^ (i * 2654435761u);
                    int signedVal = (int)(x & 0xFFFFu) - 32768;
                    st[i] = (float)signedVal * (1.0f / 4096.0f);
                }
            }
        }
    }

    static PtgTreeNode W2MakeNode(
        int parentIdx, uint tokenId, ushort depth, float marginalProb, float score,
        ushort nExperts, ushort baseExpert, ushort stride)
    {
        var nd = new PtgTreeNode {
            ParentIdx = parentIdx,
            TokenId = tokenId,
            Depth = depth,
            MarginalProb = marginalProb,
            Score = score,
            NExperts = nExperts
        };
        for (ushort e = 0; e < nExperts; e++) {
            nd.Experts[e] = (ushort)((baseExpert + e * stride) % 256);
        }
        return nd;
    }

    static bool W2IsValidPrunedTree(PtgTreeNode[] nodes, uint nNodes, PtgTreeCfg cfg, in PtgPruneResult res)
    {
        if (res.KeptCount == 0u || res.KeptCount > nNodes) return false;
        if ((res.KeptMask & 1UL) == 0UL || res.KeptIndices[0] != 0u || res.RemappedParent[0] != -1) return false;
        if (res.UniqueExpertsTotal > cfg.UniqueExpertCap) return false;
        if (res.KeptCount + res.PrunedCount != nNodes) return false;
        for (uint j = 1u; j < res.KeptCount; j++) {
            uint orig = res.KeptIndices[j];
            int origP = nodes[orig].ParentIdx;
            int newP = res.RemappedParent[j];
            if (orig <= res.KeptIndices[j - 1u] || orig >= nNodes) return false;
            if ((res.KeptMask & (1UL << origP)) == 0UL) return false;
            if (newP < 0 || (uint)newP >= j || res.KeptIndices[newP] != (uint)origP) return false;
        }
        return true;
    }

    // =========================================================================
    // K8 Tests
    // =========================================================================

    static void CheckTrackW2K8ChecksumsHelpersAndCoupon()
    {
        byte[] katCrc = System.Text.Encoding.ASCII.GetBytes("123456789");
        byte[] katFnv = System.Text.Encoding.ASCII.GetBytes("foobar");
        Check(K8PlateauTreeGdnService.Crc32c(katCrc, 0, 9) == 0xE3069283u, "W2 K8 CRC-32C KAT 123456789 == 0xE3069283");
        Check(K8PlateauTreeGdnService.Crc32c(Array.Empty<byte>(), 0, 0) == 0u, "W2 K8 CRC-32C empty == 0");
        Check(K8PlateauTreeGdnService.Fnv1a64(Array.Empty<byte>(), 0, 0) == 0xCBF29CE484222325UL, "W2 K8 FNV-1a64 empty KAT");
        Check(K8PlateauTreeGdnService.Fnv1a64(katFnv, 0, 6) == 0x85944171F73967E8UL, "W2 K8 FNV-1a64 foobar KAT");

        Check(K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x80000000u)), "W2 K8 F32IsFinite accepts -0.0f");
        Check(K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x00000001u)), "W2 K8 F32IsFinite accepts min subnormal");
        Check(K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x7F7FFFFFu)), "W2 K8 F32IsFinite accepts FLT_MAX");
        Check(!K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x7F800000u)), "W2 K8 F32IsFinite rejects +Inf");
        Check(!K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0xFF800000u)), "W2 K8 F32IsFinite rejects -Inf");
        Check(!K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x7FC00001u)), "W2 K8 F32IsFinite rejects qNaN");
        Check(!K8PlateauTreeGdnService.F32IsFinite(K8PlateauTreeGdnService.U32ToF32(0x7F800001u)), "W2 K8 F32IsFinite rejects sNaN bits");

        double u8;
        double u24;
        Check(K8PlateauTreeGdnService.MoeCouponCollector(256u, 8u, 8u, out u8) == PtgStatus.Ok, "W2 K8 coupon M=8 OK");
        Check(K8PlateauTreeGdnService.MoeCouponCollector(256u, 8u, 24u, out u24) == PtgStatus.Ok, "W2 K8 coupon M=24 OK");
        Check(Math.Abs(u8 - 57.41) < 0.15 && Math.Abs(u24 - 136.5) < 0.25 && Math.Abs((u24 / u8) - 2.38) < 0.05,
            "W2 K8 coupon collector matches E=256 k=8 M=8->57.41 M=24->136.5 (2.38x)");
        Check(K8PlateauTreeGdnService.MoeCouponCollector(0u, 8u, 8u, out u8) == PtgStatus.ErrRange, "W2 K8 coupon rejects E=0");
        Check(K8PlateauTreeGdnService.MoeCouponCollector(8u, 9u, 8u, out u8) == PtgStatus.ErrRange, "W2 K8 coupon rejects k>E");
    }

    static void CheckTrackW2K8PlateauTreePruningAndModes()
    {
        var nodes11 = new PtgTreeNode[11];
        nodes11[0] = W2MakeNode(-1, 100u, 0, 1.0f, 1.0f, 8, 0, 1);
        nodes11[1] = W2MakeNode(0, 101u, 1, 0.88f, 0.88f, 8, 2, 1);
        nodes11[2] = W2MakeNode(1, 102u, 2, 0.85f, 0.75f, 8, 3, 1);
        nodes11[3] = W2MakeNode(2, 103u, 3, 0.82f, 0.61f, 8, 4, 1);
        for (int i = 4; i < 11; i++) {
            int parent = i < 7 ? 0 : (i - 6);
            ushort depth = (ushort)(nodes11[parent].Depth + 1);
            nodes11[i] = W2MakeNode(parent, (uint)(200 + i), depth, 0.14f, 0.10f, 8, (ushort)(40 + (i - 4) * 8), 1);
        }
        PtgTreeCfg cfg = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(12u);
        var res = default(PtgPruneResult);
        Check(K8PlateauTreeGdnService.TreePrune(nodes11, 11u, cfg, ref res) == PtgStatus.Ok, "W2 K8 MoE regression prune succeeds");
        Check(W2IsValidPrunedTree(nodes11, 11u, cfg, in res), "W2 K8 MoE pruned tree invariants valid");
        Check(res.RawUniqueExperts == 68u && res.RawEstimatedSpeedup < 1.0, "W2 K8 unpruned tree shows sub-1.0x MoE fanout regression");
        Check(res.UniqueExpertsTotal <= 12u && res.PrunedEstimatedSpeedup >= 1.0 && res.ModeSelected == PtgTreeMode.Linear,
            "W2 K8 pruner eliminates sub-1.0x regression and selects Linear chain");
        Check(res.KeptCount == 4u && res.BudgetCappedStops > 0u &&
              res.KeptIndices[0] == 0u && res.KeptIndices[1] == 1u && res.KeptIndices[2] == 2u && res.KeptIndices[3] == 3u,
            "W2 K8 pruner keeps exact chain 0->1->2->3");

        // High expert reuse -> branching tree wins.
        var nodes5 = new[] {
            W2MakeNode(-1, 10u, 0, 1.0f, 1.0f, 8, 0, 1),
            W2MakeNode(0, 11u, 1, 0.55f, 0.55f, 8, 0, 1),
            W2MakeNode(0, 12u, 1, 0.40f, 0.40f, 8, 0, 1),
            W2MakeNode(1, 13u, 2, 0.70f, 0.385f, 8, 0, 1),
            W2MakeNode(2, 14u, 2, 0.65f, 0.26f, 8, 0, 1)
        };
        cfg = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(8u);
        Check(K8PlateauTreeGdnService.TreePrune(nodes5, 5u, cfg, ref res) == PtgStatus.Ok &&
              W2IsValidPrunedTree(nodes5, 5u, cfg, in res) &&
              res.UniqueExpertsTotal == 8u && res.UniqueExpertsAdded == 0u &&
              res.ModeSelected == PtgTreeMode.Tree && res.PrunedEstimatedSpeedup > res.LinearBestSpeedup,
            "W2 K8 zero-delta expert reuse selects branching Tree beating linear chain");

        cfg.Policy = PtgTreePolicy.LinearOnly;
        Check(K8PlateauTreeGdnService.TreePrune(nodes5, 5u, cfg, ref res) == PtgStatus.Ok &&
              res.ModeSelected == PtgTreeMode.Linear && res.KeptCount == 3u,
            "W2 K8 LINEAR_ONLY policy selects 0->1->3 without branching");

        // Hopeless disjoint draft reverts to AR 1.0x.
        nodes5[1] = W2MakeNode(0, 11u, 1, 0.05f, 0.05f, 8, 20, 1);
        nodes5[2] = W2MakeNode(0, 12u, 1, 0.04f, 0.04f, 8, 30, 1);
        nodes5[3] = W2MakeNode(1, 13u, 2, 0.05f, 0.0025f, 8, 40, 1);
        nodes5[4] = W2MakeNode(2, 14u, 2, 0.05f, 0.002f, 8, 50, 1);
        cfg.Policy = PtgTreePolicy.Auto;
        cfg.UniqueExpertCap = 64u;
        Check(K8PlateauTreeGdnService.TreePrune(nodes5, 5u, cfg, ref res) == PtgStatus.Ok &&
              res.RawEstimatedSpeedup < 1.0 && res.ModeSelected == PtgTreeMode.Ar &&
              res.KeptCount == 1u && res.PrunedEstimatedSpeedup == 1.0 && res.SpeedupGuardTrips == 1u,
            "W2 K8 hopeless disjoint draft reverts cleanly to AR 1.0x");

        // Duplicate expert ID deduplication.
        var dupNodes = new[] {
            W2MakeNode(-1, 1u, 0, 1.0f, 1.0f, 4, 5, 0),
            W2MakeNode(0, 2u, 1, 0.9f, 0.9f, 4, 5, 0)
        };
        cfg.UniqueExpertCap = 1u;
        Check(K8PlateauTreeGdnService.TreePrune(dupNodes, 2u, cfg, ref res) == PtgStatus.Ok &&
              res.RootUniqueExperts == 1u && res.UniqueExpertsTotal == 1u && res.KeptCount == 2u,
            "W2 K8 deduplicates repeated expert IDs within node");
    }

    static void CheckTrackW2K8PlateauTreeFailClosedAndTileCliff()
    {
        PtgTreeCfg cfg = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(32u);
        var nodes = new[] {
            W2MakeNode(-1, 1u, 0, 1.0f, 1.0f, 8, 0, 1),
            W2MakeNode(0, 2u, 1, 0.8f, 0.8f, 8, 0, 1),
            W2MakeNode(1, 3u, 2, 0.7f, 0.56f, 8, 0, 1),
            W2MakeNode(2, 4u, 3, 0.6f, 0.336f, 8, 0, 1)
        };
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.Ok, "W2 K8 baseline tree valid");

        // Self-loop + atomic untouched outRes.
        nodes[1].ParentIdx = 1;
        var sentinel = new PtgPruneResult { KeptCount = 77u, KeptMask = 0xDEADBEEFUL };
        Check(K8PlateauTreeGdnService.TreePrune(nodes, 4u, cfg, ref sentinel) == PtgStatus.ErrTreeCycle &&
              sentinel.KeptCount == 77u && sentinel.KeptMask == 0xDEADBEEFUL,
            "W2 K8 self-loop returns ErrTreeCycle leaving outRes untouched");
        nodes[1].ParentIdx = 0;

        // Mutual 2-cycle.
        nodes[1].ParentIdx = 2; nodes[2].ParentIdx = 1;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeCycle, "W2 K8 mutual 2-cycle rejected");
        nodes[1].ParentIdx = 0; nodes[2].ParentIdx = 1;

        // Forward ref without cycle.
        nodes[1].ParentIdx = 2; nodes[2].ParentIdx = 0;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeTopology, "W2 K8 forward ref rejected");
        nodes[1].ParentIdx = 0; nodes[2].ParentIdx = 1;

        // Orphan / out-of-range / bad root / bad depth.
        nodes[2].ParentIdx = -1;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeTopology, "W2 K8 orphan rejected");
        nodes[2].ParentIdx = 99;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeTopology, "W2 K8 OOB parent rejected");
        nodes[2].ParentIdx = 1;
        nodes[0].ParentIdx = 0;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeTopology, "W2 K8 non-(-1) root rejected");
        nodes[0].ParentIdx = -1;
        nodes[2].Depth = 5;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeDepth, "W2 K8 mismatched depth rejected");
        nodes[2].Depth = 2;

        // Non-finite / OOB probabilities and scores.
        nodes[1].MarginalProb = K8PlateauTreeGdnService.U32ToF32(0x7FC00001u);
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrNonFinite, "W2 K8 qNaN marginal_prob rejected");
        nodes[1].MarginalProb = K8PlateauTreeGdnService.U32ToF32(0x7F800000u);
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrNonFinite, "W2 K8 +Inf marginal_prob rejected");
        nodes[1].MarginalProb = 1.01f;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeScore, "W2 K8 >1 marginal_prob rejected");
        nodes[1].MarginalProb = -0.01f;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeScore, "W2 K8 <0 marginal_prob rejected");
        nodes[1].MarginalProb = 0.8f;

        nodes[2].Score = K8PlateauTreeGdnService.U32ToF32(0x7FC00000u);
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrNonFinite, "W2 K8 NaN score rejected");
        nodes[2].Score = 0.56f;

        // Bad expert ID, count, overflow, budget, monotone.
        nodes[1].Experts[0] = 256;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeExpertId, "W2 K8 expert_id >= num_experts rejected");
        nodes[1].Experts[0] = 0;
        nodes[1].NExperts = 9;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeExpertId, "W2 K8 n_experts > max_experts_per_token rejected");
        nodes[1].NExperts = 8;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, K8PlateauTreeGdnService.MaxNodes + 1u, cfg) == PtgStatus.ErrOverflow, "W2 K8 n_nodes overflow rejected");
        cfg.UniqueExpertCap = 7u;
        Check(K8PlateauTreeGdnService.TreePrune(nodes, 4u, cfg, ref sentinel) == PtgStatus.ErrTreeBudget, "W2 K8 root exceeding expert cap fails closed");
        cfg.UniqueExpertCap = 32u;
        cfg.RequireMonotoneScores = true;
        nodes[2].Score = 0.99f;
        Check(K8PlateauTreeGdnService.TreeValidate(nodes, 4u, cfg) == PtgStatus.ErrTreeScore, "W2 K8 non-monotone score rejected");
        Check(K8PlateauTreeGdnService.TreeValidate(null, 1u, null) == PtgStatus.ErrInvalidArg, "W2 K8 null tree args rejected");

        // Tile cliff guard (tile_align=4, huge c_tile stops at 4 rows).
        var tileNodes = new[] {
            W2MakeNode(-1, 1u, 0, 1.0f, 1.0f, 4, 0, 1),
            W2MakeNode(0, 2u, 1, 0.95f, 0.95f, 4, 0, 1),
            W2MakeNode(1, 3u, 2, 0.95f, 0.90f, 4, 0, 1),
            W2MakeNode(2, 4u, 3, 0.95f, 0.85f, 4, 0, 1),
            W2MakeNode(3, 5u, 4, 0.30f, 0.25f, 4, 0, 1)
        };
        PtgTreeCfg tCfg = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(16u);
        tCfg.Cost = new PtgMoeCostParams { CBase = 0.2, CExpert = 0.05, CToken = 0.01, CTile = 2.5, TileAlign = 4u };
        var tRes = default(PtgPruneResult);
        Check(K8PlateauTreeGdnService.TreePrune(tileNodes, 5u, tCfg, ref tRes) == PtgStatus.Ok &&
              W2IsValidPrunedTree(tileNodes, 5u, tCfg, in tRes) &&
              tRes.KeptCount == 4u && tRes.SpeedupGuardTrips == 1u && tRes.PrunedEstimatedSpeedup > 1.0,
            "W2 K8 tile cliff guard stops cleanly at 4 rows");
    }

    static void CheckTrackW2K8WideMtpBatchGate()
    {
        PtgWideMtpCfg cfg = K8PlateauTreeGdnService.DefaultWideMtpCfg();
        var dec = default(PtgWideMtpDecision);
        Check(cfg.MaxWideBatch == 3u, "W2 K8 Wide-MTP default max batch is 3");

        for (uint b = 1u; b <= 12u; b++) {
            Check(K8PlateauTreeGdnService.WideMtpGateCheck(b, 0.0, false, in cfg, ref dec) == PtgStatus.Ok, "W2 K8 Wide-MTP check OK B=" + b);
            if (b <= 3u) {
                Check(dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.WideMtp && dec.DraftWidth == 4u,
                    "W2 K8 Wide-MTP allows B=" + b);
            } else {
                Check(!dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.StandardAr &&
                      (dec.ReasonFlags & K8PlateauTreeGdnService.WmtpReasonBatchOverGate) != 0u,
                    "W2 K8 Wide-MTP blocks B=" + b + " at default cap 3");
            }
        }

        cfg.MaxWideBatch = 4u;
        cfg.ReenableBatch = 3u;
        cfg.NarrowMtpMaxBatch = 5u;
        for (uint b = 1u; b <= 12u; b++) {
            K8PlateauTreeGdnService.WideMtpGateCheck(b, 0.0, false, in cfg, ref dec);
            if (b <= 4u) Check(dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.WideMtp, "W2 K8 alt cap 4 allows B=" + b);
            else if (b == 5u) Check(!dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.NarrowMtp && dec.DraftWidth == 1u, "W2 K8 narrow fallback at B=5");
            else Check(!dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.StandardAr, "W2 K8 alt cap 4 blocks B=" + b);
        }

        cfg.MaxWideBatch = 5u;
        Check(K8PlateauTreeGdnService.WideMtpGateCheck(1u, 0.0, false, in cfg, ref dec) == PtgStatus.ErrRange, "W2 K8 rejects max_wide_batch > 4");
        cfg.MaxWideBatch = 4u;
        Check(K8PlateauTreeGdnService.WideMtpGateCheck(0u, 0.0, false, in cfg, ref dec) == PtgStatus.ErrInvalidArg, "W2 K8 rejects B==0");
        Check(K8PlateauTreeGdnService.WideMtpGateCheck(1u, K8PlateauTreeGdnService.U32ToF32(0x7FC00001u), true, in cfg, ref dec) == PtgStatus.ErrNonFinite &&
              !dec.AllowWideMtp && dec.RecommendedMode == PtgSpecMode.StandardAr,
            "W2 K8 NaN measured speedup fails closed to StandardAr");
        Check(K8PlateauTreeGdnService.WideMtpGateCheck(1u, 0.78, true, in cfg, ref dec) == PtgStatus.Ok &&
              !dec.AllowWideMtp && (dec.ReasonFlags & K8PlateauTreeGdnService.WmtpReasonPerfRegress) != 0u,
            "W2 K8 perf regression 0.78 blocks Wide-MTP");

        cfg.Enabled = false;
        Check(K8PlateauTreeGdnService.WideMtpGateCheck(1u, 0.0, false, in cfg, ref dec) == PtgStatus.Ok &&
              !dec.AllowWideMtp && (dec.ReasonFlags & K8PlateauTreeGdnService.WmtpReasonDisabled) != 0u,
            "W2 K8 disabled gate returns StandardAr");

        // Stateful fast-cut and dwell recovery.
        cfg.Enabled = true;
        cfg.MaxWideBatch = 3u;
        cfg.ReenableBatch = 2u;
        cfg.ReenableDwell = 3u;
        cfg.NarrowMtpMaxBatch = 0u;
        PtgWideMtpGate gate;
        Check(K8PlateauTreeGdnService.WideMtpGateInit(out gate, in cfg) == PtgStatus.Ok, "W2 K8 stateful gate init OK");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 2u, 1.25, true, ref dec) == PtgStatus.Ok && dec.AllowWideMtp, "W2 K8 stateful active at B=2");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 4u, 0.78, true, ref dec) == PtgStatus.Ok && !dec.AllowWideMtp && gate.FastCuts == 1u,
            "W2 K8 stateful immediate 0-lag fast-cut at B=4");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 3u, 1.10, true, ref dec) == PtgStatus.Ok && !dec.AllowWideMtp &&
              (dec.ReasonFlags & K8PlateauTreeGdnService.WmtpReasonHysteresisHold) != 0u,
            "W2 K8 stateful holds inactive at B=3 above reenable_batch=2");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 2u, 1.25, true, ref dec) == PtgStatus.Ok && !dec.AllowWideMtp, "W2 K8 dwell 1/3 holds");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 2u, 1.25, true, ref dec) == PtgStatus.Ok && !dec.AllowWideMtp, "W2 K8 dwell 2/3 holds");
        Check(K8PlateauTreeGdnService.WideMtpGateStep(gate, 2u, 1.25, true, ref dec) == PtgStatus.Ok && dec.AllowWideMtp && gate.Transitions == 2u,
            "W2 K8 dwell 3/3 re-enables Wide-MTP");
    }

    static void CheckTrackW2K8ConfGateHysteresisAndEma()
    {
        PtgConfCfg cfg = K8PlateauTreeGdnService.DefaultConfCfg();
        PtgConfSm sm;
        PtgConfMode mode;
        Check(Math.Abs((double)cfg.EnterLinearThresh - 0.85) < 1e-6, "W2 K8 CONF_GATE default == 0.85");
        Check(K8PlateauTreeGdnService.ConfInit(out sm, in cfg) == PtgStatus.Ok && sm.Mode == PtgConfMode.Tree, "W2 K8 CONF_GATE starts in Tree");

        bool noFlap = true;
        for (int i = 0; i < 40; i++) {
            float c = (i & 1) == 0 ? 0.849f : 0.851f;
            if (K8PlateauTreeGdnService.ConfUpdate(sm, c, out mode) != PtgStatus.Ok || mode != PtgConfMode.Tree) noFlap = false;
        }
        Check(noFlap && sm.Transitions == 0u && sm.ConsecutiveHigh == 1u, "W2 K8 40-step flap around 0.85 causes 0 transitions");

        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.82f, out mode) == PtgStatus.Ok && sm.ConsecutiveHigh == 0u,
            "W2 K8 deadband 0.82 resets high streak");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.85f, out mode) == PtgStatus.Ok && mode == PtgConfMode.Tree, "W2 K8 high 1/2 stays Tree");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.90f, out mode) == PtgStatus.Ok && mode == PtgConfMode.LinearChain && sm.EnterLinearCount == 1u,
            "W2 K8 high 2/2 enters LinearChain");

        bool held = true;
        for (int i = 0; i < 20; i++) {
            float c = (i % 3) == 0 ? 0.79f : ((i % 3) == 1 ? 0.84f : 0.86f);
            if (K8PlateauTreeGdnService.ConfUpdate(sm, c, out mode) != PtgStatus.Ok || mode != PtgConfMode.LinearChain) held = false;
        }
        Check(held && sm.ExitLinearCount == 0u, "W2 K8 deadband oscillation holds LinearChain");

        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.78f, out mode) == PtgStatus.Ok && mode == PtgConfMode.LinearChain, "W2 K8 low 1/3 holds");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.70f, out mode) == PtgStatus.Ok && mode == PtgConfMode.LinearChain, "W2 K8 low 2/3 holds");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.65f, out mode) == PtgStatus.Ok && mode == PtgConfMode.Tree && sm.ExitLinearCount == 1u,
            "W2 K8 low 3/3 exits to Tree");

        // Dwell prevents instant flip-back.
        for (int i = 0; i < 3; i++) {
            Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.99f, out mode) == PtgStatus.Ok && mode == PtgConfMode.Tree, "W2 K8 dwell holds Tree step " + (i + 1));
        }
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.99f, out mode) == PtgStatus.Ok && mode == PtgConfMode.LinearChain, "W2 K8 dwell expiry enters LinearChain");

        // Faults fail closed immediately.
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, K8PlateauTreeGdnService.U32ToF32(0x7FC00001u), out mode) == PtgStatus.ErrNonFinite && mode == PtgConfMode.FailSafeAr,
            "W2 K8 qNaN confidence fails closed to FailSafeAr");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, K8PlateauTreeGdnService.U32ToF32(0x7F800000u), out mode) == PtgStatus.ErrNonFinite && mode == PtgConfMode.FailSafeAr,
            "W2 K8 +Inf confidence fails closed to FailSafeAr");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, K8PlateauTreeGdnService.U32ToF32(0xFF800000u), out mode) == PtgStatus.ErrNonFinite && mode == PtgConfMode.FailSafeAr,
            "W2 K8 -Inf confidence fails closed to FailSafeAr");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 1.05f, out mode) == PtgStatus.ErrRange && mode == PtgConfMode.FailSafeAr,
            "W2 K8 >1 confidence fails closed to FailSafeAr");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, -0.01f, out mode) == PtgStatus.ErrRange && mode == PtgConfMode.FailSafeAr && sm.FaultCount == 5u,
            "W2 K8 <0 confidence fails closed to FailSafeAr (fault_count==5)");

        for (int i = 0; i < 3; i++) {
            Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.90f, out mode) == PtgStatus.Ok && mode == PtgConfMode.FailSafeAr, "W2 K8 recovery dwell " + (i + 1));
        }
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.90f, out mode) == PtgStatus.Ok && mode == PtgConfMode.Tree, "W2 K8 recovers cleanly to Tree");

        // Bad config rejected.
        cfg.ExitLinearThresh = 0.85f;
        Check(K8PlateauTreeGdnService.ConfInit(out sm, in cfg) == PtgStatus.ErrRange, "W2 K8 rejects exit_thresh >= enter_thresh");

        // EMA mode non-poisoning on NaN.
        PtgConfCfg emaCfg = K8PlateauTreeGdnService.DefaultConfCfg();
        emaCfg.EmaAlpha = 0.5f;
        emaCfg.EnterConsecutive = 1u;
        emaCfg.ExitConsecutive = 1u;
        emaCfg.MinDwellSteps = 1u;
        emaCfg.RecoverConsecutive = 1u;
        Check(K8PlateauTreeGdnService.ConfInit(out sm, in emaCfg) == PtgStatus.Ok, "W2 K8 EMA init OK");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.92f, out mode) == PtgStatus.Ok && mode == PtgConfMode.LinearChain, "W2 K8 EMA enters LinearChain");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, K8PlateauTreeGdnService.U32ToF32(0x7FC00001u), out mode) == PtgStatus.ErrNonFinite &&
              mode == PtgConfMode.FailSafeAr && !sm.EmaInitialized,
            "W2 K8 EMA clears initialized flag on NaN");
        Check(K8PlateauTreeGdnService.ConfUpdate(sm, 0.80f, out mode) == PtgStatus.Ok && mode == PtgConfMode.Tree &&
              K8PlateauTreeGdnService.F32IsFinite(sm.EmaConf) && Math.Abs((double)sm.EmaConf - 0.80) < 1e-6,
            "W2 K8 EMA re-seeds cleanly after NaN without poisoning");
    }

    static void CheckTrackW2K8GdnBitExactRollbackAndReplay()
    {
        PtgGdnRing ring;
        Check(K8PlateauTreeGdnService.GdnRingInit(out ring, 4u) == PtgStatus.Ok, "W2 K8 GDN ring init capacity=4 OK");

        var root = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var draftWork = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var restored = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var cleanRef = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var replayed = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        W2FillGdnPattern(root, 0x13579BDFu);

        PtgGdnHandle hRoot;
        Check(K8PlateauTreeGdnService.GdnRingSave(ring, 42u, 7u, 0u, root, out hRoot) == PtgStatus.Ok &&
              hRoot.Generation == 1UL && hRoot.SlotIndex == 0u,
            "W2 K8 GDN save root checkpoint gen=1 slot=0");

        var hdr = default(PtgGdnHdr);
        Check(K8PlateauTreeGdnService.GdnRingRollback(ring, in hRoot, restored, ref hdr) == PtgStatus.Ok &&
              W2FloatBitsEqual(restored, root),
            "W2 K8 GDN 0-ULP bit-exact rollback");
        Check(K8PlateauTreeGdnService.F32ToU32(restored[0]) == 0x80000000u &&
              K8PlateauTreeGdnService.F32ToU32(restored[1]) == 0x00000000u &&
              K8PlateauTreeGdnService.F32ToU32(restored[2]) == 0x00000001u &&
              K8PlateauTreeGdnService.F32ToU32(restored[3]) == 0x80000001u &&
              K8PlateauTreeGdnService.F32ToU32(restored[8]) == 0x7F7FFFFFu &&
              K8PlateauTreeGdnService.F32ToU32(restored[9]) == 0xFF7FFFFFu,
            "W2 K8 GDN preserves -0.0f, +0.0f, subnormals, FLT_MAX, -FLT_MAX bit-exact");
        Check(hdr.SeqPos == 42u && hdr.LayerId == 7u && hdr.PayloadFloats == 257u && hdr.PayloadBytes == 1028u,
            "W2 K8 GDN header metadata matches 257 floats / 1028 B");

        W2FillSentinel(replayed);
        PtgGdnHandle unusedH;
        Check(K8PlateauTreeGdnService.GdnRingReplay(ring, in hRoot, null, 0u, replayed, false, out unusedH) == PtgStatus.Ok &&
              W2FloatBitsEqual(replayed, root),
            "W2 K8 GDN 0-step replay preserves special IEEE-754 bits");

        var ovBuf = (float[])root.Clone();
        var ovStep = new PtgGdnReplayStep { TokenId = 9000u, Decay = 0.99f, WriteBeta = 1.50f, KeyScale = 1.0f, ValueScale = 1.0f };
        Check(K8PlateauTreeGdnService.GdnStepApply(ovBuf, in ovStep) == PtgStatus.ErrNonFinite && W2FloatBitsEqual(ovBuf, root),
            "W2 K8 GDN FLT_MAX overflow step fails closed atomically");

        root[8] = 12345.5f;
        root[9] = -6789.25f;
        Check(K8PlateauTreeGdnService.GdnRingSave(ring, 42u, 7u, 0u, root, out hRoot) == PtgStatus.Ok, "W2 K8 GDN save bounded root");

        Array.Copy(root, draftWork, root.Length);
        for (uint t = 0u; t < 3u; t++) {
            var rej = new PtgGdnReplayStep { TokenId = 9000u + t, Decay = 0.80f, WriteBeta = 0.75f, KeyScale = 0.50f, ValueScale = 1.25f };
            Check(K8PlateauTreeGdnService.GdnStepApply(draftWork, in rej) == PtgStatus.Ok, "W2 K8 GDN draft step " + t);
        }
        Check(!W2FloatBitsEqual(draftWork, root), "W2 K8 GDN draft path diverges from root");

        var accepted = new PtgGdnReplayStep[6];
        Array.Copy(root, cleanRef, root.Length);
        for (uint t = 0u; t < 6u; t++) {
            accepted[t] = new PtgGdnReplayStep {
                TokenId = 1234u + t * 17u,
                Decay = 0.92f - (float)t * 0.03f,
                WriteBeta = 0.35f + (float)t * 0.05f,
                KeyScale = 0.25f,
                ValueScale = 0.50f
            };
            Check(K8PlateauTreeGdnService.GdnStepApply(cleanRef, in accepted[t]) == PtgStatus.Ok, "W2 K8 GDN clean ref step " + t);
        }

        W2FillSentinel(replayed);
        PtgGdnHandle hAfter;
        Check(K8PlateauTreeGdnService.GdnRingReplay(ring, in hRoot, accepted, 6u, replayed, true, out hAfter) == PtgStatus.Ok &&
              W2FloatBitsEqual(replayed, cleanRef) &&
              hAfter.Generation == 3UL && hAfter.SlotIndex == 2u && hAfter.SeqPos == 48u && hAfter.LayerId == 7u,
            "W2 K8 GDN 6-step replay matches clean sequential path bit-exact");

        W2FillSentinel(restored);
        Check(K8PlateauTreeGdnService.GdnRingRollback(ring, in hAfter, restored, ref hdr) == PtgStatus.Ok &&
              W2FloatBitsEqual(restored, cleanRef) &&
              (hdr.Flags & K8PlateauTreeGdnService.GdnFlagReplayDerived) != 0u,
            "W2 K8 GDN replay-derived checkpoint rolls back bit-exact");
    }

    static void CheckTrackW2K8GdnFailClosedSentinelProtection()
    {
        PtgGdnRing ring;
        Check(K8PlateauTreeGdnService.GdnRingInit(out ring, 2u) == PtgStatus.Ok, "W2 K8 GDN fail-closed ring init OK");
        var root = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var other = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var dst = new float[K8PlateauTreeGdnService.GdnRecordFloats];
        var frame = new byte[K8PlateauTreeGdnService.GdnFrameBytes];
        var hdr = default(PtgGdnHdr);
        W2FillGdnPattern(root, 0x2468ACE0u);
        W2FillGdnPattern(other, 0x0F1E2D3Cu);

        PtgGdnHandle h0;
        Check(K8PlateauTreeGdnService.GdnRingSave(ring, 10u, 3u, 0u, root, out h0) == PtgStatus.Ok, "W2 K8 save h0 OK");

        // 1. Payload single-bit flip -> ErrBadCrc32c.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        frame[K8PlateauTreeGdnService.GdnHeaderBytes + 123] ^= 0x01;
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadCrc32c && W2IsAllSentinel(dst),
            "W2 K8 payload single-bit flip rejected with sentinel intact");

        // 2. CRC recomputed, stale FNV -> ErrBadFnv64.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        frame[K8PlateauTreeGdnService.GdnHeaderBytes + 17] ^= 0x80;
        W2PutLe32(frame, 44, K8PlateauTreeGdnService.Crc32c(frame, 64, 1028));
        W2RecomputeHdrCrc(frame);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadFnv64 && W2IsAllSentinel(dst),
            "W2 K8 stale FNV-1a64 rejected with sentinel intact");

        // 3. Bad magic.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        frame[0] ^= 0xFF;
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadMagic && W2IsAllSentinel(dst),
            "W2 K8 bad magic rejected with sentinel intact");

        // 4. Bad version.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        W2PutLe32(frame, 4, 99u);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadVersion && W2IsAllSentinel(dst),
            "W2 K8 bad version rejected with sentinel intact");

        // 5. Header CRC mismatch.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        frame[8] ^= 0x01;
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadHdrCrc && W2IsAllSentinel(dst),
            "W2 K8 header CRC mismatch rejected with sentinel intact");

        // 6. Reserved != 0 and missing COMMITTED flag.
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        W2PutLe32(frame, 40, 1u);
        W2RecomputeHdrCrc(frame);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadHeader && W2IsAllSentinel(dst),
            "W2 K8 reserved != 0 rejected with sentinel intact");

        Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
        W2PutLe32(frame, 36, K8PlateauTreeGdnService.GdnFlagCheckpoint);
        W2RecomputeHdrCrc(frame);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadHeader && W2IsAllSentinel(dst),
            "W2 K8 missing COMMITTED flag rejected with sentinel intact");

        // 7. Truncated and overlong frames.
        int[] truncLens = { 0, 1, 63, 64, 1091 };
        for (int k = 0; k < truncLens.Length; k++) {
            W2FillSentinel(dst);
            Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(ring.Slots[0].Frame, truncLens[k], h0, true, 0u, dst, ref hdr) == PtgStatus.ErrTruncated && W2IsAllSentinel(dst),
                "W2 K8 truncated len=" + truncLens[k] + " rejected with sentinel intact");
        }
        var extraFrame = new byte[1096];
        Buffer.BlockCopy(ring.Slots[0].Frame, 0, extraFrame, 0, 1092);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(extraFrame, extraFrame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrBadHeader && W2IsAllSentinel(dst),
            "W2 K8 overlong 1096 B frame rejected with sentinel intact");

        // 8. Injected qNaN, sNaN, +Inf, -Inf with ALL 3 checksums validly recomputed!
        uint[] badBits = { 0x7FC00001u, 0x7F800001u, 0x7F800000u, 0xFF800000u };
        for (int k = 0; k < badBits.Length; k++) {
            Buffer.BlockCopy(ring.Slots[0].Frame, 0, frame, 0, frame.Length);
            W2PutLe32(frame, 64 + 256 * 4, badBits[k]);
            W2PutLe32(frame, 44, K8PlateauTreeGdnService.Crc32c(frame, 64, 1028));
            W2PutLe64(frame, 48, K8PlateauTreeGdnService.Fnv1a64(frame, 64, 1028));
            W2RecomputeHdrCrc(frame);
            W2FillSentinel(dst);
            Check(K8PlateauTreeGdnService.GdnFrameVerifyAndLoad(frame, frame.Length, h0, true, 0u, dst, ref hdr) == PtgStatus.ErrNonFinite && W2IsAllSentinel(dst),
                "W2 K8 checksum-valid non-finite bits=0x" + badBits[k].ToString("X8") + " rejected with sentinel intact");
        }

        // 9. Wraparound ABA mismatch & cross-slot swap.
        PtgGdnHandle h1 = default(PtgGdnHandle);
        PtgGdnHandle h2 = default(PtgGdnHandle);
        PtgStatus st1 = K8PlateauTreeGdnService.GdnRingSave(ring, 11u, 3u, 0u, other, out h1);
        PtgStatus st2 = K8PlateauTreeGdnService.GdnRingSave(ring, 12u, 3u, 0u, other, out h2);
        Check(st1 == PtgStatus.Ok && st2 == PtgStatus.Ok &&
              h2.SlotIndex == 0u && h2.Generation == 3UL,
            "W2 K8 wraparound advances slot 0 to gen 3");
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnRingRollback(ring, in h0, dst, ref hdr) == PtgStatus.ErrAbaMismatch && W2IsAllSentinel(dst),
            "W2 K8 stale wraparound handle rejected with ABA mismatch");

        Buffer.BlockCopy(ring.Slots[1].Frame, 0, ring.Slots[0].Frame, 0, 1092);
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnRingRollback(ring, in h2, dst, ref hdr) == PtgStatus.ErrAbaMismatch && W2IsAllSentinel(dst),
            "W2 K8 cross-slot copy swap rejected with ABA mismatch");

        // 10. Save-time NaN rejected without advancing cursor/generation.
        other[128] = K8PlateauTreeGdnService.U32ToF32(0x7FC00005u);
        ulong genBefore = ring.NextGeneration;
        uint curBefore = ring.WriteCursor;
        PtgGdnHandle hBad;
        Check(K8PlateauTreeGdnService.GdnRingSave(ring, 13u, 3u, 0u, other, out hBad) == PtgStatus.ErrNonFinite &&
              ring.NextGeneration == genBefore && ring.WriteCursor == curBefore,
            "W2 K8 save-time NaN leaves ring generation & cursor intact");

        // 11. Failing step inside replay leaves dst & ring untouched.
        var badSteps = new[] {
            new PtgGdnReplayStep { TokenId = 77u, Decay = 0.9f, WriteBeta = 0.5f, KeyScale = 0.2f, ValueScale = 0.3f },
            new PtgGdnReplayStep { TokenId = 78u, Decay = K8PlateauTreeGdnService.U32ToF32(0x7FC00001u), WriteBeta = 0.5f, KeyScale = 0.2f, ValueScale = 0.3f }
        };
        genBefore = ring.NextGeneration;
        W2FillSentinel(dst);
        Check(K8PlateauTreeGdnService.GdnRingReplay(ring, in h1, badSteps, 2u, dst, true, out hBad) == PtgStatus.ErrNonFinite &&
              W2IsAllSentinel(dst) && ring.NextGeneration == genBefore,
            "W2 K8 failing multi-step replay leaves destination sentinel & ring intact");

        // 12. Generation exhaustion fails closed.
        ring.NextGeneration = ulong.MaxValue;
        other[128] = 1.0f;
        Check(K8PlateauTreeGdnService.GdnRingSave(ring, 14u, 3u, 0u, other, out hBad) == PtgStatus.ErrGenExhausted,
            "W2 K8 generation exhaustion (UINT64_MAX) fails closed");
    }

    // =========================================================================
    // ArcaneWorkbenchServices Unified Facade Integration + Dispose() Guards
    // =========================================================================

    static void CheckTrackW2WorkbenchFacadeIntegration()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-w2-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            var svc = new ArcaneWorkbenchServices(tempRoot);

            H8PeerSpec p32 = W2Peer("lan_b70_32g", 30.0, 608.0, 183.5, "192.168.10.10", 0.45, fpPres: W2FpA, fpPin: W2FpA);
            H8PeerSpec p16 = W2Peer("lan_rx9060_16g", 15.0, 320.0, 96.0, "192.168.10.11", 0.55, fpPres: W2FpB, fpPin: W2FpB);
            var m70 = new H8ModelSpec {
                ModelId = "llama3-70b-q4",
                NumLayers = 80,
                HiddenDim = 8192,
                PerLayerWeightGib = 0.50,
                EmbedGib = 0.45,
                LmHeadGib = 0.50,
                KvPerTokenPerLayerBytes = 4096.0,
                TargetCtxTokens = 4096
            };
            var t0 = new H8TrustPolicy { TrustTier = H8TrustTier.Tier0PinnedLan };

            H8LanWaterfillPlanResult planRes = svc.PlanLanPipelineWaterfill(new[] { p32, p16 }, m70, t0);
            Check(planRes.Succeeded && planRes.Plan != null && W2IntSeqEqual(planRes.Plan.DpOptimalCounts, 53, 27) &&
                  !planRes.RedactedDiagnostic.ToLowerInvariant().Contains("a1a1a1a1"),
                "W2 facade PlanLanPipelineWaterfill succeeds with zero raw FP leak");

            // Secret redaction in diagnostic/error messages.
            var badModel = new H8ModelSpec {
                ModelId = "sk-proj-1234567890abcdef1234567890abcdef",
                NumLayers = 80,
                HiddenDim = 8192,
                PerLayerWeightGib = 0.50
            };
            H8LanWaterfillPlanResult redRes = svc.PlanLanPipelineWaterfill(
                new[] { W2Peer("p1", 10.0, 500.0, 100.0, rttMs: 10.0) },
                badModel,
                new H8TrustPolicy { TrustTier = H8TrustTier.Tier0PinnedLan });
            Check(!redRes.Succeeded && redRes.ErrorCode == "wan_rtt_rejected" &&
                  !redRes.RedactedDiagnostic.Contains("sk-proj-"),
                "W2 facade PlanLanPipelineWaterfill fails closed on RTT>=5ms and redacts diagnostics");

            // EvaluateLanTrustTier happy & reject.
            H8TrustEvaluationResult trustT0 = svc.EvaluateLanTrustTier(new[] { p32, p16 }, m70, t0);
            Check(trustT0.Accepted && trustT0.RequestedTier == H8TrustTier.Tier0PinnedLan && trustT0.EffectivePeerTiers.Length == 2,
                "W2 facade EvaluateLanTrustTier accepts valid Tier 0 LAN");

            H8TrustEvaluationResult trustT2Bad = svc.EvaluateLanTrustTier(
                new[] { W2Peer("p1", 30.0, 608.0, 180.0, useDefaultFpA: false) },
                m70,
                new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = 2 });
            Check(!trustT2Bad.Accepted && trustT2Bad.ErrorCode == "usplit_k_too_small",
                "W2 facade EvaluateLanTrustTier rejects Tier 2 k < 4");

            H8TrustEvaluationResult trustT2Ok = svc.EvaluateLanTrustTier(
                new[] { W2Peer("p1", 30.0, 608.0, 180.0, useDefaultFpA: false) },
                m70,
                new H8TrustPolicy { TrustTier = H8TrustTier.Tier2USplitSwarm, USplitK = 4, LocalClientVramGib = 8.0 });
            Check(trustT2Ok.Accepted && trustT2Ok.LocalUSplit != null &&
                  trustT2Ok.Warnings.Contains(H8LanPpWaterfillService.Tier2InversionWarning),
                "W2 facade EvaluateLanTrustTier accepts Tier 2 k=4 with verbatim inversion warning");

            // EvaluatePlateauTreeGdn combined happy path.
            PtgGdnRing ring;
            K8PlateauTreeGdnService.GdnRingInit(out ring, 4u);
            var root = new float[K8PlateauTreeGdnService.GdnRecordFloats];
            W2FillGdnPattern(root, 0xCAFEBABEu);
            root[8] = 100.0f; root[9] = -50.0f;
            PtgGdnHandle hRoot;
            K8PlateauTreeGdnService.GdnRingSave(ring, 5u, 1u, 0u, root, out hRoot);

            var nodes = new[] {
                W2MakeNode(-1, 10u, 0, 1.0f, 1.0f, 8, 0, 1),
                W2MakeNode(0, 11u, 1, 0.55f, 0.55f, 8, 0, 1),
                W2MakeNode(0, 12u, 1, 0.40f, 0.40f, 8, 0, 1)
            };
            var k8Req = new K8PlateauTreeGdnRequest {
                TreeNodes = nodes,
                TreeConfig = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(8u),
                EvaluateWideMtp = true,
                BatchSize = 2u,
                EvaluateConfidence = true,
                DraftConfidence = 0.80f,
                GdnRing = ring,
                GdnRootHandle = hRoot,
                GdnReplaySteps = new[] {
                    new PtgGdnReplayStep { TokenId = 42u, Decay = 0.9f, WriteBeta = 0.5f, KeyScale = 0.2f, ValueScale = 0.3f }
                },
                GdnPersistReplayCheckpoint = true
            };
            K8PlateauTreeGdnEvaluation k8Eval = svc.EvaluatePlateauTreeGdn(k8Req);
            Check(k8Eval.Succeeded && k8Eval.OverallStatus == PtgStatus.Ok &&
                  k8Eval.TreeEvaluated && k8Eval.TreeResult.ModeSelected == PtgTreeMode.Tree &&
                  k8Eval.WideMtpEvaluated && k8Eval.WideMtpDecision.AllowWideMtp &&
                  k8Eval.ConfEvaluated && k8Eval.ConfMode == PtgConfMode.Tree &&
                  k8Eval.GdnEvaluated && k8Eval.GdnNewHandle.HasValue && k8Eval.GdnState257.Length == 257,
                "W2 facade EvaluatePlateauTreeGdn orchestrates all 4 K8 subsystems");
            string k8Json = Json.Write(k8Eval.ToPublicJsonObject());
            Check(k8Json.Contains("\"succeeded\":true") && k8Json.Contains("\"tree_mode\":\"Tree\""),
                "W2 facade EvaluatePlateauTreeGdn JSON summary valid");

            // Fail-closed cyclic tree through facade.
            var cycNodes = new[] {
                W2MakeNode(-1, 1u, 0, 1.0f, 1.0f, 4, 0, 1),
                W2MakeNode(1, 2u, 1, 0.5f, 0.5f, 4, 0, 1)
            };
            K8PlateauTreeGdnEvaluation cycEval = svc.EvaluatePlateauTreeGdn(new K8PlateauTreeGdnRequest {
                TreeNodes = cycNodes,
                TreeConfig = K8PlateauTreeGdnService.DefaultQwen4TreeCfg(8u)
            });
            Check(!cycEval.Succeeded && cycEval.OverallStatus == PtgStatus.ErrTreeCycle,
                "W2 facade EvaluatePlateauTreeGdn fails closed on cyclic tree");

            // Dispose() guards across all 3 new facade methods.
            svc.Dispose();
            bool disposedAll = true;
            try { svc.PlanLanPipelineWaterfill(new[] { p32, p16 }, m70, t0); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.EvaluateLanTrustTier(new[] { p32, p16 }, m70, t0); disposedAll = false; } catch (ObjectDisposedException) { }
            try { svc.EvaluatePlateauTreeGdn(k8Req); disposedAll = false; } catch (ObjectDisposedException) { }
            Check(disposedAll, "W2 facade ThrowIfDisposed guards all 3 new W2 methods");
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
