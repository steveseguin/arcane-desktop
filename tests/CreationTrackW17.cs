using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW17Backend()
    {
        CheckW17V5BoundaryDecisionPolicy();
        CheckW17V5BndPolicyTelemetryParser();
        CheckW17V5CoResidentS1VramGuard();
        CheckW17Qwen4VramCalibration();
        CheckW17PhantomPlusOneLayerGuard();
        CheckW17CliR14fConsoleAsciiAndPath();
        CheckW17Win32AtomicStatePolicyAndDirtyTracker();
        CheckW17WorkbenchFacadeAndDispose();
    }

    static bool W17Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static bool W17Approx(double actual, double expected, double tol = 1e-9)
    {
        return Math.Abs(actual - expected) <= tol;
    }

    // =========================================================================
    // 1. V5-Hybrid-GPU Adaptive s0 Boundary-Ring Policy
    // =========================================================================

    static void CheckW17V5BoundaryDecisionPolicy()
    {
        const long thr = W17V5CalibrationAndResilienceService.V5DefaultAutoThresholdBytes;
        Check(thr == 2747269L, "W17 V5: default auto threshold matches receipt 2,747,269 B");
        Check(W17V5CalibrationAndResilienceService.V5PluginCapKey == "ikc_bnd_auto_threshold_bytes",
            "W17 V5: plugin capability key matches receipt");

        // Exact threshold boundary (2,747,268 vs 2,747,269) with rows >= 4
        V5BoundaryDecisionResult below = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 2747268L, 4);
        Check(below.Valid && below.EffectiveCodec == "fp32" && below.Decision == "auto->fp32" &&
              below.EstimatedWireBytes == 2747268L && !below.UsedOverride && !below.ForcedFp32ForDecode,
            "W17 V5: auto 2,747,268 B (rows=4) selects auto->fp32");

        V5BoundaryDecisionResult atThr = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 2747269L, 4);
        Check(atThr.Valid && atThr.EffectiveCodec == "fp16" && atThr.Decision == "auto->fp16" &&
              atThr.EstimatedWireBytes == 1373635L && !atThr.UsedOverride && !atThr.ForcedFp32ForDecode,
            "W17 V5: auto 2,747,269 B (rows=4) selects auto->fp16");

        // Small rows (< 4) stay fp32 even well above threshold
        for (int rows = 1; rows <= 3; rows++) {
            V5BoundaryDecisionResult sr = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 8388608L, rows);
            Check(sr.Valid && sr.EffectiveCodec == "fp32" && sr.Decision == "auto->fp32_small_rows" &&
                  sr.EstimatedWireBytes == 8388608L && sr.ForcedFp32ForDecode == (rows == 1),
                "W17 V5: auto rows=" + rows + " stays fp32 even at 8 MiB");
        }

        // Exact 12 live V5 receipt matrix shapes
        long[] matRaw = { 2097152L, 2097152L, 4194304L, 4194304L, 8388608L, 8388608L, 2097152L, 4194304L, 2097152L, 4194304L, 8388608L, 8388608L };
        int[] matRows = { 128, 128, 256, 256, 512, 512, 256, 512, 256, 512, 1024, 1024 };
        string[] matReq = { "auto", "fp16", "auto", "fp32", "auto", "fp32", "auto", "auto", "auto", "auto", "auto", "fp32" };
        string[] matEff = { "fp32", "fp16", "fp16", "fp32", "fp16", "fp32", "fp32", "fp16", "fp32", "fp16", "fp16", "fp32" };
        string[] matDec = {
            "auto->fp32", "override:fp16", "auto->fp16", "override:fp32",
            "auto->fp16", "override:fp32", "auto->fp32", "auto->fp16",
            "auto->fp32", "auto->fp16", "auto->fp16", "override:fp32"
        };
        long[] matWire = { 2097152L, 1048576L, 2097152L, 4194304L, 4194304L, 8388608L, 2097152L, 2097152L, 2097152L, 2097152L, 4194304L, 8388608L };
        for (int i = 0; i < matRaw.Length; i++) {
            V5BoundaryDecisionResult r = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision(matReq[i], matRaw[i], matRows[i]);
            Check(r.Valid && r.EffectiveCodec == matEff[i] && r.Decision == matDec[i] && r.EstimatedWireBytes == matWire[i],
                "W17 V5 matrix[" + i + "]: " + matReq[i] + " raw=" + matRaw[i] + " rows=" + matRows[i] + " -> " + matDec[i]);
        }

        // Explicit q8_0 override preserved below & above threshold when rows >= 2
        V5BoundaryDecisionResult q8Below = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("q8_0", 2097152L, 128);
        Check(q8Below.Valid && q8Below.EffectiveCodec == "q8_0" && q8Below.Decision == "override:q8_0" &&
              q8Below.UsedOverride && q8Below.EstimatedWireBytes == (2097152L / 128L) * 34L,
            "W17 V5: explicit q8_0 override preserved below threshold");
        V5BoundaryDecisionResult q8Above = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("Q8_0", 4194304L, 256);
        Check(q8Above.Valid && q8Above.EffectiveCodec == "q8_0" && q8Above.Decision == "override:q8_0" &&
              q8Above.EstimatedWireBytes == (4194304L / 128L) * 34L,
            "W17 V5: explicit Q8_0 override normalized & preserved above threshold");
        V5BoundaryDecisionResult fp16Below = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision(" FP16 ", 1024L, 2);
        Check(fp16Below.Valid && fp16Below.EffectiveCodec == "fp16" && fp16Below.Decision == "override:fp16" &&
              fp16Below.EstimatedWireBytes == 512L,
            "W17 V5: explicit fp16 override preserved for rows=2");

        // Decode M=1 always forces fp32 even with explicit overrides
        V5BoundaryDecisionResult decFp16 = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("fp16", 8388608L, 1);
        Check(decFp16.Valid && decFp16.EffectiveCodec == "fp32" && decFp16.Decision == "override:fp16->fp32_small_rows" &&
              decFp16.ForcedFp32ForDecode && decFp16.EstimatedWireBytes == 8388608L,
            "W17 V5: decode M=1 forces fp32 under fp16 override");
        V5BoundaryDecisionResult decQ8 = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("q8_0", 8388608L, 1);
        Check(decQ8.Valid && decQ8.EffectiveCodec == "fp32" && decQ8.Decision == "override:q8_0->fp32_small_rows" &&
              decQ8.ForcedFp32ForDecode,
            "W17 V5: decode M=1 forces fp32 under q8_0 override");
        V5BoundaryDecisionResult decFp32 = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("fp32", 4096L, 1);
        Check(decFp32.Valid && decFp32.EffectiveCodec == "fp32" && decFp32.Decision == "override:fp32" &&
              decFp32.ForcedFp32ForDecode,
            "W17 V5: decode M=1 preserves override:fp32");

        // Zero-byte chunk with rows >= 4 stays fp32 in auto mode
        V5BoundaryDecisionResult zeroRaw = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 0L, 4);
        Check(zeroRaw.Valid && zeroRaw.EffectiveCodec == "fp32" && zeroRaw.EstimatedWireBytes == 0L,
            "W17 V5: zero raw chunk bytes stays fp32 in auto mode");

        // Custom threshold parameter
        V5BoundaryDecisionResult custom = W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 1000L, 8, 1000L);
        Check(custom.Valid && custom.EffectiveCodec == "fp16" && custom.ThresholdBytes == 1000L,
            "W17 V5: custom thresholdBytes honored at exact equality");

        // Fail-closed invalid inputs
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision(null, 4096L, 4).Valid &&
              W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision(null, 4096L, 4).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5InvalidMode,
            "W17 V5: rejects null mode");
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("int4", 4096L, 4).Valid,
            "W17 V5: rejects unknown mode 'int4'");
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", -1L, 4).Valid &&
              W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", -1L, 4).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5InvalidChunkBytes,
            "W17 V5: rejects negative rawChunkBytes");
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 4096L, 0).Valid &&
              W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 4096L, 0).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5InvalidRows,
            "W17 V5: rejects rows=0");
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 4096L, -2).Valid,
            "W17 V5: rejects negative rows");
        Check(!W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 4096L, 4, 0L).Valid &&
              W17V5CalibrationAndResilienceService.ResolveV5BoundaryDecision("auto", 4096L, 4, 0L).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5InvalidThreshold,
            "W17 V5: rejects thresholdBytes=0");
        Check(atThr.ToPublicJsonObject() != null, "W17 V5: ToPublicJsonObject returns dictionary");
    }

    // =========================================================================
    // 2. V5 BND_POLICY Telemetry Parser
    // =========================================================================

    static void CheckW17V5BndPolicyTelemetryParser()
    {
        string[] samples = {
            "BND_POLICY req=auto eff=fp32 decision=auto->fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=2097152 chunk0_wire_bytes=2097152 total_raw_bytes=33554432 total_wire_bytes=33554432 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=fp16 eff=fp16 decision=override:fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=2097152 chunk0_wire_bytes=1048576 total_raw_bytes=33554432 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=override:fp16->fp32_small_rows",
            "BND_POLICY req=auto eff=fp16 decision=auto->fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=4194304 chunk0_wire_bytes=2097152 total_raw_bytes=33554432 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=fp32 eff=fp32 decision=override:fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=4194304 chunk0_wire_bytes=4194304 total_raw_bytes=33554432 total_wire_bytes=33554432 decode_bnd_eff=fp32 decode_bnd_decision=override:fp32",
            "BND_POLICY req=auto eff=fp16 decision=auto->fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=8388608 chunk0_wire_bytes=4194304 total_raw_bytes=33554432 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=fp32 eff=fp32 decision=override:fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=8388608 chunk0_wire_bytes=8388608 total_raw_bytes=33554432 total_wire_bytes=33554432 decode_bnd_eff=fp32 decode_bnd_decision=override:fp32",
            "BND_POLICY req=auto eff=fp32 decision=auto->fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=2097152 chunk0_wire_bytes=2097152 total_raw_bytes=16777216 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=auto eff=fp16 decision=auto->fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=4194304 chunk0_wire_bytes=2097152 total_raw_bytes=16777216 total_wire_bytes=8388608 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=auto eff=fp32 decision=auto->fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=2097152 chunk0_wire_bytes=2097152 total_raw_bytes=16777216 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=auto eff=fp16 decision=auto->fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=4194304 chunk0_wire_bytes=2097152 total_raw_bytes=16777216 total_wire_bytes=8388608 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=auto eff=fp16 decision=auto->fp16 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=8388608 chunk0_wire_bytes=4194304 total_raw_bytes=16777216 total_wire_bytes=8388608 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows",
            "BND_POLICY req=fp32 eff=fp32 decision=override:fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=8388608 chunk0_wire_bytes=8388608 total_raw_bytes=16777216 total_wire_bytes=16777216 decode_bnd_eff=fp32 decode_bnd_decision=override:fp32"
        };

        for (int i = 0; i < samples.Length; i++) {
            V5BndPolicyTelemetry p = W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(samples[i]);
            Check(p.Valid && p.ThresholdBytes == 2747269L && p.PolicySrc == "plugin_cap" && p.DecodeBndEff == "fp32",
                "W17 BND_POLICY sample[" + i + "] parses cleanly with verified invariants");
        }

        V5BndPolicyTelemetry fp16Sample = W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(samples[2]);
        Check(fp16Sample.Req == "auto" && fp16Sample.Eff == "fp16" && fp16Sample.Decision == "auto->fp16" &&
              fp16Sample.Chunk0RawBytes == 4194304L && fp16Sample.Chunk0WireBytes == 2097152L &&
              W17Approx(fp16Sample.Chunk0CompressionRatio, 2.0) && W17Approx(fp16Sample.TotalCompressionRatio, 2.0),
            "W17 BND_POLICY fp16 sample exposes exact 2.0x compression ratio");
        Check(fp16Sample.ToPublicJsonObject() != null, "W17 BND_POLICY ToPublicJsonObject non-null");

        // Fail-closed malformed/injected telemetry lines
        string baseLine = samples[0];
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(null).Valid, "W17 BND_POLICY rejects null");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine("").Valid, "W17 BND_POLICY rejects empty");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine("OTHER req=auto").Valid, "W17 BND_POLICY rejects wrong prefix");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + "\nextra=1").Valid, "W17 BND_POLICY rejects newline smuggling");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + "\0").Valid, "W17 BND_POLICY rejects NUL byte");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + " \u2014").Valid, "W17 BND_POLICY rejects non-ASCII");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(new string('A', 4097)).Valid, "W17 BND_POLICY rejects oversized line");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + " extra_key=1").Valid &&
              W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + " extra_key=1").ErrorCode == W17V5CalibrationAndResilienceService.ErrV5PolicyUnknownKey,
            "W17 BND_POLICY rejects unknown key");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + " req=auto").Valid &&
              W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine + " req=auto").ErrorCode == W17V5CalibrationAndResilienceService.ErrV5PolicyDuplicateKey,
            "W17 BND_POLICY rejects duplicate key");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine("BND_POLICY req=auto eff=fp32").Valid &&
              W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine("BND_POLICY req=auto eff=fp32").ErrorCode == W17V5CalibrationAndResilienceService.ErrV5PolicyMissingKey,
            "W17 BND_POLICY rejects missing keys");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("req=auto", "req=auto=bad")).Valid,
            "W17 BND_POLICY rejects double '=' token");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("decode_bnd_eff=fp32", "decode_bnd_eff=fp16")).Valid &&
              W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("decode_bnd_eff=fp32", "decode_bnd_eff=fp16")).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5PolicyInvalidValue,
            "W17 BND_POLICY enforces decode_bnd_eff=fp32");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("threshold_bytes=2747269", "threshold_bytes=0")).Valid,
            "W17 BND_POLICY rejects threshold_bytes=0");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("threshold_bytes=2747269", "threshold_bytes=-5")).Valid,
            "W17 BND_POLICY rejects negative threshold_bytes");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("chunk0_wire_bytes=2097152", "chunk0_wire_bytes=2097153")).Valid &&
              W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("chunk0_wire_bytes=2097152", "chunk0_wire_bytes=2097153")).ErrorCode == W17V5CalibrationAndResilienceService.ErrV5PolicyInvariant,
            "W17 BND_POLICY rejects chunk0_wire_bytes > chunk0_raw_bytes");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("total_raw_bytes=33554432", "total_raw_bytes=1000")).Valid,
            "W17 BND_POLICY rejects total_raw_bytes < chunk0_raw_bytes");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("policy_src=plugin_cap", "policy_src=bad;sh")).Valid,
            "W17 BND_POLICY rejects unsafe policy_src token");
        Check(!W17V5CalibrationAndResilienceService.ParseV5BndPolicyLine(baseLine.Replace("decision=auto->fp32", "decision=magic")).Valid,
            "W17 BND_POLICY rejects unknown decision enum");
    }

    // =========================================================================
    // 3. Co-Resident s1 VRAM PAL Overhead Guard
    // =========================================================================

    static void CheckW17V5CoResidentS1VramGuard()
    {
        Check(W17Approx(W17V5CalibrationAndResilienceService.V5DefaultPalOverheadMarginMiB, 62.5),
            "W17 PAL guard: default margin is 62.5 MiB");

        // Exact boundary allowed: 1217.5 + 62.5 == 1280.0
        CoResidentS1VramGuardResult exact = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, 1217.5);
        Check(exact.Valid && exact.SafeToLaunch && exact.Verdict == "allow" &&
              W17Approx(exact.GuardedDemandMiB, 1280.0) && W17Approx(exact.HeadroomMiB, 0.0),
            "W17 PAL guard: exact boundary 1217.5 + 62.5 == 1280.0 allowed");

        // Live V5 peak_s1_mib=1233.42 leaves only 46.58 MiB (< 62.5 MiB PAL guard) -> blocked by cap
        CoResidentS1VramGuardResult liveTight = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, 1233.42);
        Check(liveTight.Valid && !liveTight.SafeToLaunch && liveTight.Verdict == "block_cap" &&
              W17Approx(liveTight.GuardedDemandMiB, 1295.92, 1e-6) && liveTight.HeadroomMiB < 0.0,
            "W17 PAL guard: 1233.42 MiB + 62.5 MiB exceeds 1280.0 MiB cap");

        // Tight co-resident free VRAM blocks even when hard cap has plenty of room
        CoResidentS1VramGuardResult freeBlock = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1000.0, 1280.0, 950.0);
        Check(freeBlock.Valid && !freeBlock.SafeToLaunch && freeBlock.Verdict == "block_free_vram" &&
              W17Approx(freeBlock.EffectiveBudgetMiB, 1000.0) && W17Approx(freeBlock.HeadroomMiB, -12.5),
            "W17 PAL guard: blocks when free VRAM < analytical + PAL margin");

        // Both cap and free VRAM exceeded
        CoResidentS1VramGuardResult bothBlock = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(900.0, 1000.0, 980.0);
        Check(bothBlock.Valid && !bothBlock.SafeToLaunch && bothBlock.Verdict == "block_both",
            "W17 PAL guard: reports block_both when both cap and free VRAM exceeded");

        // Custom 40 MiB margin allows live V5 1233.42 MiB (1233.42 + 40 = 1273.42 <= 1280)
        CoResidentS1VramGuardResult custom40 = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, 1233.42, 40.0);
        Check(custom40.Valid && custom40.SafeToLaunch && W17Approx(custom40.HeadroomMiB, 6.58, 1e-6),
            "W17 PAL guard: custom 40.0 MiB margin fits 1233.42 under 1280.0 MiB");

        // Zero cap blocks safely
        CoResidentS1VramGuardResult zeroCap = W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 0.0, 10.0);
        Check(zeroCap.Valid && !zeroCap.SafeToLaunch && zeroCap.Verdict == "block_cap",
            "W17 PAL guard: zero hard cap fails closed");

        // Invalid inputs
        double[] badVals = { -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
        for (int i = 0; i < badVals.Length; i++) {
            Check(!W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(badVals[i], 1280.0, 500.0).Valid,
                "W17 PAL guard: rejects invalid freeVramMiB idx=" + i);
            Check(!W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, badVals[i], 500.0).Valid,
                "W17 PAL guard: rejects invalid hardCapMiB idx=" + i);
            Check(!W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, badVals[i]).Valid,
                "W17 PAL guard: rejects invalid analyticalS1MiB idx=" + i);
            Check(!W17V5CalibrationAndResilienceService.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, 500.0, badVals[i]).Valid,
                "W17 PAL guard: rejects invalid palOverheadMarginMiB idx=" + i);
        }
        Check(exact.ToPublicJsonObject() != null, "W17 PAL guard: ToPublicJsonObject non-null");
    }

    // =========================================================================
    // 4. Conservative qwen4exp Runtime VRAM Calibration (doctor.py e668a037fb)
    // =========================================================================

    static void CheckW17Qwen4VramCalibration()
    {
        // Reference outputs verified directly against b70_cli.doctor._qwen4_runtime_overhead_mb:
        // venus_4096_s1:      (1450.807861328125, 2048, False)
        // venus_16384_s1:     (1483.057861328125, 2048, True)
        // venus_32768_s1:     (1020.456298828125, 1024, True)
        // venus_32768_s2:     (661.36328125, 1024, True)
        // agnes_8192_s1_outw: (1481.0505270417204, 2048, False)
        // venus_512_s1_noqsa: (724.248046875, 512, False)

        Qwen4RuntimeCalibrationResult c1 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, KvMiB = 64.0, WeightsMiB = 20000.0, ModelId = "agent-venus-35b" });
        Check(c1.Valid && W17Approx(c1.RuntimeOverheadMiB, 1450.807861328125, 1e-6) &&
              c1.PrefillChunkCap == 2048 && !c1.VmmExpected && c1.QsaCanTrigger && c1.MtpDraftDepth == 2 &&
              c1.TrunkLayers == 40 && c1.RecurrentLayers == 30 && c1.FullAttentionLayers == 11,
            "W17 qwen4 cal: venus_4096_s1 matches doctor.py verbatim");
        Check(c1.TotalRequiredVramMiB == (int)Math.Ceiling(20000.0 + 64.0 + 1450.807861328125),
            "W17 qwen4 cal: TotalRequiredVramMiB applies ceil(weights+kv+overhead)");
        Check(c1.Warnings.Length == 1 && c1.Warnings[0].Contains("prefill_chunk_cap=2048"),
            "W17 qwen4 cal: emits prefill_chunk_cap warning at ctx<=16384");

        Qwen4RuntimeCalibrationResult c2 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 16384, Slots = 1, KvMiB = 256.0, ModelId = "agent-venus-35b" });
        Check(c2.Valid && W17Approx(c2.RuntimeOverheadMiB, 1483.057861328125, 1e-6) &&
              c2.PrefillChunkCap == 2048 && c2.VmmExpected && c2.Warnings.Length == 2,
            "W17 qwen4 cal: venus_16384_s1 hits 256 MiB VMM threshold and emits both warnings");

        Qwen4RuntimeCalibrationResult c3 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 32768, Slots = 1, KvMiB = 512.0, ModelId = "agent-venus-35b" });
        Check(c3.Valid && W17Approx(c3.RuntimeOverheadMiB, 1020.456298828125, 1e-6) &&
              c3.PrefillChunkCap == 1024 && c3.VmmExpected && c3.Warnings.Length == 1,
            "W17 qwen4 cal: venus_32768_s1 drops prefill_chunk_cap to 1024");

        Qwen4RuntimeCalibrationResult c4 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 32768, Slots = 2, KvMiB = 1024.0, ModelId = "agent-venus-35b" });
        Check(c4.Valid && W17Approx(c4.RuntimeOverheadMiB, 661.36328125, 1e-6) &&
              c4.PrefillChunkCap == 1024 && !c4.QsaCanTrigger && c4.MtpDraftDepth == 0 && c4.ShortlistMiB == 0.0,
            "W17 qwen4 cal: venus_32768_s2 disables QSA and MTP shortlist");

        Qwen4RuntimeCalibrationResult c5 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput {
                Ctx = 8192, Slots = 1, KvMiB = 128.0, ModelId = "agnes-3.1",
                BlockCount = 49, Nextn = 1, FullAttentionInterval = 4, OutputWeightMiB = 512.0
            });
        Check(c5.Valid && W17Approx(c5.RuntimeOverheadMiB, 1481.0505270417204, 1e-6) &&
              c5.TrunkLayers == 48 && c5.RecurrentLayers == 36 && c5.FullAttentionLayers == 13 &&
              c5.ShortlistMiB > 0.0 && c5.ShortlistMiB < 192.0,
            "W17 qwen4 cal: agnes_8192_s1_outw matches doctor.py verbatim with exact shortlist scaling");

        Qwen4RuntimeCalibrationResult c6 = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 512, Slots = 1, KvMiB = 16.0, ModelId = "qwen4exp" });
        Check(c6.Valid && W17Approx(c6.RuntimeOverheadMiB, 724.248046875, 1e-6) &&
              c6.PrefillChunkCap == 512 && !c6.QsaCanTrigger && !c6.VmmExpected,
            "W17 qwen4 cal: venus_512_s1_noqsa matches doctor.py verbatim");

        // Explicit recurrent mask honors layer schedule directly
        bool[] mask = new bool[] { true, true, false, true, false };
        Qwen4RuntimeCalibrationResult cMask = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, KvMiB = 32.0, BlockCount = 6, Nextn = 1, Recurrent = mask });
        Check(cMask.Valid && cMask.TrunkLayers == 5 && cMask.RecurrentLayers == 3 && cMask.FullAttentionLayers == 3,
            "W17 qwen4 cal: explicit recurrent mask computes trunk/rec/full layers accurately");

        // Invalid inputs
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(null).Valid,
            "W17 qwen4 cal: rejects null input");
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(new Qwen4CalibrationInput { Ctx = 0, Slots = 1 }).Valid,
            "W17 qwen4 cal: rejects ctx=0");
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(new Qwen4CalibrationInput { Ctx = 4096, Slots = 0 }).Valid,
            "W17 qwen4 cal: rejects slots=0");
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, KvMiB = double.NaN }).Valid,
            "W17 qwen4 cal: rejects NaN KvMiB");
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, WeightsMiB = -10.0 }).Valid,
            "W17 qwen4 cal: rejects negative WeightsMiB");
        Check(!W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, OutputWeightMiB = double.PositiveInfinity }).Valid,
            "W17 qwen4 cal: rejects Inf OutputWeightMiB");
        Check(c1.ToPublicJsonObject() != null, "W17 qwen4 cal: ToPublicJsonObject non-null");
    }

    // =========================================================================
    // 5. Phantom +1 Pipeline Layer Guard (nextn MTP heads across ranks)
    // =========================================================================

    static void CheckW17PhantomPlusOneLayerGuard()
    {
        // Venus: 11 full-attention KV layers (10 trunk + 1 nextn), rank_count=2, nextn local_heads=2 -> real 11, NOT phantom 12
        EffectivePipelineLayersResult venus = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, 2, 2);
        Check(venus.Valid && venus.EffectiveLayers == 11 && venus.TrunkLayers == 10 &&
              venus.NextnPipelineLayerCount == 1 && venus.TrunkLocalHeadsPerRank == 1 &&
              venus.NaiveDoubleCountedLayers == 12 && venus.PhantomLayersAvoided == 1 && venus.PhantomGuardTriggered,
            "W17 phantom guard: Venus reports real 11 instead of phantom 12 (rank_count=2, nextn=2)");

        // Agnes: 13 full-attention KV layers (12 trunk + 1 nextn), rank_count=2, nextn local_heads=2 -> real 13, NOT phantom 14
        EffectivePipelineLayersResult agnes = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(13, 2, 2);
        Check(agnes.Valid && agnes.EffectiveLayers == 13 && agnes.TrunkLayers == 12 &&
              agnes.NextnPipelineLayerCount == 1 && agnes.TrunkLocalHeadsPerRank == 1 &&
              agnes.NaiveDoubleCountedLayers == 14 && agnes.PhantomLayersAvoided == 1 && agnes.PhantomGuardTriggered,
            "W17 phantom guard: Agnes reports real 13 instead of phantom 14 (rank_count=2, nextn=2)");

        // Single rank does not trigger cross-rank phantom doubling
        EffectivePipelineLayersResult singleRank = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, 2, 1);
        Check(singleRank.Valid && singleRank.EffectiveLayers == 11 && singleRank.PhantomLayersAvoided == 0 && !singleRank.PhantomGuardTriggered,
            "W17 phantom guard: rank_count=1 reports 11 with 0 phantom avoided");

        // Zero nextn heads reports unchanged total layers
        EffectivePipelineLayersResult noMtp = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(10, 0, 2);
        Check(noMtp.Valid && noMtp.EffectiveLayers == 10 && noMtp.TrunkLayers == 10 &&
              noMtp.NextnPipelineLayerCount == 0 && noMtp.PhantomLayersAvoided == 0 && !noMtp.PhantomGuardTriggered,
            "W17 phantom guard: nextnHeads=0 reports exact 10 trunk layers");

        // Single nextn head on 2 ranks stays 11
        EffectivePipelineLayersResult oneHead = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, 1, 2);
        Check(oneHead.Valid && oneHead.EffectiveLayers == 11 && oneHead.PhantomLayersAvoided == 0,
            "W17 phantom guard: nextnHeads=1 rank_count=2 reports 11");

        // 4 ranks still keeps effective 11 (never multiplies nextn by rankCount)
        EffectivePipelineLayersResult fourRanks = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, 2, 4);
        Check(fourRanks.Valid && fourRanks.EffectiveLayers == 11 && fourRanks.PhantomLayersAvoided == 1,
            "W17 phantom guard: rank_count=4 keeps real 11 instead of multiplying nextn");

        // Invalid inputs
        Check(!W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(0, 2, 2).Valid, "W17 phantom guard: rejects totalLayers=0");
        Check(!W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, -1, 2).Valid, "W17 phantom guard: rejects negative nextnHeads");
        Check(!W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(11, 2, 0).Valid, "W17 phantom guard: rejects rankCount=0");
        Check(venus.ToPublicJsonObject() != null, "W17 phantom guard: ToPublicJsonObject non-null");
    }

    // =========================================================================
    // 6. cli_r14f v1.2 Win11 Pure-ASCII Pipe Fallback & Platform Example Path
    // =========================================================================

    static void CheckW17CliR14fConsoleAsciiAndPath()
    {
        // All required Unicode substitutions via \uXXXX (source stays pure ASCII!)
        string rich = "Title \u2014 range 1\u20134 \u2192 2\u00d7 speedup \u00b7 item \u2022 ok \u2713 fail \u2717 warn \u26a0\ufe0f \u2018a\u2019 \u201cb\u201d wait\u2026 42\u00b0C";
        string ascii = W17V5CalibrationAndResilienceService.FormatConsoleSafeText(rich, false);
        Check(W17V5CalibrationAndResilienceService.IsPureAscii(ascii), "W17 cli_r14f: fallback output is strictly pure ASCII");
        Check(ascii.Contains("--"), "W17 cli_r14f: em dash -> '--'");
        Check(ascii.Contains("1-4"), "W17 cli_r14f: en dash -> '-'");
        Check(ascii.Contains("->"), "W17 cli_r14f: right arrow -> '->'");
        Check(ascii.Contains("2x"), "W17 cli_r14f: multiply -> 'x'");
        Check(ascii.Contains("* item * ok"), "W17 cli_r14f: middle dot and bullet -> '*'");
        Check(ascii.Contains("[OK]"), "W17 cli_r14f: checkmark -> '[OK]'");
        Check(ascii.Contains("[FAIL]"), "W17 cli_r14f: cross -> '[FAIL]'");
        Check(ascii.Contains("[WARN]"), "W17 cli_r14f: warning -> '[WARN]'");
        Check(ascii.Contains("'a'"), "W17 cli_r14f: curly single quotes -> straight quotes");
        Check(ascii.Contains("\"b\""), "W17 cli_r14f: curly double quotes -> straight quotes");
        Check(ascii.Contains("wait..."), "W17 cli_r14f: ellipsis -> '...'");
        Check(ascii.Contains("42C"), "W17 cli_r14f: degree sign stripped cleanly like main.py");

        // Extra math / arrow / nbsp / emoji surrogate safety
        string extra = "\u2190 \u2194 \u2265 \u2264 \u00b1 \u2248\u00a0\u2714 \u2718 \uD83D\uDE80 \u00e9";
        string extraAscii = W17V5CalibrationAndResilienceService.FormatConsoleSafeText(extra, false);
        Check(W17V5CalibrationAndResilienceService.IsPureAscii(extraAscii), "W17 cli_r14f: extra symbols + surrogate pair strictly ASCII");
        Check(extraAscii.Contains("<-") && extraAscii.Contains("<->") && extraAscii.Contains(">=") &&
              extraAscii.Contains("<=") && extraAscii.Contains("+/-") && extraAscii.Contains("~") &&
              extraAscii.Contains("[OK]") && extraAscii.Contains("[FAIL]") && extraAscii.Contains("? ?"),
            "W17 cli_r14f: surrogate pair collapses to single '?' and math symbols convert cleanly");

        // UTF-8 mode preserves Unicode text verbatim
        string preserved = W17V5CalibrationAndResilienceService.FormatConsoleSafeText(rich, true);
        Check(preserved == rich && !W17V5CalibrationAndResilienceService.IsPureAscii(preserved),
            "W17 cli_r14f: utf8Supported=true preserves original UTF-8 text");

        Check(W17V5CalibrationAndResilienceService.FormatConsoleSafeText(null, false) == "",
            "W17 cli_r14f: null returns empty string");
        Check(W17V5CalibrationAndResilienceService.FormatConsoleSafeText("", true) == "",
            "W17 cli_r14f: empty returns empty string");

        // Platform example model paths
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(true) == "C:\\models\\model.gguf",
            "W17 cli_r14f: default Windows example path");
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(false) == "/path/to/model.gguf",
            "W17 cli_r14f: default POSIX example path");
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(true, "qwen4-35b.q4_k_m.gguf") == "C:\\models\\qwen4-35b.q4_k_m.gguf",
            "W17 cli_r14f: custom safe Windows example path");
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(false, "ajax-9b_v2.gguf") == "/path/to/ajax-9b_v2.gguf",
            "W17 cli_r14f: custom safe POSIX example path");
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(true, "") == "C:\\models\\model.gguf",
            "W17 cli_r14f: empty filename falls back to model.gguf");
        Check(W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(false, "   ") == "/path/to/model.gguf",
            "W17 cli_r14f: whitespace filename falls back to model.gguf");

        // Fail-closed path traversal / control char / reserved name rejection
        string[] badNames = {
            "../secret.gguf",
            "..\\secret.gguf",
            "sub/model.gguf",
            "sub\\model.gguf",
            "C:model.gguf",
            "a..b.gguf",
            ".hidden.gguf",
            "trailing.",
            " leading.gguf",
            "trailing ",
            "bad\0.gguf",
            "bad\n.gguf",
            "bad\r.gguf",
            "bad\t.gguf",
            "bad*.gguf",
            "bad?.gguf",
            "bad|.gguf",
            "bad<>.gguf",
            "CON",
            "nul.gguf",
            "COM1.gguf",
            "lpt9.gguf",
            "caf\u00e9.gguf",
            new string('m', 129) + ".gguf"
        };
        for (int i = 0; i < badNames.Length; i++) {
            string candidate = badNames[i];
            Check(W17Throws<ArgumentException>(() => W17V5CalibrationAndResilienceService.FormatPlatformExampleModelPath(true, candidate)),
                "W17 cli_r14f: rejects unsafe filename idx=" + i);
            string fp;
            string err;
            Check(!W17V5CalibrationAndResilienceService.TryFormatPlatformExampleModelPath(false, candidate, out fp, out err) &&
                  fp == null && !string.IsNullOrEmpty(err),
                "W17 cli_r14f: TryFormat returns false cleanly for unsafe filename idx=" + i);
        }
    }

    // =========================================================================
    // 7. Win32 EPERM renameSync Atomic State Retry & Dirty-Check Policy
    // =========================================================================

    static void CheckW17Win32AtomicStatePolicyAndDirtyTracker()
    {
        // Backoff schedule [15, 30, 60, 120, 240] (defensive copy)
        int[] sched = Win32AtomicStatePolicy.GetBackoffScheduleMs();
        Check(sched.Length == 5 && sched[0] == 15 && sched[1] == 30 && sched[2] == 60 && sched[3] == 120 && sched[4] == 240,
            "W17 atomic: backoff schedule is exact [15, 30, 60, 120, 240] ms");
        sched[0] = 999;
        Check(Win32AtomicStatePolicy.GetBackoffScheduleMs()[0] == 15,
            "W17 atomic: GetBackoffScheduleMs returns defensive copy");
        Check(Win32AtomicStatePolicy.MaxRetries == 5 && Win32AtomicStatePolicy.MaxTotalAttempts == 6,
            "W17 atomic: 5 retries = 6 total attempts");

        // Bounded jitter
        for (int i = 0; i < 5; i++) {
            int baseDelay = Win32AtomicStatePolicy.GetRetryDelayMs(i, 0.0, 0.25);
            int maxDelay = Win32AtomicStatePolicy.GetRetryDelayMs(i, 1.0, 0.25);
            Check(maxDelay >= baseDelay && maxDelay <= baseDelay + (int)Math.Floor(baseDelay * 0.25),
                "W17 atomic: jitter bounded for retryIndex=" + i);
        }
        Check(Win32AtomicStatePolicy.GetRetryDelayMs(0, double.NaN) == 15, "W17 atomic: NaN jitter clamps to 0");
        Check(Win32AtomicStatePolicy.GetRetryDelayMs(4, 9.0, 0.9) == 360, "W17 atomic: sample & ratio clamp safely");
        Check(W17Throws<ArgumentOutOfRangeException>(() => Win32AtomicStatePolicy.GetRetryDelayMs(-1)),
            "W17 atomic: rejects negative retryIndex");
        Check(W17Throws<ArgumentOutOfRangeException>(() => Win32AtomicStatePolicy.GetRetryDelayMs(5)),
            "W17 atomic: rejects retryIndex=5");

        // Transient error classifier
        string[] transientCodes = { "EPERM", "eperm", "EACCES", "EBUSY", "ERROR_SHARING_VIOLATION", "ERROR_LOCK_VIOLATION" };
        for (int i = 0; i < transientCodes.Length; i++) {
            Win32AtomicRetryDecision d = Win32AtomicStatePolicy.ClassifyRenameError(transientCodes[i]);
            Check(d.IsTransient && d.ShouldRetry && !d.ShouldFailFast,
                "W17 atomic: classifies transient code '" + transientCodes[i] + "'");
        }
        Check(Win32AtomicStatePolicy.IsTransientRenameError(null, 32), "W17 atomic: Win32 32 (sharing) is transient");
        Check(Win32AtomicStatePolicy.IsTransientRenameError(null, 33), "W17 atomic: Win32 33 (lock) is transient");

        // Non-transient fail-fast classifier
        string[] fatalCodes = { "ENOSPC", "ERROR_DISK_FULL", "ERROR_HANDLE_DISK_FULL", "EINVAL", "ENOENT", "EXDEV", "EROFS", "UNKNOWN_XYZ", "" };
        for (int i = 0; i < fatalCodes.Length; i++) {
            Win32AtomicRetryDecision d = Win32AtomicStatePolicy.ClassifyRenameError(fatalCodes[i]);
            Check(!d.IsTransient && !d.ShouldRetry && d.ShouldFailFast,
                "W17 atomic: classifies non-transient code '" + fatalCodes[i] + "' fail-fast");
        }
        Check(!Win32AtomicStatePolicy.IsTransientRenameError(null, 112), "W17 atomic: Win32 112 (DISK_FULL) fails fast");
        Check(!Win32AtomicStatePolicy.IsTransientRenameError("EPERM", 112), "W17 atomic: Win32 112 overrides symbolic EPERM fail-fast");
        Check(!Win32AtomicStatePolicy.IsTransientRenameError(null, 39), "W17 atomic: Win32 39 (HANDLE_DISK_FULL) fails fast");

        // Retry execution: transient succeeds on 4th attempt (3 retries)
        var recordedDelays = new List<int>();
        Win32RetryExecutionResult okAfter3 = Win32AtomicStatePolicy.ExecuteWithRetry(
            attempt => attempt < 3
                ? Win32RenameAttemptOutcome.Fail("EPERM", 32)
                : Win32RenameAttemptOutcome.Ok(),
            ms => recordedDelays.Add(ms),
            0.0);
        Check(okAfter3.Succeeded && okAfter3.Attempts == 4 && okAfter3.RetriesUsed == 3 &&
              !okAfter3.FailedFast && !okAfter3.ExhaustedRetries &&
              recordedDelays.SequenceEqual(new[] { 15, 30, 60 }),
            "W17 atomic: transient EPERM recovers on attempt 4 with [15, 30, 60] delays");

        // Retry execution: transient exhaustion after 6 total attempts & 5 delays
        recordedDelays.Clear();
        Win32RetryExecutionResult exhausted = Win32AtomicStatePolicy.ExecuteWithRetry(
            attempt => Win32RenameAttemptOutcome.Fail("EBUSY", 33),
            ms => recordedDelays.Add(ms),
            0.0);
        Check(!exhausted.Succeeded && exhausted.Attempts == 6 && exhausted.RetriesUsed == 5 &&
              !exhausted.FailedFast && exhausted.ExhaustedRetries &&
              recordedDelays.SequenceEqual(new[] { 15, 30, 60, 120, 240 }),
            "W17 atomic: exhausts exactly 6 attempts with [15, 30, 60, 120, 240] ms");

        // Retry execution: ENOSPC fails fast on attempt 1 with 0 delays
        recordedDelays.Clear();
        Win32RetryExecutionResult diskFull = Win32AtomicStatePolicy.ExecuteWithRetry(
            attempt => Win32RenameAttemptOutcome.Fail("ENOSPC", 112),
            ms => recordedDelays.Add(ms),
            0.0);
        Check(!diskFull.Succeeded && diskFull.Attempts == 1 && diskFull.RetriesUsed == 0 &&
              diskFull.FailedFast && !diskFull.ExhaustedRetries && recordedDelays.Count == 0,
            "W17 atomic: ENOSPC fails fast on attempt 1 with 0 sleeps");

        // Sustained failure ceiling (strictly >= 60 AND >= 30,000 ms)
        Check(!Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(60, 29999L),
            "W17 atomic: 60 failures in 29,999 ms does NOT trip ceiling");
        Check(!Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(59, 30000L),
            "W17 atomic: 59 failures in 30,000 ms does NOT trip ceiling");
        Check(Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(60, 30000L),
            "W17 atomic: 60 failures in 30,000 ms trips ceiling");
        Check(Win32AtomicStatePolicy.IsSustainedFailureCeilingReached(75, 45000L),
            "W17 atomic: 75 failures in 45,000 ms stays above ceiling");

        // PeersSnapshotDirtyTracker: initial write, unchanged skip, dirty retention on transient error, rate limit, sustained ceiling
        var tracker = new PeersSnapshotDirtyTracker(5000L);
        int writeCalls = 0;

        PeersSnapshotPersistResult first = tracker.TryPersistSnapshot("{\"peers\":[\"a\"]}", 1000L, _ => {
            writeCalls++;
            return Win32RenameAttemptOutcome.Ok();
        });
        Check(first.Valid && first.Succeeded && !first.SkippedUnchanged && !first.DirtyAfter && writeCalls == 1,
            "W17 dirty tracker: initial snapshot persists cleanly");

        PeersSnapshotPersistResult unchanged = tracker.TryPersistSnapshot("{\"peers\":[\"a\"]}", 2000L, _ => {
            writeCalls++;
            return Win32RenameAttemptOutcome.Ok();
        });
        Check(unchanged.Valid && unchanged.Succeeded && unchanged.SkippedUnchanged && unchanged.WriteAttempts == 0 && writeCalls == 1,
            "W17 dirty tracker: unchanged JSON skips redundant rewrite");

        // Changed payload fails transiently -> retains dirty flag + emits first warning
        PeersSnapshotPersistResult fail1 = tracker.TryPersistSnapshot("{\"peers\":[\"a\",\"b\"]}", 3000L, _ => {
            writeCalls++;
            return Win32RenameAttemptOutcome.Fail("EPERM", 32);
        });
        Check(fail1.Valid && !fail1.Succeeded && fail1.RetainedDirty && fail1.DirtyAfter && tracker.IsDirty &&
              fail1.ExhaustedRetries && fail1.WriteAttempts == 6 && fail1.EmitWarning && !fail1.WarningSuppressedByRateLimit &&
              fail1.ConsecutiveFailures == 1 && !fail1.SustainedFailureCeilingReached,
            "W17 dirty tracker: transient failure retains dirty flag and emits first warning");

        // Failure within 5s window -> warning suppressed by rate limit
        PeersSnapshotPersistResult fail2 = tracker.TryPersistSnapshot("{\"peers\":[\"a\",\"b\"]}", 4000L, _ => {
            return Win32RenameAttemptOutcome.Fail("EACCES");
        });
        Check(!fail2.Succeeded && fail2.RetainedDirty && !fail2.EmitWarning && fail2.WarningSuppressedByRateLimit &&
              tracker.EmittedWarnings == 1 && tracker.SuppressedWarnings == 1 && fail2.ConsecutiveFailures == 2,
            "W17 dirty tracker: rate-limits repeated warnings within 5s window");

        // Next failure at +5000 ms emits warning again
        PeersSnapshotPersistResult fail3 = tracker.TryPersistSnapshot("{\"peers\":[\"a\",\"b\"]}", 8000L, _ => {
            return Win32RenameAttemptOutcome.Fail("EBUSY", 33);
        });
        Check(!fail3.Succeeded && fail3.EmitWarning && tracker.EmittedWarnings == 2 && fail3.ConsecutiveFailures == 3,
            "W17 dirty tracker: emits warning again once rate-limit window elapses");

        // Recovery clears dirty flag & consecutive failures
        PeersSnapshotPersistResult recovered = tracker.TryPersistSnapshot("{\"peers\":[\"a\",\"b\"]}", 9000L, _ => {
            return Win32RenameAttemptOutcome.Ok();
        });
        Check(recovered.Succeeded && !recovered.DirtyAfter && !tracker.IsDirty && tracker.ConsecutiveFailures == 0,
            "W17 dirty tracker: successful retry clears dirty flag and failure counter");

        // Sustained failure ceiling integration test (60 failures spanning 30,000 ms)
        var ceilingTracker = new PeersSnapshotDirtyTracker(5000L);
        PeersSnapshotPersistResult lastFail = null;
        for (int i = 0; i < 60; i++) {
            long ts = 10000L + (i < 59 ? i * 500L : 29999L);
            lastFail = ceilingTracker.TryPersistSnapshot("{\"tick\":" + i + "}", ts, _ => Win32RenameAttemptOutcome.Fail("EPERM", 32));
            if (i == 58) {
                Check(!lastFail.SustainedFailureCeilingReached, "W17 dirty tracker: 59th failure still below ceiling");
            }
        }
        Check(lastFail != null && lastFail.ConsecutiveFailures == 60 && lastFail.ElapsedFailureMs == 29999L &&
              !lastFail.SustainedFailureCeilingReached,
            "W17 dirty tracker: 60th failure at 29,999 ms elapsed does NOT trip ceiling");
        PeersSnapshotPersistResult trip = ceilingTracker.TryPersistSnapshot("{\"tick\":60}", 40000L, _ => Win32RenameAttemptOutcome.Fail("EPERM", 32));
        Check(trip.ConsecutiveFailures == 61 && trip.ElapsedFailureMs == 30000L && trip.SustainedFailureCeilingReached &&
              ceilingTracker.IsSustainedFailureCeilingReached(40000L),
            "W17 dirty tracker: trips sustained ceiling once >= 60 failures AND >= 30,000 ms elapsed");

        // Null snapshot fails cleanly
        PeersSnapshotPersistResult nullRes = ceilingTracker.TryPersistSnapshot(null, 50000L, _ => Win32RenameAttemptOutcome.Ok());
        Check(!nullRes.Valid && !nullRes.Succeeded && nullRes.ErrorCode == "NULL_SNAPSHOT",
            "W17 dirty tracker: rejects null serialized snapshot JSON");

        // Negative rate limit rejected
        Check(W17Throws<ArgumentOutOfRangeException>(() => new PeersSnapshotDirtyTracker(-1L)),
            "W17 dirty tracker: rejects negative warningRateLimitMs");

        // MarkDirty forces rewrite of unchanged content
        tracker.MarkDirty();
        int forcedWrites = 0;
        PeersSnapshotPersistResult forced = tracker.TryPersistSnapshot("{\"peers\":[\"a\",\"b\"]}", 10000L, _ => {
            forcedWrites++;
            return Win32RenameAttemptOutcome.Ok();
        });
        Check(forced.Succeeded && !forced.SkippedUnchanged && forcedWrites == 1,
            "W17 dirty tracker: MarkDirty forces rewrite even for identical JSON");
    }

    // =========================================================================
    // 8. Facade Wiring & ThrowIfDisposed()
    // =========================================================================

    static void CheckW17WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane_w17_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(tmp)) {
                Check(svc.W17ResilienceService != null, "W17 Facade: exposes W17ResilienceService");
                Check(svc.ResolveV5BoundaryDecision("auto", 4194304L, 256).Decision == "auto->fp16",
                    "W17 Facade: ResolveV5BoundaryDecision wired");
                Check(svc.ParseV5BndPolicyLine(
                    "BND_POLICY req=auto eff=fp32 decision=auto->fp32 threshold_bytes=2747269 policy_src=plugin_cap chunk0_raw_bytes=2097152 chunk0_wire_bytes=2097152 total_raw_bytes=33554432 total_wire_bytes=33554432 decode_bnd_eff=fp32 decode_bnd_decision=auto->fp32_small_rows").Valid,
                    "W17 Facade: ParseV5BndPolicyLine wired");
                Check(!svc.EvaluateCoResidentS1VramGuard(1500.0, 1280.0, 1233.42).SafeToLaunch,
                    "W17 Facade: EvaluateCoResidentS1VramGuard wired");
                Check(W17Approx(svc.ComputeQwen4VramCalibration(new Qwen4CalibrationInput { Ctx = 4096, Slots = 1, KvMiB = 64.0, ModelId = "agent-venus-35b" }).RuntimeOverheadMiB, 1450.807861328125, 1e-6),
                    "W17 Facade: ComputeQwen4VramCalibration wired");
                Check(svc.ComputeEffectivePipelineLayers(11, 2, 2).EffectiveLayers == 11,
                    "W17 Facade: ComputeEffectivePipelineLayers wired");
                Check(svc.FormatConsoleSafeText("a \u2014 b", false) == "a -- b",
                    "W17 Facade: FormatConsoleSafeText wired");
                Check(svc.FormatPlatformExampleModelPath(true) == "C:\\models\\model.gguf",
                    "W17 Facade: FormatPlatformExampleModelPath wired");
                Check(svc.ClassifyWin32RenameError("EPERM", 32).IsTransient,
                    "W17 Facade: ClassifyWin32RenameError wired");
                Check(svc.GetWin32AtomicBackoffScheduleMs().SequenceEqual(new[] { 15, 30, 60, 120, 240 }),
                    "W17 Facade: GetWin32AtomicBackoffScheduleMs wired");
                Check(svc.CreatePeersSnapshotDirtyTracker(1000L) != null,
                    "W17 Facade: CreatePeersSnapshotDirtyTracker wired");
            }

            Check(W17Throws<ObjectDisposedException>(() => svc.ResolveV5BoundaryDecision("auto", 4096L, 4)),
                "W17 dispose guard: ResolveV5BoundaryDecision");
            Check(W17Throws<ObjectDisposedException>(() => svc.ParseV5BndPolicyLine("")),
                "W17 dispose guard: ParseV5BndPolicyLine");
            Check(W17Throws<ObjectDisposedException>(() => svc.EvaluateCoResidentS1VramGuard(1000.0, 1000.0, 100.0)),
                "W17 dispose guard: EvaluateCoResidentS1VramGuard");
            Check(W17Throws<ObjectDisposedException>(() => svc.ComputeQwen4VramCalibration(new Qwen4CalibrationInput { Ctx = 1024 })),
                "W17 dispose guard: ComputeQwen4VramCalibration");
            Check(W17Throws<ObjectDisposedException>(() => svc.ComputeEffectivePipelineLayers(11, 2, 2)),
                "W17 dispose guard: ComputeEffectivePipelineLayers");
            Check(W17Throws<ObjectDisposedException>(() => svc.FormatConsoleSafeText("x", false)),
                "W17 dispose guard: FormatConsoleSafeText");
            Check(W17Throws<ObjectDisposedException>(() => svc.FormatPlatformExampleModelPath(true)),
                "W17 dispose guard: FormatPlatformExampleModelPath");
            Check(W17Throws<ObjectDisposedException>(() => svc.ClassifyWin32RenameError("EPERM")),
                "W17 dispose guard: ClassifyWin32RenameError");
            Check(W17Throws<ObjectDisposedException>(() => svc.GetWin32AtomicBackoffScheduleMs()),
                "W17 dispose guard: GetWin32AtomicBackoffScheduleMs");
            Check(W17Throws<ObjectDisposedException>(() => svc.CreatePeersSnapshotDirtyTracker()),
                "W17 dispose guard: CreatePeersSnapshotDirtyTracker");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
