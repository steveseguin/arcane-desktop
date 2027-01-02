using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal enum IkcIssueSeverity
    {
        Info,
        Warn,
        Fail
    }

    internal sealed class IkcReceiptIssue
    {
        internal IkcIssueSeverity Severity { get; set; }
        internal string Code { get; set; } = "";
        internal string Path { get; set; } = "";
        internal string Message { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["severity"] = Severity.ToString().ToLowerInvariant(),
                ["code"] = Code,
                ["path"] = Path,
                ["message"] = Message
            };
        }
    }

    internal sealed class NumericsPolicyDiagnostic
    {
        internal string RuleId { get; set; } = ""; // "NUM001".."NUM006"
        internal string Title { get; set; } = "";
        internal string Status { get; set; } = "pass"; // "pass" | "warn" | "fail"
        internal string Detail { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["rule_id"] = RuleId,
                ["title"] = Title,
                ["status"] = Status,
                ["detail"] = Detail
            };
        }
    }

    internal sealed class IkcNumericsPolicyInput
    {
        internal bool FtzEnabled { get; set; }
        internal bool DazEnabled { get; set; }
        internal bool SubnormalFlushDisclosed { get; set; }

        internal bool Tf32Enabled { get; set; }
        internal bool Tf32Disclosed { get; set; }
        internal bool StrictFailOnUndisclosedTf32 { get; set; }

        internal bool UsesFp8 { get; set; }
        internal string Fp8Format { get; set; } = ""; // "e4m3" | "e5m2" | "fp8"
        internal double? Fp8ScaleFactor { get; set; }
        internal long Fp8OverflowCount { get; set; }

        internal string ComputeDtype { get; set; } = ""; // e.g. "bf16", "fp16", "fp32"
        internal string AccumulatorDtype { get; set; } = ""; // e.g. "fp32", "fp16", "bf16"

        internal long NonFiniteCount { get; set; }
        internal bool HasNan { get; set; }
        internal bool HasInf { get; set; }

        internal double? BoundRatio { get; set; }
        internal double BoundMarginWarnThreshold { get; set; } = IkcReceiptVerifierService.DefaultBoundMarginWarnThreshold;
    }

    internal sealed class NumericsPolicyReport
    {
        internal bool AllPassed { get; set; }
        internal bool HasFailures { get; set; }
        internal bool HasWarnings { get; set; }
        internal NumericsPolicyDiagnostic[] Diagnostics { get; set; } = Array.Empty<NumericsPolicyDiagnostic>();

        internal NumericsPolicyDiagnostic GetDiagnostic(string ruleId)
        {
            if (Diagnostics == null || string.IsNullOrEmpty(ruleId)) return null;
            return Diagnostics.FirstOrDefault(d => d != null && string.Equals(d.RuleId, ruleId, StringComparison.Ordinal));
        }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["all_passed"] = AllPassed,
                ["has_failures"] = HasFailures,
                ["has_warnings"] = HasWarnings,
                ["diagnostics"] = (Diagnostics ?? Array.Empty<NumericsPolicyDiagnostic>())
                    .Select(d => d.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class IkcKernelScanVerificationResult
    {
        internal bool Verified { get; set; }
        internal string Profile { get; set; } = "";
        internal string ReportedStatus { get; set; } = "";
        internal string EffectiveStatus { get; set; } = "fail"; // "pass" | "warn" | "fail"
        internal bool StrictZeroSpill { get; set; }
        internal long VgprSpills { get; set; }
        internal long SgprSpills { get; set; }
        internal long SpillBytes { get; set; }
        internal long ScratchBytes { get; set; }
        internal long DisasmScratchOps { get; set; }
        internal string ManifestSha256 { get; set; }
        internal int KernelCount { get; set; }
        internal IkcReceiptIssue[] Issues { get; set; } = Array.Empty<IkcReceiptIssue>();
        internal NumericsPolicyReport NumericsReport { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }

        internal bool HasIssueCode(string code) =>
            Issues != null && Issues.Any(i => i != null && string.Equals(i.Code, code, StringComparison.Ordinal));

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["verified"] = Verified,
                ["profile"] = Profile,
                ["reported_status"] = ReportedStatus,
                ["effective_status"] = EffectiveStatus,
                ["strict_zero_spill"] = StrictZeroSpill,
                ["vgpr_spills"] = VgprSpills,
                ["sgpr_spills"] = SgprSpills,
                ["spill_bytes"] = SpillBytes,
                ["scratch_bytes"] = ScratchBytes,
                ["disasm_scratch_ops"] = DisasmScratchOps,
                ["manifest_sha256"] = ManifestSha256,
                ["kernel_count"] = KernelCount,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["issues"] = (Issues ?? Array.Empty<IkcReceiptIssue>()).Select(i => i.ToPublicJsonObject()).ToArray(),
                ["numerics"] = NumericsReport?.ToPublicJsonObject()
            };
        }
    }

    internal sealed class IkcCrossVendorVerifyOptions
    {
        internal double MinSqnrDb { get; set; } = IkcReceiptVerifierService.DefaultMinSqnrDb;
        internal IDictionary<string, double> MinSqnrDbByCase { get; set; }
        internal string[] RequiredCases { get; set; }
        internal bool RequireManifestDigest { get; set; } = true;
        internal bool RequireSuiteIdMatch { get; set; } = true;
        internal double BoundMarginWarnThreshold { get; set; } = IkcReceiptVerifierService.DefaultBoundMarginWarnThreshold;
        internal bool StrictFailOnUndisclosedTf32 { get; set; }
    }

    internal sealed class IkcCrossVendorCaseResult
    {
        internal string CaseId { get; set; } = "";
        internal string Vendor { get; set; } = "";
        internal string ReportedStatus { get; set; } = "";
        internal bool Passed { get; set; }
        internal long NonFiniteCount { get; set; }
        internal double SqnrDb { get; set; }
        internal double RequiredMinSqnrDb { get; set; }
        internal double BoundRatio { get; set; }
        internal string CaseSha256 { get; set; }
        internal string[] FailureCodes { get; set; } = Array.Empty<string>();

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["case_id"] = CaseId,
                ["vendor"] = Vendor,
                ["reported_status"] = ReportedStatus,
                ["passed"] = Passed,
                ["nonfinite_count"] = NonFiniteCount,
                ["sqnr_db"] = SqnrDb,
                ["required_min_sqnr_db"] = RequiredMinSqnrDb,
                ["bound_ratio"] = BoundRatio,
                ["case_sha256"] = CaseSha256,
                ["failure_codes"] = FailureCodes ?? Array.Empty<string>()
            };
        }
    }

    internal sealed class IkcCrossVendorVerificationResult
    {
        internal bool Verified { get; set; }
        internal string SuiteId { get; set; } = "";
        internal string ManifestSha256 { get; set; }
        internal int TotalCases { get; set; }
        internal int PassedCases { get; set; }
        internal int FailedCases { get; set; }
        internal string[] MissingRequiredCases { get; set; } = Array.Empty<string>();
        internal double MinSqnrDb { get; set; }
        internal IkcCrossVendorCaseResult[] Cases { get; set; } = Array.Empty<IkcCrossVendorCaseResult>();
        internal NumericsPolicyReport NumericsReport { get; set; }
        internal IkcReceiptIssue[] Issues { get; set; } = Array.Empty<IkcReceiptIssue>();
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }

        internal bool HasIssueCode(string code) =>
            Issues != null && Issues.Any(i => i != null && string.Equals(i.Code, code, StringComparison.Ordinal));

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["verified"] = Verified,
                ["suite_id"] = SuiteId,
                ["manifest_sha256"] = ManifestSha256,
                ["total_cases"] = TotalCases,
                ["passed_cases"] = PassedCases,
                ["failed_cases"] = FailedCases,
                ["missing_required_cases"] = MissingRequiredCases ?? Array.Empty<string>(),
                ["min_sqnr_db"] = MinSqnrDb,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["cases"] = (Cases ?? Array.Empty<IkcCrossVendorCaseResult>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                ["issues"] = (Issues ?? Array.Empty<IkcReceiptIssue>()).Select(i => i.ToPublicJsonObject()).ToArray(),
                ["numerics"] = NumericsReport?.ToPublicJsonObject()
            };
        }
    }

    // Fail-closed C# 7.3 verifier for `ikc.pyz scan --json`, `IKCXV01` cross-vendor golden-vector receipts,
    // and `NUM001`-`NUM006` numerics policy diagnostics. Reuses ToolChoiceValidator.TryParseStrictJson to
    // reject duplicate keys and bare NaN/Infinity/undefined tokens before inspecting any field.
    internal sealed class IkcReceiptVerifierService
    {
        internal const string CrossVendorSuiteId = "IKCXV01";
        internal const double DefaultMinSqnrDb = 20.0;
        internal const double DefaultBoundMarginWarnThreshold = 0.85;
        internal const int MaxKernelsPerScan = 4096;
        internal const int MaxCrossVendorCases = 512;

        internal static readonly string[] SupportedProfiles = {
            "intel-xe", "amd-rocm", "nvidia-cuda", "vulkan", "apple-metal"
        };

        internal static readonly string[] RequiredCrossVendorCases = {
            "strict_fp32_same_vendor",
            "xe2_dpas",
            "rdna4_wmma",
            "cuda_mma_sm75"
        };

        static readonly HashSet<string> SupportedProfileSet =
            new HashSet<string>(SupportedProfiles, StringComparer.Ordinal);

        static readonly HashSet<string> AllowedStatuses =
            new HashSet<string>(StringComparer.Ordinal) { "pass", "warn", "fail" };

        static readonly HashSet<string> LowPrecisionDtypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bf16", "bfloat16", "fp16", "f16", "float16", "half" };

        static readonly HashSet<string> HighPrecisionAccumDtypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fp32", "f32", "float32", "float", "fp64", "f64", "float64", "double" };

        static readonly HashSet<string> Fp8Dtypes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fp8", "fp8_e4m3", "fp8_e5m2", "e4m3", "e4m3fn", "e5m2", "e5m2fnuz", "mxfp8" };

        static readonly Regex Hex64Regex = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static bool IsSha256Hex(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64) return false;
            return Hex64Regex.IsMatch(value);
        }

        internal static bool IsSupportedProfile(string profile)
        {
            return !string.IsNullOrEmpty(profile) && SupportedProfileSet.Contains(profile);
        }

        static void AddIssue(List<IkcReceiptIssue> issues, IkcIssueSeverity severity, string code, string path, string message)
        {
            issues.Add(new IkcReceiptIssue {
                Severity = severity,
                Code = code,
                Path = path ?? "",
                Message = SwanSpeculativeToolGuard.RedactSecrets(message ?? "")
            });
        }

        static bool TryReadStrictInt64(
            IDictionary<string, object> map,
            string key,
            bool required,
            out bool present,
            out long value,
            out string error)
        {
            present = false;
            value = 0;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) {
                if (required) {
                    error = "Missing required integer field '" + key + "'.";
                    return false;
                }
                return true;
            }
            present = true;
            if (raw is int i) {
                if (i < 0) {
                    error = "Field '" + key + "' must be a non-negative integer.";
                    return false;
                }
                value = i;
                return true;
            }
            if (raw is long l) {
                if (l < 0) {
                    error = "Field '" + key + "' must be a non-negative integer.";
                    return false;
                }
                value = l;
                return true;
            }
            if (raw is decimal dec) {
                if (dec < 0m || decimal.Truncate(dec) != dec || dec > long.MaxValue) {
                    error = "Field '" + key + "' must be a non-negative whole integer.";
                    return false;
                }
                value = (long)dec;
                return true;
            }
            if (raw is double d) {
                if (double.IsNaN(d) || double.IsInfinity(d) || d < 0.0 || Math.Floor(d) != d || d >= 9223372036854775808.0) {
                    error = "Field '" + key + "' must be a finite non-negative whole integer.";
                    return false;
                }
                value = (long)d;
                return true;
            }
            error = "Field '" + key + "' must be a non-negative integer.";
            return false;
        }

        static bool TryReadStrictFiniteDouble(
            IDictionary<string, object> map,
            string key,
            bool required,
            out bool present,
            out double value,
            out string error)
        {
            present = false;
            value = 0.0;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) {
                if (required) {
                    error = "Missing required numeric field '" + key + "'.";
                    return false;
                }
                return true;
            }
            present = true;
            double d;
            if (raw is int i) d = i;
            else if (raw is long l) d = l;
            else if (raw is decimal dec) d = (double)dec;
            else if (raw is double dbl) d = dbl;
            else {
                error = "Field '" + key + "' must be a finite number.";
                return false;
            }
            if (double.IsNaN(d) || double.IsInfinity(d)) {
                error = "Field '" + key + "' must be finite (NaN/Infinity forbidden).";
                return false;
            }
            value = d;
            return true;
        }

        static bool TryReadOptionalBool(IDictionary<string, object> map, string key, out bool value, out string error)
        {
            value = false;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) return true;
            if (raw is bool b) {
                value = b;
                return true;
            }
            error = "Field '" + key + "' must be a boolean.";
            return false;
        }

        static bool TryReadOptionalString(IDictionary<string, object> map, string key, out bool present, out string value, out string error)
        {
            present = false;
            value = null;
            error = null;
            object raw;
            if (!map.TryGetValue(key, out raw) || raw == null) return true;
            present = true;
            string s = raw as string;
            if (s == null) {
                error = "Field '" + key + "' must be a string.";
                return false;
            }
            if (s.Any(char.IsControl)) {
                error = "Field '" + key + "' must not contain control characters.";
                return false;
            }
            value = s;
            return true;
        }

        static bool TryParseNumericsInputFromMap(
            IDictionary<string, object> map,
            long overrideNonFiniteCount,
            double? overrideBoundRatio,
            double boundMarginWarnThreshold,
            bool strictFailOnUndisclosedTf32,
            out IkcNumericsPolicyInput input,
            out List<IkcReceiptIssue> issues)
        {
            issues = new List<IkcReceiptIssue>();
            input = new IkcNumericsPolicyInput {
                NonFiniteCount = overrideNonFiniteCount,
                BoundRatio = overrideBoundRatio,
                BoundMarginWarnThreshold = boundMarginWarnThreshold,
                StrictFailOnUndisclosedTf32 = strictFailOnUndisclosedTf32
            };

            IDictionary<string, object> numMap = map;
            object nested;
            if (map.TryGetValue("numerics", out nested) && nested != null) {
                var nm = nested as IDictionary<string, object>;
                if (nm == null) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_numerics_object", "$.numerics", "Field 'numerics' must be a JSON object.");
                    return false;
                }
                numMap = nm;
            }

            string err;
            bool b;
            bool present;
            string s;
            double d;
            long l;

            if (!TryReadOptionalBool(numMap, "ftz_enabled", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.ftz_enabled", err);
            else input.FtzEnabled = b;

            if (!TryReadOptionalBool(numMap, "daz_enabled", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.daz_enabled", err);
            else input.DazEnabled = b;

            if (!TryReadOptionalBool(numMap, "subnormal_flush_disclosed", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.subnormal_flush_disclosed", err);
            else input.SubnormalFlushDisclosed = b;

            if (!TryReadOptionalBool(numMap, "tf32_enabled", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.tf32_enabled", err);
            else input.Tf32Enabled = b;

            if (!TryReadOptionalBool(numMap, "tf32_disclosed", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.tf32_disclosed", err);
            else input.Tf32Disclosed = b;

            if (!TryReadOptionalBool(numMap, "uses_fp8", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.uses_fp8", err);
            else input.UsesFp8 = b;

            if (!TryReadOptionalString(numMap, "fp8_format", out present, out s, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.fp8_format", err);
            else if (present && s.Length > 0) {
                input.Fp8Format = s;
                if (Fp8Dtypes.Contains(s)) input.UsesFp8 = true;
            }

            if (!TryReadStrictFiniteDouble(numMap, "fp8_scale_factor", false, out present, out d, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.fp8_scale_factor", err);
            else if (present) input.Fp8ScaleFactor = d;

            if (!TryReadStrictInt64(numMap, "fp8_overflow_count", false, out present, out l, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.fp8_overflow_count", err);
            else if (present) input.Fp8OverflowCount = l;

            if (!TryReadOptionalString(numMap, "compute_dtype", out present, out s, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.compute_dtype", err);
            else if (present) {
                input.ComputeDtype = s;
                if (Fp8Dtypes.Contains(s)) {
                    input.UsesFp8 = true;
                    if (string.IsNullOrEmpty(input.Fp8Format)) input.Fp8Format = s;
                }
            }

            if (!TryReadOptionalString(numMap, "accumulator_dtype", out present, out s, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.accumulator_dtype", err);
            else if (present) input.AccumulatorDtype = s;

            if (!TryReadStrictInt64(numMap, "nonfinite_count", false, out present, out l, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.nonfinite_count", err);
            else if (present && l > input.NonFiniteCount) input.NonFiniteCount = l;

            if (!TryReadOptionalBool(numMap, "has_nan", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.has_nan", err);
            else input.HasNan = b;

            if (!TryReadOptionalBool(numMap, "has_inf", out b, out err))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.has_inf", err);
            else input.HasInf = b;

            if (!overrideBoundRatio.HasValue) {
                if (!TryReadStrictFiniteDouble(numMap, "bound_ratio", false, out present, out d, out err))
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_field", "$.numerics.bound_ratio", err);
                else if (present) input.BoundRatio = d;
            }

            return issues.Count == 0;
        }

        internal NumericsPolicyReport EvaluateNumericsPolicy(IkcNumericsPolicyInput input)
        {
            var cfg = input ?? new IkcNumericsPolicyInput();
            double warnThresh = cfg.BoundMarginWarnThreshold;
            if (double.IsNaN(warnThresh) || double.IsInfinity(warnThresh) || warnThresh < 0.0 || warnThresh > 1.0)
                warnThresh = DefaultBoundMarginWarnThreshold;

            var diags = new List<NumericsPolicyDiagnostic>(6);

            // NUM001: FTZ/DAZ subnormal flush disclosure
            if (cfg.FtzEnabled || cfg.DazEnabled) {
                string flags = (cfg.FtzEnabled && cfg.DazEnabled) ? "FTZ+DAZ" : (cfg.FtzEnabled ? "FTZ" : "DAZ");
                if (!cfg.SubnormalFlushDisclosed) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM001",
                        Title = "FTZ/DAZ subnormal flush disclosure",
                        Status = "fail",
                        Detail = flags + " subnormal flush is active without explicit disclosure (subnormal_flush_disclosed=false)."
                    });
                } else {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM001",
                        Title = "FTZ/DAZ subnormal flush disclosure",
                        Status = "warn",
                        Detail = flags + " subnormal flush is active and disclosed."
                    });
                }
            } else {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM001",
                    Title = "FTZ/DAZ subnormal flush disclosure",
                    Status = "pass",
                    Detail = "FTZ/DAZ subnormal flush disabled (IEEE-754 subnormals preserved)."
                });
            }

            // NUM002: TF32 silent truncation warning
            if (cfg.Tf32Enabled) {
                if (cfg.StrictFailOnUndisclosedTf32 && !cfg.Tf32Disclosed) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM002",
                        Title = "TF32 silent truncation warning",
                        Status = "fail",
                        Detail = "TF32 tensor-core truncation is enabled without explicit disclosure."
                    });
                } else {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM002",
                        Title = "TF32 silent truncation warning",
                        Status = "warn",
                        Detail = cfg.Tf32Disclosed
                            ? "TF32 truncation (10-bit mantissa) is enabled and explicitly disclosed."
                            : "TF32 silent truncation (10-bit mantissa) is enabled; verify Higham error budget."
                    });
                }
            } else {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM002",
                    Title = "TF32 silent truncation warning",
                    Status = "pass",
                    Detail = "TF32 silent truncation is disabled."
                });
            }

            // NUM003: FP8 E4M3/E5M2 scale/overflow guard
            bool fp8Active = cfg.UsesFp8 || (!string.IsNullOrEmpty(cfg.Fp8Format) && Fp8Dtypes.Contains(cfg.Fp8Format));
            if (fp8Active) {
                string fmt = string.IsNullOrEmpty(cfg.Fp8Format) ? "fp8" : cfg.Fp8Format;
                if (!string.IsNullOrEmpty(cfg.Fp8Format) && !Fp8Dtypes.Contains(cfg.Fp8Format)) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM003",
                        Title = "FP8 E4M3/E5M2 scale/overflow guard",
                        Status = "fail",
                        Detail = "Unsupported FP8 format '" + SwanSpeculativeToolGuard.RedactSecrets(cfg.Fp8Format) + "'."
                    });
                } else if (!cfg.Fp8ScaleFactor.HasValue ||
                           double.IsNaN(cfg.Fp8ScaleFactor.Value) ||
                           double.IsInfinity(cfg.Fp8ScaleFactor.Value) ||
                           cfg.Fp8ScaleFactor.Value <= 0.0) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM003",
                        Title = "FP8 E4M3/E5M2 scale/overflow guard",
                        Status = "fail",
                        Detail = "FP8 (" + fmt + ") requires a strictly positive finite fp8_scale_factor."
                    });
                } else if (cfg.Fp8OverflowCount > 0) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM003",
                        Title = "FP8 E4M3/E5M2 scale/overflow guard",
                        Status = "fail",
                        Detail = string.Format(
                            CultureInfo.InvariantCulture,
                            "FP8 ({0}) detected {1} overflow/saturation event(s) with scale={2:R}.",
                            fmt, cfg.Fp8OverflowCount, cfg.Fp8ScaleFactor.Value)
                    });
                } else {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM003",
                        Title = "FP8 E4M3/E5M2 scale/overflow guard",
                        Status = "pass",
                        Detail = string.Format(
                            CultureInfo.InvariantCulture,
                            "FP8 ({0}) scale={1:R} valid with zero overflow events.",
                            fmt, cfg.Fp8ScaleFactor.Value)
                    });
                }
            } else {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM003",
                    Title = "FP8 E4M3/E5M2 scale/overflow guard",
                    Status = "pass",
                    Detail = "FP8 path inactive; scale/overflow guard satisfied."
                });
            }

            // NUM004: BF16/FP16 accumulator precision floor
            if (!string.IsNullOrEmpty(cfg.ComputeDtype) && LowPrecisionDtypes.Contains(cfg.ComputeDtype)) {
                if (string.IsNullOrEmpty(cfg.AccumulatorDtype) || !HighPrecisionAccumDtypes.Contains(cfg.AccumulatorDtype)) {
                    string gotAcc = string.IsNullOrEmpty(cfg.AccumulatorDtype) ? "<unspecified>" : cfg.AccumulatorDtype;
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM004",
                        Title = "BF16/FP16 accumulator precision floor",
                        Status = "fail",
                        Detail = "Compute dtype '" + cfg.ComputeDtype + "' requires >= FP32 accumulator; got '" +
                            SwanSpeculativeToolGuard.RedactSecrets(gotAcc) + "'."
                    });
                } else {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM004",
                        Title = "BF16/FP16 accumulator precision floor",
                        Status = "pass",
                        Detail = "Compute dtype '" + cfg.ComputeDtype + "' uses compliant '" + cfg.AccumulatorDtype + "' accumulator."
                    });
                }
            } else {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM004",
                    Title = "BF16/FP16 accumulator precision floor",
                    Status = "pass",
                    Detail = string.IsNullOrEmpty(cfg.ComputeDtype)
                        ? "No reduced-precision BF16/FP16 compute dtype declared."
                        : "Compute dtype '" + cfg.ComputeDtype + "' meets accumulator precision floor."
                });
            }

            // NUM005: Non-finite NaN/Inf contamination fail-closed
            if (cfg.NonFiniteCount < 0) {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM005",
                    Title = "Non-finite NaN/Inf contamination guard",
                    Status = "fail",
                    Detail = "Negative nonfinite_count is invalid and fails closed."
                });
            } else if (cfg.NonFiniteCount > 0 || cfg.HasNan || cfg.HasInf) {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM005",
                    Title = "Non-finite NaN/Inf contamination guard",
                    Status = "fail",
                    Detail = string.Format(
                        CultureInfo.InvariantCulture,
                        "Non-finite output detected (nonfinite_count={0}, has_nan={1}, has_inf={2}); rejected fail-closed.",
                        cfg.NonFiniteCount, cfg.HasNan, cfg.HasInf)
                });
            } else {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM005",
                    Title = "Non-finite NaN/Inf contamination guard",
                    Status = "pass",
                    Detail = "Zero NaN/Inf non-finite values detected."
                });
            }

            // NUM006: Cross-vendor Higham bound margin
            if (!cfg.BoundRatio.HasValue) {
                diags.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM006",
                    Title = "Cross-vendor Higham bound margin",
                    Status = "pass",
                    Detail = "No Higham bound_ratio supplied."
                });
            } else {
                double br = cfg.BoundRatio.Value;
                if (double.IsNaN(br) || double.IsInfinity(br) || br < 0.0 || br > 1.0) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM006",
                        Title = "Cross-vendor Higham bound margin",
                        Status = "fail",
                        Detail = string.Format(
                            CultureInfo.InvariantCulture,
                            "Higham bound_ratio={0:R} violates [0.0, 1.0] bound.",
                            br)
                    });
                } else if (br > warnThresh) {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM006",
                        Title = "Cross-vendor Higham bound margin",
                        Status = "warn",
                        Detail = string.Format(
                            CultureInfo.InvariantCulture,
                            "Higham bound_ratio={0:0.####} exceeds margin advisory threshold {1:0.####} (still <= 1.0).",
                            br, warnThresh)
                    });
                } else {
                    diags.Add(new NumericsPolicyDiagnostic {
                        RuleId = "NUM006",
                        Title = "Cross-vendor Higham bound margin",
                        Status = "pass",
                        Detail = string.Format(
                            CultureInfo.InvariantCulture,
                            "Higham bound_ratio={0:0.####} within safe margin (<= {1:0.####}).",
                            br, warnThresh)
                    });
                }
            }

            bool hasFail = diags.Any(d => d.Status == "fail");
            bool hasWarn = diags.Any(d => d.Status == "warn");
            return new NumericsPolicyReport {
                AllPassed = !hasFail && !hasWarn,
                HasFailures = hasFail,
                HasWarnings = hasWarn,
                Diagnostics = diags.ToArray()
            };
        }

        internal NumericsPolicyReport VerifyNumericsPolicyJson(string rawJson, bool strictFailOnUndisclosedTf32 = false)
        {
            object parsed;
            string errCode;
            string errMsg;
            if (!ToolChoiceValidator.TryParseStrictJson(rawJson, out parsed, out errCode, out errMsg)) {
                return new NumericsPolicyReport {
                    AllPassed = false,
                    HasFailures = true,
                    HasWarnings = false,
                    Diagnostics = new[] {
                        new NumericsPolicyDiagnostic {
                            RuleId = "NUM005",
                            Title = "Strict JSON numerics policy validation",
                            Status = "fail",
                            Detail = errCode + ": " + SwanSpeculativeToolGuard.RedactSecrets(errMsg)
                        }
                    }
                };
            }
            var root = parsed as IDictionary<string, object>;
            if (root == null) {
                return new NumericsPolicyReport {
                    AllPassed = false,
                    HasFailures = true,
                    HasWarnings = false,
                    Diagnostics = new[] {
                        new NumericsPolicyDiagnostic {
                            RuleId = "NUM005",
                            Title = "Strict JSON numerics policy validation",
                            Status = "fail",
                            Detail = "Numerics policy payload must be a JSON object."
                        }
                    }
                };
            }

            IkcNumericsPolicyInput input;
            List<IkcReceiptIssue> parseIssues;
            bool ok = TryParseNumericsInputFromMap(
                root,
                overrideNonFiniteCount: 0,
                overrideBoundRatio: null,
                boundMarginWarnThreshold: DefaultBoundMarginWarnThreshold,
                strictFailOnUndisclosedTf32: strictFailOnUndisclosedTf32,
                input: out input,
                issues: out parseIssues);
            NumericsPolicyReport report = EvaluateNumericsPolicy(input);
            if (!ok) {
                var merged = report.Diagnostics.ToList();
                merged.Add(new NumericsPolicyDiagnostic {
                    RuleId = "NUM005",
                    Title = "Strict JSON numerics policy validation",
                    Status = "fail",
                    Detail = string.Join("; ", parseIssues.Select(i => i.Code + ": " + i.Message))
                });
                report.Diagnostics = merged.ToArray();
                report.HasFailures = true;
                report.AllPassed = false;
            }
            return report;
        }

        internal IkcKernelScanVerificationResult VerifyKernelScanReceiptJson(string rawJson, bool strictZeroSpill = true)
        {
            var issues = new List<IkcReceiptIssue>();
            var result = new IkcKernelScanVerificationResult {
                StrictZeroSpill = strictZeroSpill,
                EffectiveStatus = "fail"
            };

            object parsed;
            string errCode;
            string errMsg;
            if (!ToolChoiceValidator.TryParseStrictJson(rawJson, out parsed, out errCode, out errMsg)) {
                AddIssue(issues, IkcIssueSeverity.Fail, errCode ?? "invalid_json", "$", errMsg ?? "Invalid JSON.");
                result.Issues = issues.ToArray();
                result.ErrorCode = errCode ?? "invalid_json";
                result.ErrorMessage = SwanSpeculativeToolGuard.RedactSecrets(errMsg ?? "Invalid JSON.");
                return result;
            }

            var root = parsed as IDictionary<string, object>;
            if (root == null) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_receipt", "$", "IKC scan receipt must be a JSON object.");
                result.Issues = issues.ToArray();
                result.ErrorCode = "invalid_receipt";
                result.ErrorMessage = "IKC scan receipt must be a JSON object.";
                return result;
            }

            bool present;
            string strErr;
            string profile;
            if (!TryReadOptionalString(root, "profile", out present, out profile, out strErr) || !present || string.IsNullOrEmpty(profile)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_profile", "$.profile",
                    strErr ?? "Missing required 'profile' field.");
            } else if (!IsSupportedProfile(profile)) {
                result.Profile = profile;
                AddIssue(issues, IkcIssueSeverity.Fail, "unsupported_profile", "$.profile",
                    "Unsupported IKC profile '" + profile + "'. Expected one of: " + string.Join(", ", SupportedProfiles) + ".");
            } else {
                result.Profile = profile;
            }

            string status;
            if (!TryReadOptionalString(root, "status", out present, out status, out strErr) || !present || string.IsNullOrEmpty(status)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_status", "$.status",
                    strErr ?? "Missing required 'status' field.");
            } else if (!AllowedStatuses.Contains(status)) {
                result.ReportedStatus = status;
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_status", "$.status",
                    "Invalid IKC scan status '" + status + "'; expected 'pass', 'warn', or 'fail'.");
            } else {
                result.ReportedStatus = status;
                if (status == "fail") {
                    AddIssue(issues, IkcIssueSeverity.Fail, "scan_status_fail", "$.status",
                        "IKC static scan reported status='fail'.");
                } else if (status == "warn") {
                    AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                        "scan_status_warn", "$.status",
                        strictZeroSpill
                            ? "IKC static scan reported status='warn', rejected under strict zero-spill policy."
                            : "IKC static scan reported status='warn'.");
                }
            }

            string sha;
            if (!TryReadOptionalString(root, "manifest_sha256", out present, out sha, out strErr)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_manifest_sha256", "$.manifest_sha256", strErr);
            } else if (present) {
                result.ManifestSha256 = sha;
                if (!IsSha256Hex(sha)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_manifest_sha256", "$.manifest_sha256",
                        "manifest_sha256 must be a 64-character hexadecimal SHA-256 digest.");
                }
            }

            long vgpr = 0, sgpr = 0, spillBytes = 0, scratchBytes = 0, disasmScratchOps = 0;
            string numErr;
            if (!TryReadStrictInt64(root, "vgpr_spills", true, out present, out vgpr, out numErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", "$.vgpr_spills", numErr);
            if (!TryReadStrictInt64(root, "sgpr_spills", true, out present, out sgpr, out numErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", "$.sgpr_spills", numErr);
            if (!TryReadStrictInt64(root, "spill_bytes", true, out present, out spillBytes, out numErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", "$.spill_bytes", numErr);
            if (!TryReadStrictInt64(root, "scratch_bytes", true, out present, out scratchBytes, out numErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", "$.scratch_bytes", numErr);
            if (!TryReadStrictInt64(root, "disasm_scratch_ops", true, out present, out disasmScratchOps, out numErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", "$.disasm_scratch_ops", numErr);

            result.VgprSpills = vgpr;
            result.SgprSpills = sgpr;
            result.SpillBytes = spillBytes;
            result.ScratchBytes = scratchBytes;
            result.DisasmScratchOps = disasmScratchOps;

            bool anySpillOrScratch = vgpr > 0 || sgpr > 0 || spillBytes > 0 || scratchBytes > 0 || disasmScratchOps > 0;
            if (vgpr > 0)
                AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                    "vgpr_spill_detected", "$.vgpr_spills", "Detected " + vgpr + " VGPR spill(s).");
            if (sgpr > 0)
                AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                    "sgpr_spill_detected", "$.sgpr_spills", "Detected " + sgpr + " SGPR spill(s).");
            if (spillBytes > 0)
                AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                    "spill_bytes_detected", "$.spill_bytes", "Detected " + spillBytes + " spill byte(s).");
            if (scratchBytes > 0)
                AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                    "scratch_bytes_detected", "$.scratch_bytes", "Detected " + scratchBytes + " scratch byte(s).");
            if (disasmScratchOps > 0)
                AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                    "disasm_scratch_ops_detected", "$.disasm_scratch_ops", "Detected " + disasmScratchOps + " disassembly scratch op(s).");

            if (result.ReportedStatus == "pass" && anySpillOrScratch) {
                AddIssue(issues, IkcIssueSeverity.Fail, "status_metric_mismatch", "$.status",
                    "Receipt claimed status='pass' while reporting non-zero spill/scratch metrics.");
            }

            // Optional per-kernel array check so a passing top-level summary cannot hide a spilling kernel.
            object rawKernels;
            if (root.TryGetValue("kernels", out rawKernels) && rawKernels != null) {
                var kernels = rawKernels as object[];
                if (kernels == null) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_kernels", "$.kernels", "Field 'kernels' must be a JSON array.");
                } else if (kernels.Length > MaxKernelsPerScan) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_kernels", "$.kernels",
                        "Field 'kernels' exceeded limit (" + MaxKernelsPerScan + ").");
                } else {
                    result.KernelCount = kernels.Length;
                    for (int i = 0; i < kernels.Length; i++) {
                        string kPath = "$.kernels[" + i + "]";
                        var kObj = kernels[i] as IDictionary<string, object>;
                        if (kObj == null) {
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_kernel_entry", kPath, "Kernel entry must be a JSON object.");
                            continue;
                        }
                        long kv = 0, ks = 0, ksb = 0, ksc = 0, kds = 0;
                        bool p;
                        string ke;
                        if (!TryReadStrictInt64(kObj, "vgpr_spills", false, out p, out kv, out ke))
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", kPath + ".vgpr_spills", ke);
                        if (!TryReadStrictInt64(kObj, "sgpr_spills", false, out p, out ks, out ke))
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", kPath + ".sgpr_spills", ke);
                        if (!TryReadStrictInt64(kObj, "spill_bytes", false, out p, out ksb, out ke))
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", kPath + ".spill_bytes", ke);
                        if (!TryReadStrictInt64(kObj, "scratch_bytes", false, out p, out ksc, out ke))
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", kPath + ".scratch_bytes", ke);
                        if (!TryReadStrictInt64(kObj, "disasm_scratch_ops", false, out p, out kds, out ke))
                            AddIssue(issues, IkcIssueSeverity.Fail, "invalid_metric", kPath + ".disasm_scratch_ops", ke);

                        if (kv > 0 || ks > 0 || ksb > 0 || ksc > 0 || kds > 0) {
                            AddIssue(issues, strictZeroSpill ? IkcIssueSeverity.Fail : IkcIssueSeverity.Warn,
                                "kernel_spill_detected", kPath,
                                "Kernel entry reported non-zero spill/scratch count.");
                        }
                    }
                }
            }

            // Optional numerics policy evaluation
            if (root.ContainsKey("numerics")) {
                IkcNumericsPolicyInput numInput;
                List<IkcReceiptIssue> numIssues;
                TryParseNumericsInputFromMap(root, 0, null, DefaultBoundMarginWarnThreshold, false, out numInput, out numIssues);
                issues.AddRange(numIssues);
                result.NumericsReport = EvaluateNumericsPolicy(numInput);
                foreach (var diag in result.NumericsReport.Diagnostics) {
                    if (diag.Status == "fail")
                        AddIssue(issues, IkcIssueSeverity.Fail, diag.RuleId, "$.numerics." + diag.RuleId, diag.Detail);
                    else if (diag.Status == "warn")
                        AddIssue(issues, IkcIssueSeverity.Warn, diag.RuleId, "$.numerics." + diag.RuleId, diag.Detail);
                }
            }

            bool hasFail = issues.Any(i => i.Severity == IkcIssueSeverity.Fail);
            bool hasWarn = issues.Any(i => i.Severity == IkcIssueSeverity.Warn);
            result.Issues = issues.ToArray();
            if (hasFail) {
                result.Verified = false;
                result.EffectiveStatus = "fail";
                var firstFail = issues.First(i => i.Severity == IkcIssueSeverity.Fail);
                result.ErrorCode = firstFail.Code;
                result.ErrorMessage = firstFail.Message;
            } else if (hasWarn) {
                result.Verified = !strictZeroSpill;
                result.EffectiveStatus = "warn";
                var firstWarn = issues.First(i => i.Severity == IkcIssueSeverity.Warn);
                result.ErrorCode = result.Verified ? null : firstWarn.Code;
                result.ErrorMessage = result.Verified ? null : firstWarn.Message;
            } else {
                result.Verified = true;
                result.EffectiveStatus = "pass";
            }

            return result;
        }

        internal IkcCrossVendorVerificationResult VerifyCrossVendorReceiptJson(
            string rawJson,
            double minSqnrDb = DefaultMinSqnrDb,
            IkcCrossVendorVerifyOptions options = null)
        {
            var opts = options ?? new IkcCrossVendorVerifyOptions { MinSqnrDb = minSqnrDb };
            double baseMinSqnr = double.IsNaN(opts.MinSqnrDb) || double.IsInfinity(opts.MinSqnrDb)
                ? DefaultMinSqnrDb
                : opts.MinSqnrDb;
            if (options == null) baseMinSqnr = minSqnrDb;

            string[] requiredCases = (opts.RequiredCases != null && opts.RequiredCases.Length > 0)
                ? opts.RequiredCases
                : RequiredCrossVendorCases;

            var issues = new List<IkcReceiptIssue>();
            var result = new IkcCrossVendorVerificationResult {
                MinSqnrDb = baseMinSqnr
            };

            object parsed;
            string errCode;
            string errMsg;
            if (!ToolChoiceValidator.TryParseStrictJson(rawJson, out parsed, out errCode, out errMsg)) {
                AddIssue(issues, IkcIssueSeverity.Fail, errCode ?? "invalid_json", "$", errMsg ?? "Invalid JSON.");
                result.Issues = issues.ToArray();
                result.ErrorCode = errCode ?? "invalid_json";
                result.ErrorMessage = SwanSpeculativeToolGuard.RedactSecrets(errMsg ?? "Invalid JSON.");
                return result;
            }

            var root = parsed as IDictionary<string, object>;
            if (root == null) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_receipt", "$", "IKCXV01 receipt must be a JSON object.");
                result.Issues = issues.ToArray();
                result.ErrorCode = "invalid_receipt";
                result.ErrorMessage = "IKCXV01 receipt must be a JSON object.";
                return result;
            }

            // Suite identifier validation ("suite_id", "schema", or "receipt_id")
            bool hasSuite = false;
            string suiteId = null;
            string strErr;
            if (root.ContainsKey("suite_id")) {
                if (!TryReadOptionalString(root, "suite_id", out hasSuite, out suiteId, out strErr))
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_suite_id", "$.suite_id", strErr);
            } else if (root.ContainsKey("schema")) {
                if (!TryReadOptionalString(root, "schema", out hasSuite, out suiteId, out strErr))
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_suite_id", "$.schema", strErr);
            } else if (root.ContainsKey("receipt_id")) {
                if (!TryReadOptionalString(root, "receipt_id", out hasSuite, out suiteId, out strErr))
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_suite_id", "$.receipt_id", strErr);
            }

            result.SuiteId = suiteId ?? "";
            if (opts.RequireSuiteIdMatch) {
                if (!hasSuite || !string.Equals(suiteId, CrossVendorSuiteId, StringComparison.Ordinal)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_suite_id", "$.suite_id",
                        "Expected suite_id/schema '" + CrossVendorSuiteId + "', got '" + (suiteId ?? "<missing>") + "'.");
                }
            } else if (hasSuite && !string.Equals(suiteId, CrossVendorSuiteId, StringComparison.Ordinal)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_suite_id", "$.suite_id",
                    "Unexpected suite_id/schema '" + suiteId + "'.");
            }

            // Manifest SHA-256 validation
            bool hasSha;
            string manifestSha;
            if (!TryReadOptionalString(root, "manifest_sha256", out hasSha, out manifestSha, out strErr)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_manifest_sha256", "$.manifest_sha256", strErr);
            } else if (!hasSha || string.IsNullOrEmpty(manifestSha)) {
                if (opts.RequireManifestDigest) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "missing_manifest_sha256", "$.manifest_sha256",
                        "Missing required 64-hex 'manifest_sha256' digest.");
                }
            } else {
                result.ManifestSha256 = manifestSha;
                if (!IsSha256Hex(manifestSha)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_manifest_sha256", "$.manifest_sha256",
                        "manifest_sha256 must be a 64-character hexadecimal SHA-256 digest.");
                }
            }

            // Cases validation
            object rawCases;
            if (!root.TryGetValue("cases", out rawCases) || !(rawCases is object[] caseArray)) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_cases", "$.cases",
                    "Field 'cases' must be a JSON array of IKCXV01 case results.");
                result.Issues = issues.ToArray();
                result.MissingRequiredCases = requiredCases.ToArray();
                var firstFail = issues.First(i => i.Severity == IkcIssueSeverity.Fail);
                result.ErrorCode = firstFail.Code;
                result.ErrorMessage = firstFail.Message;
                return result;
            }
            if (caseArray.Length == 0) {
                AddIssue(issues, IkcIssueSeverity.Fail, "empty_cases", "$.cases", "IKCXV01 receipt contains zero cases.");
            }
            if (caseArray.Length > MaxCrossVendorCases) {
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_cases", "$.cases",
                    "Field 'cases' exceeded maximum allowed count (" + MaxCrossVendorCases + ").");
            }

            var seenCaseIds = new HashSet<string>(StringComparer.Ordinal);
            var caseResults = new List<IkcCrossVendorCaseResult>(caseArray.Length);
            long totalNonFinite = 0;
            double? maxBoundRatio = null;

            for (int i = 0; i < caseArray.Length && i < MaxCrossVendorCases; i++) {
                string cPath = "$.cases[" + i + "]";
                var cObj = caseArray[i] as IDictionary<string, object>;
                if (cObj == null) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_case_entry", cPath, "Case entry must be a JSON object.");
                    continue;
                }

                var failCodes = new List<string>();
                bool hasId = false;
                string caseId = null;
                if (cObj.ContainsKey("case_id")) {
                    if (!TryReadOptionalString(cObj, "case_id", out hasId, out caseId, out strErr))
                        failCodes.Add("invalid_case_id");
                } else if (cObj.ContainsKey("id")) {
                    if (!TryReadOptionalString(cObj, "id", out hasId, out caseId, out strErr))
                        failCodes.Add("invalid_case_id");
                }
                if (!hasId || string.IsNullOrWhiteSpace(caseId)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_case_id", cPath + ".case_id",
                        strErr ?? "Missing required 'case_id' field.");
                    failCodes.Add("invalid_case_id");
                    caseId = "<invalid-" + i + ">";
                } else if (!seenCaseIds.Add(caseId)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "duplicate_case_id", cPath + ".case_id",
                        "Duplicate IKCXV01 case_id '" + caseId + "'.");
                    failCodes.Add("duplicate_case_id");
                }

                bool hasVendor;
                string vendor;
                TryReadOptionalString(cObj, "vendor", out hasVendor, out vendor, out strErr);

                bool hasStatus = false;
                string caseStatus = null;
                if (cObj.ContainsKey("status")) {
                    if (!TryReadOptionalString(cObj, "status", out hasStatus, out caseStatus, out strErr))
                        failCodes.Add("invalid_case_status");
                } else if (cObj.ContainsKey("verdict")) {
                    if (!TryReadOptionalString(cObj, "verdict", out hasStatus, out caseStatus, out strErr))
                        failCodes.Add("invalid_case_status");
                }
                if (!hasStatus || !string.Equals(caseStatus, "pass", StringComparison.Ordinal)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "case_failed", cPath + ".status",
                        "Case '" + caseId + "' reported non-pass status '" + (caseStatus ?? "<missing>") + "'.");
                    failCodes.Add("case_failed");
                }

                long nonFinite = 0;
                bool presentNf;
                string nfErr;
                if (!TryReadStrictInt64(cObj, "nonfinite_count", true, out presentNf, out nonFinite, out nfErr)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "NUM005", cPath + ".nonfinite_count", nfErr);
                    failCodes.Add("NUM005");
                } else if (nonFinite > 0) {
                    totalNonFinite += nonFinite;
                    AddIssue(issues, IkcIssueSeverity.Fail, "NUM005", cPath + ".nonfinite_count",
                        "Case '" + caseId + "' reported " + nonFinite + " non-finite value(s) (NUM005 fail-closed).");
                    failCodes.Add("NUM005");
                }

                double reqMinSqnr = baseMinSqnr;
                double overrideSqnr;
                if (opts.MinSqnrDbByCase != null && opts.MinSqnrDbByCase.TryGetValue(caseId, out overrideSqnr) &&
                    !double.IsNaN(overrideSqnr) && !double.IsInfinity(overrideSqnr)) {
                    reqMinSqnr = overrideSqnr;
                }

                double sqnrDb = 0.0;
                bool presentSqnr;
                string sqnrErr;
                if (!TryReadStrictFiniteDouble(cObj, "sqnr_db", true, out presentSqnr, out sqnrDb, out sqnrErr)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "invalid_sqnr_db", cPath + ".sqnr_db", sqnrErr);
                    failCodes.Add("invalid_sqnr_db");
                } else if (sqnrDb < reqMinSqnr) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "sqnr_below_floor", cPath + ".sqnr_db",
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Case '{0}' sqnr_db={1:0.###} is below minimum {2:0.###} dB.",
                            caseId, sqnrDb, reqMinSqnr));
                    failCodes.Add("sqnr_below_floor");
                }

                double boundRatio = 0.0;
                bool presentBr;
                string brErr;
                if (!TryReadStrictFiniteDouble(cObj, "bound_ratio", true, out presentBr, out boundRatio, out brErr)) {
                    AddIssue(issues, IkcIssueSeverity.Fail, "NUM006", cPath + ".bound_ratio", brErr);
                    failCodes.Add("NUM006");
                } else {
                    if (!maxBoundRatio.HasValue || boundRatio > maxBoundRatio.Value)
                        maxBoundRatio = boundRatio;
                    if (boundRatio < 0.0 || boundRatio > 1.0) {
                        AddIssue(issues, IkcIssueSeverity.Fail, "NUM006", cPath + ".bound_ratio",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Case '{0}' bound_ratio={1:R} violates [0.0, 1.0] Higham bound (NUM006).",
                                caseId, boundRatio));
                        failCodes.Add("NUM006");
                    } else if (boundRatio > opts.BoundMarginWarnThreshold) {
                        AddIssue(issues, IkcIssueSeverity.Warn, "NUM006_MARGIN", cPath + ".bound_ratio",
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Case '{0}' bound_ratio={1:0.####} is near the 1.0 Higham bound limit.",
                                caseId, boundRatio));
                    }
                }

                bool hasCaseSha;
                string caseSha = null;
                if (cObj.ContainsKey("case_sha256") || cObj.ContainsKey("sha256")) {
                    string shaKey = cObj.ContainsKey("case_sha256") ? "case_sha256" : "sha256";
                    if (!TryReadOptionalString(cObj, shaKey, out hasCaseSha, out caseSha, out strErr)) {
                        AddIssue(issues, IkcIssueSeverity.Fail, "invalid_case_sha256", cPath + "." + shaKey, strErr);
                        failCodes.Add("invalid_case_sha256");
                    } else if (hasCaseSha && !IsSha256Hex(caseSha)) {
                        AddIssue(issues, IkcIssueSeverity.Fail, "invalid_case_sha256", cPath + "." + shaKey,
                            "Case '" + caseId + "' sha256 must be 64 hexadecimal characters.");
                        failCodes.Add("invalid_case_sha256");
                    }
                }

                bool passed = failCodes.Count == 0;
                caseResults.Add(new IkcCrossVendorCaseResult {
                    CaseId = caseId,
                    Vendor = vendor ?? "",
                    ReportedStatus = caseStatus ?? "",
                    Passed = passed,
                    NonFiniteCount = nonFinite,
                    SqnrDb = sqnrDb,
                    RequiredMinSqnrDb = reqMinSqnr,
                    BoundRatio = boundRatio,
                    CaseSha256 = caseSha,
                    FailureCodes = failCodes.ToArray()
                });
            }

            // Verify all required IKCXV01 cases are present
            var missing = new List<string>();
            for (int i = 0; i < requiredCases.Length; i++) {
                string reqId = requiredCases[i];
                if (string.IsNullOrEmpty(reqId)) continue;
                if (!seenCaseIds.Contains(reqId)) {
                    missing.Add(reqId);
                    AddIssue(issues, IkcIssueSeverity.Fail, "missing_required_case", "$.cases",
                        "Missing required IKCXV01 case '" + reqId + "'.");
                }
            }

            result.Cases = caseResults.ToArray();
            result.TotalCases = caseResults.Count;
            result.PassedCases = caseResults.Count(c => c.Passed);
            result.FailedCases = caseResults.Count(c => !c.Passed);
            result.MissingRequiredCases = missing.ToArray();

            // Optional summary count consistency check
            bool presentCount;
            long reportedTotal, reportedPassed;
            string countErr;
            if (!TryReadStrictInt64(root, "total_count", false, out presentCount, out reportedTotal, out countErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_summary_count", "$.total_count", countErr);
            else if (presentCount && reportedTotal != result.TotalCases)
                AddIssue(issues, IkcIssueSeverity.Fail, "summary_count_mismatch", "$.total_count",
                    "Reported total_count=" + reportedTotal + " does not match cases.Length=" + result.TotalCases + ".");

            if (!TryReadStrictInt64(root, "passed_count", false, out presentCount, out reportedPassed, out countErr))
                AddIssue(issues, IkcIssueSeverity.Fail, "invalid_summary_count", "$.passed_count", countErr);
            else if (presentCount && reportedPassed != result.PassedCases)
                AddIssue(issues, IkcIssueSeverity.Fail, "summary_count_mismatch", "$.passed_count",
                    "Reported passed_count=" + reportedPassed + " does not match actual passed count=" + result.PassedCases + ".");

            // NUM001-NUM006 evaluation across the cross-vendor receipt
            IkcNumericsPolicyInput numInput;
            List<IkcReceiptIssue> numIssues;
            TryParseNumericsInputFromMap(
                root,
                overrideNonFiniteCount: totalNonFinite,
                overrideBoundRatio: maxBoundRatio,
                boundMarginWarnThreshold: opts.BoundMarginWarnThreshold,
                strictFailOnUndisclosedTf32: opts.StrictFailOnUndisclosedTf32,
                input: out numInput,
                issues: out numIssues);
            issues.AddRange(numIssues);
            result.NumericsReport = EvaluateNumericsPolicy(numInput);
            foreach (var diag in result.NumericsReport.Diagnostics) {
                if (diag.Status == "fail" && !issues.Any(i => i.Severity == IkcIssueSeverity.Fail && i.Code == diag.RuleId))
                    AddIssue(issues, IkcIssueSeverity.Fail, diag.RuleId, "$.numerics." + diag.RuleId, diag.Detail);
                else if (diag.Status == "warn" && !issues.Any(i => i.Code == diag.RuleId))
                    AddIssue(issues, IkcIssueSeverity.Warn, diag.RuleId, "$.numerics." + diag.RuleId, diag.Detail);
            }

            bool hasFail = issues.Any(i => i.Severity == IkcIssueSeverity.Fail);
            result.Issues = issues.ToArray();
            result.Verified = !hasFail;
            if (hasFail) {
                var firstFail = issues.First(i => i.Severity == IkcIssueSeverity.Fail);
                result.ErrorCode = firstFail.Code;
                result.ErrorMessage = firstFail.Message;
            }
            return result;
        }
    }
}
