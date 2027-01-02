using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal enum SwanCommitStatus
    {
        Committed,
        ArgumentDrift,
        ToolNameMismatch,
        Expired,
        UnknownDraft,
        PolicyBlocked,
        Aborted,
        TimedOut,
        AlreadyFinalized,
        WorkspaceDrift,
        ExecutionError
    }

    internal sealed class SwanPolicyViolationException : ArgumentException
    {
        internal string ReasonCode { get; }

        internal SwanPolicyViolationException(string reasonCode, string message)
            : base((reasonCode ?? "policy_blocked") + ": " + (message ?? "Policy violation."))
        {
            ReasonCode = string.IsNullOrEmpty(reasonCode) ? "policy_blocked" : reasonCode;
        }
    }

    internal sealed class SwanToolCall
    {
        internal string ToolName { get; }
        internal IDictionary<string, object> Args { get; }
        internal string RawStream { get; }

        internal SwanToolCall(string toolName, IDictionary<string, object> args = null, string rawStream = null)
        {
            ToolName = toolName;
            Args = args ?? new Dictionary<string, object>(StringComparer.Ordinal);
            RawStream = rawStream;
        }
    }

    internal sealed class SwanToolExecutionResult
    {
        internal string ToolName { get; }
        internal object Payload { get; }
        internal int OutputBytes { get; }
        internal bool Truncated { get; }
        internal double DurationMs { get; }

        internal SwanToolExecutionResult(string toolName, object payload, int outputBytes, bool truncated, double durationMs)
        {
            ToolName = toolName;
            Payload = payload;
            OutputBytes = outputBytes;
            Truncated = truncated;
            DurationMs = durationMs;
        }
    }

    internal sealed class SwanSpeculativeHandle
    {
        internal string DraftId { get; }
        internal bool Accepted { get; }
        internal string SpecFingerprint { get; }
        internal string PrefixSha256 { get; }
        internal string WorkspaceFingerprint { get; }
        internal string RejectedReason { get; }
        internal string ReasonCode { get; }

        internal SwanSpeculativeHandle(
            string draftId,
            bool accepted,
            string specFingerprint,
            string prefixSha256,
            string workspaceFingerprint = null,
            string rejectedReason = null,
            string reasonCode = null)
        {
            DraftId = draftId;
            Accepted = accepted;
            SpecFingerprint = specFingerprint;
            PrefixSha256 = prefixSha256;
            WorkspaceFingerprint = workspaceFingerprint;
            RejectedReason = rejectedReason;
            ReasonCode = reasonCode;
        }
    }

    internal sealed class SwanCommitDecision
    {
        internal string DraftId { get; }
        internal bool Committed { get; }
        internal SwanCommitStatus Status { get; }
        internal object Output { get; }
        internal int OutputBytes { get; }
        internal bool Truncated { get; }
        internal string DiscardedReason { get; }
        internal string SpecFingerprint { get; }
        internal string FinalFingerprint { get; }
        internal string SpecPrefixSha256 { get; }
        internal string SpecWorkspaceFingerprint { get; }
        internal string FinalWorkspaceFingerprint { get; }
        internal double WaitMs { get; }
        internal double SpecDurationMs { get; }

        internal SwanCommitDecision(
            string draftId,
            bool committed,
            SwanCommitStatus status,
            object output,
            int outputBytes,
            bool truncated,
            string discardedReason,
            string specFingerprint,
            string finalFingerprint,
            string specPrefixSha256,
            string specWorkspaceFingerprint,
            string finalWorkspaceFingerprint,
            double waitMs,
            double specDurationMs)
        {
            DraftId = draftId;
            Committed = committed;
            Status = status;
            Output = committed ? output : null;
            OutputBytes = committed ? outputBytes : 0;
            Truncated = committed && truncated;
            DiscardedReason = discardedReason;
            SpecFingerprint = specFingerprint;
            FinalFingerprint = finalFingerprint;
            SpecPrefixSha256 = specPrefixSha256;
            SpecWorkspaceFingerprint = specWorkspaceFingerprint;
            FinalWorkspaceFingerprint = finalWorkspaceFingerprint;
            WaitMs = waitMs;
            SpecDurationMs = specDurationMs;
        }
    }

    internal sealed class SwanSpeculativeOptions
    {
        internal int MaxWorkers { get; set; } = 4;
        internal TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(2);
        internal TimeSpan DraftTtl { get; set; } = TimeSpan.FromSeconds(30);
        internal int MaxOutputBytes { get; set; } = 64 * 1024;
        internal int MaxOutputLines { get; set; } = 1000;
        internal int MaxCacheEntries { get; set; } = 64;
        internal int MaxCacheBytes { get; set; } = 2 * 1024 * 1024;
        internal int MaxInFlight { get; set; } = 8;
        internal bool VerifyWorkspaceSnapshot { get; set; } = true;
        internal Func<DateTimeOffset> Clock { get; set; }
        internal IDictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> ToolHooks { get; set; }
    }

    internal sealed class SwanTurnProfile
    {
        internal string Name { get; }
        internal double ReadOnlyFraction { get; }
        internal double ExactMatchHitRate { get; }
        internal double ThinkLeadMs { get; }
        internal double ToolLatencyMs { get; }
        internal double AbortOverheadMs { get; }
        internal double LlmTurnMs { get; }
        internal int Turns { get; }
        internal string AssumptionTag { get; }

        internal SwanTurnProfile(
            string name,
            double readOnlyFraction,
            double exactMatchHitRate,
            double thinkLeadMs,
            double toolLatencyMs,
            double abortOverheadMs = 2.0,
            double llmTurnMs = 1500.0,
            int turns = 100,
            string assumptionTag = "[MODEL_ASSUMPTION]")
        {
            Name = name;
            ReadOnlyFraction = readOnlyFraction;
            ExactMatchHitRate = exactMatchHitRate;
            ThinkLeadMs = thinkLeadMs;
            ToolLatencyMs = toolLatencyMs;
            AbortOverheadMs = abortOverheadMs;
            LlmTurnMs = llmTurnMs;
            Turns = turns;
            AssumptionTag = assumptionTag;
        }
    }

    internal sealed class SwanSimulationResult
    {
        internal string ProfileName { get; set; }
        internal string AssumptionTag { get; set; }
        internal double SerialToolWaitMs { get; set; }
        internal double SpeculativeToolWaitMs { get; set; }
        internal double WaitHiddenFraction { get; set; }
        internal double WaitHiddenPct { get; set; }
        internal double ReadOnlyWaitHiddenPct { get; set; }
        internal double E2ETurnLatencyReductionPct { get; set; }
        internal double PaperAnchorSweBenchPct { get; set; }
        internal double DeltaVsPaperSweBenchPctPts { get; set; }
        internal string Note { get; set; }
    }

    internal static class SwanPaperAnchor
    {
        internal const string Source = "arXiv:2612.00940 (Dec 1, 2026), Zihe Song et al.";
        internal const string Title = "SWAN: Speculate Wide, Answer Narrow";
        internal const string ModelsReported = "Qwen3-8B / Qwen3-4B";
        internal const double SweBenchVerifiedWaitHiddenPct = 85.7;
        internal const double GaiaWaitHiddenPct = 67.2;
        internal const double BirdWaitHiddenPct = 29.5;
        internal const string SporkSpeedupRange = "1.5-3.4x";
        internal const double TheoreticalE2ELatencyReductionPct = 70.0;
    }

    // Port of swan_speculator.py (arXiv:2612.00940 SWAN) fail-closed read-only speculative tool-call guard.
    // Zero external dependencies, pure C# 7.3, Windows reparse-point & NTFS hardening included.
    internal static class SwanSpeculativeToolGuard
    {
        internal const int MaxRegexPatternLength = 256;
        internal const int MaxGrepFiles = 200;
        internal const int MaxGrepFileBytes = 512 * 1024;
        internal const int MaxGrepMatchesDefault = 50;
        internal const int MaxGrepMatchesHard = 200;
        internal const int MaxListDirEntries = 500;
        internal const int MaxDiffPathSectionsScan = 2000;
        internal const int MaxCanonicalJsonDepth = 32;
        static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

        internal static readonly HashSet<string> AllowedReadOnlyTools = new HashSet<string>(StringComparer.Ordinal) {
            "read_file",
            "list_dir",
            "grep_search",
            "stat_file",
            "git_status_ro",
            "git_diff_ro"
        };

        static readonly HashSet<string> KnownMutatingOrDangerousTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "write_file", "edit_file", "replace_file_content", "append_file",
            "delete_file", "remove_file", "rm", "unlink", "rmdir",
            "mv", "rename_file", "cp", "copy_file", "chmod", "chown", "mkdir", "touch",
            "bash", "sh", "zsh", "cmd", "powershell", "pwsh", "shell",
            "run_command", "exec", "eval", "spawn", "subprocess", "python", "node",
            "curl", "wget", "http_get", "http_post", "fetch", "web_fetch", "network_request",
            "env", "get_env", "set_env", "printenv", "export_env",
            "git_commit", "git_push", "git_pull", "git_reset", "git_checkout",
            "git_clean", "git_rebase", "git_merge", "git_apply"
        };

        static readonly Dictionary<string, HashSet<string>> AllowedArgKeys =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal) {
                ["read_file"] = new HashSet<string>(StringComparer.Ordinal) { "path", "start_line", "end_line" },
                ["list_dir"] = new HashSet<string>(StringComparer.Ordinal) { "path" },
                ["grep_search"] = new HashSet<string>(StringComparer.Ordinal) { "pattern", "path", "literal", "max_matches" },
                ["stat_file"] = new HashSet<string>(StringComparer.Ordinal) { "path" },
                ["git_status_ro"] = new HashSet<string>(StringComparer.Ordinal) { "path" },
                ["git_diff_ro"] = new HashSet<string>(StringComparer.Ordinal) { "path", "staged" }
            };

        static readonly HashSet<string> SecretDirNames = new HashSet<string>(StringComparer.Ordinal) {
            ".ssh", ".aws", ".gnupg", ".kube"
        };

        static readonly string[] SecretBasenamePatterns = {
            ".env", ".env.*", "*.env", ".envrc",
            "*.key", "*.pem", "*.p12", "*.pfx", "*.jks", "*.keystore", "*.ppk", "*.kdbx", "*.der",
            "id_rsa*", "id_ed25519*", "id_ecdsa*", "id_dsa*",
            ".netrc", ".npmrc", ".pypirc", ".pgpass", ".htpasswd", ".git-credentials",
            "credentials*", "secrets*", "service-account*.json", "client_secret*.json", "*token*"
        };

        static readonly Regex[] SecretBasenameRegexes = BuildGlobRegexes(SecretBasenamePatterns);

        static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        static readonly char[] InvalidWindowsPathChars = { '<', '>', '"', '|', '?', '*' };

        static readonly Dictionary<char, char> ConfusableMap = new Dictionary<char, char> {
            // Cyrillic lowercase & uppercase homoglyphs
            ['\u0430'] = 'a', ['\u0410'] = 'A',
            ['\u0432'] = 'b', ['\u0412'] = 'B',
            ['\u0441'] = 'c', ['\u0421'] = 'C',
            ['\u0435'] = 'e', ['\u0415'] = 'E',
            ['\u043d'] = 'h', ['\u041d'] = 'H',
            ['\u0456'] = 'i', ['\u0406'] = 'I',
            ['\u0458'] = 'j', ['\u0408'] = 'J',
            ['\u043a'] = 'k', ['\u041a'] = 'K',
            ['\u043c'] = 'm', ['\u041c'] = 'M',
            ['\u043e'] = 'o', ['\u041e'] = 'O',
            ['\u0440'] = 'p', ['\u0420'] = 'P',
            ['\u0455'] = 's', ['\u0405'] = 'S',
            ['\u0442'] = 't', ['\u0422'] = 'T',
            ['\u0445'] = 'x', ['\u0425'] = 'X',
            ['\u0443'] = 'y', ['\u0423'] = 'Y',
            ['\u0437'] = '3', ['\u0417'] = '3',
            ['\u0433'] = 'r', ['\u0413'] = 'r',
            ['\u043f'] = 'n', ['\u0438'] = 'u',
            ['\u044c'] = 'b',
            ['\u0454'] = 'e', ['\u0404'] = 'E',
            ['\u04cf'] = 'l', ['\u04c0'] = 'l',
            // Greek lowercase & uppercase homoglyphs
            ['\u03b1'] = 'a', ['\u0391'] = 'A',
            ['\u03b2'] = 'b', ['\u0392'] = 'B',
            ['\u03b5'] = 'e', ['\u0395'] = 'E',
            ['\u03b7'] = 'n', ['\u0397'] = 'H',
            ['\u03b9'] = 'i', ['\u0399'] = 'I',
            ['\u03ba'] = 'k', ['\u039a'] = 'K',
            ['\u03bc'] = 'm', ['\u039c'] = 'M',
            ['\u03bd'] = 'v', ['\u039d'] = 'N',
            ['\u03bf'] = 'o', ['\u039f'] = 'O',
            ['\u03c1'] = 'p', ['\u03a1'] = 'P',
            ['\u03c4'] = 't', ['\u03a4'] = 'T',
            ['\u03c5'] = 'u', ['\u03a5'] = 'Y',
            ['\u03c7'] = 'x', ['\u03a7'] = 'X',
            ['\u03b6'] = 'z', ['\u0396'] = 'Z',
            // Latin dotless / misc lookalikes
            ['\u0131'] = 'i', ['\u0237'] = 'j', ['\u017f'] = 's',
            ['\u2024'] = '.', ['\u2025'] = '.', ['\u3002'] = '.', ['\uff0e'] = '.',
            ['\u2044'] = '/', ['\u2215'] = '/', ['\uff0f'] = '/',
            ['\uff3c'] = '\\', ['\u29f5'] = '\\', ['\u2216'] = '\\'
        };

        static readonly Regex DrivePrefixRegex = new Regex(@"^[A-Za-z]:", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        static readonly Regex UrlSchemeRegex = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]*://", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
        static readonly Regex NestedQuantifierRegex = new Regex(@"\([^()]*[+*][^()]*\)[+*]|\([^()]*\|[^()]*\)[+*]{2,}", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);

        // Secret redaction regexes (compiled with match timeout against ReDoS).
        static readonly Regex PemPrivateKeyRegex = new Regex(
            @"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END\s+[A-Z0-9 ]*PRIVATE KEY-----",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex AwsAccessKeyRegex = new Regex(
            @"\b(?:AKIA|ASIA|AROA|AIDA|ABIA|ACCA)[0-9A-Z]{16}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex OpenAiAnthropicKeyRegex = new Regex(
            @"\bsk-(?:proj-|ant-[A-Za-z0-9_-]{1,32}-|live-|test-)?[A-Za-z0-9_-]{16,}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex GitHubTokenRegex = new Regex(
            @"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b|\bgithub_pat_[A-Za-z0-9_]{22,}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex SlackTokenRegex = new Regex(
            @"\bxox[baprs]-[A-Za-z0-9-]{10,}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex GoogleApiKeyRegex = new Regex(
            @"\bAIza[0-9A-Za-z_-]{35}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex JwtRegex = new Regex(
            @"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex BearerTokenRegex = new Regex(
            @"(?i)(\bBearer\s+)([A-Za-z0-9._~+/=-]{12,})",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex UrlBasicAuthRegex = new Regex(
            @"(https?://[^/\s:@]+:)([^@\s/]+)(@)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex UrlQuerySecretRegex = new Regex(
            @"(?i)([?&](?:password|passwd|pwd|secret|token|access_token|api_key|apikey|auth|client_secret|sig|signature)=)([^&\s#""']+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        static readonly Regex EnvAssignmentSecretRegex = new Regex(
            @"(?im)((?:^|[+\-\s{,])(?:[""']?)(?:[A-Za-z0-9_]*(?:PASSWORD|PASSWD|PWD|SECRET|API_KEY|APIKEY|API-KEY|ACCESS_TOKEN|AUTH_TOKEN|REFRESH_TOKEN|PRIVATE_KEY|CLIENT_SECRET|AWS_SECRET_ACCESS_KEY|BEARER_TOKEN|TOKEN))(?:[""']?)\s*[:=]\s*(?:[""']?))([^\s""'&,;}\r\n]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);

        internal static readonly SwanTurnProfile[] DefaultSimProfiles = {
            new SwanTurnProfile("swe_bench_heavy_read_exact_match", 0.82, 0.65, 140.0, 45.0, 2.0, 1200.0),
            new SwanTurnProfile("interactive_code_review_high_hit", 0.90, 0.80, 180.0, 60.0, 2.0, 1500.0),
            new SwanTurnProfile("mixed_edit_and_read_agent", 0.60, 0.55, 100.0, 40.0, 2.0, 1400.0),
            new SwanTurnProfile("volatile_draft_low_hit", 0.75, 0.10, 80.0, 30.0, 3.0, 1200.0)
        };

        static Regex[] BuildGlobRegexes(string[] patterns)
        {
            var result = new Regex[patterns.Length];
            for (int i = 0; i < patterns.Length; i++) {
                string escaped = Regex.Escape(patterns[i]).Replace(@"\*", ".*").Replace(@"\?", ".");
                result[i] = new Regex("^" + escaped + "$", RegexOptions.CultureInvariant | RegexOptions.Compiled, RegexTimeout);
            }
            return result;
        }

        internal static bool HasControlChar(string text)
        {
            for (int i = 0; i < text.Length; i++) {
                char ch = text[i];
                if (ch < 0x20 || ch == 0x7F || char.IsControl(ch)) return true;
            }
            return false;
        }

        internal static bool HasInvisibleOrBidiChar(string text)
        {
            for (int i = 0; i < text.Length; i++) {
                char ch = text[i];
                if ((ch >= '\u200B' && ch <= '\u200F') ||
                    (ch >= '\u202A' && ch <= '\u202E') ||
                    (ch >= '\u2060' && ch <= '\u206F') ||
                    ch == '\uFEFF' || ch == '\u00AD' || ch == '\u034F' || ch == '\u061C' ||
                    ch == '\u115F' || ch == '\u1160' || ch == '\u17B4' || ch == '\u17B5' ||
                    ch == '\u180E' || ch == '\u3164' || ch == '\uFFA0')
                    return true;
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.Format)
                    return true;
            }
            return false;
        }

        static bool TryNormalizeNfkc(string text, out string normalized)
        {
            normalized = null;
            try {
                normalized = text.Normalize(NormalizationForm.FormKC);
                return true;
            } catch (ArgumentException) {
                return false;
            }
        }

        static string FoldConfusables(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++) {
                char ch = text[i];
                char mapped;
                sb.Append(ConfusableMap.TryGetValue(ch, out mapped) ? mapped : ch);
            }
            return sb.ToString();
        }

        static bool IsAsciiString(string text)
        {
            for (int i = 0; i < text.Length; i++) {
                if (text[i] > 0x7F) return false;
            }
            return true;
        }

        internal static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create()) {
                byte[] hash = sha.ComputeHash(data ?? new byte[0]);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        internal static string Sha256Hex(string text)
        {
            return Sha256Hex(Encoding.UTF8.GetBytes(text ?? ""));
        }

        internal static byte[] CanonicalJsonBytes(object value)
        {
            var sb = new StringBuilder(128);
            WriteCanonicalJson(value, sb, 0);
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        internal static string CanonicalJson(object value)
        {
            var sb = new StringBuilder(128);
            WriteCanonicalJson(value, sb, 0);
            return sb.ToString();
        }

        static void WriteCanonicalJson(object value, StringBuilder sb, int depth)
        {
            if (depth > MaxCanonicalJsonDepth)
                throw new SwanPolicyViolationException("blocked_invalid_args", "JSON nesting depth exceeded limit.");

            if (value == null) {
                sb.Append("null");
                return;
            }

            if (value is bool b) {
                sb.Append(b ? "true" : "false");
                return;
            }

            if (value is string s) {
                WriteCanonicalJsonString(s, sb);
                return;
            }

            if (value is sbyte || value is byte || value is short || value is ushort ||
                value is int || value is uint || value is long || value is ulong) {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            if (value is float f) {
                if (float.IsNaN(f) || float.IsInfinity(f))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "NaN/Infinity numbers are forbidden in canonical JSON.");
                sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is double d) {
                if (double.IsNaN(d) || double.IsInfinity(d))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "NaN/Infinity numbers are forbidden in canonical JSON.");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is decimal m) {
                sb.Append(m.ToString(CultureInfo.InvariantCulture));
                return;
            }

            var dict = value as IDictionary<string, object>;
            if (dict != null) {
                var keys = dict.Keys.ToArray();
                for (int i = 0; i < keys.Length; i++) {
                    if (keys[i] == null)
                        throw new SwanPolicyViolationException("blocked_invalid_args", "Null dictionary key forbidden.");
                }
                Array.Sort(keys, StringComparer.Ordinal);
                sb.Append('{');
                for (int i = 0; i < keys.Length; i++) {
                    if (i > 0) sb.Append(',');
                    WriteCanonicalJsonString(keys[i], sb);
                    sb.Append(':');
                    WriteCanonicalJson(dict[keys[i]], sb, depth + 1);
                }
                sb.Append('}');
                return;
            }

            if (value is System.Collections.IDictionary rawDict) {
                var stringMap = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (System.Collections.DictionaryEntry entry in rawDict) {
                    string keyStr = entry.Key as string;
                    if (keyStr == null)
                        throw new SwanPolicyViolationException("blocked_invalid_args", "Argument dictionary keys must be strings.");
                    stringMap[keyStr] = entry.Value;
                }
                WriteCanonicalJson(stringMap, sb, depth);
                return;
            }

            if (value is System.Collections.IEnumerable seq) {
                sb.Append('[');
                bool first = true;
                foreach (object item in seq) {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteCanonicalJson(item, sb, depth + 1);
                }
                sb.Append(']');
                return;
            }

            throw new SwanPolicyViolationException("blocked_invalid_args", "Unsupported value type in canonical JSON: " + value.GetType().Name);
        }

        static void WriteCanonicalJsonString(string s, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++) {
                char ch = s[i];
                switch (ch) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20 || ch > 0x7E) {
                            sb.Append("\\u");
                            sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        } else {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        internal static string ComputeToolFingerprint(string toolName, IDictionary<string, object> args)
        {
            if (toolName == null)
                throw new SwanPolicyViolationException("blocked_invalid_tool_name", "tool_name must not be null.");
            if (args == null)
                throw new SwanPolicyViolationException("blocked_invalid_args", "args must be a JSON object.");
            var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["args"] = args,
                ["tool_name"] = toolName
            };
            return Sha256Hex(CanonicalJsonBytes(payload));
        }

        // Exact ASCII allowlist check. Never folds case or NFKC to permit a tool.
        internal static string ValidateToolName(string toolName)
        {
            if (string.IsNullOrEmpty(toolName))
                throw new SwanPolicyViolationException("blocked_invalid_tool_name", "tool name must be a non-empty string.");

            if (HasControlChar(toolName))
                throw new SwanPolicyViolationException("blocked_control_char_tool", "control character forbidden in tool name.");

            if (HasInvisibleOrBidiChar(toolName))
                throw new SwanPolicyViolationException("blocked_invisible_or_bidi_tool", "zero-width, format, or bidi-override character forbidden in tool name.");

            string nfkc;
            if (!TryNormalizeNfkc(toolName, out nfkc))
                throw new SwanPolicyViolationException("blocked_invalid_tool_name", "invalid Unicode sequence in tool name.");
            if (!string.Equals(nfkc, toolName, StringComparison.Ordinal))
                throw new SwanPolicyViolationException("blocked_nfkc_trick_tool", "NFKC-non-normal tool name forbidden.");

            if (!IsAsciiString(toolName))
                throw new SwanPolicyViolationException("blocked_unicode_homoglyph_tool", "non-ASCII characters forbidden in tool name.");

            if (AllowedReadOnlyTools.Contains(toolName))
                return toolName;

            if (!string.Equals(toolName.Trim(), toolName, StringComparison.Ordinal))
                throw new SwanPolicyViolationException("blocked_whitespace_trick_tool", "leading/trailing whitespace forbidden in tool name.");

            string lowered = toolName.ToLowerInvariant();
            if (AllowedReadOnlyTools.Contains(lowered))
                throw new SwanPolicyViolationException("blocked_case_trick_tool", "exact lowercase name required; got '" + toolName + "'.");

            if (KnownMutatingOrDangerousTools.Contains(lowered))
                throw new SwanPolicyViolationException("blocked_mutating_or_dangerous_tool", "tool '" + toolName + "' is explicitly forbidden in speculative mode.");

            foreach (string allowed in AllowedReadOnlyTools) {
                if (lowered.IndexOf(allowed, StringComparison.Ordinal) >= 0)
                    throw new SwanPolicyViolationException("blocked_disguised_tool", "disguised/wrapped tool name forbidden: '" + toolName + "'.");
            }

            throw new SwanPolicyViolationException("blocked_unknown_tool", "tool '" + toolName + "' is not in the read-only allowlist.");
        }

        static string NormalizeComponentForSecretCheck(string part)
        {
            if (string.IsNullOrEmpty(part)) return "";
            string nfkc;
            string s = TryNormalizeNfkc(part, out nfkc) ? nfkc : part;
            string folded = FoldConfusables(s);
            return folded.TrimEnd('.', ' ').ToLowerInvariant();
        }

        internal static bool IsWindowsReservedDeviceName(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return false;
            string nfkc;
            string s = TryNormalizeNfkc(segment, out nfkc) ? nfkc : segment;
            string folded = FoldConfusables(s).TrimEnd('.', ' ');
            if (folded.Length == 0) return false;
            int dot = folded.IndexOf('.');
            string stem = dot >= 0 ? folded.Substring(0, dot).TrimEnd(' ') : folded;
            return WindowsReservedNames.Contains(stem);
        }

        internal static bool IsSecretPathComponent(string part)
        {
            string norm = NormalizeComponentForSecretCheck(part);
            if (norm.Length == 0 || norm == "." || norm == "..") return false;
            if (SecretDirNames.Contains(norm)) return true;
            for (int i = 0; i < SecretBasenameRegexes.Length; i++) {
                try {
                    if (SecretBasenameRegexes[i].IsMatch(norm)) return true;
                } catch (RegexMatchTimeoutException) {
                    return true; // Fail closed on timeout.
                }
            }
            return false;
        }

        internal static bool IsSecretRelativeOrAbsolutePath(string pathStr)
        {
            if (string.IsNullOrEmpty(pathStr)) return false;
            string nfkc;
            string s = TryNormalizeNfkc(pathStr, out nfkc) ? nfkc : pathStr;
            string[] rawParts = s.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++) {
                if (IsSecretPathComponent(rawParts[i])) return true;
                if (i + 1 < rawParts.Length) {
                    string curr = NormalizeComponentForSecretCheck(rawParts[i]);
                    string next = NormalizeComponentForSecretCheck(rawParts[i + 1]);
                    if (curr == ".git" && next == "config") return true;
                }
            }
            return false;
        }

        internal static bool IsWithinRoot(string candidatePath, string rootFull)
        {
            if (string.IsNullOrEmpty(candidatePath) || string.IsNullOrEmpty(rootFull)) return false;
            string normRoot = Path.GetFullPath(rootFull).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normCandidate = Path.GetFullPath(candidatePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(normCandidate, normRoot, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = normRoot + Path.DirectorySeparatorChar;
            return normCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static string GetRelativePathCompat(string rootFull, string targetFull)
        {
            string normRoot = Path.GetFullPath(rootFull).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normTarget = Path.GetFullPath(targetFull);
            if (string.Equals(normTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), normRoot, StringComparison.OrdinalIgnoreCase))
                return ".";
            string prefix = normRoot + Path.DirectorySeparatorChar;
            if (!normTarget.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new SwanPolicyViolationException("blocked_symlink_escape", "path escaped workspace root.");
            return normTarget.Substring(prefix.Length);
        }

        static bool IsReparsePointOrFailClosed(string path, out bool exists)
        {
            exists = false;
            try {
                FileAttributes attrs = File.GetAttributes(path);
                exists = true;
                return (attrs & FileAttributes.ReparsePoint) != 0;
            } catch (FileNotFoundException) {
                return false;
            } catch (DirectoryNotFoundException) {
                return false;
            } catch (PathTooLongException) {
                throw new SwanPolicyViolationException("blocked_invalid_path", "path exceeded maximum length.");
            } catch (UnauthorizedAccessException) {
                throw new SwanPolicyViolationException("blocked_reparse_point_or_access", "access denied while checking path attributes.");
            } catch (IOException) {
                throw new SwanPolicyViolationException("blocked_reparse_point_or_access", "I/O error while checking path attributes.");
            }
        }

        internal static string ResolveSafeWorkspacePath(
            string workspaceRoot,
            string rawPath,
            bool allowRoot = false,
            bool mustExist = true)
        {
            if (rawPath == null)
                throw new SwanPolicyViolationException("blocked_invalid_path", "path must be a string.");
            if (HasControlChar(rawPath))
                throw new SwanPolicyViolationException("blocked_invalid_path", "control character or NUL forbidden in path.");
            if (HasInvisibleOrBidiChar(rawPath))
                throw new SwanPolicyViolationException("blocked_invisible_or_bidi_path", "zero-width, format, or bidi-override character forbidden in path.");

            string nfkc;
            if (!TryNormalizeNfkc(rawPath, out nfkc))
                throw new SwanPolicyViolationException("blocked_invalid_path", "invalid Unicode sequence in path.");
            if (!string.Equals(nfkc, rawPath, StringComparison.Ordinal))
                throw new SwanPolicyViolationException("blocked_nfkc_trick_path", "NFKC-non-normal path forbidden.");

            if (rawPath.Length == 0) {
                if (allowRoot) rawPath = ".";
                else throw new SwanPolicyViolationException("blocked_invalid_path", "path must not be empty.");
            }

            if (UrlSchemeRegex.IsMatch(rawPath))
                throw new SwanPolicyViolationException("blocked_scheme_path", "URL scheme forbidden in path.");
            if (rawPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                rawPath.StartsWith("//?/", StringComparison.Ordinal) ||
                rawPath.StartsWith("//./", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\??\", StringComparison.Ordinal))
                throw new SwanPolicyViolationException("blocked_device_path", "Windows device path forbidden.");
            if (rawPath.StartsWith(@"\\", StringComparison.Ordinal) || rawPath.StartsWith("//", StringComparison.Ordinal))
                throw new SwanPolicyViolationException("blocked_unc_or_abs_path", "UNC/rooted path forbidden.");
            if (DrivePrefixRegex.IsMatch(rawPath))
                throw new SwanPolicyViolationException("blocked_drive_path", "drive-letter path forbidden.");
            if (rawPath[0] == '/' || rawPath[0] == '\\')
                throw new SwanPolicyViolationException("blocked_absolute_path", "absolute path forbidden.");
            if (rawPath.IndexOf(':') >= 0)
                throw new SwanPolicyViolationException("blocked_ads_path", "colon/NTFS ADS forbidden in path.");
            if (rawPath[0] == '-')
                throw new SwanPolicyViolationException("blocked_option_injection_path", "leading dash forbidden in path.");
            if (rawPath.IndexOfAny(InvalidWindowsPathChars) >= 0)
                throw new SwanPolicyViolationException("blocked_invalid_path", "invalid Windows filename character in path.");

            string[] rawSegments = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            var cleanSegments = new List<string>(rawSegments.Length);
            string prevNorm = null;
            for (int i = 0; i < rawSegments.Length; i++) {
                string seg = rawSegments[i];
                if (seg.Length == 0 || seg == ".") continue;

                string foldedSeg = FoldConfusables(seg);
                string trimmedWin = foldedSeg.TrimEnd('.', ' ');
                if (seg == ".." || foldedSeg == ".." || (foldedSeg.StartsWith("..", StringComparison.Ordinal) && trimmedWin.Length == 0))
                    throw new SwanPolicyViolationException("blocked_path_traversal", "'..' traversal forbidden in path.");

                if (IsWindowsReservedDeviceName(seg))
                    throw new SwanPolicyViolationException("blocked_reserved_device_name", "Windows reserved device name forbidden in path.");

                if (IsSecretPathComponent(seg))
                    throw new SwanPolicyViolationException("blocked_secret_file", "secret path forbidden.");

                string segNorm = NormalizeComponentForSecretCheck(seg);
                if (prevNorm == ".git" && segNorm == "config")
                    throw new SwanPolicyViolationException("blocked_secret_file", ".git/config access forbidden.");
                prevNorm = segNorm;

                // Reject trailing dots or spaces that NTFS silently strips to spoof filenames.
                if (seg[seg.Length - 1] == '.' || seg[seg.Length - 1] == ' ')
                    throw new SwanPolicyViolationException("blocked_invalid_path", "trailing dot or space forbidden in path segment.");

                cleanSegments.Add(seg);
            }

            string rootFull = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (cleanSegments.Count == 0) {
                if (!allowRoot)
                    throw new SwanPolicyViolationException("blocked_invalid_path", "workspace root is not valid for file operation.");
                return rootFull;
            }

            // Walk every segment beneath workspaceRoot and reject any symlink/junction/reparse point.
            string current = rootFull;
            bool lastExists = false;
            for (int i = 0; i < cleanSegments.Count; i++) {
                current = Path.Combine(current, cleanSegments[i]);
                if (!IsWithinRoot(current, rootFull))
                    throw new SwanPolicyViolationException("blocked_symlink_escape", "resolved path escaped workspace root.");
                bool exists;
                if (IsReparsePointOrFailClosed(current, out exists))
                    throw new SwanPolicyViolationException("blocked_reparse_point", "symlink, junction, or reparse point forbidden.");
                lastExists = exists;
            }

            string resolved = Path.GetFullPath(current);
            if (!IsWithinRoot(resolved, rootFull))
                throw new SwanPolicyViolationException("blocked_symlink_escape", "resolved path escaped workspace root.");

            string relResolved = GetRelativePathCompat(rootFull, resolved);
            if (relResolved != "." && IsSecretRelativeOrAbsolutePath(relResolved))
                throw new SwanPolicyViolationException("blocked_secret_file", "resolved path targets secret file.");

            if (mustExist && !lastExists)
                throw new SwanPolicyViolationException("blocked_or_missing_path", "path does not exist.");

            return resolved;
        }

        static bool TryReadStrictInt(object raw, out long value)
        {
            value = 0;
            if (raw == null || raw is bool) return false;
            if (raw is int i) { value = i; return true; }
            if (raw is long l) { value = l; return true; }
            if (raw is short s) { value = s; return true; }
            if (raw is byte b) { value = b; return true; }
            if (raw is sbyte sb) { value = sb; return true; }
            if (raw is uint ui) { value = ui; return true; }
            if (raw is ushort us) { value = us; return true; }
            return false;
        }

        internal static IDictionary<string, object> ValidateToolArgs(string toolName, IDictionary<string, object> args)
        {
            if (args == null)
                throw new SwanPolicyViolationException("blocked_invalid_args", "args must be a JSON object.");

            HashSet<string> allowedKeys;
            if (!AllowedArgKeys.TryGetValue(toolName, out allowedKeys))
                throw new SwanPolicyViolationException("blocked_unknown_tool", "unknown tool '" + toolName + "'.");

            var clean = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kv in args) {
                if (kv.Key == null)
                    throw new SwanPolicyViolationException("blocked_invalid_args", "argument keys must be strings.");
                if (!allowedKeys.Contains(kv.Key))
                    throw new SwanPolicyViolationException("blocked_unexpected_arg_keys", "unexpected key '" + kv.Key + "' for tool '" + toolName + "'.");
                clean[kv.Key] = kv.Value;
            }

            // Validate canonical JSON serializability (rejects NaN, Infinity, unsupported types).
            CanonicalJsonBytes(clean);

            object raw;
            if (toolName == "read_file") {
                if (!clean.TryGetValue("path", out raw) || !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "read_file requires string 'path'.");
                long start = 1;
                if (clean.TryGetValue("start_line", out raw)) {
                    if (!TryReadStrictInt(raw, out start) || start < 1)
                        throw new SwanPolicyViolationException("blocked_invalid_args", "start_line must be an integer >= 1.");
                }
                if (clean.TryGetValue("end_line", out raw) && raw != null) {
                    long end;
                    if (!TryReadStrictInt(raw, out end) || end < start)
                        throw new SwanPolicyViolationException("blocked_invalid_args", "end_line must be an integer >= start_line.");
                }
            } else if (toolName == "stat_file") {
                if (!clean.TryGetValue("path", out raw) || !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "stat_file requires string 'path'.");
            } else if (toolName == "list_dir") {
                if (clean.TryGetValue("path", out raw) && !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "list_dir 'path' must be a string.");
            } else if (toolName == "grep_search") {
                if (!clean.TryGetValue("pattern", out raw) || !(raw is string pat) || pat.Length == 0)
                    throw new SwanPolicyViolationException("blocked_invalid_args", "grep_search requires non-empty string 'pattern'.");
                if (pat.Length > MaxRegexPatternLength)
                    throw new SwanPolicyViolationException("blocked_invalid_args", "grep_search pattern too long.");
                if (HasControlChar(pat))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "grep_search pattern must not contain control chars.");
                if (clean.TryGetValue("path", out raw) && !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "grep_search 'path' must be a string.");
                bool literal = true;
                if (clean.TryGetValue("literal", out raw)) {
                    if (!(raw is bool lb))
                        throw new SwanPolicyViolationException("blocked_invalid_args", "grep_search 'literal' must be a boolean.");
                    literal = lb;
                }
                if (!literal) {
                    bool unsafeRegex;
                    try { unsafeRegex = NestedQuantifierRegex.IsMatch(pat); }
                    catch (RegexMatchTimeoutException) { unsafeRegex = true; }
                    if (unsafeRegex)
                        throw new SwanPolicyViolationException("blocked_unsafe_regex", "nested quantifier regex forbidden.");
                }
                if (clean.TryGetValue("max_matches", out raw)) {
                    long mm;
                    if (!TryReadStrictInt(raw, out mm) || mm < 1 || mm > MaxGrepMatchesHard)
                        throw new SwanPolicyViolationException("blocked_invalid_args", "max_matches must be an integer in [1, " + MaxGrepMatchesHard + "].");
                }
            } else if (toolName == "git_status_ro") {
                if (clean.TryGetValue("path", out raw) && !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "git_status_ro 'path' must be a string.");
            } else if (toolName == "git_diff_ro") {
                if (clean.TryGetValue("path", out raw) && !(raw is string))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "git_diff_ro 'path' must be a string.");
                if (clean.TryGetValue("staged", out raw) && !(raw is bool))
                    throw new SwanPolicyViolationException("blocked_invalid_args", "git_diff_ro 'staged' must be a boolean.");
            }

            return clean;
        }

        internal static string RedactSecrets(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            string result = text;
            result = SafeReplace(PemPrivateKeyRegex, result, "[REDACTED_PRIVATE_KEY]");
            result = SafeReplace(AwsAccessKeyRegex, result, "[REDACTED_AWS_KEY]");
            result = SafeReplace(OpenAiAnthropicKeyRegex, result, "[REDACTED_API_KEY]");
            result = SafeReplace(GitHubTokenRegex, result, "[REDACTED_GITHUB_TOKEN]");
            result = SafeReplace(SlackTokenRegex, result, "[REDACTED_TOKEN]");
            result = SafeReplace(GoogleApiKeyRegex, result, "[REDACTED_API_KEY]");
            result = SafeReplace(JwtRegex, result, "[REDACTED_JWT]");
            result = SafeReplace(BearerTokenRegex, result, "$1[REDACTED_TOKEN]");
            result = SafeReplace(UrlBasicAuthRegex, result, "$1[REDACTED]$3");
            result = SafeReplace(UrlQuerySecretRegex, result, "$1[REDACTED]");
            result = SafeReplace(EnvAssignmentSecretRegex, result, "$1[REDACTED]");
            return result;
        }

        static string SafeReplace(Regex regex, string input, string replacement)
        {
            try {
                return regex.Replace(input, replacement);
            } catch (RegexMatchTimeoutException) {
                return "[REDACTED_OUTPUT_REGEX_TIMEOUT]";
            }
        }

        internal static string FilterSecretGitDiff(string diffText)
        {
            if (string.IsNullOrEmpty(diffText)) return "";
            string[] lines = SplitLinesKeepEnds(diffText);
            var sb = new StringBuilder(diffText.Length);
            bool skipSection = false;
            int sectionsSeen = 0;

            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i];
                if (line.StartsWith("diff --git ", StringComparison.Ordinal)) {
                    sectionsSeen++;
                    if (sectionsSeen > MaxDiffPathSectionsScan) {
                        sb.Append("\n[TRUNCATED: too many diff sections]\n");
                        break;
                    }
                    skipSection = false;
                    string header = line.TrimEnd('\r', '\n');
                    string[] parts = header.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int p = 2; p < parts.Length; p++) {
                        string tok = parts[p];
                        if (tok.StartsWith("a/", StringComparison.Ordinal) || tok.StartsWith("b/", StringComparison.Ordinal))
                            tok = tok.Substring(2);
                        if (IsSecretRelativeOrAbsolutePath(tok)) {
                            skipSection = true;
                            sb.Append("diff --git [REDACTED_SECRET_FILE]\n");
                            break;
                        }
                    }
                }
                if (!skipSection) sb.Append(line);
            }
            return RedactSecrets(sb.ToString());
        }

        internal static string FilterSecretGitStatus(string statusText)
        {
            if (string.IsNullOrEmpty(statusText)) return "";
            string[] lines = statusText.Replace("\r\n", "\n").Split('\n');
            var kept = new List<string>(lines.Length);
            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i];
                if (line.Length < 4) {
                    if (line.Length > 0 || i < lines.Length - 1) kept.Add(line);
                    continue;
                }
                string pathPart = line.Substring(3);
                string[] candidates = pathPart.Split(new[] { " -> " }, StringSplitOptions.None);
                bool secret = false;
                for (int c = 0; c < candidates.Length; c++) {
                    if (IsSecretRelativeOrAbsolutePath(candidates[c].Trim('"'))) {
                        secret = true;
                        break;
                    }
                }
                if (!secret) kept.Add(line);
            }
            return RedactSecrets(string.Join("\n", kept.ToArray()));
        }

        internal static string[] SplitLinesKeepEnds(string text)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];
            var lines = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length; i++) {
                if (text[i] == '\n') {
                    lines.Add(text.Substring(start, i - start + 1));
                    start = i + 1;
                } else if (text[i] == '\r') {
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    lines.Add(text.Substring(start, i - start + 1));
                    start = i + 1;
                }
            }
            if (start < text.Length) lines.Add(text.Substring(start));
            return lines.ToArray();
        }

        internal static string TruncateUtf8AndLines(string text, int maxBytes, int maxLines, out int byteCount, out bool truncated)
        {
            truncated = false;
            string current = text ?? "";
            if (maxLines > 0) {
                string[] lines = SplitLinesKeepEnds(current);
                if (lines.Length > maxLines) {
                    current = string.Join("", lines, 0, maxLines);
                    truncated = true;
                }
            }
            byte[] raw = Encoding.UTF8.GetBytes(current);
            if (raw.Length <= maxBytes) {
                byteCount = raw.Length;
                return current;
            }
            truncated = true;
            int cut = maxBytes;
            // Avoid splitting a multi-byte UTF-8 sequence mid-character.
            while (cut > 0 && (raw[cut] & 0xC0) == 0x80) cut--;
            string sliced = Encoding.UTF8.GetString(raw, 0, cut);
            byteCount = Encoding.UTF8.GetByteCount(sliced);
            return sliced;
        }

        internal static SwanSimulationResult SimulateLatencyHiding(SwanTurnProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (profile.ReadOnlyFraction < 0.0 || profile.ReadOnlyFraction > 1.0)
                throw new ArgumentOutOfRangeException(nameof(profile), "read_only_fraction must be in [0, 1].");
            if (profile.ExactMatchHitRate < 0.0 || profile.ExactMatchHitRate > 1.0)
                throw new ArgumentOutOfRangeException(nameof(profile), "exact_match_hit_rate must be in [0, 1].");
            if (profile.ToolLatencyMs <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(profile), "tool_latency_ms must be > 0.");
            if (profile.ThinkLeadMs < 0.0 || profile.AbortOverheadMs < 0.0)
                throw new ArgumentOutOfRangeException(nameof(profile), "think_lead_ms and abort_overhead_ms must be >= 0.");
            if (profile.LlmTurnMs < 0.0 || profile.Turns < 1)
                throw new ArgumentOutOfRangeException(nameof(profile), "llm_turn_ms must be >= 0 and turns >= 1.");

            double serialPerTurn = profile.ToolLatencyMs;
            double residualOnHit = Math.Max(0.0, profile.ToolLatencyMs - profile.ThinkLeadMs);
            double costOnMiss = profile.ToolLatencyMs + profile.AbortOverheadMs;

            double roSpecWait = (profile.ExactMatchHitRate * residualOnHit) + ((1.0 - profile.ExactMatchHitRate) * costOnMiss);
            double specPerTurn = (profile.ReadOnlyFraction * roSpecWait) + ((1.0 - profile.ReadOnlyFraction) * serialPerTurn);

            double serialTotal = serialPerTurn * profile.Turns;
            double specTotal = specPerTurn * profile.Turns;
            double waitHiddenFrac = (serialTotal - specTotal) / serialTotal;
            double roWaitHiddenFrac = (serialPerTurn - roSpecWait) / serialPerTurn;

            double e2eSerial = (profile.LlmTurnMs + serialPerTurn) * profile.Turns;
            double e2eSpec = (profile.LlmTurnMs + specPerTurn) * profile.Turns;
            double e2eRedPct = e2eSerial > 0.0 ? ((e2eSerial - e2eSpec) / e2eSerial) * 100.0 : 0.0;

            double paperPct = SwanPaperAnchor.SweBenchVerifiedWaitHiddenPct;
            double waitHiddenPct = waitHiddenFrac * 100.0;

            return new SwanSimulationResult {
                ProfileName = profile.Name,
                AssumptionTag = "[MODEL_ASSUMPTION]",
                SerialToolWaitMs = Math.Round(serialTotal, 3),
                SpeculativeToolWaitMs = Math.Round(specTotal, 3),
                WaitHiddenFraction = Math.Round(waitHiddenFrac, 6),
                WaitHiddenPct = Math.Round(waitHiddenPct, 2),
                ReadOnlyWaitHiddenPct = Math.Round(roWaitHiddenFrac * 100.0, 2),
                E2ETurnLatencyReductionPct = Math.Round(e2eRedPct, 2),
                PaperAnchorSweBenchPct = paperPct,
                DeltaVsPaperSweBenchPctPts = Math.Round(waitHiddenPct - paperPct, 2),
                Note = "Synthetic exact-match read-only simulation [MODEL_ASSUMPTION]; SWAN paper anchor (" +
                    paperPct.ToString("0.0", CultureInfo.InvariantCulture) + "% SWE-bench Verified wait hidden, arXiv:2612.00940) " +
                    "uses wider-probe containment + cross-turn pooling."
            };
        }

        internal static string ComputeWorkspaceSnapshotFingerprint(string workspaceRoot, string toolName, IDictionary<string, object> args)
        {
            if (toolName == "read_file" || toolName == "stat_file") {
                object pathObj;
                if (args != null && args.TryGetValue("path", out pathObj) && pathObj is string rawPath) {
                    string resolved = ResolveSafeWorkspacePath(workspaceRoot, rawPath, allowRoot: false, mustExist: false);
                    var fi = new FileInfo(resolved);
                    if (!fi.Exists) {
                        var di = new DirectoryInfo(resolved);
                        if (!di.Exists) return Sha256Hex("missing:" + resolved);
                        return Sha256Hex("dir:" + di.FullName.ToLowerInvariant() + ":" + di.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
                    }
                    return Sha256Hex("file:" + fi.FullName.ToLowerInvariant() + ":" +
                        fi.Length.ToString(CultureInfo.InvariantCulture) + ":" +
                        fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
                }
            }
            return null;
        }
    }

    // Isolated, bounded speculative execution session with canonical SHA-256 commit/rollback.
    internal sealed class SwanSpeculativeSession : IDisposable
    {
        sealed class DraftEntry
        {
            internal readonly object EntryLock = new object();
            internal readonly string DraftId;
            internal string ToolName;
            internal string CanonicalArgsJson;
            internal string SpecFingerprint;
            internal string PrefixSha256;
            internal string WorkspaceFingerprint;
            internal string RawStreamBuffer;
            internal CancellationTokenSource Cts;
            internal Task<SwanToolExecutionResult> WorkTask;
            internal DateTimeOffset SubmittedAt;
            internal long SubmittedTicks;
            internal bool Aborted;
            internal bool Finalized;
            internal bool TimedOut;
            internal SwanToolExecutionResult CachedResult;
            internal int RetainedBytes;
            internal string PolicyError;
            internal string PolicyReasonCode;

            internal DraftEntry(string draftId, DateTimeOffset submittedAt, long submittedTicks)
            {
                DraftId = draftId;
                ToolName = "";
                CanonicalArgsJson = "";
                SpecFingerprint = "";
                PrefixSha256 = "";
                RawStreamBuffer = "";
                Cts = new CancellationTokenSource();
                SubmittedAt = submittedAt;
                SubmittedTicks = submittedTicks;
            }
        }

        readonly string _workspaceRoot;
        readonly int _maxWorkers;
        readonly TimeSpan _defaultTimeout;
        readonly TimeSpan _draftTtl;
        readonly int _maxOutputBytes;
        readonly int _maxOutputLines;
        readonly int _maxCacheEntries;
        readonly int _maxCacheBytes;
        readonly int _maxInFlight;
        readonly bool _verifyWorkspaceSnapshot;
        readonly Func<DateTimeOffset> _clock;
        readonly Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>> _toolHooks;
        readonly SemaphoreSlim _workerGate;
        readonly object _stateLock = new object();
        readonly LinkedList<DraftEntry> _lru = new LinkedList<DraftEntry>();
        readonly Dictionary<string, LinkedListNode<DraftEntry>> _entries = new Dictionary<string, LinkedListNode<DraftEntry>>(StringComparer.Ordinal);
        int _totalCachedBytes;
        int _activeWorkers;
        int _peakActiveWorkers;
        bool _closed;

        internal string WorkspaceRoot => _workspaceRoot;

        internal int CacheEntryCount
        {
            get { lock (_stateLock) return _entries.Count; }
        }

        internal int CachedBytes
        {
            get { lock (_stateLock) return _totalCachedBytes; }
        }

        internal int PeakActiveWorkers
        {
            get { lock (_stateLock) return _peakActiveWorkers; }
        }

        internal SwanSpeculativeSession(string workspaceRoot, SwanSpeculativeOptions options = null)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot))
                throw new ArgumentException("workspaceRoot must not be empty.", nameof(workspaceRoot));
            string rootFull = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(rootFull))
                throw new DirectoryNotFoundException("workspaceRoot is not an existing directory: " + rootFull);

            SwanSpeculativeOptions opt = options ?? new SwanSpeculativeOptions();
            if (opt.MaxWorkers < 1 || opt.MaxWorkers > 16)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxWorkers must be in [1, 16].");
            if (opt.DefaultTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(options), "DefaultTimeout must be > 0.");
            if (opt.DraftTtl <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(options), "DraftTtl must be > 0.");
            if (opt.MaxOutputBytes < 64)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxOutputBytes must be >= 64.");
            if (opt.MaxOutputLines < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxOutputLines must be >= 1.");
            if (opt.MaxCacheEntries < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxCacheEntries must be >= 1.");
            if (opt.MaxCacheBytes < opt.MaxOutputBytes)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxCacheBytes must be >= MaxOutputBytes.");
            if (opt.MaxInFlight < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxInFlight must be >= 1.");

            _workspaceRoot = rootFull;
            _maxWorkers = opt.MaxWorkers;
            _defaultTimeout = opt.DefaultTimeout;
            _draftTtl = opt.DraftTtl;
            _maxOutputBytes = opt.MaxOutputBytes;
            _maxOutputLines = opt.MaxOutputLines;
            _maxCacheEntries = opt.MaxCacheEntries;
            _maxCacheBytes = opt.MaxCacheBytes;
            _maxInFlight = opt.MaxInFlight;
            _verifyWorkspaceSnapshot = opt.VerifyWorkspaceSnapshot;
            _clock = opt.Clock ?? (() => DateTimeOffset.UtcNow);
            _workerGate = new SemaphoreSlim(_maxWorkers, _maxWorkers);
            _toolHooks = new Dictionary<string, Func<IDictionary<string, object>, CancellationToken, object>>(StringComparer.Ordinal);
            if (opt.ToolHooks != null) {
                foreach (var kv in opt.ToolHooks) {
                    // Even injected test hooks must bind strictly to allowlisted tool names.
                    SwanSpeculativeToolGuard.ValidateToolName(kv.Key);
                    _toolHooks[kv.Key] = kv.Value;
                }
            }
        }

        public void Dispose()
        {
            Shutdown();
            _workerGate.Dispose();
        }

        internal void Shutdown()
        {
            List<DraftEntry> snapshot;
            lock (_stateLock) {
                _closed = true;
                snapshot = _entries.Values.Select(n => n.Value).ToList();
            }
            for (int i = 0; i < snapshot.Count; i++) {
                DraftEntry entry = snapshot[i];
                lock (entry.EntryLock) {
                    entry.Aborted = true;
                    DiscardEntryLocked(entry);
                }
            }
        }

        internal void ValidateAndResolve(string toolName, IDictionary<string, object> args, out string cleanName, out IDictionary<string, object> cleanArgs)
        {
            cleanName = SwanSpeculativeToolGuard.ValidateToolName(toolName);
            cleanArgs = SwanSpeculativeToolGuard.ValidateToolArgs(cleanName, args);

            object pathObj;
            if (cleanName == "read_file" || cleanName == "stat_file") {
                SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)cleanArgs["path"], allowRoot: false, mustExist: true);
            } else if (cleanName == "list_dir" || cleanName == "grep_search") {
                string rel = cleanArgs.TryGetValue("path", out pathObj) ? (string)pathObj : ".";
                SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, rel, allowRoot: true, mustExist: true);
            } else if (cleanName == "git_status_ro" || cleanName == "git_diff_ro") {
                if (cleanArgs.TryGetValue("path", out pathObj))
                    SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)pathObj, allowRoot: true, mustExist: false);
            }
        }

        internal SwanSpeculativeHandle StageDraft(string draftId, SwanToolCall draftCall)
        {
            if (draftCall == null) throw new ArgumentNullException(nameof(draftCall));
            return SubmitDraft(draftId, draftCall.ToolName, draftCall.Args, draftCall.RawStream);
        }

        internal SwanSpeculativeHandle SubmitDraft(
            string draftId,
            string toolName,
            IDictionary<string, object> args = null,
            string rawStreamPrefix = null)
        {
            if (string.IsNullOrEmpty(draftId))
                throw new ArgumentException("draftId must be a non-empty string.", nameof(draftId));

            IDictionary<string, object> effectiveArgs = args ?? new Dictionary<string, object>(StringComparer.Ordinal);
            string cleanName;
            IDictionary<string, object> cleanArgs;
            string canonicalArgs;
            string fp;
            string wsFp;
            string prefixSrc = rawStreamPrefix;
            string prefixHash;

            try {
                ValidateAndResolve(toolName, effectiveArgs, out cleanName, out cleanArgs);
                canonicalArgs = SwanSpeculativeToolGuard.CanonicalJson(cleanArgs);
                fp = SwanSpeculativeToolGuard.ComputeToolFingerprint(cleanName, cleanArgs);
                wsFp = _verifyWorkspaceSnapshot
                    ? SwanSpeculativeToolGuard.ComputeWorkspaceSnapshotFingerprint(_workspaceRoot, cleanName, cleanArgs)
                    : null;
                if (prefixSrc == null) {
                    var wrapper = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["args"] = cleanArgs,
                        ["tool_name"] = cleanName
                    };
                    prefixSrc = SwanSpeculativeToolGuard.CanonicalJson(wrapper);
                }
                prefixHash = SwanSpeculativeToolGuard.Sha256Hex(prefixSrc);
            } catch (SwanPolicyViolationException ex) {
                lock (_stateLock) {
                    RemoveExistingLocked(draftId);
                    var rejected = new DraftEntry(draftId, _clock(), Stopwatch.GetTimestamp()) {
                        ToolName = toolName ?? "",
                        RawStreamBuffer = prefixSrc ?? "",
                        PrefixSha256 = prefixSrc != null ? SwanSpeculativeToolGuard.Sha256Hex(prefixSrc) : "",
                        PolicyError = ex.Message,
                        PolicyReasonCode = ex.ReasonCode
                    };
                    AddTailLocked(rejected);
                    EvictIfNeededLocked();
                }
                return new SwanSpeculativeHandle(draftId, false, null, null, null, ex.Message, ex.ReasonCode);
            }

            lock (_stateLock) {
                if (_closed)
                    return new SwanSpeculativeHandle(draftId, false, fp, prefixHash, wsFp, "executor_closed", "executor_closed");
                if (CountInFlightLocked() >= _maxInFlight)
                    return new SwanSpeculativeHandle(draftId, false, fp, prefixHash, wsFp, "in_flight_cap_reached", "in_flight_cap_reached");

                RemoveExistingLocked(draftId);
                var entry = new DraftEntry(draftId, _clock(), Stopwatch.GetTimestamp()) {
                    ToolName = cleanName,
                    CanonicalArgsJson = canonicalArgs,
                    SpecFingerprint = fp,
                    PrefixSha256 = prefixHash,
                    WorkspaceFingerprint = wsFp,
                    RawStreamBuffer = prefixSrc
                };
                CancellationToken ct = entry.Cts.Token;
                entry.WorkTask = Task.Run(() => RunEntryAsync(entry, cleanName, cleanArgs, ct));
                AddTailLocked(entry);
                EvictIfNeededLocked();
            }

            return new SwanSpeculativeHandle(draftId, true, fp, prefixHash, wsFp, null, null);
        }

        internal SwanSpeculativeHandle FeedStreamChunk(string draftId, string chunk)
        {
            if (string.IsNullOrEmpty(draftId))
                throw new ArgumentException("draftId must be a non-empty string.", nameof(draftId));
            if (chunk == null)
                throw new ArgumentNullException(nameof(chunk));

            DraftEntry entry;
            bool created = false;
            string buf = null;
            lock (_stateLock) {
                LinkedListNode<DraftEntry> node;
                if (!_entries.TryGetValue(draftId, out node)) {
                    if (Encoding.UTF8.GetByteCount(chunk) > _maxOutputBytes)
                        return new SwanSpeculativeHandle(draftId, false, null, null, null, "stream_buffer_cap_exceeded", "stream_buffer_cap_exceeded");
                    entry = new DraftEntry(draftId, _clock(), Stopwatch.GetTimestamp()) {
                        RawStreamBuffer = chunk
                    };
                    AddTailLocked(entry);
                    EvictIfNeededLocked();
                    buf = chunk;
                    created = true;
                } else {
                    entry = node.Value;
                    MoveToTailLocked(node);
                }
            }

            bool mutatedAfterDispatch = false;
            int freed = 0;
            if (!created) {
                lock (entry.EntryLock) {
                    if (entry.Aborted)
                        return new SwanSpeculativeHandle(draftId, false, null, null, null, "stream_aborted", "stream_aborted");
                    if (!string.IsNullOrEmpty(entry.SpecFingerprint)) {
                        if (!string.IsNullOrWhiteSpace(chunk)) {
                            freed = DiscardEntryLocked(entry);
                            entry.Aborted = true;
                            mutatedAfterDispatch = true;
                        } else {
                            return new SwanSpeculativeHandle(draftId, true, entry.SpecFingerprint, entry.PrefixSha256, entry.WorkspaceFingerprint, null, null);
                        }
                    } else {
                        buf = entry.RawStreamBuffer + chunk;
                        if (Encoding.UTF8.GetByteCount(buf) > _maxOutputBytes) {
                            entry.Aborted = true;
                            SafeCancel(entry.Cts);
                            return new SwanSpeculativeHandle(draftId, false, null, null, null, "stream_buffer_cap_exceeded", "stream_buffer_cap_exceeded");
                        }
                        entry.RawStreamBuffer = buf;
                    }
                }
            }

            if (mutatedAfterDispatch) {
                if (freed > 0) {
                    lock (_stateLock) _totalCachedBytes = Math.Max(0, _totalCachedBytes - freed);
                }
                return new SwanSpeculativeHandle(draftId, false, null, null, null, "stream_mutated_after_dispatch", "stream_mutated_after_dispatch");
            }

            object parsed;
            string errCode;
            string errMsg;
            if (!ToolChoiceValidator.TryParseStrictJson(buf, out parsed, out errCode, out errMsg)) {
                // Incomplete JSON chunk returns null while streaming; hard duplicate-key or bare-token errors fail closed.
                if (errCode == "duplicate_json_key")
                    return new SwanSpeculativeHandle(draftId, false, null, null, null, errMsg, "duplicate_json_key");
                if (errMsg != null && errMsg.IndexOf("bare token", StringComparison.OrdinalIgnoreCase) >= 0)
                    return new SwanSpeculativeHandle(draftId, false, null, null, null, errMsg, "invalid_json");
                return null;
            }

            var map = parsed as IDictionary<string, object>;
            if (map == null)
                return new SwanSpeculativeHandle(draftId, false, null, null, null, "blocked_invalid_draft_json", "blocked_invalid_draft_json");

            object rawName;
            object rawArgs;
            if (map.TryGetValue("tool_name", out rawName) && map.TryGetValue("args", out rawArgs)) {
                // OpenAI-free internal shape.
            } else if (map.TryGetValue("name", out rawName) && map.TryGetValue("arguments", out rawArgs)) {
                // Standard tool-call shape.
            } else {
                return new SwanSpeculativeHandle(draftId, false, null, null, null, "blocked_missing_draft_fields", "blocked_missing_draft_fields");
            }

            string tName = rawName as string;
            var tArgs = rawArgs as IDictionary<string, object>;
            if (tName == null || tArgs == null)
                return new SwanSpeculativeHandle(draftId, false, null, null, null, "blocked_invalid_draft_fields", "blocked_invalid_draft_fields");

            return SubmitDraft(draftId, tName, tArgs, buf);
        }

        internal bool AbortStream(string draftId)
        {
            if (string.IsNullOrEmpty(draftId)) return false;
            DraftEntry entry;
            lock (_stateLock) {
                LinkedListNode<DraftEntry> node;
                if (!_entries.TryGetValue(draftId, out node)) return false;
                entry = node.Value;
            }
            int freed;
            lock (entry.EntryLock) {
                entry.Aborted = true;
                freed = DiscardEntryLocked(entry);
            }
            if (freed > 0) {
                lock (_stateLock) _totalCachedBytes = Math.Max(0, _totalCachedBytes - freed);
            }
            return true;
        }

        internal SwanCommitDecision VerifyOrRollback(string draftId, SwanToolCall finalToolCall, TimeSpan? timeout = null)
        {
            if (finalToolCall == null)
                return Finalize(draftId, null, null, timeout, null);
            return Finalize(draftId, finalToolCall.ToolName, finalToolCall.Args, timeout, finalToolCall.RawStream);
        }

        internal SwanCommitDecision Finalize(
            string draftId,
            string finalToolName,
            IDictionary<string, object> finalArgs = null,
            TimeSpan? timeout = null,
            string finalRawStream = null)
        {
            long t0 = Stopwatch.GetTimestamp();
            TimeSpan effTimeout = timeout ?? _defaultTimeout;
            DateTimeOffset now = _clock();

            string cleanFinalName;
            IDictionary<string, object> cleanFinalArgs;
            string finalCanonicalArgs;
            string finalFp;
            string finalWsFp;

            try {
                ValidateAndResolve(finalToolName, finalArgs ?? new Dictionary<string, object>(StringComparer.Ordinal), out cleanFinalName, out cleanFinalArgs);
                finalCanonicalArgs = SwanSpeculativeToolGuard.CanonicalJson(cleanFinalArgs);
                finalFp = SwanSpeculativeToolGuard.ComputeToolFingerprint(cleanFinalName, cleanFinalArgs);
                finalWsFp = _verifyWorkspaceSnapshot
                    ? SwanSpeculativeToolGuard.ComputeWorkspaceSnapshotFingerprint(_workspaceRoot, cleanFinalName, cleanFinalArgs)
                    : null;
            } catch (SwanPolicyViolationException ex) {
                AbortStream(draftId);
                return new SwanCommitDecision(
                    draftId, false, SwanCommitStatus.PolicyBlocked, null, 0, false,
                    "final_tool_blocked:" + ex.ReasonCode,
                    null, null, null, null, null, ElapsedMs(t0), 0.0);
            }

            DraftEntry entry;
            lock (_stateLock) {
                LinkedListNode<DraftEntry> node;
                if (!_entries.TryGetValue(draftId ?? "", out node)) {
                    return new SwanCommitDecision(
                        draftId, false, SwanCommitStatus.UnknownDraft, null, 0, false,
                        "no_speculation_found",
                        null, finalFp, null, null, finalWsFp, ElapsedMs(t0), 0.0);
                }
                entry = node.Value;
                MoveToTailLocked(node);
            }

            Task<SwanToolExecutionResult> workTask = null;
            int freedDiscard = 0;
            SwanCommitDecision early = null;
            string specFp;
            string specPrefix;
            string specWsFp;
            long submittedTicks;

            lock (entry.EntryLock) {
                specFp = string.IsNullOrEmpty(entry.SpecFingerprint) ? null : entry.SpecFingerprint;
                specPrefix = string.IsNullOrEmpty(entry.PrefixSha256) ? null : entry.PrefixSha256;
                specWsFp = entry.WorkspaceFingerprint;
                submittedTicks = entry.SubmittedTicks;

                if (entry.Finalized) {
                    early = new SwanCommitDecision(
                        draftId, false, SwanCommitStatus.AlreadyFinalized, null, 0, false,
                        "already_finalized",
                        specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                } else {
                    entry.Finalized = true;
                    if (entry.PolicyError != null) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.PolicyBlocked, null, 0, false,
                            "spec_policy_blocked:" + entry.PolicyError,
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (entry.Aborted) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.Aborted, null, 0, false,
                            "stream_aborted",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (now - entry.SubmittedAt > _draftTtl) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.Expired, null, 0, false,
                            "speculative_draft_expired",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (finalRawStream != null && !string.Equals(SwanSpeculativeToolGuard.Sha256Hex(finalRawStream), entry.PrefixSha256, StringComparison.Ordinal)) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.ArgumentDrift, null, 0, false,
                            "prefix_hash_mismatch",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (!string.Equals(cleanFinalName, entry.ToolName, StringComparison.Ordinal)) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.ToolNameMismatch, null, 0, false,
                            "tool_name_mismatch: speculated='" + entry.ToolName + "' final='" + cleanFinalName + "'",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (!string.Equals(finalCanonicalArgs, entry.CanonicalArgsJson, StringComparison.Ordinal) ||
                               !string.Equals(finalFp, entry.SpecFingerprint, StringComparison.Ordinal)) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.ArgumentDrift, null, 0, false,
                            "args_fingerprint_mismatch",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else if (_verifyWorkspaceSnapshot && !string.Equals(specWsFp, finalWsFp, StringComparison.Ordinal)) {
                        freedDiscard = DiscardEntryLocked(entry);
                        early = new SwanCommitDecision(
                            draftId, false, SwanCommitStatus.WorkspaceDrift, null, 0, false,
                            "workspace_snapshot_mismatch",
                            specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                    } else {
                        workTask = entry.WorkTask;
                    }
                }
            }

            if (freedDiscard > 0) {
                lock (_stateLock) _totalCachedBytes = Math.Max(0, _totalCachedBytes - freedDiscard);
            }
            if (early != null) return early;

            if (workTask == null) {
                return new SwanCommitDecision(
                    draftId, false, SwanCommitStatus.ExecutionError, null, 0, false,
                    "no_execution_task",
                    specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
            }

            double elapsedSinceSubmit = ElapsedMs(submittedTicks);
            int remainingMs = (int)Math.Max(0.0, effTimeout.TotalMilliseconds - elapsedSinceSubmit);

            SwanToolExecutionResult res;
            try {
                if (!workTask.Wait(remainingMs)) {
                    int freedTo;
                    lock (entry.EntryLock) {
                        entry.TimedOut = true;
                        freedTo = DiscardEntryLocked(entry);
                    }
                    if (freedTo > 0) {
                        lock (_stateLock) _totalCachedBytes = Math.Max(0, _totalCachedBytes - freedTo);
                    }
                    return new SwanCommitDecision(
                        draftId, false, SwanCommitStatus.TimedOut, null, 0, false,
                        "speculative_timeout",
                        specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                }
                res = workTask.Result;
            } catch (AggregateException agg) {
                Exception inner = agg.Flatten().InnerExceptions.FirstOrDefault() ?? agg;
                SwanPolicyViolationException pv = inner as SwanPolicyViolationException;
                if (pv != null) {
                    return new SwanCommitDecision(
                        draftId, false, SwanCommitStatus.PolicyBlocked, null, 0, false,
                        "spec_policy_blocked:" + pv.ReasonCode,
                        specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
                }
                return new SwanCommitDecision(
                    draftId, false, SwanCommitStatus.ExecutionError, null, 0, false,
                    "spec_execution_error:" + inner.GetType().Name,
                    specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), 0.0);
            }

            int freedCommit;
            lock (entry.EntryLock) {
                if (entry.Aborted || entry.TimedOut) {
                    return new SwanCommitDecision(
                        draftId, false, entry.Aborted ? SwanCommitStatus.Aborted : SwanCommitStatus.TimedOut,
                        null, 0, false,
                        entry.Aborted ? "stream_aborted" : "speculative_timeout",
                        specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), res.DurationMs);
                }
                freedCommit = entry.RetainedBytes;
                entry.RetainedBytes = 0;
                entry.CachedResult = null;
            }
            if (freedCommit > 0) {
                lock (_stateLock) _totalCachedBytes = Math.Max(0, _totalCachedBytes - freedCommit);
            }

            return new SwanCommitDecision(
                draftId, true, SwanCommitStatus.Committed,
                res.Payload, res.OutputBytes, res.Truncated, null,
                specFp, finalFp, specPrefix, specWsFp, finalWsFp, ElapsedMs(t0), res.DurationMs);
        }

        async Task<SwanToolExecutionResult> RunEntryAsync(
            DraftEntry entry,
            string toolName,
            IDictionary<string, object> args,
            CancellationToken ct)
        {
            long t0 = Stopwatch.GetTimestamp();
            bool enteredGate = false;
            bool enteredActive = false;
            try {
                await _workerGate.WaitAsync(ct).ConfigureAwait(false);
                enteredGate = true;
                ct.ThrowIfCancellationRequested();

                lock (_stateLock) {
                    _activeWorkers++;
                    enteredActive = true;
                    if (_activeWorkers > _peakActiveWorkers) _peakActiveWorkers = _activeWorkers;
                }

                object payload;
                int outBytes;
                bool truncated;
                Func<IDictionary<string, object>, CancellationToken, object> hook;
                if (_toolHooks.TryGetValue(toolName, out hook)) {
                    object rawPayload = hook(args, ct);
                    payload = CapPayload(rawPayload, out outBytes, out truncated);
                } else {
                    payload = ExecuteBuiltin(toolName, args, ct, out outBytes, out truncated);
                }

                var result = new SwanToolExecutionResult(toolName, payload, outBytes, truncated, ElapsedMs(t0));

                // Strict lock ordering: _stateLock -> entry.EntryLock to prevent deadlocks.
                lock (_stateLock) {
                    LinkedListNode<DraftEntry> node;
                    if (_entries.TryGetValue(entry.DraftId, out node) && ReferenceEquals(node.Value, entry)) {
                        lock (entry.EntryLock) {
                            if (!entry.Aborted && !entry.Finalized && !entry.TimedOut) {
                                entry.CachedResult = result;
                                entry.RetainedBytes = outBytes;
                                _totalCachedBytes += outBytes;
                                EvictIfNeededLocked();
                            }
                        }
                    }
                }
                return result;
            } finally {
                if (enteredActive) {
                    lock (_stateLock) _activeWorkers--;
                }
                if (enteredGate) {
                    try { _workerGate.Release(); } catch (ObjectDisposedException) { }
                }
            }
        }

        object CapPayload(object payload, out int outBytes, out bool truncated)
        {
            string str = payload as string;
            if (str != null) {
                string redacted = SwanSpeculativeToolGuard.RedactSecrets(str);
                return SwanSpeculativeToolGuard.TruncateUtf8AndLines(redacted, _maxOutputBytes, _maxOutputLines, out outBytes, out truncated);
            }
            byte[] encoded = SwanSpeculativeToolGuard.CanonicalJsonBytes(payload);
            if (encoded.Length <= _maxOutputBytes) {
                outBytes = encoded.Length;
                truncated = false;
                return payload;
            }
            string previewText = Encoding.UTF8.GetString(encoded);
            int previewBytes;
            bool dummy;
            string sliced = SwanSpeculativeToolGuard.TruncateUtf8AndLines(previewText, _maxOutputBytes, _maxOutputLines, out previewBytes, out dummy);
            outBytes = previewBytes;
            truncated = true;
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["truncated_json_preview"] = sliced
            };
        }

        object ExecuteBuiltin(string toolName, IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            if (toolName == "read_file") return DoReadFile(args, ct, out outBytes, out truncated);
            if (toolName == "stat_file") return DoStatFile(args, out outBytes, out truncated);
            if (toolName == "list_dir") return DoListDir(args, ct, out outBytes, out truncated);
            if (toolName == "grep_search") return DoGrepSearch(args, ct, out outBytes, out truncated);
            if (toolName == "git_status_ro") return DoGitStatusRo(args, ct, out outBytes, out truncated);
            if (toolName == "git_diff_ro") return DoGitDiffRo(args, ct, out outBytes, out truncated);
            throw new SwanPolicyViolationException("blocked_unknown_tool", "unexpected tool '" + toolName + "'.");
        }

        byte[] ReadBoundedRegularBytes(string resolvedPath, int maxBytes, out bool truncated)
        {
            if (!SwanSpeculativeToolGuard.IsWithinRoot(resolvedPath, _workspaceRoot))
                throw new SwanPolicyViolationException("blocked_symlink_escape", "path escaped workspace root before open.");
            string rel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, resolvedPath);
            if (rel != "." && SwanSpeculativeToolGuard.IsSecretRelativeOrAbsolutePath(rel))
                throw new SwanPolicyViolationException("blocked_secret_file", "secret file blocked before open.");

            FileAttributes attrs;
            try { attrs = File.GetAttributes(resolvedPath); }
            catch (Exception ex) { throw new SwanPolicyViolationException("blocked_open_failed", "cannot stat file: " + ex.Message); }

            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new SwanPolicyViolationException("blocked_reparse_point", "reparse point blocked before open.");
            if ((attrs & FileAttributes.Directory) != 0)
                throw new SwanPolicyViolationException("blocked_non_regular_file", "only regular files may be read.");

            using (var fs = new FileStream(resolvedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                int readLimit = maxBytes + 1;
                byte[] buffer = new byte[Math.Min(readLimit, 65536)];
                using (var ms = new MemoryStream()) {
                    int total = 0;
                    int n;
                    while (total < readLimit && (n = fs.Read(buffer, 0, Math.Min(buffer.Length, readLimit - total))) > 0) {
                        ms.Write(buffer, 0, n);
                        total += n;
                    }
                    truncated = total > maxBytes;
                    if (!truncated) return ms.ToArray();
                    byte[] raw = ms.ToArray();
                    byte[] trimmed = new byte[maxBytes];
                    Buffer.BlockCopy(raw, 0, trimmed, 0, maxBytes);
                    return trimmed;
                }
            }
        }

        object DoReadFile(IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            ct.ThrowIfCancellationRequested();
            string resolved = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)args["path"], allowRoot: false, mustExist: true);
            long startLine = 1;
            long? endLine = null;
            object rawStart;
            object rawEnd;
            if (args.TryGetValue("start_line", out rawStart)) startLine = Convert.ToInt64(rawStart, CultureInfo.InvariantCulture);
            if (args.TryGetValue("end_line", out rawEnd) && rawEnd != null) endLine = Convert.ToInt64(rawEnd, CultureInfo.InvariantCulture);

            int maxRaw = (startLine == 1 && !endLine.HasValue) ? _maxOutputBytes : Math.Min(_maxOutputBytes * 4, 4 * 1024 * 1024);
            bool rawTrunc;
            byte[] raw = ReadBoundedRegularBytes(resolved, maxRaw, out rawTrunc);
            ct.ThrowIfCancellationRequested();

            string text = Encoding.UTF8.GetString(raw);
            if (startLine != 1 || endLine.HasValue) {
                string[] lines = SwanSpeculativeToolGuard.SplitLinesKeepEnds(text);
                int startIdx = (int)Math.Min(Math.Max(0, startLine - 1), lines.Length);
                int endIdx = endLine.HasValue ? (int)Math.Min(endLine.Value, lines.Length) : lines.Length;
                int count = Math.Max(0, endIdx - startIdx);
                text = count > 0 ? string.Join("", lines, startIdx, count) : "";
            }
            text = SwanSpeculativeToolGuard.RedactSecrets(text);
            bool textTrunc;
            string final = SwanSpeculativeToolGuard.TruncateUtf8AndLines(text, _maxOutputBytes, _maxOutputLines, out outBytes, out textTrunc);
            truncated = rawTrunc || textTrunc;
            return final;
        }

        object DoStatFile(IDictionary<string, object> args, out int outBytes, out bool truncated)
        {
            string resolved = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)args["path"], allowRoot: false, mustExist: true);
            string rel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, resolved).Replace('\\', '/');
            var attrs = File.GetAttributes(resolved);
            bool isDir = (attrs & FileAttributes.Directory) != 0;
            long size = isDir ? 0 : new FileInfo(resolved).Length;
            long mtimeTicks = isDir ? new DirectoryInfo(resolved).LastWriteTimeUtc.Ticks : new FileInfo(resolved).LastWriteTimeUtc.Ticks;
            var info = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["is_dir"] = isDir,
                ["is_file"] = !isDir,
                ["mtime_ticks"] = mtimeTicks,
                ["path"] = rel,
                ["size_bytes"] = size
            };
            return CapPayload(info, out outBytes, out truncated);
        }

        object DoListDir(IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            object pathObj;
            string rel = args.TryGetValue("path", out pathObj) ? (string)pathObj : ".";
            string target = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, rel, allowRoot: true, mustExist: true);
            if (!Directory.Exists(target))
                throw new SwanPolicyViolationException("blocked_not_a_directory", "list_dir target is not a directory.");

            var names = new List<string>();
            bool listTrunc = false;
            var di = new DirectoryInfo(target);
            foreach (FileSystemInfo entry in di.EnumerateFileSystemInfos()) {
                ct.ThrowIfCancellationRequested();
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (SwanSpeculativeToolGuard.IsSecretPathComponent(entry.Name)) continue;
                if (SwanSpeculativeToolGuard.IsWindowsReservedDeviceName(entry.Name)) continue;
                string childRel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, entry.FullName);
                if (SwanSpeculativeToolGuard.IsSecretRelativeOrAbsolutePath(childRel)) continue;

                bool isDir = (entry.Attributes & FileAttributes.Directory) != 0;
                names.Add(entry.Name + (isDir ? "/" : ""));
                if (names.Count >= SwanSpeculativeToolGuard.MaxListDirEntries) {
                    listTrunc = true;
                    break;
                }
            }
            names.Sort(StringComparer.Ordinal);
            bool capTrunc;
            object capped = CapPayload(names.ToArray(), out outBytes, out capTrunc);
            truncated = listTrunc || capTrunc;
            return capped;
        }

        object DoGrepSearch(IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            object pathObj;
            string rel = args.TryGetValue("path", out pathObj) ? (string)pathObj : ".";
            string baseTarget = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, rel, allowRoot: true, mustExist: true);

            string patternStr = (string)args["pattern"];
            bool literal = true;
            object litObj;
            if (args.TryGetValue("literal", out litObj)) literal = (bool)litObj;
            int maxMatches = SwanSpeculativeToolGuard.MaxGrepMatchesDefault;
            object mmObj;
            if (args.TryGetValue("max_matches", out mmObj)) maxMatches = Convert.ToInt32(mmObj, CultureInfo.InvariantCulture);

            Regex rx;
            try {
                rx = new Regex(literal ? Regex.Escape(patternStr) : patternStr, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
            } catch (ArgumentException ex) {
                throw new SwanPolicyViolationException("blocked_unsafe_regex", "invalid regex pattern: " + ex.Message);
            }

            var filesToScan = new List<string>();
            bool scanTrunc = false;
            if (File.Exists(baseTarget)) {
                filesToScan.Add(baseTarget);
            } else {
                var stack = new Stack<string>();
                stack.Push(baseTarget);
                while (stack.Count > 0 && !scanTrunc) {
                    ct.ThrowIfCancellationRequested();
                    string dirPath = stack.Pop();
                    string[] subDirs;
                    string[] files;
                    try {
                        subDirs = Directory.GetDirectories(dirPath);
                        files = Directory.GetFiles(dirPath);
                    } catch (UnauthorizedAccessException) { continue; }
                    catch (IOException) { continue; }

                    Array.Sort(files, StringComparer.Ordinal);
                    for (int i = 0; i < files.Length; i++) {
                        string fp = files[i];
                        string fn = Path.GetFileName(fp);
                        if (SwanSpeculativeToolGuard.IsSecretPathComponent(fn)) continue;
                        try {
                            FileAttributes fa = File.GetAttributes(fp);
                            if ((fa & FileAttributes.ReparsePoint) != 0) continue;
                        } catch { continue; }
                        string fRel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, fp);
                        if (SwanSpeculativeToolGuard.IsSecretRelativeOrAbsolutePath(fRel)) continue;
                        filesToScan.Add(fp);
                        if (filesToScan.Count >= SwanSpeculativeToolGuard.MaxGrepFiles) {
                            scanTrunc = true;
                            break;
                        }
                    }

                    if (!scanTrunc) {
                        Array.Sort(subDirs, StringComparer.Ordinal);
                        for (int i = subDirs.Length - 1; i >= 0; i--) {
                            string sd = subDirs[i];
                            string dn = Path.GetFileName(sd);
                            if (string.Equals(dn, ".git", StringComparison.OrdinalIgnoreCase)) continue;
                            if (SwanSpeculativeToolGuard.IsSecretPathComponent(dn)) continue;
                            try {
                                FileAttributes da = File.GetAttributes(sd);
                                if ((da & FileAttributes.ReparsePoint) != 0) continue;
                            } catch { continue; }
                            stack.Push(sd);
                        }
                    }
                }
            }

            var matches = new List<object>();
            for (int f = 0; f < filesToScan.Count && matches.Count < maxMatches; f++) {
                ct.ThrowIfCancellationRequested();
                byte[] raw;
                try {
                    bool dummy;
                    raw = ReadBoundedRegularBytes(filesToScan[f], SwanSpeculativeToolGuard.MaxGrepFileBytes, out dummy);
                } catch (SwanPolicyViolationException) { continue; }

                int checkLen = Math.Min(raw.Length, 4096);
                bool isBinary = false;
                for (int b = 0; b < checkLen; b++) {
                    if (raw[b] == 0) { isBinary = true; break; }
                }
                if (isBinary) continue;

                string fRel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, filesToScan[f]).Replace('\\', '/');
                string[] lines = Encoding.UTF8.GetString(raw).Replace("\r\n", "\n").Split('\n');
                for (int li = 0; li < lines.Length; li++) {
                    ct.ThrowIfCancellationRequested();
                    string line = lines[li];
                    bool hit;
                    try { hit = rx.IsMatch(line); }
                    catch (RegexMatchTimeoutException) { continue; }
                    if (hit) {
                        string safeText = SwanSpeculativeToolGuard.RedactSecrets(line);
                        if (safeText.Length > 240) safeText = safeText.Substring(0, 240);
                        matches.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["line"] = li + 1,
                            ["path"] = fRel,
                            ["text"] = safeText
                        });
                        if (matches.Count >= maxMatches) {
                            scanTrunc = true;
                            break;
                        }
                    }
                }
            }

            bool capTrunc;
            object capped = CapPayload(matches.ToArray(), out outBytes, out capTrunc);
            truncated = scanTrunc || capTrunc;
            return capped;
        }

        static string QuoteWindowsArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            if (arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder(arg.Length + 4);
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++) {
                char ch = arg[i];
                if (ch == '\\') {
                    backslashes++;
                } else if (ch == '"') {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                } else {
                    if (backslashes > 0) sb.Append('\\', backslashes);
                    backslashes = 0;
                    sb.Append(ch);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        string RunGitRo(string[] gitArgs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var allArgs = new List<string> {
                "--no-optional-locks",
                "-c", "core.pager=cat",
                "-c", "core.fsmonitor=false",
                "-c", "core.hooksPath=/dev/null",
                "-c", "diff.external=",
                "-c", "core.textconv=false"
            };
            allArgs.AddRange(gitArgs);

            var psi = new ProcessStartInfo {
                FileName = "git",
                Arguments = string.Join(" ", allArgs.Select(QuoteWindowsArg).ToArray()),
                WorkingDirectory = _workspaceRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            Process proc;
            try {
                proc = Process.Start(psi);
            } catch (System.ComponentModel.Win32Exception) {
                return "[git unavailable]";
            }

            if (proc == null) return "[git unavailable]";
            using (proc) {
                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
                int timeoutMs = (int)Math.Max(1.0, _defaultTimeout.TotalMilliseconds);
                long deadlineTicks = Stopwatch.GetTimestamp() + (long)(_defaultTimeout.TotalSeconds * Stopwatch.Frequency);
                while (!proc.HasExited) {
                    if (ct.IsCancellationRequested || Stopwatch.GetTimestamp() > deadlineTicks) {
                        try { proc.Kill(); } catch { }
                        if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                        throw new TimeoutException("git command timed out.");
                    }
                    Thread.Sleep(Math.Min(15, timeoutMs));
                }
                Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 1000);
                string stdout = stdoutTask.IsCompleted ? stdoutTask.Result : "";
                string stderr = stderrTask.IsCompleted ? stderrTask.Result : "";
                if (proc.ExitCode != 0) {
                    string err = string.IsNullOrWhiteSpace(stderr) ? "git exited non-zero" : stderr.Trim();
                    if (err.Length > 256) err = err.Substring(0, 256);
                    return "[git error " + proc.ExitCode + "] " + SwanSpeculativeToolGuard.RedactSecrets(err);
                }
                return stdout;
            }
        }

        object DoGitStatusRo(IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            var gitArgs = new List<string> { "status", "--short", "--untracked-files=normal" };
            object pathObj;
            if (args.TryGetValue("path", out pathObj)) {
                string target = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)pathObj, allowRoot: true, mustExist: false);
                string rel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, target).Replace('\\', '/');
                gitArgs.Add("--");
                gitArgs.Add(rel);
            }
            string raw = RunGitRo(gitArgs.ToArray(), ct);
            string filtered = SwanSpeculativeToolGuard.FilterSecretGitStatus(raw);
            return SwanSpeculativeToolGuard.TruncateUtf8AndLines(filtered, _maxOutputBytes, _maxOutputLines, out outBytes, out truncated);
        }

        object DoGitDiffRo(IDictionary<string, object> args, CancellationToken ct, out int outBytes, out bool truncated)
        {
            var gitArgs = new List<string> { "diff", "--no-ext-diff", "--no-textconv" };
            object stagedObj;
            if (args.TryGetValue("staged", out stagedObj) && (bool)stagedObj)
                gitArgs.Add("--staged");
            object pathObj;
            if (args.TryGetValue("path", out pathObj)) {
                string target = SwanSpeculativeToolGuard.ResolveSafeWorkspacePath(_workspaceRoot, (string)pathObj, allowRoot: true, mustExist: false);
                string rel = SwanSpeculativeToolGuard.GetRelativePathCompat(_workspaceRoot, target).Replace('\\', '/');
                gitArgs.Add("--");
                gitArgs.Add(rel);
            }
            string raw = RunGitRo(gitArgs.ToArray(), ct);
            string filtered = SwanSpeculativeToolGuard.FilterSecretGitDiff(raw);
            return SwanSpeculativeToolGuard.TruncateUtf8AndLines(filtered, _maxOutputBytes, _maxOutputLines, out outBytes, out truncated);
        }

        int CountInFlightLocked()
        {
            int count = 0;
            for (LinkedListNode<DraftEntry> n = _lru.First; n != null; n = n.Next) {
                DraftEntry e = n.Value;
                if (e.WorkTask != null && !e.WorkTask.IsCompleted && !e.Aborted) count++;
            }
            return count;
        }

        void AddTailLocked(DraftEntry entry)
        {
            LinkedListNode<DraftEntry> node = _lru.AddLast(entry);
            _entries[entry.DraftId] = node;
        }

        void MoveToTailLocked(LinkedListNode<DraftEntry> node)
        {
            if (node.Next == null) return;
            _lru.Remove(node);
            _lru.AddLast(node);
        }

        void RemoveExistingLocked(string draftId)
        {
            LinkedListNode<DraftEntry> node;
            if (!_entries.TryGetValue(draftId, out node)) return;
            _entries.Remove(draftId);
            _lru.Remove(node);
            DraftEntry old = node.Value;
            int freed;
            lock (old.EntryLock) {
                old.Aborted = true;
                freed = DiscardEntryLocked(old);
            }
            _totalCachedBytes = Math.Max(0, _totalCachedBytes - freed);
        }

        void EvictIfNeededLocked()
        {
            while (_entries.Count > _maxCacheEntries || (_totalCachedBytes > _maxCacheBytes && _entries.Count > 0)) {
                LinkedListNode<DraftEntry> oldestNode = _lru.First;
                _lru.RemoveFirst();
                DraftEntry oldest = oldestNode.Value;
                _entries.Remove(oldest.DraftId);
                int freed;
                lock (oldest.EntryLock) {
                    oldest.Aborted = true;
                    freed = DiscardEntryLocked(oldest);
                }
                _totalCachedBytes = Math.Max(0, _totalCachedBytes - freed);
            }
        }

        static int DiscardEntryLocked(DraftEntry entry)
        {
            SafeCancel(entry.Cts);
            int freed = entry.RetainedBytes;
            entry.RetainedBytes = 0;
            entry.CachedResult = null;
            return freed;
        }

        static void SafeCancel(CancellationTokenSource cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }

        static double ElapsedMs(long startTicks)
        {
            long delta = Stopwatch.GetTimestamp() - startTicks;
            return (delta * 1000.0) / Stopwatch.Frequency;
        }
    }
}
