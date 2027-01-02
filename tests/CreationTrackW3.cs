using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static partial class Smoke
{
    static void CheckTrackW3Backend()
    {
        // Part 1: H5 Cross-Vendor 4-Gate Parity Verifier
        CheckTrackW3H5ConstantsMathAndQ8();
        CheckTrackW3H5FullSuiteHappyPath();
        CheckTrackW3H5HandshakeGuards();
        CheckTrackW3H5Gate1OracleAndSentinels();
        CheckTrackW3H5Gate2EchoQ8Sm75AndWaveU();
        CheckTrackW3H5Gate3LogitsAndThresholds();
        CheckTrackW3H5Gate4SpeculativeAndCanary();
        CheckTrackW3H5S4OverlapAndDynamicEnum();
        CheckTrackW3H5JsonBinaryAndPathSafety();

        // Part 2: I7 Black-Box Conformance Kit
        CheckTrackW3I7SecurityRedactionAndLoopback();
        CheckTrackW3I7Png17FixturesAndSchema();
        CheckTrackW3I7FaultDeltaAndSseHelpers();
        CheckTrackW3I7MockServerCompliantAndDualBucket();
        CheckTrackW3I7MockServerToolReasoningAndVisionFaults();
        CheckTrackW3I7MockServerSseRedirectSecretAndOptional();

        // Part 3: ArcaneWorkbenchServices Unified Facade & Dispose Guards
        CheckTrackW3WorkbenchFacadeIntegration();
    }

    static bool W3HasCode(H5GateContext ctx, string code)
    {
        return ctx != null && ctx.Findings.Any(f => f.Code == code);
    }

    static bool W3HasWarn(H5GateContext ctx, string code)
    {
        return ctx != null && ctx.Warnings.Any(w => w.Code == code);
    }

    static string W3Json(object obj)
    {
        return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(obj);
    }

    // =========================================================================
    // Part 1 — H5 Tests
    // =========================================================================

    static void CheckTrackW3H5ConstantsMathAndQ8()
    {
        // Exit code precedence: 3 > 4 > 2 > 1 > 0
        Check(H5CrossVendorFourGateService.CombineExitCodes(new[] {
            H5ExitCode.Pass, H5ExitCode.NumericalParityFail
        }) == H5ExitCode.NumericalParityFail, "W3 H5 precedence 1 > 0");
        Check(H5CrossVendorFourGateService.CombineExitCodes(new[] {
            H5ExitCode.NumericalParityFail, H5ExitCode.TransportOrLatencyFail
        }) == H5ExitCode.TransportOrLatencyFail, "W3 H5 precedence 2 > 1");
        Check(H5CrossVendorFourGateService.CombineExitCodes(new[] {
            H5ExitCode.TransportOrLatencyFail, H5ExitCode.UnsupportedDtypeFailClosed
        }) == H5ExitCode.UnsupportedDtypeFailClosed, "W3 H5 precedence 4 > 2");
        Check(H5CrossVendorFourGateService.CombineExitCodes(new[] {
            H5ExitCode.UnsupportedDtypeFailClosed, H5ExitCode.GpuFaultOrTdr
        }) == H5ExitCode.GpuFaultOrTdr, "W3 H5 precedence 3 > 4");
        Check(H5CrossVendorFourGateService.ExitLabel(H5ExitCode.GpuFaultOrTdr) == "GPU_FAULT_OR_TDR", "W3 H5 exit label 3");
        Check(H5CrossVendorFourGateService.ExitLabel(H5ExitCode.UnsupportedDtypeFailClosed) == "UNSUPPORTED_DTYPE_FAIL_CLOSED", "W3 H5 exit label 4");

        // Exact Gumbel-Max clamp == 0x1.fffffep-1f
        uint gumbelBits = H5CrossVendorFourGateService.F32Bits(H5CrossVendorFourGateService.GumbelMaxUniformClamp);
        Check(gumbelBits == 0x3F7FFFFFu, "W3 H5 Gumbel-Max clamp bits exact 0x3F7FFFFF");

        // Shewchuk exact Fsum
        double exactSum = H5CrossVendorFourGateService.Fsum(new[] { 1e16, 1.0, -1e16 });
        Check(exactSum == 1.0, "W3 H5 Fsum preserves catastrophic cancellation (1e16+1-1e16=1)");
        Check(double.IsNaN(H5CrossVendorFourGateService.Fsum(new[] { 1.0, double.NaN })), "W3 H5 Fsum propagates NaN");
        Check(double.IsPositiveInfinity(H5CrossVendorFourGateService.Fsum(new[] { 1.0, double.PositiveInfinity })), "W3 H5 Fsum propagates +Inf");

        // FP16 / BF16 bit conversions & ULP distance
        Check(H5CrossVendorFourGateService.UlpDistanceF32(0.0, -0.0) == 0, "W3 H5 ULP(+0,-0) == 0");
        float fOne = 1.0f;
        float fNext = BitConverter.ToSingle(BitConverter.GetBytes(H5CrossVendorFourGateService.F32Bits(fOne) + 1u), 0);
        Check(H5CrossVendorFourGateService.UlpDistanceF32(fOne, fNext) == 1, "W3 H5 ULP(1.0, nextafter) == 1");
        ushort hPi = H5CrossVendorFourGateService.F32ToFp16RneBits(Math.PI);
        double hPiRt = H5CrossVendorFourGateService.Fp16BitsToF32(hPi);
        Check(Math.Abs(hPiRt - 3.140625) < 1e-6, "W3 H5 FP16 RNE roundtrip of pi");
        ushort hSub = H5CrossVendorFourGateService.F32ToFp16RneBits(Math.Pow(2.0, -15));
        Check(Math.Abs(H5CrossVendorFourGateService.Fp16BitsToF32(hSub) - Math.Pow(2.0, -15)) < 1e-9, "W3 H5 FP16 subnormal roundtrip");
        ushort bVal = H5CrossVendorFourGateService.F32ToBf16RneBits(1.5);
        Check(H5CrossVendorFourGateService.Bf16BitsToF32(bVal) == 1.5f, "W3 H5 BF16 RNE roundtrip exact 1.5");
        bool ulpNanThrew = false;
        try { H5CrossVendorFourGateService.UlpDistanceF32(double.NaN, 1.0); } catch (ArgumentException) { ulpNanThrew = true; }
        Check(ulpNanThrew, "W3 H5 UlpDistanceF32 throws on NaN");

        // SHA-256 hex validator
        string hZero = H5CrossVendorFourGateService.ComputeSha256Hex(Array.Empty<byte>());
        Check(hZero == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", "W3 H5 SHA-256 empty vector exact");
        Check(H5CrossVendorFourGateService.IsValidSha256Hex(hZero) && !H5CrossVendorFourGateService.IsValidSha256Hex("abc") && !H5CrossVendorFourGateService.IsValidSha256Hex(new string('g', 64)),
            "W3 H5 IsValidSha256Hex enforces 64 hex chars");

        // Q8_0_PLANAR round-trip with non-multiple-of-32 tail (100 elems -> 4 groups)
        var q8Vals = new double[100];
        for (int i = 0; i < q8Vals.Length; i++) q8Vals[i] = Math.Sin(i * 0.21) * 3.0;
        byte[] qs, ds;
        H5CrossVendorFourGateService.PackQ8_0Planar(q8Vals, out qs, out ds);
        Check(qs.Length == 128 && ds.Length == 8, "W3 H5 Q8_0_PLANAR tail pads to 4x32 groups");
        double[] deq = H5CrossVendorFourGateService.UnpackQ8_0Planar(qs, ds, q8Vals.Length);
        double sqnr, sigE, errE;
        H5CrossVendorFourGateService.ComputeSqnrDb(q8Vals, deq, out sqnr, out sigE, out errE);
        Check(sigE > 0.0 && sqnr >= 34.0, "W3 H5 Q8_0_PLANAR 100-elem tail roundtrip SQNR >= 34 dB");

        bool q8OddScaleThrew = false;
        try { H5CrossVendorFourGateService.UnpackQ8_0Planar(new byte[32], new byte[1], 32); } catch (ArgumentException) { q8OddScaleThrew = true; }
        Check(q8OddScaleThrew, "W3 H5 UnpackQ8_0Planar rejects odd d_fp16 length");

        bool q8NanScaleThrew = false;
        try { H5CrossVendorFourGateService.UnpackQ8_0Planar(new byte[32], new byte[] { 0x00, 0x7C }, 32); } catch (ArgumentException) { q8NanScaleThrew = true; }
        Check(q8NanScaleThrew, "W3 H5 UnpackQ8_0Planar rejects non-finite FP16 scale");

        // Cosine sim zero norm, StableLogSoftmax normalization, tiny-negative KL clamp
        Check(double.IsNaN(H5CrossVendorFourGateService.ComputeCosineSim(new[] { 0.0, 0.0 }, new[] { 1.0, 2.0 })),
            "W3 H5 ComputeCosineSim zero norm returns NaN");
        double[] lsm = H5CrossVendorFourGateService.StableLogSoftmax(new[] { 1000.0, 999.0, 998.0 });
        Check(Math.Abs(H5CrossVendorFourGateService.Fsum(lsm.Select(Math.Exp)) - 1.0) < 1e-12,
            "W3 H5 StableLogSoftmax exp-sum == 1.0 on large logits");
        Check(H5CrossVendorFourGateService.KlFromLogProbs(new[] { Math.Log(0.5), Math.Log(0.5) }, new[] { Math.Log(0.5) + 1e-14, Math.Log(0.5) + 1e-14 }) == 0.0,
            "W3 H5 KlFromLogProbs clamps -1e-14 rounding noise to 0.0");

        // DecodeRawBytes across f16, bf16, i32, i8, unknown
        var dCtx = new H5GateContext("dec");
        uint[] bitsOut;
        double[] f16Arr = H5CrossVendorFourGateService.DecodeRawBytes(new byte[] { 0x00, 0x3C }, "f16", 1, "x", dCtx, H5ExitCode.NumericalParityFail, out bitsOut);
        double[] bf16Arr = H5CrossVendorFourGateService.DecodeRawBytes(new byte[] { 0x80, 0x3F }, "bf16", 1, "x", dCtx, H5ExitCode.NumericalParityFail, out bitsOut);
        double[] i32Arr = H5CrossVendorFourGateService.DecodeRawBytes(BitConverter.GetBytes(-7), "i32", 1, "x", dCtx, H5ExitCode.NumericalParityFail, out bitsOut);
        double[] i8Arr = H5CrossVendorFourGateService.DecodeRawBytes(new byte[] { 0xFE }, "i8", 1, "x", dCtx, H5ExitCode.NumericalParityFail, out bitsOut);
        Check(f16Arr[0] == 1.0 && bf16Arr[0] == 1.0 && i32Arr[0] == -7.0 && i8Arr[0] == -2.0 && dCtx.Passed,
            "W3 H5 DecodeRawBytes decodes f16/bf16/i32/i8 accurately");
        H5CrossVendorFourGateService.DecodeRawBytes(new byte[] { 1, 2 }, "fp99", null, "x", dCtx, H5ExitCode.NumericalParityFail, out bitsOut);
        Check(W3HasCode(dCtx, "UNKNOWN_BIN_FORMAT") && dCtx.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed,
            "W3 H5 DecodeRawBytes fails closed on unknown binary format");
    }

    static void CheckTrackW3H5FullSuiteHappyPath()
    {
        H5SuiteRequest sample = H5CrossVendorFourGateService.BuildSampleSuite();
        H5SuiteReceipt receipt = H5CrossVendorFourGateService.EvaluateSuite(sample);
        Check(receipt.Passed && receipt.ExitCode == H5ExitCode.Pass, "W3 H5 full sample suite PASS exit=0");
        Check(receipt.Status == "PASS", "W3 H5 full sample status == PASS");
        Check(receipt.ProvenanceTags.Contains(H5CrossVendorFourGateService.ModelAssumptionTag), "W3 H5 full sample tagged [MODEL_ASSUMPTION]");
        Check(receipt.Gate3.NTokens == 1022, "W3 H5 full sample Gate 3 N=1022");
        Check(receipt.Gate3.MeanKl <= H5CrossVendorFourGateService.Gate3MaxMeanKl, "W3 H5 full sample Gate 3 KL <= 2e-3");
        Check(receipt.Gate3.Top1Agreement >= H5CrossVendorFourGateService.Gate3MinTop1, "W3 H5 full sample Gate 3 top1 >= 98.5%");
        Check(receipt.Gate3.AbsRelDeltaPpl <= H5CrossVendorFourGateService.Gate3MaxRelDeltaPpl, "W3 H5 full sample Gate 3 |dPPL| <= 0.5%");
        Check(receipt.Gate4.Ndiff == 0 && receipt.Gate4.Canary8xIdentical == true, "W3 H5 full sample Gate 4 ndiff=0 & 8x canary identical");
        Check(receipt.S4Overlap.CopyOnlyOrdinals.Length == 1 && receipt.S4Overlap.CopyOnlyOrdinals[0] == 1, "W3 H5 full sample S=4 copy_only_ordinals == [1]");
        Check(!receipt.S4Overlap.Simulation.IsHardwareMeasurement, "W3 H5 full sample S=4 is_hardware_measurement == false");
        Check(receipt.Warnings.Length == 0 && receipt.Findings.Length == 0, "W3 H5 full sample has zero warnings/findings");

        string json = receipt.ToJson();
        Check(json.Contains("arcane.h5.4gate.receipt.v1") && !json.Contains("NaN") && !json.Contains("Infinity"), "W3 H5 strict RFC 8259 receipt JSON");
        string summary = receipt.FormatHumanSummary();
        Check(summary.Contains("H5 Hybrid 4-Gate Parity Suite: PASS (exit=0)") && summary.Contains("[MODEL_ASSUMPTION]"), "W3 H5 human summary format");

        // ParseGatesArg aliases & invalid
        var gates = H5CrossVendorFourGateService.ParseGatesArg("hs,gate2,s4_overlap");
        Check(gates.SetEquals(new[] { "handshake", "2", "s4" }), "W3 H5 ParseGatesArg aliases");
        bool badGateThrew = false;
        try { H5CrossVendorFourGateService.ParseGatesArg("gate99"); } catch (ArgumentException) { badGateThrew = true; }
        Check(badGateThrew, "W3 H5 ParseGatesArg rejects unknown gate");
    }

    static void CheckTrackW3H5HandshakeGuards()
    {
        var hs = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        Check(H5CrossVendorFourGateService.RunHandshake(hs).Passed, "W3 H5 valid handshake passes");

        // Integer magic & integer endian_tag
        var hsInt = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsInt.Magic = null;
        hsInt.MagicU32 = H5CrossVendorFourGateService.HandshakeMagicU32;
        hsInt.EndianTagHex = null;
        hsInt.EndianTagInt = H5CrossVendorFourGateService.HandshakeEndianTag;
        Check(H5CrossVendorFourGateService.RunHandshake(hsInt).Passed, "W3 H5 handshake accepts numeric magic & endian_tag");

        // gfx1200 + E4M3FNUZ forbidden (exit 4)
        var hsRdna = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsRdna.DstArch = "gfx1200";
        hsRdna.SrcFp8Fmt = "fp8_e4m3fnuz";
        hsRdna.DstFp8Fmt = "fp8_e4m3fnuz";
        var repRdna = H5CrossVendorFourGateService.RunHandshake(hsRdna);
        Check(repRdna.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repRdna.Context, "RDNA4_FNUZ_FORBIDDEN"),
            "W3 H5 handshake gfx1200+FNUZ fails closed exit 4");

        // gfx942 + E4M3FN forbidden (exit 4)
        var hsCdna = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsCdna.DstArch = "gfx942";
        hsCdna.SrcFp8Fmt = "fp8_e4m3fn";
        hsCdna.DstFp8Fmt = "fp8_e4m3fn";
        var repCdna = H5CrossVendorFourGateService.RunHandshake(hsCdna);
        Check(repCdna.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repCdna.Context, "CDNA3_E4M3FN_FORBIDDEN"),
            "W3 H5 handshake gfx942+E4M3FN fails closed exit 4");

        // sm_75 + native FP8 / MXFP4 / NVFP4 forbidden (exit 4)
        var hsSm75Fp8 = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsSm75Fp8.DstArch = "sm_75";
        hsSm75Fp8.SrcFp8Fmt = "fp8_e4m3fn";
        hsSm75Fp8.DstFp8Fmt = "fp8_e4m3fn";
        var repSm75 = H5CrossVendorFourGateService.RunHandshake(hsSm75Fp8);
        Check(repSm75.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repSm75.Context, "SM75_NO_NATIVE_FP8_OR_MXFP4"),
            "W3 H5 handshake sm_75+FP8 fails closed exit 4");

        var hsSm75Mx = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsSm75Mx.DstArch = "sm_75";
        hsSm75Mx.SrcMxFmt = "mxfp4";
        hsSm75Mx.DstMxFmt = "mxfp4";
        Check(W3HasCode(H5CrossVendorFourGateService.RunHandshake(hsSm75Mx).Context, "SM75_NO_NATIVE_FP8_OR_MXFP4"),
            "W3 H5 handshake sm_75+MXFP4 fails closed exit 4");

        // Dialect mismatches E4M3FN vs FNUZ and MXFP4 vs NVFP4
        var hsFp8Mix = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsFp8Mix.SrcFp8Fmt = "fp8_e4m3fn";
        hsFp8Mix.DstFp8Fmt = "fp8_e4m3fnuz";
        Check(W3HasCode(H5CrossVendorFourGateService.RunHandshake(hsFp8Mix).Context, "FP8_DIALECT_MISMATCH"),
            "W3 H5 handshake E4M3FN vs FNUZ fails closed");

        var hsMxMix = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsMxMix.SrcMxFmt = "mxfp4";
        hsMxMix.DstMxFmt = "nvfp4";
        Check(W3HasCode(H5CrossVendorFourGateService.RunHandshake(hsMxMix).Context, "MXFP4_NVFP4_MISMATCH"),
            "W3 H5 handshake MXFP4 vs NVFP4 fails closed");

        // Bad magic, abi_major, endian_tag, missing vendor
        var hsBad = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsBad.Magic = "NOPE";
        hsBad.AbiMajor = 9;
        hsBad.AbiMinor = -1;
        hsBad.EndianTagHex = "0x0201";
        hsBad.SrcVendor = "";
        var repBad = H5CrossVendorFourGateService.RunHandshake(hsBad);
        Check(repBad.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed &&
              W3HasCode(repBad.Context, "BAD_HANDSHAKE_MAGIC") &&
              W3HasCode(repBad.Context, "BAD_ABI_MAJOR") &&
              W3HasCode(repBad.Context, "BAD_ABI_MINOR") &&
              W3HasCode(repBad.Context, "BAD_ENDIAN_TAG") &&
              W3HasCode(repBad.Context, "MISSING_FIELD"),
            "W3 H5 handshake catches bad magic/abi/endian/missing field");

        // Win11 WDDM requires TIER_A_HOST_MEDIATED & spin_cap_ms == 0
        var hsWin = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsWin.Os = "win11_wddm";
        hsWin.TransportTier = "TIER_A_SPIN";
        hsWin.SpinCapMs = 40.0;
        var repWin = H5CrossVendorFourGateService.RunHandshake(hsWin);
        Check(repWin.Context.ExitCode == H5ExitCode.TransportOrLatencyFail &&
              W3HasCode(repWin.Context, "WDDM_REQUIRES_HOST_MEDIATED") &&
              W3HasCode(repWin.Context, "WDDM_NONZERO_GPU_SPIN"),
            "W3 H5 handshake Win11 WDDM rejects spin!=0 and non-host-mediated");

        // Cross-RC DMA-BUF forbidden (exit 2)
        var hsRc = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsRc.CrossRc = true;
        hsRc.TransportTier = "TIER_B_DMABUF";
        var repRc = H5CrossVendorFourGateService.RunHandshake(hsRc);
        Check(repRc.Context.ExitCode == H5ExitCode.TransportOrLatencyFail &&
              W3HasCode(repRc.Context, "CROSS_RC_DMABUF_FORBIDDEN"),
            "W3 H5 handshake EPYC cross-RC TIER_B_DMABUF blocked exit 2");

        // Spin cap > 50 ms rejected; sm_75 non-strict policy warns
        var hsSpin = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsSpin.SpinCapMs = 55.0;
        hsSpin.RangePolicy = "DIAG_CLAMP_32768";
        var repSpin = H5CrossVendorFourGateService.RunHandshake(hsSpin);
        Check(W3HasCode(repSpin.Context, "INVALID_SPIN_CAP") && W3HasWarn(repSpin.Context, "SM75_NON_STRICT_BF16_POLICY"),
            "W3 H5 handshake rejects spin>50ms and warns non-strict sm_75 policy");

        // Unknown dtype/vendor/policy/tier
        var hsUnk = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsUnk.SrcVendor = "mystery";
        hsUnk.SrcDtype = "fp9";
        hsUnk.RangePolicy = "YOLO";
        hsUnk.TransportTier = "MAGIC_BUS";
        var repUnk = H5CrossVendorFourGateService.RunHandshake(hsUnk);
        Check(W3HasCode(repUnk.Context, "UNKNOWN_VENDOR") &&
              W3HasCode(repUnk.Context, "UNKNOWN_DTYPE") &&
              W3HasCode(repUnk.Context, "UNKNOWN_RANGE_POLICY") &&
              W3HasCode(repUnk.Context, "UNKNOWN_TRANSPORT_TIER"),
            "W3 H5 handshake rejects unknown vendor/dtype/policy/tier");

        // FP8/MX tag conflict
        var hsConflict = H5CrossVendorFourGateService.BuildSampleSuite().Handshake;
        hsConflict.SrcDtype = "fp8_e4m3fn";
        hsConflict.SrcFp8Fmt = "fp8_e5m2";
        hsConflict.DstDtype = "mxfp4";
        hsConflict.DstMxFmt = "nvfp4";
        var repConf = H5CrossVendorFourGateService.RunHandshake(hsConflict);
        Check(W3HasCode(repConf.Context, "FP8_TAG_CONFLICT") && W3HasCode(repConf.Context, "MX_TAG_CONFLICT"),
            "W3 H5 handshake catches FP8_TAG_CONFLICT and MX_TAG_CONFLICT");
    }

    static void CheckTrackW3H5Gate1OracleAndSentinels()
    {
        // int_quant bit-exact pass
        var g1Int = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        g1Int.Cases = new[] { g1Int.Cases[0] };
        var repInt = H5CrossVendorFourGateService.RunGate1(g1Int);
        Check(repInt.Passed && repInt.Cases[0].PluginA.MaxUlpF32 == 0 && repInt.Cases[0].AVsBMaxUlpF32 == 0,
            "W3 H5 Gate 1 int_quant bit-exact pass");

        // int_quant 1-ULP fail + cross-plugin divergence
        var g1Ulp = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        var c0 = g1Ulp.Cases[0];
        c0.PluginA[0] = BitConverter.ToSingle(BitConverter.GetBytes(H5CrossVendorFourGateService.F32Bits(c0.PluginA[0]) + 1u), 0);
        g1Ulp.Cases = new[] { c0 };
        var repUlp = H5CrossVendorFourGateService.RunGate1(g1Ulp);
        Check(repUlp.Context.ExitCode == H5ExitCode.NumericalParityFail &&
              W3HasCode(repUlp.Context, "GATE1_INT_QUANT_ULP_FAIL") &&
              W3HasCode(repUlp.Context, "GATE1_CROSS_PLUGIN_DIVERGENCE"),
            "W3 H5 Gate 1 int_quant 1-ULP nudge caught");

        // FP16/BF16 SQNR boundaries
        var g1Sqnr = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        g1Sqnr.Cases[1].PluginA = g1Sqnr.Cases[1].RefFp64.Select(x => x + 0.1).ToArray();
        g1Sqnr.Cases[2].PluginB = g1Sqnr.Cases[2].RefFp64.Select(x => x + 0.25).ToArray();
        var repSqnr = H5CrossVendorFourGateService.RunGate1(g1Sqnr);
        Check(repSqnr.Context.ExitCode == H5ExitCode.NumericalParityFail &&
              repSqnr.Context.Findings.Count(f => f.Code == "GATE1_SQNR_FAIL") >= 2,
            "W3 H5 Gate 1 FP16/BF16 SQNR thresholds enforced");

        // Higham forward-error bound fail & pass
        var g1Higham = new H5Gate1Request {
            IsSynthetic = true,
            Cases = new[] {
                new H5Gate1Case {
                    Name = "higham_fp32_dot", OpKind = "fp32_dot", Dtype = "fp32",
                    HighamK = 16, HighamNormBound = 1.0, MinSqnrDb = 40.0, HasMinSqnrOverride = true, MinCosSim = 0.9999,
                    RefFp64 = new[] { 1.0, 2.0, 3.0, 4.0 },
                    PluginA = new[] { 1.0, 2.0, 3.0, 4.0 },
                    PluginB = new[] { 1.0, 2.0, 3.0, 4.0 + 1e-4 }
                }
            }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate1(g1Higham).Context, "GATE1_HIGHAM_BOUND_FAIL"),
            "W3 H5 Gate 1 Higham bound violation caught");

        g1Higham.Cases[0].Dtype = "fp16"; g1Higham.Cases[0].HighamK = 4096;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate1(g1Higham).Context, "HIGHAM_UNSTABLE"),
            "W3 H5 Gate 1 Higham k*u >= 1 caught");

        // 0x7FC01234 poison sentinel via raw f32 bits
        var g1Poison = new H5Gate1Request {
            IsSynthetic = true,
            Cases = new[] {
                new H5Gate1Case {
                    Name = "poison_bits", OpKind = "fp32_dot", Dtype = "fp32",
                    RefFp64 = new[] { 1.0, 2.0 },
                    PluginA = new[] { 1.0, 2.0 },
                    PluginBF32Bits = new[] { H5CrossVendorFourGateService.F32Bits(1.0f), H5CrossVendorFourGateService.PoisonSentinelF32Bits }
                }
            }
        };
        var repPoison = H5CrossVendorFourGateService.RunGate1(g1Poison);
        Check(repPoison.Context.ExitCode == H5ExitCode.NumericalParityFail && W3HasCode(repPoison.Context, "POISON_SENTINEL_LEAK"),
            "W3 H5 Gate 1 0x7FC01234 poison sentinel caught");

        // NaN / Inf rejected
        var g1Inf = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        g1Inf.Cases[1].PluginA[3] = double.PositiveInfinity;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate1(g1Inf).Context, "NON_FINITE"),
            "W3 H5 Gate 1 +Inf rejected");

        var g1Nan = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        g1Nan.Cases[1].PluginB[1] = double.NaN;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate1(g1Nan).Context, "NON_FINITE"),
            "W3 H5 Gate 1 NaN rejected");

        // Per-case FP8 / MX dialect mismatches (exit 4)
        var g1Fp8 = new H5Gate1Request {
            IsSynthetic = true,
            Cases = new[] {
                new H5Gate1Case {
                    Name = "fp8_mismatch", OpKind = "fp8_gemm", Dtype = "fp8_e4m3fn",
                    PluginAFp8Fmt = "fp8_e4m3fn", PluginBFp8Fmt = "fp8_e4m3fnuz",
                    PluginAArch = "gfx1200", PluginBArch = "gfx942",
                    RefFp64 = new[] { 1.0, 2.0 }, PluginA = new[] { 1.0, 2.0 }, PluginB = new[] { 1.0, 2.0 }
                }
            }
        };
        var repFp8 = H5CrossVendorFourGateService.RunGate1(g1Fp8);
        Check(repFp8.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repFp8.Context, "FP8_DIALECT_MISMATCH"),
            "W3 H5 Gate 1 E4M3FN vs FNUZ exit 4");

        var g1Mx = new H5Gate1Request {
            IsSynthetic = true,
            Cases = new[] {
                new H5Gate1Case {
                    Name = "mx_mismatch", OpKind = "int_quant", Dtype = "mxfp4",
                    PluginAMxFmt = "mxfp4", PluginBMxFmt = "nvfp4",
                    RefFp64 = new[] { 1.0, 2.0 }, PluginA = new[] { 1.0, 2.0 }, PluginB = new[] { 1.0, 2.0 }
                }
            }
        };
        var repMx = H5CrossVendorFourGateService.RunGate1(g1Mx);
        Check(repMx.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repMx.Context, "MXFP4_NVFP4_MISMATCH"),
            "W3 H5 Gate 1 MXFP4 vs NVFP4 exit 4");

        // Zero signal energy & allow_zero_signal
        var g1Zero = new H5Gate1Request {
            IsSynthetic = true,
            Cases = new[] {
                new H5Gate1Case {
                    Name = "zero_sig", OpKind = "fp16_gemm", Dtype = "fp16",
                    RefFp64 = new[] { 0.0, 0.0 }, PluginA = new[] { 0.0, 0.0 }, PluginB = new[] { 0.0, 0.0 }
                }
            }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate1(g1Zero).Context, "GATE1_ZERO_SIGNAL_ENERGY"),
            "W3 H5 Gate 1 rejects zero signal energy by default");
        g1Zero.Cases[0].AllowZeroSignal = true;
        Check(H5CrossVendorFourGateService.RunGate1(g1Zero).Passed,
            "W3 H5 Gate 1 accepts zero signal energy when AllowZeroSignal=true");

        // Provenance: attested silicon vs unattested silicon warning
        var g1Sil = H5CrossVendorFourGateService.BuildSampleSuite().Gate1;
        g1Sil.IsSynthetic = false; g1Sil.DataProvenance = "silicon"; g1Sil.DeviceReceiptId = "rcpt-123";
        Check(H5CrossVendorFourGateService.RunGate1(g1Sil).Context.Tags.Contains(H5CrossVendorFourGateService.SiliconTag),
            "W3 H5 Gate 1 attested silicon tagged [SILICON_INPUT]");
        g1Sil.DeviceReceiptId = "";
        Check(W3HasWarn(H5CrossVendorFourGateService.RunGate1(g1Sil).Context, "UNATTESTED_SILICON_TAG"),
            "W3 H5 Gate 1 unattested silicon emits warning and downgrades");
    }

    static void CheckTrackW3H5Gate2EchoQ8Sm75AndWaveU()
    {
        // SHA-256 mismatch
        var g2Sha = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Sha.EchoCases[0].ExpectedSha256 = new string('0', 64);
        var repSha = H5CrossVendorFourGateService.RunGate2(g2Sha);
        Check(repSha.Context.ExitCode == H5ExitCode.TransportOrLatencyFail && W3HasCode(repSha.Context, "SHA256_ECHO_MISMATCH"),
            "W3 H5 Gate 2 SHA-256 echo mismatch exit 2");

        // received_sha256 match
        var g2Recv = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        string goodSha = g2Recv.EchoCases[0].ExpectedSha256;
        g2Recv.EchoCases[0] = new H5EchoCase { Name = "recv_only", ExpectedSha256 = goodSha, ReceivedSha256 = goodSha, NBytes = 4096 };
        Check(H5CrossVendorFourGateService.RunGate2(g2Recv).Passed, "W3 H5 Gate 2 received_sha256 echo pass");

        // Q8_0 wire SHA mismatch & SQNR < 34 dB
        var g2Q8Wire = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Q8Wire.Q8_0Cases[0].ExpectedWireSha256 = new string('f', 64);
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Q8Wire).Context, "Q8_WIRE_SHA256_MISMATCH"),
            "W3 H5 Gate 2 Q8_0 wire SHA-256 mismatch caught");

        var g2Low = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        var r32 = g2Low.Q8_0Cases[0].RefFp32;
        g2Low.Q8_0Cases[0] = new H5Q8_0Case { Name = "noisy", RefFp32 = r32, DequantFp32 = r32.Select(x => x + 0.25).ToArray() };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Low).Context, "Q8_SQNR_BELOW_THRESHOLD"),
            "W3 H5 Gate 2 Q8_0 SQNR < 34 dB fails exit 2");

        // Q8_0 zero energy & NaN
        var g2Zero = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Zero.Q8_0Cases[0] = new H5Q8_0Case { Name = "zero", RefFp32 = new double[32], DequantFp32 = new double[32] };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Zero).Context, "Q8_ZERO_ENERGY"),
            "W3 H5 Gate 2 Q8_0 zero energy caught");

        var g2Nan = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        var badDq = Enumerable.Repeat(1.0, 32).ToArray(); badDq[31] = double.NaN;
        g2Nan.Q8_0Cases[0] = new H5Q8_0Case { Name = "nan_deq", RefFp32 = Enumerable.Repeat(1.0, 32).ToArray(), DequantFp32 = badDq };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Nan).Context, "NON_FINITE"),
            "W3 H5 Gate 2 Q8_0 NaN dequant caught");

        // sm_75 BF16->FP16 unclamped > 32768 fail-closed exit 4
        var g2Unclamped = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Unclamped.Sm75BoundaryChecks.Add(new H5Sm75BoundaryCheck {
            Name = "unclamped_bug", RangePolicy = "DIRECT", DstDtypeEmitted = "fp16",
            Fp32PromotedFlag = false, ClampCount = 0, Bf16Values = new[] { 1.0, 45000.0, -2.0 }
        });
        var repUnc = H5CrossVendorFourGateService.RunGate2(g2Unclamped);
        Check(repUnc.Context.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed && W3HasCode(repUnc.Context, "SM75_UNCLAMPED_BF16_OVERFLOW"),
            "W3 H5 Gate 2 sm_75 unclamped BF16>32768 fails closed exit 4");

        // sm_75 DIAG_CLAMP_32768 / clamp_count > 0 rejected exit 1
        var g2Diag = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Diag.Sm75BoundaryChecks.Add(new H5Sm75BoundaryCheck {
            Name = "diag_clamp", RangePolicy = "DIAG_CLAMP_32768", DstDtypeEmitted = "fp16",
            Fp32PromotedFlag = false, ClampCount = 1, Bf16Values = new[] { 1.0, 40000.0 }
        });
        var repDiag = H5CrossVendorFourGateService.RunGate2(g2Diag);
        Check(repDiag.Context.ExitCode == H5ExitCode.NumericalParityFail && W3HasCode(repDiag.Context, "SM75_DIAG_CLAMP_REJECTED"),
            "W3 H5 Gate 2 sm_75 DIAG_CLAMP_32768 rejected exit 1");

        // sm_75 unexpected clamp <= 32768 & invalid promotion
        var g2Unexp = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Unexp.Sm75BoundaryChecks.Add(new H5Sm75BoundaryCheck {
            Name = "bad_clamp", RangePolicy = "STRICT_FP32_PROMOTE", DstDtypeEmitted = "fp16",
            Fp32PromotedFlag = false, ClampCount = 1, Bf16Values = new[] { 10.0, 32768.0 }
        });
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Unexp).Context, "SM75_UNEXPECTED_CLAMP"),
            "W3 H5 Gate 2 sm_75 unexpected clamp <= 32768 caught");

        var g2InvProm = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2InvProm.Sm75BoundaryChecks.Add(new H5Sm75BoundaryCheck {
            Name = "bad_prom", RangePolicy = "DIRECT", DstDtypeEmitted = "fp32",
            Fp32PromotedFlag = false, ClampCount = 0, Bf16Values = new[] { double.PositiveInfinity }
        });
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2InvProm).Context, "SM75_INVALID_PROMOTION"),
            "W3 H5 Gate 2 sm_75 invalid non-finite promotion fails closed exit 4");

        // Wave U ring-owner advisor: s1 AMD PAL warning + strict enforcement exit 2
        var g2Ring = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Ring.RingOwner = new H5RingOwnerSpec { NodeId = "s1", Backend = "amd_pal", DeviceName = "RX 9060 XT" };
        var repWarn = H5CrossVendorFourGateService.RunGate2(g2Ring, enforceS0RingOwner: false);
        Check(repWarn.Passed && repWarn.Context.Warnings.Count == 1 &&
              repWarn.Context.Warnings[0].Code == "WAVE_U_RING_OWNER_ADVISORY" &&
              repWarn.Context.Warnings[0].Message.Contains("57.50/39.34") &&
              repWarn.Context.Warnings[0].Message.Contains("1.733/1.603"),
            "W3 H5 Gate 2 Wave U s1 AMD PAL warns with exact measured BW numbers");

        var repEnf = H5CrossVendorFourGateService.RunGate2(g2Ring, enforceS0RingOwner: true);
        Check(repEnf.Context.ExitCode == H5ExitCode.TransportOrLatencyFail && W3HasCode(repEnf.Context, "NON_S0_RING_OWNER_FORBIDDEN"),
            "W3 H5 Gate 2 EnforceS0RingOwner=true fails closed exit 2");

        // Latency probe > 30 us, stall timeout >= 50 ms, p95 < p50, TDR exit 3
        var g2Lat = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Lat.LatencyProbe.P95Us = 46.2;
        g2Lat.LatencyProbe.StalledPeerTimeoutMs = 50.0;
        var repLat = H5CrossVendorFourGateService.RunGate2(g2Lat);
        Check(repLat.Context.ExitCode == H5ExitCode.TransportOrLatencyFail &&
              W3HasCode(repLat.Context, "HOP_P95_EXCEEDED") &&
              W3HasCode(repLat.Context, "WDDM_STALL_TIMEOUT_EXCEEDED"),
            "W3 H5 Gate 2 latency >30us and WDDM timeout >=50ms fail exit 2");

        var g2Tdr = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Tdr.LatencyProbe.TdrEvents = 1;
        var repTdr = H5CrossVendorFourGateService.RunGate2(g2Tdr);
        Check(repTdr.Context.ExitCode == H5ExitCode.GpuFaultOrTdr && W3HasCode(repTdr.Context, "WDDM_TDR_EVENT"),
            "W3 H5 Gate 2 TDR event fails exit 3");

        var g2Pct = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2Pct.LatencyProbe.P50Us = 25.0; g2Pct.LatencyProbe.P95Us = 15.0;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2Pct).Context, "INVALID_PERCENTILES"),
            "W3 H5 Gate 2 catches p95 < p50");

        var g2NoRo = H5CrossVendorFourGateService.BuildSampleSuite().Gate2;
        g2NoRo.RingOwner = null;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate2(g2NoRo).Context, "MISSING_RING_OWNER"),
            "W3 H5 Gate 2 catches missing ring_owner");
    }

    static void CheckTrackW3H5Gate3LogitsAndThresholds()
    {
        var g3Small = new H5Gate3Request {
            IsSynthetic = true, NTokens = 16, VocabSize = 4, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new int[16],
            RefLogits = Enumerable.Range(0, 16).Select(_ => new[] { 2.0, 0.0, 0.0, 0.0 }).ToArray(),
            CandLogits = Enumerable.Range(0, 16).Select(_ => new[] { 2.0, 0.0, 0.0, 0.0 }).ToArray()
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3Small, false).Context, "GATE3_STRICT_N_TOKENS_FAIL"),
            "W3 H5 Gate 3 non-1022 rejected in strict mode");
        var repSmallOk = H5CrossVendorFourGateService.RunGate3(g3Small, true);
        Check(repSmallOk.Passed && W3HasWarn(repSmallOk.Context, "GATE3_NON_1022_SUBSET"),
            "W3 H5 Gate 3 non-1022 allowed with warning when AllowNon1022=true");

        // KL soft fail (>2e-3, <=5e-3) & hard fail (>5e-3)
        var g3Kl = new H5Gate3Request {
            IsSynthetic = true, NTokens = 4, VocabSize = 2, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new int[4],
            RefLogits = Enumerable.Range(0, 4).Select(_ => new[] { 1.0, 0.0 }).ToArray(),
            CandLogits = Enumerable.Range(0, 4).Select(_ => new[] { 1.15, 0.0 }).ToArray()
        };
        var repSoft = H5CrossVendorFourGateService.RunGate3(g3Kl, true);
        Check(!repSoft.Passed && !repSoft.HardFailKl && W3HasCode(repSoft.Context, "GATE3_KL_FAIL"),
            "W3 H5 Gate 3 KL soft fail (>2e-3, <=5e-3)");
        g3Kl.CandLogits = Enumerable.Range(0, 4).Select(_ => new[] { 0.0, 1.0 }).ToArray();
        var repHard = H5CrossVendorFourGateService.RunGate3(g3Kl, true);
        Check(!repHard.Passed && repHard.HardFailKl && W3HasCode(repHard.Context, "GATE3_KL_HARD_FAIL"),
            "W3 H5 Gate 3 KL hard fail (>5e-3)");

        // top1 99.0% passes 98.5%, fails 99.5% PP-boundary strict
        const int n = 200;
        var r200 = Enumerable.Range(0, n).Select(_ => new[] { 3.0, 0.0, 0.0, 0.0 }).ToArray();
        var c200 = Enumerable.Range(0, n).Select(_ => new[] { 3.0, 0.0, 0.0, 0.0 }).ToArray();
        for (int i = 0; i < 2; i++) { r200[i] = new[] { 0.001, 0.0, 0.0, 0.0 }; c200[i] = new[] { 0.0, 0.001, 0.0, 0.0 }; }
        var g3Top = new H5Gate3Request {
            IsSynthetic = true, NTokens = n, VocabSize = 4, PpBoundaryStrict = false,
            ClampCount = 0, FaultDelta = 0, TargetTokenIds = new int[n], RefLogits = r200, CandLogits = c200
        };
        var repStd = H5CrossVendorFourGateService.RunGate3(g3Top, true);
        Check(repStd.Passed && Math.Abs(repStd.Top1Agreement - 0.99) < 1e-6, "W3 H5 Gate 3 99% top1 passes standard 98.5%");
        g3Top.PpBoundaryStrict = true;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3Top, true).Context, "GATE3_TOP1_FAIL"),
            "W3 H5 Gate 3 99% top1 fails pp_boundary_strict 99.5%");

        // |dPPL| > 0.5% and clamp_count != 0
        var g3Ppl = new H5Gate3Request {
            IsSynthetic = true, NTokens = 4, VocabSize = 2, ClampCount = 2, FaultDelta = 0,
            TargetTokenIds = new int[4],
            RefLogits = Enumerable.Range(0, 4).Select(_ => new[] { 2.0, 0.0 }).ToArray(),
            CandLogits = Enumerable.Range(0, 4).Select(_ => new[] { 1.9, 0.0 }).ToArray()
        };
        var repPpl = H5CrossVendorFourGateService.RunGate3(g3Ppl, true);
        Check(W3HasCode(repPpl.Context, "GATE3_CLAMP_COUNT_NONZERO") && W3HasCode(repPpl.Context, "GATE3_DELTA_PPL_FAIL"),
            "W3 H5 Gate 3 clamp_count!=0 and |dPPL|>0.5% fail");

        // LogSumExp extreme stability
        var g3Ext = new H5Gate3Request {
            IsSynthetic = true, InputKind = "logits", NTokens = 4, VocabSize = 3, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new int[4],
            RefLogits = Enumerable.Range(0, 4).Select(_ => new[] { 1000.0, 999.0, -1000.0 }).ToArray(),
            CandLogits = Enumerable.Range(0, 4).Select(_ => new[] { 1000.0, 999.0, -1000.0 }).ToArray()
        };
        var repExt = H5CrossVendorFourGateService.RunGate3(g3Ext, true);
        Check(repExt.Passed && repExt.MeanKl == 0.0, "W3 H5 Gate 3 extreme logits stable logsumexp KL=0");

        // Unnormalized log_probs rejected
        var g3BadLp = new H5Gate3Request {
            IsSynthetic = true, InputKind = "log_probs", NTokens = 2, VocabSize = 2, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new[] { 0, 0 },
            RefLogits = new[] { new[] { -0.5, -0.5 }, new[] { -0.5, -0.5 } },
            CandLogits = new[] { new[] { -0.5, -0.5 }, new[] { -0.5, -0.5 } }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3BadLp, true).Context, "UNNORMALIZED_LOG_PROBS"),
            "W3 H5 Gate 3 unnormalized log_probs fail closed");

        var g3PosLp = new H5Gate3Request {
            IsSynthetic = true, InputKind = "log_probs", NTokens = 1, VocabSize = 2, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new[] { 0 },
            RefLogits = new[] { new[] { 0.5, -1.0 } },
            CandLogits = new[] { new[] { 0.5, -1.0 } }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3PosLp, true).Context, "INVALID_LOG_PROB"),
            "W3 H5 Gate 3 positive log_prob rejected");

        var g3BadTgt = new H5Gate3Request {
            IsSynthetic = true, NTokens = 1, VocabSize = 2, ClampCount = 0, FaultDelta = 0,
            TargetTokenIds = new[] { 2 },
            RefLogits = new[] { new[] { 1.0, 0.0 } },
            CandLogits = new[] { new[] { 1.0, 0.0 } }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3BadTgt, true).Context, "TARGET_OUT_OF_RANGE"),
            "W3 H5 Gate 3 target_token_id out of range rejected");

        // fault_delta precedence (exit 3 > NaN exit 1)
        var g3Fault = H5CrossVendorFourGateService.BuildSampleSuite().Gate3;
        g3Fault.FaultDelta = 1;
        g3Fault.RefLogits[0][0] = double.NaN;
        var repFault = H5CrossVendorFourGateService.RunGate3(g3Fault, false);
        Check(repFault.Context.ExitCode == H5ExitCode.GpuFaultOrTdr && W3HasCode(repFault.Context, "GPU_FAULT_DELTA_NONZERO"),
            "W3 H5 Gate 3 fault_delta takes precedence over NaN (exit 3 > 1)");

        // Missing target_token_ids strict vs AllowRefArgmaxTargets
        var g3NoTgt = new H5Gate3Request {
            IsSynthetic = true, NTokens = 2, VocabSize = 2, ClampCount = 0, FaultDelta = 0,
            RefLogits = new[] { new[] { 2.0, 0.0 }, new[] { 0.0, 2.0 } },
            CandLogits = new[] { new[] { 2.0, 0.0 }, new[] { 0.0, 2.0 } }
        };
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate3(g3NoTgt, true).Context, "MISSING_TARGET_TOKEN_IDS"),
            "W3 H5 Gate 3 missing target_token_ids fails strict");
        g3NoTgt.AllowRefArgmaxTargets = true;
        var repArgmax = H5CrossVendorFourGateService.RunGate3(g3NoTgt, true);
        Check(repArgmax.Passed && W3HasWarn(repArgmax.Context, "GATE3_REF_ARGMAX_TARGETS"),
            "W3 H5 Gate 3 AllowRefArgmaxTargets passes with warning");
    }

    static void CheckTrackW3H5Gate4SpeculativeAndCanary()
    {
        var g4Diff = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Diff.DraftsOnTokens[2] = 999;
        g4Diff.DraftsAccepted = 0;
        var repDiff = H5CrossVendorFourGateService.RunGate4(g4Diff);
        Check(repDiff.Context.ExitCode == H5ExitCode.NumericalParityFail &&
              repDiff.Ndiff == 1 && repDiff.FirstDiffIdx == 2 &&
              W3HasCode(repDiff.Context, "GATE4_NDIFF_NONZERO") &&
              W3HasCode(repDiff.Context, "GATE4_NO_DRAFTS_ACCEPTED"),
            "W3 H5 Gate 4 catches ndiff!=0, first_diff_idx, and drafts_accepted==0");

        var g4Len = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Len.DraftsOffTokens = new[] { 101, 202 };
        var repLen = H5CrossVendorFourGateService.RunGate4(g4Len);
        Check(repLen.Ndiff == 4 && repLen.FirstDiffIdx == 2, "W3 H5 Gate 4 length mismatch counted in ndiff");

        var g4Temp = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Temp.Temperature = 0.7;
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate4(g4Temp).Context, "GATE4_NONZERO_TEMP_REJECTED"),
            "W3 H5 Gate 4 rejects T>0");

        var g4Mix = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Mix.MixedTemperature = true;
        g4Mix.DraftTemperature = 1.0;
        g4Mix.VerifyTemperature = 0.5;
        var repMix = H5CrossVendorFourGateService.RunGate4(g4Mix);
        Check(repMix.Context.Findings.Count(f => f.Code == "GATE4_MIXED_TEMP_REJECTED") == 3,
            "W3 H5 Gate 4 rejects mixed_temperature, draft_temperature, verify_temperature");

        var g4Gum = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Gum.GumbelMaxU = new[] { 0.5, 1.0, -0.1, double.NaN };
        g4Gum.Canary8xHashes[7] = H5CrossVendorFourGateService.ComputeSha256Hex(Encoding.UTF8.GetBytes("drift"));
        var repGum = H5CrossVendorFourGateService.RunGate4(g4Gum);
        Check(repGum.Context.Findings.Count(f => f.Code == "GUMBEL_MAX_UNCLAMPED") == 3 &&
              W3HasCode(repGum.Context, "GATE4_CANARY_DRIFT"),
            "W3 H5 Gate 4 catches Gumbel-Max >0x1.fffffep-1f/neg/NaN and canary drift");

        var g4Fault = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4Fault.FaultDelta = 2;
        Check(H5CrossVendorFourGateService.RunGate4(g4Fault).Context.ExitCode == H5ExitCode.GpuFaultOrTdr,
            "W3 H5 Gate 4 fault_delta!=0 returns exit 3");

        var g4CanCnt = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4CanCnt.Canary8xHashes = g4CanCnt.Canary8xHashes.Take(7).ToArray();
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate4(g4CanCnt).Context, "INVALID_CANARY_COUNT"),
            "W3 H5 Gate 4 rejects canary list length != 8");

        var g4CanHex = H5CrossVendorFourGateService.BuildSampleSuite().Gate4;
        g4CanHex.Canary8xHashes[0] = "not-a-hash";
        Check(W3HasCode(H5CrossVendorFourGateService.RunGate4(g4CanHex).Context, "INVALID_CANARY_HASH"),
            "W3 H5 Gate 4 rejects malformed canary SHA-256 hex");
    }

    static void CheckTrackW3H5S4OverlapAndDynamicEnum()
    {
        var s4 = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        var rep = H5CrossVendorFourGateService.RunS4Overlap(s4);
        Check(rep.Passed && rep.CopyOnlyOrdinals.SequenceEqual(new[] { 1 }) && rep.ComputeOrdinals.SequenceEqual(new[] { 0 }),
            "W3 H5 S=4 BMG-G31 dynamic enum copy=[1] compute=[0]");
        Check(rep.Simulation.Label == H5CrossVendorFourGateService.ModelAssumptionTag &&
              !rep.Simulation.IsHardwareMeasurement &&
              Math.Abs(rep.Simulation.SerialMakespanUs - 120.0) < 1e-6 &&
              Math.Abs(rep.Simulation.OverlappedMakespanUs - 90.0) < 1e-6 &&
              Math.Abs(rep.Simulation.SimulatedThroughputGainPct - 33.3333333333333) < 0.01,
            "W3 H5 S=4 simulation timings exact (120->90us, +33.33% [MODEL_ASSUMPTION])");

        // Hardcoded BCS1 & un-enumerated ordinal rejected
        var s4Bcs = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        s4Bcs.HardwareProfile.HardcodedBcs1Assumed = true;
        s4Bcs.HardwareProfile.RequestedCopyOrdinalNames = new[] { "BCS1" };
        s4Bcs.HardwareProfile.RequestedCopyOrdinals = new[] { 2 };
        var repBcs = H5CrossVendorFourGateService.RunS4Overlap(s4Bcs);
        Check(repBcs.Context.ExitCode == H5ExitCode.TransportOrLatencyFail &&
              W3HasCode(repBcs.Context, "HARDCODED_BCS1_REJECTED") &&
              W3HasCode(repBcs.Context, "UNENUMERATED_BCS_ENGINE") &&
              W3HasCode(repBcs.Context, "UNENUMERATED_COPY_ORDINAL"),
            "W3 H5 S=4 rejects hardcoded BCS1 and un-enumerated copy ordinals");

        // Cross-engine RAW hazard caught when dep barrier removed
        var s4Haz = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        s4Haz.Ops.First(o => o.Id == "copy_s0").Deps = Array.Empty<string>();
        var repHaz = H5CrossVendorFourGateService.RunS4Overlap(s4Haz);
        Check(!repHaz.Passed && repHaz.Hazards.Length == 1 && repHaz.Hazards[0].Hazard == "RAW_OR_WAR" &&
              W3HasCode(repHaz.Context, "S4_CROSS_ENGINE_HAZARD"),
            "W3 H5 S=4 catches missing barrier cross-engine RAW/WAR hazard");

        // DAG cycle detection
        var s4Cyc = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        s4Cyc.Ops[0].Deps = new[] { "copy_s0" };
        Check(W3HasCode(H5CrossVendorFourGateService.RunS4Overlap(s4Cyc).Context, "DAG_CYCLE_DETECTED"),
            "W3 H5 S=4 detects DAG cycle");

        // Wrong queue placement (CCS on COPY-only ord=1, BCS on COMPUTE ord=0)
        var s4Q = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        s4Q.Ops[0].Ordinal = 1;
        s4Q.Ops[1].Ordinal = 0;
        var repQ = H5CrossVendorFourGateService.RunS4Overlap(s4Q);
        Check(W3HasCode(repQ.Context, "CCS_ON_NON_COMPUTE_QUEUE") && W3HasCode(repQ.Context, "BCS_ON_WRONG_QUEUE"),
            "W3 H5 S=4 catches CCS on COPY-only and BCS on COMPUTE");

        // strict_s4 requires 4 subtiles; token parity ndiff!=0 fails exit 1
        var s4Tok = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        s4Tok.NumSubtiles = 2;
        s4Tok.OverlappedTokens = new[] { 10, 99, 30, 40 };
        var repTok = H5CrossVendorFourGateService.RunS4Overlap(s4Tok);
        Check(W3HasCode(repTok.Context, "S4_REQUIRED") && W3HasCode(repTok.Context, "S4_OVERLAP_NDIFF_NONZERO"),
            "W3 H5 S=4 enforces num_subtiles=4 and overlapped token ndiff=0");

        // WAW hazard across CCS (ord=0) and BCS (ord=1) with no barrier
        var s4Waw = H5CrossVendorFourGateService.BuildSampleSuite().S4Overlap;
        var copy0 = s4Waw.Ops.First(o => o.Id == "copy_s0");
        copy0.Mode = "write";
        copy0.Deps = Array.Empty<string>();
        var repWaw = H5CrossVendorFourGateService.RunS4Overlap(s4Waw);
        Check(repWaw.Hazards.Any(h => h.Hazard == "WAW") && W3HasCode(repWaw.Context, "S4_CROSS_ENGINE_HAZARD"),
            "W3 H5 S=4 catches cross-engine WAW hazard");
    }

    static void CheckTrackW3H5JsonBinaryAndPathSafety()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "arcane_w3_h5_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try {
            double[] refVals = { 1.5, -2.5, 3.25, 4.0 };
            var refBytes = new byte[refVals.Length * 8];
            for (int i = 0; i < refVals.Length; i++) Buffer.BlockCopy(BitConverter.GetBytes(refVals[i]), 0, refBytes, i * 8, 8);
            File.WriteAllBytes(Path.Combine(tempDir, "ref.f64"), refBytes);
            string refSha = H5CrossVendorFourGateService.ComputeSha256Hex(refBytes);

            var candBytes = new byte[refVals.Length * 4];
            for (int i = 0; i < refVals.Length; i++) Buffer.BlockCopy(BitConverter.GetBytes((float)refVals[i]), 0, candBytes, i * 4, 4);
            File.WriteAllBytes(Path.Combine(tempDir, "cand.f32"), candBytes);

            var truncBytes = new byte[candBytes.Length - 1];
            Buffer.BlockCopy(candBytes, 0, truncBytes, 0, truncBytes.Length);
            File.WriteAllBytes(Path.Combine(tempDir, "trunc.f32"), truncBytes);

            var poisonBytes = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(1.0f), 0, poisonBytes, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(H5CrossVendorFourGateService.PoisonSentinelF32Bits), 0, poisonBytes, 4, 4);
            File.WriteAllBytes(Path.Combine(tempDir, "poison.f32"), poisonBytes);

            string okJson = W3Json(new {
                is_synthetic = true,
                gate1 = new {
                    is_synthetic = true,
                    cases = new object[] {
                        new {
                            name = "bin_ok", op_kind = "fp32_dot", dtype = "fp32",
                            ref_fp64 = new { file = "ref.f64", format = "f64", count = 4, sha256 = refSha },
                            plugin_a = new { file = "cand.f32", format = "f32", count = 4 },
                            plugin_b = new { file = "cand.f32", format = "f32", count = 4 }
                        }
                    }
                }
            });
            var g1Only = new H5SuiteOptions { SelectedGates = H5CrossVendorFourGateService.ParseGatesArg("1") };
            var repOk = H5CrossVendorFourGateService.EvaluateSuiteJson(okJson, tempDir, g1Only);
            Check(repOk.Passed, "W3 H5 JSON binary f64/f32 load with SHA-256 passes");

            string truncJson = okJson.Replace("cand.f32", "trunc.f32");
            var repTrunc = H5CrossVendorFourGateService.EvaluateSuiteJson(truncJson, tempDir, g1Only);
            Check(repTrunc.ExitCode == H5ExitCode.NumericalParityFail &&
                  repTrunc.Findings.Any(f => f.Code == "TRUNCATED_BINARY"),
                "W3 H5 JSON truncated binary fails closed");

            string poisonJson = W3Json(new {
                is_synthetic = true,
                gate1 = new {
                    is_synthetic = true,
                    cases = new object[] {
                        new {
                            name = "bin_poison", op_kind = "fp32_dot", dtype = "fp32",
                            ref_fp64 = new[] { 1.0, 2.0 },
                            plugin_a = new[] { 1.0, 2.0 },
                            plugin_b = new { file = "poison.f32", format = "f32", count = 2 }
                        }
                    }
                }
            });
            var repP = H5CrossVendorFourGateService.EvaluateSuiteJson(poisonJson, tempDir, g1Only);
            Check(repP.Findings.Any(f => f.Code == "POISON_SENTINEL_LEAK"),
                "W3 H5 JSON binary poison.f32 sentinel 0x7FC01234 caught");

            string travJson = okJson.Replace("cand.f32", "../escape.f32");
            var repTrav = H5CrossVendorFourGateService.EvaluateSuiteJson(travJson, tempDir, g1Only);
            Check(repTrav.Findings.Any(f => f.Code == "PATH_TRAVERSAL_BLOCKED"),
                "W3 H5 JSON binary path traversal blocked");

            // Bool disallowed as number + missing section
            string boolJson = W3Json(new {
                is_synthetic = true,
                gate4 = new {
                    temperature = false, drafts_accepted = true, fault_delta = 0,
                    drafts_on_tokens = new[] { 1 }, drafts_off_tokens = new[] { 1 }
                }
            });
            var repBool = H5CrossVendorFourGateService.EvaluateSuiteJson(boolJson, null, null);
            Check(repBool.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed &&
                  repBool.Findings.Any(f => f.Code == "INVALID_NUMBER") &&
                  repBool.Findings.Any(f => f.Code == "INVALID_INT") &&
                  repBool.Findings.Any(f => f.Code == "MISSING_SECTION"),
                "W3 H5 JSON disallows bool as number and catches missing sections");

            // Malformed JSON -> exit 4
            var repBad = H5CrossVendorFourGateService.EvaluateSuiteJson("{not-json");
            Check(repBad.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed &&
                  repBad.Findings.Any(f => f.Code == "INPUT_LOAD_FAIL"),
                "W3 H5 malformed JSON returns exit 4");
        } finally {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // =========================================================================
    // Part 2 — I7 Tests
    // =========================================================================

    static void CheckTrackW3I7SecurityRedactionAndLoopback()
    {
        Check(I7BlackBoxConformanceService.SchemaVersion == "xecores_compat_v1" &&
              I7BlackBoxConformanceService.SchemaStatus == "[SCHEMA_PROPOSAL]" &&
              I7BlackBoxConformanceService.NumMultiImages == 17,
            "W3 I7 schema & fixture constants match kit");

        // Secret argv flag rejection without echoing secret
        const string secret = "tok_test_SUPER_SECRET_987654321";
        foreach (string flag in new[] { "--api-key", "--token", "--bearer-token", "--auth-token" }) {
            string msg = I7BlackBoxConformanceService.RejectSecretArgvFlags(new[] { flag, secret });
            Check(msg != null && !msg.Contains(secret), "W3 I7 rejects argv secret flag " + flag + " without echo");
        }
        Check(I7BlackBoxConformanceService.RejectSecretArgvFlags(new[] { "--auth-token-file", "t.txt" }) == null,
            "W3 I7 allows --auth-token-file");

        // Secret redactor
        var red = new I7SecretRedactor(new[] { secret, "ab" });
        string scrubbed = red.Redact("hdr Authorization: Bearer " + secret + " x-api-key: ab sk-1234567890abcdef http://u:p@127.0.0.1:8001");
        Check(!scrubbed.Contains(secret) && !scrubbed.Contains("u:p@") && !scrubbed.Contains("sk-1234567890abcdef") && !scrubbed.Contains("x-api-key: ab"),
            "W3 I7 SecretRedactor scrubs exact/short/bearer/api-key/sk-/userinfo secrets");

        // Loopback enforcement (AllowRemoteEndpoint = false by default)
        var reqDefault = new I7ConformanceRequest();
        Check(!reqDefault.AllowRemoteEndpoint, "W3 I7 AllowRemoteEndpoint defaults strictly to false");
        Check(I7BlackBoxConformanceService.ValidateBaseUrl("http://127.0.0.1:8001", false).IsLoopback, "W3 I7 allows 127.0.0.1 loopback");
        Check(I7BlackBoxConformanceService.ValidateBaseUrl("http://[::1]:8001/api", false).BasePath == "/api", "W3 I7 allows ::1 loopback and trims base_path");
        Check(I7BlackBoxConformanceService.ValidateBaseUrl("http://localhost:8001", false).IsLoopback, "W3 I7 allows localhost loopback");

        foreach (string badUrl in new[] {
            "http://192.0.2.1:8001",
            "http://0.0.0.0:8001",
            "http://example.com:8001",
            "http://[::ffff:127.0.0.1]:8001",
            "file:///etc/passwd",
            "http://user:" + secret + "@127.0.0.1:8001",
            "http://127.0.0.1:8001?foo=bar",
            "http://127.0.0.1:8001#frag",
            "http://127.0.0.1:99999"
        }) {
            bool blocked = false;
            string errMsg = "";
            try { I7BlackBoxConformanceService.ValidateBaseUrl(badUrl, false, red); }
            catch (I7HarnessUsageException ex) { blocked = true; errMsg = ex.Message; }
            Check(blocked && !errMsg.Contains(secret), "W3 I7 blocks unsafe URL without secret echo: " + (badUrl.Contains(secret) ? "<userinfo-url>" : badUrl));
        }

        // allowRemote=true permits remote hosts
        var remoteParsed = I7BlackBoxConformanceService.ValidateBaseUrl("https://example.com:8443", true);
        Check(!remoteParsed.IsLoopback && remoteParsed.Origin == "https://example.com:8443", "W3 I7 allowRemote=true permits remote HTTPS");

        // Auth token file loader
        string tf = Path.GetTempFileName();
        try {
            File.WriteAllText(tf, "  " + secret + "\n", Encoding.UTF8);
            string warn;
            Check(I7BlackBoxConformanceService.LoadAuthTokenFile(tf, out warn) == secret, "W3 I7 LoadAuthTokenFile reads valid token");
            File.WriteAllText(tf, "line1\nline2", Encoding.UTF8);
            bool multiThrew = false;
            try { I7BlackBoxConformanceService.LoadAuthTokenFile(tf, out warn); } catch (I7HarnessUsageException) { multiThrew = true; }
            Check(multiThrew, "W3 I7 LoadAuthTokenFile rejects multi-line token");
            File.WriteAllText(tf, "   \n", Encoding.UTF8);
            bool emptyThrew = false;
            try { I7BlackBoxConformanceService.LoadAuthTokenFile(tf, out warn); } catch (I7HarnessUsageException) { emptyThrew = true; }
            Check(emptyThrew, "W3 I7 LoadAuthTokenFile rejects whitespace-only file");
        } finally {
            try { File.Delete(tf); } catch { }
        }

        // TemperatureToBucket
        Check(I7BlackBoxConformanceService.TemperatureToBucket(0.0) == "T=0" &&
              I7BlackBoxConformanceService.TemperatureToBucket(0.7) == "T>0", "W3 I7 TemperatureToBucket separates T=0 and T>0");
        bool negThrew = false;
        try { I7BlackBoxConformanceService.TemperatureToBucket(-0.1); } catch (I7MixedBucketException) { negThrew = true; }
        Check(negThrew, "W3 I7 TemperatureToBucket rejects negative temp");
        bool nanTempThrew = false;
        try { I7BlackBoxConformanceService.TemperatureToBucket(double.NaN); } catch (I7MixedBucketException) { nanTempThrew = true; }
        Check(nanTempThrew, "W3 I7 TemperatureToBucket rejects NaN temp");
        string missWarn;
        bool missFileThrew = false;
        try { I7BlackBoxConformanceService.LoadAuthTokenFile(Path.Combine(Path.GetTempPath(), "no_such_w3_tok_" + Guid.NewGuid().ToString("N")), out missWarn); }
        catch (I7HarnessUsageException) { missFileThrew = true; }
        Check(missFileThrew, "W3 I7 LoadAuthTokenFile rejects missing file");
    }

    static void CheckTrackW3I7Png17FixturesAndSchema()
    {
        byte[][] pngs = I7BlackBoxConformanceService.Generate17PngFixtures();
        Check(pngs.Length == 17, "W3 I7 generates 17 PNG fixtures");
        var uniq = new HashSet<string>(StringComparer.Ordinal);
        bool allValid = true;
        for (int i = 0; i < pngs.Length; i++) {
            uniq.Add(Convert.ToBase64String(pngs[i]));
            int w, h; byte bd, ct; string err;
            if (!I7BlackBoxConformanceService.ValidatePngFixture(pngs[i], out w, out h, out bd, out ct, out err) ||
                w != 4 || h != 4 || bd != 8 || ct != 2) {
                allValid = false;
            }
        }
        Check(allValid && uniq.Count == 17, "W3 I7 all 17 pure-C# RFC1950 PNG fixtures valid and distinct (4x4 RGB8)");

        // Corrupt CRC byte caught
        byte[] badCrc = (byte[])pngs[0].Clone();
        badCrc[badCrc.Length - 1] ^= 0xFF;
        int w2, h2; byte bd2, ct2; string err2;
        Check(!I7BlackBoxConformanceService.ValidatePngFixture(badCrc, out w2, out h2, out bd2, out ct2, out err2) &&
              err2.Contains("CRC-32"), "W3 I7 ValidatePngFixture catches corrupted CRC-32");

        // Corrupt Adler-32 inside IDAT caught (re-sign IDAT CRC so zlib check triggers)
        byte[] idatTest = (byte[])pngs[0].Clone();
        int idatPos = 8 + 12 + 13; // IHDR len=13 + 12 overhead
        int idatLen = (idatTest[idatPos] << 24) | (idatTest[idatPos + 1] << 16) | (idatTest[idatPos + 2] << 8) | idatTest[idatPos + 3];
        idatTest[idatPos + 8 + idatLen - 1] ^= 0x55;
        uint newCrc = I7BlackBoxConformanceService.ComputeCrc32(idatTest, idatPos + 4, 4 + idatLen);
        idatTest[idatPos + 8 + idatLen] = (byte)((newCrc >> 24) & 0xFF);
        idatTest[idatPos + 9 + idatLen] = (byte)((newCrc >> 16) & 0xFF);
        idatTest[idatPos + 10 + idatLen] = (byte)((newCrc >> 8) & 0xFF);
        idatTest[idatPos + 11 + idatLen] = (byte)(newCrc & 0xFF);
        Check(!I7BlackBoxConformanceService.ValidatePngFixture(idatTest, out w2, out h2, out bd2, out ct2, out err2) &&
              err2.Contains("Adler-32"), "W3 I7 ValidatePngFixture catches corrupted zlib Adler-32");

        // Data URI prefix
        Check(I7BlackBoxConformanceService.MakeTinyPngDataUri(0).StartsWith("data:image/png;base64,iVBOR", StringComparison.Ordinal),
            "W3 I7 MakeTinyPngDataUri emits valid PNG base64 URI");

        // JSON Schema validator on beta_calc
        var schema = I7BlackBoxConformanceService.BuildBetaCalcParamsSchema();
        var good = new Dictionary<string, object>(StringComparer.Ordinal) { ["a"] = 5, ["b"] = 4.5, ["op"] = "mul" };
        Check(I7BlackBoxConformanceService.ValidateJsonSchema(good, schema).Count == 0, "W3 I7 ValidateJsonSchema accepts valid beta_calc args");

        var missing = new Dictionary<string, object>(StringComparer.Ordinal) { ["a"] = 5 };
        Check(I7BlackBoxConformanceService.ValidateJsonSchema(missing, schema).Count >= 2, "W3 I7 ValidateJsonSchema catches missing required fields");

        var extra = new Dictionary<string, object>(StringComparer.Ordinal) { ["a"] = 1, ["b"] = 2, ["op"] = "add", ["x"] = 9 };
        Check(I7BlackBoxConformanceService.ValidateJsonSchema(extra, schema).Any(e => e.Contains("additional")),
            "W3 I7 ValidateJsonSchema rejects additionalProperties");

        var badBool = new Dictionary<string, object>(StringComparer.Ordinal) { ["a"] = true, ["b"] = 2, ["op"] = "pow" };
        var bbErrs = I7BlackBoxConformanceService.ValidateJsonSchema(badBool, schema);
        Check(bbErrs.Count == 2, "W3 I7 ValidateJsonSchema rejects bool-as-number and invalid enum");

        // Reasoning & unparsed tool markup detectors
        Check(I7BlackBoxConformanceService.ContainsReasoningOrThinkLeak("<think>x</think>") != null &&
              I7BlackBoxConformanceService.ContainsReasoningOrThinkLeak("plain text", new[] { "I7_THINK_X" }) == null &&
              I7BlackBoxConformanceService.ContainsReasoningOrThinkLeak("leak I7_THINK_X", new[] { "I7_THINK_X" }) != null,
            "W3 I7 reasoning/think leak detection works");
        Check(I7BlackBoxConformanceService.ContainsUnparsedToolMarkup("<tool_call>foo</tool_call>") &&
              !I7BlackBoxConformanceService.ContainsUnparsedToolMarkup("clean prose"),
            "W3 I7 unparsed tool markup detection works");
    }

    static void CheckTrackW3I7FaultDeltaAndSseHelpers()
    {
        var p0 = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["faults_before"] = 2, ["faults_after"] = 2 });
        Check(p0.Status == "PASS" && p0.FaultDelta == 0, "W3 I7 ParseFaultDeltaPayload before==after PASS");
        var p2 = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["faults_before"] = 1, ["faults_after"] = 3 });
        Check(p2.Status == "FAIL" && p2.FaultDelta == 2, "W3 I7 ParseFaultDeltaPayload nonzero delta FAIL");
        var pBack = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["faults_before"] = 3, ["faults_after"] = 1 });
        Check(pBack.Status == "FAIL" && pBack.Message.Contains("backwards"), "W3 I7 ParseFaultDeltaPayload catches backwards counter");
        var pMis = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["faults_before"] = 0, ["faults_after"] = 2, ["fault_delta"] = 0 });
        Check(pMis.Status == "FAIL" && pMis.Message.Contains("mismatch"), "W3 I7 ParseFaultDeltaPayload catches explicit delta mismatch");
        var pNeg = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["fault_delta"] = -1 });
        Check(pNeg.Status == "FAIL", "W3 I7 ParseFaultDeltaPayload catches negative fault_delta");
        var pMiss = I7BlackBoxConformanceService.ParseFaultDeltaPayload(new Dictionary<string, object> { ["foo"] = "bar" });
        Check(pMiss.Status == "FAIL", "W3 I7 ParseFaultDeltaPayload rejects missing counters");

        // SSE stream parser: ping-only gap exceeded
        string pingSse = ": ping\n\n: ping\n\n: ping\n\n";
        var pingRes = I7BlackBoxConformanceService.ParseSseStreamText(pingSse, new double[] { 0, 0, 200, 200, 600, 600 }, 500.0);
        Check(pingRes.CommentPings == 3 && pingRes.JsonEvents == 0 && pingRes.GapExceeded,
            "W3 I7 ParseSseStreamText detects : ping-only gap exceeding threshold");

        // SSE stream parser: valid JSON + [DONE]
        string goodSse = ": ping\n\ndata: {\"ok\":1}\n\ndata: [DONE]\n\n";
        var goodRes = I7BlackBoxConformanceService.ParseSseStreamText(goodSse, new double[] { 0, 0, 50, 50, 100, 100 }, 500.0);
        Check(goodRes.CommentPings == 1 && goodRes.JsonEvents == 1 && goodRes.DoneSeen && !goodRes.GapExceeded,
            "W3 I7 ParseSseStreamText parses ping + JSON + [DONE]");

        var malRes = I7BlackBoxConformanceService.ParseSseStreamText("data: {broken\n\ndata: [DONE]\n\n");
        Check(malRes.MalformedDataEvents == 1 && malRes.JsonEvents == 0 && malRes.DoneSeen,
            "W3 I7 ParseSseStreamText counts malformed JSON frames");

        var arrSchema = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["type"] = "array",
            ["items"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "string", ["minLength"] = 2 }
        };
        Check(I7BlackBoxConformanceService.ValidateJsonSchema(new object[] { "ok", "yes" }, arrSchema).Count == 0 &&
              I7BlackBoxConformanceService.ValidateJsonSchema(new object[] { "x" }, arrSchema).Count == 1,
            "W3 I7 ValidateJsonSchema checks array items and minLength");
        var intSchema = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "integer" };
        Check(I7BlackBoxConformanceService.ValidateJsonSchema(5, intSchema).Count == 0 &&
              I7BlackBoxConformanceService.ValidateJsonSchema(true, intSchema).Count == 1 &&
              I7BlackBoxConformanceService.ValidateJsonSchema(1.5, intSchema).Count == 1,
            "W3 I7 ValidateJsonSchema integer rejects bool and float");
    }

    sealed class W3MockConfig
    {
        internal string RequireAuthToken { get; set; }
        internal bool EchoSecretInBody { get; set; }
        internal bool IgnoreToolChoiceChat { get; set; }
        internal bool WrongToolNameChat { get; set; }
        internal bool EmptyToolArgsAnth { get; set; }
        internal bool EmptyToolArgsChat { get; set; }
        internal bool UnparsedToolMarkupChat { get; set; }
        internal bool AllowNonexistentTool { get; set; }
        internal bool Drop17thImageWithMeta { get; set; }
        internal bool Drop17thImageNoMeta { get; set; }
        internal bool Http503DeadlockOn17Images { get; set; }
        internal bool Clean400CapOn17Images { get; set; }
        internal bool SsePingOnlyHang { get; set; }
        internal bool SseMissingDone { get; set; }
        internal double? ReportWrongTemperature { get; set; }
        internal bool LeakReasoningIntoToolJson { get; set; }
        internal bool DropReasoningHistory { get; set; }
        internal bool DivergentDualReasoning { get; set; }
        internal bool LeakThinkWhenDisabled { get; set; }
        internal bool DisableResponses { get; set; }
        internal bool RedirectAll { get; set; }
        internal bool ReturnProgressUnsupported { get; set; }
        internal bool OmitUsageAndImageMeta { get; set; }
    }

    sealed class W3I7MockHandler : HttpMessageHandler
    {
        readonly W3MockConfig cfg;
        bool deadlocked;
        static readonly JavaScriptSerializer Ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        internal W3I7MockHandler(W3MockConfig cfg) { this.cfg = cfg ?? new W3MockConfig(); }

        static HttpResponseMessage JsonResp(int status, object obj)
        {
            return new HttpResponseMessage((HttpStatusCode)status) {
                Content = new StringContent(Ser.Serialize(obj), Encoding.UTF8, "application/json")
            };
        }

        static int CountImages(object[] msgs)
        {
            int count = 0;
            foreach (var mObj in msgs) {
                var m = mObj as IDictionary<string, object>;
                if (m != null && m.TryGetValue("content", out object cObj) && cObj is object[] parts) {
                    foreach (var pObj in parts) {
                        var p = pObj as IDictionary<string, object>;
                        if (p != null && p.TryGetValue("type", out object t) && (Equals(t, "image_url") || Equals(t, "image")))
                            count++;
                    }
                }
            }
            return count;
        }

        static int ReasoningWords(object[] msgs)
        {
            int words = 0;
            foreach (var mObj in msgs) {
                var m = mObj as IDictionary<string, object>;
                if (m == null || !Equals(m.ContainsKey("role") ? m["role"] : null, "assistant")) continue;
                string r = (m.ContainsKey("reasoning_content") ? m["reasoning_content"] as string : null);
                if (string.IsNullOrEmpty(r)) r = (m.ContainsKey("reasoning") ? m["reasoning"] as string : null);
                if (!string.IsNullOrEmpty(r)) words += r.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
            }
            return words;
        }

        static string ExtractMarker(object[] msgs)
        {
            foreach (var mObj in msgs) {
                var m = mObj as IDictionary<string, object>;
                if (m == null || !Equals(m.ContainsKey("role") ? m["role"] : null, "assistant")) continue;
                foreach (string k in new[] { "reasoning_content", "reasoning" }) {
                    string txt = m.ContainsKey(k) ? m[k] as string : null;
                    if (string.IsNullOrEmpty(txt)) continue;
                    foreach (string tok in txt.Replace(":", " ").Replace(".", " ").Split(' ')) {
                        if (tok.StartsWith("I7_THINK_", StringComparison.Ordinal)) return tok;
                    }
                }
            }
            return null;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (cfg.RedirectAll) {
                var redir = new HttpResponseMessage(HttpStatusCode.Found);
                redir.Headers.Location = new Uri("http://192.0.2.1/steal?token=bad");
                return redir;
            }

            string provided = "";
            if (request.Headers.TryGetValues("x-api-key", out var xk)) provided = xk.FirstOrDefault() ?? "";
            else if (request.Headers.Authorization != null && string.Equals(request.Headers.Authorization.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
                provided = request.Headers.Authorization.Parameter ?? "";

            if (cfg.RequireAuthToken != null && provided != cfg.RequireAuthToken)
                return JsonResp(401, new { error = new { type = "authentication_error", message = "Invalid API token" } });

            string path = request.RequestUri.AbsolutePath;
            if (request.Method == HttpMethod.Get) {
                if (path == "/health") return JsonResp(200, new { status = "ok", version = "mock-1.0" });
                if (path == "/v1/models") return JsonResp(200, new { @object = "list", data = new[] { new { id = "mock-model-7b" } } });
                return JsonResp(404, new { error = new { message = "not found" } });
            }

            string rawBody = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : "{}";
            var body = Ser.DeserializeObject(rawBody) as IDictionary<string, object> ?? new Dictionary<string, object>(StringComparer.Ordinal);

            if (path == "/v1/chat/completions") return HandleChat(body, provided);
            if (path == "/v1/messages") return HandleMessages(body, provided);
            if (path == "/v1/messages/count_tokens") return JsonResp(200, new { input_tokens = 27 });
            if (path == "/v1/responses") {
                if (cfg.DisableResponses) return JsonResp(404, new { error = new { message = "responses disabled" } });
                return HandleResponses(body, provided);
            }
            return JsonResp(404, new { error = new { message = "not found" } });
        }

        HttpResponseMessage HandleChat(IDictionary<string, object> body, string secret)
        {
            double reqTemp = body.ContainsKey("temperature") ? Convert.ToDouble(body["temperature"]) : 0.0;
            double repTemp = cfg.ReportWrongTemperature.HasValue ? cfg.ReportWrongTemperature.Value : reqTemp;
            var msgs = body.ContainsKey("messages") ? (body["messages"] as object[] ?? Array.Empty<object>()) : Array.Empty<object>();
            int imgCount = CountImages(msgs);

            if (deadlocked && imgCount >= 1)
                return JsonResp(503, new { error = new { type = "service_unavailable", message = "vision pool deadlocked" } });

            if (body.ContainsKey("stream") && Equals(body["stream"], true)) {
                if (cfg.ReturnProgressUnsupported && body.ContainsKey("return_progress") && Equals(body["return_progress"], true))
                    return JsonResp(400, new { error = new { message = "Unknown field: return_progress" } });
                if (cfg.SsePingOnlyHang) {
                    return new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new SlowPingSseContent()
                    };
                }
                var sb = new StringBuilder();
                sb.Append(": ping\n\n");
                if (body.ContainsKey("return_progress") && Equals(body["return_progress"], true)) {
                    sb.Append("data: ").Append(Ser.Serialize(new { prompt_progress = new { total = 100, cache = 10, processed = 50, time_ms = 12 } })).Append("\n\n");
                    sb.Append("data: ").Append(Ser.Serialize(new { prompt_progress = new { total = 100, cache = 10, processed = 100, time_ms = 20 } })).Append("\n\n");
                }
                string txt = (cfg.EchoSecretInBody && !string.IsNullOrEmpty(secret)) ? ("Hello " + secret) : "Hello world";
                sb.Append("data: ").Append(Ser.Serialize(new { id = "c1", choices = new[] { new { index = 0, delta = new { content = txt }, finish_reason = (string)null } } })).Append("\n\n");
                sb.Append("data: ").Append(Ser.Serialize(new { id = "c1", choices = new[] { new { index = 0, delta = new { }, finish_reason = "stop" } } })).Append("\n\n");
                if (!cfg.SseMissingDone) sb.Append("data: [DONE]\n\n");
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(sb.ToString(), Encoding.UTF8, "text/event-stream")
                };
            }

            if (imgCount >= 17) {
                if (cfg.Http503DeadlockOn17Images) {
                    deadlocked = true;
                    return JsonResp(503, new { error = new { message = "vision slot exhausted" } });
                }
                if (cfg.Clean400CapOn17Images)
                    return JsonResp(400, new { error = new { type = "invalid_request_error", message = "Maximum 16 images allowed per request." } });
            }

            int effImgs = imgCount;
            bool includeImgMeta = !cfg.OmitUsageAndImageMeta;
            if (imgCount >= 17 && cfg.Drop17thImageWithMeta) effImgs = 16;
            else if (imgCount >= 17 && cfg.Drop17thImageNoMeta) { effImgs = 16; includeImgMeta = false; }

            if (body.TryGetValue("tool_choice", out object tcObj) && tcObj is IDictionary<string, object> tc &&
                Equals(tc.ContainsKey("type") ? tc["type"] : null, "function")) {
                var fnReq = tc.ContainsKey("function") ? tc["function"] as IDictionary<string, object> : null;
                string forced = fnReq != null && fnReq.ContainsKey("name") ? fnReq["name"] as string : null;
                var tools = body.ContainsKey("tools") ? (body["tools"] as object[] ?? Array.Empty<object>()) : Array.Empty<object>();
                bool known = tools.OfType<IDictionary<string, object>>().Any(t =>
                    t.TryGetValue("function", out object fo) && fo is IDictionary<string, object> fd &&
                    Equals(fd.ContainsKey("name") ? fd["name"] : null, forced));
                if (!known) {
                    if (!cfg.AllowNonexistentTool)
                        return JsonResp(400, new { error = new { type = "invalid_request_error", message = "Unknown tool: " + forced } });
                    forced = "alpha_lookup";
                }
                if (cfg.IgnoreToolChoiceChat) {
                    return JsonResp(200, new {
                        id = "chat_1", temperature = repTemp,
                        choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content = "hello" } } },
                        usage = new { prompt_tokens = 20, completion_tokens = 2 }
                    });
                }
                if (cfg.UnparsedToolMarkupChat) {
                    return JsonResp(200, new {
                        id = "chat_1", temperature = repTemp,
                        choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content = "<tool_call>\nfunction lookup_port with parameter service=\"http\"\n</tool_call>" } } },
                        usage = new { prompt_tokens = 20, completion_tokens = 12 }
                    });
                }
                string retName = cfg.WrongToolNameChat ? "alpha_lookup" : forced;
                string argsStr = cfg.EmptyToolArgsChat ? "{}"
                    : cfg.LeakReasoningIntoToolJson ? Ser.Serialize(new { a = 5, b = 4, op = "mul", note = "<think>I7_THINK_GAMMA_915 leaked</think>" })
                    : retName == "alpha_lookup" ? Ser.Serialize(new { key = "status" })
                    : Ser.Serialize(new { a = 5, b = 4, op = "mul" });
                return JsonResp(200, new {
                    id = "chat_tc", temperature = repTemp,
                    choices = new[] {
                        new {
                            index = 0, finish_reason = "tool_calls",
                            message = new {
                                role = "assistant", content = "",
                                reasoning_content = "Calculated operands cleanly.",
                                reasoning = cfg.DivergentDualReasoning ? "Different reasoning text." : "Calculated operands cleanly.",
                                tool_calls = new[] { new { id = "call_1", type = "function", function = new { name = retName, arguments = argsStr } } }
                            }
                        }
                    },
                    usage = new { prompt_tokens = 40, completion_tokens = 10 }
                });
            }

            int rWords = cfg.DropReasoningHistory ? 0 : ReasoningWords(msgs);
            string marker = (cfg.DropReasoningHistory || cfg.OmitUsageAndImageMeta) ? null : ExtractMarker(msgs);
            bool disabled = (body.ContainsKey("think") && Equals(body["think"], false)) ||
                            (body.ContainsKey("reasoning_effort") && Equals(body["reasoning_effort"], "none")) ||
                            (body.TryGetValue("chat_template_kwargs", out object ctk) && ctk is IDictionary<string, object> ctd &&
                             ctd.ContainsKey("enable_thinking") && Equals(ctd["enable_thinking"], false));
            string content = (disabled && cfg.LeakThinkWhenDisabled) ? "<think>should not appear</think> OK"
                : marker != null ? marker
                : (cfg.EchoSecretInBody && !string.IsNullOrEmpty(secret)) ? ("OK leaked=" + secret + " Bearer " + secret + " x-api-key: " + secret)
                : "OK";
            var msgObj = new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "assistant", ["content"] = content };
            if (!disabled) {
                msgObj["reasoning_content"] = "Verified.";
                msgObj["reasoning"] = cfg.DivergentDualReasoning ? "Divergent thought." : "Verified.";
            }
            var resp = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["id"] = "chat_ok", ["temperature"] = repTemp,
                ["choices"] = new[] { new { index = 0, finish_reason = "stop", message = msgObj } }
            };
            if (!cfg.OmitUsageAndImageMeta) {
                var usage = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["prompt_tokens"] = 16 + rWords + effImgs * 20,
                    ["completion_tokens"] = 4
                };
                if (imgCount > 0 && includeImgMeta) usage["images_processed"] = effImgs;
                resp["usage"] = usage;
            }
            return JsonResp(200, resp);
        }

        HttpResponseMessage HandleMessages(IDictionary<string, object> body, string secret)
        {
            if (body.TryGetValue("tool_choice", out object tcObj) && tcObj is IDictionary<string, object> tc &&
                Equals(tc.ContainsKey("type") ? tc["type"] : null, "tool")) {
                object inp = cfg.EmptyToolArgsAnth ? (object)new Dictionary<string, object>() : new { a = 1, b = 2, op = "add" };
                return JsonResp(200, new {
                    id = "msg_1", type = "message", role = "assistant", stop_reason = "tool_use",
                    content = new[] { new { type = "tool_use", id = "toolu_1", name = tc["name"], input = inp } },
                    usage = new { input_tokens = 30, output_tokens = 12 }
                });
            }
            string txt = (cfg.EchoSecretInBody && !string.IsNullOrEmpty(secret)) ? ("OK " + secret) : "OK";
            return JsonResp(200, new {
                id = "msg_basic", type = "message", role = "assistant", stop_reason = "end_turn",
                content = new[] { new { type = "text", text = txt } },
                usage = new { input_tokens = 14, output_tokens = 2 }
            });
        }

        HttpResponseMessage HandleResponses(IDictionary<string, object> body, string secret)
        {
            if (body.ContainsKey("stream") && Equals(body["stream"], true)) {
                string txt = (cfg.EchoSecretInBody && !string.IsNullOrEmpty(secret)) ? ("4 " + secret) : "4";
                var sse = "event: response.created\ndata: {\"type\":\"response.created\",\"response\":{\"id\":\"resp_1\",\"status\":\"in_progress\"}}\n\n" +
                          "event: response.output_text.delta\ndata: " + Ser.Serialize(new { type = "response.output_text.delta", delta = txt }) + "\n\n" +
                          "event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"id\":\"resp_1\",\"status\":\"completed\",\"usage\":{\"input_tokens\":10,\"output_tokens\":2}}}\n\n";
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
                };
            }
            if (body.TryGetValue("tool_choice", out object tcObj) && tcObj is IDictionary<string, object> tc &&
                Equals(tc.ContainsKey("type") ? tc["type"] : null, "function")) {
                return JsonResp(200, new {
                    id = "resp_tc_1", status = "completed",
                    output = new[] { new { type = "function_call", call_id = "call_r1", name = tc["name"], arguments = Ser.Serialize(new { a = 3, b = 4, op = "add" }) } },
                    usage = new { input_tokens = 22, output_tokens = 10 }
                });
            }
            return JsonResp(200, new {
                id = "resp_ok_1", status = "completed",
                output = new[] { new { type = "message", role = "assistant", content = new[] { new { type = "output_text", text = "4" } } } },
                usage = new { input_tokens = 12, output_tokens = 1 }
            });
        }

        sealed class SlowPingSseContent : HttpContent
        {
            internal SlowPingSseContent()
            {
                Headers.TryAddWithoutValidation("Content-Type", "text/event-stream");
            }
            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                return Task.FromResult<Stream>(new SlowPingStream());
            }
            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                using (var src = new SlowPingStream())
                    await src.CopyToAsync(stream).ConfigureAwait(false);
            }
            protected override bool TryComputeLength(out long length) { length = 0; return false; }

            sealed class SlowPingStream : Stream
            {
                static readonly byte[] Ping = Encoding.UTF8.GetBytes(": ping\n\n");
                int sent;
                int offset;
                public override bool CanRead => true;
                public override bool CanSeek => false;
                public override bool CanWrite => false;
                public override long Length => throw new NotSupportedException();
                public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
                public override void Flush() { }
                public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
                public override void SetLength(long value) => throw new NotSupportedException();
                public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
                public override int Read(byte[] buffer, int offset, int count)
                {
                    if (sent >= 30) return 0;
                    if (this.offset == 0) Thread.Sleep(50);
                    int n = Math.Min(count, Ping.Length - this.offset);
                    Buffer.BlockCopy(Ping, this.offset, buffer, offset, n);
                    this.offset += n;
                    if (this.offset >= Ping.Length) { this.offset = 0; sent++; }
                    return n;
                }
                public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                {
                    if (sent >= 30) return 0;
                    if (this.offset == 0) await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                    int n = Math.Min(count, Ping.Length - this.offset);
                    Buffer.BlockCopy(Ping, this.offset, buffer, offset, n);
                    this.offset += n;
                    if (this.offset >= Ping.Length) { this.offset = 0; sent++; }
                    return n;
                }
            }
        }
    }

    static I7CheckResult W3FindCheck(I7ConformanceReceipt receipt, string id, string bucket = null)
    {
        return receipt.Checks.FirstOrDefault(c => c.Id == id && (bucket == null || c.SamplingBucket == bucket));
    }

    static void CheckTrackW3I7MockServerCompliantAndDualBucket()
    {
        var handler = new W3I7MockHandler(new W3MockConfig());
        var req = new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001",
            EngineLabel = "mock-compliant",
            FaultDeltaPayload = new Dictionary<string, object> { ["faults_before"] = 0, ["faults_after"] = 0, ["source"] = "mock_aer" },
            DeterministicReceipt = true,
            Strict = true,
            SseMaxJsonGapSeconds = 0.5,
            HttpHandler = handler
        };
        var r1 = I7BlackBoxConformanceService.Evaluate(req);
        var r2 = I7BlackBoxConformanceService.Evaluate(req);
        string j1 = r1.ToCanonicalJson();
        string j2 = r2.ToCanonicalJson();
        Check(r1.ExitCode == 0 && r1.OverallStatus == "PASS", "W3 I7 compliant mock PASS strict exit=0");
        Check(j1 == j2, "W3 I7 deterministic receipt is byte-for-byte identical");
        Check(I7BlackBoxConformanceService.ValidateReceiptNoMixedBuckets(j1).Count == 0, "W3 I7 compliant receipt passes mixed-bucket audit");
        Check(r1.Checks.All(c => c.Status == "PASS"), "W3 I7 every check PASS on compliant mock");
        Check(r1.HardwareAndFaultReceipt.FaultDelta == 0, "W3 I7 fault_delta==0 verified");

        // Omitted FAULT_DELTA -> PASS_WITH_UNMEASURED (never fabricated 0)
        var rUnm = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", SseMaxJsonGapSeconds = 0.5, HttpHandler = new W3I7MockHandler(new W3MockConfig())
        });
        Check(rUnm.ExitCode == 0 && rUnm.OverallStatus == "PASS_WITH_UNMEASURED" &&
              rUnm.HardwareAndFaultReceipt.Status == "NOT_MEASURED" && !rUnm.HardwareAndFaultReceipt.FaultDelta.HasValue,
            "W3 I7 omitted FAULT_DELTA is strictly NOT_MEASURED (never fabricated)");

        // Non-zero FAULT_DELTA -> FAIL
        var rFd = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001",
            FaultDeltaJson = "{\"faults_before\":1,\"faults_after\":3}",
            SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig())
        });
        Check(rFd.ExitCode == 1 && rFd.OverallStatus == "FAIL" && rFd.HardwareAndFaultReceipt.FaultDelta == 2,
            "W3 I7 nonzero FAULT_DELTA fails receipt");

        // Dual bucket separation
        var rDual = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", DualBucket = true, SampledTemperature = 0.8,
            SseMaxJsonGapSeconds = 0.5, HttpHandler = new W3I7MockHandler(new W3MockConfig())
        });
        Check(rDual.ExitCode == 0 && rDual.Buckets.Keys.OrderBy(x => x).SequenceEqual(new[] { "T=0", "T>0" }) &&
              I7BlackBoxConformanceService.ValidateReceiptNoMixedBuckets(rDual.ToCanonicalJson()).Count == 0,
            "W3 I7 dual-bucket keeps T=0 and T>0 strictly separated");

        // Tampered mixed-bucket receipt rejected
        var tamperedObj = (IDictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(r1.ToCanonicalJson());
        var firstChk = (IDictionary<string, object>)((object[])tamperedObj["checks"])[0];
        firstChk["sampling_bucket"] = "T=0";
        firstChk["temperature"] = 0.7;
        tamperedObj["combined_tok_s"] = 42.0;
        var errs = I7BlackBoxConformanceService.ValidateReceiptNoMixedBuckets(tamperedObj);
        Check(errs.Any(e => e.Contains("MIXED_BUCKET")) && errs.Any(e => e.Contains("combined_tok_s")),
            "W3 I7 ValidateReceiptNoMixedBuckets catches mixed temp and forbidden aggregate");
        Check(I7BlackBoxConformanceService.ValidateReceiptOnly(j1).ExitCode == 0 &&
              I7BlackBoxConformanceService.ValidateReceiptOnly("{\"schema_version\":\"bad\"}").ExitCode == 1,
            "W3 I7 ValidateReceiptOnly accepts valid receipt and rejects bad schema");
    }

    static void CheckTrackW3I7MockServerToolReasoningAndVisionFaults()
    {
        // Ignored tool choice + nonexistent tool accepted
        var rIgn = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 2, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { IgnoreToolChoiceChat = true, AllowNonexistentTool = true })
        });
        var cIgn = W3FindCheck(rIgn, "chat_named_tool_choice");
        Check(rIgn.ExitCode == 1 && cIgn.FailureCodes.Contains("IGNORED_TOOL_CHOICE") && cIgn.FailureCodes.Contains("NONEXISTENT_TOOL_NOT_REJECTED"),
            "W3 I7 detects ignored tool_choice and unrejected nonexistent tool");

        // Wrong tool name
        var rWrong = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { WrongToolNameChat = true })
        });
        Check(W3FindCheck(rWrong, "chat_named_tool_choice").FailureCodes.Contains("IGNORED_TOOL_CHOICE"),
            "W3 I7 detects wrong forced tool name");

        // Empty tool args + honest agnes_anth caveat (STILL FAILS!)
        var rAgnes = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            KnownCaveats = new[] { "agnes_anth" },
            HttpHandler = new W3I7MockHandler(new W3MockConfig { EmptyToolArgsAnth = true, EmptyToolArgsChat = true })
        });
        var cAnth = W3FindCheck(rAgnes, "anthropic_named_tool_choice");
        Check(cAnth.Status == "FAIL" && cAnth.FailureCodes.Contains("EMPTY_TOOL_ARGS") &&
              cAnth.Caveats.Any(c => c.IndexOf("agnes", StringComparison.OrdinalIgnoreCase) >= 0) &&
              W3FindCheck(rAgnes, "chat_named_tool_choice").FailureCodes.Contains("EMPTY_TOOL_ARGS"),
            "W3 I7 empty {} tool args FAIL with honest agnes_anth caveat (never masked)");

        // Unparsed <tool_call> markup
        var rMarkup = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { UnparsedToolMarkupChat = true })
        });
        Check(W3FindCheck(rMarkup, "chat_named_tool_choice").FailureCodes.Contains("UNPARSED_TOOL_CALL_MARKUP"),
            "W3 I7 detects unparsed <tool_call> markup");

        // 17th image silent drop (with and without metadata)
        foreach (var cfg in new[] {
            new W3MockConfig { Drop17thImageWithMeta = true },
            new W3MockConfig { Drop17thImageNoMeta = true }
        }) {
            var rDrop = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
                BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
                HttpHandler = new W3I7MockHandler(cfg)
            });
            Check(W3FindCheck(rDrop, "vision_multi_image_17").FailureCodes.Contains("SILENT_IMAGE_DROP"),
                "W3 I7 detects silent 17th-image drop (meta=" + cfg.Drop17thImageWithMeta + ")");
        }

        // 17th image 503 + deadlock vs clean 400 cap
        var r503 = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { Http503DeadlockOn17Images = true })
        });
        var c503 = W3FindCheck(r503, "vision_multi_image_17");
        Check(c503.FailureCodes.Contains("HTTP_503_IMAGE_CAP") && c503.FailureCodes.Contains("POST_17IMG_DEADLOCK"),
            "W3 I7 detects 17-image HTTP 503 and post-stress deadlock");

        var r400 = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { Clean400CapOn17Images = true })
        });
        var c400 = W3FindCheck(r400, "vision_multi_image_17");
        Check(r400.ExitCode == 0 && c400.Status == "PASS" && Equals(c400.Details["mode"], "clean_400_cap_rejection"),
            "W3 I7 accepts clean 17-image HTTP 400 cap with healthy follow-up");

        // Reasoning faults: leak into tool JSON, silent drop, divergent dual, <think> when disabled
        var rLeak = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { LeakReasoningIntoToolJson = true })
        });
        Check(W3FindCheck(rLeak, "chat_named_tool_choice").FailureCodes.Contains("REASONING_LEAK_IN_TOOL_JSON") &&
              W3FindCheck(rLeak, "chat_preserve_thinking_dual_reasoning").FailureCodes.Contains("REASONING_LEAK_IN_TOOL_JSON"),
            "W3 I7 detects reasoning leak inside tool JSON");

        var rDropR = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { DropReasoningHistory = true })
        });
        Check(W3FindCheck(rDropR, "chat_preserve_thinking_dual_reasoning").FailureCodes.Contains("REASONING_SILENTLY_DROPPED"),
            "W3 I7 detects silently dropped reasoning history");

        var rDiv = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { DivergentDualReasoning = true })
        });
        Check(W3FindCheck(rDiv, "chat_preserve_thinking_dual_reasoning").FailureCodes.Contains("DUAL_REASONING_MISMATCH"),
            "W3 I7 detects divergent dual reasoning fields");

        var rDis = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { LeakThinkWhenDisabled = true })
        });
        Check(W3FindCheck(rDis, "chat_reasoning_disable_no_500").FailureCodes.Contains("THINK_TAG_LEAK_WHEN_DISABLED"),
            "W3 I7 detects <think> leak when reasoning disabled");
    }

    static void CheckTrackW3I7MockServerSseRedirectSecretAndOptional()
    {
        // SSE : ping-only hang
        var rHang = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseTimeoutSeconds = 1.5, SseMaxJsonGapSeconds = 0.25,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { SsePingOnlyHang = true })
        });
        var cHang = W3FindCheck(rHang, "sse_ping_vs_real_json");
        Check(cHang.Status == "FAIL" && cHang.FailureCodes.Contains("SSE_PING_ONLY_HANG") &&
              Convert.ToInt32(cHang.Details["comment_ping_count"]) > 0 &&
              Convert.ToInt32(cHang.Details["real_json_event_count"]) == 0,
            "W3 I7 catches SSE : ping-only hang (Codex timer trap)");

        // SSE missing [DONE]
        var rNoDone = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { SseMissingDone = true })
        });
        Check(W3FindCheck(rNoDone, "sse_ping_vs_real_json").FailureCodes.Contains("SSE_MISSING_DONE"),
            "W3 I7 catches SSE missing [DONE]");

        // Wrong reported temperature
        var rTemp = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", Temperature = 0.0, ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { ReportWrongTemperature = 0.7 })
        });
        Check(W3FindCheck(rTemp, "chat_basic_and_bucket").FailureCodes.Contains("SAMPLING_BUCKET_MISMATCH"),
            "W3 I7 detects sampling bucket mismatch");

        // Secret redaction end-to-end
        const string sec = "tok_w3_SECRET_END2END_778899";
        var rSec = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", AuthToken = sec, ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { RequireAuthToken = sec, EchoSecretInBody = true })
        });
        string rSecJson = rSec.ToCanonicalJson(new I7SecretRedactor(new[] { sec }));
        Check(rSec.ExitCode == 0 && !rSecJson.Contains(sec) && Equals(rSec.Provenance["auth_configured"], true),
            "W3 I7 scrubs echoed secret token completely from receipt");

        // Redirect blocked
        var rRedir = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { RedirectAll = true })
        });
        Check(rRedir.ExitCode == 1 && W3FindCheck(rRedir, "chat_basic_and_bucket").FailureCodes.Contains("REDIRECT_BLOCKED"),
            "W3 I7 blocks HTTP 302 redirect");

        // Optional /v1/responses SKIP + return_progress fallback + omitted usage NOT_MEASURED
        var rOpt = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig {
                DisableResponses = true, ReturnProgressUnsupported = true, OmitUsageAndImageMeta = true
            })
        });
        Check(rOpt.ExitCode == 0 &&
              W3FindCheck(rOpt, "responses_api_optional").Status == "SKIP" &&
              W3FindCheck(rOpt, "sse_ping_vs_real_json").Status == "PASS" &&
              Equals(W3FindCheck(rOpt, "sse_ping_vs_real_json").Details["return_progress_supported"], false) &&
              W3FindCheck(rOpt, "vision_multi_image_17").Status == "NOT_MEASURED" &&
              W3FindCheck(rOpt, "chat_preserve_thinking_dual_reasoning").Status == "NOT_MEASURED",
            "W3 I7 handles optional responses SKIP, return_progress fallback, and unmeasured usage honestly");

        // RequireResponses=true turns 404 into FAIL
        var rReq = I7BlackBoxConformanceService.Evaluate(new I7ConformanceRequest {
            BaseUrl = "http://127.0.0.1:8001", ToolTrials = 1, RequireResponses = true, SseMaxJsonGapSeconds = 0.5,
            HttpHandler = new W3I7MockHandler(new W3MockConfig { DisableResponses = true })
        });
        Check(rReq.ExitCode == 1 && W3FindCheck(rReq, "responses_shape").Status == "FAIL",
            "W3 I7 RequireResponses=true fails on HTTP 404");
    }

    // =========================================================================
    // Part 3 — ArcaneWorkbenchServices Facade & Dispose Guards
    // =========================================================================

    static void CheckTrackW3WorkbenchFacadeIntegration()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane_w3_facade_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(tempRoot)) {
                // H5 facade pass
                var h5Pass = svc.EvaluateCrossVendorFourGate(H5CrossVendorFourGateService.BuildSampleSuite());
                Check(h5Pass.Passed && h5Pass.ExitCode == H5ExitCode.Pass, "W3 Facade EvaluateCrossVendorFourGate PASS");

                // H5 facade Wave U s1 ring-owner warning
                var s1Req = H5CrossVendorFourGateService.BuildSampleSuite();
                s1Req.Gate2.RingOwner = new H5RingOwnerSpec { NodeId = "s1", Backend = "amd_pal", DeviceName = "RX 9060 XT" };
                var h5Warn = svc.EvaluateCrossVendorFourGate(s1Req);
                Check(h5Warn.Passed && h5Warn.Warnings.Any(w => w.Code == "WAVE_U_RING_OWNER_ADVISORY"),
                    "W3 Facade EvaluateCrossVendorFourGate surfaces Wave U s1 warning");

                // H5 facade JSON malformed -> exit 4
                var h5Bad = svc.EvaluateCrossVendorFourGateJson("{broken");
                Check(!h5Bad.Passed && h5Bad.ExitCode == H5ExitCode.UnsupportedDtypeFailClosed,
                    "W3 Facade EvaluateCrossVendorFourGateJson fails closed on malformed JSON");

                // I7 facade sync & async pass
                var i7Pass = svc.EvaluateBlackBoxConformance(new I7ConformanceRequest {
                    BaseUrl = "http://127.0.0.1:8001", SseMaxJsonGapSeconds = 0.5,
                    FaultDeltaJson = "{\"fault_delta\":0}",
                    HttpHandler = new W3I7MockHandler(new W3MockConfig())
                });
                Check(i7Pass.ExitCode == 0 && i7Pass.OverallStatus == "PASS",
                    "W3 Facade EvaluateBlackBoxConformance PASS");

                var i7Async = svc.EvaluateBlackBoxConformanceAsync(new I7ConformanceRequest {
                    BaseUrl = "http://127.0.0.1:8001", SseMaxJsonGapSeconds = 0.5,
                    HttpHandler = new W3I7MockHandler(new W3MockConfig())
                }).GetAwaiter().GetResult();
                Check(i7Async.ExitCode == 0 && i7Async.OverallStatus == "PASS_WITH_UNMEASURED",
                    "W3 Facade EvaluateBlackBoxConformanceAsync PASS_WITH_UNMEASURED");

                // I7 facade blocks non-loopback by default
                var i7Rem = svc.EvaluateBlackBoxConformance(new I7ConformanceRequest {
                    BaseUrl = "http://192.0.2.1:8001"
                });
                Check(i7Rem.ExitCode == 2 && i7Rem.OverallStatus == "FAIL",
                    "W3 Facade EvaluateBlackBoxConformance blocks non-loopback by default");
            }

            // Dispose guards on all 4 new Wave W3 facade methods
            Func<Action, bool> throwsDisposed = act => {
                try { act(); return false; } catch (ObjectDisposedException) { return true; }
            };
            Check(throwsDisposed(() => svc.EvaluateCrossVendorFourGate(H5CrossVendorFourGateService.BuildSampleSuite())),
                "W3 Facade Dispose guard on EvaluateCrossVendorFourGate");
            Check(throwsDisposed(() => svc.EvaluateCrossVendorFourGateJson("{}")),
                "W3 Facade Dispose guard on EvaluateCrossVendorFourGateJson");
            Check(throwsDisposed(() => svc.EvaluateBlackBoxConformance(new I7ConformanceRequest())),
                "W3 Facade Dispose guard on EvaluateBlackBoxConformance");
            Check(throwsDisposed(() => svc.EvaluateBlackBoxConformanceAsync(new I7ConformanceRequest()).GetAwaiter().GetResult()),
                "W3 Facade Dispose guard on EvaluateBlackBoxConformanceAsync");
        } finally {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
