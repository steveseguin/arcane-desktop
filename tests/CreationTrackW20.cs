using ArcaneDesktop;
using System;
using System.Collections.Generic;

internal static partial class Smoke
{
    static void CheckTrackW20Backend()
    {
        CheckW20Issue925PalChunkingGoldenParity();
        CheckW20Issue928LoomKvWireBreakevenGoldenParity();
        CheckW20Issue931Qwen4KoDFlash2GoldenParity();
        CheckW20Issue932NemochonkMtpRescueGoldenParity();
        CheckW20EdgeCasesNaNInfOverflow();
        CheckW20DenseK1AndKeepL0FailClosedPolicy();
        CheckW20M8M9NativeLoopGateAndTextHygiene();
    }

    static bool W20Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static bool W20Close(double actual, double expected, double tol)
    {
        if (double.IsNaN(actual) || double.IsInfinity(actual)) return false;
        return Math.Abs(actual - expected) <= tol;
    }

    static bool W20LongSeqEqual(long[] a, long[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    static bool W20IntSeqEqual(int[] a, int[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    // =========================================================================
    // 1. Issue #925 Golden Vectors (verified via python -B on reference script)
    // =========================================================================

    static void CheckW20Issue925PalChunkingGoldenParity()
    {
        Check(W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(4, 4096, 4) == 65536L &&
              W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(6, 4096, 4) == 98304L &&
              W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(8, 4096, 4) == 131072L,
              "W20 #925: exact FP32 d4096 activation sizes for M4/M6/M8");

        var chunksUnaligned = W20Wave15OraclesAndKeepL0Service.PlanChunks(65539L, 65536L, 4L);
        Check(chunksUnaligned.Count == 2 &&
              chunksUnaligned[0].Offset == 0L && chunksUnaligned[0].Length == 65536L &&
              chunksUnaligned[1].Offset == 65536L && chunksUnaligned[1].Length == 3L,
              "W20 #925: unaligned tail split matches Python oracle");

        // Exact M6 dry-run deterministic byte pattern & SHA-256 from Python oracle.
        var payload = new byte[98304];
        for (int i = 0; i < payload.Length; i++) {
            payload[i] = (byte)(((i & 0xFF) * 37 + 13) & 0xFF);
        }
        PalByteExactSplitResult dry = W20Wave15OraclesAndKeepL0Service.VerifyByteExactSplit(payload, 65536L, 4L);
        Check(dry.ByteExact &&
              dry.ChunkCount == 2 &&
              W20LongSeqEqual(dry.ChunkLengths, new[] { 65536L, 32768L }) &&
              dry.Sha256Orig == "f244be9cc1f37daaf28cda7c4ca3ec20276eedf291841aa96a412ac131623997" &&
              dry.Sha256Orig == dry.Sha256Reassembled &&
              dry.MeasuredSplitUs == "N/A" &&
              dry.SiliconStatus == "N/A",
              "W20 #925: M6 dry-run byte-exact SHA-256 matches Python oracle");

        // Screening table golden vectors at extra=0.0 us.
        PalArithmeticScreeningTable t0 = W20Wave15OraclesAndKeepL0Service.BuildArithmeticScreeningTable(null, 65536L, 0.0);
        Check(t0.Rows.Length == 7 && t0.WaveUIdleAgeControls.Length == 8,
              "W20 #925: screening table shape & 8 Wave U controls");

        long[] expectedBytes = { 32768L, 65536L, 69632L, 98304L, 131072L, 262144L, 524288L };
        double[] expectedWhole = { 37.3, 60.0, 159.3, 176.2, 197.1, 284.7, 416.4 };
        double[] expectedSum0 = { 37.3, 60.0, 70.0, 97.3, 120.0, 240.0, 480.0 };
        double[] expectedDelta0 = { 0.0, 0.0, -56.06, -44.78, -39.12, -15.7, 15.27 };
        double?[] expectedBe = { null, null, 89.3, 78.9, 77.1, 14.9, -9.0857 };

        for (int i = 0; i < expectedBytes.Length; i++) {
            PalArithmeticScreeningRow r = t0.Rows[i];
            bool beOk = !expectedBe[i].HasValue
                ? !r.BreakEvenExtraEnqueueUs.HasValue
                : (r.BreakEvenExtraEnqueueUs.HasValue && W20Close(r.BreakEvenExtraEnqueueUs.Value, expectedBe[i].Value, 1e-6));
            Check(r.Bytes == expectedBytes[i] &&
                  r.WholeWaveSHotUs.HasValue && W20Close(r.WholeWaveSHotUs.Value, expectedWhole[i], 1e-6) &&
                  r.ArithmeticSumUs.HasValue && W20Close(r.ArithmeticSumUs.Value, expectedSum0[i], 1e-6) &&
                  r.ArithmeticDeltaPct.HasValue && W20Close(r.ArithmeticDeltaPct.Value, expectedDelta0[i], 1e-6) &&
                  beOk &&
                  r.Tag == "ARITHMETIC_SCREEN_ONLY_NOT_MEASURED" &&
                  r.MeasuredSplitUs == "N/A",
                  "W20 #925: extra=0.0 golden row bytes=" + expectedBytes[i]);
        }

        // Screening table golden vectors at extra=2.5 us.
        double[] expectedSum25 = { 72.5, 99.8, 122.5, 247.5, 497.5 };
        double[] expectedDelta25 = { -54.49, -43.36, -37.85, -13.07, 19.48 };
        long[] sizes25 = { 69632L, 98304L, 131072L, 262144L, 524288L };
        for (int i = 0; i < sizes25.Length; i++) {
            PalArithmeticScreeningRow r = W20Wave15OraclesAndKeepL0Service.ComputeArithmeticScreeningRow(sizes25[i], 65536L, 2.5);
            Check(r.ArithmeticSumUs.HasValue && W20Close(r.ArithmeticSumUs.Value, expectedSum25[i], 1e-6) &&
                  r.ArithmeticDeltaPct.HasValue && W20Close(r.ArithmeticDeltaPct.Value, expectedDelta25[i], 1e-6),
                  "W20 #925: extra=2.5 golden row bytes=" + sizes25[i]);
        }

        // Incomplete input returns missing chunk size cleanly.
        PalArithmeticScreeningRow missingRow = W20Wave15OraclesAndKeepL0Service.ComputeArithmeticScreeningRow(100000L, 65536L, 0.0);
        Check(missingRow.Tag == "ARITHMETIC_SCREEN_ONLY_INCOMPLETE_INPUT" &&
              !missingRow.ArithmeticSumUs.HasValue &&
              W20LongSeqEqual(missingRow.MissingChunkSizes, new[] { 34464L }),
              "W20 #925: missing Wave S chunk size handled cleanly");

        // ABBA/BAAB schedule invariants.
        PalAbbaPlan plan = W20Wave15OraclesAndKeepL0Service.BuildAbbaBaabPlan(new[] { 98304L }, new[] { 0, 1, 5, 20 }, 65536L, 2, "s0_b70_pin");
        Check(plan.TotalTrials == 32 &&
              !plan.DefaultChanged &&
              plan.WholeWriteFallbackRetained &&
              plan.Schedule[0].Arm == "whole" &&
              plan.Schedule[1].Arm == "chunked" &&
              plan.Schedule[4].Arm == "chunked" &&
              plan.Schedule[0].MeasuredWallP50Us == "N/A",
              "W20 #925: ABBA/BAAB deterministic plan invariants");

        // Gate evaluation golden vectors.
        var w = new PalGateArmStats { Owner = "s0_b70_pin", IdleMs = 0, Bytes = 98304L, WallP50Us = 176.2, WallP95Us = 270.8, WallP99Us = 337.8, ByteExact = true };
        var c = new PalGateArmStats { Owner = "s0_b70_pin", IdleMs = 0, Bytes = 98304L, WallP50Us = 97.3, WallP95Us = 250.0, WallP99Us = 300.0, ByteExact = true };
        PalGateResult gPass = W20Wave15OraclesAndKeepL0Service.EvaluatePalGate(w, c);
        Check(gPass.Verdict == "CANDIDATE_STAGE_FORWARD_TEST" &&
              W20Close(gPass.P50GainPct.Value, 44.78, 1e-6) &&
              W20Close(gPass.P95RegressionPct.Value, -7.68, 1e-6) &&
              W20Close(gPass.P99RegressionPct.Value, -11.19, 1e-6),
              "W20 #925: gate pass golden deltas match Python oracle");

        var cBadTail = new PalGateArmStats { Owner = "s0_b70_pin", IdleMs = 0, Bytes = 98304L, WallP50Us = 97.3, WallP95Us = 250.0, WallP99Us = 340.0, ByteExact = true };
        var cBadIdle = new PalGateArmStats { Owner = "s0_b70_pin", IdleMs = 20, Bytes = 98304L, WallP50Us = 97.3, WallP95Us = 250.0, WallP99Us = 300.0, ByteExact = true };
        var cBadBytes = new PalGateArmStats { Owner = "s0_b70_pin", IdleMs = 0, Bytes = 98304L, WallP50Us = 97.3, WallP95Us = 250.0, WallP99Us = 300.0, ByteExact = false };
        Check(W20Wave15OraclesAndKeepL0Service.EvaluatePalGate(w, cBadTail).Verdict == "STOP_KEEP_WHOLE_WRITE" &&
              W20Wave15OraclesAndKeepL0Service.EvaluatePalGate(w, cBadIdle).Verdict == "STOP_KEEP_WHOLE_WRITE" &&
              W20Wave15OraclesAndKeepL0Service.EvaluatePalGate(w, cBadBytes).Verdict == "STOP_KEEP_WHOLE_WRITE",
              "W20 #925: gate fail-closed on tail regression, idle mismatch, and byte mismatch");
    }

    // =========================================================================
    // 2. Issue #928 Golden Vectors (verified via python -B on reference script)
    // =========================================================================

    static void CheckW20Issue928LoomKvWireBreakevenGoldenParity()
    {
        LoomKvReceiptReport rep = W20Wave15OraclesAndKeepL0Service.BuildLoomKvReceiptReport(24.0);
        Check(rep.Entries.Count == 4 && rep.CompactWireSiliconStatus == "N/A",
              "W20 #928: report contains all 4 measured receipts and marks compact wire N/A");

        LoomKvReceiptReportEntry w10_128 = rep.Entries["wave10_128x128"];
        Check(w10_128.PaddedSlotCheck.PaddedTotalBytes == 75608064L &&
              W20Close(w10_128.PaddedSlotCheck.PaddedVsRawRatio, 1.001465, 1e-6) &&
              w10_128.CompactWithU64Offsets.LogicalPackedBytesCeil == 66603870L &&
              w10_128.CompactWithU64Offsets.OffsetTableBytes == 18440L &&
              w10_128.CompactWithU64Offsets.CompactWireBytes == 66622310L &&
              W20Close(w10_128.CompactWithU64Offsets.EffectiveWireRatio, 0.882444, 1e-6) &&
              W20Close(w10_128.ModelOneWay.SerializedCompressedMsPerRawGb, 163.477533198508, 1e-6) &&
              W20Close(w10_128.ModelOneWay.SerializedRawMsPerRawGb, 41.666666666667, 1e-6) &&
              W20Close(w10_128.ModelOneWay.BreakEvenLinkGbps.Value, 0.929614455626, 1e-6) &&
              W20Close(w10_128.ModelOneWay.IdealPipeEffectiveRawGbps, 10.89, 1e-6) &&
              W20Close(w10_128.ModelOneWay.IdealPipeDeltaVsRawLinkPct, -54.625, 1e-6) &&
              w10_128.ModelOneWay.IdealPipeBottleneckStage == "decode" &&
              W20Close(w10_128.ModelEvictPlusRestore2Trip.SerializedCompressedMsPerRawGb, 200.235866531841, 1e-6) &&
              W20Close(w10_128.ModelEvictPlusRestore2Trip.BreakEvenLinkGbps.Value, 1.859228911252, 1e-6) &&
              w10_128.ModelPaddedSlotOneWay.BreakEvenStatus == "NO_BREAK_EVEN_RATIO_GE_1" &&
              w10_128.ModelPaddedSlotOneWay.IdealPipeStatus == "WORSE_THAN_RAW_WIRE_EXPANSION",
              "W20 #928: wave10_128x128 golden parity <= 1e-6");

        LoomKvReceiptReportEntry w10_512 = rep.Entries["wave10_512x128"];
        Check(w10_512.PaddedSlotCheck.PaddedTotalBytes == 75525120L &&
              W20Close(w10_512.PaddedSlotCheck.PaddedVsRawRatio, 1.000366, 1e-6) &&
              w10_512.CompactWithU64Offsets.CompactWireBytes == 66563188L &&
              W20Close(w10_512.ModelOneWay.SerializedCompressedMsPerRawGb, 267.892773100728, 1e-6) &&
              W20Close(w10_512.ModelOneWay.BreakEvenLinkGbps.Value, 0.512200583801, 1e-6) &&
              W20Close(w10_512.ModelOneWay.IdealPipeEffectiveRawGbps, 5.57, 1e-6) &&
              W20Close(w10_512.ModelEvictPlusRestore2Trip.BreakEvenLinkGbps.Value, 1.024401167602, 1e-6),
              "W20 #928: wave10_512x128 golden parity <= 1e-6");

        LoomKvReceiptReportEntry w11_128 = rep.Entries["wave11_128x128"];
        Check(w11_128.PaddedSlotCheck.PaddedTotalBytes == 75755520L &&
              W20Close(w11_128.PaddedSlotCheck.PaddedVsRawRatio, 1.003418, 1e-6) &&
              w11_128.CompactWithU64Offsets.LogicalPackedBytesCeil == 66822813L &&
              w11_128.CompactWithU64Offsets.OffsetTableBytes == 18440L &&
              w11_128.CompactWithU64Offsets.CompactWireBytes == 66841253L &&
              W20Close(w11_128.CompactWithU64Offsets.EffectiveWireRatio, 0.885344, 1e-6) &&
              W20Close(w11_128.ModelOneWay.SerializedCompressedMsPerRawGb, 73.840213894776, 1e-6) &&
              W20Close(w11_128.ModelOneWay.BreakEvenLinkGbps.Value, 3.108678152188, 1e-6) &&
              W20Close(w11_128.ModelOneWay.IdealPipeEffectiveRawGbps, 27.115580160434, 1e-6) &&
              W20Close(w11_128.ModelOneWay.IdealPipeDeltaVsRawLinkPct, 12.981584001808, 1e-6) &&
              w11_128.ModelOneWay.IdealPipeBottleneckStage == "wire" &&
              w11_128.ModelOneWay.IdealPipeStatus == "WIRE_BOUND_IDEAL_GAIN" &&
              W20Close(w11_128.ModelEvictPlusRestore2Trip.BreakEvenLinkGbps.Value, 6.217356304375, 1e-6),
              "W20 #928: wave11_128x128 golden parity <= 1e-6");

        LoomKvReceiptReportEntry w11_512 = rep.Entries["wave11_512x128"];
        Check(w11_512.PaddedSlotCheck.PaddedTotalBytes == 75561984L &&
              W20Close(w11_512.PaddedSlotCheck.PaddedVsRawRatio, 1.000854, 1e-6) &&
              w11_512.CompactWithU64Offsets.CompactWireBytes == 66616036L &&
              W20Close(w11_512.ModelOneWay.SerializedCompressedMsPerRawGb, 78.892691277412, 1e-6) &&
              W20Close(w11_512.ModelOneWay.BreakEvenLinkGbps.Value, 2.793720997491, 1e-6) &&
              W20Close(w11_512.ModelOneWay.IdealPipeEffectiveRawGbps, 27.201632097926, 1e-6) &&
              W20Close(w11_512.ModelOneWay.IdealPipeDeltaVsRawLinkPct, 13.340133741358, 1e-6) &&
              w11_512.ModelOneWay.IdealPipeBottleneckStage == "wire" &&
              W20Close(w11_512.ModelEvictPlusRestore2Trip.BreakEvenLinkGbps.Value, 5.587441994981, 1e-6),
              "W20 #928: wave11_512x128 golden parity <= 1e-6");

        // Round-trip + overhead + compact golden vector.
        LoomKvTransitModelResult rt = W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(62.93, 47.46, 0.8851, 24.0, 5.0, 10.0, 2, 2, 2);
        Check(W20Close(rt.SerializedCompressedMsPerRawGb, 162.680427789551, 1e-6) &&
              W20Close(rt.SerializedRawMsPerRawGb, 83.333333333333, 1e-6) &&
              W20Close(rt.BreakEvenLinkGbps.Value, 2.584284607839, 1e-6) &&
              W20Close(rt.IdealPipeEffectiveRawGbps, 27.115580160434, 1e-6) &&
              rt.IdealPipeBottleneckStage == "wire",
              "W20 #928: round-trip with overhead and compaction golden parity");

        // Exact break-even identity at link == bw_be, ratio == 1.0, and compaction bottleneck.
        LoomKvTransitModelResult r1 = W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(62.93, 47.46, 1.0, 24.0);
        Check(!r1.BreakEvenLinkGbps.HasValue && r1.BreakEvenStatus == "NO_BREAK_EVEN_RATIO_GE_1" && !r1.SerializedBeatsRaw,
              "W20 #928: ratio=1.0 never breaks even");

        LoomKvTransitModelResult atBe = W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(
            62.93, 47.46, 0.8851, w11_128.ModelOneWay.BreakEvenLinkGbps.Value);
        Check(W20Close(atBe.SerializedCompressedMsPerRawGb, atBe.SerializedRawMsPerRawGb, 1e-9),
              "W20 #928: exact break-even identity serialized == raw");

        LoomKvTransitModelResult cmpBound = W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(62.93, 47.46, 0.8851, 24.0, 0.0, 50.0);
        Check(cmpBound.IdealPipeBottleneckStage == "compact" && cmpBound.IdealPipeStatus == "CODEC_OR_COMPACT_BOUND",
              "W20 #928: compaction bottleneck flips pipeline status");
    }

    // =========================================================================
    // 3. Issue #931 Golden Vectors (verified via python -B on reference script)
    // =========================================================================

    static Qwen4RunMetrics W20MakeRun(double mix = 100.0, double en = 100.0, double p95 = 20.0, string hash = "deadbeef", int gpuFaults = 0)
    {
        return new Qwen4RunMetrics {
            TargetHash = hash,
            KvMode = "f16_lossless",
            Slots = 1,
            CommittedIdsExactVsOracle = true,
            ToolArgsExact = true,
            EditTestsPass = true,
            EdgeChecksPass = true,
            SeededSamplingOk = true,
            DriftCount = 0,
            SpillCount = 0,
            GpuFaultCount = gpuFaults,
            VramReserveViolated = false,
            IntendedMixJobsPerMin = mix,
            EnglishJobsPerMin = en,
            P95GapMs = p95
        };
    }

    static void CheckW20Issue931Qwen4KoDFlash2GoldenParity()
    {
        Qwen4MetadataSummary snap = W20Wave15OraclesAndKeepL0Service.BuildQwen4MetadataSummary();
        Qwen4DrafterMetadata ko = snap.Drafters["ko_dflash2"];
        Qwen4DrafterMetadata ra = snap.Drafters["radixark"];
        Check(ko.LicenseSpdx == "apache-2.0" &&
              ra.LicenseSpdx == "apache-2.0" &&
              ko.ModelSafetensorsBytes == 790326352L &&
              ra.ModelSafetensorsBytes == 790326352L &&
              ko.ModelSafetensorsSha256 != ra.ModelSafetensorsSha256 &&
              ko.NativeB70Status == "N/A" &&
              !ko.WeightsFetched &&
              !snap.ExternalClaimsComparableToB70 &&
              snap.KoVsRadixArkContractDiff.FullJsonEqual &&
              snap.KoVsRadixArkContractDiff.ContractMatch &&
              snap.KoVsRadixArkContractDiff.TensorKeyShapeDtypeParity == "N/A",
              "W20 #931: metadata snapshot honesty and contract equality");

        var cfgA = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["hidden_size"] = 2048,
            ["dflash_config"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["target_layer_ids"] = new List<object> { 19, 23, 27, 31, 35 },
                ["mask_token_id"] = 248077
            }
        };
        var cfgB = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["hidden_size"] = 2048L,
            ["dflash_config"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["target_layer_ids"] = new List<object> { 19, 23, 27, 31, 35 },
                ["mask_token_id"] = 248078
            }
        };
        Qwen4ConfigComparisonResult diff = W20Wave15OraclesAndKeepL0Service.CompareDraftConfigs(cfgA, cfgB);
        Check(!diff.ContractMatch && diff.ContractDiffs.ContainsKey("dflash_config.mask_token_id"),
              "W20 #931: config comparator detects nested dflash_config diff");

        Qwen4ScreeningPlan plan8k = W20Wave15OraclesAndKeepL0Service.BuildQwen4ScreeningPlan(null, false, 256);
        Qwen4ScreeningPlan planLong = W20Wave15OraclesAndKeepL0Service.BuildQwen4ScreeningPlan(null, true, 256);
        Check(plan8k.TotalRunsPlanned == 72 &&
              planLong.TotalRunsPlanned == 216 &&
              !planLong.DefaultChanged &&
              !planLong.TrustRemoteCode &&
              !planLong.BeatingRadixArkAlonePasses &&
              planLong.Matrix[0].MeasuredGoodputJobsPerMin == "N/A",
              "W20 #931: screening plan counts (72 / 216) match Python oracle");

        var oracle = new Qwen4OracleSpec { TargetHash = "deadbeef", KvMode = "f16_lossless" };
        Qwen4GateResult gGood = W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(
            oracle, W20MakeRun(100.0, 100.0, 20.0), W20MakeRun(106.0, 98.0, 20.2), W20MakeRun(95.0));
        Check(gGood.Verdict == "PASS_OPT_IN_CANDIDATE" &&
              W20Close(gGood.IntendedMixGainVsFtPct.Value, 6.0, 1e-6) &&
              W20Close(gGood.EnglishDeltaVsFtPct.Value, -2.0, 1e-6) &&
              W20Close(gGood.P95GapRegressionVsFtPct.Value, 1.0, 1e-6) &&
              gGood.BeatsRadixArk == true &&
              !gGood.DefaultChanged,
              "W20 #931: candidate pass golden vector matches Python oracle");

        Qwen4GateResult gRaOnly = W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(
            oracle, W20MakeRun(100.0), W20MakeRun(99.0), W20MakeRun(95.0));
        Check(gRaOnly.Verdict == "PARK" && gRaOnly.BeatsRadixArk == true && W20Close(gRaOnly.IntendedMixGainVsFtPct.Value, -1.0, 1e-6),
              "W20 #931: beating RadixArk alone parks vs DBlaze-FT");

        Qwen4GateResult gEn = W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(
            oracle, W20MakeRun(100.0, 100.0, 20.0), W20MakeRun(110.0, 96.5, 20.0));
        Check(gEn.Verdict == "PARK" && W20Close(gEn.EnglishDeltaVsFtPct.Value, -3.5, 1e-6) && !gEn.BeatsRadixArk.HasValue,
              "W20 #931: English regression > 3% parks");

        Check(W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(oracle, W20MakeRun(), W20MakeRun(120.0, 100.0, 20.0, "cafebabe")).Verdict == "HARD_STOP" &&
              W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(oracle, W20MakeRun(), W20MakeRun(120.0, 100.0, 20.0, "deadbeef", 1)).Verdict == "HARD_STOP",
              "W20 #931: target hash mismatch and GPU fault hard-stop");
    }

    // =========================================================================
    // 4. Issue #932 Golden Vectors (verified via python -B on reference script)
    // =========================================================================

    static void CheckW20Issue932NemochonkMtpRescueGoldenParity()
    {
        MtpExpectedTokensResult et = W20Wave15OraclesAndKeepL0Service.ExpectedTokensModel(0.55, 0.30, 0.15, 0.22);
        Check(W20Close(et.ETokensLinearChain, 2.00, 1e-12) &&
              W20Close(et.ETokensRunnerUpBranch, 2.07, 1e-12) &&
              W20Close(et.ETokensDropCCtl, 1.85, 1e-12) &&
              W20Close(et.LocalDeltaBranchMinusLinear, 0.07, 1e-12) &&
              et.BranchBeatsLinearInTokens,
              "W20 #932: expected tokens identity exact");

        MtpStepEconomicsResult pOvh = W20Wave15OraclesAndKeepL0Service.PriceStepEconomics(
            0.55, 0.30, 0.15, 0.26, 31.49, 0.0, 5.37, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6);
        Check(W20Close(pOvh.BranchStepMs, 33.59, 1e-6) &&
              W20Close(pOvh.LinearTokS, 63.51222610352493, 1e-6) &&
              W20Close(pOvh.BranchTokS, 62.81631437927957, 1e-6) &&
              W20Close(pOvh.DropCTokS, 70.8269525267994, 1e-6) &&
              W20Close(pOvh.GainVsLinearPct, -1.1, 1e-6) &&
              W20Close(pOvh.GainVsDropCPct, -11.31, 1e-6) &&
              W20Close(pOvh.RequiredPRescueVsLinear, 0.390044, 1e-6) &&
              W20Close(pOvh.RequiredPRescueVsDropC, 0.648031, 1e-6) &&
              !pOvh.ClearsLocalScreen &&
              pOvh.NativeB70Measured == "N/A",
              "W20 #932: step economics with overhead golden parity <= 1e-6");

        MtpStepEconomicsResult pWin = W20Wave15OraclesAndKeepL0Service.PriceStepEconomics(
            0.55, 0.30, 0.10, 0.30, 31.49, 1.5, 0.0, 0.1, 0.1, 0.0, 0.0, 0.0, 0.0);
        Check(W20Close(pWin.LinearTokS, 61.924420450936815, 1e-6) &&
              W20Close(pWin.BranchTokS, 71.21563431599867, 1e-6) &&
              W20Close(pWin.DropCTokS, 58.74880914576057, 1e-6) &&
              W20Close(pWin.GainVsLinearPct, 15.0, 1e-6) &&
              W20Close(pWin.GainVsDropCPct, 21.22, 1e-6) &&
              W20Close(pWin.RequiredPRescueVsLinear, 0.112973, 1e-6) &&
              W20Close(pWin.RequiredPRescueVsDropC, 0.012308, 1e-6) &&
              pWin.ClearsLocalScreen,
              "W20 #932: winning economics golden parity <= 1e-6");

        NemochonkDefaultReport defRep = W20Wave15OraclesAndKeepL0Service.BuildNemochonkDefaultReport();
        Check(defRep.IllustrativeBreakevenGrid.Length == 4 &&
              W20Close(defRep.IllustrativeBreakevenGrid[2].GainVsLinearPct, 5.0, 1e-6) &&
              W20Close(defRep.IllustrativeBreakevenGrid[2].GainVsDropCPct, -5.84, 1e-6) &&
              W20Close(defRep.IllustrativeBreakevenGrid[3].RequiredPRescueVsDropC, 0.491858, 1e-6) &&
              defRep.NativeB70RescueCounts == "N/A",
              "W20 #932: default breakeven grid matches Python oracle");

        // Serial toy oracle cases (+1, -1, 0, short budget, EOS, truncated).
        MtpOracleStepResult sRescue = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77, ScoreATie = true
        });
        MtpOracleStepResult sLoss = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 1, T1IfA = 3, T2IfAb = 4, T3IfAbc = 99, T1IfA2 = 5
        });
        MtpOracleStepResult sMid = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 1, T1IfA = 88, T2IfAb = 4, T3IfAbc = 5, T1IfA2 = 6
        });
        MtpOracleStepResult sShort = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77, RemainingBudget = 2
        });
        MtpOracleStepResult sEos = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 1, T1IfA = 3, T2IfAb = 50256, T3IfAbc = 99, T1IfA2 = 5, EosTokenId = 50256
        });
        MtpOracleStepResult sTrunc = W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
            A = 1, A2 = 2, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77, ChainTruncated = true
        });
        Check(sRescue.RescueScore == 1 && W20IntSeqEqual(sRescue.LinearCommit, new[] { 2 }) && W20IntSeqEqual(sRescue.BranchCommit, new[] { 2, 77 }) &&
              sLoss.RescueScore == -1 && W20IntSeqEqual(sLoss.LinearCommit, new[] { 1, 3, 4, 99 }) && W20IntSeqEqual(sLoss.BranchCommit, new[] { 1, 3, 4 }) &&
              sMid.RescueScore == 0 && W20IntSeqEqual(sMid.BranchCommit, new[] { 1, 88 }) &&
              !sShort.Eligible && sShort.RescueScore == 0 && W20IntSeqEqual(sShort.BranchCommit, sShort.LinearCommit) &&
              !sEos.Eligible && sEos.RescueScore == 0 && W20IntSeqEqual(sEos.LinearCommit, new[] { 1, 3, 50256 }) &&
              !sTrunc.Eligible && sTrunc.RescueScore == 0,
              "W20 #932: serial toy oracle matches Python across +1/-1/0/short/EOS/truncated");

        var held = new List<MtpOracleStep> {
            new MtpOracleStep { PromptId = "eval_1", Margin = 0.2, A = 1, A2 = 2, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77 },
            new MtpOracleStep { PromptId = "eval_1", Margin = 3.0, A = 1, A2 = 2, B = 3, C = 4, T0 = 1, T1IfA = 3, T2IfAb = 4, T3IfAbc = 99, T1IfA2 = 5 }
        };
        MtpRescueGateResult gOv = W20Wave15OraclesAndKeepL0Service.EvaluateRescueGate(new[] { "eval_1" }, held, 1.0, 31.49);
        MtpRescueGateResult gOk = W20Wave15OraclesAndKeepL0Service.EvaluateRescueGate(new[] { "train_1" }, held, 1.0, 31.49);
        MtpRescueGateResult gOvh = W20Wave15OraclesAndKeepL0Service.EvaluateRescueGate(new[] { "train_1" }, held, 1.0, 31.49, 0.5, 5.37, 1.0);
        MtpRescueGateResult gReg = W20Wave15OraclesAndKeepL0Service.EvaluateRescueGate(new[] { "train_1" }, held, 1.0, 31.49, 0.0, 0.0, 0.0, 5.0, 3.5);
        Check(gOv.Verdict == "HARD_STOP_NON_DISJOINT_SPLIT" &&
              gOk.Verdict == "PROCEED_TO_KERNEL_QUALIFICATION" &&
              gOk.Trace.RescuesPlus1 == 1 && gOk.Trace.Lost3rdMinus1 == 0 &&
              W20Close(gOk.GainVsLinearPct.Value, 20.0, 1e-6) &&
              W20Close(gOk.GainVsDropCPct.Value, 50.0, 1e-6) &&
              W20Close(gOvh.GatedBranchTokS.Value, 94.51795841209831, 1e-6) &&
              W20Close(gOvh.GainVsLinearPct.Value, 19.05, 1e-6) &&
              W20Close(gOvh.GainVsDropCPct.Value, 23.44, 1e-6) &&
              gReg.Verdict == "STOP_BEFORE_IMPLEMENTATION",
              "W20 #932: disjoint rescue gate golden parity <= 1e-6");
    }

    // =========================================================================
    // 5. NaN / Infinity / 1e308 / Zero / Negative / Overflow Boundary Guards
    // =========================================================================

    static void CheckW20EdgeCasesNaNInfOverflow()
    {
        double[] badVals = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0 };
        for (int i = 0; i < badVals.Length; i++) {
            double b = badVals[i];
            Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeArithmeticScreeningRow(98304L, 65536L, b)),
                  "W20 edge: #925 rejects extra_enqueue_us=" + b);
            Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(b, 10.0, 0.88, 24.0)),
                  "W20 edge: #928 rejects encode_gbps=" + b);
            Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(10.0, b, 0.88, 24.0)),
                  "W20 edge: #928 rejects decode_gbps=" + b);
            Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(10.0, 10.0, b, 24.0)),
                  "W20 edge: #928 rejects wire_ratio=" + b);
            Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ExpectedTokensModel(b, 0.0, 0.0, 0.0)),
                  "W20 edge: #932 rejects p_a=" + b);
        }

        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(0, 4096, 4)), "W20 edge: #925 rejects m_rows=0");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(-1, 4096, 4)), "W20 edge: #925 rejects m_rows=-1");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.Fp32ActivationBytes(int.MaxValue, int.MaxValue, 4)), "W20 edge: #925 rejects Int64 activation overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.PlanChunks(128L, 2L, 4L)), "W20 edge: #925 rejects max_chunk < align");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.PlanChunks(0L, 65536L, 4L)), "W20 edge: #925 rejects total_bytes=0");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(0.0, 10.0, 0.88, 24.0)), "W20 edge: #928 rejects encode_gbps=0");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeCompactOffsetTableBytes(long.MaxValue, 2L, 0.88)), "W20 edge: #928 rejects compact Int64 overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeCompactOffsetTableBytes(100L, 32768L, 1e308)), "W20 edge: #928 rejects compact 1e308 overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(1e-308, 10.0, 0.88, 24.0)), "W20 edge: #928 rejects 1e-308 reciprocal overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.PriceStepEconomics(0.5, 0.3, 0.1, 0.2, 1e308, 0.0, 0.0, 1e308)), "W20 edge: #932 rejects 1e308 branch time overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.EvaluateQwen4ScreeningGate(
                  new Qwen4OracleSpec { TargetHash = "h", KvMode = "f16_lossless" }, W20MakeRun(1e-308, 100.0, 20.0, "h"), W20MakeRun(1e308, 100.0, 20.0, "h"))), "W20 edge: #931 rejects 1e308/1e-308 mix gain overflow");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.VerifySingleStepOracle(new MtpOracleStep {
                  A = 5, A2 = 5, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77
              })), "W20 edge: #932 rejects duplicate a2 == a");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ExpectedTokensModel(0.5, 0.6, 0.1, 0.1)), "W20 edge: #932 rejects p_ab > p_a");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.ExpectedTokensModel(0.7, 0.4, 0.2, 0.35)), "W20 edge: #932 rejects p_rescue > 1 - p_a");
        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.EvaluateRescueGate(
                  new[] { "t1" },
                  new[] { new MtpOracleStep { PromptId = "e1", A = 1, A2 = 2, B = 3, C = 4, T0 = 2, T1IfA = 9, T2IfAb = 9, T3IfAbc = 9, T1IfA2 = 77 } },
                  1.0, 31.49, 0.0, 0.0, 0.0, 5.0, double.NaN)), "W20 edge: #932 rejects NaN p95RegressionPct");

        // 1e308 link bandwidth stays finite and valid (1000 / 1e308 == 1e-305).
        LoomKvTransitModelResult hugeBw = W20Wave15OraclesAndKeepL0Service.ComputeTransitModel(62.93, 47.46, 0.8851, 1e308);
        Check(W20Wave15OraclesAndKeepL0Service.IsFinite(hugeBw.SerializedCompressedMsPerRawGb) &&
              !hugeBw.SerializedBeatsRaw,
              "W20 edge: #928 handles link_gbps=1e308 cleanly without NaN");
    }

    // =========================================================================
    // 6. Dense K1 Phase 2 (WCS/WCA) + Opt-In K12 KeepL0 Fail-Closed Policy
    // =========================================================================

    static void CheckW20DenseK1AndKeepL0FailClosedPolicy()
    {
        // Qwen3-4B exact live receipt check: n_layers=36, n_kv_heads=8, head_dim=128, Q8_0 (17/16), interval=1
        // -> extra=960 B/tok, cap_ratio=0.9878934624...
        var qwen34bPolicy = new KeepL0Policy {
            NumLayers = 36,
            NKvHeads = 8,
            HeadDim = 128,
            OtherKvBytesPerElem = 17.0f / 16.0f,
            FullAttnInterval = 1,
            KeepL0KeysFp16 = true
        };
        Check(W20Wave15OraclesAndKeepL0Service.KeepL0ExtraBytesPerTok(qwen34bPolicy) == 960UL &&
              W20Close(W20Wave15OraclesAndKeepL0Service.KeepL0CapacityRatio(qwen34bPolicy), 0.987893, 1e-6),
              "W20 K12: Qwen3-4B exact extra=960 B/tok and cap_ratio=0.987893");

        // Hybrid 3:1 GDN+Attn (full_attn_interval=4): first KV layer is index 3, NOT 0.
        var hybridPolicy = new KeepL0Policy {
            NumLayers = 40,
            NKvHeads = 4,
            HeadDim = 256,
            OtherKvBytesPerElem = 17.0f / 16.0f,
            FullAttnInterval = 4,
            KeepL0KeysFp16 = true
        };
        Check(W20Wave15OraclesAndKeepL0Service.KvLayerCount(hybridPolicy) == 10 &&
              W20Wave15OraclesAndKeepL0Service.FirstKvLayerIndex(hybridPolicy) == 3 &&
              !W20Wave15OraclesAndKeepL0Service.IsKeyFp16(hybridPolicy, 0) &&
              W20Wave15OraclesAndKeepL0Service.IsKeyFp16(hybridPolicy, 3),
              "W20 K12: hybrid 3:1 KV mask pins layer 3 only");

        KeepL0LayerKvBytes l0Bytes;
        KeepL0LayerKvBytes l1Bytes;
        Check(W20Wave15OraclesAndKeepL0Service.TryComputeHcLayerBytes(qwen34bPolicy, 0, 512UL, true, out l0Bytes) &&
              l0Bytes.KBytes == 512UL * 1024UL * 2UL && l0Bytes.KScBytes == 0UL &&
              l0Bytes.VBytes == 512UL * 1024UL && l0Bytes.VScBytes == 512UL * 32UL * 2UL &&
              W20Wave15OraclesAndKeepL0Service.TryComputeHcLayerBytes(qwen34bPolicy, 1, 512UL, true, out l1Bytes) &&
              l1Bytes.KBytes == 512UL * 1024UL && l1Bytes.KScBytes == 512UL * 32UL * 2UL,
              "W20 K12: layer-0 mixed K=FP16/V=Q8_0 HC bytes exact vs layer-1 Q8_0");

        // Fail-closed host-cache policy when keepL0 && q8.
        KeepL0HostCacheDecision decActive = W20Wave15OraclesAndKeepL0Service.EvaluateKeepL0HostCachePolicy(
            true, "q8", false, 1, 2, true, qwen34bPolicy);
        Check(decActive.KeepL0Active &&
              decActive.HcEnvSlots == 0 &&
              !decActive.HostPrefixCacheEnabled &&
              !decActive.WarmRestoreEnabled &&
              decActive.ExtraBytesPerTok == 960UL &&
              W20Close(decActive.CapacityRatio, 0.987893, 1e-6),
              "W20 K12: keepL0 + q8 fail-closed disables host prefix cache and WR (hc_env_slots=0)");

        KeepL0HostCacheDecision decBadDim = W20Wave15OraclesAndKeepL0Service.EvaluateKeepL0HostCachePolicy(
            true, "q8", false, 1, 2, true, new KeepL0Policy { NumLayers = 0, NKvHeads = 8, HeadDim = 128 });
        Check(!decBadDim.KeepL0Active && decBadDim.HcEnvSlots == 0 && !decBadDim.HostPrefixCacheEnabled,
              "W20 K12: keepL0 + q8 with invalid policy still fails closed (hc_env_slots=0)");

        KeepL0HostCacheDecision decF16 = W20Wave15OraclesAndKeepL0Service.EvaluateKeepL0HostCachePolicy(
            true, "f16", false, 1, 2, true, qwen34bPolicy);
        Check(!decF16.KeepL0Active && decF16.HcEnvSlots == 1 && decF16.HostPrefixCacheEnabled,
              "W20 K12: keepL0 with f16 stays inactive and preserves normal hc_env_slots=1");

        Check(W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.CheckKeepL0Args(true, 1, 0, 16, 8, 16)) &&
              W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.CheckKeepL0Args(true, 1, 0, 16, 8, 48)) &&
              W20Throws<ArgumentException>(() => W20Wave15OraclesAndKeepL0Service.CheckKeepL0Args(true, int.MaxValue, 0, 8, 8, 128)),
              "W20 K12: check_keepl0_args rejects bad head_dim and launch-bound overflow");

        // Dense K1 Phase 2 slicing (Qwen3-4B n_embd=2560, 36 layers, slice=2 -> 18 slices, stash=2.50 MiB).
        Check(W20Wave15OraclesAndKeepL0Service.ParsePrefillLayerSlice("2") == 2 &&
              W20Wave15OraclesAndKeepL0Service.ParsePrefillLayerSlice(" 2") == 0 &&
              W20Wave15OraclesAndKeepL0Service.ParsePrefillLayerSlice("+2") == 0 &&
              W20Wave15OraclesAndKeepL0Service.ComputeSliceStashBytes(2560) == 2621440UL &&
              W20Wave15OraclesAndKeepL0Service.ComputeSliceStashBytes(20000) == 0UL,
              "W20 K1: digits-only parser and 12 MiB stash byte cap");

        DenseK1SliceAdvisory sliceOn = W20Wave15OraclesAndKeepL0Service.EvaluateDenseK1SliceAdvisory(
            2, 36, 2560, 1, 2, true, true, true, (512UL << 20) + 2621440UL, true);
        DenseK1SliceAdvisory sliceLowMem = W20Wave15OraclesAndKeepL0Service.EvaluateDenseK1SliceAdvisory(
            2, 36, 2560, 1, 2, true, true, true, (512UL << 20) + 2621439UL, true);
        Check(sliceOn.Enabled && sliceOn.SliceCount == 18 && sliceOn.LastSliceLayers == 2 &&
              W20Close(sliceOn.StashMiB, 2.50, 1e-6) &&
              sliceOn.SliceTokenArrayLength == 257 &&
              !sliceLowMem.Enabled && sliceLowMem.ReasonCode == "SLICE_LOW_HEADROOM",
              "W20 K1: exact 512 MiB + stash headroom boundary check");

        var job = new DenseK1SliceJobState { Active = true, Slot = 1, Pos0 = 528, M = 256, NextLayer = 10, LayerLimit = 36, LcpTarget = 42, LcpSaved = 99UL, LcpArmed = true };
        int rPos;
        int rTarget;
        ulong rSaved;
        bool rArmed;
        W20Wave15OraclesAndKeepL0Service.RollbackSliceJob(job, out rPos, out rTarget, out rSaved, out rArmed);
        Check(!job.Active && rPos == 528 && rTarget == 42 && rSaved == 99UL && rArmed,
              "W20 K1: WCA rollback restores pos0 and WR prefix state");

        // Text hygiene check on all KeepL0 & K1 user-facing copy.
        var k1Texts = new[] {
            decActive.PlainEnglishReason, decActive.UserAdvisory,
            decBadDim.PlainEnglishReason, decBadDim.UserAdvisory,
            decF16.PlainEnglishReason, decF16.UserAdvisory,
            sliceOn.PlainEnglishReason, sliceOn.RollbackSemantics,
            sliceLowMem.PlainEnglishReason
        };
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(k1Texts).Clean,
              "W20 K1/K12: all user-facing advisories pass ValidateUserFacingTextHygiene");
    }

    // =========================================================================
    // 7. M8/M9 Silicon Parity & Native Loop Whitelist + Text Hygiene
    // =========================================================================

    static void CheckW20M8M9NativeLoopGateAndTextHygiene()
    {
        Check(W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("inkling2") &&
              W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("INKLING2") &&
              W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("inkling2_loop") &&
              !W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("dory2") &&
              !W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("DORY2") &&
              !W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("qwen3") &&
              !W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch("") &&
              !W20Wave15OraclesAndKeepL0Service.IsNativeLoopArch(null),
              "W20 M8/M9: is_native_loop_arch whitelist allows ONLY inkling2 / inkling2_loop");

        Check(!W20Wave15OraclesAndKeepL0Service.IsLoopResTensor("loop_res_query.weight") &&
              !W20Wave15OraclesAndKeepL0Service.IsLoopResTensor("loop_kv_res_query.weight") &&
              W20Wave15OraclesAndKeepL0Service.IsLoopResTensor("blk.0.loopres.weight") &&
              W20Wave15OraclesAndKeepL0Service.IsLoopResKey("model.num_loop_passes") &&
              W20Wave15OraclesAndKeepL0Service.IsLoopResValue("Sabi-Noema"),
              "W20 M8/M9: loopres tensor/key/value helpers match loopres_guard.hpp");

        NativeLoopGateDecision gInk = W20Wave15OraclesAndKeepL0Service.EvaluateNativeLoopGate("inkling2");
        NativeLoopGateDecision gDory = W20Wave15OraclesAndKeepL0Service.EvaluateNativeLoopGate("dory2");
        M8M9CanarySummary canary = W20Wave15OraclesAndKeepL0Service.GetM8M9CanarySummary();
        Check(gInk.Allowed && !gDory.Allowed && !canary.Dory2Allowed && canary.AllPassed && canary.Metrics.Length == 13,
              "W20 M8/M9: canary summary and dory2 gate state accurate");

        var loopTexts = new[] { gInk.UserAdvisory, gDory.UserAdvisory, canary.UserAdvisory };
        K7UserFacingTextHygieneResult hygiene = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(loopTexts);
        Check(hygiene.Clean, "W20 M8/M9: user-facing copy passes ValidateUserFacingTextHygiene");
    }
}
