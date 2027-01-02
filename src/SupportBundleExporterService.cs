using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed class SupportBundleExportRequest
    {
        internal ArcaneWorkbenchServices Workbench { get; set; }
        internal WorkbenchPreflightSnapshot PreflightSnapshot { get; set; }
        internal WorkbenchDiagnosticSummary DiagnosticSummary { get; set; }
        internal IDictionary<string, string> ExtraEnvironmentVars { get; set; }
        internal IkcKernelScanVerificationResult IkcKernelScan { get; set; }
        internal IkcCrossVendorVerificationResult IkcCrossVendor { get; set; }
        internal NumericsPolicyReport NumericsReport { get; set; }
        internal H1HopTransportPlan HopPlan { get; set; }
        internal H1HopTelemetryEvaluation HopTelemetry { get; set; }
        internal string[] CustomNotes { get; set; }
        internal string[] ErrorStrings { get; set; }
        internal bool ScrubLocalUserPaths { get; set; } = true;
        internal string LocalUserNameOverride { get; set; }
        internal DateTimeOffset? GeneratedAtUtc { get; set; }
        internal int MaxBundleBytes { get; set; } = SupportBundleExporterService.DefaultMaxBundleBytes;
    }

    internal sealed class SupportBundleDocument
    {
        internal string SchemaVersion { get; set; } = SupportBundleExporterService.SchemaVersion;
        internal string GeneratedUtc { get; set; } = "";
        internal string PreflightSummary { get; set; } = "";
        internal string EnvCompatSummary { get; set; } = "";
        internal string PathMigrationSummary { get; set; } = "";
        internal string DoctorSummary { get; set; } = "";
        internal string FitSummary { get; set; } = "";
        internal string IkcSummary { get; set; } = "";
        internal string HopAdvisorSummary { get; set; } = "";
        internal string[] CustomNotes { get; set; } = Array.Empty<string>();
        internal int RedactionCount { get; set; }
        internal string CanonicalSha256 { get; set; } = "";
        internal string BundleJson { get; set; } = "";
        internal string BundleMarkdown { get; set; } = "";
        internal bool SecretLeakAuditPassed { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = SchemaVersion,
                ["generated_utc"] = GeneratedUtc,
                ["preflight_summary"] = PreflightSummary,
                ["env_compat_summary"] = EnvCompatSummary,
                ["path_migration_summary"] = PathMigrationSummary,
                ["doctor_summary"] = DoctorSummary,
                ["fit_summary"] = FitSummary,
                ["ikc_summary"] = IkcSummary,
                ["hop_advisor_summary"] = HopAdvisorSummary,
                ["custom_notes"] = CustomNotes ?? Array.Empty<string>(),
                ["redaction_count"] = RedactionCount,
                ["canonical_sha256"] = CanonicalSha256,
                ["secret_leak_audit_passed"] = SecretLeakAuditPassed
            };
        }
    }

    internal sealed class SupportBundleWriteResult
    {
        internal bool Written { get; set; }
        internal string BundleDirectory { get; set; }
        internal string JsonPath { get; set; }
        internal string MarkdownPath { get; set; }
        internal long JsonBytes { get; set; }
        internal long MarkdownBytes { get; set; }
        internal string CanonicalSha256 { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
    }

    // Bounded, deterministic, secret-redacted diagnostic support bundle exporter.
    // Reuses SwanSpeculativeToolGuard.RedactSecrets, ArcaneWorkbenchServices.IsSecretEnvKey,
    // ArcaneEnvironmentCompat, and canonical SHA-256 hashing. Fails closed on any detected
    // secret leak, path traversal, NTFS alternate data stream, or reparse point.
    internal sealed class SupportBundleExporterService
    {
        internal const string SchemaVersion = "arcane-support-bundle-v1";
        internal const int DefaultMaxBundleBytes = 256 * 1024;
        internal const int MinBundleBytes = 4096;
        internal const int MaxBundleBytesHard = 1024 * 1024;
        internal const int MaxSectionBytes = 24 * 1024;
        internal const int MaxNotesCount = 128;
        internal const int MaxEnvEntries = 128;
        internal const string DefaultFileStem = "arcane-support-bundle";

        static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);
        static readonly char[] InvalidFileStemChars = { '<', '>', '"', '|', '?', '*', ':', '/', '\\' };

        static readonly HashSet<string> SafeSystemProfileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Public", "Default", "Default User", "All Users", "<USER>"
        };

        // Scrubber supplements for patterns not covered by SwanSpeculativeToolGuard.RedactSecrets
        // (e.g., non-http(s) URI basic auth such as postgres://user:pass@host and truncated PEM headers).
        static readonly Regex AnySchemeUrlBasicAuthRegex = new Regex(
            @"([A-Za-z][A-Za-z0-9+.\-]*://[^/\s:@]+:)([^@\s/]+)(@)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex BarePemHeaderRegex = new Regex(
            @"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----[\s\S]*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        // Local user path scrubbing regexes (including JSON-escaped double backslashes).
        static readonly Regex WinUserPathBackslashRegex = new Regex(
            @"(?i)([A-Za-z]:\\Users\\)([^\\/:*?""<>|\r\n]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex WinUserPathEscapedBackslashRegex = new Regex(
            @"(?i)([A-Za-z]:\\\\Users\\\\)([^\\/:*?""<>|\r\n]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex WinUserPathSlashRegex = new Regex(
            @"(?i)([A-Za-z]:/Users/)([^/:*?""<>|\r\n]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex UnixUserPathRegex = new Regex(
            @"(?i)(/(?:home|Users)/)([^/\s\r\n""',;)\]}:`>]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        // Zero-leak self-audit patterns (value negative lookahead skips already-redacted placeholders).
        static readonly KeyValuePair<string, Regex>[] SecretLeakAuditRules = {
            new KeyValuePair<string, Regex>("pem_private_key", new Regex(
                @"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("aws_access_key", new Regex(
                @"\b(?:AKIA|ASIA|AROA|AIDA|ABIA|ACCA)[0-9A-Z]{16}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("openai_anthropic_key", new Regex(
                @"\bsk-(?:proj-|ant-[A-Za-z0-9_-]{1,32}-|live-|test-)?[A-Za-z0-9_-]{16,}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("github_token", new Regex(
                @"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b|\bgithub_pat_[A-Za-z0-9_]{22,}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("slack_token", new Regex(
                @"\bxox[baprs]-[A-Za-z0-9-]{10,}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("google_api_key", new Regex(
                @"\bAIza[0-9A-Za-z_-]{35}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("jwt", new Regex(
                @"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("bearer_token", new Regex(
                @"(?i)\bBearer\s+(?!\[REDACTED(?:_[A-Z0-9_]+)?\])[A-Za-z0-9._~+/=-]{12,}",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("url_basic_auth", new Regex(
                @"[A-Za-z][A-Za-z0-9+.\-]*://[^/\s:@]+:(?!\[REDACTED\])[^@\s/]+@",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("url_query_secret", new Regex(
                @"(?i)[?&](?:password|passwd|pwd|secret|token|access_token|api_key|apikey|auth|client_secret|sig|signature)=(?!\[REDACTED\])[^&\s#""']+",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)),
            new KeyValuePair<string, Regex>("env_secret_assignment", new Regex(
                @"(?im)(?:^|[+\-\s{,])(?:[""']?)(?:[A-Za-z0-9_]*(?:PASSWORD|PASSWD|PWD|SECRET|API_KEY|APIKEY|API-KEY|ACCESS_TOKEN|AUTH_TOKEN|REFRESH_TOKEN|PRIVATE_KEY|CLIENT_SECRET|AWS_SECRET_ACCESS_KEY|BEARER_TOKEN|TOKEN))(?:[""']?)\s*[:=]\s*(?:[""']?)(?!\[REDACTED(?:_[A-Z0-9_]+)?\]|\[EMPTY\])([^\s""'&,;}\r\n]+)",
                RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout))
        };

        // Pre-redaction counter patterns matching SwanSpeculativeToolGuard.RedactSecrets coverage.
        static readonly Regex[] SecretCountPatterns = {
            new Regex(@"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END\s+[A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:AKIA|ASIA|AROA|AIDA|ABIA|ACCA)[0-9A-Z]{16}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bsk-(?:proj-|ant-[A-Za-z0-9_-]{1,32}-|live-|test-)?[A-Za-z0-9_-]{16,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b|\bgithub_pat_[A-Za-z0-9_]{22,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bxox[baprs]-[A-Za-z0-9-]{10,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\bAIza[0-9A-Za-z_-]{35}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"(?i)\bBearer\s+(?!\[REDACTED(?:_[A-Z0-9_]+)?\])[A-Za-z0-9._~+/=-]{12,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"[A-Za-z][A-Za-z0-9+.\-]*://[^/\s:@]+:(?!\[REDACTED\])[^@\s/]+@", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout),
            new Regex(@"(?i)[?&](?:password|passwd|pwd|secret|token|access_token|api_key|apikey|auth|client_secret|sig|signature)=(?!\[REDACTED\])[^&\s#""']+", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout)
        };

        static int ClampMaxBundleBytes(int requested)
        {
            if (requested < MinBundleBytes) return MinBundleBytes;
            if (requested > MaxBundleBytesHard) return MaxBundleBytesHard;
            return requested;
        }

        static string ScrubUserPaths(string text, string explicitUserName, ref int redactionCount)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            int hits = 0;
            string result = SafeReplaceEvaluator(WinUserPathEscapedBackslashRegex, text, m => {
                string user = m.Groups[2].Value;
                if (SafeSystemProfileNames.Contains(user)) return m.Value;
                hits++;
                return m.Groups[1].Value + "<USER>";
            });
            result = SafeReplaceEvaluator(WinUserPathBackslashRegex, result, m => {
                string user = m.Groups[2].Value;
                if (SafeSystemProfileNames.Contains(user)) return m.Value;
                hits++;
                return m.Groups[1].Value + "<USER>";
            });
            result = SafeReplaceEvaluator(WinUserPathSlashRegex, result, m => {
                string user = m.Groups[2].Value;
                if (SafeSystemProfileNames.Contains(user)) return m.Value;
                hits++;
                return m.Groups[1].Value + "<USER>";
            });
            result = SafeReplaceEvaluator(UnixUserPathRegex, result, m => {
                string user = m.Groups[2].Value;
                if (SafeSystemProfileNames.Contains(user)) return m.Value;
                hits++;
                return m.Groups[1].Value + "<USER>";
            });
            if (!string.IsNullOrWhiteSpace(explicitUserName) && explicitUserName.Trim().Length >= 3) {
                string target = explicitUserName.Trim();
                var userRegex = new Regex(
                    @"(?<![A-Za-z0-9_])" + Regex.Escape(target) + @"(?![A-Za-z0-9_])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    RegexTimeout);
                result = SafeReplaceEvaluator(userRegex, result, m => {
                    hits++;
                    return "<USER>";
                });
            }
            redactionCount += hits;
            return result;
        }

        static string SafeReplaceEvaluator(Regex regex, string input, MatchEvaluator evaluator)
        {
            try {
                return regex.Replace(input, evaluator);
            } catch (RegexMatchTimeoutException) {
                return "[REDACTED_REGEX_TIMEOUT]";
            }
        }

        static string RedactText(string raw, bool scrubUserPaths, string explicitUserName, ref int redactionCount)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string working = raw;
            int localHits = 0;

            // Count structured secret matches prior to redacting so RedactionCount tracks every canary.
            for (int i = 0; i < SecretCountPatterns.Length; i++) {
                try {
                    MatchCollection mc = SecretCountPatterns[i].Matches(working);
                    localHits += mc.Count;
                } catch (RegexMatchTimeoutException) {
                    redactionCount++;
                    return "[REDACTED_OUTPUT_REGEX_TIMEOUT]";
                }
            }

            // Redact non-http(s) URI basic auth (e.g. postgres://user:pass@host) before general redaction.
            string afterAnyUrl = SafeReplaceEvaluator(AnySchemeUrlBasicAuthRegex, working, m => {
                if (string.Equals(m.Groups[2].Value, "[REDACTED]", StringComparison.Ordinal))
                    return m.Value;
                return m.Groups[1].Value + "[REDACTED]" + m.Groups[3].Value;
            });

            string afterGuard = SwanSpeculativeToolGuard.RedactSecrets(afterAnyUrl);

            // Fail-closed scrub for truncated PEM private key headers lacking an END delimiter.
            string afterPem = afterGuard;
            if (afterPem.IndexOf("PRIVATE KEY-----", StringComparison.Ordinal) >= 0) {
                afterPem = SafeReplaceEvaluator(BarePemHeaderRegex, afterPem, _ => {
                    localHits++;
                    return "[REDACTED_PRIVATE_KEY]";
                });
            }

            if (localHits == 0 && !string.Equals(afterPem, working, StringComparison.Ordinal)) {
                // Assignment-style secret (e.g. PASSWORD=..., TOKEN=...) caught by RedactSecrets.
                localHits = 1;
            }
            redactionCount += localHits;

            if (scrubUserPaths)
                afterPem = ScrubUserPaths(afterPem, explicitUserName, ref redactionCount);

            return afterPem;
        }

        static string TruncateUtf8(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text)) return "";
            byte[] raw = Encoding.UTF8.GetBytes(text);
            if (raw.Length <= maxBytes) return text;
            const string suffix = " [TRUNCATED]";
            int target = Math.Max(0, maxBytes - Encoding.UTF8.GetByteCount(suffix));
            while (target > 0 && (raw[target] & 0xC0) == 0x80) target--;
            return Encoding.UTF8.GetString(raw, 0, target) + suffix;
        }

        internal static bool VerifyZeroSecretLeaks(string text, out string[] leakCategories)
        {
            var found = new List<string>();
            if (!string.IsNullOrEmpty(text)) {
                for (int i = 0; i < SecretLeakAuditRules.Length; i++) {
                    var rule = SecretLeakAuditRules[i];
                    try {
                        if (rule.Value.IsMatch(text))
                            found.Add(rule.Key);
                    } catch (RegexMatchTimeoutException) {
                        found.Add(rule.Key + "_regex_timeout");
                    }
                }
            }
            leakCategories = found.ToArray();
            return found.Count == 0;
        }

        internal static bool VerifyZeroSecretLeaks(SupportBundleDocument doc, out string[] leakCategories)
        {
            if (doc == null) {
                leakCategories = new[] { "null_bundle_document" };
                return false;
            }
            var cats = new HashSet<string>(StringComparer.Ordinal);
            var fields = new List<string> {
                doc.PreflightSummary,
                doc.EnvCompatSummary,
                doc.PathMigrationSummary,
                doc.DoctorSummary,
                doc.FitSummary,
                doc.IkcSummary,
                doc.HopAdvisorSummary,
                doc.BundleJson,
                doc.BundleMarkdown
            };
            if (doc.CustomNotes != null) fields.AddRange(doc.CustomNotes);

            for (int i = 0; i < fields.Count; i++) {
                string[] fieldLeaks;
                if (!VerifyZeroSecretLeaks(fields[i], out fieldLeaks)) {
                    for (int j = 0; j < fieldLeaks.Length; j++) cats.Add(fieldLeaks[j]);
                }
            }
            leakCategories = cats.OrderBy(c => c, StringComparer.Ordinal).ToArray();
            return leakCategories.Length == 0;
        }

        static Dictionary<string, object> BuildCanonicalPayload(
            string generatedUtc,
            string preflightSummary,
            string envCompatSummary,
            string pathMigrationSummary,
            string doctorSummary,
            string fitSummary,
            string ikcSummary,
            string hopAdvisorSummary,
            string[] customNotes,
            int redactionCount)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["schema_version"] = SchemaVersion,
                ["generated_utc"] = generatedUtc ?? "",
                ["preflight_summary"] = preflightSummary ?? "",
                ["env_compat_summary"] = envCompatSummary ?? "",
                ["path_migration_summary"] = pathMigrationSummary ?? "",
                ["doctor_summary"] = doctorSummary ?? "",
                ["fit_summary"] = fitSummary ?? "",
                ["ikc_summary"] = ikcSummary ?? "",
                ["hop_advisor_summary"] = hopAdvisorSummary ?? "",
                ["custom_notes"] = customNotes ?? Array.Empty<string>(),
                ["redaction_count"] = redactionCount
            };
        }

        internal static string ComputeCanonicalSha256(SupportBundleDocument doc)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            var payload = BuildCanonicalPayload(
                doc.GeneratedUtc,
                doc.PreflightSummary,
                doc.EnvCompatSummary,
                doc.PathMigrationSummary,
                doc.DoctorSummary,
                doc.FitSummary,
                doc.IkcSummary,
                doc.HopAdvisorSummary,
                doc.CustomNotes,
                doc.RedactionCount);
            return SwanSpeculativeToolGuard.Sha256Hex(SwanSpeculativeToolGuard.CanonicalJsonBytes(payload));
        }

        static string BuildMarkdown(SupportBundleDocument doc)
        {
            var sb = new StringBuilder(2048);
            sb.Append("# Arcane Diagnostic Support Bundle\n\n");
            sb.Append("- Schema: `").Append(doc.SchemaVersion).Append("`\n");
            sb.Append("- Generated (UTC): `").Append(doc.GeneratedUtc).Append("`\n");
            sb.Append("- Canonical SHA-256: `").Append(doc.CanonicalSha256).Append("`\n");
            sb.Append("- Redactions applied: `").Append(doc.RedactionCount.ToString(CultureInfo.InvariantCulture)).Append("`\n\n");

            sb.Append("## Preflight\n").Append(doc.PreflightSummary).Append("\n\n");
            sb.Append("## Environment Compatibility\n").Append(doc.EnvCompatSummary).Append("\n\n");
            sb.Append("## Path Migration\n").Append(doc.PathMigrationSummary).Append("\n\n");
            sb.Append("## Doctor\n").Append(doc.DoctorSummary).Append("\n\n");
            sb.Append("## Hardware Fit\n").Append(doc.FitSummary).Append("\n\n");
            sb.Append("## IKC Verification\n").Append(doc.IkcSummary).Append("\n\n");
            sb.Append("## H1 Hybrid Hop Advisor\n").Append(doc.HopAdvisorSummary).Append("\n\n");
            sb.Append("## Notes & Errors\n");
            if (doc.CustomNotes == null || doc.CustomNotes.Length == 0) {
                sb.Append("- none\n");
            } else {
                for (int i = 0; i < doc.CustomNotes.Length; i++)
                    sb.Append("- ").Append(doc.CustomNotes[i]).Append('\n');
            }
            return sb.ToString();
        }

        string BuildPreflightSummary(WorkbenchPreflightSnapshot snap, WorkbenchDiagnosticSummary diag)
        {
            if (snap == null && diag == null) return "preflight: not_run";
            var sb = new StringBuilder();
            string overall = snap != null ? snap.OverallStatus : diag.OverallStatus;
            sb.Append("status=").Append(overall ?? "unknown");
            if (snap != null) {
                sb.Append(" selected_preset=").Append(snap.SelectedPreset?.Id ?? "none");
                sb.Append(" legacy_paths=").Append((snap.LegacyPathFallbacks ?? Array.Empty<ArcanePathKind>()).Length);
                sb.Append(" warnings=").Append((snap.DeprecationWarnings ?? Array.Empty<string>()).Length);
                if (snap.CacheScanReport?.Summary != null) {
                    var cs = snap.CacheScanReport.Summary;
                    sb.Append(string.Format(
                        CultureInfo.InvariantCulture,
                        " cache_models={0} cache_duplicates={1}",
                        cs.TotalModelEntries, cs.DuplicateModelEntries));
                }
                if (snap.DeprecationWarnings != null && snap.DeprecationWarnings.Length > 0) {
                    sb.Append("\nwarnings: ").Append(string.Join(" | ", snap.DeprecationWarnings.Take(8).ToArray()));
                }
            } else if (diag != null) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    " legacy_env={0} legacy_paths={1} warnings={2}",
                    diag.LegacyEnvCount,
                    diag.LegacyPathCount,
                    (diag.DeprecationWarnings ?? Array.Empty<string>()).Length));
            }
            return sb.ToString();
        }

        string BuildEnvCompatSummary(
            WorkbenchPreflightSnapshot snap,
            WorkbenchDiagnosticSummary diag,
            IDictionary<string, string> extraEnv,
            bool scrubUserPaths,
            string explicitUserName,
            ref int redactionCount)
        {
            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (snap?.EnvironmentNotices != null) {
                for (int i = 0; i < snap.EnvironmentNotices.Length; i++) {
                    var n = snap.EnvironmentNotices[i];
                    if (n == null || n.Source == EnvironmentValueSource.Default) continue;
                    string key = n.MatchedVariable ?? n.CanonicalName;
                    string val;
                    if (n.IsSecret || ArcaneWorkbenchServices.IsSecretEnvKey(key) ||
                        ArcaneWorkbenchServices.IsSecretEnvKey(n.CanonicalName) ||
                        ArcaneWorkbenchServices.IsSecretEnvKey(n.LegacyName)) {
                        val = string.IsNullOrEmpty(n.RedactedValue) ? "[EMPTY]" : "[REDACTED]";
                        if (!string.IsNullOrEmpty(n.RedactedValue) &&
                            !string.Equals(n.RedactedValue, "[REDACTED]", StringComparison.Ordinal)) {
                            redactionCount++;
                        }
                    } else {
                        val = RedactText(n.RedactedValue ?? "", scrubUserPaths, explicitUserName, ref redactionCount);
                    }
                    string meta = n.UsedLegacyFallback
                        ? " (legacy_fallback->" + n.CanonicalName + ")"
                        : (n.HasBothSet ? " (both_set)" : "");
                    lines[key] = val + meta;
                }
            }

            if (diag?.RedactedEnvVars != null) {
                foreach (var kv in diag.RedactedEnvVars) {
                    if (lines.ContainsKey(kv.Key)) continue;
                    if (ArcaneWorkbenchServices.IsSecretEnvKey(kv.Key)) {
                        lines[kv.Key] = string.IsNullOrEmpty(kv.Value) ? "[EMPTY]" : "[REDACTED]";
                        if (!string.IsNullOrEmpty(kv.Value) && !string.Equals(kv.Value, "[REDACTED]", StringComparison.Ordinal))
                            redactionCount++;
                    } else {
                        lines[kv.Key] = RedactText(kv.Value ?? "", scrubUserPaths, explicitUserName, ref redactionCount);
                    }
                }
            }

            if (extraEnv != null) {
                foreach (var kv in extraEnv.OrderBy(e => e.Key, StringComparer.Ordinal).Take(MaxEnvEntries)) {
                    if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                    string key = kv.Key.Trim();
                    string rawVal = kv.Value ?? "";
                    string displayVal;
                    if (ArcaneWorkbenchServices.IsSecretEnvKey(key)) {
                        displayVal = rawVal.Length == 0 ? "[EMPTY]" : "[REDACTED]";
                        if (rawVal.Length > 0 && !string.Equals(rawVal, "[REDACTED]", StringComparison.Ordinal))
                            redactionCount++;
                    } else {
                        displayVal = RedactText(rawVal, scrubUserPaths, explicitUserName, ref redactionCount);
                    }
                    string meta = "";
                    if (key.StartsWith(ArcaneEnvironmentCompat.LegacyB70Prefix, StringComparison.Ordinal) &&
                        key.Length > ArcaneEnvironmentCompat.LegacyB70Prefix.Length) {
                        try {
                            meta = " (legacy_alias->" + ArcaneEnvironmentCompat.ToCanonicalName(key) + ")";
                        } catch (ArgumentException) { }
                    }
                    lines[key] = displayVal + meta;
                }
            }

            if (lines.Count == 0) return "env_compat: no_overrides";
            var sb = new StringBuilder();
            foreach (var kv in lines.Take(MaxEnvEntries))
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }

        string BuildPathMigrationSummary(
            ArcaneWorkbenchServices workbench,
            WorkbenchPreflightSnapshot snap,
            WorkbenchDiagnosticSummary diag)
        {
            Dictionary<ArcanePathKind, PathResolutionResult> paths = snap?.ResolvedPaths;
            if (paths == null && workbench != null)
                paths = workbench.ResolveAllPaths();

            if (paths != null && paths.Count > 0) {
                var sb = new StringBuilder();
                foreach (var kv in paths.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal)) {
                    var r = kv.Value;
                    if (r == null) continue;
                    sb.Append(kv.Key.ToString().ToLowerInvariant())
                      .Append('=')
                      .Append(r.ResolvedPath ?? "")
                      .Append(" source=").Append(r.Source)
                      .Append(" needs_migration=").Append(r.NeedsMigration ? "true" : "false")
                      .Append('\n');
                }
                return sb.ToString().TrimEnd('\n');
            }
            if (diag?.RedactedPaths != null && diag.RedactedPaths.Count > 0) {
                var sb = new StringBuilder();
                foreach (var kv in diag.RedactedPaths.OrderBy(p => p.Key, StringComparer.Ordinal))
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                return sb.ToString().TrimEnd('\n');
            }
            return "paths: not_resolved";
        }

        string BuildDoctorSummary(WorkbenchPreflightSnapshot snap, WorkbenchDiagnosticSummary diag)
        {
            if (snap?.DoctorChecks != null && snap.DoctorChecks.Length > 0) {
                var sb = new StringBuilder();
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "doctor: pass={0} warn={1} fail={2} skip={3}",
                    snap.DoctorPassCount, snap.DoctorWarnCount, snap.DoctorFailCount, snap.DoctorSkipCount));
                foreach (var c in snap.DoctorChecks.Where(x => x != null).Take(32)) {
                    sb.Append('\n')
                      .Append(c.Id ?? "check")
                      .Append(" [").Append(c.Status ?? "unknown").Append("]: ")
                      .Append(c.Summary ?? "");
                }
                return sb.ToString();
            }
            if (diag != null && !string.IsNullOrEmpty(diag.DoctorSummaryLine))
                return diag.DoctorSummaryLine;
            return "doctor: not_run";
        }

        string BuildFitSummary(WorkbenchPreflightSnapshot snap, WorkbenchDiagnosticSummary diag)
        {
            if (snap?.FitResult != null) {
                var f = snap.FitResult;
                var sb = new StringBuilder();
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "fit: status={0} fits={1} source={2} req_vram_mb={3} gpu_vram_mb={4} req_commit_mb={5}",
                    f.Fit, f.Fits ? "true" : "false", f.Source, f.RequiredVramMb, f.GpuVramMb, f.RequiredCommitMb));
                if (f.Warnings != null && f.Warnings.Length > 0)
                    sb.Append("\nwarnings: ").Append(string.Join(" | ", f.Warnings.Take(8).ToArray()));
                return sb.ToString();
            }
            if (diag != null && !string.IsNullOrEmpty(diag.FitSummaryLine))
                return diag.FitSummaryLine;
            return "fit: not_run";
        }

        string BuildIkcSummary(
            IkcKernelScanVerificationResult scan,
            IkcCrossVendorVerificationResult xv,
            NumericsPolicyReport numerics)
        {
            var sb = new StringBuilder();
            if (scan != null) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "kernel_scan: verified={0} profile={1} status={2} vgpr_spills={3} sgpr_spills={4} spill_bytes={5} scratch_bytes={6} disasm_scratch_ops={7} sha256={8}",
                    scan.Verified ? "true" : "false",
                    scan.Profile ?? "",
                    scan.EffectiveStatus ?? "",
                    scan.VgprSpills,
                    scan.SgprSpills,
                    scan.SpillBytes,
                    scan.ScratchBytes,
                    scan.DisasmScratchOps,
                    scan.ManifestSha256 ?? "none"));
                if (!string.IsNullOrEmpty(scan.ErrorMessage))
                    sb.Append(" error=").Append(scan.ErrorMessage);
                sb.Append('\n');
            }
            if (xv != null) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "cross_vendor: verified={0} suite={1} passed={2}/{3} failed={4} min_sqnr_db={5:0.###} sha256={6}",
                    xv.Verified ? "true" : "false",
                    xv.SuiteId ?? "",
                    xv.PassedCases,
                    xv.TotalCases,
                    xv.FailedCases,
                    xv.MinSqnrDb,
                    xv.ManifestSha256 ?? "none"));
                if (xv.MissingRequiredCases != null && xv.MissingRequiredCases.Length > 0)
                    sb.Append(" missing=").Append(string.Join(",", xv.MissingRequiredCases));
                if (!string.IsNullOrEmpty(xv.ErrorMessage))
                    sb.Append(" error=").Append(xv.ErrorMessage);
                sb.Append('\n');
            }
            NumericsPolicyReport effNum = numerics ?? xv?.NumericsReport ?? scan?.NumericsReport;
            if (effNum != null && effNum.Diagnostics != null) {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "numerics: all_passed={0} has_failures={1} has_warnings={2}",
                    effNum.AllPassed ? "true" : "false",
                    effNum.HasFailures ? "true" : "false",
                    effNum.HasWarnings ? "true" : "false"));
                for (int i = 0; i < effNum.Diagnostics.Length; i++) {
                    var d = effNum.Diagnostics[i];
                    if (d == null) continue;
                    sb.Append(' ').Append(d.RuleId).Append('=').Append(d.Status);
                }
                sb.Append('\n');
            }
            return sb.Length == 0 ? "ikc: not_run" : sb.ToString().TrimEnd('\n');
        }

        string BuildHopAdvisorSummary(H1HopTransportPlan plan, H1HopTelemetryEvaluation telemetry)
        {
            if (plan == null && telemetry == null) return "hop_advisor: not_run";
            var sb = new StringBuilder();
            if (plan != null) sb.Append(H1HybridHopTransportAdvisor.SummarizePlan(plan)).Append('\n');
            if (telemetry != null) sb.Append(telemetry.Summary ?? "").Append('\n');
            return sb.ToString().TrimEnd('\n');
        }

        internal SupportBundleDocument BuildBundle(SupportBundleExportRequest request = null)
        {
            var req = request ?? new SupportBundleExportRequest();
            int maxBundleBytes = ClampMaxBundleBytes(req.MaxBundleBytes);
            int redactionCount = 0;

            WorkbenchPreflightSnapshot snap = req.PreflightSnapshot ?? req.Workbench?.LastPreflight;
            WorkbenchDiagnosticSummary diag = req.DiagnosticSummary;
            if (diag == null && req.Workbench != null)
                diag = req.Workbench.BuildDiagnosticSummary(snap);

            string generatedUtc = (req.GeneratedAtUtc ?? DateTimeOffset.UtcNow)
                .ToUniversalTime()
                .ToString("o", CultureInfo.InvariantCulture);

            bool scrubUsers = req.ScrubLocalUserPaths;
            string userOverride = req.LocalUserNameOverride;

            string preflightRaw = BuildPreflightSummary(snap, diag);
            string preflight = TruncateUtf8(RedactText(preflightRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            string envCompatRaw = BuildEnvCompatSummary(snap, diag, req.ExtraEnvironmentVars, scrubUsers, userOverride, ref redactionCount);
            string envCompat = TruncateUtf8(envCompatRaw, MaxSectionBytes);

            string pathMigRaw = BuildPathMigrationSummary(req.Workbench, snap, diag);
            string pathMig = TruncateUtf8(RedactText(pathMigRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            string doctorRaw = BuildDoctorSummary(snap, diag);
            string doctor = TruncateUtf8(RedactText(doctorRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            string fitRaw = BuildFitSummary(snap, diag);
            string fit = TruncateUtf8(RedactText(fitRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            string ikcRaw = BuildIkcSummary(req.IkcKernelScan, req.IkcCrossVendor, req.NumericsReport);
            string ikc = TruncateUtf8(RedactText(ikcRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            string hopRaw = BuildHopAdvisorSummary(req.HopPlan, req.HopTelemetry);
            string hop = TruncateUtf8(RedactText(hopRaw, scrubUsers, userOverride, ref redactionCount), MaxSectionBytes);

            var notesList = new List<string>();
            if (req.CustomNotes != null) {
                for (int i = 0; i < req.CustomNotes.Length && notesList.Count < MaxNotesCount; i++) {
                    if (req.CustomNotes[i] == null) continue;
                    notesList.Add(TruncateUtf8(RedactText(req.CustomNotes[i], scrubUsers, userOverride, ref redactionCount), 2048));
                }
            }
            if (req.ErrorStrings != null) {
                for (int i = 0; i < req.ErrorStrings.Length && notesList.Count < MaxNotesCount; i++) {
                    if (req.ErrorStrings[i] == null) continue;
                    notesList.Add("error: " + TruncateUtf8(RedactText(req.ErrorStrings[i], scrubUsers, userOverride, ref redactionCount), 2048));
                }
            }

            // Enforce total bundle byte bound before computing canonical SHA-256 so JSON remains
            // valid and self-consistent with its canonical digest.
            string[] notes = notesList.ToArray();
            Dictionary<string, object> canonicalPayload = BuildCanonicalPayload(
                generatedUtc, preflight, envCompat, pathMig, doctor, fit, ikc, hop, notes, redactionCount);
            string canonicalSha = SwanSpeculativeToolGuard.Sha256Hex(
                SwanSpeculativeToolGuard.CanonicalJsonBytes(canonicalPayload));
            canonicalPayload["canonical_sha256"] = canonicalSha;
            string bundleJson = SwanSpeculativeToolGuard.CanonicalJson(canonicalPayload);

            while (Encoding.UTF8.GetByteCount(bundleJson) > maxBundleBytes && notesList.Count > 0) {
                notesList.RemoveAt(notesList.Count - 1);
                notes = notesList.ToArray();
                canonicalPayload = BuildCanonicalPayload(
                    generatedUtc, preflight, envCompat, pathMig, doctor, fit, ikc, hop, notes, redactionCount);
                canonicalSha = SwanSpeculativeToolGuard.Sha256Hex(
                    SwanSpeculativeToolGuard.CanonicalJsonBytes(canonicalPayload));
                canonicalPayload["canonical_sha256"] = canonicalSha;
                bundleJson = SwanSpeculativeToolGuard.CanonicalJson(canonicalPayload);
            }

            if (Encoding.UTF8.GetByteCount(bundleJson) > maxBundleBytes) {
                int perSectionCap = Math.Max(256, (maxBundleBytes - 1024) / 8);
                preflight = TruncateUtf8(preflight, perSectionCap);
                envCompat = TruncateUtf8(envCompat, perSectionCap);
                pathMig = TruncateUtf8(pathMig, perSectionCap);
                doctor = TruncateUtf8(doctor, perSectionCap);
                fit = TruncateUtf8(fit, perSectionCap);
                ikc = TruncateUtf8(ikc, perSectionCap);
                hop = TruncateUtf8(hop, perSectionCap);
                notes = Array.Empty<string>();
                canonicalPayload = BuildCanonicalPayload(
                    generatedUtc, preflight, envCompat, pathMig, doctor, fit, ikc, hop, notes, redactionCount);
                canonicalSha = SwanSpeculativeToolGuard.Sha256Hex(
                    SwanSpeculativeToolGuard.CanonicalJsonBytes(canonicalPayload));
                canonicalPayload["canonical_sha256"] = canonicalSha;
                bundleJson = SwanSpeculativeToolGuard.CanonicalJson(canonicalPayload);
            }

            var doc = new SupportBundleDocument {
                SchemaVersion = SchemaVersion,
                GeneratedUtc = generatedUtc,
                PreflightSummary = preflight,
                EnvCompatSummary = envCompat,
                PathMigrationSummary = pathMig,
                DoctorSummary = doctor,
                FitSummary = fit,
                IkcSummary = ikc,
                HopAdvisorSummary = hop,
                CustomNotes = notes,
                RedactionCount = redactionCount,
                CanonicalSha256 = canonicalSha,
                BundleJson = bundleJson
            };
            doc.BundleMarkdown = TruncateUtf8(BuildMarkdown(doc), maxBundleBytes);

            string[] leaks;
            bool auditOk = VerifyZeroSecretLeaks(doc, out leaks);
            doc.SecretLeakAuditPassed = auditOk;
            if (!auditOk) {
                throw new InvalidOperationException(
                    "Support bundle failed zero-secret-leak self-audit (categories: " +
                    string.Join(", ", leaks) + ").");
            }

            return doc;
        }

        static bool HasInvalidDriveOrAdsColon(string rawPath)
        {
            int idx = rawPath.IndexOf(':');
            if (idx < 0) return false;
            bool drivePrefix = idx == 1 && rawPath.Length >= 2 &&
                ((rawPath[0] >= 'A' && rawPath[0] <= 'Z') || (rawPath[0] >= 'a' && rawPath[0] <= 'z'));
            return !drivePrefix || rawPath.IndexOf(':', 2) >= 0;
        }

        static bool HasTraversalSegment(string rawPath)
        {
            string[] parts = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++) {
                string seg = parts[i];
                if (seg == "..") return true;
                if (seg.Length >= 2 && seg.StartsWith("..", StringComparison.Ordinal) && seg.TrimEnd('.', ' ').Length == 0)
                    return true;
            }
            return false;
        }

        static bool ValidateDirectoryString(string rawPath, out string fullPath, out string errorCode, out string errorMessage)
        {
            fullPath = null;
            errorCode = null;
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(rawPath)) {
                errorCode = "invalid_target_directory";
                errorMessage = "Directory path must not be empty.";
                return false;
            }
            if (SwanSpeculativeToolGuard.HasControlChar(rawPath)) {
                errorCode = "invalid_target_directory";
                errorMessage = "Directory path must not contain control or NUL characters.";
                return false;
            }
            if (SwanSpeculativeToolGuard.HasInvisibleOrBidiChar(rawPath)) {
                errorCode = "invalid_target_directory";
                errorMessage = "Directory path must not contain invisible or bidi-override characters.";
                return false;
            }
            if (rawPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                rawPath.StartsWith("//?/", StringComparison.Ordinal) ||
                rawPath.StartsWith("//./", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\??\", StringComparison.Ordinal)) {
                errorCode = "blocked_device_path";
                errorMessage = "Windows device paths are forbidden for support bundle export.";
                return false;
            }
            if (rawPath.StartsWith(@"\\", StringComparison.Ordinal) || rawPath.StartsWith("//", StringComparison.Ordinal)) {
                errorCode = "blocked_unc_path";
                errorMessage = "UNC network paths are forbidden for support bundle export.";
                return false;
            }
            if (HasInvalidDriveOrAdsColon(rawPath)) {
                errorCode = "blocked_ads_path";
                errorMessage = "Alternate data stream ':' marker is forbidden in directory path.";
                return false;
            }
            if (HasTraversalSegment(rawPath)) {
                errorCode = "blocked_path_traversal";
                errorMessage = "Path traversal ('..') is forbidden for support bundle export.";
                return false;
            }
            string[] segs = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segs.Length; i++) {
                if (i == 0 && segs[i].Length == 2 && segs[i][1] == ':') continue;
                if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(segs[i])) {
                    errorCode = "blocked_reserved_device_name";
                    errorMessage = "Directory path must not contain a Windows reserved device name.";
                    return false;
                }
            }
            try {
                string resolved = Path.GetFullPath(rawPath);
                string root = Path.GetPathRoot(resolved);
                if (!string.IsNullOrEmpty(root) &&
                    string.Equals(
                        resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase)) {
                    fullPath = root;
                } else {
                    fullPath = resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            } catch (Exception ex) {
                errorCode = "invalid_target_directory";
                errorMessage = SwanSpeculativeToolGuard.RedactSecrets("Invalid directory path: " + ex.Message);
                return false;
            }
            return true;
        }

        static bool ValidateFileStem(string fileStem, out string errorCode, out string errorMessage)
        {
            errorCode = null;
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(fileStem)) {
                errorCode = "invalid_file_stem";
                errorMessage = "fileStem must not be empty.";
                return false;
            }
            if (fileStem.Length > 80) {
                errorCode = "invalid_file_stem";
                errorMessage = "fileStem exceeded 80 characters.";
                return false;
            }
            if (SwanSpeculativeToolGuard.HasControlChar(fileStem) || SwanSpeculativeToolGuard.HasInvisibleOrBidiChar(fileStem)) {
                errorCode = "invalid_file_stem";
                errorMessage = "fileStem must not contain control or invisible characters.";
                return false;
            }
            if (fileStem.IndexOfAny(InvalidFileStemChars) >= 0) {
                errorCode = "blocked_invalid_file_stem";
                errorMessage = "fileStem contains forbidden path, ADS, or wildcard characters.";
                return false;
            }
            if (fileStem == "." || fileStem == ".." || fileStem.IndexOf("..", StringComparison.Ordinal) >= 0) {
                errorCode = "blocked_path_traversal";
                errorMessage = "fileStem must not contain traversal sequences.";
                return false;
            }
            if (fileStem[fileStem.Length - 1] == '.' || fileStem[fileStem.Length - 1] == ' ') {
                errorCode = "invalid_file_stem";
                errorMessage = "fileStem must not end with a dot or space.";
                return false;
            }
            if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(fileStem)) {
                errorCode = "blocked_reserved_device_name";
                errorMessage = "fileStem must not use a Windows reserved device name.";
                return false;
            }
            return true;
        }

        static bool CheckNoReparsePointsInChain(string fullPath, string stopAncestor, out string errorMessage)
        {
            errorMessage = null;
            string current = Path.GetFullPath(fullPath);
            string normStop = string.IsNullOrEmpty(stopAncestor)
                ? null
                : Path.GetFullPath(stopAncestor).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            const int MaxAncestorSteps = 256;
            for (int step = 0; step < MaxAncestorSteps && !string.IsNullOrEmpty(current); step++) {
                try {
                    if (Directory.Exists(current) || File.Exists(current)) {
                        FileAttributes attrs = File.GetAttributes(current);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) {
                            errorMessage = "Reparse point (symlink/junction) forbidden in export path: " + current;
                            return false;
                        }
                    }
                } catch (UnauthorizedAccessException) {
                    errorMessage = "Access denied while inspecting export path attributes.";
                    return false;
                } catch (IOException) {
                    errorMessage = "I/O error while inspecting export path attributes.";
                    return false;
                }

                string trimmedCurrent = current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (normStop != null && string.Equals(trimmedCurrent, normStop, StringComparison.OrdinalIgnoreCase))
                    break;

                string root = Path.GetPathRoot(current);
                if (!string.IsNullOrEmpty(root) &&
                    string.Equals(
                        current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase)) {
                    break;
                }

                DirectoryInfo parent = Directory.GetParent(current);
                if (parent == null) break;
                string next = parent.FullName;
                if (string.Equals(next, current, StringComparison.OrdinalIgnoreCase)) break;
                current = next;
            }
            return true;
        }

        static bool IsPathReparsePoint(string path, out bool exists, out string errorMessage)
        {
            exists = false;
            errorMessage = null;
            try {
                FileAttributes attrs = File.GetAttributes(path);
                exists = true;
                return (attrs & FileAttributes.ReparsePoint) != 0;
            } catch (FileNotFoundException) {
                return false;
            } catch (DirectoryNotFoundException) {
                return false;
            } catch (UnauthorizedAccessException) {
                errorMessage = "Access denied inspecting file attributes.";
                return true;
            } catch (IOException) {
                errorMessage = "I/O error inspecting file attributes.";
                return true;
            }
        }

        static void WriteAtomicUtf8(string destinationPath, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(destinationPath);
            string tempPath = Path.Combine(dir, ".bundle-" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }
                if (File.Exists(destinationPath)) {
                    FileAttributes existingAttrs = File.GetAttributes(destinationPath);
                    if ((existingAttrs & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Destination file is a reparse point.");
                    File.Replace(tempPath, destinationPath, null);
                } else {
                    File.Move(tempPath, destinationPath);
                }
            } finally {
                try {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                } catch { }
            }
        }

        internal SupportBundleWriteResult WriteBundleToDirectory(
            SupportBundleDocument bundle,
            string targetDirectory,
            string allowedBaseDirectory = null,
            string fileStem = DefaultFileStem,
            int maxBundleBytes = DefaultMaxBundleBytes)
        {
            if (bundle == null) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "null_bundle",
                    ErrorMessage = "Support bundle document is required."
                };
            }

            string errCode;
            string errMsg;
            if (!ValidateFileStem(fileStem, out errCode, out errMsg)) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = errCode,
                    ErrorMessage = errMsg
                };
            }

            string targetFull;
            if (!ValidateDirectoryString(targetDirectory, out targetFull, out errCode, out errMsg)) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = errCode,
                    ErrorMessage = errMsg
                };
            }

            string baseFull = null;
            if (!string.IsNullOrEmpty(allowedBaseDirectory)) {
                if (!ValidateDirectoryString(allowedBaseDirectory, out baseFull, out errCode, out errMsg)) {
                    return new SupportBundleWriteResult {
                        Written = false,
                        ErrorCode = errCode,
                        ErrorMessage = errMsg
                    };
                }
                if (!SwanSpeculativeToolGuard.IsWithinRoot(targetFull, baseFull)) {
                    return new SupportBundleWriteResult {
                        Written = false,
                        ErrorCode = "outside_allowed_directory",
                        ErrorMessage = "Target directory escapes allowedBaseDirectory."
                    };
                }
            }

            string[] leaks;
            if (!VerifyZeroSecretLeaks(bundle, out leaks)) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "secret_leak_detected",
                    ErrorMessage = "Refused to write support bundle failing zero-secret-leak audit: " + string.Join(", ", leaks)
                };
            }

            int boundedLimit = ClampMaxBundleBytes(maxBundleBytes);
            byte[] jsonBytes = Encoding.UTF8.GetBytes(bundle.BundleJson ?? "");
            byte[] mdBytes = Encoding.UTF8.GetBytes(bundle.BundleMarkdown ?? "");
            if (jsonBytes.Length == 0 || jsonBytes.Length > boundedLimit || mdBytes.Length > boundedLimit) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "bundle_size_out_of_bounds",
                    ErrorMessage = string.Format(
                        CultureInfo.InvariantCulture,
                        "Support bundle byte sizes (json={0}, md={1}) must be in (0, {2}].",
                        jsonBytes.Length, mdBytes.Length, boundedLimit)
                };
            }

            string reparseErr;
            if (!CheckNoReparsePointsInChain(targetFull, null, out reparseErr)) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "blocked_reparse_point",
                    ErrorMessage = reparseErr
                };
            }

            if (File.Exists(targetFull)) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "invalid_target_directory",
                    ErrorMessage = "Target path refers to an existing file, not a directory."
                };
            }

            try {
                if (!Directory.Exists(targetFull))
                    Directory.CreateDirectory(targetFull);

                if (!CheckNoReparsePointsInChain(targetFull, baseFull, out reparseErr)) {
                    return new SupportBundleWriteResult {
                        Written = false,
                        ErrorCode = "blocked_reparse_point",
                        ErrorMessage = reparseErr
                    };
                }

                string jsonPath = Path.GetFullPath(Path.Combine(targetFull, fileStem + ".json"));
                string mdPath = Path.GetFullPath(Path.Combine(targetFull, fileStem + ".md"));
                if (!SwanSpeculativeToolGuard.IsWithinRoot(jsonPath, targetFull) ||
                    !SwanSpeculativeToolGuard.IsWithinRoot(mdPath, targetFull)) {
                    return new SupportBundleWriteResult {
                        Written = false,
                        ErrorCode = "blocked_path_traversal",
                        ErrorMessage = "Output file path escaped target directory."
                    };
                }

                bool exists;
                string attrErr;
                if (IsPathReparsePoint(jsonPath, out exists, out attrErr) ||
                    IsPathReparsePoint(mdPath, out exists, out attrErr)) {
                    return new SupportBundleWriteResult {
                        Written = false,
                        ErrorCode = "blocked_reparse_point",
                        ErrorMessage = attrErr ?? "Output file target is a reparse point."
                    };
                }

                WriteAtomicUtf8(jsonPath, jsonBytes);
                WriteAtomicUtf8(mdPath, mdBytes);

                return new SupportBundleWriteResult {
                    Written = true,
                    BundleDirectory = targetFull,
                    JsonPath = jsonPath,
                    MarkdownPath = mdPath,
                    JsonBytes = jsonBytes.Length,
                    MarkdownBytes = mdBytes.Length,
                    CanonicalSha256 = bundle.CanonicalSha256
                };
            } catch (UnauthorizedAccessException ex) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "directory_not_writable",
                    ErrorMessage = SwanSpeculativeToolGuard.RedactSecrets(ex.Message)
                };
            } catch (IOException ex) {
                return new SupportBundleWriteResult {
                    Written = false,
                    ErrorCode = "io_write_failed",
                    ErrorMessage = SwanSpeculativeToolGuard.RedactSecrets(ex.Message)
                };
            }
        }
    }
}
