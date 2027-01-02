using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    /// <summary>
    /// Pure C# 7.3 / .NET Framework 4.x port of K13 Launch-Budget SARIF gate (LCH001-LCH006),
    /// FP64-accumulated streaming KL-divergence gate (KLG001-KLG005), and community contrib-kit
    /// validator with Intel Support KB 000103639 8086:e222 Arc Pro B65 vs B65 Super disambiguation
    /// and zero-PII/zero-secret scanning (CTR001-CTR004).
    /// </summary>
    internal static class K13Constants
    {
        internal const string SarifSchemaUrl = "https://json.schemastore.org/sarif-2.1.0.json";
        internal const string SarifVersion = "2.1.0";
        internal const string LaunchBudgetToolName = "k13_launch_budget";
        internal const string KlGateToolName = "k13_kl_gate";
        internal const string ContribRolloutToolName = "k13_contrib_rollout";
        internal const string ToolVersion = "1.0.0";
        internal const string LaunchManifestSchemaVersion = "arcane.launch_budget.v1";
        internal const string ContribTemplateSchemaVersion = "arcane.contrib_kit.v1";
        internal const string IntelKbB65Super = "000103639";

        internal const double DefaultK13MaxKl = 0.015;
        internal const double DefaultGate3MaxKl = 2.0e-3;
        internal const double DefaultGate3MinTop1 = 0.985;
        internal const double DefaultGate3MaxRelPplPct = 0.5;
        internal const double ProbSumTol = 1e-9;
        internal const double NegKlAnomalyTol = -1e-12;
        internal const double LaunchEps = 1e-9;

        internal static readonly string[] BucketKeyFields = {
            "model", "quant", "hardware", "ctx_bucket", "temp_mode",
            "drafter_class", "precision_mode", "kv_dtype", "scope"
        };

        internal static readonly HashSet<string> AllowedTempModes =
            new HashSet<string>(StringComparer.Ordinal) { "T=0", "T>0" };
        internal static readonly HashSet<string> AllowedPrecisionModes =
            new HashSet<string>(StringComparer.Ordinal) { "lossless", "balanced", "speed", "bit_exact_fixed" };
        internal static readonly HashSet<string> AllowedKvDtypes =
            new HashSet<string>(StringComparer.Ordinal) { "fp16", "bf16", "q8_0", "int8", "k8v4", "int4", "fp4", "int4_kvqsa", "n/a" };
        internal static readonly HashSet<string> LossyKvDtypes =
            new HashSet<string>(StringComparer.Ordinal) { "q8_0", "int8", "k8v4", "int4", "fp4", "int4_kvqsa" };
        internal static readonly HashSet<string> AllowedSiliconKinds =
            new HashSet<string>(StringComparer.Ordinal) { "native", "vram_cap_sim", "na_unverified" };
        internal static readonly HashSet<string> AllowedBaselineStatuses =
            new HashSet<string>(StringComparer.Ordinal) { "active", "N/A" };
        internal static readonly HashSet<string> AllowedCacheModes =
            new HashSet<string>(StringComparer.Ordinal) { "fresh", "cached", "adaptive", "slice_cache", "n/a" };
        internal static readonly HashSet<string> AllowedEventPhases =
            new HashSet<string>(StringComparer.Ordinal) { "decode", "prefill", "vit", "other" };

        internal static readonly HashSet<string> KernelLaunchApis = new HashSet<string>(StringComparer.Ordinal) {
            "zeCommandListAppendLaunchKernel",
            "zeCommandListAppendLaunchCooperativeKernel",
            "zeCommandListAppendLaunchKernelIndirect",
            "zeCommandListAppendLaunchKernelWithArguments",
            "zeCommandListAppendLaunchKernelWithParameters",
            "sycl_kernel_launch",
            "kernel_launch",
            "cudaLaunchKernel",
            "hipModuleLaunchKernel",
            "clEnqueueNDRangeKernel",
            "vkCmdDispatch"
        };

        internal static readonly HashSet<string> BatchSubmitApis = new HashSet<string>(StringComparer.Ordinal) {
            "zeCommandListImmediateAppendCommandListsExp"
        };

        internal static readonly HashSet<string> HotSyncApis = new HashSet<string>(StringComparer.Ordinal) {
            "zeEventHostSynchronize",
            "zeCommandQueueSynchronize",
            "zeFenceHostSynchronize",
            "zeContextSystemBarrier",
            "clFinish",
            "cudaDeviceSynchronize",
            "hipDeviceSynchronize"
        };

        internal static bool IsFiniteDouble(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
    }

    internal sealed class K13RuleMeta
    {
        internal string Id { get; set; } = "";
        internal string Name { get; set; } = "";
        internal string ShortDescription { get; set; } = "";
        internal string HelpUri { get; set; } = "";
        internal string DefaultLevel { get; set; } = "error";
    }

    internal sealed class K13Finding
    {
        internal string RuleId { get; set; } = "";
        internal string Message { get; set; } = "";
        internal string FilePath { get; set; } = "";
        internal int Line { get; set; } = 1;
        internal string Level { get; set; } = "error";
    }

    internal static class K13SarifBuilder
    {
        internal static Dictionary<string, object> BuildDocument(
            string toolName,
            string toolVersion,
            K13RuleMeta[] rules,
            IEnumerable<K13Finding> findings)
        {
            var rulesList = new List<object>();
            if (rules != null) {
                for (int i = 0; i < rules.Length; i++) {
                    var r = rules[i];
                    rulesList.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["id"] = r.Id,
                        ["name"] = r.Name,
                        ["shortDescription"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["text"] = r.ShortDescription },
                        ["helpUri"] = r.HelpUri,
                        ["defaultConfiguration"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["level"] = r.DefaultLevel }
                    });
                }
            }

            var results = new List<object>();
            if (findings != null) {
                foreach (var f in findings) {
                    results.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["ruleId"] = f.RuleId,
                        ["level"] = f.Level,
                        ["message"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["text"] = f.Message },
                        ["locations"] = new object[] {
                            new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["physicalLocation"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                    ["artifactLocation"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["uri"] = f.FilePath ?? "" },
                                    ["region"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["startLine"] = Math.Max(1, f.Line) }
                                }
                            }
                        }
                    });
                }
            }

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["$schema"] = K13Constants.SarifSchemaUrl,
                ["version"] = K13Constants.SarifVersion,
                ["runs"] = new object[] {
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["tool"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["driver"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["name"] = toolName,
                                ["version"] = toolVersion,
                                ["informationUri"] = "https://github.com/steveseguin/b70-optimization-lab",
                                ["rules"] = rulesList
                            }
                        },
                        ["results"] = results
                    }
                }
            };
        }

        internal static string BuildJson(
            string toolName,
            string toolVersion,
            K13RuleMeta[] rules,
            IEnumerable<K13Finding> findings)
        {
            return M7MiniJson.SerializeCanonical(BuildDocument(toolName, toolVersion, rules, findings));
        }
    }

    // Strict RFC 8259 JSON parser rejecting duplicate keys and NaN/Infinity literals.
    internal static class K13StrictJsonParser
    {
        internal sealed class StrictJsonException : Exception
        {
            internal int Line { get; }
            internal StrictJsonException(string message, int line = 1) : base(message) { Line = Math.Max(1, line); }
        }

        internal static object Parse(string rawText, int maxDepth = 32)
        {
            if (rawText == null)
                throw new StrictJsonException("JSON input is null.", 1);
            var parser = new Parser(rawText, maxDepth);
            parser.SkipWs();
            if (parser.AtEnd)
                throw new StrictJsonException("JSON input is empty.", parser.Line);
            object val = parser.ParseValue(0);
            parser.SkipWs();
            if (!parser.AtEnd)
                throw new StrictJsonException("Unexpected trailing content in JSON.", parser.Line);
            return val;
        }

        sealed class Parser
        {
            readonly string s;
            readonly int maxDepth;
            int pos;
            internal int Line { get; private set; } = 1;
            internal bool AtEnd => pos >= s.Length;

            internal Parser(string s, int maxDepth)
            {
                this.s = s;
                this.maxDepth = Math.Max(2, maxDepth);
            }

            internal void SkipWs()
            {
                while (pos < s.Length) {
                    char c = s[pos];
                    if (c == '\n') { Line++; pos++; }
                    else if (c == ' ' || c == '\t' || c == '\r') { pos++; }
                    else break;
                }
            }

            internal object ParseValue(int depth)
            {
                if (depth > maxDepth)
                    throw new StrictJsonException("JSON nesting exceeded maximum depth.", Line);
                SkipWs();
                if (AtEnd)
                    throw new StrictJsonException("Unexpected end of JSON.", Line);

                char c = s[pos];
                if (c == '{') return ParseObject(depth + 1);
                if (c == '[') return ParseArray(depth + 1);
                if (c == '"') return ParseString();
                if (MatchLiteral("true")) return true;
                if (MatchLiteral("false")) return false;
                if (MatchLiteral("null")) return null;
                if (MatchLiteral("NaN"))
                    throw new StrictJsonException("Non-finite JSON constant rejected: NaN", Line);
                if (MatchLiteral("Infinity"))
                    throw new StrictJsonException("Non-finite JSON constant rejected: Infinity", Line);
                if (MatchLiteral("-Infinity"))
                    throw new StrictJsonException("Non-finite JSON constant rejected: -Infinity", Line);
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                throw new StrictJsonException("Unexpected token starting with '" + c + "'.", Line);
            }

            bool MatchLiteral(string lit)
            {
                if (pos + lit.Length > s.Length) return false;
                for (int i = 0; i < lit.Length; i++) {
                    if (s[pos + i] != lit[i]) return false;
                }
                if (pos + lit.Length < s.Length) {
                    char next = s[pos + lit.Length];
                    if (char.IsLetterOrDigit(next) || next == '_') return false;
                }
                pos += lit.Length;
                return true;
            }

            Dictionary<string, object> ParseObject(int depth)
            {
                if (depth > maxDepth)
                    throw new StrictJsonException("JSON object nesting exceeded maximum depth.", Line);
                pos++; // '{'
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs();
                if (!AtEnd && s[pos] == '}') { pos++; return dict; }
                while (true) {
                    SkipWs();
                    if (AtEnd || s[pos] != '"')
                        throw new StrictJsonException("Expected string key in JSON object.", Line);
                    int keyLine = Line;
                    string key = ParseString();
                    if (dict.ContainsKey(key))
                        throw new StrictJsonException("Duplicate JSON object key rejected: '" + key + "'", keyLine);
                    SkipWs();
                    if (AtEnd || s[pos] != ':')
                        throw new StrictJsonException("Expected ':' after object key.", Line);
                    pos++;
                    object val = ParseValue(depth);
                    dict[key] = val;
                    SkipWs();
                    if (AtEnd) throw new StrictJsonException("Unterminated JSON object.", Line);
                    if (s[pos] == '}') { pos++; return dict; }
                    if (s[pos] != ',') throw new StrictJsonException("Expected ',' or '}' in JSON object.", Line);
                    pos++;
                }
            }

            List<object> ParseArray(int depth)
            {
                if (depth > maxDepth)
                    throw new StrictJsonException("JSON array nesting exceeded maximum depth.", Line);
                pos++; // '['
                var list = new List<object>();
                SkipWs();
                if (!AtEnd && s[pos] == ']') { pos++; return list; }
                while (true) {
                    list.Add(ParseValue(depth));
                    SkipWs();
                    if (AtEnd) throw new StrictJsonException("Unterminated JSON array.", Line);
                    if (s[pos] == ']') { pos++; return list; }
                    if (s[pos] != ',') throw new StrictJsonException("Expected ',' or ']' in JSON array.", Line);
                    pos++;
                }
            }

            string ParseString()
            {
                int startLine = Line;
                pos++; // '"'
                var sb = new StringBuilder();
                while (!AtEnd) {
                    char c = s[pos++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20)
                        throw new StrictJsonException("Unescaped control character in JSON string.", Line);
                    if (c == '\\') {
                        if (AtEnd) throw new StrictJsonException("Unterminated escape in JSON string.", Line);
                        char esc = s[pos++];
                        switch (esc) {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (pos + 4 > s.Length) throw new StrictJsonException("Invalid unicode escape.", Line);
                                int code;
                                if (!int.TryParse(s.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    throw new StrictJsonException("Invalid unicode hex escape.", Line);
                                sb.Append((char)code);
                                pos += 4;
                                break;
                            default:
                                throw new StrictJsonException("Invalid JSON escape '\\" + esc + "'.", Line);
                        }
                    } else {
                        sb.Append(c);
                    }
                }
                throw new StrictJsonException("Unterminated JSON string.", startLine);
            }

            object ParseNumber()
            {
                int start = pos;
                bool isFloat = false;
                if (s[pos] == '-') pos++;
                if (AtEnd || s[pos] < '0' || s[pos] > '9')
                    throw new StrictJsonException("Invalid JSON number.", Line);
                if (s[pos] == '0') pos++;
                else { while (!AtEnd && s[pos] >= '0' && s[pos] <= '9') pos++; }
                if (!AtEnd && s[pos] == '.') {
                    isFloat = true;
                    pos++;
                    if (AtEnd || s[pos] < '0' || s[pos] > '9')
                        throw new StrictJsonException("Invalid fractional part in JSON number.", Line);
                    while (!AtEnd && s[pos] >= '0' && s[pos] <= '9') pos++;
                }
                if (!AtEnd && (s[pos] == 'e' || s[pos] == 'E')) {
                    isFloat = true;
                    pos++;
                    if (!AtEnd && (s[pos] == '+' || s[pos] == '-')) pos++;
                    if (AtEnd || s[pos] < '0' || s[pos] > '9')
                        throw new StrictJsonException("Invalid exponent in JSON number.", Line);
                    while (!AtEnd && s[pos] >= '0' && s[pos] <= '9') pos++;
                }
                string token = s.Substring(start, pos - start);
                if (!isFloat) {
                    long lv;
                    if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out lv))
                        return lv;
                }
                double dv;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out dv) ||
                    !K13Constants.IsFiniteDouble(dv))
                    throw new StrictJsonException("Non-finite JSON number rejected: " + token, Line);
                return dv;
            }
        }
    }

    // =========================================================================
    // Part 2A — K13 Launch-Budget 9-Tuple SARIF LCH001-LCH006 Evaluator
    // =========================================================================

    internal sealed class K13LaunchReceipt
    {
        internal Dictionary<string, string> Bucket { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal string SiliconKind { get; set; } = "";
        internal double? DecodeLaunchesPerTok { get; set; }
        internal double? PrefillLaunchesPerTok { get; set; }
        internal double? VitLaunchesPerFrame { get; set; }
        internal double? HostSyncCallsPerTok { get; set; }
        internal double? BatchSubmitsPerTok { get; set; }
        internal long? DecodeTokens { get; set; }
        internal long? PrefillTokens { get; set; }
        internal long? VitFrames { get; set; }
        internal long? GpuFaultDelta { get; set; }
        internal long? DeviceLostEvents { get; set; }
        internal bool? GpuGuardTimedOut { get; set; }
        internal string SourcePath { get; set; } = "";
        internal int SourceLine { get; set; } = 1;
        internal string ReceiptId { get; set; } = "";
        internal int RawTraceEvents { get; set; }

        internal string GetBucketTupleKey()
        {
            var parts = new string[K13Constants.BucketKeyFields.Length];
            for (int i = 0; i < parts.Length; i++) {
                string val;
                parts[i] = Bucket != null && Bucket.TryGetValue(K13Constants.BucketKeyFields[i], out val) ? val : "";
            }
            return string.Join("\0", parts);
        }
    }

    internal sealed class K13BaselineEntry
    {
        internal Dictionary<string, string> Bucket { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal string SiliconKind { get; set; } = "";
        internal string Status { get; set; } = "active";
        internal double? DecodeLaunchesPerTokBudget { get; set; }
        internal double? PrefillLaunchesPerTokBudget { get; set; }
        internal double? VitLaunchesPerFrameBudget { get; set; }
        internal double? HostSyncCallsPerTokBudget { get; set; }
        internal string SourcePath { get; set; } = "";
        internal int SourceLine { get; set; } = 1;
        internal string Notes { get; set; } = "";

        internal string GetBucketTupleKey()
        {
            var parts = new string[K13Constants.BucketKeyFields.Length];
            for (int i = 0; i < parts.Length; i++) {
                string val;
                parts[i] = Bucket != null && Bucket.TryGetValue(K13Constants.BucketKeyFields[i], out val) ? val : "";
            }
            return string.Join("\0", parts);
        }
    }

    internal sealed class K13LaunchBudgetOptions
    {
        internal double MaxDecodeDelta { get; set; }
        internal double MaxPrefillDelta { get; set; }
        internal double MaxVitDelta { get; set; }
        internal double MaxHostSyncDelta { get; set; }
        internal bool AllowNaBaseline { get; set; }
        internal bool RequireFaultFields { get; set; } = true;
    }

    internal sealed class K13LaunchBudgetComparison
    {
        internal string ReceiptId { get; set; } = "";
        internal Dictionary<string, string> Bucket { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal string SiliconKind { get; set; } = "";
        internal string Status { get; set; } = "FAIL"; // "PASS" | "FAIL" | "N/A"
        internal Dictionary<string, Dictionary<string, double>> Metrics { get; set; } =
            new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
    }

    internal sealed class K13LaunchBudgetGateResult
    {
        internal bool Passed { get; set; }
        internal int Checked { get; set; }
        internal int PassedCount { get; set; }
        internal int FailedCount { get; set; }
        internal int NaSkippedCount { get; set; }
        internal K13LaunchBudgetComparison[] Comparisons { get; set; } = Array.Empty<K13LaunchBudgetComparison>();
        internal K13Finding[] Findings { get; set; } = Array.Empty<K13Finding>();
        internal string SarifJson { get; set; } = "";
    }

    internal static class K13LaunchBudgetEvaluator
    {
        static readonly Regex SlugRegex = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_.\-+:=]*$", RegexOptions.Compiled);
        static readonly Regex CapSimRegex = new Regex(@"(cap_sim|vram[-_]?cap|--vram-cap)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex NonNegIntRegex = new Regex(@"^\d+$", RegexOptions.Compiled);

        internal static readonly K13RuleMeta[] Rules = {
            new K13RuleMeta { Id = "LCH001", Name = "KernelLaunchBudgetExceeded", ShortDescription = "Decode, prefill, ViT, or hot-sync launch count exceeds the matched 9-tuple baseline budget.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "LCH002", Name = "MissingOrInvalidTelemetry", ShortDescription = "Missing required telemetry field, NaN/Inf, malformed JSON/CSV, invalid type, or zero-launch anomaly.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_ci_and_test_matrix_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "LCH003", Name = "CrossBucketComparisonForbidden", ShortDescription = "Candidate receipt lacks an exact 9-tuple baseline match or mixes distinct benchmark buckets.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_b65_super_and_bline_parity_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "LCH004", Name = "ContradictoryQualityOrModeLabel", ShortDescription = "Receipt labels contradict each other (e.g., lossless+int4 KV, T=0+temp>0, fresh+cached/vit_only).", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_b65_super_and_bline_parity_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "LCH005", Name = "SimulationVsNativeSiliconViolation", ShortDescription = "Simulated --vram-cap run mixed with native silicon, falsely tagged native, or matched against an N/A baseline.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_b65_super_and_bline_parity_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "LCH006", Name = "GpuGuardOrFaultViolation", ShortDescription = "Non-zero gpu_fault_delta, device_lost_events, or gpu_guard timeout recorded in receipt.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_ci_and_test_matrix_2027.md", DefaultLevel = "error" }
        };

        internal static K13LaunchBudgetGateResult EvaluateJson(
            string candidateJson,
            string baselineManifestJson,
            K13LaunchBudgetOptions options = null,
            string candidatePath = "candidate.json",
            string baselinePath = "baseline_manifest.json")
        {
            var opts = options ?? new K13LaunchBudgetOptions();
            var allFindings = new List<K13Finding>();

            if (!K13Constants.IsFiniteDouble(opts.MaxDecodeDelta) || opts.MaxDecodeDelta < 0.0 ||
                !K13Constants.IsFiniteDouble(opts.MaxPrefillDelta) || opts.MaxPrefillDelta < 0.0 ||
                !K13Constants.IsFiniteDouble(opts.MaxVitDelta) || opts.MaxVitDelta < 0.0 ||
                !K13Constants.IsFiniteDouble(opts.MaxHostSyncDelta) || opts.MaxHostSyncDelta < 0.0) {
                allFindings.Add(new K13Finding { RuleId = "LCH002", Message = "Launch delta tolerances must be finite and >= 0.", FilePath = candidatePath });
                return FinalizeResult(0, 0, 0, 0, new List<K13LaunchBudgetComparison>(), allFindings);
            }

            List<K13Finding> bFindings;
            var baselines = ParseBaselineManifestJson(baselineManifestJson, baselinePath, out bFindings);
            allFindings.AddRange(bFindings);

            List<K13Finding> cFindings;
            var receipts = ParseReceiptsJson(candidateJson, candidatePath, opts.RequireFaultFields, out cFindings);
            allFindings.AddRange(cFindings);

            return EvaluateReceiptsCore(receipts, baselines, opts, allFindings, candidatePath);
        }

        internal static K13LaunchBudgetGateResult EvaluateCsv(
            string candidateCsv,
            string metaJson,
            string baselineCsvOrManifestJson,
            K13LaunchBudgetOptions options = null,
            string candidatePath = "candidate.csv",
            string baselinePath = "baseline.csv")
        {
            var opts = options ?? new K13LaunchBudgetOptions();
            var allFindings = new List<K13Finding>();

            var baselines = new Dictionary<string, K13BaselineEntry>(StringComparer.Ordinal);
            string baseTrim = (baselineCsvOrManifestJson ?? "").TrimStart();
            if (baseTrim.StartsWith("{", StringComparison.Ordinal)) {
                List<K13Finding> bf;
                baselines = ParseBaselineManifestJson(baselineCsvOrManifestJson, baselinePath, out bf);
                allFindings.AddRange(bf);
            } else {
                List<K13Finding> bf;
                var bReceipts = ParseReceiptsCsv(baselineCsvOrManifestJson, null, baselinePath, opts.RequireFaultFields, out bf);
                allFindings.AddRange(bf);
                for (int i = 0; i < bReceipts.Count; i++) {
                    string key = bReceipts[i].GetBucketTupleKey();
                    if (baselines.ContainsKey(key)) {
                        allFindings.Add(new K13Finding { RuleId = "LCH002", Message = "Duplicate 9-tuple key in baseline CSV: " + FormatBucket(bReceipts[i].Bucket), FilePath = baselinePath, Line = bReceipts[i].SourceLine });
                    } else {
                        baselines[key] = ReceiptToBaselineEntry(bReceipts[i]);
                    }
                }
            }

            List<K13Finding> cf;
            var receipts = ParseReceiptsCsv(candidateCsv, metaJson, candidatePath, opts.RequireFaultFields, out cf);
            allFindings.AddRange(cf);

            return EvaluateReceiptsCore(receipts, baselines, opts, allFindings, candidatePath);
        }

        static K13LaunchBudgetGateResult EvaluateReceiptsCore(
            List<K13LaunchReceipt> receipts,
            Dictionary<string, K13BaselineEntry> baselines,
            K13LaunchBudgetOptions opts,
            List<K13Finding> allFindings,
            string fallbackPath)
        {
            int checkedCount = 0, passCount = 0, failCount = 0, naSkipCount = 0;
            var comparisons = new List<K13LaunchBudgetComparison>();

            for (int i = 0; i < receipts.Count; i++) {
                checkedCount++;
                K13LaunchBudgetComparison cmp;
                var cmpFindings = EvaluateReceiptAgainstBaselines(receipts[i], baselines, opts, out cmp);
                allFindings.AddRange(cmpFindings);
                comparisons.Add(cmp);
                if (cmp.Status == "PASS") passCount++;
                else if (cmp.Status == "N/A") naSkipCount++;
                else failCount++;
            }

            if (checkedCount == 0 && !allFindings.Any(f => f.Level == "error")) {
                allFindings.Add(new K13Finding { RuleId = "LCH002", Message = "No valid candidate receipts evaluated.", FilePath = fallbackPath, Line = 1 });
            }

            return FinalizeResult(checkedCount, passCount, failCount, naSkipCount, comparisons, allFindings);
        }

        static K13LaunchBudgetGateResult FinalizeResult(
            int checkedCount,
            int passCount,
            int failCount,
            int naSkipCount,
            List<K13LaunchBudgetComparison> comparisons,
            List<K13Finding> allFindings)
        {
            bool hasError = allFindings.Any(f => f.Level == "error");
            return new K13LaunchBudgetGateResult {
                Passed = !hasError,
                Checked = checkedCount,
                PassedCount = passCount,
                FailedCount = failCount,
                NaSkippedCount = naSkipCount,
                Comparisons = comparisons.ToArray(),
                Findings = allFindings.ToArray(),
                SarifJson = K13SarifBuilder.BuildJson(K13Constants.LaunchBudgetToolName, K13Constants.ToolVersion, Rules, allFindings)
            };
        }

        internal static List<K13LaunchReceipt> ParseReceiptsJson(
            string rawText,
            string sourcePath,
            bool requireFaultFields,
            out List<K13Finding> findings)
        {
            findings = new List<K13Finding>();
            object data;
            try {
                data = K13StrictJsonParser.Parse(rawText);
            } catch (Exception ex) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid JSON receipt " + sourcePath + ": " + ex.Message, FilePath = sourcePath, Line = 1 });
                return new List<K13LaunchReceipt>();
            }

            List<object> items;
            if (data is List<object> arr) {
                items = arr;
            } else if (data is Dictionary<string, object> dict && dict.ContainsKey("receipts")) {
                var inner = dict["receipts"] as List<object>;
                if (inner == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "'receipts' must be an array.", FilePath = sourcePath, Line = 1 });
                    return new List<K13LaunchReceipt>();
                }
                items = inner;
            } else if (data is Dictionary<string, object> single) {
                items = new List<object> { single };
            } else {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "JSON receipt must be an object or array of objects.", FilePath = sourcePath, Line = 1 });
                return new List<K13LaunchReceipt>();
            }

            if (items.Count == 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Receipt file contains zero receipt entries.", FilePath = sourcePath, Line = 1 });
                return new List<K13LaunchReceipt>();
            }

            var receipts = new List<K13LaunchReceipt>();
            for (int i = 0; i < items.Count; i++) {
                var obj = items[i] as Dictionary<string, object>;
                if (obj == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "receipts[" + i + "] must be an object.", FilePath = sourcePath, Line = 1 });
                    continue;
                }
                string rid = GetStr(obj, "id") ?? GetStr(obj, "receipt_id") ?? "";
                int line = rid.Length > 0 ? FindLine(rawText, "\"" + rid + "\"") : 1;
                List<K13Finding> fList;
                var rec = ParseReceiptDict(obj, sourcePath, line, requireFaultFields, out fList);
                findings.AddRange(fList);
                if (rec != null) receipts.Add(rec);
            }
            return receipts;
        }

        internal static List<K13LaunchReceipt> ParseReceiptsCsv(
            string rawText,
            string metaJson,
            string sourcePath,
            bool requireFaultFields,
            out List<K13Finding> findings)
        {
            findings = new List<K13Finding>();
            if (string.IsNullOrWhiteSpace(rawText)) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "CSV file " + sourcePath + " is empty.", FilePath = sourcePath, Line = 1 });
                return new List<K13LaunchReceipt>();
            }

            var rows = ParseCsvRows(rawText);
            if (rows.Count < 2) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "CSV file " + sourcePath + " must have a header row and at least one data row.", FilePath = sourcePath, Line = 1 });
                return new List<K13LaunchReceipt>();
            }

            var header = rows[0].Select(h => h.Trim()).ToArray();
            var headerSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < header.Length; i++) {
                if (header[i].Length == 0 || !headerSet.Add(header[i])) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "CSV header in " + sourcePath + " has empty or duplicate column names.", FilePath = sourcePath, Line = 1 });
                    return new List<K13LaunchReceipt>();
                }
            }

            bool hasAllBucket = K13Constants.BucketKeyFields.All(k => headerSet.Contains(k));
            bool isEventCsv = headerSet.Contains("phase") && headerSet.Contains("api") && !hasAllBucket;

            if (isEventCsv) {
                if (string.IsNullOrWhiteSpace(metaJson)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Event-trace CSV " + sourcePath + " requires metaJson supplying the 9-tuple bucket, silicon_kind, and token counts.", FilePath = sourcePath, Line = 1 });
                    return new List<K13LaunchReceipt>();
                }
                Dictionary<string, object> meta;
                try {
                    meta = K13StrictJsonParser.Parse(metaJson) as Dictionary<string, object>;
                } catch (Exception ex) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid metaJson: " + ex.Message, FilePath = "meta.json", Line = 1 });
                    return new List<K13LaunchReceipt>();
                }
                if (meta == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "metaJson top-level must be an object.", FilePath = "meta.json", Line = 1 });
                    return new List<K13LaunchReceipt>();
                }

                var events = new List<object>();
                for (int r = 1; r < rows.Count; r++) {
                    var row = rows[r];
                    if (row.All(c => string.IsNullOrWhiteSpace(c))) continue;
                    if (row.Count != header.Length) {
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "Ragged CSV row " + (r + 1) + ": expected " + header.Length + " columns, got " + row.Count + ".", FilePath = sourcePath, Line = r + 1 });
                        continue;
                    }
                    var evObj = new Dictionary<string, object>(StringComparer.Ordinal);
                    for (int c = 0; c < header.Length; c++)
                        evObj[header[c]] = row[c].Trim();
                    events.Add(evObj);
                }
                if (events.Count == 0) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Event-trace CSV " + sourcePath + " has zero event rows.", FilePath = sourcePath, Line = 1 });
                    return new List<K13LaunchReceipt>();
                }

                var merged = new Dictionary<string, object>(meta, StringComparer.Ordinal);
                merged["events"] = events;
                List<K13Finding> fList;
                var rec = ParseReceiptDict(merged, sourcePath, 2, requireFaultFields, out fList);
                findings.AddRange(fList);
                return rec == null ? new List<K13LaunchReceipt>() : new List<K13LaunchReceipt> { rec };
            }

            var receipts = new List<K13LaunchReceipt>();
            for (int r = 1; r < rows.Count; r++) {
                var row = rows[r];
                if (row.All(c => string.IsNullOrWhiteSpace(c))) continue;
                if (row.Count != header.Length) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Ragged CSV row " + (r + 1) + ": expected " + header.Length + " columns, got " + row.Count + ".", FilePath = sourcePath, Line = r + 1 });
                    continue;
                }
                var obj = new Dictionary<string, object>(StringComparer.Ordinal);
                for (int c = 0; c < header.Length; c++) {
                    string val = row[c].Trim();
                    obj[header[c]] = val.Length == 0 ? null : (object)val;
                }
                List<K13Finding> fList;
                var rec = ParseReceiptDict(obj, sourcePath, r + 1, requireFaultFields, out fList);
                findings.AddRange(fList);
                if (rec != null) receipts.Add(rec);
            }
            if (receipts.Count == 0 && findings.Count == 0)
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "CSV file " + sourcePath + " contained no valid data rows.", FilePath = sourcePath, Line = 1 });
            return receipts;
        }

        internal static Dictionary<string, K13BaselineEntry> ParseBaselineManifestJson(
            string rawText,
            string sourcePath,
            out List<K13Finding> findings)
        {
            findings = new List<K13Finding>();
            var entries = new Dictionary<string, K13BaselineEntry>(StringComparer.Ordinal);
            Dictionary<string, object> data;
            try {
                data = K13StrictJsonParser.Parse(rawText) as Dictionary<string, object>;
            } catch (Exception ex) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid baseline manifest " + sourcePath + ": " + ex.Message, FilePath = sourcePath, Line = 1 });
                return entries;
            }
            if (data == null) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Baseline manifest " + sourcePath + " must be a JSON object.", FilePath = sourcePath, Line = 1 });
                return entries;
            }

            string schemaVer = GetStr(data, "schema_version");
            if (!string.Equals(schemaVer, K13Constants.LaunchManifestSchemaVersion, StringComparison.Ordinal)) {
                findings.Add(new K13Finding {
                    RuleId = "LCH002",
                    Message = "Baseline manifest schema_version must be '" + K13Constants.LaunchManifestSchemaVersion + "', got '" + (schemaVer ?? "<null>") + "'.",
                    FilePath = sourcePath,
                    Line = FindLine(rawText, "\"schema_version\"")
                });
            }

            object entriesObj;
            var entriesRaw = data.TryGetValue("entries", out entriesObj) ? entriesObj as List<object> : null;
            if (entriesRaw == null || entriesRaw.Count == 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Baseline manifest must contain a non-empty 'entries' array.", FilePath = sourcePath, Line = 1 });
                return entries;
            }

            for (int idx = 0; idx < entriesRaw.Count; idx++) {
                var item = entriesRaw[idx] as Dictionary<string, object>;
                if (item == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "entries[" + idx + "] must be an object.", FilePath = sourcePath, Line = 1 });
                    continue;
                }
                string modelHint = "";
                object bObj;
                if (item.TryGetValue("bucket", out bObj) && bObj is Dictionary<string, object> bd)
                    modelHint = GetStr(bd, "model") ?? "";
                else
                    modelHint = GetStr(item, "model") ?? "";
                int line = modelHint.Length > 0 ? FindLine(rawText, "\"" + modelHint + "\"") : 1;

                Dictionary<string, string> bucket;
                string siliconKind;
                var labelFindings = ValidateBucketAndLabels(item, sourcePath, line, true, out bucket, out siliconKind);
                findings.AddRange(labelFindings);

                string status = item.ContainsKey("status") ? GetStr(item, "status") : "active";
                if (string.IsNullOrEmpty(status) || !K13Constants.AllowedBaselineStatuses.Contains(status)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "entries[" + idx + "] invalid status '" + (status ?? "") + "'.", FilePath = sourcePath, Line = line });
                    continue;
                }

                double? decB = OptBudget(item, "decode_launches_per_tok_budget", sourcePath, line, findings);
                double? preB = OptBudget(item, "prefill_launches_per_tok_budget", sourcePath, line, findings);
                double? vitB = OptBudget(item, "vit_launches_per_frame_budget", sourcePath, line, findings);
                double? synB = OptBudget(item, "host_sync_calls_per_tok_budget", sourcePath, line, findings);

                if (status == "active") {
                    if (siliconKind == "na_unverified")
                        findings.Add(new K13Finding { RuleId = "LCH005", Message = "entries[" + idx + "] status='active' cannot use silicon_kind='na_unverified'.", FilePath = sourcePath, Line = line });
                    if (!decB.HasValue && !preB.HasValue && !vitB.HasValue)
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "entries[" + idx + "] active baseline must define at least one numeric launch budget.", FilePath = sourcePath, Line = line });
                    if (decB == 0.0 || preB == 0.0 || vitB == 0.0)
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "entries[" + idx + "] active baseline launch budget must be > 0.", FilePath = sourcePath, Line = line });
                } else if (status == "N/A") {
                    if (decB.HasValue || preB.HasValue || vitB.HasValue)
                        findings.Add(new K13Finding { RuleId = "LCH005", Message = "entries[" + idx + "] status='N/A' must not publish numeric launch budgets (use null or 'N/A').", FilePath = sourcePath, Line = line });
                }

                if (bucket == null || siliconKind == null) continue;
                var entry = new K13BaselineEntry {
                    Bucket = bucket,
                    SiliconKind = siliconKind,
                    Status = status,
                    DecodeLaunchesPerTokBudget = decB,
                    PrefillLaunchesPerTokBudget = preB,
                    VitLaunchesPerFrameBudget = vitB,
                    HostSyncCallsPerTokBudget = synB,
                    SourcePath = sourcePath,
                    SourceLine = line,
                    Notes = GetStr(item, "notes") ?? ""
                };
                string key = entry.GetBucketTupleKey();
                if (entries.ContainsKey(key))
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Duplicate 9-tuple baseline entry detected: " + FormatBucket(bucket), FilePath = sourcePath, Line = line });
                else
                    entries[key] = entry;
            }

            return entries;
        }

        static K13BaselineEntry ReceiptToBaselineEntry(K13LaunchReceipt r)
        {
            string status = r.SiliconKind == "na_unverified" ? "N/A" : "active";
            return new K13BaselineEntry {
                Bucket = r.Bucket,
                SiliconKind = r.SiliconKind,
                Status = status,
                DecodeLaunchesPerTokBudget = status == "active" ? r.DecodeLaunchesPerTok : null,
                PrefillLaunchesPerTokBudget = status == "active" ? r.PrefillLaunchesPerTok : null,
                VitLaunchesPerFrameBudget = status == "active" ? r.VitLaunchesPerFrame : null,
                HostSyncCallsPerTokBudget = status == "active" ? r.HostSyncCallsPerTok : null,
                SourcePath = r.SourcePath,
                SourceLine = r.SourceLine
            };
        }

        static List<K13Finding> EvaluateReceiptAgainstBaselines(
            K13LaunchReceipt receipt,
            Dictionary<string, K13BaselineEntry> baselines,
            K13LaunchBudgetOptions opts,
            out K13LaunchBudgetComparison comparison)
        {
            var findings = new List<K13Finding>();
            comparison = new K13LaunchBudgetComparison {
                ReceiptId = receipt.ReceiptId,
                Bucket = receipt.Bucket,
                SiliconKind = receipt.SiliconKind,
                Status = "FAIL"
            };

            string key = receipt.GetBucketTupleKey();
            K13BaselineEntry entry;
            if (!baselines.TryGetValue(key, out entry)) {
                string hint = "";
                if (baselines.Count == 1) {
                    var only = baselines.Values.First();
                    hint = " Mismatched field(s): " + string.Join("; ", DescribeBucketDiff(receipt.Bucket, only.Bucket));
                } else if (baselines.Count > 1) {
                    List<string> best = null;
                    foreach (var b in baselines.Values) {
                        var diffs = DescribeBucketDiff(receipt.Bucket, b.Bucket);
                        if (best == null || diffs.Count < best.Count) best = diffs;
                    }
                    if (best != null)
                        hint = " Closest baseline differs in " + best.Count + " field(s): " + string.Join("; ", best);
                }
                findings.Add(new K13Finding {
                    RuleId = "LCH003",
                    Message = "No exact 9-tuple baseline found for " + FormatBucket(receipt.Bucket) + "." + hint,
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine
                });
                return findings;
            }

            if (!string.Equals(receipt.SiliconKind, entry.SiliconKind, StringComparison.Ordinal)) {
                findings.Add(new K13Finding {
                    RuleId = "LCH005",
                    Message = "Cannot compare silicon_kind='" + receipt.SiliconKind + "' against baseline silicon_kind='" + entry.SiliconKind + "'.",
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine
                });
                return findings;
            }

            if (entry.Status == "N/A") {
                if (opts.AllowNaBaseline) {
                    findings.Add(new K13Finding {
                        RuleId = "LCH005",
                        Message = "Baseline for " + FormatBucket(receipt.Bucket) + " is 'N/A' (no native silicon receipt yet); not counted as verified pass.",
                        FilePath = receipt.SourcePath,
                        Line = receipt.SourceLine,
                        Level = "warning"
                    });
                    comparison.Status = "N/A";
                } else {
                    findings.Add(new K13Finding {
                        RuleId = "LCH005",
                        Message = "Baseline for " + FormatBucket(receipt.Bucket) + " is 'N/A' (no real silicon receipt yet). Failing closed.",
                        FilePath = receipt.SourcePath,
                        Line = receipt.SourceLine
                    });
                }
                return findings;
            }

            if (receipt.SiliconKind == "vram_cap_sim") {
                findings.Add(new K13Finding {
                    RuleId = "LCH005",
                    Message = "Simulated --vram-cap receipt for " + FormatBucket(receipt.Bucket) + " cannot pass native silicon launch gate.",
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine,
                    Level = opts.AllowNaBaseline ? "warning" : "error"
                });
            }

            bool comparedAny = false;
            CheckMetric("decode_launches_per_tok", receipt.DecodeLaunchesPerTok, entry.DecodeLaunchesPerTokBudget, opts.MaxDecodeDelta, receipt, comparison, findings, ref comparedAny);
            CheckMetric("prefill_launches_per_tok", receipt.PrefillLaunchesPerTok, entry.PrefillLaunchesPerTokBudget, opts.MaxPrefillDelta, receipt, comparison, findings, ref comparedAny);
            CheckMetric("vit_launches_per_frame", receipt.VitLaunchesPerFrame, entry.VitLaunchesPerFrameBudget, opts.MaxVitDelta, receipt, comparison, findings, ref comparedAny);
            CheckMetric("host_sync_calls_per_tok", receipt.HostSyncCallsPerTok, entry.HostSyncCallsPerTokBudget, opts.MaxHostSyncDelta, receipt, comparison, findings, ref comparedAny);

            if (!comparedAny) {
                findings.Add(new K13Finding {
                    RuleId = "LCH002",
                    Message = "Zero comparable launch metrics found between candidate and baseline for " + FormatBucket(receipt.Bucket) + ".",
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine
                });
            }

            comparison.Status = findings.Any(f => f.Level == "error") ? "FAIL" : "PASS";
            return findings;
        }

        static void CheckMetric(
            string name,
            double? candVal,
            double? baseVal,
            double maxDelta,
            K13LaunchReceipt receipt,
            K13LaunchBudgetComparison comparison,
            List<K13Finding> findings,
            ref bool comparedAny)
        {
            if (!baseVal.HasValue) return;
            if (!candVal.HasValue) {
                findings.Add(new K13Finding {
                    RuleId = "LCH002",
                    Message = "Baseline requires '" + name + "' (budget=" + baseVal.Value.ToString("G", CultureInfo.InvariantCulture) + "), but candidate receipt omitted it.",
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine
                });
                return;
            }
            comparedAny = true;
            double delta = candVal.Value - baseVal.Value;
            comparison.Metrics[name] = new Dictionary<string, double>(StringComparer.Ordinal) {
                ["candidate"] = candVal.Value,
                ["baseline_budget"] = baseVal.Value,
                ["delta"] = delta,
                ["max_allowed_delta"] = maxDelta
            };
            if (delta > maxDelta + K13Constants.LaunchEps) {
                findings.Add(new K13Finding {
                    RuleId = "LCH001",
                    Message = "Launch-count regression on " + name + ": candidate=" + candVal.Value.ToString("G", CultureInfo.InvariantCulture) +
                        " > budget=" + baseVal.Value.ToString("G", CultureInfo.InvariantCulture) +
                        " + tol=" + maxDelta.ToString("G", CultureInfo.InvariantCulture) +
                        " (delta=" + delta.ToString("+G;-G;0", CultureInfo.InvariantCulture) + ").",
                    FilePath = receipt.SourcePath,
                    Line = receipt.SourceLine
                });
            }
        }

        static K13LaunchReceipt ParseReceiptDict(
            Dictionary<string, object> raw,
            string sourcePath,
            int sourceLine,
            bool requireFaultFields,
            out List<K13Finding> findings)
        {
            Dictionary<string, string> bucket;
            string siliconKind;
            findings = ValidateBucketAndLabels(raw, sourcePath, sourceLine, true, out bucket, out siliconKind);

            long? decodeTokens = OptInt(raw, "decode_tokens", sourcePath, sourceLine, findings);
            long? prefillTokens = OptInt(raw, "prefill_tokens", sourcePath, sourceLine, findings);
            long? vitFrames = OptInt(raw, "vit_frames", sourcePath, sourceLine, findings);

            double? decodeLpt = OptFloat(raw, "decode_launches_per_tok", sourcePath, sourceLine, findings);
            double? prefillLpt = OptFloat(raw, "prefill_launches_per_tok", sourcePath, sourceLine, findings);
            double? vitLpf = OptFloat(raw, "vit_launches_per_frame", sourcePath, sourceLine, findings);
            double? hostSyncLpt = OptFloat(raw, "host_sync_calls_per_tok", sourcePath, sourceLine, findings);
            double? batchSpt = OptFloat(raw, "batch_submits_per_tok", sourcePath, sourceLine, findings);

            long? totalDecode = OptInt(raw, "total_decode_launches", sourcePath, sourceLine, findings);
            long? totalPrefill = OptInt(raw, "total_prefill_launches", sourcePath, sourceLine, findings);
            long? totalVit = OptInt(raw, "total_vit_launches", sourcePath, sourceLine, findings);
            long? totalSync = OptInt(raw, "total_host_sync_calls", sourcePath, sourceLine, findings);

            int rawTraceEvents = 0;
            object evRawObj;
            if (raw.TryGetValue("events", out evRawObj) && evRawObj != null) {
                var events = evRawObj as List<object>;
                if (events == null || events.Count == 0) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "'events' must be a non-empty array when provided.", FilePath = sourcePath, Line = sourceLine });
                } else {
                    rawTraceEvents = events.Count;
                    var derived = ComputeMetricsFromEvents(events, decodeTokens, prefillTokens, vitFrames, sourcePath, sourceLine, findings);
                    double? dDec = derived["decode_launches_per_tok"];
                    double? dPre = derived["prefill_launches_per_tok"];
                    if (decodeLpt.HasValue && dDec.HasValue && Math.Abs(decodeLpt.Value - dDec.Value) > 1e-6)
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "Aggregated decode_launches_per_tok mismatches event trace.", FilePath = sourcePath, Line = sourceLine });
                    else if (!decodeLpt.HasValue) decodeLpt = dDec;

                    if (prefillLpt.HasValue && dPre.HasValue && Math.Abs(prefillLpt.Value - dPre.Value) > 1e-6)
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "Aggregated prefill_launches_per_tok mismatches event trace.", FilePath = sourcePath, Line = sourceLine });
                    else if (!prefillLpt.HasValue) prefillLpt = dPre;

                    if (!vitLpf.HasValue) vitLpf = derived["vit_launches_per_frame"];
                    if (!hostSyncLpt.HasValue) hostSyncLpt = derived["host_sync_calls_per_tok"];
                    if (!batchSpt.HasValue) batchSpt = derived["batch_submits_per_tok"];
                }
            }

            CrossCheckTotal("decode_launches_per_tok", totalDecode, decodeTokens, ref decodeLpt, sourcePath, sourceLine, findings);
            CrossCheckTotal("prefill_launches_per_tok", totalPrefill, prefillTokens, ref prefillLpt, sourcePath, sourceLine, findings);
            CrossCheckTotal("vit_launches_per_frame", totalVit, vitFrames, ref vitLpf, sourcePath, sourceLine, findings);
            CrossCheckTotal("host_sync_calls_per_tok", totalSync, decodeTokens, ref hostSyncLpt, sourcePath, sourceLine, findings);

            string scopeLow = bucket != null && bucket.ContainsKey("scope") ? bucket["scope"].ToLowerInvariant() : "";
            if (scopeLow == "vit_only") {
                if (!vitLpf.HasValue)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "vit_only receipt must provide 'vit_launches_per_frame'.", FilePath = sourcePath, Line = sourceLine });
            } else {
                if (!decodeLpt.HasValue && !prefillLpt.HasValue)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Missing required launch telemetry: provide 'decode_launches_per_tok' and/or 'prefill_launches_per_tok' (or raw 'events' trace).", FilePath = sourcePath, Line = sourceLine });
                if (decodeLpt.HasValue && decodeLpt.Value == 0.0)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "decode_launches_per_tok=0 is invalid (missing/dropped trace suspected).", FilePath = sourcePath, Line = sourceLine });
                if (prefillLpt.HasValue && prefillLpt.Value == 0.0)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "prefill_launches_per_tok=0 is invalid (missing/dropped trace suspected).", FilePath = sourcePath, Line = sourceLine });
            }
            if (vitLpf.HasValue && vitLpf.Value == 0.0)
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "vit_launches_per_frame=0 is invalid (missing/dropped trace suspected).", FilePath = sourcePath, Line = sourceLine });

            long? faultDelta = OptInt(raw, "gpu_fault_delta", sourcePath, sourceLine, findings);
            long? devLost = OptInt(raw, "device_lost_events", sourcePath, sourceLine, findings);
            bool? timedOut = OptBool(raw, "gpu_guard_timed_out", sourcePath, sourceLine, findings);

            if (requireFaultFields) {
                if (!faultDelta.HasValue)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Missing required telemetry field 'gpu_fault_delta'.", FilePath = sourcePath, Line = sourceLine });
                if (!timedOut.HasValue)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Missing required telemetry field 'gpu_guard_timed_out'.", FilePath = sourcePath, Line = sourceLine });
            }

            if (faultDelta.HasValue && faultDelta.Value > 0L)
                findings.Add(new K13Finding { RuleId = "LCH006", Message = "gpu_fault_delta=" + faultDelta.Value + " > 0 (must be 0).", FilePath = sourcePath, Line = sourceLine });
            if (devLost.HasValue && devLost.Value > 0L)
                findings.Add(new K13Finding { RuleId = "LCH006", Message = "device_lost_events=" + devLost.Value + " > 0 (must be 0).", FilePath = sourcePath, Line = sourceLine });
            if (timedOut == true)
                findings.Add(new K13Finding { RuleId = "LCH006", Message = "gpu_guard_timed_out=true (watchdog aborted run).", FilePath = sourcePath, Line = sourceLine });

            if (bucket == null || siliconKind == null) return null;

            return new K13LaunchReceipt {
                Bucket = bucket,
                SiliconKind = siliconKind,
                DecodeLaunchesPerTok = decodeLpt,
                PrefillLaunchesPerTok = prefillLpt,
                VitLaunchesPerFrame = vitLpf,
                HostSyncCallsPerTok = hostSyncLpt,
                BatchSubmitsPerTok = batchSpt,
                DecodeTokens = decodeTokens,
                PrefillTokens = prefillTokens,
                VitFrames = vitFrames,
                GpuFaultDelta = faultDelta,
                DeviceLostEvents = devLost,
                GpuGuardTimedOut = timedOut,
                SourcePath = sourcePath,
                SourceLine = sourceLine,
                ReceiptId = GetStr(raw, "id") ?? GetStr(raw, "receipt_id") ?? "",
                RawTraceEvents = rawTraceEvents
            };
        }

        static Dictionary<string, double?> ComputeMetricsFromEvents(
            List<object> events,
            long? decodeTokens,
            long? prefillTokens,
            long? vitFrames,
            string sourcePath,
            int sourceLine,
            List<K13Finding> findings)
        {
            var phaseLaunches = new Dictionary<string, long>(StringComparer.Ordinal) { ["decode"] = 0, ["prefill"] = 0, ["vit"] = 0, ["other"] = 0 };
            var phaseSyncs = new Dictionary<string, long>(StringComparer.Ordinal) { ["decode"] = 0, ["prefill"] = 0, ["vit"] = 0, ["other"] = 0 };
            var phaseBatches = new Dictionary<string, long>(StringComparer.Ordinal) { ["decode"] = 0, ["prefill"] = 0, ["vit"] = 0, ["other"] = 0 };

            for (int i = 0; i < events.Count; i++) {
                var ev = events[i] as Dictionary<string, object>;
                if (ev == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "events[" + i + "] must be an object.", FilePath = sourcePath, Line = sourceLine });
                    continue;
                }
                string phase = GetStr(ev, "phase");
                string api = GetStr(ev, "api");
                if (string.IsNullOrEmpty(phase) || !K13Constants.AllowedEventPhases.Contains(phase)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "events[" + i + "] invalid or missing 'phase'.", FilePath = sourcePath, Line = sourceLine });
                    continue;
                }
                if (!IsCleanStr(api)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "events[" + i + "] missing non-empty string 'api'.", FilePath = sourcePath, Line = sourceLine });
                    continue;
                }
                if (ev.ContainsKey("duration_us") && ev["duration_us"] != null && !string.Equals(ev["duration_us"] as string, "", StringComparison.Ordinal)) {
                    double dur;
                    string err;
                    if (!TryParseFiniteNonNegDouble(ev["duration_us"], "events[" + i + "].duration_us", out dur, out err)) {
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = err, FilePath = sourcePath, Line = sourceLine });
                        continue;
                    }
                }
                if (K13Constants.KernelLaunchApis.Contains(api)) phaseLaunches[phase]++;
                else if (K13Constants.BatchSubmitApis.Contains(api)) phaseBatches[phase]++;
                else if (K13Constants.HotSyncApis.Contains(api)) phaseSyncs[phase]++;
            }

            var outDict = new Dictionary<string, double?>(StringComparer.Ordinal) {
                ["decode_launches_per_tok"] = null,
                ["prefill_launches_per_tok"] = null,
                ["vit_launches_per_frame"] = null,
                ["host_sync_calls_per_tok"] = null,
                ["batch_submits_per_tok"] = null
            };

            if (decodeTokens.HasValue) {
                if (decodeTokens.Value == 0L)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "decode_tokens must be > 0 when deriving per-token launch counts.", FilePath = sourcePath, Line = sourceLine });
                else {
                    outDict["decode_launches_per_tok"] = (double)phaseLaunches["decode"] / decodeTokens.Value;
                    outDict["host_sync_calls_per_tok"] = (double)phaseSyncs["decode"] / decodeTokens.Value;
                    outDict["batch_submits_per_tok"] = (double)phaseBatches["decode"] / decodeTokens.Value;
                }
            } else if (phaseLaunches["decode"] > 0 || phaseSyncs["decode"] > 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Trace contains decode events but 'decode_tokens' is missing.", FilePath = sourcePath, Line = sourceLine });
            }

            if (prefillTokens.HasValue) {
                if (prefillTokens.Value == 0L)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "prefill_tokens must be > 0 when deriving per-token launch counts.", FilePath = sourcePath, Line = sourceLine });
                else
                    outDict["prefill_launches_per_tok"] = (double)phaseLaunches["prefill"] / prefillTokens.Value;
            } else if (phaseLaunches["prefill"] > 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Trace contains prefill events but 'prefill_tokens' is missing.", FilePath = sourcePath, Line = sourceLine });
            }

            if (vitFrames.HasValue) {
                if (vitFrames.Value == 0L)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "vit_frames must be > 0 when deriving ViT launches/frame.", FilePath = sourcePath, Line = sourceLine });
                else
                    outDict["vit_launches_per_frame"] = (double)phaseLaunches["vit"] / vitFrames.Value;
            } else if (phaseLaunches["vit"] > 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Trace contains vit events but 'vit_frames' is missing.", FilePath = sourcePath, Line = sourceLine });
            }

            return outDict;
        }

        static List<K13Finding> ValidateBucketAndLabels(
            Dictionary<string, object> raw,
            string sourcePath,
            int sourceLine,
            bool requireSiliconKind,
            out Dictionary<string, string> outBucket,
            out string outSiliconKind)
        {
            outBucket = null;
            outSiliconKind = null;
            var findings = new List<K13Finding>();

            Dictionary<string, object> bucketSrc = raw;
            object bObj;
            if (raw.TryGetValue("bucket", out bObj) && bObj != null) {
                bucketSrc = bObj as Dictionary<string, object>;
                if (bucketSrc == null) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "'bucket' must be a JSON object containing the 9-tuple fields.", FilePath = sourcePath, Line = sourceLine });
                    return findings;
                }
            }

            var bucket = new Dictionary<string, string>(StringComparer.Ordinal);
            var missing = new List<string>();
            for (int i = 0; i < K13Constants.BucketKeyFields.Length; i++) {
                string key = K13Constants.BucketKeyFields[i];
                object valObj;
                if (!bucketSrc.TryGetValue(key, out valObj) || valObj == null || string.Equals(valObj as string, "", StringComparison.Ordinal)) {
                    missing.Add(key);
                    continue;
                }
                string val = valObj as string;
                if (!IsCleanStr(val)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Bucket field '" + key + "' must be a trimmed non-empty string.", FilePath = sourcePath, Line = sourceLine });
                    continue;
                }
                if (key == "temp_mode") {
                    if (!K13Constants.AllowedTempModes.Contains(val)) {
                        findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid temp_mode '" + val + "'; must be strictly 'T=0' or 'T>0' (no T_unspec).", FilePath = sourcePath, Line = sourceLine });
                        continue;
                    }
                } else if (!SlugRegex.IsMatch(val)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Bucket field '" + key + "' contains invalid characters: '" + val + "'.", FilePath = sourcePath, Line = sourceLine });
                    continue;
                }
                bucket[key] = val;
            }

            if (missing.Count > 0) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Missing required 9-tuple bucket field(s): " + string.Join(", ", missing) + ".", FilePath = sourcePath, Line = sourceLine });
                return findings;
            }
            if (bucket.Count != K13Constants.BucketKeyFields.Length) return findings;

            if (!K13Constants.AllowedPrecisionModes.Contains(bucket["precision_mode"]))
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid precision_mode '" + bucket["precision_mode"] + "'.", FilePath = sourcePath, Line = sourceLine });
            if (!K13Constants.AllowedKvDtypes.Contains(bucket["kv_dtype"]))
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid kv_dtype '" + bucket["kv_dtype"] + "'.", FilePath = sourcePath, Line = sourceLine });

            string sk = GetStr(raw, "silicon_kind");
            if (string.IsNullOrEmpty(sk)) {
                if (requireSiliconKind)
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Missing required 'silicon_kind'.", FilePath = sourcePath, Line = sourceLine });
            } else if (!K13Constants.AllowedSiliconKinds.Contains(sk)) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid silicon_kind '" + sk + "'.", FilePath = sourcePath, Line = sourceLine });
            } else {
                outSiliconKind = sk;
            }

            // LCH004 contradictory labels
            if ((bucket["precision_mode"] == "lossless" || bucket["precision_mode"] == "bit_exact_fixed") &&
                K13Constants.LossyKvDtypes.Contains(bucket["kv_dtype"])) {
                findings.Add(new K13Finding {
                    RuleId = "LCH004",
                    Message = "Contradictory labels: precision_mode='" + bucket["precision_mode"] + "' cannot use lossy kv_dtype='" + bucket["kv_dtype"] + "'.",
                    FilePath = sourcePath,
                    Line = sourceLine
                });
            }

            object tempObj;
            if (raw.TryGetValue("temperature", out tempObj) && tempObj != null && !string.Equals(tempObj as string, "", StringComparison.Ordinal)) {
                double tempVal;
                string err;
                if (!TryParseFiniteNonNegDouble(tempObj, "temperature", out tempVal, out err)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = err, FilePath = sourcePath, Line = sourceLine });
                } else if (bucket["temp_mode"] == "T=0" && tempVal != 0.0) {
                    findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: temp_mode='T=0' but temperature=" + tempVal.ToString("G", CultureInfo.InvariantCulture) + ".", FilePath = sourcePath, Line = sourceLine });
                } else if (bucket["temp_mode"] == "T>0" && tempVal <= 0.0) {
                    findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: temp_mode='T>0' but temperature=" + tempVal.ToString("G", CultureInfo.InvariantCulture) + ".", FilePath = sourcePath, Line = sourceLine });
                }
            }

            string scopeLow = bucket["scope"].ToLowerInvariant();
            bool? vitOnly = OptBool(raw, "vit_only", sourcePath, sourceLine, findings);
            bool? isFresh = OptBool(raw, "is_fresh", sourcePath, sourceLine, findings);
            string cacheMode = GetStr(raw, "cache_mode");
            if (!string.IsNullOrEmpty(cacheMode) && !K13Constants.AllowedCacheModes.Contains(cacheMode)) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Invalid cache_mode '" + cacheMode + "'.", FilePath = sourcePath, Line = sourceLine });
                cacheMode = null;
            }

            if (vitOnly == true && scopeLow.IndexOf("e2e", StringComparison.Ordinal) >= 0)
                findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: vit_only=true cannot be tagged with E2E scope='" + bucket["scope"] + "'.", FilePath = sourcePath, Line = sourceLine });
            if (vitOnly == false && scopeLow.IndexOf("vit_only", StringComparison.Ordinal) >= 0)
                findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: vit_only=false contradicts scope='" + bucket["scope"] + "'.", FilePath = sourcePath, Line = sourceLine });
            if (scopeLow.IndexOf("fresh", StringComparison.Ordinal) >= 0) {
                if (isFresh == false)
                    findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: is_fresh=false contradicts fresh scope='" + bucket["scope"] + "'.", FilePath = sourcePath, Line = sourceLine });
                if (cacheMode == "cached" || cacheMode == "adaptive" || cacheMode == "slice_cache")
                    findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: cache_mode='" + cacheMode + "' contradicts fresh scope='" + bucket["scope"] + "'.", FilePath = sourcePath, Line = sourceLine });
            }
            if (scopeLow.IndexOf("cached", StringComparison.Ordinal) >= 0 && isFresh == true)
                findings.Add(new K13Finding { RuleId = "LCH004", Message = "Contradictory labels: is_fresh=true contradicts cached scope='" + bucket["scope"] + "'.", FilePath = sourcePath, Line = sourceLine });

            // LCH005 simulation honesty checks
            bool? isSim = OptBool(raw, "is_simulated", sourcePath, sourceLine, findings);
            object capObj;
            bool hasVramCap = raw.TryGetValue("vram_cap_mib", out capObj) && capObj != null && !string.Equals(capObj as string, "", StringComparison.Ordinal);
            string flagsText = string.Join(" ", new[] { "command_line", "engine_flags", "flags", "notes" }
                .Select(k => raw.ContainsKey(k) && raw[k] != null ? Convert.ToString(raw[k], CultureInfo.InvariantCulture) : "")
                .Where(s => s.Length > 0));
            bool hwHasSim = CapSimRegex.IsMatch(bucket["hardware"]);
            bool flagsHaveSim = flagsText.Length > 0 && CapSimRegex.IsMatch(flagsText);

            if (outSiliconKind == "native" && (hwHasSim || isSim == true || hasVramCap || flagsHaveSim))
                findings.Add(new K13Finding { RuleId = "LCH005", Message = "Receipt claims silicon_kind='native' but shows simulated/vram-cap marker.", FilePath = sourcePath, Line = sourceLine });
            if (outSiliconKind == "vram_cap_sim" && isSim == false)
                findings.Add(new K13Finding { RuleId = "LCH005", Message = "Contradictory labels: silicon_kind='vram_cap_sim' with is_simulated=false.", FilePath = sourcePath, Line = sourceLine });

            outBucket = bucket;
            return findings;
        }

        static void CrossCheckTotal(
            string label,
            long? total,
            long? denom,
            ref double? perVal,
            string sourcePath,
            int sourceLine,
            List<K13Finding> findings)
        {
            if (!total.HasValue || !denom.HasValue) return;
            if (denom.Value == 0L) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Denominator for " + label + " must be > 0.", FilePath = sourcePath, Line = sourceLine });
                return;
            }
            double computed = (double)total.Value / denom.Value;
            if (perVal.HasValue && Math.Abs(perVal.Value - computed) > 1e-6)
                findings.Add(new K13Finding { RuleId = "LCH002", Message = label + " disagrees with total/count.", FilePath = sourcePath, Line = sourceLine });
            else if (!perVal.HasValue)
                perVal = computed;
        }

        static double? OptBudget(Dictionary<string, object> item, string key, string sourcePath, int line, List<K13Finding> findings)
        {
            object val;
            if (!item.TryGetValue(key, out val) || val == null || string.Equals(val as string, "N/A", StringComparison.Ordinal))
                return null;
            double d;
            string err;
            if (!TryParseFiniteNonNegDouble(val, key, out d, out err)) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = err, FilePath = sourcePath, Line = line });
                return null;
            }
            return d;
        }

        static double? OptFloat(Dictionary<string, object> raw, string key, string sourcePath, int line, List<K13Finding> findings)
        {
            object val;
            if (!raw.TryGetValue(key, out val) || val == null || string.Equals(val as string, "", StringComparison.Ordinal))
                return null;
            double d;
            string err;
            if (!TryParseFiniteNonNegDouble(val, key, out d, out err)) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = err, FilePath = sourcePath, Line = line });
                return null;
            }
            return d;
        }

        static long? OptInt(Dictionary<string, object> raw, string key, string sourcePath, int line, List<K13Finding> findings)
        {
            object val;
            if (!raw.TryGetValue(key, out val) || val == null || string.Equals(val as string, "", StringComparison.Ordinal))
                return null;
            if (val is bool) {
                findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be an integer, not boolean.", FilePath = sourcePath, Line = line });
                return null;
            }
            if (val is long lv) {
                if (lv < 0L) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be >= 0.", FilePath = sourcePath, Line = line });
                    return null;
                }
                return lv;
            }
            if (val is int iv) {
                if (iv < 0) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be >= 0.", FilePath = sourcePath, Line = line });
                    return null;
                }
                return iv;
            }
            if (val is string s) {
                string t = s.Trim();
                long parsed;
                if (!NonNegIntRegex.IsMatch(t) || !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) {
                    findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be a non-negative integer.", FilePath = sourcePath, Line = line });
                    return null;
                }
                return parsed;
            }
            findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be an integer.", FilePath = sourcePath, Line = line });
            return null;
        }

        static bool? OptBool(Dictionary<string, object> raw, string key, string sourcePath, int line, List<K13Finding> findings)
        {
            object val;
            if (!raw.TryGetValue(key, out val) || val == null) return null;
            if (val is bool b) return b;
            if (val is string s) {
                string low = s.Trim().ToLowerInvariant();
                if (low.Length == 0) return null;
                if (low == "true" || low == "1" || low == "yes") return true;
                if (low == "false" || low == "0" || low == "no") return false;
            }
            findings.Add(new K13Finding { RuleId = "LCH002", Message = "Field '" + key + "' must be a boolean.", FilePath = sourcePath, Line = line });
            return null;
        }

        static bool TryParseFiniteNonNegDouble(object val, string fieldName, out double num, out string error)
        {
            num = 0.0;
            error = null;
            if (val is bool) { error = "Field '" + fieldName + "' must be numeric, not boolean."; return false; }
            if (val is long lv) num = lv;
            else if (val is int iv) num = iv;
            else if (val is double dv) num = dv;
            else if (val is float fv) num = fv;
            else if (val is string s) {
                string t = s.Trim();
                if (t.Length == 0) { error = "Field '" + fieldName + "' is empty."; return false; }
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) {
                    error = "Field '" + fieldName + "' is not a valid number: '" + t + "'.";
                    return false;
                }
            } else {
                error = "Field '" + fieldName + "' must be numeric.";
                return false;
            }
            if (!K13Constants.IsFiniteDouble(num)) { error = "Field '" + fieldName + "' must be finite."; return false; }
            if (num < 0.0) { error = "Field '" + fieldName + "' must be >= 0."; return false; }
            return true;
        }

        static bool IsCleanStr(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (!string.Equals(s, s.Trim(), StringComparison.Ordinal)) return false;
            for (int i = 0; i < s.Length; i++) {
                if (s[i] < 32) return false;
            }
            return true;
        }

        static string GetStr(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict.TryGetValue(key, out val) ? val as string : null;
        }

        static int FindLine(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 1;
            int line = 1;
            int start = 0;
            while (start <= text.Length) {
                int nl = text.IndexOf('\n', start);
                int end = nl < 0 ? text.Length : nl;
                if (text.IndexOf(needle, start, end - start, StringComparison.Ordinal) >= 0)
                    return line;
                if (nl < 0) break;
                start = nl + 1;
                line++;
            }
            return 1;
        }

        static string FormatBucket(Dictionary<string, string> bucket)
        {
            return "(" + string.Join(", ", K13Constants.BucketKeyFields.Select(k => k + "=" + (bucket.ContainsKey(k) ? bucket[k] : ""))) + ")";
        }

        static List<string> DescribeBucketDiff(Dictionary<string, string> cand, Dictionary<string, string> baseB)
        {
            var diffs = new List<string>();
            for (int i = 0; i < K13Constants.BucketKeyFields.Length; i++) {
                string k = K13Constants.BucketKeyFields[i];
                string cv = cand.ContainsKey(k) ? cand[k] : "";
                string bv = baseB.ContainsKey(k) ? baseB[k] : "";
                if (!string.Equals(cv, bv, StringComparison.Ordinal))
                    diffs.Add(k + ": cand='" + cv + "' != base='" + bv + "'");
            }
            return diffs;
        }

        static List<List<string>> ParseCsvRows(string text)
        {
            var rows = new List<List<string>>();
            var curRow = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            int i = 0;
            while (i < text.Length) {
                char c = text[i++];
                if (inQuotes) {
                    if (c == '"') {
                        if (i < text.Length && text[i] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    } else {
                        field.Append(c);
                    }
                } else {
                    if (c == '"') inQuotes = true;
                    else if (c == ',') { curRow.Add(field.ToString()); field.Clear(); }
                    else if (c == '\r') {
                        if (i < text.Length && text[i] == '\n') i++;
                        curRow.Add(field.ToString()); field.Clear();
                        rows.Add(curRow); curRow = new List<string>();
                    } else if (c == '\n') {
                        curRow.Add(field.ToString()); field.Clear();
                        rows.Add(curRow); curRow = new List<string>();
                    } else {
                        field.Append(c);
                    }
                }
            }
            if (field.Length > 0 || curRow.Count > 0) {
                curRow.Add(field.ToString());
                rows.Add(curRow);
            }
            return rows;
        }
    }

    // =========================================================================
    // Part 2B — K13 Streaming FP64 KL-Divergence Gate (KLG001-KLG005)
    // =========================================================================

    internal sealed class K13KlGateOptions
    {
        internal string Profile { get; set; } = "k13"; // "k13" | "gate3"
        internal int? ExpectedNTokens { get; set; }
        internal int[] TargetTokens { get; set; }
        internal double? MaxKl { get; set; }
        internal double? MaxTokenKl { get; set; }
        internal int? MaxNdif { get; set; }
        internal double? MinTop1 { get; set; }
        internal double? MaxDeltaPpl { get; set; }
        internal double? MaxRelDeltaPplPct { get; set; }
        internal string RefLabel { get; set; } = "ref.f32";
        internal string CandLabel { get; set; } = "cand.f32";
    }

    internal sealed class K13KlMismatch
    {
        internal int TokenIndex { get; set; }
        internal int RefId { get; set; }
        internal int CandId { get; set; }
    }

    internal sealed class K13KlGateResult
    {
        internal bool Passed { get; set; }
        internal string Profile { get; set; } = "k13";
        internal int VocabSize { get; set; }
        internal int NTokens { get; set; }
        internal double KlMean { get; set; }
        internal double KlMax { get; set; }
        internal int KlMaxTokenIndex { get; set; }
        internal double KlP95 { get; set; }
        internal int Top1AgreeCount { get; set; }
        internal double Top1Agreement { get; set; }
        internal int Ndiff { get; set; }
        internal K13KlMismatch FirstMismatch { get; set; }
        internal string PplMode { get; set; } = "ref_argmax_tokens";
        internal double PplRef { get; set; }
        internal double PplCand { get; set; }
        internal double AbsDeltaPpl { get; set; }
        internal double RelDeltaPplPct { get; set; }
        internal double MaxAbsLogitDiff { get; set; }
        internal double RmseLogitDiff { get; set; }
        internal K13Finding[] Findings { get; set; } = Array.Empty<K13Finding>();
        internal string SarifJson { get; set; } = "";
    }

    internal static class K13KlGateEvaluator
    {
        internal static readonly K13RuleMeta[] Rules = {
            new K13RuleMeta { Id = "KLG001", Name = "KlDivergenceThresholdExceeded", ShortDescription = "FP64-accumulated KL(f32_ref || cand) exceeds the configured threshold.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "KLG002", Name = "NonFiniteOrCorruptLogits", ShortDescription = "NaN, Inf, non-finite softmax/normalization, negative KL anomaly, or overflowing PPL detected.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "KLG003", Name = "BufferShapeOrTruncationError", ShortDescription = "Missing file, empty buffer, non-float32-aligned truncation, shape mismatch, or invalid target tokens.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "KLG004", Name = "GreedyParityMismatch", ShortDescription = "Greedy argmax mismatch count (ndiff) or top-1 agreement violates gate policy.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "KLG005", Name = "PerplexityDeltaExceeded", ShortDescription = "|delta_PPL| or relative delta_PPL (%) exceeds configured threshold.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" }
        };

        // Exact Shewchuk partial-sum accumulator matching Python math.fsum semantics.
        internal static double Fsum(IList<double> values)
        {
            var partials = new List<double>();
            for (int v = 0; v < values.Count; v++) {
                double x = values[v];
                if (!K13Constants.IsFiniteDouble(x)) return x;
                int i = 0;
                for (int j = 0; j < partials.Count; j++) {
                    double y = partials[j];
                    if (Math.Abs(x) < Math.Abs(y)) {
                        double tmp = x; x = y; y = tmp;
                    }
                    double hi = x + y;
                    double lo = y - (hi - x);
                    if (lo != 0.0)
                        partials[i++] = lo;
                    x = hi;
                }
                if (i < partials.Count)
                    partials.RemoveRange(i, partials.Count - i);
                if (x != 0.0)
                    partials.Add(x);
            }
            double sum = 0.0;
            for (int j = partials.Count - 1; j >= 0; j--)
                sum += partials[j];
            return sum;
        }

        internal static K13KlGateResult EvaluateArrays(
            float[] refLogits,
            float[] candLogits,
            int vocabSize,
            K13KlGateOptions options = null)
        {
            byte[] refBytes = FloatsToLeBytes(refLogits);
            byte[] candBytes = FloatsToLeBytes(candLogits);
            using (var rs = new MemoryStream(refBytes, writable: false))
            using (var cs = new MemoryStream(candBytes, writable: false)) {
                return EvaluateStreams(rs, cs, vocabSize, options);
            }
        }

        internal static K13KlGateResult EvaluateFiles(
            string refPath,
            string candPath,
            int vocabSize,
            K13KlGateOptions options = null)
        {
            var opts = options ?? new K13KlGateOptions();
            string refLabel = string.IsNullOrEmpty(opts.RefLabel) ? refPath : opts.RefLabel;
            string candLabel = string.IsNullOrEmpty(opts.CandLabel) ? candPath : opts.CandLabel;
            var effOpts = CloneOptions(opts, refLabel, candLabel);
            var findings = new List<K13Finding>();

            if (vocabSize <= 0) {
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "vocab_size must be > 0 (got " + vocabSize + ").", FilePath = refLabel });
                return BuildFail(effOpts.Profile, vocabSize, findings);
            }
            if (string.IsNullOrEmpty(refPath) || !File.Exists(refPath))
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "ref buffer file does not exist.", FilePath = refLabel });
            if (string.IsNullOrEmpty(candPath) || !File.Exists(candPath))
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "cand buffer file does not exist.", FilePath = candLabel });
            if (findings.Count > 0) return BuildFail(effOpts.Profile, vocabSize, findings);

            using (var rs = File.OpenRead(refPath))
            using (var cs = File.OpenRead(candPath)) {
                return EvaluateStreams(rs, cs, vocabSize, effOpts);
            }
        }

        internal static K13KlGateResult EvaluateStreams(
            Stream refStream,
            Stream candStream,
            int vocabSize,
            K13KlGateOptions options = null)
        {
            var opts = options ?? new K13KlGateOptions();
            string profile = string.Equals(opts.Profile, "gate3", StringComparison.OrdinalIgnoreCase) ? "gate3" : "k13";
            int maxNdif = opts.MaxNdif.HasValue ? opts.MaxNdif.Value : 0;
            double maxKl = opts.MaxKl.HasValue
                ? opts.MaxKl.Value
                : (profile == "gate3" ? K13Constants.DefaultGate3MaxKl : K13Constants.DefaultK13MaxKl);
            double? maxRelPpl = opts.MaxRelDeltaPplPct.HasValue
                ? opts.MaxRelDeltaPplPct
                : (profile == "gate3" ? (double?)K13Constants.DefaultGate3MaxRelPplPct : null);
            double minTop1 = opts.MinTop1.HasValue
                ? opts.MinTop1.Value
                : (profile == "gate3" ? (maxNdif == 0 ? 1.0 : K13Constants.DefaultGate3MinTop1) : (maxNdif == 0 ? 1.0 : 0.0));

            string refLabel = opts.RefLabel ?? "ref.f32";
            string candLabel = opts.CandLabel ?? "cand.f32";
            var findings = new List<K13Finding>();

            if (vocabSize <= 0) {
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "vocab_size must be > 0 (got " + vocabSize + ").", FilePath = refLabel });
                return BuildFail(profile, vocabSize, findings);
            }
            if (!K13Constants.IsFiniteDouble(maxKl) || maxKl < 0.0 ||
                maxNdif < 0 ||
                !K13Constants.IsFiniteDouble(minTop1) || minTop1 < 0.0 || minTop1 > 1.0 ||
                (opts.MaxTokenKl.HasValue && (!K13Constants.IsFiniteDouble(opts.MaxTokenKl.Value) || opts.MaxTokenKl.Value < 0.0)) ||
                (opts.MaxDeltaPpl.HasValue && (!K13Constants.IsFiniteDouble(opts.MaxDeltaPpl.Value) || opts.MaxDeltaPpl.Value < 0.0)) ||
                (maxRelPpl.HasValue && (!K13Constants.IsFiniteDouble(maxRelPpl.Value) || maxRelPpl.Value < 0.0))) {
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "Invalid KL gate threshold parameter.", FilePath = refLabel });
                return BuildFail(profile, vocabSize, findings);
            }
            if (refStream == null || candStream == null) {
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "ref and cand streams must be non-null.", FilePath = refLabel });
                return BuildFail(profile, vocabSize, findings);
            }

            long refSize = refStream.Length;
            long candSize = candStream.Length;
            long rowBytes = (long)vocabSize * 4L;

            CheckBufferSize("ref", refLabel, refSize, rowBytes, findings);
            CheckBufferSize("cand", candLabel, candSize, rowBytes, findings);
            if (refSize != candSize)
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "Buffer byte-size mismatch: ref=" + refSize + " B != cand=" + candSize + " B.", FilePath = candLabel });
            if (findings.Count > 0)
                return BuildFail(profile, vocabSize, findings);

            int nTokens = (int)(refSize / rowBytes);
            if (opts.ExpectedNTokens.HasValue && nTokens != opts.ExpectedNTokens.Value) {
                findings.Add(new K13Finding { RuleId = "KLG003", Message = "Token count mismatch: buffer contains " + nTokens + " tokens, expected " + opts.ExpectedNTokens.Value + ".", FilePath = refLabel });
                return BuildFail(profile, vocabSize, findings);
            }

            string pplMode = "ref_argmax_tokens";
            if (opts.TargetTokens != null) {
                if (opts.TargetTokens.Length != nTokens) {
                    findings.Add(new K13Finding { RuleId = "KLG003", Message = "target_tokens length " + opts.TargetTokens.Length + " does not match logit n_tokens " + nTokens + ".", FilePath = refLabel });
                    return BuildFail(profile, vocabSize, findings);
                }
                for (int i = 0; i < opts.TargetTokens.Length; i++) {
                    if (opts.TargetTokens[i] < 0 || opts.TargetTokens[i] >= vocabSize) {
                        findings.Add(new K13Finding { RuleId = "KLG003", Message = "target_tokens[" + i + "]=" + opts.TargetTokens[i] + " out of bounds for vocab_size=" + vocabSize + ".", FilePath = refLabel });
                        return BuildFail(profile, vocabSize, findings);
                    }
                }
                pplMode = "target_tokens";
            }

            var refBuf = new byte[rowBytes];
            var candBuf = new byte[rowBytes];
            var pLogits = new double[vocabSize];
            var qLogits = new double[vocabSize];
            var logP = new double[vocabSize];
            var probsP = new double[vocabSize];
            var logQ = new double[vocabSize];
            var probsQ = new double[vocabSize];

            var klValues = new List<double>(nTokens);
            var refNlls = new List<double>(nTokens);
            var candNlls = new List<double>(nTokens);
            var sqErrors = new List<double>(nTokens);
            var rowKlTerms = new List<double>(vocabSize);
            var rowSqTerms = new List<double>(vocabSize);

            double maxAbsDiff = 0.0;
            int top1Agree = 0;
            K13KlMismatch firstMismatch = null;
            int maxKlTokenIdx = 0;
            double maxKlVal = -1.0;

            for (int t = 0; t < nTokens; t++) {
                if (!ReadExact(refStream, refBuf) || !ReadExact(candStream, candBuf)) {
                    findings.Add(new K13Finding { RuleId = "KLG003", Message = "Unexpected EOF while reading float32 row " + t + "/" + nTokens + ".", FilePath = candLabel });
                    return BuildFail(profile, vocabSize, findings);
                }
                for (int v = 0; v < vocabSize; v++) {
                    pLogits[v] = BitConverter.ToSingle(refBuf, v * 4);
                    qLogits[v] = BitConverter.ToSingle(candBuf, v * 4);
                }

                int argmaxP;
                var errP = StableLogSoftmaxFp64(pLogits, "ref", t, refLabel, logP, probsP, out argmaxP);
                if (errP != null) { findings.Add(errP); return BuildFail(profile, vocabSize, findings); }

                int argmaxQ;
                var errQ = StableLogSoftmaxFp64(qLogits, "cand", t, candLabel, logQ, probsQ, out argmaxQ);
                if (errQ != null) { findings.Add(errQ); return BuildFail(profile, vocabSize, findings); }

                rowKlTerms.Clear();
                rowSqTerms.Clear();
                for (int v = 0; v < vocabSize; v++) {
                    double diff = Math.Abs(pLogits[v] - qLogits[v]);
                    if (diff > maxAbsDiff) maxAbsDiff = diff;
                    rowSqTerms.Add(diff * diff);
                    double pv = probsP[v];
                    if (pv > 0.0) {
                        double term = pv * (logP[v] - logQ[v]);
                        if (!K13Constants.IsFiniteDouble(term)) {
                            findings.Add(new K13Finding { RuleId = "KLG002", Message = "Non-finite KL term at token=" + t + ", vocab=" + v + ".", FilePath = candLabel });
                            return BuildFail(profile, vocabSize, findings);
                        }
                        rowKlTerms.Add(term);
                    }
                }

                double klT = Fsum(rowKlTerms);
                if (!K13Constants.IsFiniteDouble(klT)) {
                    findings.Add(new K13Finding { RuleId = "KLG002", Message = "Non-finite row KL divergence at token=" + t + ".", FilePath = candLabel });
                    return BuildFail(profile, vocabSize, findings);
                }
                if (klT < K13Constants.NegKlAnomalyTol) {
                    findings.Add(new K13Finding { RuleId = "KLG002", Message = "Negative KL divergence anomaly at token=" + t + ": KL=" + klT.ToString("G12", CultureInfo.InvariantCulture) + ".", FilePath = candLabel });
                    return BuildFail(profile, vocabSize, findings);
                }
                if (klT < 0.0) klT = 0.0;

                klValues.Add(klT);
                if (klT > maxKlVal) { maxKlVal = klT; maxKlTokenIdx = t; }
                sqErrors.Add(Fsum(rowSqTerms));

                if (argmaxP == argmaxQ) top1Agree++;
                else if (firstMismatch == null) firstMismatch = new K13KlMismatch { TokenIndex = t, RefId = argmaxP, CandId = argmaxQ };

                int evalTid = opts.TargetTokens != null ? opts.TargetTokens[t] : argmaxP;
                refNlls.Add(-logP[evalTid]);
                candNlls.Add(-logQ[evalTid]);
            }

            double meanKl = Fsum(klValues) / nTokens;
            var sortedKl = new List<double>(klValues);
            sortedKl.Sort();
            double p95Kl = Percentile(sortedKl, 95.0);
            int ndiff = nTokens - top1Agree;
            double top1Agreement = (double)top1Agree / nTokens;
            double rmse = Math.Sqrt(Fsum(sqErrors) / ((double)nTokens * vocabSize));

            double meanRefNll = Fsum(refNlls) / nTokens;
            double meanCandNll = Fsum(candNlls) / nTokens;
            double pplRef = Math.Exp(meanRefNll);
            double pplCand = Math.Exp(meanCandNll);
            if (!K13Constants.IsFiniteDouble(pplRef) || !K13Constants.IsFiniteDouble(pplCand) || pplRef <= 0.0) {
                findings.Add(new K13Finding { RuleId = "KLG002", Message = "Non-finite or overflowing perplexity.", FilePath = candLabel });
                return BuildFail(profile, vocabSize, findings);
            }

            double absDeltaPpl = Math.Abs(pplCand - pplRef);
            double relDeltaPplPct = 100.0 * (pplCand - pplRef) / pplRef;

            if (meanKl > maxKl) {
                findings.Add(new K13Finding {
                    RuleId = "KLG001",
                    Message = "mean KL(f32_ref || cand)=" + meanKl.ToString("G6", CultureInfo.InvariantCulture) + " > threshold=" + maxKl.ToString("G6", CultureInfo.InvariantCulture) +
                        " (max_kl=" + maxKlVal.ToString("G6", CultureInfo.InvariantCulture) + " at token=" + maxKlTokenIdx + ").",
                    FilePath = candLabel
                });
            }
            if (opts.MaxTokenKl.HasValue && maxKlVal > opts.MaxTokenKl.Value) {
                findings.Add(new K13Finding {
                    RuleId = "KLG001",
                    Message = "max per-token KL=" + maxKlVal.ToString("G6", CultureInfo.InvariantCulture) + " at token=" + maxKlTokenIdx +
                        " > max_token_kl=" + opts.MaxTokenKl.Value.ToString("G6", CultureInfo.InvariantCulture) + ".",
                    FilePath = candLabel
                });
            }
            if (ndiff > maxNdif) {
                string mm = firstMismatch != null
                    ? " (first mismatch at token=" + firstMismatch.TokenIndex + ": ref=" + firstMismatch.RefId + " != cand=" + firstMismatch.CandId + ")"
                    : "";
                findings.Add(new K13Finding {
                    RuleId = "KLG004",
                    Message = "Greedy parity failed: ndiff=" + ndiff + " > max_ndiff=" + maxNdif + ", top1=" + (top1Agreement * 100.0).ToString("0.0000", CultureInfo.InvariantCulture) + "%" + mm + ".",
                    FilePath = candLabel
                });
            }
            if (top1Agreement < minTop1) {
                findings.Add(new K13Finding {
                    RuleId = "KLG004",
                    Message = "Top-1 agreement " + (top1Agreement * 100.0).ToString("0.0000", CultureInfo.InvariantCulture) + "% < min_top1=" + (minTop1 * 100.0).ToString("0.0000", CultureInfo.InvariantCulture) + "%.",
                    FilePath = candLabel
                });
            }
            if (opts.MaxDeltaPpl.HasValue && absDeltaPpl > opts.MaxDeltaPpl.Value) {
                findings.Add(new K13Finding {
                    RuleId = "KLG005",
                    Message = "|delta_PPL|=" + absDeltaPpl.ToString("G6", CultureInfo.InvariantCulture) + " > max_delta_ppl=" + opts.MaxDeltaPpl.Value.ToString("G6", CultureInfo.InvariantCulture) + ".",
                    FilePath = candLabel
                });
            }
            if (maxRelPpl.HasValue && Math.Abs(relDeltaPplPct) > maxRelPpl.Value) {
                findings.Add(new K13Finding {
                    RuleId = "KLG005",
                    Message = "|delta_PPL%|=" + Math.Abs(relDeltaPplPct).ToString("0.0000", CultureInfo.InvariantCulture) + "% > max_rel_delta_ppl_pct=" + maxRelPpl.Value.ToString("0.0000", CultureInfo.InvariantCulture) + "%.",
                    FilePath = candLabel
                });
            }

            return new K13KlGateResult {
                Passed = findings.Count == 0,
                Profile = profile,
                VocabSize = vocabSize,
                NTokens = nTokens,
                KlMean = meanKl,
                KlMax = maxKlVal,
                KlMaxTokenIndex = maxKlTokenIdx,
                KlP95 = p95Kl,
                Top1AgreeCount = top1Agree,
                Top1Agreement = top1Agreement,
                Ndiff = ndiff,
                FirstMismatch = firstMismatch,
                PplMode = pplMode,
                PplRef = pplRef,
                PplCand = pplCand,
                AbsDeltaPpl = absDeltaPpl,
                RelDeltaPplPct = relDeltaPplPct,
                MaxAbsLogitDiff = maxAbsDiff,
                RmseLogitDiff = rmse,
                Findings = findings.ToArray(),
                SarifJson = K13SarifBuilder.BuildJson(K13Constants.KlGateToolName, K13Constants.ToolVersion, Rules, findings)
            };
        }

        static void CheckBufferSize(string label, string path, long size, long rowBytes, List<K13Finding> findings)
        {
            if (size == 0L)
                findings.Add(new K13Finding { RuleId = "KLG003", Message = label + " buffer is empty (0 bytes).", FilePath = path });
            else if (size % 4L != 0L)
                findings.Add(new K13Finding { RuleId = "KLG003", Message = label + " buffer size (" + size + " B) is truncated (not a multiple of 4 bytes/float32).", FilePath = path });
            else if (size % rowBytes != 0L)
                findings.Add(new K13Finding { RuleId = "KLG003", Message = label + " buffer size (" + size + " B) is not an exact multiple of vocab_size*4 (" + rowBytes + " B).", FilePath = path });
        }

        static K13Finding StableLogSoftmaxFp64(
            double[] logits,
            string label,
            int tokenIdx,
            string srcPath,
            double[] logProbs,
            double[] probs,
            out int argmaxIdx)
        {
            argmaxIdx = 0;
            double maxVal = logits[0];
            for (int i = 0; i < logits.Length; i++) {
                double val = logits[i];
                if (!K13Constants.IsFiniteDouble(val)) {
                    return new K13Finding { RuleId = "KLG002", Message = "Non-finite " + label + " logit at token=" + tokenIdx + ", vocab=" + i + ".", FilePath = srcPath };
                }
                if (val > maxVal) { maxVal = val; argmaxIdx = i; }
            }

            var expShifted = new double[logits.Length];
            for (int i = 0; i < logits.Length; i++) {
                double diff = logits[i] - maxVal;
                if (!K13Constants.IsFiniteDouble(diff))
                    return new K13Finding { RuleId = "KLG002", Message = "Non-finite shifted " + label + " logit at token=" + tokenIdx + ", vocab=" + i + ".", FilePath = srcPath };
                double e = Math.Exp(diff);
                if (!K13Constants.IsFiniteDouble(e))
                    return new K13Finding { RuleId = "KLG002", Message = "Non-finite exp() in " + label + " softmax at token=" + tokenIdx + ", vocab=" + i + ".", FilePath = srcPath };
                expShifted[i] = e;
            }

            double z = Fsum(expShifted);
            if (!K13Constants.IsFiniteDouble(z) || z <= 0.0)
                return new K13Finding { RuleId = "KLG002", Message = "Non-finite or non-positive softmax denominator in " + label + " at token=" + tokenIdx + ".", FilePath = srcPath };

            double logZ = maxVal + Math.Log(z);
            if (!K13Constants.IsFiniteDouble(logZ))
                return new K13Finding { RuleId = "KLG002", Message = "Non-finite log-sum-exp in " + label + " at token=" + tokenIdx + ".", FilePath = srcPath };

            for (int i = 0; i < logits.Length; i++) {
                double lp = logits[i] - logZ;
                if (!K13Constants.IsFiniteDouble(lp))
                    return new K13Finding { RuleId = "KLG002", Message = "Non-finite log-prob in " + label + " at token=" + tokenIdx + ".", FilePath = srcPath };
                double p = Math.Exp(lp);
                if (!K13Constants.IsFiniteDouble(p) || p < 0.0)
                    return new K13Finding { RuleId = "KLG002", Message = "Non-finite prob in " + label + " at token=" + tokenIdx + ".", FilePath = srcPath };
                logProbs[i] = lp;
                probs[i] = p;
            }

            double probSum = Fsum(probs);
            if (!K13Constants.IsFiniteDouble(probSum) || Math.Abs(probSum - 1.0) > K13Constants.ProbSumTol)
                return new K13Finding { RuleId = "KLG002", Message = "Softmax probability sum failed normalization in " + label + " at token=" + tokenIdx + ": sum=" + probSum.ToString("G15", CultureInfo.InvariantCulture) + ".", FilePath = srcPath };
            return null;
        }

        static double Percentile(List<double> sortedVals, double pct)
        {
            if (sortedVals.Count == 0) return 0.0;
            if (sortedVals.Count == 1) return sortedVals[0];
            double rank = (pct / 100.0) * (sortedVals.Count - 1);
            int lo = (int)Math.Floor(rank);
            int hi = (int)Math.Ceiling(rank);
            if (lo == hi) return sortedVals[lo];
            double frac = rank - lo;
            return sortedVals[lo] * (1.0 - frac) + sortedVals[hi] * frac;
        }

        static bool ReadExact(Stream s, byte[] buf)
        {
            int offset = 0;
            while (offset < buf.Length) {
                int r = s.Read(buf, offset, buf.Length - offset);
                if (r <= 0) return false;
                offset += r;
            }
            return true;
        }

        static byte[] FloatsToLeBytes(float[] arr)
        {
            if (arr == null || arr.Length == 0) return Array.Empty<byte>();
            byte[] bytes = new byte[arr.Length * 4];
            Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        static K13KlGateOptions CloneOptions(K13KlGateOptions src, string refLabel, string candLabel)
        {
            return new K13KlGateOptions {
                Profile = src.Profile,
                ExpectedNTokens = src.ExpectedNTokens,
                TargetTokens = src.TargetTokens,
                MaxKl = src.MaxKl,
                MaxTokenKl = src.MaxTokenKl,
                MaxNdif = src.MaxNdif,
                MinTop1 = src.MinTop1,
                MaxDeltaPpl = src.MaxDeltaPpl,
                MaxRelDeltaPplPct = src.MaxRelDeltaPplPct,
                RefLabel = refLabel,
                CandLabel = candLabel
            };
        }

        static K13KlGateResult BuildFail(string profile, int vocabSize, List<K13Finding> findings)
        {
            return new K13KlGateResult {
                Passed = false,
                Profile = profile,
                VocabSize = vocabSize,
                Findings = findings.ToArray(),
                SarifJson = K13SarifBuilder.BuildJson(K13Constants.KlGateToolName, K13Constants.ToolVersion, Rules, findings)
            };
        }
    }

    // =========================================================================
    // Part 2C — K13 Contrib-Kit Validator & Intel KB 000103639 Disambiguator
    // =========================================================================

    internal sealed class K13SkuSpec
    {
        internal string Canonical { get; set; } = "";
        internal string DisplayName { get; set; } = "";
        internal string Die { get; set; } = "";
        internal HashSet<string> ExpectedPciIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> UnverifiedPciIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal HashSet<int> ExpectedXeCores { get; set; }
        internal HashSet<int> NominalVramGb { get; set; }
        internal int? RefTbpW { get; set; }
        internal bool SharedPciId { get; set; }
        internal bool IsIgpu { get; set; }
    }

    internal sealed class K13B65DisambiguationRequest
    {
        internal string ClaimedSku { get; set; } = "B65 Super";
        internal string PciId { get; set; } = "8086:e222";
        internal string DeviceName { get; set; }
        internal int? XeCoreCount { get; set; }
        internal double? PowerLimitW { get; set; }
        internal string SubsystemId { get; set; }
        internal string FirmwareVersion { get; set; }
        internal string VbiosVersion { get; set; }
        internal bool IsTemplate { get; set; }
    }

    internal sealed class K13B65DisambiguationResult
    {
        internal bool Disambiguated { get; set; }
        internal string ResolvedClassification { get; set; } = "ambiguous_8086_e222";
        internal string KbReference { get; set; } = K13Constants.IntelKbB65Super;
        internal int SignalCount { get; set; }
        internal string[] EvidenceSignals { get; set; } = Array.Empty<string>();
        internal K13Finding[] Findings { get; set; } = Array.Empty<K13Finding>();
        internal string Diagnostic { get; set; } = "";
    }

    internal sealed class K13ContribValidationResult
    {
        internal bool Passed { get; set; }
        internal int ErrorCount { get; set; }
        internal int WarningCount { get; set; }
        internal K13Finding[] Findings { get; set; } = Array.Empty<K13Finding>();
        internal string SarifJson { get; set; } = "";
    }

    internal static class K13ContribRolloutValidator
    {
        internal static readonly K13RuleMeta[] Rules = {
            new K13RuleMeta { Id = "CTR001", Name = "SchemaOrRequiredFieldError", ShortDescription = "Malformed JSON, duplicate key, unknown SKU, missing field, or invalid gpu_guard/hash metadata.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "CTR002", Name = "PiiOrSecretLeakDetected", ShortDescription = "Username, hostname, home path, email, IP/MAC, env dump, API key, or room secret leak detected.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/BACKLOG_2027.md", DefaultLevel = "error" },
            new K13RuleMeta { Id = "CTR003", Name = "PciIdOrB65SuperDisambiguationError", ShortDescription = "PCI ID mismatch or missing >200 W / SSID / firmware disambiguation on shared 8086:e222 (Intel KB 000103639).", HelpUri = "https://www.intel.com/content/www/us/en/support/articles/000103639/graphics.html", DefaultLevel = "error" },
            new K13RuleMeta { Id = "CTR004", Name = "SiliconHonestyViolation", ShortDescription = "is_silicon_verified, estimate_source, silicon_kind, fault delta, or throughput fields violate honesty rules.", HelpUri = "https://github.com/steveseguin/b70-optimization-lab/blob/main/research/spec_b65_super_and_bline_parity_2027.md", DefaultLevel = "error" }
        };

        internal static readonly Dictionary<string, K13SkuSpec> SkuSpecs = new Dictionary<string, K13SkuSpec>(StringComparer.Ordinal) {
            ["B580"] = new K13SkuSpec { Canonical = "B580", DisplayName = "Intel Arc B580 (12 GB)", Die = "bmg_g21", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e20b" }, ExpectedXeCores = new HashSet<int> { 20 }, NominalVramGb = new HashSet<int> { 12 }, RefTbpW = 190 },
            ["B50"] = new K13SkuSpec { Canonical = "B50", DisplayName = "Intel Arc Pro B50 (16 GB)", Die = "bmg_g21", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e212" }, ExpectedXeCores = new HashSet<int> { 16 }, NominalVramGb = new HashSet<int> { 16 }, RefTbpW = 70 },
            ["B60"] = new K13SkuSpec { Canonical = "B60", DisplayName = "Intel Arc Pro B60 (24 GB)", Die = "bmg_g21", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e211" }, ExpectedXeCores = new HashSet<int> { 20 }, NominalVramGb = new HashSet<int> { 24 }, RefTbpW = 200 },
            ["B65"] = new K13SkuSpec { Canonical = "B65", DisplayName = "Intel Arc Pro B65 (32 GB)", Die = "bmg_g31", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e222" }, ExpectedXeCores = new HashSet<int> { 20 }, NominalVramGb = new HashSet<int> { 32 }, RefTbpW = 200, SharedPciId = true },
            ["B65 Super"] = new K13SkuSpec { Canonical = "B65 Super", DisplayName = "Intel Arc Pro B65 Super (32 GB)", Die = "bmg_g31", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e222" }, UnverifiedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:e220", "8086:e221" }, ExpectedXeCores = new HashSet<int> { 20 }, NominalVramGb = new HashSet<int> { 32 }, RefTbpW = 260, SharedPciId = true },
            ["A770"] = new K13SkuSpec { Canonical = "A770", DisplayName = "Intel Arc A770 (8/16 GB)", Die = "acm_g10", ExpectedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:56a0" }, UnverifiedPciIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "8086:5690" }, ExpectedXeCores = new HashSet<int> { 32 }, NominalVramGb = new HashSet<int> { 8, 16 }, RefTbpW = 225 },
            ["B390"] = new K13SkuSpec { Canonical = "B390", DisplayName = "Intel Arc B390 (Laptop iGPU)", Die = "xe3_igpu", RefTbpW = null, IsIgpu = true }
        };

        static readonly Dictionary<string, string> SkuAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["b580"] = "B580", ["arc b580"] = "B580", ["intel arc b580"] = "B580",
            ["b50"] = "B50", ["pro b50"] = "B50", ["arc pro b50"] = "B50", ["intel arc pro b50"] = "B50",
            ["b60"] = "B60", ["pro b60"] = "B60", ["arc pro b60"] = "B60", ["intel arc pro b60"] = "B60",
            ["b65"] = "B65", ["pro b65"] = "B65", ["arc pro b65"] = "B65", ["intel arc pro b65"] = "B65",
            ["b65 super"] = "B65 Super", ["b65_super"] = "B65 Super", ["b65-super"] = "B65 Super",
            ["pro b65 super"] = "B65 Super", ["arc pro b65 super"] = "B65 Super", ["intel arc pro b65 super"] = "B65 Super",
            ["a770"] = "A770", ["arc a770"] = "A770", ["intel arc a770"] = "A770",
            ["b390"] = "B390", ["arc b390"] = "B390", ["intel arc b390"] = "B390"
        };

        static readonly HashSet<string> AllowedStatuses = new HashSet<string>(StringComparer.Ordinal) { "template", "pending_silicon", "submitted", "verified", "N/A" };
        static readonly HashSet<string> AllowedEstimateSources = new HashSet<string>(StringComparer.Ordinal) { "none", "heuristic", "measured" };
        static readonly string[] MetricKeys = { "prefill_tok_s", "decode_tok_s", "prefill_4k_tok_s", "decode_tg_tok_s", "fps" };

        static readonly HashSet<string> RedactedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "", "<redacted>", "redacted", "anonymous", "anon", "<omit>", "omit", "n/a", "none", "null"
        };

        static readonly HashSet<string> PlaceholderHwTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "", "0000:0000", "8086:0000", "ffff:ffff", "unknown", "n/a", "none", "tbd", "todo",
            "placeholder", "<fill>", "<ssid>", "<fw>", "<vbios>", "<redacted>", "redacted"
        };

        static readonly HashSet<string> SensitivePiiKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "username", "user", "user_name", "owner", "author", "login", "whoami", "email", "e_mail",
            "hostname", "host", "host_name", "computer_name", "computername", "machine_name", "fqdn",
            "node_name", "home", "home_dir", "home_path", "userprofile", "ip", "ip_address", "local_ip",
            "public_ip", "ipv4", "ipv6", "mac", "mac_address", "bssid", "wifi_ssid", "serial",
            "serial_number", "device_uuid", "machine_id", "product_uuid", "room_secret", "room_password",
            "room_pwd", "room_key", "room_token", "room_id_secret", "password", "passwd", "pwd", "secret",
            "api_key", "auth_token", "access_token", "refresh_token", "bearer_token", "token",
            "private_key", "turn_credential", "dtls_privkey"
        };

        static readonly HashSet<string> VersionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "driver_version", "neo_version", "kernel_version", "engine_version",
            "firmware_version", "vbios_version", "schema_version", "os_version", "level_zero_version"
        };

        static readonly HashSet<string> HashKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "sha256", "receipt_sha256", "binary_sha256", "model_sha256", "commit_sha", "git_sha"
        };

        static readonly Regex PciIdRegex = new Regex(@"^[0-9a-f]{4}:[0-9a-f]{4}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex CommitShaRegex = new Regex(@"^[0-9a-f]{7,40}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex Sha256Regex = new Regex(@"^[0-9a-f]{64}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex CapSimRegex = new Regex(@"(cap_sim|vram[-_]?cap|--vram-cap)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static readonly Regex LinuxHomeRegex = new Regex(@"/home/([^/\s""'<>]+)/?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex MacHomeRegex = new Regex(@"/Users/([^/\s""'<>]+)/?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex WinHomeRegex = new Regex(@"[A-Za-z]:\\+Users\\+([^\\/\s""'<>]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex WinHomeFwdRegex = new Regex(@"[A-Za-z]:/Users/([^/\s""'<>]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex RootSshRegex = new Regex(@"/root/\.ssh", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex EmailRegex = new Regex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.Compiled);
        static readonly Regex Ipv4Regex = new Regex(@"\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b", RegexOptions.Compiled);
        static readonly Regex Ipv6Regex = new Regex(@"(?<![A-Za-z0-9:])(?:[0-9a-fA-F]{1,4}:){2,7}[0-9a-fA-F]{0,4}(?![A-Za-z0-9:])|::1\b|fe80::[0-9a-fA-F:]*(?:/\d+)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex MacRegex = new Regex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled);
        static readonly Regex LocalHostRegex = new Regex(@"\b[A-Za-z0-9][A-Za-z0-9\-]*\.(?:local|internal|home\.arpa|lan)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex EnvLeakRegex = new Regex(@"\b(?:USER|USERNAME|LOGNAME|HOME|USERPROFILE|COMPUTERNAME|HOSTNAME)=([^\s;,""']+)", RegexOptions.Compiled);

        static readonly KeyValuePair<string, Regex>[] SecretPatterns = {
            new KeyValuePair<string, Regex>("GitHub token", new Regex(@"(?<![A-Za-z0-9])(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("GitHub fine-grained PAT", new Regex(@"(?<![A-Za-z0-9])github_pat_[A-Za-z0-9_]{20,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("HuggingFace token", new Regex(@"(?<![A-Za-z0-9])hf_[A-Za-z0-9]{20,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("API key (sk-)", new Regex(@"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{16,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("Google API key", new Regex(@"(?<![A-Za-z0-9])AIza[0-9A-Za-z_\-]{30,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("AWS access key", new Regex(@"(?<![A-Za-z0-9])AKIA[0-9A-Z]{16}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("JWT token", new Regex(@"\beyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("Bearer credential", new Regex(@"\bBearer\s+[A-Za-z0-9._\-]{12,}\b", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
            new KeyValuePair<string, Regex>("PEM private key", new Regex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled)),
            new KeyValuePair<string, Regex>("Query/inline secret", new Regex(@"(?:[?&#;\s]|^)(?:room_secret|room_password|room_pwd|room_key|password|passwd|pwd|api_key|auth_token|secret)=[^\s&#""']{4,}", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
            new KeyValuePair<string, Regex>("ninja-p2p room secret URL", new Regex(@"ninja-p2p[^\s]*[?#].*(?:room|pwd|key|secret|pass)=", RegexOptions.Compiled | RegexOptions.IgnoreCase))
        };

        internal static string NormalizeSku(string rawSku)
        {
            if (string.IsNullOrWhiteSpace(rawSku)) return null;
            string cleaned = string.Join(" ", rawSku.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            string canonical;
            return SkuAliases.TryGetValue(cleaned, out canonical) ? canonical : null;
        }

        internal static string ScrubSensitiveText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string outText = text;
            outText = WinHomeRegex.Replace(outText, @"C:\Users\[REDACTED]");
            outText = WinHomeFwdRegex.Replace(outText, "C:/Users/[REDACTED]");
            outText = LinuxHomeRegex.Replace(outText, "/home/[REDACTED]/");
            outText = MacHomeRegex.Replace(outText, "/Users/[REDACTED]/");
            outText = RootSshRegex.Replace(outText, "/root/[REDACTED]");
            for (int i = 0; i < SecretPatterns.Length; i++)
                outText = SecretPatterns[i].Value.Replace(outText, "[REDACTED]");
            outText = EmailRegex.Replace(outText, "[REDACTED_EMAIL]");
            outText = MacRegex.Replace(outText, "[REDACTED_MAC]");
            return outText;
        }

        internal static K13B65DisambiguationResult DisambiguateB65Hardware(K13B65DisambiguationRequest req)
        {
            var findings = new List<K13Finding>();
            if (req == null) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Disambiguation request is null.", FilePath = "hardware" });
                return new K13B65DisambiguationResult {
                    Disambiguated = false,
                    ResolvedClassification = "invalid_request",
                    Findings = findings.ToArray(),
                    Diagnostic = "Disambiguation request is null."
                };
            }

            string sku = NormalizeSku(req.ClaimedSku) ?? req.ClaimedSku ?? "";
            string pciId = (req.PciId ?? "").Trim().ToLowerInvariant();
            string fw = !string.IsNullOrWhiteSpace(req.FirmwareVersion) ? req.FirmwareVersion : req.VbiosVersion;

            if (!string.IsNullOrEmpty(req.DeviceName)) {
                findings.AddRange(ScanTextForPii(req.DeviceName, "hardware.device_name", "hardware", req.DeviceName, false));
            }
            if (!string.IsNullOrEmpty(fw)) {
                findings.AddRange(ScanTextForPii(fw, "hardware.firmware_version", "hardware", fw, true));
            }

            // Never rely on PCI ID or device name alone for 8086:e222!
            if (req.XeCoreCount.HasValue && req.XeCoreCount.Value != 20) {
                string extra = req.XeCoreCount.Value == 32
                    ? " (32 Xe cores is Arc Pro B70 8086:e223, NOT B65/B65 Super!)"
                    : "";
                findings.Add(new K13Finding {
                    RuleId = "CTR003",
                    Message = "hardware.xe_core_count=" + req.XeCoreCount.Value + " does not match expected [20] for " + sku + extra,
                    FilePath = "hardware"
                });
                return new K13B65DisambiguationResult {
                    Disambiguated = false,
                    ResolvedClassification = req.XeCoreCount.Value == 32 ? "wrong_sku_b70_32xe" : "wrong_xe_core_count",
                    Findings = findings.ToArray(),
                    Diagnostic = ScrubSensitiveText(findings[findings.Count - 1].Message)
                };
            }

            if (pciId != "8086:e222") {
                findings.Add(new K13Finding {
                    RuleId = "CTR003",
                    Message = "Expected shared PCI ID 8086:e222 for Arc Pro B65 / B65 Super (Intel KB " + K13Constants.IntelKbB65Super + "), got '" + pciId + "'.",
                    FilePath = "hardware"
                });
                return new K13B65DisambiguationResult {
                    Disambiguated = false,
                    ResolvedClassification = "pci_id_mismatch",
                    Findings = findings.ToArray(),
                    Diagnostic = ScrubSensitiveText(findings[findings.Count - 1].Message)
                };
            }

            bool hasPower = req.PowerLimitW.HasValue && K13Constants.IsFiniteDouble(req.PowerLimitW.Value) && req.PowerLimitW.Value > 200.0;
            bool hasSsid = IsValidSsid(req.SubsystemId);
            bool hasFw = IsConcreteHwStr(fw);

            var evidence = new List<string>();
            if (hasPower) evidence.Add("power_limit_w=" + req.PowerLimitW.Value.ToString("G", CultureInfo.InvariantCulture) + "W (>200W)");
            if (hasSsid) evidence.Add("subsystem_id=" + req.SubsystemId.Trim().ToLowerInvariant());
            if (hasFw) evidence.Add("firmware=" + ScrubSensitiveText(fw.Trim()));

            if (sku == "B65 Super") {
                if (evidence.Count == 0) {
                    string msg = "Intel KB " + K13Constants.IntelKbB65Super + ": PCI ID 8086:e222 is IDENTICAL on B65 and B65 Super. " +
                        "Disambiguation required: provide power_limit_w > 200 W, non-placeholder subsystem_id, or concrete firmware_version/vbios_version.";
                    findings.Add(new K13Finding { RuleId = "CTR003", Message = msg, FilePath = "hardware", Level = req.IsTemplate ? "warning" : "error" });
                    return new K13B65DisambiguationResult {
                        Disambiguated = false,
                        ResolvedClassification = "ambiguous_8086_e222",
                        SignalCount = 0,
                        EvidenceSignals = Array.Empty<string>(),
                        Findings = findings.ToArray(),
                        Diagnostic = ScrubSensitiveText(msg)
                    };
                }
                if (req.PowerLimitW.HasValue && req.PowerLimitW.Value <= 200.0) {
                    findings.Add(new K13Finding {
                        RuleId = "CTR003",
                        Message = "Intel KB " + K13Constants.IntelKbB65Super + ": B65 Super reports power_limit_w=" + req.PowerLimitW.Value.ToString("G", CultureInfo.InvariantCulture) + " W (<=200 W); expected >200 W partner design.",
                        FilePath = "hardware",
                        Level = "warning"
                    });
                }
                if (evidence.Count == 1) {
                    findings.Add(new K13Finding {
                        RuleId = "CTR003",
                        Message = "Intel KB " + K13Constants.IntelKbB65Super + ": 8086:e222 B65 Super disambiguated via single signal (" + evidence[0] + "); recommend recording all three.",
                        FilePath = "hardware",
                        Level = "warning"
                    });
                    return new K13B65DisambiguationResult {
                        Disambiguated = !findings.Any(f => f.Level == "error"),
                        ResolvedClassification = "b65_super_single_signal_warn",
                        SignalCount = 1,
                        EvidenceSignals = evidence.ToArray(),
                        Findings = findings.ToArray(),
                        Diagnostic = ScrubSensitiveText("B65 Super disambiguated via single signal: " + evidence[0])
                    };
                }
                findings.Add(new K13Finding {
                    RuleId = "CTR003",
                    Message = "Intel KB " + K13Constants.IntelKbB65Super + ": shared 8086:e222 verified with " + evidence.Count + " disambiguation signals (" + string.Join(", ", evidence) + ").",
                    FilePath = "hardware",
                    Level = "note"
                });
                return new K13B65DisambiguationResult {
                    Disambiguated = !findings.Any(f => f.Level == "error"),
                    ResolvedClassification = "b65_super_verified_multi_signal",
                    SignalCount = evidence.Count,
                    EvidenceSignals = evidence.ToArray(),
                    Findings = findings.ToArray(),
                    Diagnostic = ScrubSensitiveText("B65 Super verified (" + evidence.Count + " signals): " + string.Join(", ", evidence))
                };
            }

            if (sku == "B65") {
                if (hasPower && !(hasSsid || hasFw)) {
                    string msg = "Intel KB " + K13Constants.IntelKbB65Super + ": standard B65 reports power_limit_w=" + req.PowerLimitW.Value.ToString("G", CultureInfo.InvariantCulture) + " W (>200 W) without subsystem_id/firmware_version disambiguation (may be a B65 Super sharing 8086:e222!).";
                    findings.Add(new K13Finding { RuleId = "CTR003", Message = msg, FilePath = "hardware", Level = "error" });
                    return new K13B65DisambiguationResult {
                        Disambiguated = false,
                        ResolvedClassification = "ambiguous_high_power_b65",
                        SignalCount = 1,
                        EvidenceSignals = evidence.ToArray(),
                        Findings = findings.ToArray(),
                        Diagnostic = ScrubSensitiveText(msg)
                    };
                }
                findings.Add(new K13Finding {
                    RuleId = "CTR003",
                    Message = "Intel KB " + K13Constants.IntelKbB65Super + ": 8086:e222 is shared between standard B65 and B65 Super; record power_limit_w, subsystem_id, and firmware_version.",
                    FilePath = "hardware",
                    Level = hasPower ? "warning" : "note"
                });
                return new K13B65DisambiguationResult {
                    Disambiguated = !findings.Any(f => f.Level == "error"),
                    ResolvedClassification = hasPower ? "b65_high_power_with_metadata_warn" : "b65_base",
                    SignalCount = evidence.Count,
                    EvidenceSignals = evidence.ToArray(),
                    Findings = findings.ToArray(),
                    Diagnostic = ScrubSensitiveText("B65 on shared 8086:e222 (signals=" + evidence.Count + ")")
                };
            }

            findings.Add(new K13Finding { RuleId = "CTR003", Message = "PCI ID 8086:e222 belongs to B65 / B65 Super (Intel KB " + K13Constants.IntelKbB65Super + "), not '" + sku + "'.", FilePath = "hardware" });
            return new K13B65DisambiguationResult {
                Disambiguated = false,
                ResolvedClassification = "unexpected_sku_for_e222",
                Findings = findings.ToArray(),
                Diagnostic = ScrubSensitiveText(findings[findings.Count - 1].Message)
            };
        }

        internal static K13ContribValidationResult ValidateContribJson(
            string rawText,
            string filePath = "contrib.json",
            bool strictWarnings = false)
        {
            var findings = new List<K13Finding>();
            Dictionary<string, object> data;
            try {
                data = K13StrictJsonParser.Parse(rawText) as Dictionary<string, object>;
            } catch (K13StrictJsonParser.StrictJsonException ex) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Invalid JSON in " + filePath + ": " + ex.Message, FilePath = filePath, Line = ex.Line });
                return FinishContrib(findings, strictWarnings);
            } catch (Exception ex) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Invalid JSON in " + filePath + ": " + ex.Message, FilePath = filePath, Line = 1 });
                return FinishContrib(findings, strictWarnings);
            }
            if (data == null) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Top-level JSON in " + filePath + " must be an object.", FilePath = filePath, Line = 1 });
                return FinishContrib(findings, strictWarnings);
            }

            // 1. Recursive Zero-PII & Zero-Secret scan
            ScanPiiRecursive(data, filePath, rawText, "$", findings);

            // 2. Schema & required fields
            string schemaVer = GetStr(data, "schema_version");
            if (!string.Equals(schemaVer, K13Constants.ContribTemplateSchemaVersion, StringComparison.Ordinal))
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "schema_version must be '" + K13Constants.ContribTemplateSchemaVersion + "'.", FilePath = filePath, Line = FindLine(rawText, "\"schema_version\"") });

            string sku = NormalizeSku(GetStr(data, "sku"));
            if (sku == null) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Unknown or missing 'sku'.", FilePath = filePath, Line = FindLine(rawText, "\"sku\"") });
                return FinishContrib(findings, strictWarnings);
            }
            var spec = SkuSpecs[sku];

            string status = GetStr(data, "status");
            if (string.IsNullOrEmpty(status) || !AllowedStatuses.Contains(status)) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Invalid or missing 'status'.", FilePath = filePath, Line = FindLine(rawText, "\"status\"") });
                return FinishContrib(findings, strictWarnings);
            }
            bool isTemplate = status == "template";

            string siliconKind = GetStr(data, "silicon_kind");
            if (string.IsNullOrEmpty(siliconKind) || !K13Constants.AllowedSiliconKinds.Contains(siliconKind))
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Invalid or missing 'silicon_kind'.", FilePath = filePath, Line = FindLine(rawText, "\"silicon_kind\"") });

            bool? isVerified = GetStrictBool(data, "is_silicon_verified");
            if (!isVerified.HasValue)
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "'is_silicon_verified' must be a boolean.", FilePath = filePath, Line = FindLine(rawText, "\"is_silicon_verified\"") });

            string estSrc = GetStr(data, "estimate_source");
            if (string.IsNullOrEmpty(estSrc) || !AllowedEstimateSources.Contains(estSrc))
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Invalid or missing 'estimate_source'.", FilePath = filePath, Line = FindLine(rawText, "\"estimate_source\"") });

            // 3. gpu_guard check
            bool? guardTimedOut = null;
            var gpuGuard = GetDict(data, "gpu_guard");
            if (gpuGuard == null) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Missing required 'gpu_guard' object (timeout_s, timed_out).", FilePath = filePath, Line = FindLine(rawText, "\"gpu_guard\"") });
            } else {
                long? timeoutS = GetStrictInt(gpuGuard, "timeout_s");
                if (!timeoutS.HasValue || timeoutS.Value < 5L || timeoutS.Value > 600L)
                    findings.Add(new K13Finding { RuleId = "CTR001", Message = "gpu_guard.timeout_s must be an integer in [5, 600].", FilePath = filePath, Line = FindLine(rawText, "\"timeout_s\"") });
                object rawTo;
                gpuGuard.TryGetValue("timed_out", out rawTo);
                if (rawTo == null && isTemplate) guardTimedOut = null;
                else if (rawTo is bool tb) guardTimedOut = tb;
                else findings.Add(new K13Finding { RuleId = "CTR001", Message = "gpu_guard.timed_out must be a boolean.", FilePath = filePath, Line = FindLine(rawText, "\"timed_out\"") });
            }

            // 4. Hardware & Intel KB 000103639 check
            var hw = GetDict(data, "hardware");
            if (hw == null) {
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "Missing required 'hardware' object.", FilePath = filePath, Line = 1 });
                hw = new Dictionary<string, object>(StringComparer.Ordinal);
            }

            string pciRaw = GetStr(hw, "pci_id");
            string pciId = pciRaw != null ? pciRaw.Trim().ToLowerInvariant() : null;
            int pciLine = FindLine(rawText, "\"pci_id\"");
            if (pciId == null && isTemplate && spec.IsIgpu) {
                // Allowed blank for B390 template until live capture
            } else if (string.IsNullOrEmpty(pciId) || !PciIdRegex.IsMatch(pciId)) {
                findings.Add(new K13Finding { RuleId = "CTR003", Message = "Missing or malformed hardware.pci_id; expected '8086:xxxx'.", FilePath = filePath, Line = pciLine });
            } else if (!pciId.StartsWith("8086:", StringComparison.Ordinal)) {
                findings.Add(new K13Finding { RuleId = "CTR003", Message = "Unexpected non-Intel vendor PCI ID '" + pciId + "' for SKU '" + sku + "'.", FilePath = filePath, Line = pciLine });
            } else if (spec.ExpectedPciIds.Count > 0) {
                if (spec.UnverifiedPciIds.Contains(pciId))
                    findings.Add(new K13Finding { RuleId = "CTR003", Message = "PCI ID '" + pciId + "' for '" + sku + "' is an unverified candidate.", FilePath = filePath, Line = pciLine, Level = "warning" });
                else if (!spec.ExpectedPciIds.Contains(pciId))
                    findings.Add(new K13Finding { RuleId = "CTR003", Message = "PCI ID '" + pciId + "' does not match expected for SKU '" + sku + "'.", FilePath = filePath, Line = pciLine });
            }

            object xeRaw;
            int? xeCores = null;
            if (hw.TryGetValue("xe_core_count", out xeRaw) && xeRaw != null) {
                long? xel = AsStrictInt(xeRaw);
                if (!xel.HasValue || xel.Value <= 0L)
                    findings.Add(new K13Finding { RuleId = "CTR001", Message = "hardware.xe_core_count must be a positive integer.", FilePath = filePath, Line = FindLine(rawText, "\"xe_core_count\"") });
                else {
                    xeCores = (int)xel.Value;
                    if (spec.ExpectedXeCores != null && !spec.ExpectedXeCores.Contains(xeCores.Value)) {
                        string extra = (sku == "B65" || sku == "B65 Super") && xeCores.Value == 32
                            ? " (32 Xe cores is Arc Pro B70 8086:e223, NOT B65/B65 Super!)" : "";
                        findings.Add(new K13Finding { RuleId = "CTR003", Message = "hardware.xe_core_count=" + xeCores.Value + " does not match expected for '" + sku + "'" + extra, FilePath = filePath, Line = FindLine(rawText, "\"xe_core_count\"") });
                    }
                }
            } else if (isVerified == true && spec.ExpectedXeCores != null) {
                findings.Add(new K13Finding { RuleId = "CTR003", Message = "Verified '" + sku + "' receipt must include hardware.xe_core_count.", FilePath = filePath, Line = 1 });
            }

            object vramRaw;
            if (hw.TryGetValue("nominal_vram_gb", out vramRaw) && vramRaw != null) {
                long? vl = AsStrictInt(vramRaw);
                if (!vl.HasValue || vl.Value <= 0L)
                    findings.Add(new K13Finding { RuleId = "CTR001", Message = "hardware.nominal_vram_gb must be a positive integer.", FilePath = filePath, Line = 1 });
                else if (spec.NominalVramGb != null && !spec.NominalVramGb.Contains((int)vl.Value))
                    findings.Add(new K13Finding { RuleId = "CTR003", Message = "hardware.nominal_vram_gb=" + vl.Value + " does not match expected for '" + sku + "'.", FilePath = filePath, Line = 1 });
            }

            double? powerW = null;
            object pwRaw;
            if (hw.TryGetValue("power_limit_w", out pwRaw) && pwRaw != null) {
                double? pn = AsStrictFiniteDouble(pwRaw);
                if (!pn.HasValue || pn.Value <= 0.0)
                    findings.Add(new K13Finding { RuleId = "CTR001", Message = "hardware.power_limit_w must be a finite positive number.", FilePath = filePath, Line = FindLine(rawText, "\"power_limit_w\"") });
                else
                    powerW = pn.Value;
            }

            string ssidRaw = GetStr(hw, "subsystem_id");
            string fwRaw = GetStr(hw, "firmware_version") ?? GetStr(hw, "vbios_version");
            bool hasPowerSuper = powerW.HasValue && powerW.Value > 200.0;
            bool hasSsid = IsValidSsid(ssidRaw);
            bool hasFw = IsConcreteHwStr(fwRaw);
            if (ssidRaw != null && !hasSsid) {
                findings.Add(new K13Finding { RuleId = "CTR003", Message = "hardware.subsystem_id is missing/placeholder or invalid.", FilePath = filePath, Line = FindLine(rawText, "\"subsystem_id\""), Level = isTemplate ? "warning" : "error" });
            }

            // Metrics check
            var metrics = GetDict(data, "metrics");
            if (data.ContainsKey("metrics") && data["metrics"] != null && metrics == null)
                findings.Add(new K13Finding { RuleId = "CTR001", Message = "'metrics' must be an object.", FilePath = filePath, Line = FindLine(rawText, "\"metrics\"") });
            bool hasNumericMetric = false;
            if (metrics != null) {
                foreach (var kv in metrics) {
                    if (kv.Value == null || string.Equals(kv.Value as string, "N/A", StringComparison.Ordinal)) continue;
                    double? mv = AsStrictFiniteDouble(kv.Value);
                    if (!mv.HasValue || mv.Value < 0.0)
                        findings.Add(new K13Finding { RuleId = "CTR001", Message = "metrics." + kv.Key + " must be finite >= 0, null, or 'N/A'.", FilePath = filePath, Line = FindLine(rawText, "\"" + kv.Key + "\"") });
                    else
                        hasNumericMetric = true;
                }
            }

            // Shared 8086:e222 Intel KB 000103639 check
            if (pciId == "8086:e222" || sku == "B65" || sku == "B65 Super") {
                var evLabels = new List<string>();
                if (hasPowerSuper) evLabels.Add("power_limit_w=" + powerW.Value.ToString("G", CultureInfo.InvariantCulture) + "W (>200W)");
                if (hasSsid) evLabels.Add("subsystem_id=" + ssidRaw.Trim().ToLowerInvariant());
                if (hasFw) evLabels.Add("firmware=" + fwRaw);

                if (sku == "B65 Super") {
                    if (evLabels.Count == 0) {
                        string lvl = (isTemplate && !hasNumericMetric && isVerified == false) ? "warning" : "error";
                        findings.Add(new K13Finding {
                            RuleId = "CTR003",
                            Message = "Intel KB " + K13Constants.IntelKbB65Super + ": PCI ID 8086:e222 is IDENTICAL on B65 and B65 Super. Disambiguation required: provide power_limit_w > 200 W, non-placeholder subsystem_id, or concrete firmware_version/vbios_version.",
                            FilePath = filePath, Line = pciLine, Level = lvl
                        });
                    } else {
                        if (powerW.HasValue && powerW.Value <= 200.0)
                            findings.Add(new K13Finding { RuleId = "CTR003", Message = "Intel KB " + K13Constants.IntelKbB65Super + ": B65 Super reports power_limit_w<=200 W.", FilePath = filePath, Line = FindLine(rawText, "\"power_limit_w\""), Level = "warning" });
                        if (evLabels.Count == 1)
                            findings.Add(new K13Finding { RuleId = "CTR003", Message = "Intel KB " + K13Constants.IntelKbB65Super + ": 8086:e222 B65 Super disambiguated via single signal (" + evLabels[0] + ").", FilePath = filePath, Line = pciLine, Level = "warning" });
                        else
                            findings.Add(new K13Finding { RuleId = "CTR003", Message = "Intel KB " + K13Constants.IntelKbB65Super + ": shared 8086:e222 verified with " + evLabels.Count + " disambiguation signals.", FilePath = filePath, Line = pciLine, Level = "note" });
                    }
                } else if (sku == "B65") {
                    if (hasPowerSuper && !(hasSsid || hasFw))
                        findings.Add(new K13Finding { RuleId = "CTR003", Message = "Intel KB " + K13Constants.IntelKbB65Super + ": standard B65 reports power_limit_w>200 W without subsystem_id/firmware_version disambiguation.", FilePath = filePath, Line = FindLine(rawText, "\"power_limit_w\""), Level = "error" });
                    else
                        findings.Add(new K13Finding { RuleId = "CTR003", Message = "Intel KB " + K13Constants.IntelKbB65Super + ": 8086:e222 is shared between standard B65 and B65 Super.", FilePath = filePath, Line = pciLine, Level = hasPowerSuper ? "warning" : "note" });
                }
            }

            // 5. Honesty checks (CTR004)
            object hwIsSimObj, hwVramCapObj;
            hw.TryGetValue("is_simulated", out hwIsSimObj);
            hw.TryGetValue("vram_cap_mib", out hwVramCapObj);
            if (siliconKind == "native" &&
                (CapSimRegex.IsMatch(GetStr(hw, "label") ?? "") ||
                 (hwIsSimObj is bool sb && sb) ||
                 (hwVramCapObj != null && !string.Equals(hwVramCapObj as string, "", StringComparison.Ordinal)))) {
                findings.Add(new K13Finding { RuleId = "CTR004", Message = "Submission claims silicon_kind='native' but contains simulation / --vram-cap markers.", FilePath = filePath, Line = 1 });
            }

            if (isVerified == true) {
                if (siliconKind != "native")
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires silicon_kind='native'.", FilePath = filePath, Line = FindLine(rawText, "\"silicon_kind\"") });
                if (estSrc != "measured")
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires estimate_source='measured'.", FilePath = filePath, Line = FindLine(rawText, "\"estimate_source\"") });
                if (status == "template" || status == "N/A" || status == "pending_silicon")
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true contradicts status='" + status + "'.", FilePath = filePath, Line = FindLine(rawText, "\"status\"") });
                string commitSha = GetStr(data, "commit_sha");
                if (string.IsNullOrEmpty(commitSha) || !CommitShaRegex.IsMatch(commitSha))
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires a valid hex 'commit_sha' (7-40 chars).", FilePath = filePath, Line = FindLine(rawText, "\"commit_sha\"") });
                if (!IsConcreteHwStr(GetStr(data, "driver_version")))
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires a non-placeholder 'driver_version'.", FilePath = filePath, Line = FindLine(rawText, "\"driver_version\"") });
                string receiptSha = GetStr(data, "receipt_sha256");
                if (string.IsNullOrEmpty(receiptSha) || !Sha256Regex.IsMatch(receiptSha))
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires a valid 64-hex 'receipt_sha256'.", FilePath = filePath, Line = FindLine(rawText, "\"receipt_sha256\"") });
                long? faultDelta = GetStrictInt(data, "gpu_fault_delta");
                if (!faultDelta.HasValue || faultDelta.Value != 0L)
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires gpu_fault_delta == 0.", FilePath = filePath, Line = FindLine(rawText, "\"gpu_fault_delta\"") });
                if (guardTimedOut != false)
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires gpu_guard.timed_out == false.", FilePath = filePath, Line = 1 });
                if (!hasNumericMetric)
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "is_silicon_verified=true requires at least one numeric measured metric.", FilePath = filePath, Line = FindLine(rawText, "\"metrics\"") });
            } else if (isVerified == false) {
                if (estSrc == "measured")
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "Honesty violation: is_silicon_verified=false cannot claim estimate_source='measured'.", FilePath = filePath, Line = FindLine(rawText, "\"estimate_source\"") });
                if (status == "verified")
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "Honesty violation: is_silicon_verified=false contradicts status='verified'.", FilePath = filePath, Line = FindLine(rawText, "\"status\"") });
                if (hasNumericMetric)
                    findings.Add(new K13Finding { RuleId = "CTR004", Message = "Honesty violation: unverified entry (is_silicon_verified=false) must keep measured throughput metrics as 'N/A' or null.", FilePath = filePath, Line = FindLine(rawText, "\"metrics\"") });
            }

            if (guardTimedOut == true && status == "verified")
                findings.Add(new K13Finding { RuleId = "CTR004", Message = "Run aborted by gpu_guard timeout cannot have status='verified'.", FilePath = filePath, Line = FindLine(rawText, "\"timed_out\"") });

            return FinishContrib(findings, strictWarnings);
        }

        internal static Dictionary<string, object> BuildTemplate(string skuInput)
        {
            string sku = NormalizeSku(skuInput);
            if (sku == null)
                throw new ArgumentException("Unknown SKU '" + (skuInput ?? "") + "'.", nameof(skuInput));
            var spec = SkuSpecs[sku];

            string pciDefault = spec.ExpectedPciIds.Count > 0 ? spec.ExpectedPciIds.OrderBy(x => x, StringComparer.Ordinal).First() : null;
            object xeDefault = spec.ExpectedXeCores != null ? (object)spec.ExpectedXeCores.Min() : null;
            object vramDefault = spec.NominalVramGb != null ? (object)spec.NominalVramGb.Max() : null;

            var hw = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["pci_id"] = pciDefault,
                ["die"] = spec.Die,
                ["xe_core_count"] = xeDefault,
                ["nominal_vram_gb"] = vramDefault,
                ["power_limit_w"] = null,
                ["subsystem_id"] = null,
                ["firmware_version"] = null,
                ["partner_model"] = null
            };
            if (spec.SharedPciId) {
                hw["pci_collision_kb"] = K13Constants.IntelKbB65Super;
                hw["disambiguation_note"] = "PCI ID 8086:e222 is shared between Arc Pro B65 and Arc Pro B65 Super per Intel KB 000103639. Record power_limit_w (>200 W on Super), subsystem_id, and firmware_version before submitting.";
            }
            if (spec.IsIgpu) hw["pci_id_verify_live"] = true;

            var metrics = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < MetricKeys.Length; i++) metrics[MetricKeys[i]] = "N/A";

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = K13Constants.ContribTemplateSchemaVersion,
                ["sku"] = spec.Canonical,
                ["display_name"] = spec.DisplayName,
                ["status"] = "template",
                ["silicon_kind"] = "na_unverified",
                ["is_silicon_verified"] = false,
                ["estimate_source"] = "none",
                ["os"] = "<linux|windows11>",
                ["driver_version"] = null,
                ["commit_sha"] = null,
                ["receipt_sha256"] = null,
                ["gpu_fault_delta"] = null,
                ["gpu_guard"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["timeout_s"] = 120L, ["timed_out"] = null },
                ["hardware"] = hw,
                ["mode_tags"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["precision_mode"] = "lossless", ["kv_dtype"] = "fp16", ["temp_mode"] = "T=0", ["scope"] = "decode_e2e"
                },
                ["metrics"] = metrics,
                ["privacy_checklist"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["username_removed"] = true, ["hostname_removed"] = true, ["home_paths_removed"] = true,
                    ["ip_and_mac_removed"] = true, ["room_secrets_removed"] = true
                }
            };
        }

        static void ScanPiiRecursive(object obj, string filePath, string rawText, string pathPrefix, List<K13Finding> findings)
        {
            var dict = obj as Dictionary<string, object>;
            if (dict != null) {
                foreach (var kv in dict) {
                    string k = kv.Key ?? "";
                    string kLow = k.Trim().ToLowerInvariant();
                    string curPath = pathPrefix + "." + k;
                    findings.AddRange(ScanTextForPii(k, curPath, filePath, rawText, false));

                    if (IsSensitiveKey(kLow, kv.Value)) {
                        if (kv.Value != null) {
                            string vStr = (kv.Value is string || kv.Value is bool || kv.Value is int || kv.Value is long || kv.Value is double)
                                ? Convert.ToString(kv.Value, CultureInfo.InvariantCulture).Trim().ToLowerInvariant()
                                : "<non-empty>";
                            if (!RedactedTokens.Contains(vStr)) {
                                findings.Add(new K13Finding {
                                    RuleId = "CTR002",
                                    Message = "Unredacted sensitive PII/secret key '" + curPath + "' must be omitted or set to '<REDACTED>'/null.",
                                    FilePath = filePath,
                                    Line = FindLine(rawText, "\"" + k + "\"")
                                });
                            }
                        }
                        continue;
                    }

                    if (kv.Value is string hs && HashKeys.Contains(kLow)) {
                        if (!(Sha256Regex.IsMatch(hs) || CommitShaRegex.IsMatch(hs)))
                            findings.AddRange(ScanTextForPii(hs, curPath, filePath, rawText, false));
                        continue;
                    }

                    ScanPiiRecursive(kv.Value, filePath, rawText, curPath, findings);
                }
                return;
            }

            var list = obj as List<object>;
            if (list != null) {
                for (int i = 0; i < list.Count; i++)
                    ScanPiiRecursive(list[i], filePath, rawText, pathPrefix + "[" + i + "]", findings);
                return;
            }

            var str = obj as string;
            if (str != null) {
                int lastDot = pathPrefix.LastIndexOf('.');
                string leaf = lastDot >= 0 ? pathPrefix.Substring(lastDot + 1) : pathPrefix;
                int br = leaf.IndexOf('[');
                if (br >= 0) leaf = leaf.Substring(0, br);
                findings.AddRange(ScanTextForPii(str, pathPrefix, filePath, rawText, VersionKeys.Contains(leaf)));
            }
        }

        static List<K13Finding> ScanTextForPii(string text, string keyName, string filePath, string rawText, bool isVersionField)
        {
            var findings = new List<K13Finding>();
            if (string.IsNullOrEmpty(text)) return findings;
            int line = FindLine(rawText, text.Length <= 48 ? text : text.Substring(0, 48));

            CheckHomeRegex(LinuxHomeRegex, "Linux home path", text, keyName, filePath, line, findings);
            CheckHomeRegex(MacHomeRegex, "macOS home path", text, keyName, filePath, line, findings);
            CheckHomeRegex(WinHomeRegex, "Windows home path", text, keyName, filePath, line, findings);
            CheckHomeRegex(WinHomeFwdRegex, "Windows home path", text, keyName, filePath, line, findings);

            if (RootSshRegex.IsMatch(text))
                findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII/credential path leak (/root/.ssh) in '" + keyName + "'.", FilePath = filePath, Line = line });
            if (EmailRegex.IsMatch(text))
                findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (email address) in '" + keyName + "'.", FilePath = filePath, Line = line });

            foreach (Match m in Ipv4Regex.Matches(text)) {
                bool isIp, isPriv;
                InspectIpv4(m, out isIp, out isPriv);
                if (isIp && (!isVersionField || isPriv))
                    findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (IPv4 address " + m.Value + ") in '" + keyName + "'.", FilePath = filePath, Line = line });
            }

            foreach (Match m in Ipv6Regex.Matches(text)) {
                string tok = m.Value;
                int colons = 0;
                for (int i = 0; i < tok.Length; i++) if (tok[i] == ':') colons++;
                if (tok.IndexOf("::", StringComparison.Ordinal) >= 0 || colons >= 3)
                    findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (IPv6 address) in '" + keyName + "'.", FilePath = filePath, Line = line });
            }

            if (MacRegex.IsMatch(text))
                findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (MAC address) in '" + keyName + "'.", FilePath = filePath, Line = line });
            if (LocalHostRegex.IsMatch(text))
                findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (local hostname/FQDN) in '" + keyName + "'.", FilePath = filePath, Line = line });

            foreach (Match m in EnvLeakRegex.Matches(text)) {
                string val = m.Groups[1].Value.Trim().ToLowerInvariant();
                if (!RedactedTokens.Contains(val))
                    findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (environment variable dump) in '" + keyName + "'.", FilePath = filePath, Line = line });
            }

            for (int i = 0; i < SecretPatterns.Length; i++) {
                if (SecretPatterns[i].Value.IsMatch(text))
                    findings.Add(new K13Finding { RuleId = "CTR002", Message = "Secret leak (" + SecretPatterns[i].Key + ") detected in '" + keyName + "'.", FilePath = filePath, Line = line });
            }

            return findings;
        }

        static void CheckHomeRegex(Regex rx, string label, string text, string keyName, string filePath, int line, List<K13Finding> findings)
        {
            foreach (Match m in rx.Matches(text)) {
                string seg = m.Groups[1].Value.Trim().ToLowerInvariant();
                if (seg != "<redacted>" && seg != "redacted" && seg != "[redacted]" && seg != "$user" && seg != "$home" && seg != "anonymous")
                    findings.Add(new K13Finding { RuleId = "CTR002", Message = "PII leak (" + label + ") in '" + keyName + "'.", FilePath = filePath, Line = line });
            }
        }

        static void InspectIpv4(Match m, out bool isValidIp, out bool isPrivate)
        {
            isValidIp = false;
            isPrivate = false;
            int a, b, c, d;
            if (!int.TryParse(m.Groups[1].Value, out a) ||
                !int.TryParse(m.Groups[2].Value, out b) ||
                !int.TryParse(m.Groups[3].Value, out c) ||
                !int.TryParse(m.Groups[4].Value, out d))
                return;
            if (a > 255 || b > 255 || c > 255 || d > 255) return;
            isValidIp = true;
            isPrivate = a == 10 || a == 127 || a == 0 ||
                (a == 169 && b == 254) ||
                (a == 172 && b >= 16 && b <= 31) ||
                (a == 192 && b == 168);
        }

        static bool IsSensitiveKey(string kLow, object val)
        {
            if (SensitivePiiKeys.Contains(kLow)) return true;
            if (val is bool && (kLow.EndsWith("_removed", StringComparison.Ordinal) ||
                                kLow.EndsWith("_scrubbed", StringComparison.Ordinal) ||
                                kLow.EndsWith("_redacted", StringComparison.Ordinal) ||
                                kLow.EndsWith("_checked", StringComparison.Ordinal)))
                return false;
            string[] tokens = {
                "room_secret", "room_pwd", "room_password", "password", "passwd",
                "privkey", "private_key", "api_key", "auth_token", "access_token",
                "refresh_token", "bearer_token", "turn_credential"
            };
            for (int i = 0; i < tokens.Length; i++) {
                if (kLow.IndexOf(tokens[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        static bool IsConcreteHwStr(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            string low = val.Trim().ToLowerInvariant();
            if (PlaceholderHwTokens.Contains(low)) return false;
            if (low.StartsWith("<", StringComparison.Ordinal) && low.EndsWith(">", StringComparison.Ordinal)) return false;
            return true;
        }

        static bool IsValidSsid(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            string low = val.Trim().ToLowerInvariant();
            return PciIdRegex.IsMatch(low) && !PlaceholderHwTokens.Contains(low);
        }

        static K13ContribValidationResult FinishContrib(List<K13Finding> findings, bool strictWarnings)
        {
            int errs = findings.Count(f => f.Level == "error");
            int warns = findings.Count(f => f.Level == "warning");
            bool failed = errs > 0 || (strictWarnings && warns > 0);
            return new K13ContribValidationResult {
                Passed = !failed,
                ErrorCount = errs,
                WarningCount = warns,
                Findings = findings.ToArray(),
                SarifJson = K13SarifBuilder.BuildJson(K13Constants.ContribRolloutToolName, K13Constants.ToolVersion, Rules, findings)
            };
        }

        static string GetStr(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) ? v as string : null;
        }

        static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        static bool? GetStrictBool(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) && v is bool b ? (bool?)b : null;
        }

        static long? GetStrictInt(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) ? AsStrictInt(v) : null;
        }

        static long? AsStrictInt(object v)
        {
            if (v is bool) return null;
            if (v is long l) return l;
            if (v is int i) return i;
            return null;
        }

        static double? AsStrictFiniteDouble(object v)
        {
            if (v is bool) return null;
            double d;
            if (v is long l) d = l;
            else if (v is int i) d = i;
            else if (v is double dv) d = dv;
            else if (v is float fv) d = fv;
            else return null;
            return K13Constants.IsFiniteDouble(d) ? (double?)d : null;
        }

        static int FindLine(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 1;
            int line = 1;
            int start = 0;
            while (start <= text.Length) {
                int nl = text.IndexOf('\n', start);
                int end = nl < 0 ? text.Length : nl;
                if (text.IndexOf(needle, start, end - start, StringComparison.Ordinal) >= 0)
                    return line;
                if (nl < 0) break;
                start = nl + 1;
                line++;
            }
            return 1;
        }
    }
}
