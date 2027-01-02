// Pure C# 7.3 / .NET Framework 4.x port of h5_cross_vendor_4gate_ref/h5_4gate_runner.py (MIT-0)
// Backlog H5: Hybrid Cross-Vendor 4-Gate Parity Suite + S=4 CCS/BCS Overlap + Dynamic COPY-Ordinal Enum
//
// Software parity runner, fail-closed policy verifier, and analytical S=4 overlap simulator.
// Synthetic fixtures from BuildSampleSuite() and s4_overlap simulation timings are tagged
// [MODEL_ASSUMPTION] (is_hardware_measurement = false). Never cite as native GPU silicon data.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal enum H5ExitCode
    {
        Pass = 0,
        NumericalParityFail = 1,
        TransportOrLatencyFail = 2,
        GpuFaultOrTdr = 3,
        UnsupportedDtypeFailClosed = 4
    }

    internal sealed class H5Finding
    {
        internal string Gate { get; set; } = "";
        internal string Code { get; set; } = "";
        internal H5ExitCode ExitCode { get; set; }
        internal string Message { get; set; } = "";
        internal Dictionary<string, object> Detail { get; set; }

        internal object ToPublicJsonObject()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["gate"] = Gate,
                ["code"] = Code,
                ["exit_code"] = (int)ExitCode,
                ["message"] = Message
            };
            if (Detail != null && Detail.Count > 0)
                d["detail"] = Detail;
            return d;
        }
    }

    internal sealed class H5Warning
    {
        internal string Gate { get; set; } = "";
        internal string Code { get; set; } = "";
        internal string Message { get; set; } = "";
        internal Dictionary<string, object> Detail { get; set; }

        internal object ToPublicJsonObject()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["gate"] = Gate,
                ["code"] = Code,
                ["message"] = Message
            };
            if (Detail != null && Detail.Count > 0)
                d["detail"] = Detail;
            return d;
        }
    }

    internal sealed class H5GateContext
    {
        internal string GateName { get; }
        internal List<H5Finding> Findings { get; } = new List<H5Finding>();
        internal List<H5Warning> Warnings { get; } = new List<H5Warning>();
        internal HashSet<string> Tags { get; } = new HashSet<string>(StringComparer.Ordinal);
        internal H5ExitCode ExitCode { get; private set; } = H5ExitCode.Pass;
        internal bool Passed => ExitCode == H5ExitCode.Pass;

        internal H5GateContext(string gateName)
        {
            GateName = gateName ?? "unknown";
        }

        internal void Fail(H5ExitCode exitCode, string code, string message, Dictionary<string, object> detail = null)
        {
            if (H5CrossVendorFourGateService.Severity(exitCode) > H5CrossVendorFourGateService.Severity(ExitCode))
                ExitCode = exitCode;
            Findings.Add(new H5Finding {
                Gate = GateName,
                Code = code ?? "UNKNOWN",
                ExitCode = exitCode,
                Message = H5CrossVendorFourGateService.ScrubText(message ?? ""),
                Detail = detail
            });
        }

        internal void Warn(string code, string message, Dictionary<string, object> detail = null)
        {
            Warnings.Add(new H5Warning {
                Gate = GateName,
                Code = code ?? "WARN",
                Message = H5CrossVendorFourGateService.ScrubText(message ?? ""),
                Detail = detail
            });
        }

        internal void Tag(string label)
        {
            if (!string.IsNullOrEmpty(label))
                Tags.Add(label);
        }
    }

    internal sealed class H5HandshakeRequest
    {
        internal string Magic { get; set; } = H5CrossVendorFourGateService.HandshakeMagicStr;
        internal uint? MagicU32 { get; set; }
        internal int AbiMajor { get; set; } = H5CrossVendorFourGateService.HandshakeAbiMajor;
        internal int AbiMinor { get; set; }
        internal int? EndianTagInt { get; set; }
        internal string EndianTagHex { get; set; } = "0x0102";
        internal string SrcVendor { get; set; } = "";
        internal string DstVendor { get; set; } = "";
        internal string SrcArch { get; set; } = "";
        internal string DstArch { get; set; } = "";
        internal string SrcDtype { get; set; } = "";
        internal string DstDtype { get; set; } = "";
        internal string SrcFp8Fmt { get; set; } = "none";
        internal string DstFp8Fmt { get; set; } = "none";
        internal string SrcMxFmt { get; set; } = "none";
        internal string DstMxFmt { get; set; } = "none";
        internal string RangePolicy { get; set; } = "";
        internal string TransportTier { get; set; } = "";
        internal double SpinCapMs { get; set; }
        internal string Os { get; set; } = "linux";
        internal bool CrossRc { get; set; }
    }

    internal sealed class H5HandshakeReport
    {
        internal bool Passed { get; set; }
        internal string Src { get; set; }
        internal string Dst { get; set; }
        internal string TransportTier { get; set; }
        internal string RangePolicy { get; set; }
        internal double? SpinCapMs { get; set; }
        internal bool? CrossRc { get; set; }
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["src"] = Src,
                ["dst"] = Dst,
                ["transport_tier"] = TransportTier,
                ["range_policy"] = RangePolicy,
                ["spin_cap_ms"] = SpinCapMs,
                ["cross_rc"] = CrossRc
            };
        }
    }

    internal sealed class H5Gate1Case
    {
        internal string Name { get; set; } = "";
        internal string OpKind { get; set; } = "";
        internal string Dtype { get; set; } = "";
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal string PluginAFp8Fmt { get; set; } = "none";
        internal string PluginBFp8Fmt { get; set; } = "none";
        internal string PluginAMxFmt { get; set; } = "none";
        internal string PluginBMxFmt { get; set; } = "none";
        internal string PluginAArch { get; set; } = "generic";
        internal string PluginBArch { get; set; } = "generic";
        internal double[] RefFp64 { get; set; }
        internal double[] PluginA { get; set; }
        internal double[] PluginB { get; set; }
        internal uint[] PluginAF32Bits { get; set; }
        internal uint[] PluginBF32Bits { get; set; }
        internal bool AllowZeroSignal { get; set; }
        internal bool HasMinSqnrOverride { get; set; }
        internal double? MinSqnrDb { get; set; }
        internal double? MinCosSim { get; set; }
        internal bool HasMaxUlpOverride { get; set; }
        internal int? MaxUlp { get; set; }
        internal int? HighamK { get; set; }
        internal double? HighamNormBound { get; set; }
    }

    internal sealed class H5Gate1Request
    {
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal IList<H5Gate1Case> Cases { get; set; } = new List<H5Gate1Case>();
    }

    internal sealed class H5Gate1VectorMetrics
    {
        internal double MaxAbs { get; set; }
        internal int MaxUlpF32 { get; set; }
        internal double SqnrDb { get; set; }
        internal double CosSim { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["max_abs"] = H5CrossVendorFourGateService.SafeJsonNumber(MaxAbs),
                ["max_ulp_f32"] = MaxUlpF32,
                ["sqnr_db"] = double.IsInfinity(SqnrDb) ? (object)"inf" : (double.IsNaN(SqnrDb) ? (object)null : Math.Round(SqnrDb, 4)),
                ["cos_sim"] = double.IsNaN(CosSim) ? (object)null : Math.Round(CosSim, 10)
            };
        }
    }

    internal sealed class H5Gate1CaseReport
    {
        internal string Name { get; set; } = "";
        internal bool Passed { get; set; }
        internal string Reason { get; set; }
        internal string OpKind { get; set; }
        internal string Dtype { get; set; }
        internal int NElems { get; set; }
        internal string DataProvenance { get; set; }
        internal double? HighamBound { get; set; }
        internal H5Gate1VectorMetrics PluginA { get; set; }
        internal H5Gate1VectorMetrics PluginB { get; set; }
        internal double AVsBMaxAbs { get; set; }
        internal int AVsBMaxUlpF32 { get; set; }

        internal object ToPublicJsonObject()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = Name,
                ["passed"] = Passed
            };
            if (Reason != null) {
                d["reason"] = Reason;
                return d;
            }
            d["op_kind"] = OpKind;
            d["dtype"] = Dtype;
            d["n_elems"] = NElems;
            d["data_provenance"] = DataProvenance;
            d["higham_bound"] = HighamBound;
            d["plugin_a"] = PluginA?.ToPublicJsonObject();
            d["plugin_b"] = PluginB?.ToPublicJsonObject();
            d["a_vs_b"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["max_abs"] = H5CrossVendorFourGateService.SafeJsonNumber(AVsBMaxAbs),
                ["max_ulp_f32"] = AVsBMaxUlpF32
            };
            return d;
        }
    }

    internal sealed class H5Gate1Report
    {
        internal bool Passed { get; set; }
        internal int CaseCount { get; set; }
        internal H5Gate1CaseReport[] Cases { get; set; } = Array.Empty<H5Gate1CaseReport>();
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["case_count"] = CaseCount,
                ["cases"] = (Cases ?? Array.Empty<H5Gate1CaseReport>()).Select(c => c.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class H5RingOwnerSpec
    {
        internal string NodeId { get; set; } = "";
        internal string Backend { get; set; } = "";
        internal string DeviceName { get; set; } = "";
    }

    internal sealed class H5EchoCase
    {
        internal string Name { get; set; } = "";
        internal string ExpectedSha256 { get; set; } = "";
        internal byte[] Payload { get; set; }
        internal string ReceivedSha256 { get; set; }
        internal int? NBytes { get; set; }
    }

    internal sealed class H5Q8_0Case
    {
        internal string Name { get; set; } = "";
        internal double[] RefFp32 { get; set; }
        internal byte[] QsBytes { get; set; }
        internal byte[] DFp16Bytes { get; set; }
        internal string ExpectedWireSha256 { get; set; }
        internal double[] DequantFp32 { get; set; }
    }

    internal sealed class H5Sm75BoundaryCheck
    {
        internal string Name { get; set; } = "";
        internal string RangePolicy { get; set; } = "";
        internal string DstDtypeEmitted { get; set; } = "";
        internal bool Fp32PromotedFlag { get; set; }
        internal int ClampCount { get; set; }
        internal double[] Bf16Values { get; set; }
    }

    internal sealed class H5LatencyProbe
    {
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal double P50Us { get; set; }
        internal double P95Us { get; set; }
        internal double? StalledPeerTimeoutMs { get; set; }
        internal int TdrEvents { get; set; }
    }

    internal sealed class H5Gate2Request
    {
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal H5RingOwnerSpec RingOwner { get; set; }
        internal IList<H5EchoCase> EchoCases { get; set; } = new List<H5EchoCase>();
        internal IList<H5Q8_0Case> Q8_0Cases { get; set; } = new List<H5Q8_0Case>();
        internal IList<H5Sm75BoundaryCheck> Sm75BoundaryChecks { get; set; } = new List<H5Sm75BoundaryCheck>();
        internal H5LatencyProbe LatencyProbe { get; set; }
    }

    internal sealed class H5EchoCaseReport
    {
        internal string Name { get; set; } = "";
        internal int? NBytes { get; set; }
        internal string ExpectedSha256 { get; set; } = "";
        internal string ActualSha256 { get; set; } = "";
        internal bool Passed { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = Name,
                ["n_bytes"] = NBytes,
                ["expected_sha256"] = ExpectedSha256,
                ["actual_sha256"] = ActualSha256,
                ["passed"] = Passed
            };
        }
    }

    internal sealed class H5Q8_0CaseReport
    {
        internal string Name { get; set; } = "";
        internal int NElems { get; set; }
        internal double SqnrDb { get; set; }
        internal double MinSqnrDb { get; set; } = H5CrossVendorFourGateService.Gate2MinQ8SqnrDb;
        internal string WireSha256 { get; set; }
        internal bool Passed { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = Name,
                ["n_elems"] = NElems,
                ["sqnr_db"] = double.IsInfinity(SqnrDb) ? (object)"inf" : (double.IsNaN(SqnrDb) ? (object)null : Math.Round(SqnrDb, 4)),
                ["min_sqnr_db"] = MinSqnrDb,
                ["wire_sha256"] = WireSha256,
                ["passed"] = Passed
            };
        }
    }

    internal sealed class H5Sm75BoundaryReport
    {
        internal string Name { get; set; } = "";
        internal double MaxAbs { get; set; }
        internal bool NonFinite { get; set; }
        internal bool NeedsFp32Promotion { get; set; }
        internal string DstDtypeEmitted { get; set; } = "";
        internal bool Fp32PromotedFlag { get; set; }
        internal int ClampCount { get; set; }
        internal bool Passed { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = Name,
                ["max_abs"] = double.IsInfinity(MaxAbs) ? (object)"inf" : H5CrossVendorFourGateService.SafeJsonNumber(MaxAbs),
                ["non_finite"] = NonFinite,
                ["needs_fp32_promotion"] = NeedsFp32Promotion,
                ["dst_dtype_emitted"] = DstDtypeEmitted,
                ["fp32_promoted_flag"] = Fp32PromotedFlag,
                ["clamp_count"] = ClampCount,
                ["passed"] = Passed
            };
        }
    }

    internal sealed class H5RingOwnerReport
    {
        internal string NodeId { get; set; }
        internal string Backend { get; set; }
        internal string DeviceName { get; set; }
        internal string RecommendedOwner { get; set; } = "s0 (intel_l0_neo)";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["node_id"] = NodeId,
                ["backend"] = Backend,
                ["device_name"] = DeviceName,
                ["recommended_owner"] = RecommendedOwner,
                ["wave_u_ref_gbps"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["s0_b70_neo"] = new[] { H5CrossVendorFourGateService.WaveUB70NeoH2DGbps, H5CrossVendorFourGateService.WaveUB70NeoD2HGbps },
                    ["s1_amd_pal"] = new[] { H5CrossVendorFourGateService.WaveUAmdPalH2DGbps, H5CrossVendorFourGateService.WaveUAmdPalD2HGbps }
                }
            };
        }
    }

    internal sealed class H5LatencyProbeReport
    {
        internal double? P50Us { get; set; }
        internal double? P95Us { get; set; }
        internal double MaxAllowedUs { get; set; } = H5CrossVendorFourGateService.Gate2MaxHopUs;
        internal double? StalledPeerTimeoutMs { get; set; }
        internal int? TdrEvents { get; set; }
        internal string DataProvenance { get; set; }
        internal string Label { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["p50_us"] = P50Us,
                ["p95_us"] = P95Us,
                ["max_allowed_us"] = MaxAllowedUs,
                ["stalled_peer_timeout_ms"] = StalledPeerTimeoutMs,
                ["tdr_events"] = TdrEvents,
                ["data_provenance"] = DataProvenance,
                ["label"] = Label
            };
        }
    }

    internal sealed class H5Gate2Report
    {
        internal bool Passed { get; set; }
        internal H5RingOwnerReport RingOwner { get; set; }
        internal H5EchoCaseReport[] EchoCases { get; set; } = Array.Empty<H5EchoCaseReport>();
        internal H5Q8_0CaseReport[] Q8_0Cases { get; set; } = Array.Empty<H5Q8_0CaseReport>();
        internal H5Sm75BoundaryReport[] Sm75BoundaryChecks { get; set; } = Array.Empty<H5Sm75BoundaryReport>();
        internal H5LatencyProbeReport LatencyProbe { get; set; }
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["ring_owner"] = RingOwner?.ToPublicJsonObject(),
                ["echo_cases"] = (EchoCases ?? Array.Empty<H5EchoCaseReport>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                ["q8_0_cases"] = (Q8_0Cases ?? Array.Empty<H5Q8_0CaseReport>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                ["sm75_boundary_checks"] = (Sm75BoundaryChecks ?? Array.Empty<H5Sm75BoundaryReport>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                ["latency_probe"] = LatencyProbe?.ToPublicJsonObject()
            };
        }
    }

    internal sealed class H5Gate3Request
    {
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal string InputKind { get; set; } = "logits";
        internal int NTokens { get; set; }
        internal int VocabSize { get; set; }
        internal bool PpBoundaryStrict { get; set; }
        internal int ClampCount { get; set; }
        internal int FaultDelta { get; set; }
        internal bool AllowRefArgmaxTargets { get; set; }
        internal int[] TargetTokenIds { get; set; }
        internal double[][] RefLogits { get; set; }
        internal double[][] CandLogits { get; set; }
    }

    internal sealed class H5Gate3Report
    {
        internal bool Passed { get; set; }
        internal int NTokens { get; set; }
        internal int VocabSize { get; set; }
        internal string InputKind { get; set; }
        internal double MeanKl { get; set; }
        internal double MaxKl { get; set; }
        internal double MaxMeanKlLimit { get; set; } = H5CrossVendorFourGateService.Gate3MaxMeanKl;
        internal bool HardFailKl { get; set; }
        internal double Top1Agreement { get; set; }
        internal double MinTop1Limit { get; set; }
        internal double PplRef { get; set; }
        internal double PplCand { get; set; }
        internal double AbsRelDeltaPpl { get; set; }
        internal double MaxRelDeltaPplLimit { get; set; } = H5CrossVendorFourGateService.Gate3MaxRelDeltaPpl;
        internal int ClampCount { get; set; }
        internal int FaultDelta { get; set; }
        internal bool MetricsPopulated { get; set; }
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            if (!MetricsPopulated) {
                return new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["passed"] = Passed
                };
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["n_tokens"] = NTokens,
                ["vocab_size"] = VocabSize,
                ["input_kind"] = InputKind,
                ["mean_kl"] = H5CrossVendorFourGateService.SafeJsonNumber(MeanKl),
                ["max_kl"] = H5CrossVendorFourGateService.SafeJsonNumber(MaxKl),
                ["max_mean_kl_limit"] = MaxMeanKlLimit,
                ["hard_fail_kl"] = HardFailKl,
                ["top1_agreement"] = H5CrossVendorFourGateService.SafeJsonNumber(Top1Agreement),
                ["min_top1_limit"] = MinTop1Limit,
                ["ppl_ref"] = H5CrossVendorFourGateService.SafeJsonNumber(PplRef),
                ["ppl_cand"] = H5CrossVendorFourGateService.SafeJsonNumber(PplCand),
                ["abs_rel_delta_ppl"] = H5CrossVendorFourGateService.SafeJsonNumber(AbsRelDeltaPpl),
                ["max_rel_delta_ppl_limit"] = MaxRelDeltaPplLimit,
                ["clamp_count"] = ClampCount,
                ["fault_delta"] = FaultDelta
            };
        }
    }

    internal sealed class H5Gate4Request
    {
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string DeviceReceiptId { get; set; }
        internal double Temperature { get; set; }
        internal bool MixedTemperature { get; set; }
        internal double? DraftTemperature { get; set; }
        internal double? VerifyTemperature { get; set; }
        internal int DraftsAccepted { get; set; }
        internal int FaultDelta { get; set; }
        internal int[] DraftsOnTokens { get; set; }
        internal int[] DraftsOffTokens { get; set; }
        internal double[] GumbelMaxU { get; set; }
        internal string[] Canary8xHashes { get; set; }
    }

    internal sealed class H5Gate4Report
    {
        internal bool Passed { get; set; }
        internal double? Temperature { get; set; }
        internal int? DraftsAccepted { get; set; }
        internal int? Ndiff { get; set; }
        internal int? FirstDiffIdx { get; set; }
        internal int? TokenCountOn { get; set; }
        internal int? TokenCountOff { get; set; }
        internal bool? Canary8xIdentical { get; set; }
        internal int? FaultDelta { get; set; }
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["temperature"] = Temperature,
                ["drafts_accepted"] = DraftsAccepted,
                ["ndiff"] = Ndiff,
                ["first_diff_idx"] = FirstDiffIdx,
                ["token_count_on"] = TokenCountOn,
                ["token_count_off"] = TokenCountOff,
                ["canary_8x_identical"] = Canary8xIdentical,
                ["fault_delta"] = FaultDelta
            };
        }
    }

    internal sealed class H5QueueGroupSpec
    {
        internal int Ordinal { get; set; }
        internal string[] Flags { get; set; } = Array.Empty<string>();
        internal int NumQueues { get; set; } = 1;
    }

    internal sealed class H5HardwareProfile
    {
        internal string DeviceArch { get; set; } = "";
        internal IList<H5QueueGroupSpec> QueueGroups { get; set; } = new List<H5QueueGroupSpec>();
        internal bool HardcodedBcs1Assumed { get; set; }
        internal int[] RequestedCopyOrdinals { get; set; }
        internal string[] RequestedCopyOrdinalNames { get; set; }
    }

    internal sealed class H5S4OpSpec
    {
        internal string Id { get; set; } = "";
        internal int Ordinal { get; set; }
        internal string QueueKind { get; set; } = "";
        internal int Subtile { get; set; }
        internal string Stage { get; set; } = "generic";
        internal string Buffer { get; set; } = "";
        internal string Mode { get; set; } = "";
        internal double DurationUs { get; set; }
        internal string[] Deps { get; set; } = Array.Empty<string>();
    }

    internal sealed class H5S4OverlapRequest
    {
        internal H5HardwareProfile HardwareProfile { get; set; }
        internal int NumSubtiles { get; set; } = 4;
        internal bool StrictS4 { get; set; } = true;
        internal IList<H5S4OpSpec> Ops { get; set; } = new List<H5S4OpSpec>();
        internal int[] SerialTokens { get; set; }
        internal int[] OverlappedTokens { get; set; }
    }

    internal sealed class H5S4Hazard
    {
        internal string Buffer { get; set; } = "";
        internal string OpA { get; set; } = "";
        internal string OpB { get; set; } = "";
        internal string Hazard { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["buffer"] = Buffer,
                ["op_a"] = OpA,
                ["op_b"] = OpB,
                ["hazard"] = Hazard
            };
        }
    }

    internal sealed class H5S4TimelineEntry
    {
        internal string Id { get; set; } = "";
        internal int Ordinal { get; set; }
        internal string QueueKind { get; set; } = "";
        internal int Subtile { get; set; }
        internal string Stage { get; set; } = "";
        internal double StartUs { get; set; }
        internal double EndUs { get; set; }
        internal double DurationUs { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["id"] = Id,
                ["ordinal"] = Ordinal,
                ["queue_kind"] = QueueKind,
                ["subtile"] = Subtile,
                ["stage"] = Stage,
                ["start_us"] = Math.Round(StartUs, 3),
                ["end_us"] = Math.Round(EndUs, 3),
                ["duration_us"] = DurationUs
            };
        }
    }

    internal sealed class H5S4SimulationReport
    {
        internal string Label { get; set; } = H5CrossVendorFourGateService.ModelAssumptionTag;
        internal bool IsHardwareMeasurement { get; set; }
        internal string Disclaimer { get; set; } =
            "Analytical overlap simulation only -- NOT a real GPU speedup receipt. Verify on your target 2x B70 hardware.";
        internal double SerialMakespanUs { get; set; }
        internal double OverlappedMakespanUs { get; set; }
        internal double SimulatedThroughputGainPct { get; set; }
        internal H5S4TimelineEntry[] Timeline { get; set; } = Array.Empty<H5S4TimelineEntry>();

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["label"] = Label,
                ["is_hardware_measurement"] = IsHardwareMeasurement,
                ["disclaimer"] = Disclaimer,
                ["serial_makespan_us"] = Math.Round(SerialMakespanUs, 3),
                ["overlapped_makespan_us"] = Math.Round(OverlappedMakespanUs, 3),
                ["simulated_throughput_gain_pct"] = Math.Round(SimulatedThroughputGainPct, 2),
                ["timeline"] = (Timeline ?? Array.Empty<H5S4TimelineEntry>()).Select(t => t.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class H5S4OverlapReport
    {
        internal bool Passed { get; set; }
        internal string DeviceArch { get; set; }
        internal int NumSubtiles { get; set; }
        internal int[] CopyOnlyOrdinals { get; set; } = Array.Empty<int>();
        internal int[] ComputeOrdinals { get; set; } = Array.Empty<int>();
        internal H5S4Hazard[] Hazards { get; set; } = Array.Empty<H5S4Hazard>();
        internal int? Ndiff { get; set; }
        internal H5S4SimulationReport Simulation { get; set; }
        internal H5GateContext Context { get; set; }

        internal object ToPublicJsonObject()
        {
            var d = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["passed"] = Passed,
                ["device_arch"] = DeviceArch,
                ["copy_only_ordinals"] = CopyOnlyOrdinals ?? Array.Empty<int>(),
                ["compute_ordinals"] = ComputeOrdinals ?? Array.Empty<int>()
            };
            if (Simulation != null) {
                d["num_subtiles"] = NumSubtiles;
                d["hazards"] = (Hazards ?? Array.Empty<H5S4Hazard>()).Select(h => h.ToPublicJsonObject()).ToArray();
                d["ndiff"] = Ndiff;
                d["simulation"] = Simulation.ToPublicJsonObject();
            }
            return d;
        }
    }

    internal sealed class H5SuiteRequest
    {
        internal string Schema { get; set; } = H5CrossVendorFourGateService.InputSchemaVersion;
        internal bool? IsSynthetic { get; set; }
        internal string DataProvenance { get; set; }
        internal string Disclaimer { get; set; }
        internal H5HandshakeRequest Handshake { get; set; }
        internal H5Gate1Request Gate1 { get; set; }
        internal H5Gate2Request Gate2 { get; set; }
        internal H5Gate3Request Gate3 { get; set; }
        internal H5Gate4Request Gate4 { get; set; }
        internal H5S4OverlapRequest S4Overlap { get; set; }
    }

    internal sealed class H5SuiteOptions
    {
        internal ISet<string> SelectedGates { get; set; }
        internal bool AllowNon1022 { get; set; }
        internal bool EnforceS0RingOwner { get; set; }
    }

    internal sealed class H5SuiteReceipt
    {
        internal string Schema { get; set; } = H5CrossVendorFourGateService.SchemaVersion;
        internal string TimestampUtc { get; set; } = "";
        internal bool Passed { get; set; }
        internal H5ExitCode ExitCode { get; set; }
        internal string Status { get; set; } = "";
        internal string[] ProvenanceTags { get; set; } = Array.Empty<string>();
        internal H5HandshakeReport Handshake { get; set; }
        internal H5Gate1Report Gate1 { get; set; }
        internal H5Gate2Report Gate2 { get; set; }
        internal H5Gate3Report Gate3 { get; set; }
        internal H5Gate4Report Gate4 { get; set; }
        internal H5S4OverlapReport S4Overlap { get; set; }
        internal H5Warning[] Warnings { get; set; } = Array.Empty<H5Warning>();
        internal H5Finding[] Findings { get; set; } = Array.Empty<H5Finding>();

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            var sections = new Dictionary<string, object>(StringComparer.Ordinal);
            if (Handshake != null) sections["handshake"] = Handshake.ToPublicJsonObject();
            if (Gate1 != null) sections["gate1"] = Gate1.ToPublicJsonObject();
            if (Gate2 != null) sections["gate2"] = Gate2.ToPublicJsonObject();
            if (Gate3 != null) sections["gate3"] = Gate3.ToPublicJsonObject();
            if (Gate4 != null) sections["gate4"] = Gate4.ToPublicJsonObject();
            if (S4Overlap != null) sections["s4_overlap"] = S4Overlap.ToPublicJsonObject();

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema"] = Schema,
                ["timestamp_utc"] = TimestampUtc,
                ["passed"] = Passed,
                ["exit_code"] = (int)ExitCode,
                ["status"] = Status,
                ["provenance_tags"] = ProvenanceTags ?? Array.Empty<string>(),
                ["sections"] = sections,
                ["warnings"] = (Warnings ?? Array.Empty<H5Warning>()).Select(w => w.ToPublicJsonObject()).ToArray(),
                ["findings"] = (Findings ?? Array.Empty<H5Finding>()).Select(f => f.ToPublicJsonObject()).ToArray()
            };
        }

        internal string ToJson()
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Serialize(ToPublicJsonObject());
        }

        internal string FormatHumanSummary()
        {
            return H5CrossVendorFourGateService.FormatHumanSummary(this);
        }
    }

    internal static class H5CrossVendorFourGateService
    {
        internal const string HandshakeMagicStr = "AHB1";
        internal const uint HandshakeMagicU32 = 0x41484231u;
        internal const int HandshakeAbiMajor = 1;
        internal const int HandshakeEndianTag = 0x0102;

        internal const int Q8_0GroupSize = 32;
        internal const double Gate2MinQ8SqnrDb = 34.0;
        internal const double Gate2MaxHopUs = 30.0;
        internal const double WddmMaxSpinCapMs = 50.0;

        internal const double Sm75Bf16ToFp16SafeLimit = 32768.0;
        // Exact IEEE-754 binary32 0x1.fffffep-1f == 1.0 - 2^-24 == 0x3F7FFFFF
        internal static readonly double GumbelMaxUniformClamp =
            BitConverter.ToSingle(BitConverter.GetBytes(0x3F7FFFFFu), 0);

        internal const int Gate3DefaultNTokens = 1022;
        internal const double Gate3MaxMeanKl = 2.0e-3;
        internal const double Gate3HardFailKl = 5.0e-3;
        internal const double Gate3MinTop1 = 0.985;
        internal const double Gate3MinTop1PpBoundary = 0.995;
        internal const double Gate3MaxRelDeltaPpl = 0.005;

        internal const uint PoisonSentinelF32Bits = 0x7FC01234u;

        // Wave U verified Win11 silicon measurements (commit 5a6c6b9c96)
        internal const double WaveUB70NeoH2DGbps = 57.50;
        internal const double WaveUB70NeoD2HGbps = 39.34;
        internal const double WaveUAmdPalH2DGbps = 1.733;
        internal const double WaveUAmdPalD2HGbps = 1.603;

        internal const string ModelAssumptionTag = "[MODEL_ASSUMPTION]";
        internal const string SiliconTag = "[SILICON_INPUT]";
        internal const string SchemaVersion = "arcane.h5.4gate.receipt.v1";
        internal const string InputSchemaVersion = "arcane.h5.4gate.input.v1";

        internal static readonly HashSet<string> CanonicalDtypes = new HashSet<string>(StringComparer.Ordinal) {
            "fp16", "bf16", "fp32", "fp64", "int8", "int4_sym",
            "q4_k", "q6_k", "q8_0", "q8_0_planar", "w4a8",
            "fp8_e4m3fn", "fp8_e4m3fnuz", "fp8_e5m2", "mxfp4", "nvfp4"
        };

        internal static readonly HashSet<string> CanonicalFp8Fmts = new HashSet<string>(StringComparer.Ordinal) {
            "none", "fp8_e4m3fn", "fp8_e4m3fnuz", "fp8_e5m2"
        };

        internal static readonly HashSet<string> CanonicalMxFmts = new HashSet<string>(StringComparer.Ordinal) {
            "none", "mxfp4", "nvfp4"
        };

        internal static readonly HashSet<string> CanonicalVendors = new HashSet<string>(StringComparer.Ordinal) {
            "intel_l0", "nvidia_cuda", "amd_hip", "amd_pal", "cpu_ref"
        };

        internal static readonly HashSet<string> CanonicalRangePolicies = new HashSet<string>(StringComparer.Ordinal) {
            "STRICT_FP32_PROMOTE", "DIAG_CLAMP_32768", "DIRECT"
        };

        internal static readonly HashSet<string> CanonicalTransportTiers = new HashSet<string>(StringComparer.Ordinal) {
            "TIER_A_SPIN", "TIER_A_HOST_MEDIATED", "TIER_B_DMABUF"
        };

        internal static readonly HashSet<string> CanonicalGate1Ops = new HashSet<string>(StringComparer.Ordinal) {
            "int_quant", "fp16_gemm", "bf16_gemm", "fp32_dot", "fp8_gemm"
        };

        static readonly Dictionary<string, double> UnitRoundoff = new Dictionary<string, double>(StringComparer.Ordinal) {
            ["fp16"] = Math.Pow(2.0, -11),
            ["bf16"] = Math.Pow(2.0, -8),
            ["fp32"] = Math.Pow(2.0, -24),
            ["fp64"] = Math.Pow(2.0, -53),
            ["fp8_e4m3fn"] = Math.Pow(2.0, -4),
            ["fp8_e4m3fnuz"] = Math.Pow(2.0, -4),
            ["fp8_e5m2"] = Math.Pow(2.0, -3)
        };

        internal static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        internal static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static object SafeJsonNumber(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            return v;
        }

        internal static string ScrubText(string text)
        {
            if (text == null) return "";
            return SwanSpeculativeToolGuard.RedactSecrets(text);
        }

        internal static string ExitLabel(H5ExitCode code)
        {
            switch (code) {
                case H5ExitCode.Pass: return "PASS";
                case H5ExitCode.NumericalParityFail: return "NUMERICAL_PARITY_FAIL";
                case H5ExitCode.TransportOrLatencyFail: return "TRANSPORT_OR_LATENCY_FAIL";
                case H5ExitCode.GpuFaultOrTdr: return "GPU_FAULT_OR_TDR";
                case H5ExitCode.UnsupportedDtypeFailClosed: return "UNSUPPORTED_DTYPE_FAIL_CLOSED";
                default: return "UNSUPPORTED_DTYPE_FAIL_CLOSED";
            }
        }

        internal static int Severity(H5ExitCode code)
        {
            switch (code) {
                case H5ExitCode.Pass: return 0;
                case H5ExitCode.NumericalParityFail: return 1;
                case H5ExitCode.TransportOrLatencyFail: return 2;
                case H5ExitCode.UnsupportedDtypeFailClosed: return 3;
                case H5ExitCode.GpuFaultOrTdr: return 4;
                default: return 3;
            }
        }

        internal static H5ExitCode CombineExitCodes(IEnumerable<H5ExitCode> codes)
        {
            H5ExitCode best = H5ExitCode.Pass;
            if (codes == null) return best;
            foreach (H5ExitCode c in codes) {
                if (Severity(c) > Severity(best))
                    best = c;
            }
            return best;
        }

        // Exact Shewchuk floating-point summation (matches Python math.fsum)
        internal static double Fsum(IEnumerable<double> values)
        {
            if (values == null) return 0.0;
            var partials = new List<double>(8);
            foreach (double raw in values) {
                if (double.IsNaN(raw)) return double.NaN;
                if (double.IsInfinity(raw)) {
                    double infSum = raw;
                    foreach (double p in partials) {
                        infSum += p;
                    }
                    return infSum;
                }
                double x = raw;
                int i = 0;
                for (int j = 0; j < partials.Count; j++) {
                    double y = partials[j];
                    if (Math.Abs(x) < Math.Abs(y)) {
                        double tmp = x;
                        x = y;
                        y = tmp;
                    }
                    double hi = x + y;
                    double lo = y - (hi - x);
                    if (lo != 0.0) {
                        partials[i] = lo;
                        i++;
                    }
                    x = hi;
                }
                if (partials.Count > i)
                    partials.RemoveRange(i, partials.Count - i);
                if (x != 0.0)
                    partials.Add(x);
            }
            if (partials.Count == 0) return 0.0;
            double sum = 0.0;
            for (int k = partials.Count - 1; k >= 0; k--)
                sum += partials[k];
            return sum;
        }

        internal static bool IsValidSha256Hex(string s)
        {
            if (s == null || s.Length != 64) return false;
            for (int i = 0; i < 64; i++) {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        internal static string ComputeSha256Hex(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using (var sha = SHA256.Create()) {
                byte[] digest = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                for (int i = 0; i < digest.Length; i++)
                    sb.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        internal static float Bf16BitsToF32(ushort bits)
        {
            uint u = ((uint)bits) << 16;
            return BitConverter.ToSingle(BitConverter.GetBytes(u), 0);
        }

        internal static float Fp16BitsToF32(ushort bits)
        {
            uint sign = ((uint)(bits & 0x8000)) << 16;
            uint exp = (uint)((bits >> 10) & 0x1F);
            uint mant = (uint)(bits & 0x03FF);
            uint f32;
            if (exp == 0) {
                if (mant == 0) {
                    f32 = sign;
                } else {
                    exp = 1;
                    while ((mant & 0x0400) == 0) {
                        mant <<= 1;
                        exp--;
                    }
                    mant &= 0x03FF;
                    f32 = sign | ((exp + (127u - 15u)) << 23) | (mant << 13);
                }
            } else if (exp == 0x1F) {
                f32 = sign | 0x7F800000u | (mant << 13);
            } else {
                f32 = sign | ((exp + (127u - 15u)) << 23) | (mant << 13);
            }
            return BitConverter.ToSingle(BitConverter.GetBytes(f32), 0);
        }

        internal static ushort F32ToFp16RneBits(double val)
        {
            uint u = F32Bits(val);
            uint sign = (u >> 16) & 0x8000u;
            uint exp = (u >> 23) & 0xFFu;
            uint mant = u & 0x7FFFFFu;

            if (exp == 0xFFu) {
                if (mant != 0) {
                    uint payload = mant >> 13;
                    return (ushort)(sign | 0x7C00u | (payload != 0 ? payload : 0x0200u));
                }
                return (ushort)(sign | 0x7C00u);
            }

            int newExp = (int)exp - 127 + 15;
            if (newExp >= 0x1F)
                return (ushort)(sign | 0x7C00u);

            if (newExp <= 0) {
                if (newExp < -10)
                    return (ushort)sign;
                uint mantFull = mant | 0x800000u;
                int shift = 14 - newExp;
                uint halfLsb = 1u << (shift - 1);
                uint roundedSub = mantFull >> shift;
                uint remSub = mantFull & ((1u << shift) - 1u);
                if (remSub > halfLsb || (remSub == halfLsb && (roundedSub & 1u) != 0))
                    roundedSub++;
                return (ushort)(sign | roundedSub);
            }

            uint rounded = mant >> 13;
            uint rem = mant & 0x1FFFu;
            if (rem > 0x1000u || (rem == 0x1000u && (rounded & 1u) != 0)) {
                rounded++;
                if (rounded == 0x400u) {
                    rounded = 0;
                    newExp++;
                    if (newExp >= 0x1F)
                        return (ushort)(sign | 0x7C00u);
                }
            }
            return (ushort)(sign | ((uint)newExp << 10) | rounded);
        }

        internal static ushort F32ToBf16RneBits(double val)
        {
            uint u = F32Bits(val);
            if ((u & 0x7F800000u) == 0x7F800000u && (u & 0x007FFFFFu) != 0)
                return (ushort)(((u >> 16) | 0x0040u) & 0xFFFFu);
            uint lsb = (u >> 16) & 1u;
            uint bias = 0x7FFFu + lsb;
            return (ushort)(((u + bias) >> 16) & 0xFFFFu);
        }

        internal static uint F32Bits(double val)
        {
            float f = (float)val;
            return BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);
        }

        internal static uint F32Bits(float f)
        {
            return BitConverter.ToUInt32(BitConverter.GetBytes(f), 0);
        }

        internal static int UlpDistanceF32(double a, double b)
        {
            if (!IsFinite(a) || !IsFinite(b))
                throw new ArgumentException("ULP distance undefined for NaN/Inf.");
            uint ua = F32Bits(a);
            uint ub = F32Bits(b);
            long oa = (ua & 0x80000000u) != 0 ? (0x80000000L - (ua & 0x7FFFFFFFu)) : (0x80000000L + ua);
            long ob = (ub & 0x80000000u) != 0 ? (0x80000000L - (ub & 0x7FFFFFFFu)) : (0x80000000L + ub);
            long diff = Math.Abs(oa - ob);
            return diff > int.MaxValue ? int.MaxValue : (int)diff;
        }

        internal static void PackQ8_0Planar(IList<double> values, out byte[] qsBytes, out byte[] dFp16Bytes)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            int n = values.Count;
            int nGroups = (n + Q8_0GroupSize - 1) / Q8_0GroupSize;
            qsBytes = new byte[nGroups * Q8_0GroupSize];
            dFp16Bytes = new byte[nGroups * 2];

            var chunk = new double[Q8_0GroupSize];
            for (int g = 0; g < nGroups; g++) {
                int start = g * Q8_0GroupSize;
                double maxAbs = 0.0;
                for (int i = 0; i < Q8_0GroupSize; i++) {
                    double v = (start + i < n) ? values[start + i] : 0.0;
                    if (!IsFinite(v))
                        throw new ArgumentException("Non-finite value passed to PackQ8_0Planar.");
                    chunk[i] = v;
                    double av = Math.Abs(v);
                    if (av > maxAbs) maxAbs = av;
                }
                if (maxAbs == 0.0) {
                    dFp16Bytes[g * 2] = 0;
                    dFp16Bytes[g * 2 + 1] = 0;
                    continue;
                }
                ushort dBits = F32ToFp16RneBits(maxAbs / 127.0);
                double d = Fp16BitsToF32(dBits);
                if (!IsFinite(d) || d == 0.0)
                    throw new ArgumentException("Q8_0 FP16 scale out of finite range for max_abs=" +
                        maxAbs.ToString(CultureInfo.InvariantCulture));
                dFp16Bytes[g * 2] = (byte)(dBits & 0xFF);
                dFp16Bytes[g * 2 + 1] = (byte)((dBits >> 8) & 0xFF);
                for (int i = 0; i < Q8_0GroupSize; i++) {
                    double rounded = Math.Round(chunk[i] / d, MidpointRounding.ToEven);
                    int q = (int)rounded;
                    if (q < -127) q = -127;
                    if (q > 127) q = 127;
                    qsBytes[start + i] = (byte)(q & 0xFF);
                }
            }
        }

        internal static double[] UnpackQ8_0Planar(byte[] qsBytes, byte[] dFp16Bytes, int elemCount)
        {
            if (qsBytes == null) throw new ArgumentNullException(nameof(qsBytes));
            if (dFp16Bytes == null) throw new ArgumentNullException(nameof(dFp16Bytes));
            if (dFp16Bytes.Length % 2 != 0)
                throw new ArgumentException("d_fp16_bytes length must be even.");
            int nGroups = dFp16Bytes.Length / 2;
            int expectedQs = nGroups * Q8_0GroupSize;
            if (qsBytes.Length != expectedQs)
                throw new ArgumentException("qs_bytes length " + qsBytes.Length + " != expected " + expectedQs + " for " + nGroups + " groups.");
            if (elemCount < 0 || elemCount > expectedQs)
                throw new ArgumentException("elem_count " + elemCount + " exceeds packed capacity " + expectedQs + ".");

            var result = new double[elemCount];
            for (int i = 0; i < elemCount; i++) {
                int g = i / Q8_0GroupSize;
                ushort dBits = (ushort)(dFp16Bytes[g * 2] | (dFp16Bytes[g * 2 + 1] << 8));
                float d = Fp16BitsToF32(dBits);
                if (!IsFinite(d))
                    throw new ArgumentException("Non-finite FP16 scale in Q8_0 group " + g + ".");
                sbyte q = unchecked((sbyte)qsBytes[i]);
                result[i] = (double)q * (double)d;
            }
            return result;
        }

        internal static void ComputeSqnrDb(IList<double> refVec, IList<double> candVec, out double sqnrDb, out double signalEnergy, out double errorEnergy)
        {
            if (refVec == null || candVec == null || refVec.Count != candVec.Count)
                throw new ArgumentException("SQNR vectors must be non-null and equal length.");
            int n = refVec.Count;
            var sigTerms = new double[n];
            var errTerms = new double[n];
            for (int i = 0; i < n; i++) {
                double r = refVec[i];
                double d = candVec[i] - r;
                sigTerms[i] = r * r;
                errTerms[i] = d * d;
            }
            signalEnergy = Fsum(sigTerms);
            errorEnergy = Fsum(errTerms);
            if (signalEnergy == 0.0) {
                sqnrDb = double.NaN;
                return;
            }
            if (errorEnergy == 0.0) {
                sqnrDb = double.PositiveInfinity;
                return;
            }
            sqnrDb = 10.0 * Math.Log10(signalEnergy / errorEnergy);
        }

        internal static double ComputeCosineSim(IList<double> refVec, IList<double> candVec)
        {
            if (refVec == null || candVec == null || refVec.Count != candVec.Count)
                throw new ArgumentException("Cosine similarity vectors must be non-null and equal length.");
            int n = refVec.Count;
            var dotTerms = new double[n];
            var rrTerms = new double[n];
            var ccTerms = new double[n];
            for (int i = 0; i < n; i++) {
                double r = refVec[i];
                double c = candVec[i];
                dotTerms[i] = r * c;
                rrTerms[i] = r * r;
                ccTerms[i] = c * c;
            }
            double dot = Fsum(dotTerms);
            double nr = Math.Sqrt(Fsum(rrTerms));
            double nc = Math.Sqrt(Fsum(ccTerms));
            if (nr == 0.0 || nc == 0.0) return double.NaN;
            return dot / (nr * nc);
        }

        internal static double[] StableLogSoftmax(IList<double> row)
        {
            if (row == null || row.Count == 0)
                throw new ArgumentException("Row must be non-empty.");
            double m = row[0];
            for (int i = 1; i < row.Count; i++) {
                if (row[i] > m) m = row[i];
            }
            var exps = new double[row.Count];
            for (int i = 0; i < row.Count; i++)
                exps[i] = Math.Exp(row[i] - m);
            double lse = m + Math.Log(Fsum(exps));
            var outRow = new double[row.Count];
            for (int i = 0; i < row.Count; i++)
                outRow[i] = row[i] - lse;
            return outRow;
        }

        internal static double KlFromLogProbs(IList<double> logP, IList<double> logQ)
        {
            int n = logP.Count;
            var terms = new List<double>(n);
            for (int i = 0; i < n; i++) {
                double lp = logP[i];
                double lq = logQ[i];
                double p = Math.Exp(lp);
                if (p == 0.0) continue;
                if (!IsFinite(lq)) return double.PositiveInfinity;
                terms.Add(p * (lp - lq));
            }
            double kl = Fsum(terms);
            if (kl >= -1e-13 && kl < 0.0)
                return 0.0;
            return kl;
        }

        static int ArgMax(IList<double> row)
        {
            int bestI = 0;
            double bestV = row[0];
            for (int i = 1; i < row.Count; i++) {
                if (row[i] > bestV) {
                    bestV = row[i];
                    bestI = i;
                }
            }
            return bestI;
        }

        static string NormalizeTag(string val)
        {
            return (val ?? "").Trim().ToLowerInvariant();
        }

        static string CheckProvenance(bool? isSynthetic, string dataProvenance, string deviceReceiptId, string path, H5GateContext ctx)
        {
            if (isSynthetic.HasValue && isSynthetic.Value) {
                ctx.Tag(ModelAssumptionTag);
                return "synthetic";
            }
            if (!string.IsNullOrWhiteSpace(dataProvenance) && dataProvenance.Trim().ToLowerInvariant() == "silicon") {
                if (!string.IsNullOrWhiteSpace(deviceReceiptId)) {
                    ctx.Tag(SiliconTag);
                    return "silicon";
                }
                ctx.Warn("UNATTESTED_SILICON_TAG",
                    "'" + path + "' declared data_provenance='silicon' without device_receipt_id; tagging " + ModelAssumptionTag + ".");
                ctx.Tag(ModelAssumptionTag);
                return "synthetic_unattested";
            }
            ctx.Tag(ModelAssumptionTag);
            return "synthetic";
        }

        static void CheckDtypeDialectPair(
            string srcDtype, string dstDtype,
            string srcFp8, string dstFp8,
            string srcMx, string dstMx,
            string srcArch, string dstArch,
            H5GateContext ctx, string label)
        {
            if (!CanonicalDtypes.Contains(srcDtype))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_DTYPE", label + ": unknown src_dtype='" + srcDtype + "'.");
            if (!CanonicalDtypes.Contains(dstDtype))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_DTYPE", label + ": unknown dst_dtype='" + dstDtype + "'.");
            if (!CanonicalFp8Fmts.Contains(srcFp8))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_FP8_FMT", label + ": unknown src_fp8_fmt='" + srcFp8 + "'.");
            if (!CanonicalFp8Fmts.Contains(dstFp8))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_FP8_FMT", label + ": unknown dst_fp8_fmt='" + dstFp8 + "'.");
            if (!CanonicalMxFmts.Contains(srcMx))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_MX_FMT", label + ": unknown src_mx_fmt='" + srcMx + "'.");
            if (!CanonicalMxFmts.Contains(dstMx))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_MX_FMT", label + ": unknown dst_mx_fmt='" + dstMx + "'.");

            if (srcDtype == "fp8_e4m3fn" || srcDtype == "fp8_e4m3fnuz" || srcDtype == "fp8_e5m2") {
                if (srcFp8 == "none") srcFp8 = srcDtype;
                else if (srcFp8 != srcDtype)
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "FP8_TAG_CONFLICT",
                        label + ": src_dtype='" + srcDtype + "' conflicts with src_fp8_fmt='" + srcFp8 + "'.");
            }
            if (dstDtype == "fp8_e4m3fn" || dstDtype == "fp8_e4m3fnuz" || dstDtype == "fp8_e5m2") {
                if (dstFp8 == "none") dstFp8 = dstDtype;
                else if (dstFp8 != dstDtype)
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "FP8_TAG_CONFLICT",
                        label + ": dst_dtype='" + dstDtype + "' conflicts with dst_fp8_fmt='" + dstFp8 + "'.");
            }
            if (srcDtype == "mxfp4" || srcDtype == "nvfp4") {
                if (srcMx == "none") srcMx = srcDtype;
                else if (srcMx != srcDtype)
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MX_TAG_CONFLICT",
                        label + ": src_dtype='" + srcDtype + "' conflicts with src_mx_fmt='" + srcMx + "'.");
            }
            if (dstDtype == "mxfp4" || dstDtype == "nvfp4") {
                if (dstMx == "none") dstMx = dstDtype;
                else if (dstMx != dstDtype)
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MX_TAG_CONFLICT",
                        label + ": dst_dtype='" + dstDtype + "' conflicts with dst_mx_fmt='" + dstMx + "'.");
            }

            if (srcFp8 != "none" && dstFp8 != "none" && srcFp8 != dstFp8) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "FP8_DIALECT_MISMATCH",
                    label + ": incompatible FP8 dialects '" + srcFp8 + "' vs '" + dstFp8 + "' (fail-closed).");
            }
            if (srcMx != "none" && dstMx != "none" && srcMx != dstMx) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MXFP4_NVFP4_MISMATCH",
                    label + ": incompatible 4-bit block-float formats '" + srcMx + "' vs '" + dstMx + "' (fail-closed).");
            }

            CheckArchDialect(srcArch, srcFp8, srcMx, "src", ctx, label);
            CheckArchDialect(dstArch, dstFp8, dstMx, "dst", ctx, label);
        }

        static void CheckArchDialect(string arch, string fp8Tag, string mxTag, string side, H5GateContext ctx, string label)
        {
            string a = (arch ?? "").ToLowerInvariant();
            if (a == "gfx1200" && fp8Tag == "fp8_e4m3fnuz") {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "RDNA4_FNUZ_FORBIDDEN",
                    label + ": " + side + " arch 'gfx1200' (RDNA 4) uses OCP E4M3FN, NOT CDNA3 E4M3FNUZ.");
            }
            if (a == "gfx942" && fp8Tag == "fp8_e4m3fn") {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "CDNA3_E4M3FN_FORBIDDEN",
                    label + ": " + side + " arch 'gfx942' (CDNA 3) uses E4M3FNUZ, NOT OCP E4M3FN.");
            }
            if (a == "sm_75" && (fp8Tag != "none" || mxTag != "none")) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "SM75_NO_NATIVE_FP8_OR_MXFP4",
                    label + ": " + side + " arch 'sm_75' (TITAN RTX) has no native FP8/MXFP4/NVFP4 support.");
            }
        }

        // -------------------------------------------------------------------
        // Handshake
        // -------------------------------------------------------------------

        internal static H5HandshakeReport RunHandshake(H5HandshakeRequest hs)
        {
            var ctx = new H5GateContext("handshake");
            if (hs == null) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_OBJECT", "Expected handshake object at 'handshake'.");
                return new H5HandshakeReport { Passed = false, Context = ctx };
            }

            bool magicOk = (hs.Magic == HandshakeMagicStr && !hs.MagicU32.HasValue) ||
                           (hs.MagicU32.HasValue && hs.MagicU32.Value == HandshakeMagicU32);
            if (!magicOk) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "BAD_HANDSHAKE_MAGIC",
                    "Invalid handshake magic; expected 'AHB1' / 0x41484231.");
            }

            if (hs.AbiMajor != HandshakeAbiMajor)
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "BAD_ABI_MAJOR",
                    "Unsupported abi_major=" + hs.AbiMajor + "; expected " + HandshakeAbiMajor + ".");
            if (hs.AbiMinor < 0)
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "BAD_ABI_MINOR",
                    "abi_minor must be >= 0 (got " + hs.AbiMinor + ").");

            bool endianOk = false;
            if (hs.EndianTagInt.HasValue) {
                endianOk = hs.EndianTagInt.Value == HandshakeEndianTag;
            } else if (!string.IsNullOrWhiteSpace(hs.EndianTagHex)) {
                string hex = hs.EndianTagHex.Trim();
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    hex = hex.Substring(2);
                int parsed;
                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed))
                    endianOk = parsed == HandshakeEndianTag;
            }
            if (!endianOk)
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "BAD_ENDIAN_TAG",
                    "Invalid endian_tag; expected 0x0102.");

            if (string.IsNullOrWhiteSpace(hs.SrcVendor))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.src_vendor'.");
            if (string.IsNullOrWhiteSpace(hs.DstVendor))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.dst_vendor'.");
            if (string.IsNullOrWhiteSpace(hs.SrcArch))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.src_arch'.");
            if (string.IsNullOrWhiteSpace(hs.DstArch))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.dst_arch'.");
            if (string.IsNullOrWhiteSpace(hs.SrcDtype))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.src_dtype'.");
            if (string.IsNullOrWhiteSpace(hs.DstDtype))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.dst_dtype'.");
            if (string.IsNullOrWhiteSpace(hs.RangePolicy))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.range_policy'.");
            if (string.IsNullOrWhiteSpace(hs.TransportTier))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing required string field 'handshake.transport_tier'.");

            if (!string.IsNullOrWhiteSpace(hs.SrcVendor) && !CanonicalVendors.Contains(NormalizeTag(hs.SrcVendor)))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_VENDOR", "Unknown src_vendor='" + hs.SrcVendor + "'.");
            if (!string.IsNullOrWhiteSpace(hs.DstVendor) && !CanonicalVendors.Contains(NormalizeTag(hs.DstVendor)))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_VENDOR", "Unknown dst_vendor='" + hs.DstVendor + "'.");
            if (!string.IsNullOrWhiteSpace(hs.RangePolicy) && !CanonicalRangePolicies.Contains(hs.RangePolicy))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_RANGE_POLICY", "Unknown range_policy='" + hs.RangePolicy + "'.");
            if (!string.IsNullOrWhiteSpace(hs.TransportTier) && !CanonicalTransportTiers.Contains(hs.TransportTier))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_TRANSPORT_TIER", "Unknown transport_tier='" + hs.TransportTier + "'.");

            if (!string.IsNullOrWhiteSpace(hs.SrcDtype) && !string.IsNullOrWhiteSpace(hs.DstDtype) &&
                !string.IsNullOrWhiteSpace(hs.SrcArch) && !string.IsNullOrWhiteSpace(hs.DstArch)) {
                CheckDtypeDialectPair(
                    NormalizeTag(hs.SrcDtype),
                    NormalizeTag(hs.DstDtype),
                    NormalizeTag(string.IsNullOrWhiteSpace(hs.SrcFp8Fmt) ? "none" : hs.SrcFp8Fmt),
                    NormalizeTag(string.IsNullOrWhiteSpace(hs.DstFp8Fmt) ? "none" : hs.DstFp8Fmt),
                    NormalizeTag(string.IsNullOrWhiteSpace(hs.SrcMxFmt) ? "none" : hs.SrcMxFmt),
                    NormalizeTag(string.IsNullOrWhiteSpace(hs.DstMxFmt) ? "none" : hs.DstMxFmt),
                    NormalizeTag(hs.SrcArch),
                    NormalizeTag(hs.DstArch),
                    ctx,
                    "handshake");
            }

            if (!IsFinite(hs.SpinCapMs)) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "NON_FINITE", "Field 'handshake.spin_cap_ms' contains NaN or Inf.");
            } else if (hs.SpinCapMs < 0.0 || hs.SpinCapMs > WddmMaxSpinCapMs) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_SPIN_CAP",
                    "spin_cap_ms=" + hs.SpinCapMs.ToString(CultureInfo.InvariantCulture) + " violates [0, 50] ms bound.");
            }

            string osProfile = (hs.Os ?? "linux").ToLowerInvariant();
            if (osProfile == "win11_wddm" || osProfile == "windows_wddm") {
                if (hs.TransportTier != "TIER_A_HOST_MEDIATED") {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "WDDM_REQUIRES_HOST_MEDIATED",
                        "Win11 WDDM requires TIER_A_HOST_MEDIATED (got '" + hs.TransportTier + "').");
                }
                if (IsFinite(hs.SpinCapMs) && hs.SpinCapMs != 0.0) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "WDDM_NONZERO_GPU_SPIN",
                        "Win11 WDDM requires GPU spin_cap_ms=0 (got " + hs.SpinCapMs.ToString(CultureInfo.InvariantCulture) + "); GPU spin risks 2s TDR reset.");
                }
            }

            if (hs.CrossRc && hs.TransportTier == "TIER_B_DMABUF") {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "CROSS_RC_DMABUF_FORBIDDEN",
                    "Cross-root-complex TIER_B_DMABUF is forbidden (EPYC Data Fabric CTO reset hazard); use TIER_A WC ring.");
            }

            if (!string.IsNullOrWhiteSpace(hs.DstArch) && !string.IsNullOrWhiteSpace(hs.SrcDtype) &&
                !string.IsNullOrWhiteSpace(hs.DstDtype) && !string.IsNullOrWhiteSpace(hs.RangePolicy)) {
                if (NormalizeTag(hs.DstArch) == "sm_75" && NormalizeTag(hs.SrcDtype) == "bf16" &&
                    NormalizeTag(hs.DstDtype) == "fp16" && hs.RangePolicy != "STRICT_FP32_PROMOTE") {
                    ctx.Warn("SM75_NON_STRICT_BF16_POLICY",
                        "sm_75 BF16->FP16 handshake uses range_policy='" + hs.RangePolicy + "'; STRICT_FP32_PROMOTE is mandatory for lossless parity.");
                }
            }

            return new H5HandshakeReport {
                Passed = ctx.Passed,
                Src = !string.IsNullOrWhiteSpace(hs.SrcVendor) && !string.IsNullOrWhiteSpace(hs.SrcArch) ? hs.SrcVendor + ":" + hs.SrcArch : null,
                Dst = !string.IsNullOrWhiteSpace(hs.DstVendor) && !string.IsNullOrWhiteSpace(hs.DstArch) ? hs.DstVendor + ":" + hs.DstArch : null,
                TransportTier = hs.TransportTier,
                RangePolicy = hs.RangePolicy,
                SpinCapMs = IsFinite(hs.SpinCapMs) ? (double?)hs.SpinCapMs : null,
                CrossRc = hs.CrossRc,
                Context = ctx
            };
        }

        // -------------------------------------------------------------------
        // Gate 1 -- FP64 Unit Kernel Oracle
        // -------------------------------------------------------------------

        internal static H5Gate1Report RunGate1(H5Gate1Request g1)
        {
            var ctx = new H5GateContext("gate1");
            if (g1 == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate1'.");
                return new H5Gate1Report { Passed = false, Context = ctx };
            }

            CheckProvenance(g1.IsSynthetic, g1.DataProvenance, g1.DeviceReceiptId, "gate1", ctx);
            if (g1.Cases == null || g1.Cases.Count == 0) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "MISSING_CASES", "gate1.cases must be a non-empty list.");
                return new H5Gate1Report { Passed = false, Context = ctx };
            }

            var reports = new List<H5Gate1CaseReport>(g1.Cases.Count);
            for (int idx = 0; idx < g1.Cases.Count; idx++) {
                H5Gate1Case c = g1.Cases[idx];
                string cPath = "gate1.cases[" + idx + "]";
                if (c == null) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected case object at '" + cPath + "'.");
                    continue;
                }
                string caseProv = CheckProvenance(c.IsSynthetic, c.DataProvenance, c.DeviceReceiptId, cPath, ctx);
                if (string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.OpKind) || string.IsNullOrWhiteSpace(c.Dtype)) {
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", cPath + ": requires name, op_kind, and dtype.");
                    continue;
                }
                if (!CanonicalGate1Ops.Contains(c.OpKind)) {
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_OP_KIND", cPath + " (" + c.Name + "): unknown op_kind='" + c.OpKind + "'.");
                    continue;
                }
                string dtype = NormalizeTag(c.Dtype);
                if (!CanonicalDtypes.Contains(dtype)) {
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_DTYPE", cPath + " (" + c.Name + "): unknown dtype='" + c.Dtype + "'.");
                    continue;
                }

                string paFp8 = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginAFp8Fmt) ? "none" : c.PluginAFp8Fmt);
                string pbFp8 = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginBFp8Fmt) ? "none" : c.PluginBFp8Fmt);
                string paMx = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginAMxFmt) ? "none" : c.PluginAMxFmt);
                string pbMx = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginBMxFmt) ? "none" : c.PluginBMxFmt);
                string paArch = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginAArch) ? "generic" : c.PluginAArch);
                string pbArch = NormalizeTag(string.IsNullOrWhiteSpace(c.PluginBArch) ? "generic" : c.PluginBArch);

                int preFindings = ctx.Findings.Count;
                CheckDtypeDialectPair(dtype, dtype, paFp8, pbFp8, paMx, pbMx, paArch, pbArch, ctx, cPath + " (" + c.Name + ")");
                if (ctx.Findings.Count > preFindings && ctx.Findings[ctx.Findings.Count - 1].ExitCode == H5ExitCode.UnsupportedDtypeFailClosed) {
                    reports.Add(new H5Gate1CaseReport { Name = c.Name, Passed = false, Reason = "dtype_dialect_mismatch" });
                    continue;
                }

                if (c.RefFp64 == null || c.RefFp64.Length == 0 ||
                    (c.PluginA == null && c.PluginAF32Bits == null) ||
                    (c.PluginB == null && c.PluginBF32Bits == null)) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "MISSING_ORACLE_VECTOR", cPath + " (" + c.Name + "): requires non-empty ref_fp64, plugin_a, and plugin_b.");
                    continue;
                }

                int n = c.RefFp64.Length;
                bool refBad = false;
                for (int i = 0; i < n; i++) {
                    if (!IsFinite(c.RefFp64[i])) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "NON_FINITE", cPath + ".ref_fp64[" + i + "] contains NaN or Inf.");
                        refBad = true;
                        break;
                    }
                }
                if (refBad) continue;

                double[] pa = c.PluginA;
                uint[] paBits = c.PluginAF32Bits;
                if (pa == null && paBits != null) {
                    pa = new double[paBits.Length];
                    for (int i = 0; i < paBits.Length; i++)
                        pa[i] = BitConverter.ToSingle(BitConverter.GetBytes(paBits[i]), 0);
                }
                double[] pb = c.PluginB;
                uint[] pbBits = c.PluginBF32Bits;
                if (pb == null && pbBits != null) {
                    pb = new double[pbBits.Length];
                    for (int i = 0; i < pbBits.Length; i++)
                        pb[i] = BitConverter.ToSingle(BitConverter.GetBytes(pbBits[i]), 0);
                }

                if (pa.Length != n || pb.Length != n) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "LENGTH_MISMATCH", cPath + " (" + c.Name + "): plugin_a/plugin_b length must match ref_fp64 (" + n + ").");
                    continue;
                }

                bool poisonDetected = false;
                bool nonFiniteDetected = false;
                CheckPluginPoisonAndFinite("plugin_a", pa, paBits, cPath, c.Name, ctx, ref poisonDetected, ref nonFiniteDetected);
                CheckPluginPoisonAndFinite("plugin_b", pb, pbBits, cPath, c.Name, ctx, ref poisonDetected, ref nonFiniteDetected);
                if (poisonDetected || nonFiniteDetected) {
                    reports.Add(new H5Gate1CaseReport {
                        Name = c.Name,
                        Passed = false,
                        Reason = poisonDetected ? "poison_sentinel" : "non_finite"
                    });
                    continue;
                }

                double? defaultMinSqnr = null;
                double defaultMinCos = 0.99999;
                switch (c.OpKind) {
                    case "int_quant": defaultMinSqnr = null; defaultMinCos = 1.0; break;
                    case "fp16_gemm": defaultMinSqnr = 40.0; defaultMinCos = 0.99999; break;
                    case "bf16_gemm": defaultMinSqnr = 32.0; defaultMinCos = 0.99999; break;
                    case "fp32_dot": defaultMinSqnr = 120.0; defaultMinCos = 0.999999; break;
                    case "fp8_gemm": defaultMinSqnr = 20.0; defaultMinCos = 0.999; break;
                }

                double? minSqnrDb = c.HasMinSqnrOverride ? c.MinSqnrDb : defaultMinSqnr;
                double minCosSim = c.MinCosSim.HasValue ? c.MinCosSim.Value : defaultMinCos;
                int? maxUlpBound = c.HasMaxUlpOverride ? c.MaxUlp : (c.OpKind == "int_quant" ? (int?)0 : null);

                double? highamBound = null;
                if (c.HighamK.HasValue || c.HighamNormBound.HasValue) {
                    if (!c.HighamK.HasValue || !c.HighamNormBound.HasValue ||
                        c.HighamK.Value <= 0 || !IsFinite(c.HighamNormBound.Value) || c.HighamNormBound.Value < 0.0) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_HIGHAM_PARAMS",
                            cPath + ": higham_k must be >0 and higham_norm_bound finite >=0.");
                        continue;
                    }
                    double u;
                    if (!UnitRoundoff.TryGetValue(dtype, out u))
                        u = UnitRoundoff["fp32"];
                    double ku = c.HighamK.Value * u;
                    if (ku >= 1.0) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "HIGHAM_UNSTABLE",
                            cPath + ": higham_k * u = " + ku.ToString(CultureInfo.InvariantCulture) + " >= 1.0.");
                        continue;
                    }
                    highamBound = (ku / (1.0 - ku)) * c.HighamNormBound.Value;
                }

                bool caseOk = true;
                H5Gate1VectorMetrics mA = EvalGate1Vector("plugin_a", c.OpKind, c.RefFp64, pa, c.AllowZeroSignal, minSqnrDb, minCosSim, maxUlpBound, highamBound, cPath, c.Name, ctx, ref caseOk);
                H5Gate1VectorMetrics mB = EvalGate1Vector("plugin_b", c.OpKind, c.RefFp64, pb, c.AllowZeroSignal, minSqnrDb, minCosSim, maxUlpBound, highamBound, cPath, c.Name, ctx, ref caseOk);

                double abMaxAbs = 0.0;
                int abMaxUlp = 0;
                for (int i = 0; i < n; i++) {
                    double d = Math.Abs(pa[i] - pb[i]);
                    if (d > abMaxAbs) abMaxAbs = d;
                    int ulp = UlpDistanceF32(pa[i], pb[i]);
                    if (ulp > abMaxUlp) abMaxUlp = ulp;
                }
                if (c.OpKind == "int_quant" && abMaxUlp != 0) {
                    caseOk = false;
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_CROSS_PLUGIN_DIVERGENCE",
                        cPath + " (" + c.Name + "): int_quant plugin_a vs plugin_b max_ulp=" + abMaxUlp + " != 0.");
                }

                reports.Add(new H5Gate1CaseReport {
                    Name = c.Name,
                    Passed = caseOk,
                    OpKind = c.OpKind,
                    Dtype = dtype,
                    NElems = n,
                    DataProvenance = caseProv,
                    HighamBound = highamBound,
                    PluginA = mA,
                    PluginB = mB,
                    AVsBMaxAbs = abMaxAbs,
                    AVsBMaxUlpF32 = abMaxUlp
                });
            }

            return new H5Gate1Report {
                Passed = ctx.Passed,
                CaseCount = reports.Count,
                Cases = reports.ToArray(),
                Context = ctx
            };
        }

        static void CheckPluginPoisonAndFinite(
            string tag, double[] vec, uint[] rawBits,
            string cPath, string caseName, H5GateContext ctx,
            ref bool poisonDetected, ref bool nonFiniteDetected)
        {
            for (int i = 0; i < vec.Length; i++) {
                uint bits = (rawBits != null && i < rawBits.Length) ? rawBits[i] : F32Bits(vec[i]);
                if (bits == PoisonSentinelF32Bits) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "POISON_SENTINEL_LEAK",
                        cPath + " (" + caseName + "): " + tag + "[" + i + "] equals poison 0x7FC01234.");
                    poisonDetected = true;
                    break;
                }
                if (!IsFinite(vec[i])) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "NON_FINITE",
                        cPath + " (" + caseName + "): NaN/Inf detected at " + tag + "[" + i + "].");
                    nonFiniteDetected = true;
                    break;
                }
            }
        }

        static H5Gate1VectorMetrics EvalGate1Vector(
            string label, string opKind, double[] refVec, double[] cand,
            bool allowZeroSig, double? minSqnrDb, double minCosSim, int? maxUlpBound, double? highamBound,
            string cPath, string caseName, H5GateContext ctx, ref bool caseOk)
        {
            double maxAbs = 0.0;
            int maxUlp = 0;
            for (int i = 0; i < refVec.Length; i++) {
                double d = Math.Abs(cand[i] - refVec[i]);
                if (d > maxAbs) maxAbs = d;
                int ulp = UlpDistanceF32(refVec[i], cand[i]);
                if (ulp > maxUlp) maxUlp = ulp;
            }
            double sqnrDb, sigE, errE;
            ComputeSqnrDb(refVec, cand, out sqnrDb, out sigE, out errE);
            double cosSim = ComputeCosineSim(refVec, cand);

            if (opKind == "int_quant") {
                int bound = maxUlpBound.HasValue ? maxUlpBound.Value : 0;
                if (maxUlp > bound) {
                    caseOk = false;
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_INT_QUANT_ULP_FAIL",
                        cPath + " (" + caseName + "): " + label + " max_ulp=" + maxUlp + " exceeds " + bound + ".");
                }
            } else {
                if (sigE == 0.0) {
                    if (!(allowZeroSig && errE == 0.0)) {
                        caseOk = false;
                        ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_ZERO_SIGNAL_ENERGY",
                            cPath + " (" + caseName + "): " + label + " reference has zero signal energy.");
                    }
                } else {
                    if (minSqnrDb.HasValue && (double.IsNaN(sqnrDb) || sqnrDb < minSqnrDb.Value)) {
                        caseOk = false;
                        ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_SQNR_FAIL",
                            cPath + " (" + caseName + "): " + label + " SQNR=" +
                            sqnrDb.ToString("F2", CultureInfo.InvariantCulture) + " dB < " +
                            minSqnrDb.Value.ToString("F2", CultureInfo.InvariantCulture) + " dB.");
                    }
                    if (double.IsNaN(cosSim) || cosSim < minCosSim) {
                        caseOk = false;
                        ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_COS_SIM_FAIL",
                            cPath + " (" + caseName + "): " + label + " cos_sim=" +
                            cosSim.ToString("F8", CultureInfo.InvariantCulture) + " < " +
                            minCosSim.ToString("F8", CultureInfo.InvariantCulture) + ".");
                    }
                }
                if (maxUlpBound.HasValue && maxUlp > maxUlpBound.Value) {
                    caseOk = false;
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_ULP_FAIL",
                        cPath + " (" + caseName + "): " + label + " max_ulp=" + maxUlp + " > " + maxUlpBound.Value + ".");
                }
                if (highamBound.HasValue && maxAbs > highamBound.Value) {
                    caseOk = false;
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE1_HIGHAM_BOUND_FAIL",
                        cPath + " (" + caseName + "): " + label + " max_abs=" +
                        maxAbs.ToString("E6", CultureInfo.InvariantCulture) + " > Higham bound " +
                        highamBound.Value.ToString("E6", CultureInfo.InvariantCulture) + ".");
                }
            }

            return new H5Gate1VectorMetrics {
                MaxAbs = maxAbs,
                MaxUlpF32 = maxUlp,
                SqnrDb = sqnrDb,
                CosSim = cosSim
            };
        }

        // -------------------------------------------------------------------
        // Gate 2 -- SHA-256 Ring Echo, Q8_0 SQNR, sm_75 Promotion & Wave U Advisor
        // -------------------------------------------------------------------

        internal static H5Gate2Report RunGate2(H5Gate2Request g2, bool enforceS0RingOwner = false)
        {
            var ctx = new H5GateContext("gate2");
            if (g2 == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_OBJECT", "Expected JSON object at 'gate2'.");
                return new H5Gate2Report { Passed = false, Context = ctx };
            }

            CheckProvenance(g2.IsSynthetic, g2.DataProvenance, g2.DeviceReceiptId, "gate2", ctx);

            // 1. Wave U Ring-Owner Advisor (5a6c6b9c96)
            H5RingOwnerReport ringOwnerReport = null;
            if (g2.RingOwner == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_RING_OWNER", "gate2.ring_owner is required.");
            } else {
                var ro = g2.RingOwner;
                if (string.IsNullOrWhiteSpace(ro.NodeId))
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", "Missing required string field 'gate2.ring_owner.node_id'.");
                if (string.IsNullOrWhiteSpace(ro.Backend))
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", "Missing required string field 'gate2.ring_owner.backend'.");
                if (string.IsNullOrWhiteSpace(ro.DeviceName))
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", "Missing required string field 'gate2.ring_owner.device_name'.");

                bool isS0 = string.Equals(ro.NodeId, "s0", StringComparison.Ordinal);
                bool isAmdPal = string.Equals((ro.Backend ?? "").ToLowerInvariant(), "amd_pal", StringComparison.Ordinal);
                if (!string.IsNullOrWhiteSpace(ro.NodeId) && !string.IsNullOrWhiteSpace(ro.Backend) && (!isS0 || isAmdPal)) {
                    string msg = string.Format(
                        CultureInfo.InvariantCulture,
                        "Wave U advisor: WC ring owner '{0}' ({1}, {2}) is non-s0/AMD PAL. Measured Win11 pinned BW: s0 Intel B70 NEO {3:F2}/{4:F2} GB/s vs s1 AMD RX 9060 XT PAL {5:F3}/{6:F3} GB/s (2-2.9x D2H + 1-2.8 ms idle-wake). Keep WC ring owned on s0 Intel B70 NEO.",
                        ro.NodeId, ro.Backend, ro.DeviceName ?? "",
                        WaveUB70NeoH2DGbps, WaveUB70NeoD2HGbps, WaveUAmdPalH2DGbps, WaveUAmdPalD2HGbps);
                    if (enforceS0RingOwner)
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "NON_S0_RING_OWNER_FORBIDDEN", msg);
                    else
                        ctx.Warn("WAVE_U_RING_OWNER_ADVISORY", msg);
                }
                ringOwnerReport = new H5RingOwnerReport {
                    NodeId = ro.NodeId,
                    Backend = ro.Backend,
                    DeviceName = ro.DeviceName
                };
            }

            // 2. SHA-256 ring echo verification
            var echoReports = new List<H5EchoCaseReport>();
            if (g2.EchoCases == null || g2.EchoCases.Count == 0) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_ECHO_CASES", "gate2.echo_cases must be a non-empty list.");
            } else {
                for (int idx = 0; idx < g2.EchoCases.Count; idx++) {
                    var ec = g2.EchoCases[idx];
                    string ePath = "gate2.echo_cases[" + idx + "]";
                    if (ec == null || string.IsNullOrWhiteSpace(ec.Name) || string.IsNullOrWhiteSpace(ec.ExpectedSha256)) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", ePath + ": requires name and expected_sha256.");
                        continue;
                    }
                    if (!IsValidSha256Hex(ec.ExpectedSha256)) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_SHA256", ePath + " (" + ec.Name + "): expected_sha256 must be 64 hex chars.");
                        continue;
                    }
                    string actualSha;
                    int? nBytes;
                    if (ec.Payload != null) {
                        actualSha = ComputeSha256Hex(ec.Payload);
                        nBytes = ec.Payload.Length;
                    } else if (!string.IsNullOrWhiteSpace(ec.ReceivedSha256)) {
                        if (!IsValidSha256Hex(ec.ReceivedSha256)) {
                            ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_SHA256", ePath + " (" + ec.Name + "): received_sha256 must be 64 hex chars.");
                            continue;
                        }
                        actualSha = ec.ReceivedSha256.ToLowerInvariant();
                        nBytes = ec.NBytes;
                    } else {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_ECHO_PAYLOAD", ePath + " (" + ec.Name + "): provide payload bytes or received_sha256.");
                        continue;
                    }
                    string expLower = ec.ExpectedSha256.ToLowerInvariant();
                    bool ok = actualSha == expLower;
                    if (!ok) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "SHA256_ECHO_MISMATCH",
                            ePath + " (" + ec.Name + "): SHA-256 ring echo mismatch.",
                            new Dictionary<string, object>(StringComparer.Ordinal) { ["expected"] = expLower, ["actual"] = actualSha });
                    }
                    echoReports.Add(new H5EchoCaseReport {
                        Name = ec.Name,
                        NBytes = nBytes,
                        ExpectedSha256 = expLower,
                        ActualSha256 = actualSha,
                        Passed = ok
                    });
                }
            }

            // 3. Q8_0_PLANAR SQNR >= 34.0 dB
            var q8Reports = new List<H5Q8_0CaseReport>();
            if (g2.Q8_0Cases == null || g2.Q8_0Cases.Count == 0) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_Q8_CASES", "gate2.q8_0_cases must be a non-empty list.");
            } else {
                for (int idx = 0; idx < g2.Q8_0Cases.Count; idx++) {
                    var qc = g2.Q8_0Cases[idx];
                    string qPath = "gate2.q8_0_cases[" + idx + "]";
                    if (qc == null || string.IsNullOrWhiteSpace(qc.Name) || qc.RefFp32 == null || qc.RefFp32.Length == 0) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_Q8_REF", qPath + ": requires name and non-empty ref_fp32.");
                        continue;
                    }
                    bool refBad = false;
                    for (int i = 0; i < qc.RefFp32.Length; i++) {
                        if (!IsFinite(qc.RefFp32[i])) {
                            ctx.Fail(H5ExitCode.TransportOrLatencyFail, "NON_FINITE", qPath + ".ref_fp32[" + i + "] contains NaN or Inf.");
                            refBad = true;
                            break;
                        }
                    }
                    if (refBad) continue;

                    double[] dequant = null;
                    string wireSha = null;
                    if (qc.QsBytes != null || qc.DFp16Bytes != null) {
                        if (qc.QsBytes == null || qc.DFp16Bytes == null) {
                            ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_BYTES", qPath + " (" + qc.Name + "): both qs and d_fp16 bytes are required.");
                            continue;
                        }
                        try {
                            dequant = UnpackQ8_0Planar(qc.QsBytes, qc.DFp16Bytes, qc.RefFp32.Length);
                        } catch (ArgumentException ex) {
                            ctx.Fail(H5ExitCode.TransportOrLatencyFail, "Q8_0_DECODE_FAIL", qPath + " (" + qc.Name + "): " + ex.Message);
                            continue;
                        }
                        var combined = new byte[qc.QsBytes.Length + qc.DFp16Bytes.Length];
                        Buffer.BlockCopy(qc.QsBytes, 0, combined, 0, qc.QsBytes.Length);
                        Buffer.BlockCopy(qc.DFp16Bytes, 0, combined, qc.QsBytes.Length, qc.DFp16Bytes.Length);
                        wireSha = ComputeSha256Hex(combined);
                        if (!string.IsNullOrEmpty(qc.ExpectedWireSha256)) {
                            if (!IsValidSha256Hex(qc.ExpectedWireSha256)) {
                                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_SHA256", qPath + ".q8_0_planar.expected_wire_sha256 invalid.");
                                continue;
                            }
                            if (qc.ExpectedWireSha256.ToLowerInvariant() != wireSha) {
                                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "Q8_WIRE_SHA256_MISMATCH",
                                    qPath + " (" + qc.Name + "): Q8_0 wire SHA-256 mismatch.");
                            }
                        }
                    } else if (qc.DequantFp32 != null) {
                        if (qc.DequantFp32.Length != qc.RefFp32.Length) {
                            ctx.Fail(H5ExitCode.TransportOrLatencyFail, "LENGTH_MISMATCH",
                                qPath + " (" + qc.Name + "): dequant_fp32 length mismatch.");
                            continue;
                        }
                        bool dqBad = false;
                        for (int i = 0; i < qc.DequantFp32.Length; i++) {
                            if (!IsFinite(qc.DequantFp32[i])) {
                                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "NON_FINITE",
                                    qPath + ".dequant_fp32[" + i + "] contains NaN or Inf.");
                                dqBad = true;
                                break;
                            }
                        }
                        if (dqBad) continue;
                        dequant = qc.DequantFp32;
                    } else {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_Q8_DATA",
                            qPath + " (" + qc.Name + "): provide q8_0_planar or dequant_fp32.");
                        continue;
                    }

                    double sqnrDb, sigE, errE;
                    ComputeSqnrDb(qc.RefFp32, dequant, out sqnrDb, out sigE, out errE);
                    bool ok = true;
                    if (sigE == 0.0) {
                        ok = false;
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "Q8_ZERO_ENERGY",
                            qPath + " (" + qc.Name + "): zero signal energy in Q8_0 SQNR check.");
                    } else if (double.IsNaN(sqnrDb) || sqnrDb < Gate2MinQ8SqnrDb) {
                        ok = false;
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "Q8_SQNR_BELOW_THRESHOLD",
                            qPath + " (" + qc.Name + "): Q8_0 SQNR=" +
                            sqnrDb.ToString("F2", CultureInfo.InvariantCulture) + " dB < 34.0 dB.");
                    }
                    q8Reports.Add(new H5Q8_0CaseReport {
                        Name = qc.Name,
                        NElems = qc.RefFp32.Length,
                        SqnrDb = sqnrDb,
                        WireSha256 = wireSha,
                        Passed = ok
                    });
                }
            }

            // 4. sm_75 BF16 -> FP16 range-clamp / FP32 promotion guard
            var sm75Reports = new List<H5Sm75BoundaryReport>();
            if (g2.Sm75BoundaryChecks != null) {
                for (int idx = 0; idx < g2.Sm75BoundaryChecks.Count; idx++) {
                    var sc = g2.Sm75BoundaryChecks[idx];
                    string sPath = "gate2.sm75_boundary_checks[" + idx + "]";
                    if (sc == null || string.IsNullOrWhiteSpace(sc.Name) || string.IsNullOrWhiteSpace(sc.RangePolicy) ||
                        string.IsNullOrWhiteSpace(sc.DstDtypeEmitted)) {
                        ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", sPath + ": missing required sm_75 fields.");
                        continue;
                    }
                    if (!CanonicalRangePolicies.Contains(sc.RangePolicy)) {
                        ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_RANGE_POLICY",
                            sPath + " (" + sc.Name + "): unknown range_policy='" + sc.RangePolicy + "'.");
                        continue;
                    }
                    string dstDt = NormalizeTag(sc.DstDtypeEmitted);
                    if (dstDt != "fp16" && dstDt != "fp32") {
                        ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_SM75_DST_DTYPE",
                            sPath + " (" + sc.Name + "): dst_dtype_emitted must be 'fp16' or 'fp32'.");
                        continue;
                    }
                    if (sc.Bf16Values == null || sc.Bf16Values.Length == 0) {
                        ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_BF16_VALUES",
                            sPath + " (" + sc.Name + "): missing or empty bf16_values.");
                        continue;
                    }

                    bool nonFinite = false;
                    bool anyNotNan = false;
                    double maxAbs = 0.0;
                    for (int i = 0; i < sc.Bf16Values.Length; i++) {
                        double v = sc.Bf16Values[i];
                        if (!IsFinite(v)) nonFinite = true;
                        if (!double.IsNaN(v)) {
                            anyNotNan = true;
                            double av = Math.Abs(v);
                            if (av > maxAbs) maxAbs = av;
                        }
                    }
                    if (!anyNotNan) maxAbs = double.PositiveInfinity;

                    bool needsPromotion = nonFinite || (maxAbs > Sm75Bf16ToFp16SafeLimit);
                    bool ok = true;
                    if (needsPromotion) {
                        if (dstDt == "fp16" && sc.ClampCount == 0) {
                            ok = false;
                            ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "SM75_UNCLAMPED_BF16_OVERFLOW",
                                sPath + " (" + sc.Name + "): sm_75 BF16->FP16 max|x|=" +
                                maxAbs.ToString(CultureInfo.InvariantCulture) + " > 32768 (or non-finite) emitted unclamped as FP16!");
                        } else if (sc.RangePolicy == "DIAG_CLAMP_32768" || sc.ClampCount > 0) {
                            ok = false;
                            ctx.Fail(H5ExitCode.NumericalParityFail, "SM75_DIAG_CLAMP_REJECTED",
                                sPath + " (" + sc.Name + "): sm_75 clamp_count=" + sc.ClampCount +
                                " / policy=" + sc.RangePolicy + " rejected in lossless parity mode.");
                        } else if (!(sc.RangePolicy == "STRICT_FP32_PROMOTE" && dstDt == "fp32" && sc.Fp32PromotedFlag && sc.ClampCount == 0)) {
                            ok = false;
                            ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "SM75_INVALID_PROMOTION",
                                sPath + " (" + sc.Name + "): expected STRICT_FP32_PROMOTE + dst_dtype=fp32 + fp32_promoted_flag=true + clamp_count=0.");
                        }
                    } else if (sc.ClampCount != 0) {
                        ok = false;
                        ctx.Fail(H5ExitCode.NumericalParityFail, "SM75_UNEXPECTED_CLAMP",
                            sPath + " (" + sc.Name + "): max|x|=" + maxAbs.ToString(CultureInfo.InvariantCulture) +
                            " <= 32768 yet clamp_count=" + sc.ClampCount + ".");
                    }

                    sm75Reports.Add(new H5Sm75BoundaryReport {
                        Name = sc.Name,
                        MaxAbs = maxAbs,
                        NonFinite = nonFinite,
                        NeedsFp32Promotion = needsPromotion,
                        DstDtypeEmitted = dstDt,
                        Fp32PromotedFlag = sc.Fp32PromotedFlag,
                        ClampCount = sc.ClampCount,
                        Passed = ok
                    });
                }
            }

            // 5. Latency probe (<= 30 us @ 4 KiB) & WDDM stall timeout (< 50 ms) & TDR
            H5LatencyProbeReport latReport = null;
            if (g2.LatencyProbe != null) {
                var lp = g2.LatencyProbe;
                string lpProv = CheckProvenance(lp.IsSynthetic, lp.DataProvenance, lp.DeviceReceiptId, "gate2.latency_probe", ctx);
                if (lp.TdrEvents != 0)
                    ctx.Fail(H5ExitCode.GpuFaultOrTdr, "WDDM_TDR_EVENT", "gate2.latency_probe.tdr_events=" + lp.TdrEvents + " != 0.");
                if (!IsFinite(lp.P50Us) || lp.P50Us <= 0.0 || lp.P50Us > Gate2MaxHopUs)
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "HOP_P50_EXCEEDED",
                        "4 KiB hop p50=" + lp.P50Us.ToString(CultureInfo.InvariantCulture) + " us outside (0, 30] us.");
                if (!IsFinite(lp.P95Us) || lp.P95Us <= 0.0 || lp.P95Us > Gate2MaxHopUs)
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "HOP_P95_EXCEEDED",
                        "4 KiB hop p95=" + lp.P95Us.ToString(CultureInfo.InvariantCulture) + " us outside (0, 30] us.");
                if (IsFinite(lp.P50Us) && IsFinite(lp.P95Us) && lp.P95Us < lp.P50Us)
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_PERCENTILES",
                        "p95_us (" + lp.P95Us.ToString(CultureInfo.InvariantCulture) + ") < p50_us (" + lp.P50Us.ToString(CultureInfo.InvariantCulture) + ").");
                if (lp.StalledPeerTimeoutMs.HasValue) {
                    double st = lp.StalledPeerTimeoutMs.Value;
                    if (!IsFinite(st) || st <= 0.0 || st >= WddmMaxSpinCapMs)
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "WDDM_STALL_TIMEOUT_EXCEEDED",
                            "stalled_peer_timeout_ms=" + st.ToString(CultureInfo.InvariantCulture) + " must be in (0, 50) ms.");
                }
                latReport = new H5LatencyProbeReport {
                    P50Us = IsFinite(lp.P50Us) ? (double?)lp.P50Us : null,
                    P95Us = IsFinite(lp.P95Us) ? (double?)lp.P95Us : null,
                    StalledPeerTimeoutMs = lp.StalledPeerTimeoutMs,
                    TdrEvents = lp.TdrEvents,
                    DataProvenance = lpProv,
                    Label = lpProv != "silicon" ? ModelAssumptionTag : SiliconTag
                };
            }

            return new H5Gate2Report {
                Passed = ctx.Passed,
                RingOwner = ringOwnerReport,
                EchoCases = echoReports.ToArray(),
                Q8_0Cases = q8Reports.ToArray(),
                Sm75BoundaryChecks = sm75Reports.ToArray(),
                LatencyProbe = latReport,
                Context = ctx
            };
        }

        // -------------------------------------------------------------------
        // Gate 3 -- Exact N=1022 Logit / Log-Prob Parity
        // -------------------------------------------------------------------

        internal static H5Gate3Report RunGate3(H5Gate3Request g3, bool allowNon1022 = false)
        {
            var ctx = new H5GateContext("gate3");
            if (g3 == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate3'.");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            CheckProvenance(g3.IsSynthetic, g3.DataProvenance, g3.DeviceReceiptId, "gate3", ctx);

            string inputKind = g3.InputKind ?? "logits";
            if (inputKind != "logits" && inputKind != "log_probs") {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_INPUT_KIND",
                    "gate3.input_kind must be 'logits' or 'log_probs' (got '" + inputKind + "').");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            if (g3.FaultDelta != 0)
                ctx.Fail(H5ExitCode.GpuFaultOrTdr, "GPU_FAULT_DELTA_NONZERO", "gate3.fault_delta=" + g3.FaultDelta + " != 0.");
            if (g3.ClampCount != 0)
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_CLAMP_COUNT_NONZERO",
                    "gate3.clamp_count=" + g3.ClampCount + " != 0 (lossless parity forbids clamping).");

            double minTop1 = g3.PpBoundaryStrict ? Gate3MinTop1PpBoundary : Gate3MinTop1;
            if (g3.NTokens <= 0 || g3.VocabSize < 2) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_SHAPE", "gate3 requires n_tokens > 0 and vocab_size >= 2.");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            if (g3.NTokens != Gate3DefaultNTokens) {
                if (allowNon1022)
                    ctx.Warn("GATE3_NON_1022_SUBSET", "Using non-default n_tokens=" + g3.NTokens + " (strict default is 1022).");
                else
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_STRICT_N_TOKENS_FAIL",
                        "Strict mode requires n_tokens=1022 (got " + g3.NTokens + "); pass AllowNon1022 to override.");
            }

            if (g3.RefLogits == null || g3.CandLogits == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "MISSING_LOGIT_MATRICES", "gate3 requires ref_logits and cand_logits.");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }
            if (!ValidateMatrix(g3.RefLogits, g3.NTokens, g3.VocabSize, "gate3.ref_logits", ctx) ||
                !ValidateMatrix(g3.CandLogits, g3.NTokens, g3.VocabSize, "gate3.cand_logits", ctx)) {
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            int[] targets = g3.TargetTokenIds;
            if (targets != null) {
                if (targets.Length != g3.NTokens) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "TARGET_LENGTH_MISMATCH",
                        "target_token_ids length " + targets.Length + " != n_tokens " + g3.NTokens + ".");
                    return new H5Gate3Report { Passed = false, Context = ctx };
                }
                for (int i = 0; i < targets.Length; i++) {
                    if (targets[i] < 0 || targets[i] >= g3.VocabSize) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "TARGET_OUT_OF_RANGE",
                            "target_token_ids[" + i + "]=" + targets[i] + " outside [0, " + g3.VocabSize + ").");
                        return new H5Gate3Report { Passed = false, Context = ctx };
                    }
                }
            } else if (g3.AllowRefArgmaxTargets) {
                ctx.Warn("GATE3_REF_ARGMAX_TARGETS", "target_token_ids omitted; using argmax(ref) as PPL target.");
            } else {
                ctx.Fail(H5ExitCode.NumericalParityFail, "MISSING_TARGET_TOKEN_IDS",
                    "gate3.target_token_ids is required in strict mode.");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            var kls = new double[g3.NTokens];
            var refNlls = new double[g3.NTokens];
            var candNlls = new double[g3.NTokens];
            int top1Hits = 0;
            double maxKl = 0.0;

            for (int i = 0; i < g3.NTokens; i++) {
                double[] rRow = g3.RefLogits[i];
                double[] cRow = g3.CandLogits[i];
                double[] logP;
                double[] logQ;
                if (inputKind == "logits") {
                    logP = StableLogSoftmax(rRow);
                    logQ = StableLogSoftmax(cRow);
                } else {
                    if (!ValidateNormalizedLogProbs("ref_logits", i, rRow, ctx) ||
                        !ValidateNormalizedLogProbs("cand_logits", i, cRow, ctx)) {
                        return new H5Gate3Report { Passed = false, Context = ctx };
                    }
                    logP = rRow;
                    logQ = cRow;
                }

                double kl = KlFromLogProbs(logP, logQ);
                if (!IsFinite(kl)) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_KL_NON_FINITE",
                        "Row " + i + " produced non-finite KL divergence.");
                    return new H5Gate3Report { Passed = false, Context = ctx };
                }
                kls[i] = kl;
                if (kl > maxKl) maxKl = kl;

                int rTop = ArgMax(logP);
                int cTop = ArgMax(logQ);
                if (rTop == cTop) top1Hits++;

                int tgt = targets != null ? targets[i] : rTop;
                refNlls[i] = -logP[tgt];
                candNlls[i] = -logQ[tgt];
            }

            double meanKl = Fsum(kls) / g3.NTokens;
            double top1Agree = (double)top1Hits / g3.NTokens;
            double meanNllRef = Fsum(refNlls) / g3.NTokens;
            double meanNllCand = Fsum(candNlls) / g3.NTokens;

            if (meanNllRef > 700.0 || meanNllCand > 700.0) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_PPL_OVERFLOW",
                    "Mean NLL overflowed exp range.");
                return new H5Gate3Report { Passed = false, Context = ctx };
            }

            double pplRef = Math.Exp(meanNllRef);
            double pplCand = Math.Exp(meanNllCand);
            double relDeltaPpl = pplRef > 0.0 ? Math.Abs(pplCand - pplRef) / pplRef : double.PositiveInfinity;

            bool hardKlFail = meanKl > Gate3HardFailKl;
            if (meanKl > Gate3MaxMeanKl) {
                ctx.Fail(H5ExitCode.NumericalParityFail, hardKlFail ? "GATE3_KL_HARD_FAIL" : "GATE3_KL_FAIL",
                    "Mean KL=" + meanKl.ToString("E6", CultureInfo.InvariantCulture) + " exceeds 2.0e-03" +
                    (hardKlFail ? " (HARD FAIL > 5.0e-3!)" : "."));
            }
            if (top1Agree < minTop1) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_TOP1_FAIL",
                    "top1 agreement=" + (top1Agree * 100.0).ToString("F3", CultureInfo.InvariantCulture) + "% < " +
                    (minTop1 * 100.0).ToString("F2", CultureInfo.InvariantCulture) + "%.");
            }
            if (relDeltaPpl > Gate3MaxRelDeltaPpl) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE3_DELTA_PPL_FAIL",
                    "|delta PPL|=" + (relDeltaPpl * 100.0).ToString("F4", CultureInfo.InvariantCulture) + "% > 0.50%.");
            }

            return new H5Gate3Report {
                Passed = ctx.Passed,
                NTokens = g3.NTokens,
                VocabSize = g3.VocabSize,
                InputKind = inputKind,
                MeanKl = meanKl,
                MaxKl = maxKl,
                HardFailKl = hardKlFail,
                Top1Agreement = top1Agree,
                MinTop1Limit = minTop1,
                PplRef = pplRef,
                PplCand = pplCand,
                AbsRelDeltaPpl = relDeltaPpl,
                ClampCount = g3.ClampCount,
                FaultDelta = g3.FaultDelta,
                MetricsPopulated = true,
                Context = ctx
            };
        }

        static bool ValidateMatrix(double[][] mat, int rows, int cols, string pathLabel, H5GateContext ctx)
        {
            if (mat.Length != rows) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "SHAPE_MISMATCH",
                    "Matrix '" + pathLabel + "' has " + mat.Length + " rows, expected " + rows + ".");
                return false;
            }
            for (int r = 0; r < rows; r++) {
                double[] row = mat[r];
                if (row == null || row.Length != cols) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "SHAPE_MISMATCH",
                        "Row '" + pathLabel + "[" + r + "]' does not have length " + cols + ".");
                    return false;
                }
                for (int c = 0; c < cols; c++) {
                    if (!IsFinite(row[c])) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "NON_FINITE",
                            "NaN/Inf detected at '" + pathLabel + "[" + r + "][" + c + "]'.");
                        return false;
                    }
                }
            }
            return true;
        }

        static bool ValidateNormalizedLogProbs(string tag, int rowIdx, double[] row, H5GateContext ctx)
        {
            double m = row[0];
            for (int i = 0; i < row.Length; i++) {
                if (row[i] > 1e-5) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_LOG_PROB",
                        "gate3." + tag + "[" + rowIdx + "] contains positive log-probability > 1e-5.");
                    return false;
                }
                if (row[i] > m) m = row[i];
            }
            var exps = new double[row.Length];
            for (int i = 0; i < row.Length; i++)
                exps[i] = Math.Exp(row[i] - m);
            double lse = m + Math.Log(Fsum(exps));
            if (Math.Abs(lse) > 1e-4) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "UNNORMALIZED_LOG_PROBS",
                    "gate3." + tag + "[" + rowIdx + "] logsumexp=" + lse.ToString("E6", CultureInfo.InvariantCulture) +
                    " deviates from 0 by >1e-4.");
                return false;
            }
            return true;
        }

        // -------------------------------------------------------------------
        // Gate 4 -- Exact ndiff=0 Speculative Verification (T=0 Greedy Only)
        // -------------------------------------------------------------------

        internal static H5Gate4Report RunGate4(H5Gate4Request g4)
        {
            var ctx = new H5GateContext("gate4");
            if (g4 == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate4'.");
                return new H5Gate4Report { Passed = false, Context = ctx };
            }

            CheckProvenance(g4.IsSynthetic, g4.DataProvenance, g4.DeviceReceiptId, "gate4", ctx);

            if (g4.FaultDelta != 0)
                ctx.Fail(H5ExitCode.GpuFaultOrTdr, "GPU_FAULT_DELTA_NONZERO", "gate4.fault_delta=" + g4.FaultDelta + " != 0.");

            if (!IsFinite(g4.Temperature)) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "NON_FINITE", "Field 'gate4.temperature' contains NaN or Inf.");
            } else if (g4.Temperature != 0.0) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_NONZERO_TEMP_REJECTED",
                    "Gate 4 strict mode accepts T=0 greedy only (got temperature=" +
                    g4.Temperature.ToString(CultureInfo.InvariantCulture) + "); mixed T>0 runs are forbidden.");
            }

            if (g4.MixedTemperature)
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_MIXED_TEMP_REJECTED",
                    "gate4.mixed_temperature=true rejected (never mix T=0 and T>0).");

            if (g4.DraftTemperature.HasValue) {
                if (!IsFinite(g4.DraftTemperature.Value) || g4.DraftTemperature.Value != 0.0)
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_MIXED_TEMP_REJECTED",
                        "gate4.draft_temperature=" + g4.DraftTemperature.Value.ToString(CultureInfo.InvariantCulture) + " != 0.0 (T=0 greedy only).");
            }
            if (g4.VerifyTemperature.HasValue) {
                if (!IsFinite(g4.VerifyTemperature.Value) || g4.VerifyTemperature.Value != 0.0)
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_MIXED_TEMP_REJECTED",
                        "gate4.verify_temperature=" + g4.VerifyTemperature.Value.ToString(CultureInfo.InvariantCulture) + " != 0.0 (T=0 greedy only).");
            }

            if (g4.DraftsAccepted <= 0)
                ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_NO_DRAFTS_ACCEPTED",
                    "gate4.drafts_accepted=" + g4.DraftsAccepted + " must be > 0 (prevents vacuous pass).");

            int[] onToks = g4.DraftsOnTokens;
            int[] offToks = g4.DraftsOffTokens;
            if (onToks == null || onToks.Length == 0)
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_TOKEN_SEQ", "gate4.drafts_on_tokens must be a non-empty list of ints.");
            if (offToks == null || offToks.Length == 0)
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_TOKEN_SEQ", "gate4.drafts_off_tokens must be a non-empty list of ints.");

            int? ndiff = null;
            int? firstDiffIdx = null;
            if (onToks != null && onToks.Length > 0 && offToks != null && offToks.Length > 0) {
                int common = Math.Min(onToks.Length, offToks.Length);
                int diffs = 0;
                for (int i = 0; i < common; i++) {
                    if (onToks[i] != offToks[i]) {
                        if (!firstDiffIdx.HasValue) firstDiffIdx = i;
                        diffs++;
                    }
                }
                int lenDiff = Math.Abs(onToks.Length - offToks.Length);
                if (lenDiff > 0 && !firstDiffIdx.HasValue)
                    firstDiffIdx = common;
                ndiff = diffs + lenDiff;
                if (ndiff.Value != 0)
                    ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_NDIFF_NONZERO",
                        "Speculative parity failed: ndiff=" + ndiff.Value + " (first_diff_idx=" + firstDiffIdx.Value + ").");
            }

            if (g4.GumbelMaxU != null) {
                if (g4.GumbelMaxU.Length == 0) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "EMPTY_GUMBEL_LIST", "gate4.gumbel_max_u list must not be empty.");
                } else {
                    for (int i = 0; i < g4.GumbelMaxU.Length; i++) {
                        double uf = g4.GumbelMaxU[i];
                        if (!IsFinite(uf) || uf < 0.0 || uf > GumbelMaxUniformClamp) {
                            ctx.Fail(H5ExitCode.NumericalParityFail, "GUMBEL_MAX_UNCLAMPED",
                                "gate4.gumbel_max_u[" + i + "]=" + uf.ToString(CultureInfo.InvariantCulture) +
                                " violates [0.0, 0x1.fffffep-1f] clamp (+Inf bug hazard).");
                        }
                    }
                }
            }

            bool? canaryOk = null;
            if (g4.Canary8xHashes != null) {
                if (g4.Canary8xHashes.Length != 8) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_CANARY_COUNT",
                        "gate4.canary_8x_hashes must contain exactly 8 SHA-256 strings.");
                    canaryOk = false;
                } else {
                    bool allHex = true;
                    var uniq = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < 8; i++) {
                        if (!IsValidSha256Hex(g4.Canary8xHashes[i])) {
                            allHex = false;
                            break;
                        }
                        uniq.Add(g4.Canary8xHashes[i].ToLowerInvariant());
                    }
                    if (!allHex) {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_CANARY_HASH",
                            "gate4.canary_8x_hashes contains invalid SHA-256 hex.");
                        canaryOk = false;
                    } else {
                        canaryOk = uniq.Count == 1;
                        if (!canaryOk.Value)
                            ctx.Fail(H5ExitCode.NumericalParityFail, "GATE4_CANARY_DRIFT",
                                "8x greedy canary hashes are not identical.");
                    }
                }
            }

            return new H5Gate4Report {
                Passed = ctx.Passed,
                Temperature = IsFinite(g4.Temperature) ? (double?)g4.Temperature : null,
                DraftsAccepted = g4.DraftsAccepted,
                Ndiff = ndiff,
                FirstDiffIdx = firstDiffIdx,
                TokenCountOn = onToks != null ? (int?)onToks.Length : null,
                TokenCountOff = offToks != null ? (int?)offToks.Length : null,
                Canary8xIdentical = canaryOk,
                FaultDelta = g4.FaultDelta,
                Context = ctx
            };
        }

        // -------------------------------------------------------------------
        // S=4 CCS/BCS Overlap Validator & Dynamic COPY-Ordinal Enum
        // -------------------------------------------------------------------

        internal static H5S4OverlapReport RunS4Overlap(H5S4OverlapRequest s4)
        {
            var ctx = new H5GateContext("s4_overlap");
            if (s4 == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_OBJECT", "Expected JSON object at 's4_overlap'.");
                return new H5S4OverlapReport { Passed = false, Context = ctx };
            }

            // Always tag simulator timings strictly [MODEL_ASSUMPTION].
            ctx.Tag(ModelAssumptionTag);

            H5HardwareProfile hw = s4.HardwareProfile;
            if (hw == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_HW_PROFILE", "s4_overlap.hardware_profile is required.");
                return new H5S4OverlapReport { Passed = false, Context = ctx };
            }
            if (string.IsNullOrWhiteSpace(hw.DeviceArch))
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", "Missing required string field 's4_overlap.hardware_profile.device_arch'.");
            if (hw.QueueGroups == null || hw.QueueGroups.Count == 0) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_QUEUE_GROUPS", "hardware_profile.queue_groups must be a non-empty list.");
                return new H5S4OverlapReport { Passed = false, DeviceArch = hw.DeviceArch, Context = ctx };
            }

            var groupFlagsByOrd = new Dictionary<int, HashSet<string>>();
            var groupNumQByOrd = new Dictionary<int, int>();
            var copyOnlyOrds = new List<int>();
            var computeOrds = new List<int>();

            for (int idx = 0; idx < hw.QueueGroups.Count; idx++) {
                var g = hw.QueueGroups[idx];
                string gPath = "hardware_profile.queue_groups[" + idx + "]";
                if (g == null || g.Ordinal < 0 || g.NumQueues < 1) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_QUEUE_GROUP",
                        gPath + ": requires ordinal >= 0 and num_queues >= 1.");
                    continue;
                }
                if (g.Flags == null || g.Flags.Length == 0) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_QUEUE_FLAGS",
                        gPath + ".flags must be a non-empty string list.");
                    continue;
                }
                if (groupFlagsByOrd.ContainsKey(g.Ordinal)) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "DUPLICATE_QUEUE_ORDINAL",
                        gPath + ": duplicate ordinal=" + g.Ordinal + ".");
                    continue;
                }
                var flags = new HashSet<string>(StringComparer.Ordinal);
                bool badFlag = false;
                for (int f = 0; f < g.Flags.Length; f++) {
                    if (g.Flags[f] == null) { badFlag = true; break; }
                    flags.Add(g.Flags[f].Trim().ToUpperInvariant());
                }
                if (badFlag) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_QUEUE_FLAGS",
                        gPath + ".flags must contain strings only.");
                    continue;
                }
                groupFlagsByOrd[g.Ordinal] = flags;
                groupNumQByOrd[g.Ordinal] = g.NumQueues;
                if (flags.Contains("COMPUTE")) computeOrds.Add(g.Ordinal);
                if (flags.Contains("COPY") && !flags.Contains("COMPUTE")) copyOnlyOrds.Add(g.Ordinal);
            }

            copyOnlyOrds.Sort();
            computeOrds.Sort();

            if (hw.HardcodedBcs1Assumed) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "HARDCODED_BCS1_REJECTED",
                    "Hardcoded BCS1 assumption rejected on '" + hw.DeviceArch +
                    "': use dynamic COPY-only ordinal enumeration (found " + copyOnlyOrds.Count +
                    " copy-only group(s): [" + string.Join(", ", copyOnlyOrds) + "]).");
            }

            if (hw.RequestedCopyOrdinalNames != null) {
                for (int i = 0; i < hw.RequestedCopyOrdinalNames.Length; i++) {
                    string rawItem = hw.RequestedCopyOrdinalNames[i] ?? "";
                    string norm = rawItem.Trim().ToUpperInvariant();
                    if ((norm == "BCS1" || norm == "BCS2" || norm == "BCS3") && copyOnlyOrds.Count < 2) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "UNENUMERATED_BCS_ENGINE",
                            "Requested '" + rawItem + "' on '" + hw.DeviceArch + "', but dynamic enum found only " +
                            copyOnlyOrds.Count + " copy-only ordinal(s): [" + string.Join(", ", copyOnlyOrds) + "].");
                    } else {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_COPY_ORDINAL_SPEC",
                            "String copy ordinal '" + rawItem + "' rejected; enumerate integer ordinals dynamically.");
                    }
                }
            }

            if (hw.RequestedCopyOrdinals != null) {
                for (int i = 0; i < hw.RequestedCopyOrdinals.Length; i++) {
                    int ord = hw.RequestedCopyOrdinals[i];
                    if (!copyOnlyOrds.Contains(ord)) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "UNENUMERATED_COPY_ORDINAL",
                            "Requested COPY-only ordinal " + ord + " not found in dynamic enum [" +
                            string.Join(", ", copyOnlyOrds) + "] on '" + hw.DeviceArch + "'.");
                    }
                }
            }

            if (s4.NumSubtiles <= 0) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_NUM_SUBTILES", "s4_overlap.num_subtiles must be > 0.");
                return new H5S4OverlapReport {
                    Passed = false, DeviceArch = hw.DeviceArch,
                    CopyOnlyOrdinals = copyOnlyOrds.ToArray(), ComputeOrdinals = computeOrds.ToArray(), Context = ctx
                };
            }
            if (s4.StrictS4 && s4.NumSubtiles != 4)
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "S4_REQUIRED",
                    "Strict S=4 mode requires num_subtiles=4 (got " + s4.NumSubtiles + ").");

            if (s4.Ops == null || s4.Ops.Count == 0) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_OPS", "s4_overlap.ops must be a non-empty list.");
                return new H5S4OverlapReport {
                    Passed = false, DeviceArch = hw.DeviceArch,
                    CopyOnlyOrdinals = copyOnlyOrds.ToArray(), ComputeOrdinals = computeOrds.ToArray(), Context = ctx
                };
            }

            var ops = new Dictionary<string, H5S4OpSpec>(StringComparer.Ordinal);
            var opOrder = new List<string>();
            for (int idx = 0; idx < s4.Ops.Count; idx++) {
                var op = s4.Ops[idx];
                string oPath = "s4_overlap.ops[" + idx + "]";
                if (op == null || string.IsNullOrWhiteSpace(op.Id) || string.IsNullOrWhiteSpace(op.QueueKind) ||
                    string.IsNullOrWhiteSpace(op.Buffer) || string.IsNullOrWhiteSpace(op.Mode)) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_FIELD", oPath + ": missing required op fields.");
                    continue;
                }
                if (ops.ContainsKey(op.Id)) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "DUPLICATE_OP_ID", oPath + ": duplicate op id '" + op.Id + "'.");
                    continue;
                }
                string qk = op.QueueKind.Trim().ToUpperInvariant();
                if (qk != "CCS" && qk != "BCS") {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_QUEUE_KIND", oPath + " (" + op.Id + "): queue_kind must be 'CCS' or 'BCS'.");
                    continue;
                }
                string mode = op.Mode.Trim().ToLowerInvariant();
                if (mode != "read" && mode != "write" && mode != "rw") {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_ACCESS_MODE", oPath + " (" + op.Id + "): mode must be 'read', 'write', or 'rw'.");
                    continue;
                }
                if (!IsFinite(op.DurationUs) || op.DurationUs <= 0.0) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_DURATION", oPath + " (" + op.Id + "): duration_us must be finite > 0.");
                    continue;
                }
                if (op.Subtile < 0 || op.Subtile >= s4.NumSubtiles) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "SUBTILE_OUT_OF_RANGE",
                        oPath + " (" + op.Id + "): subtile=" + op.Subtile + " outside [0, " + s4.NumSubtiles + ").");
                    continue;
                }
                if (!groupFlagsByOrd.ContainsKey(op.Ordinal)) {
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "OP_UNENUMERATED_ORDINAL",
                        oPath + " (" + op.Id + "): ordinal=" + op.Ordinal + " does not exist in dynamic queue_groups.");
                    continue;
                }
                var gFlags = groupFlagsByOrd[op.Ordinal];
                if (qk == "CCS" && !gFlags.Contains("COMPUTE"))
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "CCS_ON_NON_COMPUTE_QUEUE",
                        oPath + " (" + op.Id + "): CCS op placed on non-COMPUTE ordinal=" + op.Ordinal + ".");
                if (qk == "BCS" && !(gFlags.Contains("COPY") && !gFlags.Contains("COMPUTE")))
                    ctx.Fail(H5ExitCode.TransportOrLatencyFail, "BCS_ON_WRONG_QUEUE",
                        oPath + " (" + op.Id + "): BCS op placed on ordinal=" + op.Ordinal + ".");

                ops[op.Id] = new H5S4OpSpec {
                    Id = op.Id,
                    Ordinal = op.Ordinal,
                    QueueKind = qk,
                    Subtile = op.Subtile,
                    Stage = string.IsNullOrEmpty(op.Stage) ? "generic" : op.Stage,
                    Buffer = op.Buffer,
                    Mode = mode,
                    DurationUs = op.DurationUs,
                    Deps = op.Deps ?? Array.Empty<string>()
                };
                opOrder.Add(op.Id);
            }

            var queueEdges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string oid in opOrder)
                queueEdges[oid] = new List<string>();

            foreach (string oid in opOrder) {
                string[] deps = ops[oid].Deps;
                for (int i = 0; i < deps.Length; i++) {
                    string dep = deps[i];
                    if (dep == null || !ops.ContainsKey(dep)) {
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_DEP_BARRIER",
                            "Op '" + oid + "' depends on unknown op '" + (dep ?? "") + "'.");
                        continue;
                    }
                    queueEdges[dep].Add(oid);
                }
            }

            var lastOnOrd = new Dictionary<int, string>();
            foreach (string oid in opOrder) {
                int ordI = ops[oid].Ordinal;
                string prevId;
                if (lastOnOrd.TryGetValue(ordI, out prevId) && groupNumQByOrd[ordI] == 1) {
                    if (!queueEdges[prevId].Contains(oid))
                        queueEdges[prevId].Add(oid);
                }
                lastOnOrd[ordI] = oid;
            }

            // Kahn topological sort for cycle detection
            var indeg = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string oid in opOrder) indeg[oid] = 0;
            foreach (string u in opOrder) {
                foreach (string v in queueEdges[u])
                    indeg[v] = indeg[v] + 1;
            }
            var q = new Queue<string>();
            foreach (string oid in opOrder) {
                if (indeg[oid] == 0) q.Enqueue(oid);
            }
            var topo = new List<string>(opOrder.Count);
            while (q.Count > 0) {
                string u = q.Dequeue();
                topo.Add(u);
                foreach (string v in queueEdges[u]) {
                    indeg[v] = indeg[v] - 1;
                    if (indeg[v] == 0) q.Enqueue(v);
                }
            }

            if (topo.Count != ops.Count) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "DAG_CYCLE_DETECTED",
                    "Cycle detected in S=4 CCS/BCS dependency/queue graph.");
                return new H5S4OverlapReport {
                    Passed = false,
                    DeviceArch = hw.DeviceArch,
                    CopyOnlyOrdinals = copyOnlyOrds.ToArray(),
                    ComputeOrdinals = computeOrds.ToArray(),
                    Context = ctx
                };
            }

            // Transitive happens-before reachability
            var reach = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (string oid in opOrder) reach[oid] = new HashSet<string>(StringComparer.Ordinal);
            for (int ti = topo.Count - 1; ti >= 0; ti--) {
                string u = topo[ti];
                foreach (string v in queueEdges[u]) {
                    reach[u].Add(v);
                    foreach (string w in reach[v])
                        reach[u].Add(w);
                }
            }

            var hazards = new List<H5S4Hazard>();
            var byBuf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string oid in opOrder) {
                string b = ops[oid].Buffer;
                List<string> list;
                if (!byBuf.TryGetValue(b, out list)) {
                    list = new List<string>();
                    byBuf[b] = list;
                }
                list.Add(oid);
            }

            foreach (var kv in byBuf) {
                string bufName = kv.Key;
                List<string> ids = kv.Value;
                for (int i = 0; i < ids.Count; i++) {
                    var a = ops[ids[i]];
                    for (int j = i + 1; j < ids.Count; j++) {
                        var b = ops[ids[j]];
                        if (a.Mode == "read" && b.Mode == "read") continue;
                        if (reach[a.Id].Contains(b.Id) || reach[b.Id].Contains(a.Id)) continue;
                        string kind = (a.Mode != "read" && b.Mode != "read") ? "WAW" : "RAW_OR_WAR";
                        hazards.Add(new H5S4Hazard { Buffer = bufName, OpA = a.Id, OpB = b.Id, Hazard = kind });
                        ctx.Fail(H5ExitCode.TransportOrLatencyFail, "S4_CROSS_ENGINE_HAZARD",
                            "Missing barrier between '" + a.Id + "' (" + a.QueueKind + " ord=" + a.Ordinal +
                            ") and '" + b.Id + "' (" + b.QueueKind + " ord=" + b.Ordinal + ") on buffer '" +
                            bufName + "' (" + kind + ").");
                    }
                }
            }

            // Analytical timeline simulator ([MODEL_ASSUMPTION])
            var queueFreeUs = new Dictionary<int, double>();
            foreach (int ord in groupFlagsByOrd.Keys) queueFreeUs[ord] = 0.0;
            var endUs = new Dictionary<string, double>(StringComparer.Ordinal);
            var timeline = new List<H5S4TimelineEntry>(topo.Count);

            foreach (string oid in topo) {
                var op = ops[oid];
                double depReady = 0.0;
                for (int i = 0; i < op.Deps.Length; i++) {
                    double dEnd;
                    if (endUs.TryGetValue(op.Deps[i], out dEnd) && dEnd > depReady)
                        depReady = dEnd;
                }
                double qReady = queueFreeUs[op.Ordinal];
                double start = Math.Max(depReady, qReady);
                double finish = start + op.DurationUs;
                queueFreeUs[op.Ordinal] = finish;
                endUs[oid] = finish;
                timeline.Add(new H5S4TimelineEntry {
                    Id = oid,
                    Ordinal = op.Ordinal,
                    QueueKind = op.QueueKind,
                    Subtile = op.Subtile,
                    Stage = op.Stage,
                    StartUs = start,
                    EndUs = finish,
                    DurationUs = op.DurationUs
                });
            }

            double serialMakespan = Fsum(opOrder.Select(id => ops[id].DurationUs));
            double overlappedMakespan = endUs.Count > 0 ? endUs.Values.Max() : 0.0;
            double simGainPct = overlappedMakespan > 0.0
                ? ((serialMakespan - overlappedMakespan) / overlappedMakespan) * 100.0
                : 0.0;

            int? ndiffS4 = null;
            if (s4.SerialTokens != null || s4.OverlappedTokens != null) {
                if (s4.SerialTokens == null || s4.OverlappedTokens == null ||
                    s4.SerialTokens.Length == 0 || s4.OverlappedTokens.Length == 0) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_S4_TOKENS",
                        "s4_overlap serial_tokens and overlapped_tokens must both be non-empty int lists.");
                } else {
                    int common = Math.Min(s4.SerialTokens.Length, s4.OverlappedTokens.Length);
                    int diffs = 0;
                    for (int i = 0; i < common; i++) {
                        if (s4.SerialTokens[i] != s4.OverlappedTokens[i]) diffs++;
                    }
                    ndiffS4 = diffs + Math.Abs(s4.SerialTokens.Length - s4.OverlappedTokens.Length);
                    if (ndiffS4.Value != 0)
                        ctx.Fail(H5ExitCode.NumericalParityFail, "S4_OVERLAP_NDIFF_NONZERO",
                            "S=4 overlap parity failed: ndiff=" + ndiffS4.Value + ".");
                }
            }

            return new H5S4OverlapReport {
                Passed = ctx.Passed,
                DeviceArch = hw.DeviceArch,
                NumSubtiles = s4.NumSubtiles,
                CopyOnlyOrdinals = copyOnlyOrds.ToArray(),
                ComputeOrdinals = computeOrds.ToArray(),
                Hazards = hazards.ToArray(),
                Ndiff = ndiffS4,
                Simulation = new H5S4SimulationReport {
                    SerialMakespanUs = serialMakespan,
                    OverlappedMakespanUs = overlappedMakespan,
                    SimulatedThroughputGainPct = simGainPct,
                    Timeline = timeline.ToArray()
                },
                Context = ctx
            };
        }

        // -------------------------------------------------------------------
        // Sample Payload Generator ([MODEL_ASSUMPTION])
        // -------------------------------------------------------------------

        internal static H5SuiteRequest BuildSampleSuite()
        {
            var intRef = new double[16];
            for (int i = 0; i < 16; i++) intRef[i] = i * 3 - 15;

            var fp16Ref = new double[32];
            var fp16A = new double[32];
            var fp16B = new double[32];
            for (int i = 0; i < 32; i++) {
                double v = Math.Sin(i * 0.37) * 4.0;
                fp16Ref[i] = v;
                double q = Fp16BitsToF32(F32ToFp16RneBits(v));
                fp16A[i] = q;
                fp16B[i] = q;
            }

            var bf16Ref = new double[32];
            var bf16A = new double[32];
            var bf16B = new double[32];
            for (int i = 0; i < 32; i++) {
                double v = Math.Cos(i * 0.29) * 3.0;
                bf16Ref[i] = v;
                double q = Bf16BitsToF32(F32ToBf16RneBits(v));
                bf16A[i] = q;
                bf16B[i] = q;
            }

            var echoMsg4k = new byte[4096];
            for (int i = 0; i < 4096; i++) echoMsg4k[i] = (byte)((i * 17 + 31) & 0xFF);

            var q8Ref = new double[256];
            for (int i = 0; i < 256; i++) q8Ref[i] = Math.Sin(i * 0.13) * 2.5 + Math.Cos(i * 0.41) * 0.7;
            byte[] qsBytes, dsBytes;
            PackQ8_0Planar(q8Ref, out qsBytes, out dsBytes);
            var combinedWire = new byte[qsBytes.Length + dsBytes.Length];
            Buffer.BlockCopy(qsBytes, 0, combinedWire, 0, qsBytes.Length);
            Buffer.BlockCopy(dsBytes, 0, combinedWire, qsBytes.Length, dsBytes.Length);
            string q8WireSha = ComputeSha256Hex(combinedWire);

            const int nTok = Gate3DefaultNTokens;
            const int vocab = 16;
            var refLogits = new double[nTok][];
            var candLogits = new double[nTok][];
            var targets = new int[nTok];
            for (int i = 0; i < nTok; i++) {
                int tgt = (i * 7 + 3) % vocab;
                targets[i] = tgt;
                var rRow = new double[vocab];
                var cRow = new double[vocab];
                for (int j = 0; j < vocab; j++) {
                    double rv = Math.Sin((i + 1) * (j + 1) * 0.11) * 1.2;
                    if (j == tgt) rv += 3.5;
                    double cv = rv + (((i + j) % 2 == 0) ? 0.01 : -0.01);
                    rRow[j] = Math.Round(rv, 6);
                    cRow[j] = Math.Round(cv, 6);
                }
                refLogits[i] = rRow;
                candLogits[i] = cRow;
            }

            string canaryHash = ComputeSha256Hex(Encoding.UTF8.GetBytes("arcane-h5-synthetic-canary-t0"));
            var canaryArr = new string[8];
            for (int i = 0; i < 8; i++) canaryArr[i] = canaryHash;

            var s4Ops = new List<H5S4OpSpec>(8);
            for (int s = 0; s < 4; s++) {
                s4Ops.Add(new H5S4OpSpec {
                    Id = "ccs_s" + s,
                    Ordinal = 0,
                    QueueKind = "CCS",
                    Subtile = s,
                    Stage = "compute",
                    Buffer = "tile_buf_" + s,
                    Mode = "write",
                    Deps = s >= 2 ? new[] { "copy_s" + (s - 2) } : Array.Empty<string>(),
                    DurationUs = 20.0
                });
                s4Ops.Add(new H5S4OpSpec {
                    Id = "copy_s" + s,
                    Ordinal = 1,
                    QueueKind = "BCS",
                    Subtile = s,
                    Stage = "copy_out",
                    Buffer = "tile_buf_" + s,
                    Mode = "read",
                    Deps = new[] { "ccs_s" + s },
                    DurationUs = 10.0
                });
            }

            return new H5SuiteRequest {
                Schema = InputSchemaVersion,
                IsSynthetic = true,
                DataProvenance = "synthetic",
                Disclaimer = ModelAssumptionTag + " Synthetic reference fixture for CI/unit testing; NOT silicon receipts.",
                Handshake = new H5HandshakeRequest {
                    Magic = HandshakeMagicStr,
                    AbiMajor = 1,
                    AbiMinor = 0,
                    EndianTagHex = "0x0102",
                    SrcVendor = "intel_l0",
                    DstVendor = "nvidia_cuda",
                    SrcArch = "bmg_g31",
                    DstArch = "sm_75",
                    SrcDtype = "bf16",
                    DstDtype = "fp16",
                    SrcFp8Fmt = "none",
                    DstFp8Fmt = "none",
                    SrcMxFmt = "none",
                    DstMxFmt = "none",
                    RangePolicy = "STRICT_FP32_PROMOTE",
                    TransportTier = "TIER_A_SPIN",
                    SpinCapMs = 40.0,
                    Os = "linux",
                    CrossRc = true
                },
                Gate1 = new H5Gate1Request {
                    IsSynthetic = true,
                    Cases = new List<H5Gate1Case> {
                        new H5Gate1Case {
                            Name = "q8_0_exact_int_dot",
                            OpKind = "int_quant",
                            Dtype = "q8_0",
                            IsSynthetic = true,
                            RefFp64 = intRef,
                            PluginA = (double[])intRef.Clone(),
                            PluginB = (double[])intRef.Clone()
                        },
                        new H5Gate1Case {
                            Name = "fp16_gemm_tile",
                            OpKind = "fp16_gemm",
                            Dtype = "fp16",
                            IsSynthetic = true,
                            PluginAArch = "bmg_g31",
                            PluginBArch = "sm_75",
                            RefFp64 = fp16Ref,
                            PluginA = fp16A,
                            PluginB = fp16B
                        },
                        new H5Gate1Case {
                            Name = "bf16_gemm_tile",
                            OpKind = "bf16_gemm",
                            Dtype = "bf16",
                            IsSynthetic = true,
                            PluginAArch = "bmg_g31",
                            PluginBArch = "gfx1200",
                            RefFp64 = bf16Ref,
                            PluginA = bf16A,
                            PluginB = bf16B
                        }
                    }
                },
                Gate2 = new H5Gate2Request {
                    IsSynthetic = true,
                    RingOwner = new H5RingOwnerSpec {
                        NodeId = "s0",
                        Backend = "intel_l0_neo",
                        DeviceName = "Arc Pro B70"
                    },
                    EchoCases = new List<H5EchoCase> {
                        new H5EchoCase {
                            Name = "wc_ring_echo_4kib",
                            ExpectedSha256 = ComputeSha256Hex(echoMsg4k),
                            Payload = echoMsg4k
                        }
                    },
                    Q8_0Cases = new List<H5Q8_0Case> {
                        new H5Q8_0Case {
                            Name = "q8_0_planar_256",
                            RefFp32 = q8Ref,
                            QsBytes = qsBytes,
                            DFp16Bytes = dsBytes,
                            ExpectedWireSha256 = q8WireSha
                        }
                    },
                    Sm75BoundaryChecks = new List<H5Sm75BoundaryCheck> {
                        new H5Sm75BoundaryCheck {
                            Name = "sm75_safe_32768",
                            RangePolicy = "STRICT_FP32_PROMOTE",
                            DstDtypeEmitted = "fp16",
                            Fp32PromotedFlag = false,
                            ClampCount = 0,
                            Bf16Values = new[] { 0.0, -32768.0, 32768.0, 12.5 }
                        },
                        new H5Sm75BoundaryCheck {
                            Name = "sm75_overflow_32769_promoted",
                            RangePolicy = "STRICT_FP32_PROMOTE",
                            DstDtypeEmitted = "fp32",
                            Fp32PromotedFlag = true,
                            ClampCount = 0,
                            Bf16Values = new[] { 0.0, 32769.0, -1024.0 }
                        }
                    },
                    LatencyProbe = new H5LatencyProbe {
                        IsSynthetic = true,
                        P50Us = 18.5,
                        P95Us = 24.0,
                        StalledPeerTimeoutMs = 42.0,
                        TdrEvents = 0
                    }
                },
                Gate3 = new H5Gate3Request {
                    IsSynthetic = true,
                    InputKind = "logits",
                    NTokens = nTok,
                    VocabSize = vocab,
                    PpBoundaryStrict = false,
                    ClampCount = 0,
                    FaultDelta = 0,
                    TargetTokenIds = targets,
                    RefLogits = refLogits,
                    CandLogits = candLogits
                },
                Gate4 = new H5Gate4Request {
                    IsSynthetic = true,
                    Temperature = 0.0,
                    MixedTemperature = false,
                    DraftsAccepted = 42,
                    FaultDelta = 0,
                    DraftsOnTokens = new[] { 101, 202, 303, 404, 505, 606 },
                    DraftsOffTokens = new[] { 101, 202, 303, 404, 505, 606 },
                    GumbelMaxU = new[] { 0.0, 0.25, 0.5, GumbelMaxUniformClamp },
                    Canary8xHashes = canaryArr
                },
                S4Overlap = new H5S4OverlapRequest {
                    HardwareProfile = new H5HardwareProfile {
                        DeviceArch = "bmg_g31",
                        QueueGroups = new List<H5QueueGroupSpec> {
                            new H5QueueGroupSpec { Ordinal = 0, Flags = new[] { "COMPUTE", "COPY", "COOP" }, NumQueues = 1 },
                            new H5QueueGroupSpec { Ordinal = 1, Flags = new[] { "COPY" }, NumQueues = 1 }
                        },
                        RequestedCopyOrdinals = new[] { 1 },
                        HardcodedBcs1Assumed = false
                    },
                    NumSubtiles = 4,
                    StrictS4 = true,
                    Ops = s4Ops,
                    SerialTokens = new[] { 10, 20, 30, 40 },
                    OverlappedTokens = new[] { 10, 20, 30, 40 }
                }
            };
        }

        // -------------------------------------------------------------------
        // Top-level Suite Evaluator
        // -------------------------------------------------------------------

        internal static HashSet<string> ParseGatesArg(string raw)
        {
            string norm = (raw ?? "").Trim().ToLowerInvariant();
            if (norm == "all")
                return new HashSet<string>(StringComparer.Ordinal) { "handshake", "1", "2", "3", "4", "s4" };
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["handshake"] = "handshake",
                ["hs"] = "handshake",
                ["1"] = "1",
                ["gate1"] = "1",
                ["2"] = "2",
                ["gate2"] = "2",
                ["3"] = "3",
                ["gate3"] = "3",
                ["4"] = "4",
                ["gate4"] = "4",
                ["s4"] = "s4",
                ["s4_overlap"] = "s4"
            };
            var selected = new HashSet<string>(StringComparer.Ordinal);
            foreach (string part in norm.Split(',')) {
                string p = part.Trim();
                if (p.Length == 0) continue;
                string mapped;
                if (!aliases.TryGetValue(p, out mapped))
                    throw new ArgumentException("Unknown gate selector '" + p + "' (expected handshake,1,2,3,4,s4 or all).");
                selected.Add(mapped);
            }
            if (selected.Count == 0)
                throw new ArgumentException("Empty gates selection.");
            return selected;
        }

        internal static H5SuiteReceipt EvaluateSuite(H5SuiteRequest payload, H5SuiteOptions options = null)
        {
            var opts = options ?? new H5SuiteOptions();
            var rootCtx = new H5GateContext("root");
            if (payload == null) {
                rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_ROOT", "Input suite request must not be null.");
                return FinalizeReceipt(null, null, null, null, null, null, new[] { rootCtx });
            }

            ISet<string> active = opts.SelectedGates ??
                new HashSet<string>(StringComparer.Ordinal) { "handshake", "1", "2", "3", "4", "s4" };

            if ((payload.IsSynthetic.HasValue && payload.IsSynthetic.Value) ||
                string.Equals(payload.DataProvenance, "synthetic", StringComparison.OrdinalIgnoreCase)) {
                rootCtx.Tag(ModelAssumptionTag);
            }

            var ctxs = new List<H5GateContext> { rootCtx };
            H5HandshakeReport hsRep = null;
            H5Gate1Report g1Rep = null;
            H5Gate2Report g2Rep = null;
            H5Gate3Report g3Rep = null;
            H5Gate4Report g4Rep = null;
            H5S4OverlapReport s4Rep = null;

            if (active.Contains("handshake")) {
                if (payload.Handshake == null) {
                    rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_SECTION", "Missing required 'handshake' section.");
                } else {
                    hsRep = RunHandshake(payload.Handshake);
                    ctxs.Add(hsRep.Context);
                }
            }
            if (active.Contains("1")) {
                if (payload.Gate1 == null) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate1' section.");
                } else {
                    g1Rep = RunGate1(payload.Gate1);
                    ctxs.Add(g1Rep.Context);
                }
            }
            if (active.Contains("2")) {
                if (payload.Gate2 == null) {
                    rootCtx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_SECTION", "Missing required 'gate2' section.");
                } else {
                    g2Rep = RunGate2(payload.Gate2, opts.EnforceS0RingOwner);
                    ctxs.Add(g2Rep.Context);
                }
            }
            if (active.Contains("3")) {
                if (payload.Gate3 == null) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate3' section.");
                } else {
                    g3Rep = RunGate3(payload.Gate3, opts.AllowNon1022);
                    ctxs.Add(g3Rep.Context);
                }
            }
            if (active.Contains("4")) {
                if (payload.Gate4 == null) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate4' section.");
                } else {
                    g4Rep = RunGate4(payload.Gate4);
                    ctxs.Add(g4Rep.Context);
                }
            }
            if (active.Contains("s4")) {
                if (payload.S4Overlap == null) {
                    if (opts.SelectedGates != null && opts.SelectedGates.Contains("s4"))
                        rootCtx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_SECTION", "Missing required 's4_overlap' section.");
                } else {
                    s4Rep = RunS4Overlap(payload.S4Overlap);
                    ctxs.Add(s4Rep.Context);
                }
            }

            return FinalizeReceipt(hsRep, g1Rep, g2Rep, g3Rep, g4Rep, s4Rep, ctxs);
        }

        // Strict JSON evaluator matching h5_4gate_runner.py schema (bool disallowed as number,
        // binary file descriptors confined inside baseDir when provided).
        internal static H5SuiteReceipt EvaluateSuiteJson(string rawJson, string baseDir = null, H5SuiteOptions options = null)
        {
            var opts = options ?? new H5SuiteOptions();
            var rootCtx = new H5GateContext("root");
            if (string.IsNullOrWhiteSpace(rawJson)) {
                rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INPUT_LOAD_FAIL", "Input JSON is empty.");
                return FinalizeReceipt(null, null, null, null, null, null, new[] { rootCtx });
            }
            object parsed;
            try {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                parsed = ser.DeserializeObject(rawJson);
            } catch (Exception ex) {
                rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INPUT_LOAD_FAIL", "Failed to parse JSON: " + ex.Message);
                return FinalizeReceipt(null, null, null, null, null, null, new[] { rootCtx });
            }

            var rootDict = parsed as IDictionary<string, object>;
            if (rootDict == null) {
                rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_ROOT", "Input JSON root must be an object.");
                return FinalizeReceipt(null, null, null, null, null, null, new[] { rootCtx });
            }

            bool isSynthBool;
            string provStr;
            if ((TryGetStrictBool(rootDict, "is_synthetic", out isSynthBool) && isSynthBool) ||
                (TryGetStrictString(rootDict, "data_provenance", out provStr) &&
                 string.Equals(provStr, "synthetic", StringComparison.OrdinalIgnoreCase))) {
                rootCtx.Tag(ModelAssumptionTag);
            }

            ISet<string> active = opts.SelectedGates ??
                new HashSet<string>(StringComparer.Ordinal) { "handshake", "1", "2", "3", "4", "s4" };

            var ctxs = new List<H5GateContext> { rootCtx };
            H5HandshakeReport hsRep = null;
            H5Gate1Report g1Rep = null;
            H5Gate2Report g2Rep = null;
            H5Gate3Report g3Rep = null;
            H5Gate4Report g4Rep = null;
            H5S4OverlapReport s4Rep = null;

            object sec;
            if (active.Contains("handshake")) {
                if (!rootDict.TryGetValue("handshake", out sec)) {
                    rootCtx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_SECTION", "Missing required 'handshake' section.");
                } else {
                    var c = new H5GateContext("handshake");
                    var req = ParseHandshakeJson(sec, c);
                    if (req != null && c.Findings.Count == 0) {
                        hsRep = RunHandshake(req);
                        ctxs.Add(hsRep.Context);
                    } else {
                        hsRep = new H5HandshakeReport { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            if (active.Contains("1")) {
                if (!rootDict.TryGetValue("gate1", out sec)) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate1' section.");
                } else {
                    var c = new H5GateContext("gate1");
                    var req = ParseGate1Json(sec, baseDir, c);
                    if (req != null && req.Cases.Count > 0) {
                        g1Rep = RunGate1(req);
                        MergeContext(g1Rep.Context, c);
                        g1Rep.Passed = g1Rep.Context.Passed;
                        ctxs.Add(g1Rep.Context);
                    } else {
                        g1Rep = new H5Gate1Report { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            if (active.Contains("2")) {
                if (!rootDict.TryGetValue("gate2", out sec)) {
                    rootCtx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_SECTION", "Missing required 'gate2' section.");
                } else {
                    var c = new H5GateContext("gate2");
                    var req = ParseGate2Json(sec, baseDir, c);
                    if (req != null) {
                        g2Rep = RunGate2(req, opts.EnforceS0RingOwner);
                        MergeContext(g2Rep.Context, c);
                        g2Rep.Passed = g2Rep.Context.Passed;
                        ctxs.Add(g2Rep.Context);
                    } else {
                        g2Rep = new H5Gate2Report { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            if (active.Contains("3")) {
                if (!rootDict.TryGetValue("gate3", out sec)) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate3' section.");
                } else {
                    var c = new H5GateContext("gate3");
                    var req = ParseGate3Json(sec, baseDir, c);
                    if (req != null && c.Findings.Count == 0) {
                        g3Rep = RunGate3(req, opts.AllowNon1022);
                        ctxs.Add(g3Rep.Context);
                    } else {
                        g3Rep = new H5Gate3Report { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            if (active.Contains("4")) {
                if (!rootDict.TryGetValue("gate4", out sec)) {
                    rootCtx.Fail(H5ExitCode.NumericalParityFail, "MISSING_SECTION", "Missing required 'gate4' section.");
                } else {
                    var c = new H5GateContext("gate4");
                    var req = ParseGate4Json(sec, c);
                    if (req != null) {
                        g4Rep = RunGate4(req);
                        MergeContext(g4Rep.Context, c);
                        g4Rep.Passed = g4Rep.Context.Passed;
                        ctxs.Add(g4Rep.Context);
                    } else {
                        g4Rep = new H5Gate4Report { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            if (active.Contains("s4")) {
                if (!rootDict.TryGetValue("s4_overlap", out sec)) {
                    if (opts.SelectedGates != null && opts.SelectedGates.Contains("s4"))
                        rootCtx.Fail(H5ExitCode.TransportOrLatencyFail, "MISSING_SECTION", "Missing required 's4_overlap' section.");
                } else {
                    var c = new H5GateContext("s4_overlap");
                    var req = ParseS4Json(sec, c);
                    if (req != null) {
                        s4Rep = RunS4Overlap(req);
                        MergeContext(s4Rep.Context, c);
                        s4Rep.Passed = s4Rep.Context.Passed;
                        ctxs.Add(s4Rep.Context);
                    } else {
                        s4Rep = new H5S4OverlapReport { Passed = false, Context = c };
                        ctxs.Add(c);
                    }
                }
            }

            return FinalizeReceipt(hsRep, g1Rep, g2Rep, g3Rep, g4Rep, s4Rep, ctxs);
        }

        static void MergeContext(H5GateContext target, H5GateContext extra)
        {
            foreach (var f in extra.Findings)
                target.Fail(f.ExitCode, f.Code, f.Message, f.Detail);
            foreach (var w in extra.Warnings)
                target.Warn(w.Code, w.Message, w.Detail);
            foreach (var t in extra.Tags)
                target.Tag(t);
        }

        static H5SuiteReceipt FinalizeReceipt(
            H5HandshakeReport hs, H5Gate1Report g1, H5Gate2Report g2,
            H5Gate3Report g3, H5Gate4Report g4, H5S4OverlapReport s4,
            IList<H5GateContext> ctxs)
        {
            var exitCodes = new List<H5ExitCode>(ctxs.Count);
            var findings = new List<H5Finding>();
            var warnings = new List<H5Warning>();
            var tags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ctxs.Count; i++) {
                exitCodes.Add(ctxs[i].ExitCode);
                findings.AddRange(ctxs[i].Findings);
                warnings.AddRange(ctxs[i].Warnings);
                foreach (string t in ctxs[i].Tags) tags.Add(t);
            }
            H5ExitCode overall = CombineExitCodes(exitCodes);
            string[] sortedTags = tags.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return new H5SuiteReceipt {
                Schema = SchemaVersion,
                TimestampUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Passed = overall == H5ExitCode.Pass,
                ExitCode = overall,
                Status = ExitLabel(overall),
                ProvenanceTags = sortedTags,
                Handshake = hs,
                Gate1 = g1,
                Gate2 = g2,
                Gate3 = g3,
                Gate4 = g4,
                S4Overlap = s4,
                Warnings = warnings.ToArray(),
                Findings = findings.ToArray()
            };
        }

        internal static string FormatHumanSummary(H5SuiteReceipt receipt)
        {
            if (receipt == null) return "";
            var sb = new StringBuilder();
            string tagStr = receipt.ProvenanceTags != null && receipt.ProvenanceTags.Length > 0
                ? " " + string.Join(" ", receipt.ProvenanceTags)
                : "";
            sb.Append("H5 Hybrid 4-Gate Parity Suite: ")
              .Append(receipt.Status)
              .Append(" (exit=").Append((int)receipt.ExitCode).Append(')')
              .Append(tagStr);

            if (receipt.Handshake != null) {
                sb.AppendLine().Append("  Handshake: ").Append(receipt.Handshake.Passed ? "PASS" : "FAIL")
                  .Append(" (").Append(receipt.Handshake.Src).Append(" -> ").Append(receipt.Handshake.Dst)
                  .Append(", tier=").Append(receipt.Handshake.TransportTier)
                  .Append(", policy=").Append(receipt.Handshake.RangePolicy).Append(')');
            }
            if (receipt.Gate1 != null) {
                sb.AppendLine().Append("  Gate 1 (FP64 Oracle): ").Append(receipt.Gate1.Passed ? "PASS" : "FAIL")
                  .Append(" (").Append(receipt.Gate1.CaseCount).Append(" cases)");
            }
            if (receipt.Gate2 != null) {
                string node = receipt.Gate2.RingOwner?.NodeId ?? "";
                string back = receipt.Gate2.RingOwner?.Backend ?? "";
                double? q8Min = null;
                if (receipt.Gate2.Q8_0Cases != null) {
                    foreach (var qc in receipt.Gate2.Q8_0Cases) {
                        if (IsFinite(qc.SqnrDb) && (!q8Min.HasValue || qc.SqnrDb < q8Min.Value))
                            q8Min = qc.SqnrDb;
                    }
                }
                string q8Part = q8Min.HasValue ? ", min_Q8_SQNR=" + q8Min.Value.ToString("F2", CultureInfo.InvariantCulture) + " dB" : "";
                sb.AppendLine().Append("  Gate 2 (Echo/Q8/sm_75): ").Append(receipt.Gate2.Passed ? "PASS" : "FAIL")
                  .Append(" (owner=").Append(node).Append('/').Append(back).Append(q8Part).Append(')');
            }
            if (receipt.Gate3 != null) {
                if (receipt.Gate3.MetricsPopulated) {
                    sb.AppendLine().Append("  Gate 3 (N=").Append(receipt.Gate3.NTokens).Append(" Logits): ")
                      .Append(receipt.Gate3.Passed ? "PASS" : "FAIL")
                      .Append(" (KL=").Append(receipt.Gate3.MeanKl.ToString("E3", CultureInfo.InvariantCulture))
                      .Append(", top1=").Append((receipt.Gate3.Top1Agreement * 100.0).ToString("F2", CultureInfo.InvariantCulture))
                      .Append("%, |dPPL|=").Append((receipt.Gate3.AbsRelDeltaPpl * 100.0).ToString("F3", CultureInfo.InvariantCulture))
                      .Append("%)");
                } else {
                    sb.AppendLine().Append("  Gate 3 (Logits): ").Append(receipt.Gate3.Passed ? "PASS" : "FAIL");
                }
            }
            if (receipt.Gate4 != null) {
                sb.AppendLine().Append("  Gate 4 (Spec T=0): ").Append(receipt.Gate4.Passed ? "PASS" : "FAIL")
                  .Append(" (ndiff=").Append(receipt.Gate4.Ndiff.HasValue ? receipt.Gate4.Ndiff.Value.ToString(CultureInfo.InvariantCulture) : "null")
                  .Append(", drafts=").Append(receipt.Gate4.DraftsAccepted.HasValue ? receipt.Gate4.DraftsAccepted.Value.ToString(CultureInfo.InvariantCulture) : "null")
                  .Append(", T=").Append(receipt.Gate4.Temperature.HasValue ? receipt.Gate4.Temperature.Value.ToString(CultureInfo.InvariantCulture) : "null")
                  .Append(')');
            }
            if (receipt.S4Overlap != null) {
                string gainPart = receipt.S4Overlap.Simulation != null
                    ? ", sim_gain=" + receipt.S4Overlap.Simulation.SimulatedThroughputGainPct.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "% " + ModelAssumptionTag
                    : "";
                sb.AppendLine().Append("  S=4 CCS/BCS Overlap: ").Append(receipt.S4Overlap.Passed ? "PASS" : "FAIL")
                  .Append(" (arch=").Append(receipt.S4Overlap.DeviceArch)
                  .Append(", copy_ords=[").Append(string.Join(", ", receipt.S4Overlap.CopyOnlyOrdinals ?? Array.Empty<int>())).Append(']')
                  .Append(gainPart).Append(')');
            }
            if (receipt.Warnings != null) {
                foreach (var w in receipt.Warnings)
                    sb.AppendLine().Append("  WARN [").Append(w.Gate).Append(':').Append(w.Code).Append("]: ").Append(w.Message);
            }
            if (receipt.Findings != null) {
                foreach (var f in receipt.Findings)
                    sb.AppendLine().Append("  FAIL [").Append(f.Gate).Append(':').Append(f.Code).Append("] (exit=").Append((int)f.ExitCode).Append("): ").Append(f.Message);
            }
            return sb.ToString();
        }

        // -------------------------------------------------------------------
        // Strict JSON Parsing & Binary Decoding Helpers
        // -------------------------------------------------------------------

        static bool TryGetStrictInt(IDictionary<string, object> d, string key, out int val)
        {
            val = 0;
            object raw;
            if (!d.TryGetValue(key, out raw) || raw == null || raw is bool) return false;
            if (raw is int i) { val = i; return true; }
            if (raw is long l && l >= int.MinValue && l <= int.MaxValue) { val = (int)l; return true; }
            return false;
        }

        static bool TryGetStrictNumber(IDictionary<string, object> d, string key, out double val)
        {
            val = 0.0;
            object raw;
            if (!d.TryGetValue(key, out raw) || raw == null || raw is bool) return false;
            return TryAsStrictNumber(raw, out val);
        }

        static bool TryAsStrictNumber(object raw, out double val)
        {
            val = 0.0;
            if (raw == null || raw is bool) return false;
            if (raw is int i) { val = i; return true; }
            if (raw is long l) { val = l; return true; }
            if (raw is double db) { val = db; return true; }
            if (raw is float fl) { val = fl; return true; }
            if (raw is decimal dec) { val = (double)dec; return true; }
            return false;
        }

        static bool TryGetStrictBool(IDictionary<string, object> d, string key, out bool val)
        {
            val = false;
            object raw;
            if (!d.TryGetValue(key, out raw) || !(raw is bool b)) return false;
            val = b;
            return true;
        }

        static bool TryGetStrictString(IDictionary<string, object> d, string key, out string val)
        {
            val = null;
            object raw;
            if (!d.TryGetValue(key, out raw) || !(raw is string s)) return false;
            val = s;
            return true;
        }

        static byte[] ReadBinaryFileConfined(IDictionary<string, object> spec, string pathLabel, string baseDir, H5GateContext ctx, H5ExitCode exitCode)
        {
            string rawPath;
            if (!TryGetStrictString(spec, "file", out rawPath) || string.IsNullOrWhiteSpace(rawPath)) {
                ctx.Fail(exitCode, "MISSING_FIELD", "Missing required string field '" + pathLabel + ".file'.");
                return null;
            }
            string fullPath;
            try {
                if (!string.IsNullOrWhiteSpace(baseDir)) {
                    string fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    fullPath = Path.IsPathRooted(rawPath) ? Path.GetFullPath(rawPath) : Path.GetFullPath(Path.Combine(baseDir, rawPath));
                    if (!fullPath.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase)) {
                        ctx.Fail(exitCode, "PATH_TRAVERSAL_BLOCKED", "Binary file path escapes baseDir for '" + pathLabel + "'.");
                        return null;
                    }
                } else {
                    fullPath = Path.GetFullPath(rawPath);
                }
            } catch (Exception) {
                ctx.Fail(exitCode, "INVALID_PATH", "Invalid binary file path for '" + pathLabel + "'.");
                return null;
            }
            if (!File.Exists(fullPath)) {
                ctx.Fail(exitCode, "MISSING_FILE", "Binary file not found for '" + pathLabel + "'.");
                return null;
            }
            byte[] data = File.ReadAllBytes(fullPath);
            object expObj;
            if (spec.TryGetValue("sha256", out expObj)) {
                string expSha = expObj as string;
                if (!IsValidSha256Hex(expSha)) {
                    ctx.Fail(exitCode, "INVALID_SHA256", "Invalid expected sha256 hex at '" + pathLabel + ".sha256'.");
                    return null;
                }
                string actualSha = ComputeSha256Hex(data);
                if (!string.Equals(actualSha, expSha, StringComparison.OrdinalIgnoreCase)) {
                    ctx.Fail(exitCode, "FILE_SHA256_MISMATCH", "SHA-256 mismatch for '" + pathLabel + "'.");
                    return null;
                }
            }
            return data;
        }

        internal static double[] DecodeRawBytes(
            byte[] data, string fmt, int? expectedCount, string pathLabel,
            H5GateContext ctx, H5ExitCode exitCode, out uint[] rawF32Bits)
        {
            rawF32Bits = null;
            if (data == null || string.IsNullOrWhiteSpace(fmt)) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_BIN_FORMAT", "Missing binary data or format at '" + pathLabel + "'.");
                return null;
            }
            string f = fmt.Trim().ToLowerInvariant();
            int stride;
            switch (f) {
                case "f32": stride = 4; break;
                case "f64": stride = 8; break;
                case "f16": stride = 2; break;
                case "bf16": stride = 2; break;
                case "i32": stride = 4; break;
                case "i8": stride = 1; break;
                default:
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "UNKNOWN_BIN_FORMAT", "Unsupported binary format '" + fmt + "' at '" + pathLabel + "'.");
                    return null;
            }
            if (data.Length % stride != 0) {
                ctx.Fail(exitCode, "TRUNCATED_BINARY", "Byte length " + data.Length + " at '" + pathLabel + "' is not a multiple of " + stride + " for '" + f + "'.");
                return null;
            }
            int n = data.Length / stride;
            if (expectedCount.HasValue && n != expectedCount.Value) {
                ctx.Fail(exitCode, "LENGTH_MISMATCH", "Binary array at '" + pathLabel + "' has " + n + " elements, expected " + expectedCount.Value + ".");
                return null;
            }
            var outArr = new double[n];
            if (f == "f32") {
                rawF32Bits = new uint[n];
                for (int i = 0; i < n; i++) {
                    uint bits = BitConverter.ToUInt32(data, i * 4);
                    rawF32Bits[i] = bits;
                    outArr[i] = BitConverter.ToSingle(data, i * 4);
                }
            } else if (f == "f64") {
                for (int i = 0; i < n; i++) outArr[i] = BitConverter.ToDouble(data, i * 8);
            } else if (f == "f16") {
                for (int i = 0; i < n; i++) outArr[i] = Fp16BitsToF32(BitConverter.ToUInt16(data, i * 2));
            } else if (f == "bf16") {
                for (int i = 0; i < n; i++) outArr[i] = Bf16BitsToF32(BitConverter.ToUInt16(data, i * 2));
            } else if (f == "i32") {
                for (int i = 0; i < n; i++) outArr[i] = BitConverter.ToInt32(data, i * 4);
            } else if (f == "i8") {
                for (int i = 0; i < n; i++) outArr[i] = unchecked((sbyte)data[i]);
            }
            return outArr;
        }

        static byte[] LoadRawBytesSpec(IDictionary<string, object> spec, string pathLabel, string baseDir, H5GateContext ctx, H5ExitCode exitCode)
        {
            object raw;
            if (spec.TryGetValue("hex", out raw)) {
                string hx = raw as string;
                if (hx == null) {
                    ctx.Fail(exitCode, "INVALID_HEX", "'" + pathLabel + ".hex' must be a string.");
                    return null;
                }
                string clean = hx.Replace(" ", "").Replace("\t", "").Replace("\r", "").Replace("\n", "");
                if (clean.Length % 2 != 0) {
                    ctx.Fail(exitCode, "INVALID_HEX", "Malformed hex length at '" + pathLabel + ".hex'.");
                    return null;
                }
                try {
                    var bytes = new byte[clean.Length / 2];
                    for (int i = 0; i < bytes.Length; i++)
                        bytes[i] = byte.Parse(clean.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    return bytes;
                } catch {
                    ctx.Fail(exitCode, "INVALID_HEX", "Malformed hex at '" + pathLabel + ".hex'.");
                    return null;
                }
            }
            if (spec.TryGetValue("b64", out raw)) {
                string b64 = raw as string;
                if (b64 == null) {
                    ctx.Fail(exitCode, "INVALID_B64", "'" + pathLabel + ".b64' must be a string.");
                    return null;
                }
                try { return Convert.FromBase64String(b64); }
                catch {
                    ctx.Fail(exitCode, "INVALID_B64", "Malformed base64 at '" + pathLabel + ".b64'.");
                    return null;
                }
            }
            if (spec.ContainsKey("file"))
                return ReadBinaryFileConfined(spec, pathLabel, baseDir, ctx, exitCode);
            ctx.Fail(exitCode, "MISSING_BYTES", "Expected one of 'hex', 'b64', or 'file' at '" + pathLabel + "'.");
            return null;
        }

        static double[] LoadFloatVectorJson(
            object spec, string pathLabel, string baseDir, H5GateContext ctx,
            H5ExitCode exitCode, int? expectedCount, bool allowNonFinite, out uint[] rawF32Bits)
        {
            rawF32Bits = null;
            double[] vals;
            var arr = spec as object[];
            if (arr != null) {
                vals = new double[arr.Length];
                for (int i = 0; i < arr.Length; i++) {
                    double v;
                    if (!TryAsStrictNumber(arr[i], out v)) {
                        ctx.Fail(exitCode, "INVALID_ELEMENT", "Non-numeric element at '" + pathLabel + "[" + i + "]' (bool disallowed).");
                        return null;
                    }
                    vals[i] = v;
                }
                if (expectedCount.HasValue && vals.Length != expectedCount.Value) {
                    ctx.Fail(exitCode, "LENGTH_MISMATCH", "Vector '" + pathLabel + "' has " + vals.Length + " elements, expected " + expectedCount.Value + ".");
                    return null;
                }
            } else {
                var dict = spec as IDictionary<string, object>;
                if (dict == null) {
                    ctx.Fail(exitCode, "INVALID_VECTOR", "Expected list or binary file descriptor at '" + pathLabel + "'.");
                    return null;
                }
                string fmt;
                if (!TryGetStrictString(dict, "format", out fmt) || string.IsNullOrWhiteSpace(fmt)) {
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "MISSING_FIELD", "Missing 'format' at '" + pathLabel + "'.");
                    return null;
                }
                int? cnt = expectedCount;
                if (dict.ContainsKey("count")) {
                    int cVal;
                    if (!TryGetStrictInt(dict, "count", out cVal) || cVal < 0) {
                        ctx.Fail(exitCode, "INVALID_INT", "'" + pathLabel + ".count' must be a non-negative integer.");
                        return null;
                    }
                    if (expectedCount.HasValue && cVal != expectedCount.Value) {
                        ctx.Fail(exitCode, "LENGTH_MISMATCH", "'" + pathLabel + ".count'=" + cVal + " != expected " + expectedCount.Value + ".");
                        return null;
                    }
                    cnt = cVal;
                }
                byte[] raw = ReadBinaryFileConfined(dict, pathLabel, baseDir, ctx, exitCode);
                if (raw == null) return null;
                vals = DecodeRawBytes(raw, fmt, cnt, pathLabel, ctx, exitCode, out rawF32Bits);
                if (vals == null) return null;
            }
            if (vals.Length == 0) {
                ctx.Fail(exitCode, "EMPTY_VECTOR", "Vector '" + pathLabel + "' must not be empty.");
                return null;
            }
            if (!allowNonFinite) {
                for (int i = 0; i < vals.Length; i++) {
                    if (!IsFinite(vals[i])) {
                        ctx.Fail(exitCode, "NON_FINITE", "NaN/Inf detected at '" + pathLabel + "[" + i + "]'.");
                        return null;
                    }
                }
            }
            return vals;
        }

        static double[][] LoadMatrixJson(object spec, int rows, int cols, string pathLabel, string baseDir, H5GateContext ctx, H5ExitCode exitCode)
        {
            var outer = spec as object[];
            if (outer != null) {
                if (outer.Length != rows) {
                    ctx.Fail(exitCode, "SHAPE_MISMATCH", "Matrix '" + pathLabel + "' has " + outer.Length + " rows, expected " + rows + ".");
                    return null;
                }
                var mat = new double[rows][];
                for (int r = 0; r < rows; r++) {
                    var rowArr = outer[r] as object[];
                    if (rowArr == null || rowArr.Length != cols) {
                        ctx.Fail(exitCode, "SHAPE_MISMATCH", "Row '" + pathLabel + "[" + r + "]' does not have length " + cols + ".");
                        return null;
                    }
                    var fRow = new double[cols];
                    for (int c = 0; c < cols; c++) {
                        double v;
                        if (!TryAsStrictNumber(rowArr[c], out v)) {
                            ctx.Fail(exitCode, "INVALID_ELEMENT", "Non-numeric entry at '" + pathLabel + "[" + r + "][" + c + "]'.");
                            return null;
                        }
                        if (!IsFinite(v)) {
                            ctx.Fail(exitCode, "NON_FINITE", "NaN/Inf detected at '" + pathLabel + "[" + r + "][" + c + "]'.");
                            return null;
                        }
                        fRow[c] = v;
                    }
                    mat[r] = fRow;
                }
                return mat;
            }
            var dict = spec as IDictionary<string, object>;
            if (dict != null) {
                uint[] unused;
                double[] flat = LoadFloatVectorJson(dict, pathLabel, baseDir, ctx, exitCode, rows * cols, false, out unused);
                if (flat == null) return null;
                var mat = new double[rows][];
                for (int r = 0; r < rows; r++) {
                    mat[r] = new double[cols];
                    Array.Copy(flat, r * cols, mat[r], 0, cols);
                }
                return mat;
            }
            ctx.Fail(exitCode, "INVALID_MATRIX", "Expected 2D list or binary file descriptor at '" + pathLabel + "'.");
            return null;
        }

        static H5HandshakeRequest ParseHandshakeJson(object raw, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_OBJECT", "Expected JSON object at 'handshake'.");
                return null;
            }
            var req = new H5HandshakeRequest();
            object magicRaw;
            if (!d.TryGetValue("magic", out magicRaw)) {
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "BAD_HANDSHAKE_MAGIC", "Missing handshake magic.");
            } else if (magicRaw is string ms) {
                req.Magic = ms;
            } else if (magicRaw is int mi && mi >= 0) {
                req.Magic = null;
                req.MagicU32 = (uint)mi;
            } else if (magicRaw is long ml && ml >= 0 && ml <= uint.MaxValue) {
                req.Magic = null;
                req.MagicU32 = (uint)ml;
            } else {
                req.Magic = "";
            }

            int iVal;
            if (!TryGetStrictInt(d, "abi_major", out iVal))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_INT", "Field 'handshake.abi_major' must be an integer.");
            else req.AbiMajor = iVal;

            if (!TryGetStrictInt(d, "abi_minor", out iVal))
                ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_INT", "Field 'handshake.abi_minor' must be an integer.");
            else req.AbiMinor = iVal;

            object endianRaw;
            if (d.TryGetValue("endian_tag", out endianRaw) && !(endianRaw is bool)) {
                if (endianRaw is int ei) { req.EndianTagInt = ei; req.EndianTagHex = null; }
                else if (endianRaw is long el && el >= int.MinValue && el <= int.MaxValue) { req.EndianTagInt = (int)el; req.EndianTagHex = null; }
                else if (endianRaw is string es) { req.EndianTagHex = es; }
                else { req.EndianTagHex = ""; }
            } else {
                req.EndianTagHex = "";
            }

            string s;
            if (TryGetStrictString(d, "src_vendor", out s)) req.SrcVendor = s;
            if (TryGetStrictString(d, "dst_vendor", out s)) req.DstVendor = s;
            if (TryGetStrictString(d, "src_arch", out s)) req.SrcArch = s;
            if (TryGetStrictString(d, "dst_arch", out s)) req.DstArch = s;
            if (TryGetStrictString(d, "src_dtype", out s)) req.SrcDtype = s;
            if (TryGetStrictString(d, "dst_dtype", out s)) req.DstDtype = s;
            if (TryGetStrictString(d, "range_policy", out s)) req.RangePolicy = s;
            if (TryGetStrictString(d, "transport_tier", out s)) req.TransportTier = s;

            double db;
            if (!TryGetStrictNumber(d, "spin_cap_ms", out db))
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_NUMBER", "Field 'handshake.spin_cap_ms' must be numeric (bool disallowed).");
            else req.SpinCapMs = db;

            if (d.ContainsKey("src_fp8_fmt") || d.ContainsKey("dst_fp8_fmt")) {
                req.SrcFp8Fmt = TryGetStrictString(d, "src_fp8_fmt", out s) ? s : "";
                req.DstFp8Fmt = TryGetStrictString(d, "dst_fp8_fmt", out s) ? s : "";
            } else {
                string sh = TryGetStrictString(d, "fp8_fmt", out s) ? s : "";
                req.SrcFp8Fmt = sh;
                req.DstFp8Fmt = sh;
            }
            if (d.ContainsKey("src_mx_fmt") || d.ContainsKey("dst_mx_fmt")) {
                req.SrcMxFmt = TryGetStrictString(d, "src_mx_fmt", out s) ? s : "";
                req.DstMxFmt = TryGetStrictString(d, "dst_mx_fmt", out s) ? s : "";
            } else {
                string sh = TryGetStrictString(d, "mx_fmt", out s) ? s : "";
                req.SrcMxFmt = sh;
                req.DstMxFmt = sh;
            }

            if (d.ContainsKey("os")) {
                if (!TryGetStrictString(d, "os", out s))
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_OS", "handshake.os must be a string.");
                else req.Os = s;
            }
            if (d.ContainsKey("cross_rc")) {
                bool b;
                if (!TryGetStrictBool(d, "cross_rc", out b))
                    ctx.Fail(H5ExitCode.UnsupportedDtypeFailClosed, "INVALID_BOOL", "handshake.cross_rc must be a boolean.");
                else req.CrossRc = b;
            }
            return req;
        }

        static H5Gate1Request ParseGate1Json(object raw, string baseDir, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate1'.");
                return null;
            }
            var req = new H5Gate1Request();
            bool b;
            string s;
            if (TryGetStrictBool(d, "is_synthetic", out b)) req.IsSynthetic = b;
            if (TryGetStrictString(d, "data_provenance", out s)) req.DataProvenance = s;
            if (TryGetStrictString(d, "device_receipt_id", out s)) req.DeviceReceiptId = s;

            object casesObj;
            var casesArr = d.TryGetValue("cases", out casesObj) ? casesObj as object[] : null;
            if (casesArr == null || casesArr.Length == 0) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "MISSING_CASES", "gate1.cases must be a non-empty list.");
                return req;
            }
            for (int i = 0; i < casesArr.Length; i++) {
                var cd = casesArr[i] as IDictionary<string, object>;
                string cp = "gate1.cases[" + i + "]";
                if (cd == null) {
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected case object at '" + cp + "'.");
                    continue;
                }
                var c = new H5Gate1Case();
                if (TryGetStrictString(cd, "name", out s)) c.Name = s;
                if (TryGetStrictString(cd, "op_kind", out s)) c.OpKind = s;
                if (TryGetStrictString(cd, "dtype", out s)) c.Dtype = s;
                if (TryGetStrictBool(cd, "is_synthetic", out b)) c.IsSynthetic = b;
                if (TryGetStrictString(cd, "data_provenance", out s)) c.DataProvenance = s;
                if (TryGetStrictString(cd, "device_receipt_id", out s)) c.DeviceReceiptId = s;
                if (TryGetStrictString(cd, "plugin_a_fp8_fmt", out s)) c.PluginAFp8Fmt = s;
                if (TryGetStrictString(cd, "plugin_b_fp8_fmt", out s)) c.PluginBFp8Fmt = s;
                if (TryGetStrictString(cd, "plugin_a_mx_fmt", out s)) c.PluginAMxFmt = s;
                if (TryGetStrictString(cd, "plugin_b_mx_fmt", out s)) c.PluginBMxFmt = s;
                if (TryGetStrictString(cd, "plugin_a_arch", out s)) c.PluginAArch = s;
                if (TryGetStrictString(cd, "plugin_b_arch", out s)) c.PluginBArch = s;
                if (TryGetStrictBool(cd, "allow_zero_signal", out b)) c.AllowZeroSignal = b;

                double db;
                int iv;
                if (cd.ContainsKey("min_sqnr_db")) {
                    c.HasMinSqnrOverride = true;
                    c.MinSqnrDb = TryGetStrictNumber(cd, "min_sqnr_db", out db) ? (double?)db : null;
                }
                if (TryGetStrictNumber(cd, "min_cos_sim", out db)) c.MinCosSim = db;
                if (cd.ContainsKey("max_ulp")) {
                    c.HasMaxUlpOverride = true;
                    c.MaxUlp = TryGetStrictInt(cd, "max_ulp", out iv) ? (int?)iv : null;
                }
                if (TryGetStrictInt(cd, "higham_k", out iv)) c.HighamK = iv;
                if (TryGetStrictNumber(cd, "higham_norm_bound", out db)) c.HighamNormBound = db;

                object ro, pao, pbo;
                uint[] unused, paBits, pbBits;
                if (cd.TryGetValue("ref_fp64", out ro))
                    c.RefFp64 = LoadFloatVectorJson(ro, cp + ".ref_fp64", baseDir, ctx, H5ExitCode.NumericalParityFail, null, false, out unused);
                if (cd.TryGetValue("plugin_a", out pao)) {
                    c.PluginA = LoadFloatVectorJson(pao, cp + ".plugin_a", baseDir, ctx, H5ExitCode.NumericalParityFail,
                        c.RefFp64 != null ? (int?)c.RefFp64.Length : null, true, out paBits);
                    c.PluginAF32Bits = paBits;
                }
                if (cd.TryGetValue("plugin_b", out pbo)) {
                    c.PluginB = LoadFloatVectorJson(pbo, cp + ".plugin_b", baseDir, ctx, H5ExitCode.NumericalParityFail,
                        c.RefFp64 != null ? (int?)c.RefFp64.Length : null, true, out pbBits);
                    c.PluginBF32Bits = pbBits;
                }
                req.Cases.Add(c);
            }
            return req;
        }

        static H5Gate2Request ParseGate2Json(object raw, string baseDir, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_OBJECT", "Expected JSON object at 'gate2'.");
                return null;
            }
            var req = new H5Gate2Request();
            bool b;
            string s;
            if (TryGetStrictBool(d, "is_synthetic", out b)) req.IsSynthetic = b;
            if (TryGetStrictString(d, "data_provenance", out s)) req.DataProvenance = s;
            if (TryGetStrictString(d, "device_receipt_id", out s)) req.DeviceReceiptId = s;

            object obj;
            if (d.TryGetValue("ring_owner", out obj) && obj is IDictionary<string, object> roDict) {
                req.RingOwner = new H5RingOwnerSpec {
                    NodeId = TryGetStrictString(roDict, "node_id", out s) ? s : "",
                    Backend = TryGetStrictString(roDict, "backend", out s) ? s : "",
                    DeviceName = TryGetStrictString(roDict, "device_name", out s) ? s : ""
                };
            }
            if (d.TryGetValue("echo_cases", out obj) && obj is object[] echoArr) {
                for (int i = 0; i < echoArr.Length; i++) {
                    var ed = echoArr[i] as IDictionary<string, object>;
                    if (ed == null) continue;
                    var ec = new H5EchoCase {
                        Name = TryGetStrictString(ed, "name", out s) ? s : "",
                        ExpectedSha256 = TryGetStrictString(ed, "expected_sha256", out s) ? s : "",
                        ReceivedSha256 = TryGetStrictString(ed, "received_sha256", out s) ? s : null
                    };
                    int nb;
                    if (TryGetStrictInt(ed, "n_bytes", out nb)) ec.NBytes = nb;
                    object pObj;
                    if (ed.TryGetValue("payload", out pObj) && pObj is IDictionary<string, object> pDict)
                        ec.Payload = LoadRawBytesSpec(pDict, "gate2.echo_cases[" + i + "].payload", baseDir, ctx, H5ExitCode.TransportOrLatencyFail);
                    req.EchoCases.Add(ec);
                }
            }
            if (d.TryGetValue("q8_0_cases", out obj) && obj is object[] q8Arr) {
                for (int i = 0; i < q8Arr.Length; i++) {
                    var qd = q8Arr[i] as IDictionary<string, object>;
                    if (qd == null) continue;
                    var qc = new H5Q8_0Case { Name = TryGetStrictString(qd, "name", out s) ? s : "" };
                    object rObj, qpObj, dqObj;
                    uint[] unused;
                    if (qd.TryGetValue("ref_fp32", out rObj))
                        qc.RefFp32 = LoadFloatVectorJson(rObj, "gate2.q8_0_cases[" + i + "].ref_fp32", baseDir, ctx, H5ExitCode.TransportOrLatencyFail, null, false, out unused);
                    if (qd.TryGetValue("q8_0_planar", out qpObj) && qpObj is IDictionary<string, object> qpDict) {
                        object qsO, dsO;
                        if (qpDict.TryGetValue("qs", out qsO) && qsO is IDictionary<string, object> qsD)
                            qc.QsBytes = LoadRawBytesSpec(qsD, "gate2.q8_0_cases[" + i + "].q8_0_planar.qs", baseDir, ctx, H5ExitCode.TransportOrLatencyFail);
                        if (qpDict.TryGetValue("d_fp16", out dsO) && dsO is IDictionary<string, object> dsD)
                            qc.DFp16Bytes = LoadRawBytesSpec(dsD, "gate2.q8_0_cases[" + i + "].q8_0_planar.d_fp16", baseDir, ctx, H5ExitCode.TransportOrLatencyFail);
                        if (TryGetStrictString(qpDict, "expected_wire_sha256", out s)) qc.ExpectedWireSha256 = s;
                    } else if (qd.TryGetValue("dequant_fp32", out dqObj)) {
                        qc.DequantFp32 = LoadFloatVectorJson(dqObj, "gate2.q8_0_cases[" + i + "].dequant_fp32", baseDir, ctx, H5ExitCode.TransportOrLatencyFail,
                            qc.RefFp32 != null ? (int?)qc.RefFp32.Length : null, false, out unused);
                    }
                    req.Q8_0Cases.Add(qc);
                }
            }
            if (d.TryGetValue("sm75_boundary_checks", out obj) && obj is object[] smArr) {
                for (int i = 0; i < smArr.Length; i++) {
                    var sd = smArr[i] as IDictionary<string, object>;
                    if (sd == null) continue;
                    var sc = new H5Sm75BoundaryCheck {
                        Name = TryGetStrictString(sd, "name", out s) ? s : "",
                        RangePolicy = TryGetStrictString(sd, "range_policy", out s) ? s : "",
                        DstDtypeEmitted = TryGetStrictString(sd, "dst_dtype_emitted", out s) ? s : ""
                    };
                    if (TryGetStrictBool(sd, "fp32_promoted_flag", out b)) sc.Fp32PromotedFlag = b;
                    int cc;
                    if (TryGetStrictInt(sd, "clamp_count", out cc)) sc.ClampCount = cc;
                    object bvObj;
                    uint[] unused;
                    if (sd.TryGetValue("bf16_values", out bvObj))
                        sc.Bf16Values = LoadFloatVectorJson(bvObj, "gate2.sm75_boundary_checks[" + i + "].bf16_values", baseDir, ctx, H5ExitCode.UnsupportedDtypeFailClosed, null, true, out unused);
                    req.Sm75BoundaryChecks.Add(sc);
                }
            }
            if (d.TryGetValue("latency_probe", out obj) && obj is IDictionary<string, object> lpDict) {
                var lp = new H5LatencyProbe();
                if (TryGetStrictBool(lpDict, "is_synthetic", out b)) lp.IsSynthetic = b;
                if (TryGetStrictString(lpDict, "data_provenance", out s)) lp.DataProvenance = s;
                if (TryGetStrictString(lpDict, "device_receipt_id", out s)) lp.DeviceReceiptId = s;
                double db;
                if (TryGetStrictNumber(lpDict, "p50_us", out db)) lp.P50Us = db;
                if (TryGetStrictNumber(lpDict, "p95_us", out db)) lp.P95Us = db;
                if (TryGetStrictNumber(lpDict, "stalled_peer_timeout_ms", out db)) lp.StalledPeerTimeoutMs = db;
                int tdr;
                if (!TryGetStrictInt(lpDict, "tdr_events", out tdr))
                    ctx.Fail(H5ExitCode.GpuFaultOrTdr, "INVALID_INT", "gate2.latency_probe.tdr_events must be an integer.");
                else lp.TdrEvents = tdr;
                req.LatencyProbe = lp;
            }
            return req;
        }

        static H5Gate3Request ParseGate3Json(object raw, string baseDir, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate3'.");
                return null;
            }
            var req = new H5Gate3Request();
            bool b;
            string s;
            int iv;
            if (TryGetStrictBool(d, "is_synthetic", out b)) req.IsSynthetic = b;
            if (TryGetStrictString(d, "data_provenance", out s)) req.DataProvenance = s;
            if (TryGetStrictString(d, "device_receipt_id", out s)) req.DeviceReceiptId = s;
            if (TryGetStrictString(d, "input_kind", out s)) req.InputKind = s;
            if (!TryGetStrictInt(d, "n_tokens", out iv)) ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_INT", "gate3.n_tokens must be an integer.");
            else req.NTokens = iv;
            if (!TryGetStrictInt(d, "vocab_size", out iv)) ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_INT", "gate3.vocab_size must be an integer.");
            else req.VocabSize = iv;
            if (!TryGetStrictInt(d, "clamp_count", out iv)) ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_INT", "gate3.clamp_count must be an integer.");
            else req.ClampCount = iv;
            if (!TryGetStrictInt(d, "fault_delta", out iv)) ctx.Fail(H5ExitCode.GpuFaultOrTdr, "INVALID_INT", "gate3.fault_delta must be an integer.");
            else req.FaultDelta = iv;
            if (TryGetStrictBool(d, "pp_boundary_strict", out b)) req.PpBoundaryStrict = b;
            if (TryGetStrictBool(d, "allow_ref_argmax_targets", out b)) req.AllowRefArgmaxTargets = b;

            object obj;
            if (req.NTokens > 0 && req.VocabSize >= 2) {
                if (d.TryGetValue("ref_logits", out obj))
                    req.RefLogits = LoadMatrixJson(obj, req.NTokens, req.VocabSize, "gate3.ref_logits", baseDir, ctx, H5ExitCode.NumericalParityFail);
                if (d.TryGetValue("cand_logits", out obj))
                    req.CandLogits = LoadMatrixJson(obj, req.NTokens, req.VocabSize, "gate3.cand_logits", baseDir, ctx, H5ExitCode.NumericalParityFail);
                if (d.TryGetValue("target_token_ids", out obj)) {
                    var tArr = obj as object[];
                    var tDict = obj as IDictionary<string, object>;
                    if (tArr != null) {
                        var tids = new int[tArr.Length];
                        for (int i = 0; i < tArr.Length; i++) {
                            if (tArr[i] is int ti) tids[i] = ti;
                            else if (tArr[i] is long tl && tl >= int.MinValue && tl <= int.MaxValue) tids[i] = (int)tl;
                            else {
                                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_TARGET_ID", "target_token_ids must contain integers only (bool disallowed).");
                                return req;
                            }
                        }
                        req.TargetTokenIds = tids;
                    } else if (tDict != null) {
                        byte[] rawT = ReadBinaryFileConfined(tDict, "gate3.target_token_ids", baseDir, ctx, H5ExitCode.NumericalParityFail);
                        if (rawT == null || rawT.Length != req.NTokens * 4) {
                            ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_TARGET_FILE", "target_token_ids binary must be n_tokens * 4 bytes (int32 LE).");
                            return req;
                        }
                        var tids = new int[req.NTokens];
                        for (int i = 0; i < req.NTokens; i++)
                            tids[i] = BitConverter.ToInt32(rawT, i * 4);
                        req.TargetTokenIds = tids;
                    } else {
                        ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_TARGET_IDS", "target_token_ids must be a list or int32 file descriptor.");
                    }
                }
            }
            return req;
        }

        static H5Gate4Request ParseGate4Json(object raw, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_OBJECT", "Expected JSON object at 'gate4'.");
                return null;
            }
            var req = new H5Gate4Request();
            bool b;
            string s;
            double db;
            int iv;
            if (TryGetStrictBool(d, "is_synthetic", out b)) req.IsSynthetic = b;
            if (TryGetStrictString(d, "data_provenance", out s)) req.DataProvenance = s;
            if (TryGetStrictString(d, "device_receipt_id", out s)) req.DeviceReceiptId = s;

            if (!TryGetStrictNumber(d, "temperature", out db))
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_NUMBER", "Field 'gate4.temperature' must be numeric (bool disallowed).");
            else req.Temperature = db;

            if (!TryGetStrictInt(d, "drafts_accepted", out iv))
                ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_INT", "Field 'gate4.drafts_accepted' must be an integer (bool disallowed).");
            else req.DraftsAccepted = iv;

            if (!TryGetStrictInt(d, "fault_delta", out iv))
                ctx.Fail(H5ExitCode.GpuFaultOrTdr, "INVALID_INT", "Field 'gate4.fault_delta' must be an integer (bool disallowed).");
            else req.FaultDelta = iv;

            if (d.ContainsKey("mixed_temperature")) {
                if (!TryGetStrictBool(d, "mixed_temperature", out b))
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_BOOL", "gate4.mixed_temperature must be a boolean.");
                else req.MixedTemperature = b;
            }
            if (d.ContainsKey("draft_temperature")) {
                if (!TryGetStrictNumber(d, "draft_temperature", out db))
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_NUMBER", "gate4.draft_temperature must be numeric.");
                else req.DraftTemperature = db;
            }
            if (d.ContainsKey("verify_temperature")) {
                if (!TryGetStrictNumber(d, "verify_temperature", out db))
                    ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_NUMBER", "gate4.verify_temperature must be numeric.");
                else req.VerifyTemperature = db;
            }

            req.DraftsOnTokens = ParseStrictIntArray(d, "drafts_on_tokens");
            req.DraftsOffTokens = ParseStrictIntArray(d, "drafts_off_tokens");

            object guObj;
            if (d.TryGetValue("gumbel_max_u", out guObj)) {
                var arr = guObj as object[];
                if (arr != null) {
                    var u = new double[arr.Length];
                    for (int i = 0; i < arr.Length; i++) {
                        double uv;
                        if (!TryAsStrictNumber(arr[i], out uv)) {
                            ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_GUMBEL_U", "gate4.gumbel_max_u[" + i + "] must be numeric.");
                            u[i] = double.NaN;
                        } else u[i] = uv;
                    }
                    req.GumbelMaxU = u;
                } else {
                    double uv;
                    if (TryAsStrictNumber(guObj, out uv)) req.GumbelMaxU = new[] { uv };
                    else ctx.Fail(H5ExitCode.NumericalParityFail, "INVALID_GUMBEL_U", "gate4.gumbel_max_u must be numeric.");
                }
            }

            object cObj;
            if (d.TryGetValue("canary_8x_hashes", out cObj) && cObj is object[] cArr) {
                var hashes = new string[cArr.Length];
                for (int i = 0; i < cArr.Length; i++) hashes[i] = cArr[i] as string;
                req.Canary8xHashes = hashes;
            }
            return req;
        }

        static int[] ParseStrictIntArray(IDictionary<string, object> d, string key)
        {
            object obj;
            if (!d.TryGetValue(key, out obj) || !(obj is object[] arr)) return null;
            var res = new int[arr.Length];
            for (int i = 0; i < arr.Length; i++) {
                if (arr[i] is int ii) res[i] = ii;
                else if (arr[i] is long ll && ll >= int.MinValue && ll <= int.MaxValue) res[i] = (int)ll;
                else return null;
            }
            return res;
        }

        static H5S4OverlapRequest ParseS4Json(object raw, H5GateContext ctx)
        {
            var d = raw as IDictionary<string, object>;
            if (d == null) {
                ctx.Fail(H5ExitCode.TransportOrLatencyFail, "INVALID_OBJECT", "Expected JSON object at 's4_overlap'.");
                return null;
            }
            var req = new H5S4OverlapRequest();
            int iv;
            bool b;
            string s;
            if (TryGetStrictInt(d, "num_subtiles", out iv)) req.NumSubtiles = iv;
            if (TryGetStrictBool(d, "strict_s4", out b)) req.StrictS4 = b;

            object hwObj;
            if (d.TryGetValue("hardware_profile", out hwObj) && hwObj is IDictionary<string, object> hwDict) {
                var hw = new H5HardwareProfile {
                    DeviceArch = TryGetStrictString(hwDict, "device_arch", out s) ? s : ""
                };
                if (TryGetStrictBool(hwDict, "hardcoded_bcs1_assumed", out b)) hw.HardcodedBcs1Assumed = b;
                object qgObj;
                if (hwDict.TryGetValue("queue_groups", out qgObj) && qgObj is object[] qgArr) {
                    for (int i = 0; i < qgArr.Length; i++) {
                        var gd = qgArr[i] as IDictionary<string, object>;
                        if (gd == null) continue;
                        var g = new H5QueueGroupSpec();
                        if (TryGetStrictInt(gd, "ordinal", out iv)) g.Ordinal = iv;
                        if (TryGetStrictInt(gd, "num_queues", out iv)) g.NumQueues = iv;
                        object fObj;
                        if (gd.TryGetValue("flags", out fObj) && fObj is object[] fArr)
                            g.Flags = fArr.Select(x => x as string).ToArray();
                        hw.QueueGroups.Add(g);
                    }
                }
                object rcObj;
                if (hwDict.TryGetValue("requested_copy_ordinals", out rcObj) && rcObj is object[] rcArr) {
                    var ints = new List<int>();
                    var names = new List<string>();
                    for (int i = 0; i < rcArr.Length; i++) {
                        if (rcArr[i] is string rs) names.Add(rs);
                        else if (rcArr[i] is int ri) ints.Add(ri);
                        else if (rcArr[i] is long rl && rl >= int.MinValue && rl <= int.MaxValue) ints.Add((int)rl);
                    }
                    hw.RequestedCopyOrdinals = ints.ToArray();
                    hw.RequestedCopyOrdinalNames = names.ToArray();
                }
                req.HardwareProfile = hw;
            }

            object opsObj;
            if (d.TryGetValue("ops", out opsObj) && opsObj is object[] opsArr) {
                for (int i = 0; i < opsArr.Length; i++) {
                    var od = opsArr[i] as IDictionary<string, object>;
                    if (od == null) continue;
                    var op = new H5S4OpSpec {
                        Id = TryGetStrictString(od, "id", out s) ? s : "",
                        QueueKind = TryGetStrictString(od, "queue_kind", out s) ? s : "",
                        Stage = TryGetStrictString(od, "stage", out s) ? s : "generic",
                        Buffer = TryGetStrictString(od, "buffer", out s) ? s : "",
                        Mode = TryGetStrictString(od, "mode", out s) ? s : ""
                    };
                    if (TryGetStrictInt(od, "ordinal", out iv)) op.Ordinal = iv;
                    if (TryGetStrictInt(od, "subtile", out iv)) op.Subtile = iv;
                    double db;
                    if (TryGetStrictNumber(od, "duration_us", out db)) op.DurationUs = db;
                    object depObj;
                    if (od.TryGetValue("deps", out depObj) && depObj is object[] depArr)
                        op.Deps = depArr.Select(x => x as string).ToArray();
                    req.Ops.Add(op);
                }
            }
            req.SerialTokens = ParseStrictIntArray(d, "serial_tokens");
            req.OverlappedTokens = ParseStrictIntArray(d, "overlapped_tokens");
            return req;
        }
    }
}
