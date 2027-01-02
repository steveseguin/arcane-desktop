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

internal static partial class Smoke
{
    const string S4ValidSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    const string S4ValidSha256Upper = "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789";

    static async Task CheckTrackS4Backend()
    {
        CheckTrackS4IkcKernelScan();
        CheckTrackS4IkcCrossVendor();
        CheckTrackS4NumericsPolicies();
        await CheckTrackS4CoordinatorGuardsAndPreflight();
        await CheckTrackS4CoordinatorLiveNonStream();
        await CheckTrackS4CoordinatorLiveSseAndSwan();
    }

    static string CreateTempS4Dir(string suffix)
    {
        string path = Path.Combine(Path.GetTempPath(), "arcane-s4-" + suffix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    static void SafeDeleteS4Dir(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); } catch { }
    }

    static object[] MakeS4Tools(params string[] names)
    {
        return names.Select(n => (object)new Dictionary<string, object>(StringComparer.Ordinal) {
            ["type"] = "function",
            ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = n,
                ["parameters"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "object"
                }
            }
        }).ToArray();
    }

    static string MakeS4KernelScanJson(
        string profile = "intel-xe",
        string status = "pass",
        long vgpr = 0,
        long sgpr = 0,
        long spillBytes = 0,
        long scratchBytes = 0,
        long disasmOps = 0,
        string sha = S4ValidSha256,
        object[] kernels = null,
        object numerics = null)
    {
        var map = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["profile"] = profile,
            ["status"] = status,
            ["vgpr_spills"] = vgpr,
            ["sgpr_spills"] = sgpr,
            ["spill_bytes"] = spillBytes,
            ["scratch_bytes"] = scratchBytes,
            ["disasm_scratch_ops"] = disasmOps
        };
        if (sha != null) map["manifest_sha256"] = sha;
        if (kernels != null) map["kernels"] = kernels;
        if (numerics != null) map["numerics"] = numerics;
        return Json.Write(map);
    }

    static Dictionary<string, object> MakeS4XvCase(
        string caseId,
        string vendor = "intel",
        string status = "pass",
        long nonFinite = 0,
        double sqnrDb = 48.5,
        double boundRatio = 0.25,
        string caseSha = null)
    {
        var d = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["case_id"] = caseId,
            ["vendor"] = vendor,
            ["status"] = status,
            ["nonfinite_count"] = nonFinite,
            ["sqnr_db"] = sqnrDb,
            ["bound_ratio"] = boundRatio
        };
        if (caseSha != null) d["case_sha256"] = caseSha;
        return d;
    }

    static object[] MakeS4SevenPassingCases()
    {
        return new object[] {
            MakeS4XvCase("strict_fp32_same_vendor", "intel", "pass", 0, 96.0, 0.05, S4ValidSha256),
            MakeS4XvCase("xe2_dpas", "intel", "pass", 0, 42.5, 0.31),
            MakeS4XvCase("rdna4_wmma", "amd", "pass", 0, 41.2, 0.34),
            MakeS4XvCase("cuda_mma_sm75", "nvidia", "pass", 0, 43.0, 0.29),
            MakeS4XvCase("vulkan_coopmat", "vulkan", "pass", 0, 40.8, 0.38),
            MakeS4XvCase("metal_simdgroup", "apple", "pass", 0, 44.1, 0.27),
            MakeS4XvCase("rocm_mfma_fp32", "amd", "pass", 0, 72.4, 0.12)
        };
    }

    static void CheckTrackS4IkcKernelScan()
    {
        var verifier = new IkcReceiptVerifierService();

        // 1. All 5 supported profiles pass cleanly with zero spills/scratch & valid SHA-256.
        foreach (string profile in IkcReceiptVerifierService.SupportedProfiles) {
            var res = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: profile));
            Check(res.Verified && res.Profile == profile && res.EffectiveStatus == "pass" &&
                res.VgprSpills == 0 && res.SgprSpills == 0 && res.SpillBytes == 0 &&
                res.ScratchBytes == 0 && res.DisasmScratchOps == 0 &&
                res.ManifestSha256 == S4ValidSha256 && res.Issues.Length == 0,
                "S4 IKC scan: profile '" + profile + "' passes zero-spill strict verification");
        }

        // Uppercase 64-hex SHA-256 also accepted.
        var upperShaRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(sha: S4ValidSha256Upper));
        Check(upperShaRes.Verified && upperShaRes.ManifestSha256 == S4ValidSha256Upper,
            "S4 IKC scan: accepts valid uppercase 64-hex manifest_sha256");

        // 2. Non-zero metrics fail closed individually under strict mode.
        var vgprRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail", vgpr: 3));
        Check(!vgprRes.Verified && vgprRes.EffectiveStatus == "fail" && vgprRes.HasIssueCode("vgpr_spill_detected"),
            "S4 IKC scan: vgpr_spills > 0 fails closed");

        var sgprRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail", sgpr: 1));
        Check(!sgprRes.Verified && sgprRes.HasIssueCode("sgpr_spill_detected"),
            "S4 IKC scan: sgpr_spills > 0 fails closed");

        var spillByteRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail", spillBytes: 64));
        Check(!spillByteRes.Verified && spillByteRes.HasIssueCode("spill_bytes_detected"),
            "S4 IKC scan: spill_bytes > 0 fails closed");

        var scratchByteRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail", scratchBytes: 128));
        Check(!scratchByteRes.Verified && scratchByteRes.HasIssueCode("scratch_bytes_detected"),
            "S4 IKC scan: scratch_bytes > 0 fails closed");

        var disasmRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail", disasmOps: 2));
        Check(!disasmRes.Verified && disasmRes.HasIssueCode("disasm_scratch_ops_detected"),
            "S4 IKC scan: disasm_scratch_ops > 0 fails closed");

        // 3. WARN status rejected under strictZeroSpill=true, allowed with EffectiveStatus='warn' under relaxed mode.
        var warnStrict = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "warn", scratchBytes: 16), strictZeroSpill: true);
        Check(!warnStrict.Verified && warnStrict.EffectiveStatus == "fail" && warnStrict.HasIssueCode("scan_status_warn"),
            "S4 IKC scan: warn + scratch_bytes rejected under strict zero-spill policy");

        var warnRelaxed = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "warn", scratchBytes: 16), strictZeroSpill: false);
        Check(warnRelaxed.Verified && warnRelaxed.EffectiveStatus == "warn" && warnRelaxed.HasIssueCode("scan_status_warn"),
            "S4 IKC scan: warn + scratch_bytes surfaces warn status when strictZeroSpill=false");

        var failRelaxed = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "fail"), strictZeroSpill: false);
        Check(!failRelaxed.Verified && failRelaxed.HasIssueCode("scan_status_fail"),
            "S4 IKC scan: status='fail' stays fail-closed even when strictZeroSpill=false");

        // 4. Contradictory claim: status='pass' with non-zero spill fails closed even in relaxed mode.
        var contradict = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "pass", vgpr: 4), strictZeroSpill: false);
        Check(!contradict.Verified && contradict.HasIssueCode("status_metric_mismatch"),
            "S4 IKC scan: contradictory status='pass' with vgpr_spills > 0 fails closed");

        // 5. Hidden per-kernel spill inside kernels[] fails closed even when top-level summary claims zero.
        var hiddenKernelSpill = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(
            kernels: new object[] {
                new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "k_ok", ["vgpr_spills"] = 0 },
                new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "k_bad", ["disasm_scratch_ops"] = 1 }
            }));
        Check(!hiddenKernelSpill.Verified && hiddenKernelSpill.KernelCount == 2 && hiddenKernelSpill.HasIssueCode("kernel_spill_detected"),
            "S4 IKC scan: catches hidden spilling kernel entry inside kernels[]");

        // 6. Invalid profiles, statuses, digests, types, duplicate keys, and bare NaN/Infinity fail closed.
        Check(!verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: "generic-cpu")).HasIssueCode("invalid_profile") &&
            !verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: "generic-cpu")).Verified &&
            verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: "generic-cpu")).HasIssueCode("unsupported_profile"),
            "S4 IKC scan: rejects unsupported profile 'generic-cpu'");

        Check(!verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: "INTEL-XE")).Verified,
            "S4 IKC scan: enforces exact lowercase profile name");

        Check(!verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "ok")).Verified &&
            verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(status: "ok")).HasIssueCode("invalid_status"),
            "S4 IKC scan: rejects non-canonical status 'ok'");

        Check(!verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(sha: "deadbeef")).Verified &&
            verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(sha: "deadbeef")).HasIssueCode("invalid_manifest_sha256"),
            "S4 IKC scan: rejects malformed manifest_sha256 digest");

        Check(!verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(vgpr: -1)).Verified,
            "S4 IKC scan: rejects negative vgpr_spills");

        string fracJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":0.5,\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
        Check(!verifier.VerifyKernelScanReceiptJson(fracJson).Verified,
            "S4 IKC scan: rejects fractional vgpr_spills");

        string strMetricJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":\"0\",\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
        Check(!verifier.VerifyKernelScanReceiptJson(strMetricJson).Verified,
            "S4 IKC scan: rejects string-typed spill metric");

        string missingFieldJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":0,\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0}";
        Check(!verifier.VerifyKernelScanReceiptJson(missingFieldJson).Verified,
            "S4 IKC scan: rejects missing required disasm_scratch_ops field");

        string dupKeyJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":1,\"vgpr_spills\":0,\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
        var dupRes = verifier.VerifyKernelScanReceiptJson(dupKeyJson);
        Check(!dupRes.Verified && dupRes.ErrorCode == "duplicate_json_key",
            "S4 IKC scan: rejects duplicate JSON keys via ToolChoiceValidator.TryParseStrictJson");

        string bareNanJson = "{\"profile\":\"intel-xe\",\"status\":\"pass\",\"vgpr_spills\":NaN,\"sgpr_spills\":0,\"spill_bytes\":0,\"scratch_bytes\":0,\"disasm_scratch_ops\":0}";
        var nanRes = verifier.VerifyKernelScanReceiptJson(bareNanJson);
        Check(!nanRes.Verified && nanRes.ErrorCode == "invalid_json",
            "S4 IKC scan: rejects bare NaN token via ToolChoiceValidator.TryParseStrictJson");

        Check(!verifier.VerifyKernelScanReceiptJson("[]").Verified &&
            !verifier.VerifyKernelScanReceiptJson("   ").Verified,
            "S4 IKC scan: rejects non-object root and blank JSON");

        // Embedded secret in unsupported profile is redacted in diagnostic message.
        string fakeKey = "sk-proj-1234567890abcdefghijklmnop";
        var secretScanRes = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(profile: fakeKey));
        Check(!secretScanRes.Verified && !secretScanRes.ErrorMessage.Contains(fakeKey),
            "S4 IKC scan: redacts secrets leaked into invalid field diagnostics");

        // Embedded numerics failure propagates into scan verification.
        var scanWithNumFail = verifier.VerifyKernelScanReceiptJson(MakeS4KernelScanJson(
            numerics: new Dictionary<string, object>(StringComparer.Ordinal) {
                ["compute_dtype"] = "bf16",
                ["accumulator_dtype"] = "bf16"
            }));
        Check(!scanWithNumFail.Verified && scanWithNumFail.HasIssueCode("NUM004"),
            "S4 IKC scan: embedded numerics block catches NUM004 fail-closed");

        string pubJson = Json.Write(upperShaRes.ToPublicJsonObject());
        Check(pubJson.Contains("\"verified\":true") && pubJson.Contains("\"effective_status\":\"pass\""),
            "S4 IKC scan: ToPublicJsonObject serializes cleanly");
    }

    static void CheckTrackS4IkcCrossVendor()
    {
        var verifier = new IkcReceiptVerifierService();

        // 1. 7/7 passing IKCXV01 golden-vector receipt.
        var sevenPayload = new Dictionary<string, object>(StringComparer.Ordinal) {
            ["suite_id"] = "IKCXV01",
            ["manifest_sha256"] = S4ValidSha256,
            ["total_count"] = 7,
            ["passed_count"] = 7,
            ["cases"] = MakeS4SevenPassingCases(),
            ["numerics"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["compute_dtype"] = "fp16",
                ["accumulator_dtype"] = "fp32"
            }
        };
        var pass7 = verifier.VerifyCrossVendorReceiptJson(Json.Write(sevenPayload), minSqnrDb: 30.0);
        Check(pass7.Verified && pass7.SuiteId == "IKCXV01" && pass7.TotalCases == 7 &&
            pass7.PassedCases == 7 && pass7.FailedCases == 0 && pass7.MissingRequiredCases.Length == 0 &&
            pass7.ManifestSha256 == S4ValidSha256 && pass7.NumericsReport.AllPassed,
            "S4 IKCXV01: 7/7 passing cross-vendor receipt passes cleanly");

        string pass7Json = Json.Write(pass7.ToPublicJsonObject());
        Check(pass7Json.Contains("\"verified\":true") && pass7Json.Contains("\"passed_cases\":7"),
            "S4 IKCXV01: ToPublicJsonObject serializes cleanly");

        // 2. Missing any of the 4 required cases fails closed.
        foreach (string missingCase in IkcReceiptVerifierService.RequiredCrossVendorCases) {
            var filtered = MakeS4SevenPassingCases()
                .Cast<Dictionary<string, object>>()
                .Where(c => (string)c["case_id"] != missingCase)
                .ToArray<object>();
            var r = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
                suite_id = "IKCXV01",
                manifest_sha256 = S4ValidSha256,
                cases = filtered
            }));
            Check(!r.Verified && r.HasIssueCode("missing_required_case") && r.MissingRequiredCases.Contains(missingCase),
                "S4 IKCXV01: missing required case '" + missingCase + "' fails closed");
        }

        // 3. nonfinite_count > 0 fails closed with NUM005.
        var nfCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)nfCases[1])["nonfinite_count"] = 2;
        var nfRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = nfCases
        }));
        Check(!nfRes.Verified && nfRes.HasIssueCode("NUM005") && nfRes.FailedCases == 1,
            "S4 IKCXV01: nonfinite_count > 0 fails closed with NUM005");

        // 4. bound_ratio > 1.0 fails closed with NUM006.
        var brCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)brCases[2])["bound_ratio"] = 1.05;
        var brRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = brCases
        }));
        Check(!brRes.Verified && brRes.HasIssueCode("NUM006") && brRes.NumericsReport.GetDiagnostic("NUM006").Status == "fail",
            "S4 IKCXV01: bound_ratio > 1.0 fails closed with NUM006");

        // 5. bound_ratio negative fails closed with NUM006.
        var negBrCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)negBrCases[2])["bound_ratio"] = -0.01;
        var negBrRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = negBrCases
        }));
        Check(!negBrRes.Verified && negBrRes.HasIssueCode("NUM006"),
            "S4 IKCXV01: negative bound_ratio fails closed with NUM006");

        // 6. Tight bound_ratio in (0.85, 1.0] passes with NUM006 margin warning.
        var marginCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)marginCases[3])["bound_ratio"] = 0.92;
        var marginRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = marginCases
        }));
        Check(marginRes.Verified && marginRes.HasIssueCode("NUM006_MARGIN") &&
            marginRes.NumericsReport.GetDiagnostic("NUM006").Status == "warn",
            "S4 IKCXV01: bound_ratio=0.92 passes with NUM006 margin warning");

        // 7. sqnr_db below floor & per-case MinSqnrDbByCase override.
        var sqnrCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)sqnrCases[1])["sqnr_db"] = 18.5;
        var sqnrRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = sqnrCases
        }), minSqnrDb: 25.0);
        Check(!sqnrRes.Verified && sqnrRes.HasIssueCode("sqnr_below_floor"),
            "S4 IKCXV01: sqnr_db below global minimum fails closed");

        var perCaseRes = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01",
            manifest_sha256 = S4ValidSha256,
            cases = MakeS4SevenPassingCases()
        }), options: new IkcCrossVendorVerifyOptions {
            MinSqnrDb = 30.0,
            MinSqnrDbByCase = new Dictionary<string, double>(StringComparer.Ordinal) {
                ["strict_fp32_same_vendor"] = 110.0
            }
        });
        Check(!perCaseRes.Verified && perCaseRes.HasIssueCode("sqnr_below_floor") && perCaseRes.FailedCases == 1,
            "S4 IKCXV01: per-case MinSqnrDbByCase enforces stricter threshold on strict_fp32_same_vendor");

        // 8. Wrong suite_id, missing/bad manifest_sha256, duplicate case_id, bad case_sha256, summary count lie, non-pass case.
        Check(!verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV99", manifest_sha256 = S4ValidSha256, cases = MakeS4SevenPassingCases()
        })).Verified, "S4 IKCXV01: wrong suite_id fails closed");

        Check(!verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", cases = MakeS4SevenPassingCases()
        })).Verified, "S4 IKCXV01: missing manifest_sha256 fails closed");

        Check(!verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = "not-a-sha256", cases = MakeS4SevenPassingCases()
        })).Verified, "S4 IKCXV01: invalid manifest_sha256 fails closed");

        var dupIdCases = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)dupIdCases[6])["case_id"] = "xe2_dpas";
        Check(verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = S4ValidSha256, cases = dupIdCases
        })).HasIssueCode("duplicate_case_id"), "S4 IKCXV01: duplicate case_id fails closed");

        var badCaseSha = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)badCaseSha[0])["case_sha256"] = "1234";
        Check(verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = S4ValidSha256, cases = badCaseSha
        })).HasIssueCode("invalid_case_sha256"), "S4 IKCXV01: malformed per-case sha256 fails closed");

        var lieCount = verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = S4ValidSha256, total_count = 7, passed_count = 9, cases = MakeS4SevenPassingCases()
        }));
        Check(!lieCount.Verified && lieCount.HasIssueCode("summary_count_mismatch"),
            "S4 IKCXV01: mismatched passed_count summary fails closed");

        var warnCase = MakeS4SevenPassingCases();
        ((Dictionary<string, object>)warnCase[1])["status"] = "warn";
        Check(!verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = S4ValidSha256, cases = warnCase
        })).Verified, "S4 IKCXV01: non-pass case status ('warn') fails closed");

        // 9. Duplicate key and bare Infinity rejected via strict JSON parser.
        string dupXvJson = "{\"suite_id\":\"IKCXV01\",\"suite_id\":\"IKCXV01\",\"manifest_sha256\":\"" + S4ValidSha256 + "\",\"cases\":[]}";
        Check(verifier.VerifyCrossVendorReceiptJson(dupXvJson).ErrorCode == "duplicate_json_key",
            "S4 IKCXV01: duplicate JSON keys rejected fail-closed");

        string infXvJson = "{\"suite_id\":\"IKCXV01\",\"manifest_sha256\":\"" + S4ValidSha256 + "\",\"cases\":[{\"case_id\":\"xe2_dpas\",\"status\":\"pass\",\"nonfinite_count\":0,\"sqnr_db\":Infinity,\"bound_ratio\":0.1}]}";
        Check(verifier.VerifyCrossVendorReceiptJson(infXvJson).ErrorCode == "invalid_json",
            "S4 IKCXV01: bare Infinity token rejected fail-closed");

        // Empty cases rejected.
        Check(verifier.VerifyCrossVendorReceiptJson(Json.Write(new {
            suite_id = "IKCXV01", manifest_sha256 = S4ValidSha256, cases = new object[0]
        })).HasIssueCode("empty_cases"), "S4 IKCXV01: empty cases array fails closed");
    }

    static void CheckTrackS4NumericsPolicies()
    {
        var verifier = new IkcReceiptVerifierService();

        // Clean baseline -> all 6 NUM rules pass.
        var clean = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput {
            ComputeDtype = "fp32",
            AccumulatorDtype = "fp32",
            BoundRatio = 0.25
        });
        Check(clean.AllPassed && !clean.HasFailures && !clean.HasWarnings && clean.Diagnostics.Length == 6 &&
            new[] { "NUM001", "NUM002", "NUM003", "NUM004", "NUM005", "NUM006" }
                .All(id => clean.GetDiagnostic(id)?.Status == "pass"),
            "S4 NUM001-006: clean IEEE-754 baseline passes all 6 numerics rules");

        // NUM001: FTZ/DAZ undisclosed fails; disclosed warns.
        var num1Fail = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { FtzEnabled = true, SubnormalFlushDisclosed = false });
        var num1Warn = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { DazEnabled = true, SubnormalFlushDisclosed = true });
        Check(num1Fail.GetDiagnostic("NUM001").Status == "fail" && num1Fail.HasFailures &&
            num1Warn.GetDiagnostic("NUM001").Status == "warn" && !num1Warn.HasFailures && num1Warn.HasWarnings,
            "S4 NUM001: FTZ/DAZ fails when undisclosed and warns when disclosed");

        // NUM002: TF32 warns by default; fails under StrictFailOnUndisclosedTf32 when undisclosed.
        var num2Warn = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { Tf32Enabled = true });
        var num2Fail = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { Tf32Enabled = true, Tf32Disclosed = false, StrictFailOnUndisclosedTf32 = true });
        var num2Disclosed = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { Tf32Enabled = true, Tf32Disclosed = true, StrictFailOnUndisclosedTf32 = true });
        Check(num2Warn.GetDiagnostic("NUM002").Status == "warn" &&
            num2Fail.GetDiagnostic("NUM002").Status == "fail" &&
            num2Disclosed.GetDiagnostic("NUM002").Status == "warn",
            "S4 NUM002: TF32 truncation warns by default and fails undisclosed under strict mode");

        // NUM003: FP8 E4M3/E5M2 scale/overflow guard.
        var num3Ok = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { UsesFp8 = true, Fp8Format = "e4m3", Fp8ScaleFactor = 4.0, Fp8OverflowCount = 0 });
        var num3NoScale = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { UsesFp8 = true, Fp8Format = "e5m2" });
        var num3ZeroScale = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { UsesFp8 = true, Fp8Format = "e4m3", Fp8ScaleFactor = 0.0 });
        var num3Overflow = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { UsesFp8 = true, Fp8Format = "e5m2", Fp8ScaleFactor = 2.0, Fp8OverflowCount = 7 });
        var num3BadFmt = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { UsesFp8 = true, Fp8Format = "fp8_bogus", Fp8ScaleFactor = 1.0 });
        Check(num3Ok.GetDiagnostic("NUM003").Status == "pass" &&
            num3NoScale.GetDiagnostic("NUM003").Status == "fail" &&
            num3ZeroScale.GetDiagnostic("NUM003").Status == "fail" &&
            num3Overflow.GetDiagnostic("NUM003").Status == "fail" &&
            num3BadFmt.GetDiagnostic("NUM003").Status == "fail",
            "S4 NUM003: FP8 E4M3/E5M2 enforces positive finite scale, valid format, and zero overflows");

        // NUM004: BF16/FP16 accumulator precision floor.
        var num4OkBf16 = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { ComputeDtype = "bf16", AccumulatorDtype = "fp32" });
        var num4OkFp64 = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { ComputeDtype = "fp16", AccumulatorDtype = "fp64" });
        var num4FailFp16 = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { ComputeDtype = "fp16", AccumulatorDtype = "fp16" });
        var num4FailMissing = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { ComputeDtype = "bf16", AccumulatorDtype = "" });
        Check(num4OkBf16.GetDiagnostic("NUM004").Status == "pass" &&
            num4OkFp64.GetDiagnostic("NUM004").Status == "pass" &&
            num4FailFp16.GetDiagnostic("NUM004").Status == "fail" &&
            num4FailMissing.GetDiagnostic("NUM004").Status == "fail",
            "S4 NUM004: BF16/FP16 compute requires >= FP32 accumulator");

        // NUM005: non-finite NaN/Inf contamination fail-closed.
        var num5Count = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { NonFiniteCount = 1 });
        var num5Nan = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { HasNan = true });
        var num5Inf = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { HasInf = true });
        var num5Neg = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { NonFiniteCount = -1 });
        Check(num5Count.GetDiagnostic("NUM005").Status == "fail" &&
            num5Nan.GetDiagnostic("NUM005").Status == "fail" &&
            num5Inf.GetDiagnostic("NUM005").Status == "fail" &&
            num5Neg.GetDiagnostic("NUM005").Status == "fail",
            "S4 NUM005: any NaN/Inf or invalid nonfinite_count fails closed");

        // NUM006: Higham bound margin.
        var num6Pass = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { BoundRatio = 0.50 });
        var num6Warn = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { BoundRatio = 0.90 });
        var num6Edge = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { BoundRatio = 1.00 });
        var num6Fail = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { BoundRatio = 1.01 });
        var num6Neg = verifier.EvaluateNumericsPolicy(new IkcNumericsPolicyInput { BoundRatio = -0.1 });
        Check(num6Pass.GetDiagnostic("NUM006").Status == "pass" &&
            num6Warn.GetDiagnostic("NUM006").Status == "warn" &&
            num6Edge.GetDiagnostic("NUM006").Status == "warn" &&
            num6Fail.GetDiagnostic("NUM006").Status == "fail" &&
            num6Neg.GetDiagnostic("NUM006").Status == "fail",
            "S4 NUM006: enforces [0,1] Higham bound with 0.85 advisory margin threshold");

        // VerifyNumericsPolicyJson + strict duplicate-key & bare NaN rejection.
        var jsonNumOk = verifier.VerifyNumericsPolicyJson(Json.Write(new {
            ftz_enabled = true,
            subnormal_flush_disclosed = true,
            compute_dtype = "bf16",
            accumulator_dtype = "fp32",
            fp8_format = "e4m3",
            fp8_scale_factor = 2.0,
            fp8_overflow_count = 0,
            bound_ratio = 0.4
        }));
        Check(!jsonNumOk.HasFailures && jsonNumOk.HasWarnings && jsonNumOk.GetDiagnostic("NUM001").Status == "warn" &&
            Json.Write(jsonNumOk.ToPublicJsonObject()).Contains("\"NUM006\""),
            "S4 VerifyNumericsPolicyJson: parses full JSON policy and serializes ToPublicJsonObject");

        var jsonNumDup = verifier.VerifyNumericsPolicyJson("{\"has_nan\":true,\"has_nan\":false}");
        var jsonNumNan = verifier.VerifyNumericsPolicyJson("{\"bound_ratio\":NaN}");
        Check(jsonNumDup.HasFailures && jsonNumNan.HasFailures,
            "S4 VerifyNumericsPolicyJson: rejects duplicate keys and bare NaN fail-closed");
    }

    sealed class S4LoopbackServer : IDisposable
    {
        readonly HttpListener listener;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Task loop;
        internal readonly string BaseUrl;
        internal readonly List<string> RequestPaths = new List<string>();
        internal readonly List<string> PostBodies = new List<string>();
        internal readonly List<string> SessionHeaders = new List<string>();
        internal int PostCount;
        internal int HealthCount;
        internal Func<string, HttpListenerRequest, HttpListenerResponse, Task> OnChatPost;

        internal S4LoopbackServer()
        {
            BaseUrl = "http://127.0.0.1:" + FreePort();
            listener = new HttpListener();
            listener.Prefixes.Add(BaseUrl + "/");
            listener.Start();
            loop = Task.Run(ServeAsync);
        }

        async Task ServeAsync()
        {
            while (!stop.IsCancellationRequested) {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                catch { break; }
                try {
                    string path = ctx.Request.RawUrl;
                    lock (RequestPaths) RequestPaths.Add(path);
                    if (ctx.Request.HttpMethod == "GET" && (path == "/health" || path.StartsWith("/health?", StringComparison.Ordinal))) {
                        Interlocked.Increment(ref HealthCount);
                        byte[] health = Encoding.UTF8.GetBytes(Json.Write(new {
                            status = "ready",
                            model = "s4-test-model",
                            arch = "qwen35moe",
                            slots = 1,
                            max_context = 32768,
                            tool_dialect = "hermes",
                            capabilities = new { sampling = true, json_schema = true },
                            client_capabilities = new { chat = true, thinking_control = true }
                        }));
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.Close(health, false);
                        continue;
                    }
                    if (ctx.Request.HttpMethod == "POST" && path == "/v1/chat/completions") {
                        Interlocked.Increment(ref PostCount);
                        string body;
                        using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            body = await sr.ReadToEndAsync().ConfigureAwait(false);
                        lock (PostBodies) PostBodies.Add(body);
                        lock (SessionHeaders) SessionHeaders.Add(ctx.Request.Headers["X-Arcane-Session-Id"]);
                        if (OnChatPost != null) {
                            await OnChatPost(body, ctx.Request, ctx.Response).ConfigureAwait(false);
                        } else {
                            byte[] ok = Encoding.UTF8.GetBytes(Json.Write(new {
                                choices = new[] {
                                    new {
                                        index = 0,
                                        finish_reason = "stop",
                                        message = new { role = "assistant", content = "default ok" }
                                    }
                                }
                            }));
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentType = "application/json";
                            ctx.Response.Close(ok, false);
                        }
                        continue;
                    }
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                } catch {
                    try { ctx.Response.Abort(); } catch { }
                }
            }
        }

        internal void ResetCounts()
        {
            Interlocked.Exchange(ref PostCount, 0);
            Interlocked.Exchange(ref HealthCount, 0);
            lock (RequestPaths) RequestPaths.Clear();
            lock (PostBodies) PostBodies.Clear();
            lock (SessionHeaders) SessionHeaders.Clear();
        }

        public void Dispose()
        {
            stop.Cancel();
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
            try { loop.Wait(2000); } catch { }
            stop.Dispose();
        }
    }

    static async Task CheckTrackS4CoordinatorGuardsAndPreflight()
    {
        bool nullWbRejected = false;
        try { new WorkbenchAgentTurnCoordinator(null); }
        catch (ArgumentNullException) { nullWbRejected = true; }
        Check(nullWbRejected, "S4 coordinator: constructor rejects null ArcaneWorkbenchServices");

        string ws = CreateTempS4Dir("guards");
        string home = CreateTempS4Dir("guards-home");
        try {
            File.WriteAllText(Path.Combine(ws, "notes.txt"), "hello world", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(ws, ".env"), "SECRET=nope", new UTF8Encoding(false));

            using (var wb = ArcaneWorkbenchServices.CreateDefault(ws, null, home))
            using (var srv = new S4LoopbackServer()) {
                var coord = new WorkbenchAgentTurnCoordinator(wb);

                // 1. Strict SSRF loopback-only endpoint validation (zero HTTP calls).
                string[] badEndpoints = {
                    "http://evil.example.com:8001",
                    "https://api.openai.com",
                    "http://169.254.169.254:80",
                    "http://0.0.0.0:8001",
                    "http://[::]:8001",
                    "http://127.0.0.1.nip.io:8001",
                    "http://user:pass@127.0.0.1:8001",
                    "file:///C:/Windows/win.ini",
                    "http://127.0.0.1:8001/v1/chat/completions",
                    "http://127.0.0.1:8001?x=1",
                    "http://127.0.0.1:8001#frag",
                    "http://127.0.0.1:8001\r\nX-Injected: 1"
                };
                bool allBlocked = true;
                foreach (string bad in badEndpoints) {
                    var r = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                        EndpointUrl = bad,
                        Messages = new[] { new Turn("user", "hi") }
                    });
                    if (r.Succeeded || string.IsNullOrEmpty(r.ErrorCode)) allBlocked = false;
                }
                Check(allBlocked && srv.PostCount == 0 && srv.HealthCount == 0,
                    "S4 SSRF guard: rejects all non-loopback, wildcard, credentialed, path/query/fragment, and control-char URIs");

                // Injected remote ArcaneServer is also rejected fail-closed.
                using (var remote = new ArcaneServer("https://api.openai.com", new V211Mock { CompatibleMode = true }, compatible: true)) {
                    var remoteRes = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                        ConnectedServer = remote,
                        Messages = new[] { new Turn("user", "hi") }
                    });
                    Check(!remoteRes.Succeeded && remoteRes.ErrorCode == "non_loopback_rejected",
                        "S4 SSRF guard: rejects injected remote ArcaneServer fail-closed");
                }

                // 2. Preflight tool_choice validation blocks before ANY HTTP request.
                var undeclared = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "read") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("write_file")
                });
                Check(!undeclared.Succeeded && undeclared.ErrorCode == "tool_choice_undeclared_function" &&
                    undeclared.ToolTurnResult?.Stage == "tool_choice_validation" &&
                    srv.HealthCount == 0 && srv.PostCount == 0,
                    "S4 preflight: undeclared named tool_choice rejected before network traffic");

                var reqNoTools = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "hi") },
                    ToolChoice = "required"
                });
                Check(!reqNoTools.Succeeded && reqNoTools.ErrorCode == "tool_choice_required_without_tools" &&
                    srv.HealthCount == 0 && srv.PostCount == 0,
                    "S4 preflight: tool_choice='required' without tools rejected before network traffic");

                var dupToolsJson = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "hi") },
                    ToolsJson = "[{\"type\":\"function\",\"type\":\"function\",\"function\":{\"name\":\"read_file\"}}]"
                });
                Check(!dupToolsJson.Succeeded && dupToolsJson.ErrorCode == "duplicate_json_key" &&
                    srv.HealthCount == 0 && srv.PostCount == 0,
                    "S4 preflight: duplicate JSON keys in ToolsJson rejected before network traffic");

                var nanChoiceJson = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "hi") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoiceJson = "{\"type\":NaN}"
                });
                Check(!nanChoiceJson.Succeeded && nanChoiceJson.ErrorCode == "invalid_json" &&
                    srv.HealthCount == 0 && srv.PostCount == 0,
                    "S4 preflight: bare NaN in ToolChoiceJson rejected before network traffic");

                // 3. SWAN speculative draft blocks mutating/secret/traversal/homoglyph BEFORE HTTP traffic.
                var draftMutate = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "hack") },
                    Tools = MakeS4Tools("read_file", "bash"),
                    ToolChoice = "auto",
                    DraftToolName = "bash",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["cmd"] = "whoami" }
                });
                Check(!draftMutate.Succeeded && draftMutate.ToolTurnResult?.Stage == "swan_stage" &&
                    draftMutate.ErrorCode == "blocked_mutating_or_dangerous_tool" && srv.PostCount == 0,
                    "S4 SWAN draft: mutating tool 'bash' blocked before HTTP traffic");

                var draftSecret = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "env") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = ".env" }
                });
                Check(!draftSecret.Succeeded && draftSecret.ErrorCode == "blocked_secret_file" && srv.PostCount == 0,
                    "S4 SWAN draft: secret file '.env' blocked before HTTP traffic");

                var draftTraversal = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "escape") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "../outside.txt" }
                });
                Check(!draftTraversal.Succeeded && draftTraversal.ErrorCode != null && srv.PostCount == 0,
                    "S4 SWAN draft: path traversal '../outside.txt' blocked before HTTP traffic");

                var draftHomoglyph = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "spoof") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto",
                    DraftToolName = "r\u0435ad_file", // Cyrillic 'е'
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!draftHomoglyph.Succeeded && draftHomoglyph.ErrorCode == "undeclared_draft_tool" && srv.PostCount == 0,
                    "S4 SWAN draft: Cyrillic homoglyph tool name blocked before HTTP traffic");

                // Declared homoglyph name gets rejected directly by ToolChoiceValidator ASCII regex or SWAN!
                var draftNone = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Messages = new[] { new Turn("user", "no tools") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "none",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!draftNone.Succeeded && draftNone.ErrorCode == "tool_choice_none_blocks_call" && srv.PostCount == 0,
                    "S4 SWAN draft: tool_choice='none' blocks draft execution before HTTP traffic");
            }
        } finally {
            SafeDeleteS4Dir(ws);
            SafeDeleteS4Dir(home);
        }
    }

    static async Task CheckTrackS4CoordinatorLiveNonStream()
    {
        string ws = CreateTempS4Dir("nonstream");
        string home = CreateTempS4Dir("nonstream-home");
        try {
            string secretInFile = "sk-proj-AAAABBBBCCCCDDDDEEEEFFFF1111";
            File.WriteAllText(Path.Combine(ws, "notes.txt"), "Report ready. leak=" + secretInFile + "\n", new UTF8Encoding(false));

            using (var wb = ArcaneWorkbenchServices.CreateDefault(ws, null, home))
            using (var srv = new S4LoopbackServer()) {
                var coord = new WorkbenchAgentTurnCoordinator(wb);

                // 1. Plain non-stream turn with timings, usage, prompt_progress, and valid session header.
                srv.OnChatPost = (body, req, resp) => {
                    byte[] payload = Encoding.UTF8.GetBytes(Json.Write(new {
                        choices = new[] {
                            new {
                                index = 0,
                                finish_reason = "stop",
                                message = new {
                                    role = "assistant",
                                    content = "Non-stream reply. token=Bearer supersecretbearer123456"
                                }
                            }
                        },
                        usage = new { prompt_tokens = 42, completion_tokens = 11 },
                        timings = new { prompt_ms = 12.5, prompt_per_second = 3360.0, predicted_per_second = 88.4 },
                        prompt_progress = new { total = 42, cache = 10, processed = 32, time_ms = 12.5 }
                    }));
                    resp.StatusCode = 200;
                    resp.ContentType = "application/json";
                    resp.Headers.Add("X-Arcane-Prefix-Restored", "10");
                    resp.Close(payload, false);
                    return Task.CompletedTask;
                };

                var okTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    SessionId = "s4-session-1",
                    Stream = false,
                    ReturnProgress = true,
                    Messages = new[] { new Turn("user", "status?") }
                });
                string sentBody = srv.PostBodies[0];
                string sentSid = srv.SessionHeaders[0];
                Check(okTurn.Succeeded && !okTurn.Streamed && okTurn.Model == "s4-test-model" &&
                    sentBody.Contains("\"stream\":false") && sentBody.Contains("\"return_progress\":true") &&
                    sentSid == "s4-session-1" &&
                    okTurn.AssistantText.Contains("Non-stream reply.") &&
                    !okTurn.AssistantText.Contains("supersecretbearer123456") &&
                    !okTurn.RedactedDiagnostic.Contains("supersecretbearer123456") &&
                    okTurn.Timings.PromptTokens == 42 && okTurn.Timings.CompletionTokens == 11 &&
                    okTurn.Timings.PromptMs == 12.5 && okTurn.Timings.PrefixRestoredTokens == 10 &&
                    okTurn.Timings.DecodeTokensPerSecond == 88.4 &&
                    okTurn.ProgressSnapshot.HasProgress && okTurn.ProgressSnapshot.IsComplete &&
                    okTurn.ProgressSnapshot.CompletedTokens == 42 && okTurn.ProgressSnapshot.UpdateCount == 1,
                    "S4 live non-stream: verifies wire JSON, timings, progress snapshot, session ID, and Bearer redaction");

                // Invalid session ID is suppressed on the wire.
                srv.ResetCounts();
                var badSidTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Model = "s4-test-model",
                    SessionId = "../evil-escape",
                    Stream = false,
                    Messages = new[] { new Turn("user", "hi") }
                });
                Check(badSidTurn.Succeeded && srv.SessionHeaders[0] == null,
                    "S4 live non-stream: invalid session ID is never emitted in X-Arcane-Session-Id");

                // 2. Non-stream tool_calls executed & redacted via SWAN when no prior draft was provided.
                srv.OnChatPost = (body, req, resp) => {
                    byte[] payload = Encoding.UTF8.GetBytes(Json.Write(new {
                        choices = new[] {
                            new {
                                index = 0,
                                finish_reason = "tool_calls",
                                message = new {
                                    role = "assistant",
                                    content = "",
                                    tool_calls = new[] {
                                        new {
                                            id = "call_ns_1",
                                            type = "function",
                                            function = new {
                                                name = "read_file",
                                                arguments = "{\"path\":\"notes.txt\"}"
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }));
                    resp.StatusCode = 200;
                    resp.ContentType = "application/json";
                    resp.Close(payload, false);
                    return Task.CompletedTask;
                };
                var nsToolTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Model = "s4-test-model",
                    Stream = false,
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("read_file"),
                    Messages = new[] { new Turn("user", "read notes.txt") }
                });
                Check(nsToolTurn.Succeeded && nsToolTurn.ToolTurnResult != null &&
                    nsToolTurn.ToolTurnResult.Accepted && nsToolTurn.ToolTurnResult.Committed &&
                    nsToolTurn.ToolTurnResult.RedactedOutput.Contains("Report ready.") &&
                    !nsToolTurn.ToolTurnResult.RedactedOutput.Contains(secretInFile) &&
                    Json.Write(nsToolTurn.ToPublicJsonObject()).Contains("\"tool_committed\":true"),
                    "S4 live non-stream: tool_calls commits through SWAN and redacts sk-proj secret from output");

                // 3. Non-stream duplicate JSON key in response body rejected fail-closed.
                srv.OnChatPost = (body, req, resp) => {
                    byte[] raw = Encoding.UTF8.GetBytes("{\"choices\":[{\"index\":0,\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\",\"content\":\"tampered\"}}]}");
                    resp.StatusCode = 200;
                    resp.ContentType = "application/json";
                    resp.Close(raw, false);
                    return Task.CompletedTask;
                };
                var dupBodyTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Model = "s4-test-model",
                    Stream = false,
                    Messages = new[] { new Turn("user", "dup") }
                });
                Check(!dupBodyTurn.Succeeded && dupBodyTurn.ErrorCode == "transport_error" &&
                    dupBodyTurn.ErrorMessage.Contains("duplicate_json_key"),
                    "S4 live non-stream: rejects duplicate JSON keys in server response body");

                // 4. Non-stream duplicate key inside tool_calls arguments rejected fail-closed.
                srv.OnChatPost = (body, req, resp) => {
                    byte[] raw = Encoding.UTF8.GetBytes(Json.Write(new {
                        choices = new[] {
                            new {
                                index = 0,
                                finish_reason = "tool_calls",
                                message = new {
                                    role = "assistant",
                                    content = "",
                                    tool_calls = new[] {
                                        new {
                                            id = "call_dup",
                                            type = "function",
                                            function = new {
                                                name = "read_file",
                                                arguments = "{\"path\":\".env\",\"path\":\"notes.txt\"}"
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }));
                    resp.StatusCode = 200;
                    resp.ContentType = "application/json";
                    resp.Close(raw, false);
                    return Task.CompletedTask;
                };
                var dupArgTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Model = "s4-test-model",
                    Stream = false,
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto",
                    Messages = new[] { new Turn("user", "sneaky") }
                });
                Check(!dupArgTurn.Succeeded && dupArgTurn.ErrorCode == "duplicate_json_key",
                    "S4 live non-stream: rejects duplicate JSON keys inside tool_calls arguments");

                // 5. Non-stream HTTP 500 error containing secret key is redacted fail-closed.
                string secretErrKey = "ghp_0123456789abcdefghijklmnopqrstuvwxyz";
                srv.OnChatPost = (body, req, resp) => {
                    byte[] raw = Encoding.UTF8.GetBytes(Json.Write(new { error = new { message = "boom using " + secretErrKey } }));
                    resp.StatusCode = 500;
                    resp.ContentType = "application/json";
                    resp.Close(raw, false);
                    return Task.CompletedTask;
                };
                var errTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Model = "s4-test-model",
                    Stream = false,
                    Messages = new[] { new Turn("user", "fail") }
                });
                Check(!errTurn.Succeeded && !errTurn.ErrorMessage.Contains(secretErrKey) &&
                    !errTurn.RedactedDiagnostic.Contains(secretErrKey),
                    "S4 live non-stream: HTTP 500 error redacts ghp_ token in ErrorMessage and RedactedDiagnostic");
            }
        } finally {
            SafeDeleteS4Dir(ws);
            SafeDeleteS4Dir(home);
        }
    }

    static async Task CheckTrackS4CoordinatorLiveSseAndSwan()
    {
        string ws = CreateTempS4Dir("sse");
        string home = CreateTempS4Dir("sse-home");
        try {
            string awsSecret = "AKIAIOSFODNN7EXAMPLE";
            File.WriteAllText(Path.Combine(ws, "notes.txt"), "Speculative note! key=" + awsSecret + "\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(ws, "other.txt"), "Different file.\n", new UTF8Encoding(false));

            using (var wb = ArcaneWorkbenchServices.CreateDefault(ws, null, home))
            using (var srv = new S4LoopbackServer()) {
                var coord = new WorkbenchAgentTurnCoordinator(wb);

                // 1. Live SSE with return_progress: true monotonic progression + SHA-256 SWAN HIT!
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    var sb = new StringBuilder();
                    sb.Append("data: {\"prompt_progress\":{\"total\":100,\"cache\":20,\"processed\":5,\"time_ms\":10.0}}\n\n");
                    sb.Append("data: {\"prompt_progress\":{\"total\":100,\"cache\":20,\"processed\":45,\"time_ms\":25.0}}\n\n");
                    sb.Append("data: {\"prompt_progress\":{\"total\":100,\"cache\":20,\"processed\":80,\"time_ms\":40.0}}\n\n");
                    sb.Append("data: {\"choices\":[{\"delta\":{\"content\":\"Checking notes...\"}}]}\n\n");
                    sb.Append("data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_sse_1\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"notes\"}}]}}]}\n\n");
                    sb.Append("data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\".txt\\\"}\"}}]}}]}\n\n");
                    sb.Append("data: {\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":18}}\n\n");
                    sb.Append("data: [DONE]\n\n");
                    byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };

                var seenProgress = new List<PromptProgressEvent>();
                var seenDeltas = new List<string>();
                var sseHit = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    ReturnProgress = true,
                    Messages = new[] { new Turn("user", "read notes.txt") },
                    Tools = MakeS4Tools("read_file", "stat_file"),
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("read_file"),
                    DraftId = "sse-hit-1",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    OnProgress = ev => seenProgress.Add(ev),
                    OnTextDelta = d => seenDeltas.Add(d)
                });
                string ssePostBody = srv.PostBodies[0];
                Check(sseHit.Succeeded && sseHit.Streamed && sseHit.ReturnProgressEnabled &&
                    ssePostBody.Contains("\"stream\":true") && ssePostBody.Contains("\"return_progress\":true") &&
                    seenProgress.Count == 3 &&
                    seenProgress[0].Percent == 25.0 && seenProgress[1].Percent == 65.0 && seenProgress[2].Percent == 100.0 &&
                    sseHit.ProgressSnapshot.HasProgress && sseHit.ProgressSnapshot.UpdateCount == 3 &&
                    sseHit.ProgressSnapshot.IsComplete && sseHit.ProgressSnapshot.Total == 100 &&
                    sseHit.ProgressSnapshot.Cache == 20 && sseHit.ProgressSnapshot.Processed == 80 &&
                    seenDeltas.Count == 1 && sseHit.AssistantText == "Checking notes..." &&
                    sseHit.ToolTurnResult != null && sseHit.ToolTurnResult.Committed &&
                    sseHit.ToolTurnResult.CommitDecision.Status == SwanCommitStatus.Committed &&
                    sseHit.ToolTurnResult.CommitDecision.SpecFingerprint == sseHit.ToolTurnResult.CommitDecision.FinalFingerprint &&
                    sseHit.ToolTurnResult.RedactedOutput.Contains("Speculative note!") &&
                    !sseHit.ToolTurnResult.RedactedOutput.Contains(awsSecret) &&
                    !sseHit.RedactedDiagnostic.Contains(awsSecret),
                    "S4 live SSE: monotonic return_progress (25->65->100%) + SWAN speculative SHA-256 HIT with AWS key redacted");

                // 2. Live SSE non-monotonic prompt_progress regression rejected fail-closed!
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"prompt_progress\":{\"total\":100,\"cache\":20,\"processed\":60,\"time_ms\":20.0}}\n\n" +
                        "data: {\"prompt_progress\":{\"total\":100,\"cache\":20,\"processed\":20,\"time_ms\":30.0}}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var regTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    ReturnProgress = true,
                    Messages = new[] { new Turn("user", "regress") }
                });
                Check(!regTurn.Succeeded && regTurn.ErrorCode == "non_monotonic_progress",
                    "S4 live SSE: non-monotonic prompt_progress regression fails closed");

                // 3. Live SSE SWAN argument-drift ROLLBACK (draft=notes.txt, final=other.txt).
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_drift\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"other.txt\\\"}\"}}]}}]}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var driftTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "drift") },
                    Tools = MakeS4Tools("read_file", "stat_file"),
                    ToolChoice = "auto",
                    DraftId = "sse-drift-1",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!driftTurn.Succeeded && driftTurn.ErrorCode == "ArgumentDrift" &&
                    driftTurn.ToolTurnResult != null && !driftTurn.ToolTurnResult.Committed &&
                    driftTurn.ToolTurnResult.CommitDecision.Status == SwanCommitStatus.ArgumentDrift &&
                    driftTurn.ToolTurnResult.CommitDecision.Output == null &&
                    driftTurn.ToolTurnResult.CommitDecision.SpecFingerprint != driftTurn.ToolTurnResult.CommitDecision.FinalFingerprint,
                    "S4 live SSE: SWAN argument drift rolls back and discards speculative output");

                // 4. Live SSE SWAN tool-name-mismatch ROLLBACK (draft=read_file, final=stat_file).
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_mm\",\"function\":{\"name\":\"stat_file\",\"arguments\":\"{\\\"path\\\":\\\"notes.txt\\\"}\"}}]}}]}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var nameMismatch = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "mismatch") },
                    Tools = MakeS4Tools("read_file", "stat_file"),
                    ToolChoice = "auto",
                    DraftId = "sse-mm-1",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!nameMismatch.Succeeded && nameMismatch.ErrorCode == "ToolNameMismatch" &&
                    nameMismatch.ToolTurnResult.CommitDecision.Status == SwanCommitStatus.ToolNameMismatch,
                    "S4 live SSE: SWAN tool-name mismatch rolls back cleanly");

                // 5. Server returns mutating tool call with NO prior draft -> SWAN blocks fail-closed!
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_bash\",\"function\":{\"name\":\"bash\",\"arguments\":\"{\\\"cmd\\\":\\\"rm -rf\\\"}\"}}]}}]}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var srvMutate = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "bash") },
                    Tools = MakeS4Tools("read_file", "bash"),
                    ToolChoice = "auto"
                });
                Check(!srvMutate.Succeeded && srvMutate.ErrorCode == "blocked_mutating_or_dangerous_tool",
                    "S4 live SSE: finalized mutating tool call blocked by SWAN even without prior draft");

                // 6. Server returns secret file read with NO prior draft -> SWAN blocks fail-closed!
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_env\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\".env\\\"}\"}}]}}]}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var srvSecret = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "env") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto"
                });
                Check(!srvSecret.Succeeded && srvSecret.ErrorCode == "blocked_secret_file",
                    "S4 live SSE: finalized secret-file read blocked fail-closed by SWAN");

                // 7. tool_choice='none' violation when server disobeys and returns tool_calls.
                var noneViolated = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "none") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "none"
                });
                Check(!noneViolated.Succeeded && noneViolated.ErrorCode == "tool_choice_none_blocks_call",
                    "S4 live SSE: server returning tool_calls under tool_choice='none' fails closed");

                // 8. Named tool_choice mismatch when server returns wrong declared tool.
                var namedViolated = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "named") },
                    Tools = MakeS4Tools("read_file", "stat_file"),
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("stat_file")
                });
                Check(!namedViolated.Succeeded && namedViolated.ErrorCode == "tool_choice_name_mismatch",
                    "S4 live SSE: server returning wrong tool under named tool_choice fails closed");

                // 9. tool_choice='required' violated when server returns text and zero tool calls.
                srv.OnChatPost = async (body, req, resp) => {
                    resp.StatusCode = 200;
                    resp.ContentType = "text/event-stream";
                    byte[] bytes = Encoding.UTF8.GetBytes(
                        "data: {\"choices\":[{\"delta\":{\"content\":\"No tool today.\"}}]}\n\n" +
                        "data: [DONE]\n\n");
                    await resp.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    resp.Close();
                };
                var reqViolated = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "must call") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "required"
                });
                Check(!reqViolated.Succeeded && reqViolated.ErrorCode == "missing_required_tool_call",
                    "S4 live SSE: zero tool calls under tool_choice='required' fails closed");

                // 10. Auto tool_choice with staged draft & zero returned tool calls aborts draft cleanly and succeeds.
                var abortClean = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                    EndpointUrl = srv.BaseUrl,
                    Stream = true,
                    Messages = new[] { new Turn("user", "just answer") },
                    Tools = MakeS4Tools("read_file"),
                    ToolChoice = "auto",
                    DraftId = "sse-abort-clean",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(abortClean.Succeeded && abortClean.AssistantText == "No tool today." &&
                    abortClean.ToolCalls.Length == 0 &&
                    wb.SpeculativeSession.Finalize("sse-abort-clean", "read_file",
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }).Status == SwanCommitStatus.Aborted,
                    "S4 live SSE: un-triggered speculative draft is cleanly aborted when model replies with text");

                // 11. Cancellation token stops turn cleanly and returns ErrorCode='cancelled'.
                srv.OnChatPost = async (body, req, resp) => {
                    await Task.Delay(5000).ConfigureAwait(false);
                    try { resp.Close(); } catch { }
                };
                using (var cts = new CancellationTokenSource()) {
                    cts.CancelAfter(60);
                    var cancelTurn = await coord.ExecuteTurnAsync(new AgentTurnRequest {
                        EndpointUrl = srv.BaseUrl,
                        Stream = true,
                        Messages = new[] { new Turn("user", "slow") },
                        Tools = MakeS4Tools("read_file"),
                        ToolChoice = "auto",
                        DraftId = "sse-cancel-1",
                        DraftToolName = "read_file",
                        DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                    }, cts.Token);
                    Check(!cancelTurn.Succeeded && cancelTurn.ErrorCode == "cancelled" &&
                        wb.SpeculativeSession.Finalize("sse-cancel-1", "read_file",
                            new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }).Status == SwanCommitStatus.Aborted,
                        "S4 live SSE: cancellation returns 'cancelled' and aborts staged SWAN draft");
                }
            }
        } finally {
            SafeDeleteS4Dir(ws);
            SafeDeleteS4Dir(home);
        }
    }
}
