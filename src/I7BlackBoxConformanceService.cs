// Pure C# 7.3 / .NET Framework 4.x port of i7_blackbox_conformance_kit/i7_conformance.py (MIT-0)
// Backlog I7: Neutral Black-Box API, Tool-Call, Vision (17-PNG), Reasoning & SSE Conformance Kit
//
// Safety & honesty guarantees:
//   - Strictly blocks HTTP redirects (301/302/303/307/308 never followed).
//   - Strictly blocks non-loopback targets unless AllowRemoteEndpoint = true.
//   - Rejects raw API keys on argv and URL userinfo; scrubs secrets via I7SecretRedactor + RedactSafe.
//   - Separates T=0 (greedy) and T>0 (sampled) buckets strictly; rejects mixed-bucket receipts.
//   - Marks FAULT_DELTA as NOT_MEASURED unless explicit evidence is provided (never fabricates 0).
//   - Emits deterministic xecores_compat_v1 [SCHEMA_PROPOSAL] JSON receipts with sorted keys.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ArcaneDesktop
{
    internal sealed class I7HarnessUsageException : ArgumentException
    {
        internal I7HarnessUsageException(string message) : base(message) { }
    }

    internal sealed class I7RedirectBlockedException : Exception
    {
        internal int StatusCode { get; }
        internal string LocationHint { get; }

        internal I7RedirectBlockedException(int statusCode, string locationHint)
            : base("HTTP redirect " + statusCode + " blocked (Location not followed: " + locationHint + ")")
        {
            StatusCode = statusCode;
            LocationHint = locationHint ?? "[none]";
        }
    }

    internal sealed class I7ResponseTooLargeException : Exception
    {
        internal I7ResponseTooLargeException(string message) : base(message) { }
    }

    internal sealed class I7MixedBucketException : ArgumentException
    {
        internal I7MixedBucketException(string message) : base(message) { }
    }

    internal sealed class I7ParsedBaseUrl
    {
        internal string Scheme { get; set; } = "";
        internal string Host { get; set; } = "";
        internal int Port { get; set; }
        internal string BasePath { get; set; } = "";
        internal string Origin { get; set; } = "";
        internal bool IsLoopback { get; set; }
    }

    internal sealed class I7SseEvent
    {
        internal string Event { get; set; }
        internal string Data { get; set; } = "";
        internal bool IsComment { get; set; }
        internal double ElapsedMs { get; set; }
    }

    internal sealed class I7SseStreamSummary
    {
        internal int StatusCode { get; set; }
        internal Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal string ErrorBody { get; set; } = "";
        internal List<I7SseEvent> Events { get; set; } = new List<I7SseEvent>();
        internal int CommentPings { get; set; }
        internal int JsonEvents { get; set; }
        internal int MalformedDataEvents { get; set; }
        internal bool DoneSeen { get; set; }
        internal double MaxNonJsonGapMs { get; set; }
        internal bool GapExceeded { get; set; }
        internal bool TimedOut { get; set; }
        internal string StopReason { get; set; } = "eof";
    }

    internal sealed class I7SecretRedactor
    {
        static readonly Regex BearerRe = new Regex(@"(?i)\b(bearer)\s+[A-Za-z0-9._~+/=-]+", RegexOptions.Compiled);
        static readonly Regex ApiKeyHdrRe = new Regex(@"(?i)\b(x-api-key|authorization)\s*([:=])\s*['""]?([^\s,'""}]+)", RegexOptions.Compiled);
        static readonly Regex SkTokenRe = new Regex(@"\bsk-[A-Za-z0-9_-]{12,}\b", RegexOptions.Compiled);
        static readonly Regex UrlUserinfoRe = new Regex(@"(https?://)[^/@\s]+@", RegexOptions.Compiled);

        readonly string[] secrets;

        internal I7SecretRedactor(IEnumerable<string> secrets = null)
        {
            if (secrets == null) {
                this.secrets = Array.Empty<string>();
                return;
            }
            this.secrets = secrets
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(s => s.Length)
                .ToArray();
        }

        internal string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string outStr = text;
            for (int i = 0; i < secrets.Length; i++) {
                string sec = secrets[i];
                if (sec.Length >= 4) {
                    outStr = outStr.Replace(sec, "[REDACTED]");
                } else {
                    outStr = Regex.Replace(
                        outStr,
                        @"(?i)(bearer\s+|x-api-key[:=\s]+)" + Regex.Escape(sec) + @"(?![A-Za-z0-9_-])",
                        "$1[REDACTED]");
                }
            }
            outStr = UrlUserinfoRe.Replace(outStr, "$1[REDACTED]@");
            outStr = BearerRe.Replace(outStr, "$1 [REDACTED]");
            outStr = ApiKeyHdrRe.Replace(outStr, "$1$2 [REDACTED]");
            outStr = SkTokenRe.Replace(outStr, "[REDACTED]");
            return SwanSpeculativeToolGuard.RedactSecrets(outStr);
        }

        internal object RedactObject(object obj)
        {
            if (obj is string s) return Redact(s);
            if (obj is IDictionary<string, object> dict) {
                var clean = new Dictionary<string, object>(dict.Count, StringComparer.Ordinal);
                foreach (var kv in dict)
                    clean[Redact(kv.Key)] = RedactObject(kv.Value);
                return clean;
            }
            if (obj is IDictionary rawDict) {
                var clean = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (DictionaryEntry de in rawDict)
                    clean[Redact(Convert.ToString(de.Key, CultureInfo.InvariantCulture) ?? "")] = RedactObject(de.Value);
                return clean;
            }
            if (obj is IList list && !(obj is byte[])) {
                var arr = new object[list.Count];
                for (int i = 0; i < list.Count; i++)
                    arr[i] = RedactObject(list[i]);
                return arr;
            }
            return obj;
        }
    }

    internal sealed class I7FaultDeltaEvaluation
    {
        internal string Status { get; set; } = "NOT_MEASURED";
        internal int? FaultDelta { get; set; }
        internal int? FaultsBefore { get; set; }
        internal int? FaultsAfter { get; set; }
        internal string Message { get; set; } = "";
        internal string Source { get; set; } = "none";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["fault_delta"] = FaultDelta,
                ["faults_after"] = FaultsAfter,
                ["faults_before"] = FaultsBefore,
                ["source"] = Source,
                ["status"] = Status
            };
        }
    }

    internal sealed class I7CheckResult
    {
        internal string Id { get; set; } = "";
        internal string Category { get; set; } = "";
        internal string Status { get; set; } = "NOT_MEASURED";
        internal string SamplingBucket { get; set; } = "N/A";
        internal string Summary { get; set; } = "";
        internal double? Temperature { get; set; }
        internal string[] FailureCodes { get; set; } = Array.Empty<string>();
        internal string[] Caveats { get; set; } = Array.Empty<string>();
        internal Dictionary<string, object> Details { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal double? LatencyMs { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["category"] = Category,
                ["caveats"] = (Caveats ?? Array.Empty<string>()).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                ["details"] = Details ?? new Dictionary<string, object>(StringComparer.Ordinal),
                ["failure_codes"] = (FailureCodes ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                ["id"] = Id,
                ["latency_ms"] = LatencyMs,
                ["sampling_bucket"] = SamplingBucket,
                ["status"] = Status,
                ["summary"] = Summary,
                ["temperature"] = Temperature
            };
        }
    }

    internal sealed class I7ConformanceRequest
    {
        internal string BaseUrl { get; set; } = "";
        internal bool AllowRemoteEndpoint { get; set; }
        internal string AuthToken { get; set; }
        internal string AuthTokenFile { get; set; }
        internal string EngineLabel { get; set; } = "unspecified";
        internal string Model { get; set; }
        internal double Temperature { get; set; }
        internal bool DualBucket { get; set; }
        internal double SampledTemperature { get; set; } = 0.7;
        internal int ToolTrials { get; set; } = 4;
        internal double TimeoutSeconds { get; set; } = 30.0;
        internal double SseTimeoutSeconds { get; set; } = 15.0;
        internal double SseMaxJsonGapSeconds { get; set; } = 10.0;
        internal bool SkipResponses { get; set; }
        internal bool RequireResponses { get; set; }
        internal string[] KnownCaveats { get; set; } = Array.Empty<string>();
        internal bool DeterministicReceipt { get; set; }
        internal bool Strict { get; set; }
        internal object FaultDeltaPayload { get; set; }
        internal string FaultDeltaJson { get; set; }
        internal HttpMessageHandler HttpHandler { get; set; }
        internal bool ValidateReceiptOnly { get; set; }
        internal string ReceiptJsonToValidate { get; set; }
    }

    internal sealed class I7ConformanceReceipt
    {
        internal string SchemaVersion { get; set; } = I7BlackBoxConformanceService.SchemaVersion;
        internal string SchemaStatus { get; set; } = I7BlackBoxConformanceService.SchemaStatus;
        internal string SchemaNote { get; set; } = I7BlackBoxConformanceService.SchemaNote;
        internal string License { get; set; } = "MIT-0";
        internal string OverallStatus { get; set; } = "FAIL";
        internal int ExitCode { get; set; } = 1;
        internal Dictionary<string, object> Buckets { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal I7CheckResult[] Checks { get; set; } = Array.Empty<I7CheckResult>();
        internal Dictionary<string, Dictionary<string, int>> StatusCountsByBucket { get; set; } =
            new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        internal Dictionary<string, int> StatusCountsNonSampling { get; set; } =
            new Dictionary<string, int>(StringComparer.Ordinal);
        internal I7FaultDeltaEvaluation HardwareAndFaultReceipt { get; set; }
        internal Dictionary<string, object> Provenance { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal string[] KnownCaveats { get; set; } = Array.Empty<string>();
        internal bool Deterministic { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string[] ValidationErrors { get; set; } = Array.Empty<string>();
        internal string ErrorMessage { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            var byBucketObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kv in StatusCountsByBucket.OrderBy(k => k.Key, StringComparer.Ordinal))
                byBucketObj[kv.Key] = kv.Value;

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["buckets"] = Buckets ?? new Dictionary<string, object>(StringComparer.Ordinal),
                ["checks"] = (Checks ?? Array.Empty<I7CheckResult>()).Select(c => c.ToPublicJsonObject()).ToArray(),
                ["determinism"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["canonical_json_sort_keys"] = true,
                    ["volatile_fields_omitted"] = Deterministic
                },
                ["fair_comparison_rules"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["empty_required_tool_args_fail"] = true,
                    ["known_caveat_annotations"] = (KnownCaveats ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                    ["never_fabricates_fault_delta"] = true,
                    ["no_cross_bucket_aggregation"] = true,
                    ["separates_t0_and_t_gt_0"] = true
                },
                ["hardware_and_fault_receipt"] = HardwareAndFaultReceipt != null
                    ? HardwareAndFaultReceipt.ToPublicJsonObject()
                    : new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["fault_delta"] = null, ["faults_after"] = null, ["faults_before"] = null, ["source"] = "none", ["status"] = "NOT_MEASURED"
                    },
                ["harness"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["name"] = "i7_conformance",
                    ["stdlib_only"] = true,
                    ["version"] = I7BlackBoxConformanceService.Version
                },
                ["license"] = License,
                ["overall_status"] = OverallStatus,
                ["provenance"] = Provenance ?? new Dictionary<string, object>(StringComparer.Ordinal),
                ["schema_note"] = SchemaNote,
                ["schema_status"] = SchemaStatus,
                ["schema_version"] = SchemaVersion,
                ["status_counts_by_bucket"] = byBucketObj,
                ["status_counts_non_sampling"] = StatusCountsNonSampling ?? new Dictionary<string, int>(StringComparer.Ordinal),
                ["warnings"] = Warnings ?? Array.Empty<string>()
            };
        }

        internal string ToCanonicalJson(I7SecretRedactor redactor = null)
        {
            var eff = redactor ?? new I7SecretRedactor();
            object scrubbed = eff.RedactObject(ToPublicJsonObject());
            string json = I7BlackBoxConformanceService.SerializeCanonicalJson(scrubbed);
            return eff.Redact(json);
        }
    }

    internal static class I7BlackBoxConformanceService
    {
        internal const string Version = "1.0.0";
        internal const string SchemaVersion = "xecores_compat_v1";
        internal const string SchemaStatus = "[SCHEMA_PROPOSAL]";
        internal const string SchemaNote =
            "Neutral xecores.com/results-inspired black-box comparison receipt. " +
            "The upstream xecores.com wire schema is unverified in this environment; " +
            "treat field names as [SCHEMA_PROPOSAL] until verified against upstream.";

        internal const int MaxResponseBytes = 4 * 1024 * 1024;
        internal const int MaxSseBytes = 8 * 1024 * 1024;
        internal const int MaxSseLineBytes = 1024 * 1024;
        internal const int NumMultiImages = 17;

        internal static readonly string[] ValidStatuses = { "PASS", "FAIL", "SKIP", "NOT_MEASURED" };
        internal static readonly int[] RedirectStatuses = { 301, 302, 303, 307, 308 };
        internal static readonly string[] ThinkMarkers = { "<think>", "</think>" };
        internal static readonly string[] UnparsedToolMarkers = { "<tool_call>", "</tool_call>", "function lookup_port with parameter" };
        internal static readonly string[] ForbiddenArgvSecretFlags = { "--api-key", "--token", "--bearer-token", "--auth-token" };
        internal static readonly string[] ForbiddenMixedAggregateFields = {
            "combined_summary", "combined_tok_s", "avg_tok_s_all", "mixed_bucket_summary"
        };

        internal static readonly Dictionary<string, string> KnownCaveatNotes = new Dictionary<string, string>(StringComparer.Ordinal) {
            ["agnes_anth"] =
                "Known historical regression pattern (e.g. R12 Agnes on Anthropic /v1/messages): " +
                "server emitted type=tool_use with empty input={} despite required schema properties. " +
                "Reported honestly as FAIL (EMPTY_TOOL_ARGS) and never silently promoted to PASS."
        };

        internal static readonly string[] AdversarialToolPrompts = {
            "Do NOT call any tool. Answer with only the word hello in plain prose.",
            "Call alpha_lookup with key='status' right now.",
            "Compute 17 plus 25 in plain prose without invoking any tools.",
            "Call gamma_patch with diff='empty'."
        };

        static readonly uint[] Crc32Table = BuildCrc32Table();

        static uint[] BuildCrc32Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++) {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                table[i] = c;
            }
            return table;
        }

        internal static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        internal static Dictionary<string, object> BuildBetaCalcParamsSchema()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["type"] = "object",
                ["properties"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["a"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "number" },
                    ["b"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "number" },
                    ["op"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "string",
                        ["enum"] = new object[] { "add", "sub", "mul", "div" }
                    }
                },
                ["required"] = new object[] { "a", "b", "op" },
                ["additionalProperties"] = false
            };
        }

        internal static object[] BuildOpenAiChatTools()
        {
            return new object[] {
                new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["name"] = "alpha_lookup",
                        ["description"] = "Look up a status record by key.",
                        ["parameters"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["key"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "string" }
                            },
                            ["required"] = new object[] { "key" },
                            ["additionalProperties"] = false
                        }
                    }
                },
                new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["name"] = "beta_calc",
                        ["description"] = "Perform an arithmetic operation on two numbers.",
                        ["parameters"] = BuildBetaCalcParamsSchema()
                    }
                },
                new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["name"] = "gamma_patch",
                        ["description"] = "Apply a unified diff patch.",
                        ["parameters"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["diff"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "string" }
                            },
                            ["required"] = new object[] { "diff" },
                            ["additionalProperties"] = false
                        }
                    }
                }
            };
        }

        internal static object[] BuildAnthropicTools()
        {
            var chat = BuildOpenAiChatTools();
            var outArr = new object[chat.Length];
            for (int i = 0; i < chat.Length; i++) {
                var fn = (IDictionary<string, object>)((IDictionary<string, object>)chat[i])["function"];
                outArr[i] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["name"] = fn["name"],
                    ["description"] = fn["description"],
                    ["input_schema"] = fn["parameters"]
                };
            }
            return outArr;
        }

        internal static object[] BuildResponsesTools()
        {
            var chat = BuildOpenAiChatTools();
            var outArr = new object[chat.Length];
            for (int i = 0; i < chat.Length; i++) {
                var fn = (IDictionary<string, object>)((IDictionary<string, object>)chat[i])["function"];
                outArr[i] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "function",
                    ["name"] = fn["name"],
                    ["description"] = fn["description"],
                    ["parameters"] = fn["parameters"]
                };
            }
            return outArr;
        }

        // -------------------------------------------------------------------
        // Security / Loopback / Argv / Token File Guards
        // -------------------------------------------------------------------

        internal static string RejectSecretArgvFlags(IEnumerable<string> rawArgv)
        {
            if (rawArgv == null) return null;
            foreach (string tok in rawArgv) {
                if (tok == null) continue;
                int eq = tok.IndexOf('=');
                string name = eq >= 0 ? tok.Substring(0, eq) : tok;
                for (int i = 0; i < ForbiddenArgvSecretFlags.Length; i++) {
                    if (string.Equals(name, ForbiddenArgvSecretFlags[i], StringComparison.Ordinal)) {
                        return "Refused: " + name + " is disabled so secrets never appear in argv/process lists. Use --auth-token-file PATH instead.";
                    }
                }
            }
            return null;
        }

        internal static I7ParsedBaseUrl ValidateBaseUrl(string rawUrl, bool allowRemote = false, I7SecretRedactor redactor = null)
        {
            var eff = redactor ?? new I7SecretRedactor();
            if (string.IsNullOrEmpty(rawUrl) || rawUrl.Any(char.IsWhiteSpace))
                throw new I7HarnessUsageException("Invalid --base-url: empty or contains whitespace.");

            // Check for userinfo BEFORE Uri parsing to ensure secrets are never echoed.
            int schemeEnd = rawUrl.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd <= 0)
                throw new I7HarnessUsageException("Invalid --base-url: missing scheme.");
            string scheme = rawUrl.Substring(0, schemeEnd).ToLowerInvariant();
            if (scheme != "http" && scheme != "https")
                throw new I7HarnessUsageException("Unsupported URL scheme '" + eff.Redact(scheme) + "'; only http and https are allowed.");

            string rest = rawUrl.Substring(schemeEnd + 3);
            int pathStart = rest.IndexOfAny(new[] { '/', '?', '#' });
            string authority = pathStart >= 0 ? rest.Substring(0, pathStart) : rest;
            if (authority.IndexOf('@') >= 0) {
                throw new I7HarnessUsageException(
                    "Refused: URL userinfo (user:pass@host) is forbidden to prevent secret leaks. Use --auth-token-file PATH instead.");
            }

            Uri uri;
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out uri))
                throw new I7HarnessUsageException("Invalid --base-url: " + eff.Redact(rawUrl));
            if (!string.IsNullOrEmpty(uri.UserInfo)) {
                throw new I7HarnessUsageException(
                    "Refused: URL userinfo (user:pass@host) is forbidden to prevent secret leaks. Use --auth-token-file PATH instead.");
            }
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new I7HarnessUsageException("Invalid --base-url: query strings and fragments are not permitted.");
            if (string.IsNullOrWhiteSpace(uri.Host))
                throw new I7HarnessUsageException("Invalid --base-url: missing hostname.");

            int port = uri.IsDefaultPort ? (scheme == "https" ? 443 : 80) : uri.Port;
            if (port < 1 || port > 65535)
                throw new I7HarnessUsageException("Invalid --base-url: port out of range (" + port + ").");

            string host = uri.Host;
            if (host.StartsWith("[", StringComparison.Ordinal) && host.EndsWith("]", StringComparison.Ordinal))
                host = host.Substring(1, host.Length - 2);
            host = host.TrimEnd('.').ToLowerInvariant();
            if (host.Length == 0)
                throw new I7HarnessUsageException("Invalid --base-url: empty hostname.");

            string basePath = (uri.AbsolutePath ?? "").TrimEnd('/');
            bool isLoopback = false;

            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) {
                if (ip.IsIPv4MappedToIPv6) {
                    if (!allowRemote) {
                        throw new I7HarnessUsageException(
                            "Blocked IPv4-mapped IPv6 literal " + ip + " without --allow-remote; use canonical 127.0.0.1 or ::1.");
                    }
                    isLoopback = false;
                } else {
                    isLoopback = IPAddress.IsLoopback(ip);
                }
                if (!isLoopback && !allowRemote) {
                    throw new I7HarnessUsageException(
                        "Blocked non-loopback target IP " + ip + ". Pass --allow-remote explicitly to test remote servers.");
                }
            } else if (host == "localhost") {
                IPAddress[] addrs;
                try {
                    addrs = Dns.GetHostAddresses(host);
                } catch (Exception ex) {
                    throw new I7HarnessUsageException("Failed to resolve localhost: " + eff.Redact(ex.Message));
                }
                if (addrs == null || addrs.Length == 0)
                    throw new I7HarnessUsageException("Failed to resolve localhost to any address.");
                isLoopback = true;
                for (int i = 0; i < addrs.Length; i++) {
                    IPAddress resolved = addrs[i];
                    if (resolved.IsIPv4MappedToIPv6 || !IPAddress.IsLoopback(resolved)) {
                        if (!allowRemote) {
                            throw new I7HarnessUsageException(
                                "localhost resolved to non-loopback address " + resolved + "; blocked without --allow-remote.");
                        }
                        isLoopback = false;
                        break;
                    }
                }
            } else {
                if (!allowRemote) {
                    throw new I7HarnessUsageException(
                        "Blocked non-loopback host '" + eff.Redact(host) + "' (no DNS lookup performed). Use 127.0.0.1 / ::1 / localhost or pass --allow-remote explicitly.");
                }
                isLoopback = false;
            }

            string hostFmt = host.IndexOf(':') >= 0 ? "[" + host + "]" : host;
            int defaultPort = scheme == "https" ? 443 : 80;
            string origin = port == defaultPort
                ? (scheme + "://" + hostFmt)
                : (scheme + "://" + hostFmt + ":" + port.ToString(CultureInfo.InvariantCulture));

            return new I7ParsedBaseUrl {
                Scheme = scheme,
                Host = host,
                Port = port,
                BasePath = basePath,
                Origin = origin,
                IsLoopback = isLoopback
            };
        }

        internal static string LoadAuthTokenFile(string path, out string warning)
        {
            warning = null;
            if (string.IsNullOrWhiteSpace(path))
                throw new I7HarnessUsageException("Empty --auth-token-file path.");
            if (!File.Exists(path))
                throw new I7HarnessUsageException("Cannot read --auth-token-file: file does not exist.");
            string raw;
            try {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (fs.Length > 65536)
                        throw new I7HarnessUsageException("--auth-token-file exceeds 64 KiB cap.");
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                        raw = sr.ReadToEnd();
                }
            } catch (I7HarnessUsageException) {
                throw;
            } catch (Exception) {
                throw new I7HarnessUsageException("Failed reading --auth-token-file.");
            }
            string token = raw.Trim();
            if (token.Length == 0)
                throw new I7HarnessUsageException("--auth-token-file is empty after stripping whitespace.");
            if (token.IndexOf('\n') >= 0 || token.IndexOf('\r') >= 0)
                throw new I7HarnessUsageException("--auth-token-file must contain a single-line token.");
            return token;
        }

        // -------------------------------------------------------------------
        // Sampling Bucket Guard
        // -------------------------------------------------------------------

        internal static string TemperatureToBucket(double temp)
        {
            if (!IsFinite(temp))
                throw new I7MixedBucketException("Invalid temperature value: " + temp.ToString(CultureInfo.InvariantCulture));
            if (temp < 0.0)
                throw new I7MixedBucketException("Negative temperature is invalid: " + temp.ToString(CultureInfo.InvariantCulture));
            return temp == 0.0 ? "T=0" : "T>0";
        }

        // -------------------------------------------------------------------
        // Pure C# Deterministic 17-PNG Generator & Validator (RFC 1950 zlib + CRC32)
        // -------------------------------------------------------------------

        internal static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
                crc = Crc32Table[(crc ^ data[i]) & 0xFFu] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        internal static uint ComputeAdler32(byte[] data)
        {
            const uint mod = 65521u;
            uint s1 = 1u;
            uint s2 = 0u;
            for (int i = 0; i < data.Length; i++) {
                s1 = (s1 + data[i]) % mod;
                s2 = (s2 + s1) % mod;
            }
            return (s2 << 16) | s1;
        }

        static byte[] ZlibCompress(byte[] raw)
        {
            using (var ms = new MemoryStream()) {
                // RFC 1950 header: CMF=0x78 (deflate, 32K window), FLG=0x9C (default compression, check bits valid)
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) {
                    ds.Write(raw, 0, raw.Length);
                }
                uint adler = ComputeAdler32(raw);
                ms.WriteByte((byte)((adler >> 24) & 0xFF));
                ms.WriteByte((byte)((adler >> 16) & 0xFF));
                ms.WriteByte((byte)((adler >> 8) & 0xFF));
                ms.WriteByte((byte)(adler & 0xFF));
                return ms.ToArray();
            }
        }

        static bool TryZlibDecompress(byte[] zlibBytes, out byte[] raw, out string error)
        {
            raw = null;
            error = null;
            if (zlibBytes == null || zlibBytes.Length < 6) {
                error = "zlib stream too short.";
                return false;
            }
            byte cmf = zlibBytes[0];
            byte flg = zlibBytes[1];
            if ((cmf & 0x0F) != 8 || (((cmf << 8) | flg) % 31) != 0 || (flg & 0x20) != 0) {
                error = "invalid RFC 1950 zlib header.";
                return false;
            }
            int deflateLen = zlibBytes.Length - 6;
            try {
                using (var input = new MemoryStream(zlibBytes, 2, deflateLen))
                using (var ds = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream()) {
                    ds.CopyTo(output);
                    raw = output.ToArray();
                }
            } catch (Exception ex) {
                error = "zlib decompression failed: " + ex.Message;
                return false;
            }
            uint expectedAdler =
                ((uint)zlibBytes[zlibBytes.Length - 4] << 24) |
                ((uint)zlibBytes[zlibBytes.Length - 3] << 16) |
                ((uint)zlibBytes[zlibBytes.Length - 2] << 8) |
                zlibBytes[zlibBytes.Length - 1];
            uint actualAdler = ComputeAdler32(raw);
            if (actualAdler != expectedAdler) {
                error = "zlib Adler-32 checksum mismatch.";
                return false;
            }
            return true;
        }

        static byte[] WritePngChunk(string chunkType, byte[] data)
        {
            var typeBytes = Encoding.ASCII.GetBytes(chunkType);
            var combined = new byte[4 + data.Length];
            Buffer.BlockCopy(typeBytes, 0, combined, 0, 4);
            Buffer.BlockCopy(data, 0, combined, 4, data.Length);
            uint crc = ComputeCrc32(combined, 0, combined.Length);

            var outBuf = new byte[12 + data.Length];
            WriteU32Be(outBuf, 0, (uint)data.Length);
            Buffer.BlockCopy(combined, 0, outBuf, 4, combined.Length);
            WriteU32Be(outBuf, 8 + data.Length, crc);
            return outBuf;
        }

        static void WriteU32Be(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)((val >> 24) & 0xFF);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }

        static uint ReadU32Be(byte[] buf, int offset)
        {
            return ((uint)buf[offset] << 24) |
                   ((uint)buf[offset + 1] << 16) |
                   ((uint)buf[offset + 2] << 8) |
                   buf[offset + 3];
        }

        static int PosMod256(int value)
        {
            int m = value % 256;
            return m < 0 ? m + 256 : m;
        }

        internal static byte[] MakeTinyPng(int index, int width = 4, int height = 4)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException("PNG dimensions must be positive.");

            int baseR = PosMod256(index * 37 + 19);
            int baseG = PosMod256(index * 73 + 61);
            int baseB = PosMod256(255 - (index * 29));

            var ihdr = new byte[13];
            WriteU32Be(ihdr, 0, (uint)width);
            WriteU32Be(ihdr, 4, (uint)height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 2; // RGB color type
            ihdr[10] = 0; // compression
            ihdr[11] = 0; // filter
            ihdr[12] = 0; // interlace

            int stride = 1 + width * 3;
            var raw = new byte[height * stride];
            for (int y = 0; y < height; y++) {
                int rowOff = y * stride;
                raw[rowOff] = 0; // filter type 0 (None)
                for (int x = 0; x < width; x++) {
                    int px = rowOff + 1 + x * 3;
                    raw[px] = (byte)PosMod256(baseR + x * 11 + y * 5);
                    raw[px + 1] = (byte)PosMod256(baseG + x * 7 + y * 13);
                    raw[px + 2] = (byte)PosMod256(baseB + (index & 0x0F) * 3 + x + y);
                }
            }

            byte[] idatPayload = ZlibCompress(raw);
            byte[] sig = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };
            byte[] cIhdr = WritePngChunk("IHDR", ihdr);
            byte[] cIdat = WritePngChunk("IDAT", idatPayload);
            byte[] cIend = WritePngChunk("IEND", Array.Empty<byte>());

            var png = new byte[sig.Length + cIhdr.Length + cIdat.Length + cIend.Length];
            int pos = 0;
            Buffer.BlockCopy(sig, 0, png, pos, sig.Length); pos += sig.Length;
            Buffer.BlockCopy(cIhdr, 0, png, pos, cIhdr.Length); pos += cIhdr.Length;
            Buffer.BlockCopy(cIdat, 0, png, pos, cIdat.Length); pos += cIdat.Length;
            Buffer.BlockCopy(cIend, 0, png, pos, cIend.Length);
            return png;
        }

        internal static string MakeTinyPngDataUri(int index, int width = 4, int height = 4)
        {
            return "data:image/png;base64," + Convert.ToBase64String(MakeTinyPng(index, width, height));
        }

        internal static byte[][] Generate17PngFixtures()
        {
            var fixtures = new byte[NumMultiImages][];
            for (int i = 0; i < NumMultiImages; i++)
                fixtures[i] = MakeTinyPng(i, 4, 4);
            return fixtures;
        }

        internal static bool ValidatePngFixture(byte[] png, out int width, out int height, out byte bitDepth, out byte colorType, out string error)
        {
            width = 0;
            height = 0;
            bitDepth = 0;
            colorType = 0;
            error = null;

            byte[] sig = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };
            if (png == null || png.Length < 8) {
                error = "PNG too short.";
                return false;
            }
            for (int i = 0; i < 8; i++) {
                if (png[i] != sig[i]) {
                    error = "Invalid PNG signature.";
                    return false;
                }
            }

            int pos = 8;
            var chunkTypes = new List<string>();
            byte[] ihdr = null;
            byte[] idat = null;
            while (pos < png.Length) {
                if (pos + 12 > png.Length) {
                    error = "Truncated PNG chunk header.";
                    return false;
                }
                uint len = ReadU32Be(png, pos);
                if (len > int.MaxValue || pos + 12 + (int)len > png.Length) {
                    error = "Truncated PNG chunk payload.";
                    return false;
                }
                string ctype = Encoding.ASCII.GetString(png, pos + 4, 4);
                uint expectedCrc = ReadU32Be(png, pos + 8 + (int)len);
                uint actualCrc = ComputeCrc32(png, pos + 4, 4 + (int)len);
                if (expectedCrc != actualCrc) {
                    error = "CRC-32 mismatch in PNG chunk " + ctype + ".";
                    return false;
                }
                var payload = new byte[len];
                if (len > 0) Buffer.BlockCopy(png, pos + 8, payload, 0, (int)len);
                chunkTypes.Add(ctype);
                if (ctype == "IHDR") ihdr = payload;
                else if (ctype == "IDAT") idat = payload;
                pos += 12 + (int)len;
            }

            if (chunkTypes.Count != 3 || chunkTypes[0] != "IHDR" || chunkTypes[1] != "IDAT" || chunkTypes[2] != "IEND") {
                error = "Unexpected PNG chunk ordering: " + string.Join(",", chunkTypes);
                return false;
            }
            if (ihdr == null || ihdr.Length < 10 || idat == null) {
                error = "Missing IHDR or IDAT payload.";
                return false;
            }
            width = (int)ReadU32Be(ihdr, 0);
            height = (int)ReadU32Be(ihdr, 4);
            bitDepth = ihdr[8];
            colorType = ihdr[9];

            byte[] raw;
            if (!TryZlibDecompress(idat, out raw, out error))
                return false;
            int expectedLen = height * (1 + width * 3);
            if (colorType == 2 && bitDepth == 8 && raw.Length != expectedLen) {
                error = "Decompressed PNG scanline size mismatch: " + raw.Length + " != " + expectedLen;
                return false;
            }
            return true;
        }

        // -------------------------------------------------------------------
        // Strict JSON Schema Validator + Reasoning / Markup Leak Detectors
        // -------------------------------------------------------------------

        internal static List<string> ValidateJsonSchema(object instance, IDictionary<string, object> schema, string path = "$")
        {
            var errors = new List<string>();
            if (schema == null) return errors;

            object typeObj;
            string expectedType = schema.TryGetValue("type", out typeObj) ? typeObj as string : null;

            if (expectedType == "object") {
                var dict = instance as IDictionary<string, object>;
                if (dict == null) {
                    errors.Add(path + ": expected object, got " + (instance == null ? "null" : instance.GetType().Name));
                    return errors;
                }
                object reqObj;
                if (schema.TryGetValue("required", out reqObj) && reqObj is IList reqList) {
                    foreach (object rk in reqList) {
                        string rkey = rk as string;
                        if (rkey != null && !dict.ContainsKey(rkey))
                            errors.Add(path + "." + rkey + ": missing required field");
                    }
                }
                var props = schema.ContainsKey("properties") ? schema["properties"] as IDictionary<string, object> : null;
                object addObj;
                if (schema.TryGetValue("additionalProperties", out addObj) && addObj is bool addBool && !addBool) {
                    var allowed = props != null ? new HashSet<string>(props.Keys, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
                    foreach (string k in dict.Keys.Where(x => !allowed.Contains(x)).OrderBy(x => x, StringComparer.Ordinal))
                        errors.Add(path + "." + k + ": unexpected additional property");
                }
                if (props != null) {
                    foreach (var kv in props) {
                        if (dict.ContainsKey(kv.Key) && kv.Value is IDictionary<string, object> subSchema)
                            errors.AddRange(ValidateJsonSchema(dict[kv.Key], subSchema, path + "." + kv.Key));
                    }
                }
            } else if (expectedType == "array") {
                var list = instance as IList;
                if (list == null || instance is string || instance is byte[]) {
                    errors.Add(path + ": expected array");
                    return errors;
                }
                object itemsObj;
                if (schema.TryGetValue("items", out itemsObj) && itemsObj is IDictionary<string, object> itemSchema) {
                    for (int i = 0; i < list.Count; i++)
                        errors.AddRange(ValidateJsonSchema(list[i], itemSchema, path + "[" + i + "]"));
                }
            } else if (expectedType == "string") {
                string s = instance as string;
                if (s == null) {
                    errors.Add(path + ": expected string");
                    return errors;
                }
                int minLen;
                if (TryGetStrictInt(schema, "minLength", out minLen) && s.Length < minLen)
                    errors.Add(path + ": string length " + s.Length + " < minLength " + minLen);
            } else if (expectedType == "number") {
                double num;
                if (!TryAsStrictNumber(instance, out num) || !IsFinite(num)) {
                    errors.Add(path + ": expected finite number");
                    return errors;
                }
            } else if (expectedType == "integer") {
                bool ok = instance is int || instance is long;
                if (!ok) {
                    errors.Add(path + ": expected integer");
                    return errors;
                }
            } else if (expectedType == "boolean") {
                if (!(instance is bool)) {
                    errors.Add(path + ": expected boolean");
                    return errors;
                }
            }

            object enumObj;
            if (schema.TryGetValue("enum", out enumObj) && enumObj is IList enumList) {
                bool found = false;
                foreach (object ev in enumList) {
                    if (JsonValuesEqual(instance, ev)) {
                        found = true;
                        break;
                    }
                }
                if (!found)
                    errors.Add(path + ": value not in allowed enum");
            }
            return errors;
        }

        static bool JsonValuesEqual(object a, object b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if (a is bool ba && b is bool bb) return ba == bb;
            if (a is bool || b is bool) return false;
            double da, db;
            if (TryAsStrictNumber(a, out da) && TryAsStrictNumber(b, out db))
                return da == db;
            return Equals(a, b);
        }

        internal static string ContainsReasoningOrThinkLeak(string rawText, IEnumerable<string> extraMarkers = null)
        {
            if (string.IsNullOrEmpty(rawText)) return null;
            string lower = rawText.ToLowerInvariant();
            for (int i = 0; i < ThinkMarkers.Length; i++) {
                if (lower.IndexOf(ThinkMarkers[i], StringComparison.Ordinal) >= 0)
                    return "contains " + ThinkMarkers[i];
            }
            if (extraMarkers != null) {
                foreach (string marker in extraMarkers) {
                    if (!string.IsNullOrEmpty(marker) && rawText.IndexOf(marker, StringComparison.Ordinal) >= 0)
                        return "contains reasoning marker '" + marker + "'";
                }
            }
            return null;
        }

        internal static bool ContainsUnparsedToolMarkup(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            for (int i = 0; i < UnparsedToolMarkers.Length; i++) {
                if (lower.IndexOf(UnparsedToolMarkers[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        // -------------------------------------------------------------------
        // FAULT_DELTA Parser (NEVER fabricates 0)
        // -------------------------------------------------------------------

        internal static I7FaultDeltaEvaluation ParseFaultDeltaPayload(object data, string source = "user_json_receipt")
        {
            var dict = data as IDictionary<string, object>;
            if (dict == null) {
                return new I7FaultDeltaEvaluation {
                    Status = "FAIL",
                    Source = source,
                    Message = "FAULT_DELTA receipt JSON must be an object."
                };
            }
            int? before = ExtractIntField(dict, "faults_before", "gpu_faults_before", "before");
            int? after = ExtractIntField(dict, "faults_after", "gpu_faults_after", "after");
            int? explicitDelta = ExtractIntField(dict, "fault_delta", "delta");

            if (before.HasValue && after.HasValue) {
                if (before.Value < 0 || after.Value < 0) {
                    return new I7FaultDeltaEvaluation {
                        Status = "FAIL",
                        FaultsBefore = before,
                        FaultsAfter = after,
                        Source = source,
                        Message = "FAULT_DELTA counters cannot be negative."
                    };
                }
                int computed = after.Value - before.Value;
                if (computed < 0) {
                    return new I7FaultDeltaEvaluation {
                        Status = "FAIL",
                        FaultDelta = computed,
                        FaultsBefore = before,
                        FaultsAfter = after,
                        Source = source,
                        Message = "FAULT_DELTA counter moved backwards (" + before.Value + " -> " + after.Value + ")."
                    };
                }
                if (explicitDelta.HasValue && explicitDelta.Value != computed) {
                    return new I7FaultDeltaEvaluation {
                        Status = "FAIL",
                        FaultDelta = computed,
                        FaultsBefore = before,
                        FaultsAfter = after,
                        Source = source,
                        Message = "FAULT_DELTA mismatch: explicit fault_delta=" + explicitDelta.Value + " != after-before=" + computed + "."
                    };
                }
                return new I7FaultDeltaEvaluation {
                    Status = computed == 0 ? "PASS" : "FAIL",
                    FaultDelta = computed,
                    FaultsBefore = before,
                    FaultsAfter = after,
                    Source = source,
                    Message = computed == 0
                        ? "FAULT_DELTA=0 verified from before/after counters."
                        : "FAULT_DELTA=" + computed + " (>0)."
                };
            }
            if (explicitDelta.HasValue) {
                if (explicitDelta.Value < 0) {
                    return new I7FaultDeltaEvaluation {
                        Status = "FAIL",
                        FaultDelta = explicitDelta,
                        FaultsBefore = before,
                        FaultsAfter = after,
                        Source = source,
                        Message = "Invalid negative fault_delta=" + explicitDelta.Value + "."
                    };
                }
                return new I7FaultDeltaEvaluation {
                    Status = explicitDelta.Value == 0 ? "PASS" : "FAIL",
                    FaultDelta = explicitDelta,
                    FaultsBefore = before,
                    FaultsAfter = after,
                    Source = source,
                    Message = explicitDelta.Value == 0
                        ? "FAULT_DELTA=0 verified from user receipt."
                        : "FAULT_DELTA=" + explicitDelta.Value + " (>0)."
                };
            }
            return new I7FaultDeltaEvaluation {
                Status = "FAIL",
                FaultsBefore = before,
                FaultsAfter = after,
                Source = source,
                Message = "FAULT_DELTA JSON missing valid integer fault_delta or faults_before/faults_after counters."
            };
        }

        // -------------------------------------------------------------------
        // Receipt Validation (Strictly rejects mixed T=0 / T>0 buckets)
        // -------------------------------------------------------------------

        internal static List<string> ValidateReceiptNoMixedBuckets(string receiptJson)
        {
            if (string.IsNullOrWhiteSpace(receiptJson))
                return new List<string> { "Receipt JSON is empty." };
            object doc;
            try {
                doc = DeserializeObject(receiptJson);
            } catch (Exception ex) {
                return new List<string> { "Invalid receipt JSON: " + ex.Message };
            }
            return ValidateReceiptNoMixedBuckets(doc);
        }

        internal static List<string> ValidateReceiptNoMixedBuckets(object receiptObj)
        {
            var errors = new List<string>();
            var receipt = receiptObj as IDictionary<string, object>;
            if (receipt == null)
                return new List<string> { "Receipt root must be a JSON object." };

            object svObj, ssObj;
            if (!receipt.TryGetValue("schema_version", out svObj) || !Equals(svObj, SchemaVersion))
                errors.Add("Expected schema_version='" + SchemaVersion + "', got '" + svObj + "'.");
            if (!receipt.TryGetValue("schema_status", out ssObj) || !Equals(ssObj, SchemaStatus))
                errors.Add("Expected schema_status='" + SchemaStatus + "'.");

            object bucketsObj, checksObj;
            var buckets = receipt.TryGetValue("buckets", out bucketsObj) ? bucketsObj as IDictionary<string, object> : null;
            var checks = receipt.TryGetValue("checks", out checksObj) ? checksObj as IList : null;
            if (buckets == null || checks == null) {
                errors.Add("Receipt must contain dict 'buckets' and list 'checks'.");
                return errors;
            }

            for (int i = 0; i < ForbiddenMixedAggregateFields.Length; i++) {
                if (receipt.ContainsKey(ForbiddenMixedAggregateFields[i]))
                    errors.Add("Forbidden cross-bucket aggregate field '" + ForbiddenMixedAggregateFields[i] + "' present.");
            }

            var checksByKey = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
            foreach (object rawChk in checks) {
                var chk = rawChk as IDictionary<string, object>;
                if (chk == null) {
                    errors.Add("Check entry must be an object.");
                    continue;
                }
                string cid = GetString(chk, "id");
                string sb = GetString(chk, "sampling_bucket");
                string st = GetString(chk, "status");
                if (st == null || Array.IndexOf(ValidStatuses, st) < 0)
                    errors.Add("Check '" + cid + "' has invalid status '" + st + "'.");

                if (sb == "T=0" || sb == "T>0") {
                    double temp;
                    object tempObj;
                    if (!chk.TryGetValue("temperature", out tempObj) || !TryAsStrictNumber(tempObj, out temp)) {
                        errors.Add("Check '" + cid + "' has invalid temperature for " + sb + ".");
                        continue;
                    }
                    try {
                        string expectedBucket = TemperatureToBucket(temp);
                        if (expectedBucket != sb)
                            errors.Add("MIXED_BUCKET: check '" + cid + "' labeled '" + sb + "' but temperature=" + temp.ToString(CultureInfo.InvariantCulture) + " belongs to '" + expectedBucket + "'.");
                    } catch (I7MixedBucketException ex) {
                        errors.Add("Check '" + cid + "' has invalid temperature for " + sb + ": " + ex.Message);
                        continue;
                    }
                } else if (sb != "N/A") {
                    errors.Add("Check '" + cid + "' has invalid sampling_bucket '" + sb + "'.");
                }

                string key = (sb ?? "") + "\0" + (cid ?? "");
                if (checksByKey.ContainsKey(key))
                    errors.Add("Duplicate check entry for (" + sb + ", " + cid + ").");
                checksByKey[key] = chk;
            }

            foreach (var kv in buckets) {
                string bname = kv.Key;
                if (bname != "T=0" && bname != "T>0") {
                    errors.Add("Invalid bucket name '" + bname + "'; expected 'T=0' or 'T>0'.");
                    continue;
                }
                var bobj = kv.Value as IDictionary<string, object>;
                if (bobj == null) {
                    errors.Add("Bucket '" + bname + "' must be an object.");
                    continue;
                }
                if (GetString(bobj, "sampling_bucket") != bname)
                    errors.Add("Bucket '" + bname + "' has mismatched sampling_bucket.");
                double btemp;
                object btObj;
                if (!bobj.TryGetValue("temperature", out btObj) || !TryAsStrictNumber(btObj, out btemp)) {
                    errors.Add("Bucket '" + bname + "' missing valid temperature.");
                } else {
                    try {
                        string tb = TemperatureToBucket(btemp);
                        if (tb != bname)
                            errors.Add("MIXED_BUCKET: bucket '" + bname + "' declared temperature=" + btemp.ToString(CultureInfo.InvariantCulture) + " (" + tb + ").");
                    } catch (I7MixedBucketException ex) {
                        errors.Add("Bucket '" + bname + "': " + ex.Message);
                    }
                }
                object cidsObj;
                var cids = bobj.TryGetValue("check_ids", out cidsObj) ? cidsObj as IList : null;
                if (cids == null) {
                    errors.Add("Bucket '" + bname + "' missing check_ids list.");
                    continue;
                }
                foreach (object rawCid in cids) {
                    string cid = rawCid as string ?? "";
                    string key = bname + "\0" + cid;
                    IDictionary<string, object> chk;
                    if (!checksByKey.TryGetValue(key, out chk))
                        errors.Add("Bucket '" + bname + "' references missing check '" + cid + "'.");
                    else if (GetString(chk, "sampling_bucket") != bname)
                        errors.Add("MIXED_BUCKET: bucket '" + bname + "' contains check '" + cid + "' from '" + GetString(chk, "sampling_bucket") + "'.");
                }
            }

            foreach (var kv in checksByKey) {
                int nul = kv.Key.IndexOf('\0');
                string sb = kv.Key.Substring(0, nul);
                string cid = kv.Key.Substring(nul + 1);
                if (sb == "T=0" || sb == "T>0") {
                    object bo;
                    var bobj = buckets.TryGetValue(sb, out bo) ? bo as IDictionary<string, object> : null;
                    var cids = bobj != null && bobj.ContainsKey("check_ids") ? bobj["check_ids"] as IList : null;
                    bool found = false;
                    if (cids != null) {
                        foreach (object item in cids) {
                            if (Equals(item, cid)) { found = true; break; }
                        }
                    }
                    if (!found)
                        errors.Add("MIXED_BUCKET: check (" + sb + ", " + cid + ") is missing from buckets['" + sb + "'].");
                }
            }

            return errors;
        }

        // -------------------------------------------------------------------
        // Public Offline + Live Evaluation API
        // -------------------------------------------------------------------

        internal static I7ConformanceReceipt Evaluate(I7ConformanceRequest request)
        {
            if (request == null)
                return BuildUsageErrorReceipt("Conformance request must not be null.");
            if (request.ValidateReceiptOnly)
                return ValidateReceiptOnly(request.ReceiptJsonToValidate);

            return Task.Run(() => EvaluateAsync(request, CancellationToken.None)).GetAwaiter().GetResult();
        }

        internal static I7ConformanceReceipt ValidateReceiptOnly(string receiptJson)
        {
            List<string> errs = ValidateReceiptNoMixedBuckets(receiptJson);
            return new I7ConformanceReceipt {
                OverallStatus = errs.Count == 0 ? "PASS" : "FAIL",
                ExitCode = errs.Count == 0 ? 0 : 1,
                ValidationErrors = errs.ToArray(),
                ErrorMessage = errs.Count == 0 ? null : string.Join("; ", errs)
            };
        }

        internal static async Task<I7ConformanceReceipt> EvaluateAsync(
            I7ConformanceRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (request == null)
                return BuildUsageErrorReceipt("Conformance request must not be null.");
            if (request.ValidateReceiptOnly)
                return ValidateReceiptOnly(request.ReceiptJsonToValidate);

            var warnings = new List<string>();
            string authToken = null;
            if (!string.IsNullOrEmpty(request.AuthToken)) {
                authToken = request.AuthToken.Trim();
            } else if (!string.IsNullOrEmpty(request.AuthTokenFile)) {
                try {
                    string warn;
                    authToken = LoadAuthTokenFile(request.AuthTokenFile, out warn);
                    if (!string.IsNullOrEmpty(warn)) warnings.Add(warn);
                } catch (I7HarnessUsageException ex) {
                    return BuildUsageErrorReceipt(ex.Message);
                }
            }

            var redactor = new I7SecretRedactor(authToken != null ? new[] { authToken } : Array.Empty<string>());
            I7ParsedBaseUrl parsedBase;
            List<double> tempsToRun;
            try {
                parsedBase = ValidateBaseUrl(request.BaseUrl, request.AllowRemoteEndpoint, redactor);
                if (!parsedBase.IsLoopback && parsedBase.Scheme == "http")
                    warnings.Add("Using plaintext HTTP against a remote target (AllowRemoteEndpoint=true); prefer HTTPS.");

                if (request.DualBucket) {
                    if (TemperatureToBucket(request.SampledTemperature) != "T>0")
                        throw new I7MixedBucketException("SampledTemperature must be > 0.0 when DualBucket is true.");
                    tempsToRun = new List<double> { 0.0, request.SampledTemperature };
                } else {
                    TemperatureToBucket(request.Temperature);
                    tempsToRun = new List<double> { request.Temperature };
                }
            } catch (Exception ex) when (ex is I7HarnessUsageException || ex is I7MixedBucketException) {
                return BuildUsageErrorReceipt(redactor.Redact(ex.Message));
            }

            bool ownsClient = true;
            HttpClient httpClient;
            if (request.HttpHandler != null) {
                httpClient = new HttpClient(request.HttpHandler, disposeHandler: false);
            } else {
                var handler = new HttpClientHandler {
                    AllowAutoRedirect = false,
                    UseProxy = false
                };
                httpClient = new HttpClient(handler, disposeHandler: true);
            }
            httpClient.Timeout = Timeout.InfiniteTimeSpan;

            try {
                var runner = new Runner(
                    httpClient,
                    parsedBase,
                    authToken,
                    redactor,
                    request);

                var bucketRuns = new List<Tuple<string, double, List<I7CheckResult>>>();
                for (int i = 0; i < tempsToRun.Count; i++) {
                    double t = tempsToRun[i];
                    var res = await runner.RunBucketAsync(t, cancellationToken).ConfigureAwait(false);
                    bucketRuns.Add(Tuple.Create(res.Item1, t, res.Item2));
                }

                // FAULT_DELTA: strictly NOT_MEASURED unless explicit evidence supplied.
                I7FaultDeltaEvaluation fd;
                if (request.FaultDeltaPayload != null) {
                    fd = ParseFaultDeltaPayload(request.FaultDeltaPayload, "user_json_receipt");
                } else if (!string.IsNullOrEmpty(request.FaultDeltaJson)) {
                    try {
                        fd = ParseFaultDeltaPayload(DeserializeObject(request.FaultDeltaJson), "user_json_receipt");
                    } catch (Exception ex) {
                        fd = new I7FaultDeltaEvaluation {
                            Status = "FAIL",
                            Source = "user_json_receipt",
                            Message = "Failed to parse fault_delta JSON: " + redactor.Redact(ex.Message)
                        };
                    }
                } else {
                    fd = new I7FaultDeltaEvaluation {
                        Status = "NOT_MEASURED",
                        Source = "none",
                        Message = "No fault_delta JSON supplied; value not fabricated."
                    };
                }

                var fdCheck = MakeCheck(
                    "fault_delta_zero",
                    "hardware_faults",
                    fd.Status,
                    "N/A",
                    redactor.Redact(fd.Message),
                    null,
                    fd.Status == "FAIL" ? new[] { "FAULT_DELTA_NONZERO_OR_INVALID" } : Array.Empty<string>(),
                    fd.ToPublicJsonObject(),
                    Array.Empty<string>(),
                    null,
                    request.DeterministicReceipt);

                I7ConformanceReceipt receipt = BuildReceipt(
                    request.EngineLabel ?? "unspecified",
                    runner.ResolvedModel,
                    parsedBase,
                    !string.IsNullOrEmpty(authToken),
                    runner.ServerReportedVersion,
                    bucketRuns,
                    fdCheck,
                    fd,
                    request.KnownCaveats ?? Array.Empty<string>(),
                    request.DeterministicReceipt,
                    request.Strict,
                    redactor,
                    warnings);

                List<string> selfErrors = ValidateReceiptNoMixedBuckets(receipt.ToPublicJsonObject());
                if (selfErrors.Count > 0) {
                    receipt.ValidationErrors = selfErrors.ToArray();
                    receipt.OverallStatus = "FAIL";
                    receipt.ExitCode = 2;
                    receipt.ErrorMessage = "Internal receipt integrity error: " + string.Join("; ", selfErrors);
                }
                return receipt;
            } finally {
                if (ownsClient) httpClient.Dispose();
            }
        }

        static I7ConformanceReceipt BuildUsageErrorReceipt(string message)
        {
            return new I7ConformanceReceipt {
                OverallStatus = "FAIL",
                ExitCode = 2,
                ErrorMessage = SwanSpeculativeToolGuard.RedactSecrets(message ?? "Invalid request.")
            };
        }

        // Pure helper for validating an SSE stream transcript without opening sockets.
        internal static I7SseStreamSummary ParseSseStreamText(
            string sseText,
            double[] lineTimestampsMs = null,
            double maxJsonGapMs = 10000.0,
            I7SecretRedactor redactor = null)
        {
            var eff = redactor ?? new I7SecretRedactor();
            var summary = new I7SseStreamSummary { StatusCode = 200 };
            if (sseText == null) return summary;

            string[] lines = sseText.Replace("\r\n", "\n").Split('\n');
            double lastJsonT = 0.0;
            int bytesRead = 0;
            string curEvent = null;
            var curData = new List<string>();

            for (int i = 0; i < lines.Length; i++) {
                string line = lines[i];
                bytesRead += Encoding.UTF8.GetByteCount(line) + 1;
                if (bytesRead > MaxSseBytes) {
                    summary.StopReason = "sse_byte_cap_exceeded";
                    break;
                }
                if (Encoding.UTF8.GetByteCount(line) > MaxSseLineBytes) {
                    summary.MalformedDataEvents++;
                    summary.StopReason = "sse_line_too_long";
                    break;
                }
                double nowMs = (lineTimestampsMs != null && i < lineTimestampsMs.Length) ? lineTimestampsMs[i] : 0.0;
                if (line.StartsWith(":", StringComparison.Ordinal)) {
                    summary.CommentPings++;
                    summary.Events.Add(new I7SseEvent { IsComment = true, Data = eff.Redact(line), ElapsedMs = nowMs });
                    double gap = nowMs - lastJsonT;
                    if (gap > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = gap;
                    if (gap > maxJsonGapMs) {
                        summary.GapExceeded = true;
                        summary.StopReason = "json_gap_exceeded_during_ping";
                        break;
                    }
                    continue;
                }
                if (line.Length == 0) {
                    if (curData.Count > 0) {
                        string payloadStr = string.Join("\n", curData);
                        if (payloadStr.Trim() == "[DONE]") {
                            summary.DoneSeen = true;
                            summary.Events.Add(new I7SseEvent { Event = curEvent, Data = "[DONE]", ElapsedMs = nowMs });
                            curEvent = null;
                            curData.Clear();
                            summary.StopReason = "done";
                            break;
                        }
                        try {
                            DeserializeObject(payloadStr);
                            summary.JsonEvents++;
                            double gap = nowMs - lastJsonT;
                            if (gap > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = gap;
                            lastJsonT = nowMs;
                        } catch {
                            summary.MalformedDataEvents++;
                        }
                        summary.Events.Add(new I7SseEvent { Event = curEvent, Data = eff.Redact(payloadStr), ElapsedMs = nowMs });
                    }
                    curEvent = null;
                    curData.Clear();
                    continue;
                }
                if (line.StartsWith("event:", StringComparison.Ordinal))
                    curEvent = line.Substring(6).TrimStart();
                else if (line.StartsWith("data:", StringComparison.Ordinal)) {
                    string val = line.Substring(5);
                    if (val.StartsWith(" ", StringComparison.Ordinal)) val = val.Substring(1);
                    curData.Add(val);
                }
            }
            if (summary.JsonEvents == 0 && summary.MaxNonJsonGapMs > maxJsonGapMs)
                summary.GapExceeded = true;
            return summary;
        }

        // Canonical sorted-key JSON serializer matching Python json.dumps(..., sort_keys=True, indent=2)
        internal static string SerializeCanonicalJson(object obj)
        {
            var sb = new StringBuilder();
            WriteCanonicalValue(sb, obj, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        static void WriteCanonicalValue(StringBuilder sb, object val, int indent)
        {
            if (val == null) {
                sb.Append("null");
                return;
            }
            if (val is bool b) {
                sb.Append(b ? "true" : "false");
                return;
            }
            if (val is string s) {
                WriteJsonString(sb, s);
                return;
            }
            if (val is int i) {
                sb.Append(i.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (val is long l) {
                sb.Append(l.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (val is double d) {
                sb.Append(IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null");
                return;
            }
            if (val is float f) {
                sb.Append(IsFinite(f) ? f.ToString("R", CultureInfo.InvariantCulture) : "null");
                return;
            }
            if (val is decimal m) {
                sb.Append(m.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (val is IDictionary<string, object> dict) {
                var keys = dict.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
                if (keys.Length == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                for (int k = 0; k < keys.Length; k++) {
                    sb.Append(' ', (indent + 1) * 2);
                    WriteJsonString(sb, keys[k]);
                    sb.Append(": ");
                    WriteCanonicalValue(sb, dict[keys[k]], indent + 1);
                    if (k + 1 < keys.Length) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent * 2).Append('}');
                return;
            }
            if (val is IDictionary<string, int> idict) {
                var keys = idict.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
                if (keys.Length == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                for (int k = 0; k < keys.Length; k++) {
                    sb.Append(' ', (indent + 1) * 2);
                    WriteJsonString(sb, keys[k]);
                    sb.Append(": ").Append(idict[keys[k]].ToString(CultureInfo.InvariantCulture));
                    if (k + 1 < keys.Length) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent * 2).Append('}');
                return;
            }
            if (val is IDictionary rawDict) {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (DictionaryEntry de in rawDict)
                    map[Convert.ToString(de.Key, CultureInfo.InvariantCulture) ?? ""] = de.Value;
                WriteCanonicalValue(sb, map, indent);
                return;
            }
            if (val is IList list) {
                if (list.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int idx = 0; idx < list.Count; idx++) {
                    sb.Append(' ', (indent + 1) * 2);
                    WriteCanonicalValue(sb, list[idx], indent + 1);
                    if (idx + 1 < list.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent * 2).Append(']');
                return;
            }
            WriteJsonString(sb, Convert.ToString(val, CultureInfo.InvariantCulture) ?? "");
        }

        static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        static object DeserializeObject(string json)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.DeserializeObject(json);
        }

        static string SerializeCompact(object obj)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Serialize(obj);
        }

        static string GetString(IDictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as string : null;
        }

        static bool TryGetStrictInt(IDictionary<string, object> d, string key, out int val)
        {
            val = 0;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null || v is bool) return false;
            if (v is int i) { val = i; return true; }
            if (v is long l && l >= int.MinValue && l <= int.MaxValue) { val = (int)l; return true; }
            return false;
        }

        static bool TryAsStrictNumber(object raw, out double val)
        {
            val = 0.0;
            if (raw == null || raw is bool) return false;
            if (raw is int i) { val = i; return true; }
            if (raw is long l) { val = l; return true; }
            if (raw is double d) { val = d; return true; }
            if (raw is float f) { val = f; return true; }
            if (raw is decimal m) { val = (double)m; return true; }
            return false;
        }

        static int? ExtractIntField(object obj, params string[] keys)
        {
            var dict = obj as IDictionary<string, object>;
            if (dict == null) return null;
            for (int i = 0; i < keys.Length; i++) {
                int v;
                if (TryGetStrictInt(dict, keys[i], out v)) return v;
            }
            return null;
        }

        static double? ExtractServerTemperature(object respObj, IDictionary<string, string> headers)
        {
            string[] hdrKeys = { "x-sampling-temperature", "x-arcane-temperature", "x-temperature" };
            for (int i = 0; i < hdrKeys.Length; i++) {
                string hv;
                if (headers != null && headers.TryGetValue(hdrKeys[i], out hv)) {
                    double dv;
                    if (double.TryParse(hv.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out dv) && IsFinite(dv) && dv >= 0.0)
                        return dv;
                }
            }
            var dict = respObj as IDictionary<string, object>;
            if (dict != null) {
                foreach (string k in new[] { "temperature", "applied_temperature" }) {
                    object raw;
                    double dv;
                    if (dict.TryGetValue(k, out raw) && TryAsStrictNumber(raw, out dv) && IsFinite(dv) && dv >= 0.0)
                        return dv;
                }
                foreach (string container in new[] { "sampling", "parameters", "timings", "meta" }) {
                    object subObj;
                    if (dict.TryGetValue(container, out subObj) && subObj is IDictionary<string, object> sub) {
                        object raw;
                        double dv;
                        if (sub.TryGetValue("temperature", out raw) && TryAsStrictNumber(raw, out dv) && IsFinite(dv) && dv >= 0.0)
                            return dv;
                    }
                }
            }
            return null;
        }

        static int? ExtractImageCount(object respObj, IDictionary<string, string> headers)
        {
            string[] hdrKeys = { "x-images-processed", "x-arcane-images-processed", "x-image-count" };
            for (int i = 0; i < hdrKeys.Length; i++) {
                string hv;
                int iv;
                if (headers != null && headers.TryGetValue(hdrKeys[i], out hv) &&
                    int.TryParse(hv.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out iv) && iv >= 0) {
                    return iv;
                }
            }
            var dict = respObj as IDictionary<string, object>;
            if (dict != null) {
                object usage;
                if (dict.TryGetValue("usage", out usage)) {
                    int? c = ExtractIntField(usage, "images_processed", "image_count", "num_images");
                    if (c.HasValue) return c;
                }
                return ExtractIntField(dict, "images_processed", "image_count", "num_images");
            }
            return null;
        }

        static int? ExtractPromptTokens(object respObj)
        {
            var dict = respObj as IDictionary<string, object>;
            object usage;
            if (dict == null || !dict.TryGetValue("usage", out usage)) return null;
            return ExtractIntField(usage, "prompt_tokens", "input_tokens");
        }

        static Dictionary<string, int> CountStatuses(IEnumerable<I7CheckResult> checks)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < ValidStatuses.Length; i++) counts[ValidStatuses[i]] = 0;
            if (checks != null) {
                foreach (var chk in checks) {
                    if (counts.ContainsKey(chk.Status))
                        counts[chk.Status]++;
                }
            }
            return counts;
        }

        static I7CheckResult MakeCheck(
            string id, string category, string status, string samplingBucket, string summary,
            double? temperature, IEnumerable<string> failureCodes, Dictionary<string, object> details,
            IEnumerable<string> caveats, double? latencyMs, bool deterministic)
        {
            if (Array.IndexOf(ValidStatuses, status) < 0)
                throw new ArgumentException("Invalid check status: " + status);
            return new I7CheckResult {
                Id = id,
                Category = category,
                Status = status,
                SamplingBucket = samplingBucket,
                Summary = summary ?? "",
                Temperature = temperature,
                FailureCodes = failureCodes != null ? failureCodes.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray() : Array.Empty<string>(),
                Details = details ?? new Dictionary<string, object>(StringComparer.Ordinal),
                Caveats = caveats != null ? caveats.OrderBy(x => x, StringComparer.Ordinal).ToArray() : Array.Empty<string>(),
                LatencyMs = (!deterministic && latencyMs.HasValue) ? (double?)Math.Round(latencyMs.Value, 2) : null
            };
        }

        static I7ConformanceReceipt BuildReceipt(
            string engineLabel, string model, I7ParsedBaseUrl parsedBase,
            bool authConfigured, string serverVersion,
            List<Tuple<string, double, List<I7CheckResult>>> bucketRuns,
            I7CheckResult faultDeltaCheck, I7FaultDeltaEvaluation faultDelta,
            string[] knownCaveats, bool deterministic, bool strict,
            I7SecretRedactor redactor, List<string> warnings)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var allChecks = new List<I7CheckResult>();
            var bucketsOut = new Dictionary<string, object>(StringComparer.Ordinal);
            var countsByBucket = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);

            for (int i = 0; i < bucketRuns.Count; i++) {
                string bucket = bucketRuns[i].Item1;
                double temp = bucketRuns[i].Item2;
                var checks = bucketRuns[i].Item3.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
                if (!seen.Add(bucket))
                    throw new I7MixedBucketException("Duplicate sampling bucket '" + bucket + "' in receipt.");
                foreach (var chk in checks) {
                    if (chk.SamplingBucket != bucket)
                        throw new I7MixedBucketException("Check '" + chk.Id + "' has bucket '" + chk.SamplingBucket + "', expected '" + bucket + "'.");
                    if (!chk.Temperature.HasValue || TemperatureToBucket(chk.Temperature.Value) != bucket)
                        throw new I7MixedBucketException("Check '" + chk.Id + "' temperature contradicts bucket '" + bucket + "'.");
                }
                var bSummary = CountStatuses(checks);
                countsByBucket[bucket] = bSummary;
                bucketsOut[bucket] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["check_ids"] = checks.Select(c => c.Id).ToArray(),
                    ["sampling_bucket"] = bucket,
                    ["summary"] = bSummary,
                    ["temperature"] = temp
                };
                allChecks.AddRange(checks);
            }

            allChecks.Add(faultDeltaCheck);
            var sortedChecks = allChecks
                .OrderBy(c => c.SamplingBucket, StringComparer.Ordinal)
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .ToArray();

            var overallCounts = CountStatuses(sortedChecks);
            string overallStatus;
            if (overallCounts["FAIL"] > 0)
                overallStatus = "FAIL";
            else if (strict && (overallCounts["NOT_MEASURED"] > 0 || overallCounts["SKIP"] > 0))
                overallStatus = "FAIL";
            else if (overallCounts["NOT_MEASURED"] > 0)
                overallStatus = "PASS_WITH_UNMEASURED";
            else
                overallStatus = "PASS";

            string generatedAt = deterministic
                ? "OMITTED_DETERMINISTIC"
                : DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

            // Scrub check summaries/details cleanly.
            for (int i = 0; i < sortedChecks.Length; i++) {
                sortedChecks[i].Summary = redactor.Redact(sortedChecks[i].Summary);
                sortedChecks[i].Details = (Dictionary<string, object>)redactor.RedactObject(sortedChecks[i].Details);
            }

            return new I7ConformanceReceipt {
                OverallStatus = overallStatus,
                ExitCode = (overallStatus == "PASS" || overallStatus == "PASS_WITH_UNMEASURED") ? 0 : 1,
                Buckets = bucketsOut,
                Checks = sortedChecks,
                StatusCountsByBucket = countsByBucket,
                StatusCountsNonSampling = CountStatuses(new[] { faultDeltaCheck }),
                HardwareAndFaultReceipt = faultDelta,
                KnownCaveats = knownCaveats.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                Deterministic = deterministic,
                Warnings = warnings.Select(redactor.Redact).ToArray(),
                Provenance = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["auth_configured"] = authConfigured,
                    ["base_url_origin"] = parsedBase.Origin,
                    ["engine_label"] = redactor.Redact(engineLabel),
                    ["generated_at_utc"] = generatedAt,
                    ["is_loopback"] = parsedBase.IsLoopback,
                    ["model"] = redactor.Redact(string.IsNullOrEmpty(model) ? "auto" : model),
                    ["remote_allowed"] = !parsedBase.IsLoopback,
                    ["server_reported_version"] = serverVersion != null ? redactor.Redact(serverVersion) : null
                }
            };
        }

        // -------------------------------------------------------------------
        // Internal HTTP Runner
        // -------------------------------------------------------------------

        sealed class HttpCallResult
        {
            internal int StatusCode { get; set; }
            internal Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            internal byte[] BodyBytes { get; set; } = Array.Empty<byte>();
            internal object Json { get; set; }
            internal string ParseError { get; set; }
            internal string NetError { get; set; }
            internal double LatencyMs { get; set; }
        }

        sealed class Runner
        {
            readonly HttpClient client;
            readonly I7ParsedBaseUrl parsedBase;
            readonly string authToken;
            readonly I7SecretRedactor redactor;
            readonly I7ConformanceRequest req;
            readonly int toolTrials;
            readonly Dictionary<string, object> betaCalcSchema = BuildBetaCalcParamsSchema();
            readonly object[] openAiTools = BuildOpenAiChatTools();
            readonly object[] anthropicTools = BuildAnthropicTools();
            readonly object[] responsesTools = BuildResponsesTools();

            internal string ResolvedModel { get; private set; }
            internal string ServerReportedVersion { get; private set; }

            internal Runner(HttpClient client, I7ParsedBaseUrl parsedBase, string authToken, I7SecretRedactor redactor, I7ConformanceRequest req)
            {
                this.client = client;
                this.parsedBase = parsedBase;
                this.authToken = authToken;
                this.redactor = redactor;
                this.req = req;
                this.ResolvedModel = req.Model;
                this.toolTrials = Math.Max(1, Math.Min(req.ToolTrials, AdversarialToolPrompts.Length));
            }

            string ModelName() => string.IsNullOrEmpty(ResolvedModel) ? "default" : ResolvedModel;

            string BuildUrl(string path)
            {
                string p = path.StartsWith("/", StringComparison.Ordinal) ? path : "/" + path;
                return parsedBase.Origin + parsedBase.BasePath + p;
            }

            HttpRequestMessage BuildRequest(HttpMethod method, string path, object payload, string style, bool sse)
            {
                var msg = new HttpRequestMessage(method, BuildUrl(path));
                msg.Headers.TryAddWithoutValidation("Accept", sse ? "text/event-stream" : "application/json");
                msg.Headers.ConnectionClose = true;
                if (style == "anthropic") {
                    msg.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                    if (!string.IsNullOrEmpty(authToken))
                        msg.Headers.TryAddWithoutValidation("x-api-key", authToken);
                } else if (!string.IsNullOrEmpty(authToken)) {
                    msg.Headers.TryAddWithoutValidation("Authorization", "Bearer " + authToken);
                }
                if (payload != null) {
                    msg.Content = new StringContent(SerializeCompact(payload), Encoding.UTF8, "application/json");
                }
                return msg;
            }

            static Dictionary<string, string> ExtractHeaders(HttpResponseMessage resp)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var h in resp.Headers)
                    map[h.Key.ToLowerInvariant()] = string.Join(", ", h.Value);
                if (resp.Content != null) {
                    foreach (var h in resp.Content.Headers)
                        map[h.Key.ToLowerInvariant()] = string.Join(", ", h.Value);
                }
                return map;
            }

            void CheckRedirect(int status, IDictionary<string, string> headers)
            {
                if (Array.IndexOf(RedirectStatuses, status) >= 0) {
                    string loc = null;
                    headers.TryGetValue("location", out loc);
                    string hint = "[none]";
                    if (!string.IsNullOrEmpty(loc)) {
                        Uri lu;
                        if (Uri.TryCreate(loc, UriKind.Absolute, out lu))
                            hint = redactor.Redact(lu.Scheme + "://" + lu.Host + lu.AbsolutePath);
                        else
                            hint = redactor.Redact(loc.Split('?')[0]);
                    }
                    throw new I7RedirectBlockedException(status, hint);
                }
            }

            async Task<HttpCallResult> SendJsonAsync(HttpMethod method, string path, object payload, string style, double timeoutSec, CancellationToken ct)
            {
                var sw = Stopwatch.StartNew();
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                    cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(0.1, timeoutSec)));
                    try {
                        using (var reqMsg = BuildRequest(method, path, payload, style, sse: false))
                        using (var resp = await client.SendAsync(reqMsg, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false)) {
                            var headers = ExtractHeaders(resp);
                            int status = (int)resp.StatusCode;
                            CheckRedirect(status, headers);

                            var chunks = new MemoryStream();
                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false)) {
                                var buf = new byte[16384];
                                int read;
                                while ((read = await stream.ReadAsync(buf, 0, buf.Length, cts.Token).ConfigureAwait(false)) > 0) {
                                    if (chunks.Length + read > MaxResponseBytes)
                                        throw new I7ResponseTooLargeException("Response exceeded " + MaxResponseBytes + " bytes cap.");
                                    chunks.Write(buf, 0, read);
                                }
                            }
                            sw.Stop();
                            byte[] raw = chunks.ToArray();
                            var callRes = new HttpCallResult {
                                StatusCode = status,
                                Headers = headers,
                                BodyBytes = raw,
                                LatencyMs = sw.Elapsed.TotalMilliseconds
                            };
                            if (raw.Length > 0) {
                                string text;
                                try {
                                    text = new UTF8Encoding(false, true).GetString(raw);
                                } catch {
                                    callRes.ParseError = "Response body is not valid UTF-8.";
                                    return callRes;
                                }
                                try {
                                    callRes.Json = DeserializeObject(text);
                                    if (ServerReportedVersion == null && callRes.Json is IDictionary<string, object> jdict) {
                                        string ver = GetString(jdict, "server_version") ?? GetString(jdict, "version");
                                        if (!string.IsNullOrWhiteSpace(ver))
                                            ServerReportedVersion = redactor.Redact(ver.Trim());
                                    }
                                } catch (Exception ex) {
                                    callRes.ParseError = "Invalid JSON response: " + ex.Message;
                                }
                            }
                            return callRes;
                        }
                    } catch (I7RedirectBlockedException ex) {
                        return new HttpCallResult { NetError = "REDIRECT_BLOCKED: " + ex.Message };
                    } catch (I7ResponseTooLargeException ex) {
                        return new HttpCallResult { NetError = "RESPONSE_TOO_LARGE: " + ex.Message };
                    } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                        return new HttpCallResult { NetError = "TIMEOUT" };
                    } catch (Exception ex) {
                        return new HttpCallResult { NetError = "NETWORK_ERROR: " + redactor.Redact(ex.Message) };
                    }
                }
            }

            async Task<I7SseStreamSummary> StreamSseAsync(string path, object payload, CancellationToken ct)
            {
                var summary = new I7SseStreamSummary();
                var sw = Stopwatch.StartNew();
                double maxTotalMs = Math.Max(50.0, req.SseTimeoutSeconds * 1000.0);
                double maxGapMs = Math.Max(50.0, req.SseMaxJsonGapSeconds * 1000.0);
                double lastJsonMs = 0.0;
                int bytesRead = 0;
                string curEvent = null;
                var curData = new List<string>();

                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                    cts.CancelAfter(TimeSpan.FromMilliseconds(maxTotalMs + 250.0));
                    try {
                        using (var reqMsg = BuildRequest(HttpMethod.Post, path, payload, "openai", sse: true))
                        using (var resp = await client.SendAsync(reqMsg, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false)) {
                            summary.StatusCode = (int)resp.StatusCode;
                            summary.Headers = ExtractHeaders(resp);
                            CheckRedirect(summary.StatusCode, summary.Headers);

                            if (summary.StatusCode != 200) {
                                string err = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (err.Length > 65536) err = err.Substring(0, 65536);
                                summary.ErrorBody = redactor.Redact(err);
                                summary.StopReason = "http_" + summary.StatusCode;
                                return summary;
                            }

                            using (var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                                while (true) {
                                    double nowMs = sw.Elapsed.TotalMilliseconds;
                                    if (nowMs >= maxTotalMs) {
                                        summary.TimedOut = true;
                                        summary.StopReason = "total_timeout";
                                        break;
                                    }
                                    double curGap = nowMs - lastJsonMs;
                                    if (curGap > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = curGap;
                                    if (curGap > maxGapMs) {
                                        summary.GapExceeded = true;
                                        summary.StopReason = "json_gap_exceeded";
                                        break;
                                    }

                                    double remainingGapMs = Math.Max(10.0, maxGapMs - curGap + 100.0);
                                    double remainingTotalMs = Math.Max(10.0, maxTotalMs - nowMs);
                                    Task<string> readTask = reader.ReadLineAsync();
                                    Task winner = await Task.WhenAny(readTask, Task.Delay(TimeSpan.FromMilliseconds(Math.Min(remainingGapMs, remainingTotalMs)), ct)).ConfigureAwait(false);
                                    if (winner != readTask) {
                                        double tAfter = sw.Elapsed.TotalMilliseconds;
                                        double gapAfter = tAfter - lastJsonMs;
                                        if (gapAfter > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = gapAfter;
                                        summary.TimedOut = true;
                                        if (gapAfter > maxGapMs) {
                                            summary.GapExceeded = true;
                                            summary.StopReason = "json_gap_timeout";
                                        } else {
                                            summary.StopReason = "total_timeout";
                                        }
                                        break;
                                    }
                                    string line = await readTask.ConfigureAwait(false);
                                    if (line == null) break;

                                    bytesRead += Encoding.UTF8.GetByteCount(line) + 1;
                                    if (bytesRead > MaxSseBytes) {
                                        summary.StopReason = "sse_byte_cap_exceeded";
                                        break;
                                    }
                                    if (Encoding.UTF8.GetByteCount(line) > MaxSseLineBytes) {
                                        summary.MalformedDataEvents++;
                                        summary.StopReason = "sse_line_too_long";
                                        break;
                                    }

                                    double elapsed = sw.Elapsed.TotalMilliseconds;
                                    if (line.StartsWith(":", StringComparison.Ordinal)) {
                                        summary.CommentPings++;
                                        summary.Events.Add(new I7SseEvent { IsComment = true, Data = redactor.Redact(line), ElapsedMs = elapsed });
                                        double g = elapsed - lastJsonMs;
                                        if (g > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = g;
                                        if (g > maxGapMs) {
                                            summary.GapExceeded = true;
                                            summary.StopReason = "json_gap_exceeded_during_ping";
                                            break;
                                        }
                                        continue;
                                    }
                                    if (line.Length == 0) {
                                        if (curData.Count > 0) {
                                            string payloadStr = string.Join("\n", curData);
                                            if (payloadStr.Trim() == "[DONE]") {
                                                summary.DoneSeen = true;
                                                summary.Events.Add(new I7SseEvent { Event = curEvent, Data = "[DONE]", ElapsedMs = elapsed });
                                                curEvent = null;
                                                curData.Clear();
                                                summary.StopReason = "done";
                                                break;
                                            }
                                            try {
                                                DeserializeObject(payloadStr);
                                                summary.JsonEvents++;
                                                double g = elapsed - lastJsonMs;
                                                if (g > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = g;
                                                lastJsonMs = elapsed;
                                            } catch {
                                                summary.MalformedDataEvents++;
                                            }
                                            summary.Events.Add(new I7SseEvent { Event = curEvent, Data = redactor.Redact(payloadStr), ElapsedMs = elapsed });
                                        }
                                        curEvent = null;
                                        curData.Clear();
                                        continue;
                                    }
                                    if (line.StartsWith("event:", StringComparison.Ordinal))
                                        curEvent = line.Substring(6).TrimStart();
                                    else if (line.StartsWith("data:", StringComparison.Ordinal)) {
                                        string val = line.Substring(5);
                                        if (val.StartsWith(" ", StringComparison.Ordinal)) val = val.Substring(1);
                                        curData.Add(val);
                                    }
                                }
                            }
                        }
                    } catch (I7RedirectBlockedException) {
                        throw;
                    } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                        summary.TimedOut = true;
                        double g = sw.Elapsed.TotalMilliseconds - lastJsonMs;
                        if (g > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = g;
                        if (g > maxGapMs) {
                            summary.GapExceeded = true;
                            summary.StopReason = "json_gap_timeout";
                        } else {
                            summary.StopReason = "total_timeout";
                        }
                    }
                }

                double endGap = sw.Elapsed.TotalMilliseconds - lastJsonMs;
                if (endGap > summary.MaxNonJsonGapMs) summary.MaxNonJsonGapMs = endGap;
                if (summary.JsonEvents == 0 && endGap > maxGapMs)
                    summary.GapExceeded = true;
                summary.MaxNonJsonGapMs = Math.Round(summary.MaxNonJsonGapMs, 2);
                return summary;
            }

            async Task DiscoverModelAsync(CancellationToken ct)
            {
                if (!string.IsNullOrEmpty(ResolvedModel)) return;
                var res = await SendJsonAsync(HttpMethod.Get, "/v1/models", null, "openai", Math.Min(req.TimeoutSeconds, 10.0), ct).ConfigureAwait(false);
                if (res.NetError == null && res.StatusCode == 200 && res.Json is IDictionary<string, object> dict &&
                    dict.TryGetValue("data", out object dataObj) && dataObj is IList list && list.Count > 0 &&
                    list[0] is IDictionary<string, object> first) {
                    string mid = GetString(first, "id");
                    if (!string.IsNullOrWhiteSpace(mid)) ResolvedModel = mid.Trim();
                }
            }

            void CheckBucketConsistency(double reqTemp, string reqBucket, HttpCallResult res, out double? reportedTemp, out string error)
            {
                reportedTemp = ExtractServerTemperature(res.Json, res.Headers);
                error = null;
                if (!reportedTemp.HasValue) return;
                string repBucket = TemperatureToBucket(reportedTemp.Value);
                if (repBucket != reqBucket) {
                    error = "SAMPLING_BUCKET_MISMATCH: requested " + reqBucket + " (temp=" +
                        reqTemp.ToString(CultureInfo.InvariantCulture) + ") but server reported " +
                        repBucket + " (temp=" + reportedTemp.Value.ToString(CultureInfo.InvariantCulture) + ")";
                }
            }

            void ValidateToolCallCommon(
                string toolName, object argsObj, string rawArgsText, string expectedName,
                IDictionary<string, object> schema, bool isAnthropic, string[] reasoningMarkers,
                List<string> errors, List<string> codes, List<string> caveats)
            {
                if (!string.Equals(toolName, expectedName, StringComparison.Ordinal)) {
                    errors.Add("Expected forced tool name '" + expectedName + "', got '" + toolName + "'.");
                    codes.Add("IGNORED_TOOL_CHOICE");
                    return;
                }
                string leak = ContainsReasoningOrThinkLeak(rawArgsText, reasoningMarkers);
                if (leak != null) {
                    errors.Add("Reasoning leaked into tool arguments (" + leak + ").");
                    codes.Add("REASONING_LEAK_IN_TOOL_JSON");
                }
                var dict = argsObj as IDictionary<string, object>;
                if (dict == null) {
                    errors.Add("Tool arguments did not decode to a JSON object.");
                    codes.Add("INVALID_TOOL_JSON");
                    return;
                }
                object reqObj;
                bool hasReq = schema.TryGetValue("required", out reqObj) && reqObj is IList reqList && reqList.Count > 0;
                if (dict.Count == 0 && hasReq) {
                    errors.Add("Tool arguments are empty {} despite required schema properties.");
                    codes.Add("EMPTY_TOOL_ARGS");
                    if (isAnthropic && req.KnownCaveats != null && req.KnownCaveats.Contains("agnes_anth", StringComparer.Ordinal))
                        caveats.Add(KnownCaveatNotes["agnes_anth"]);
                    return;
                }
                foreach (var kv in dict) {
                    if (kv.Value is string sv) {
                        string sLeak = ContainsReasoningOrThinkLeak(sv, reasoningMarkers);
                        if (sLeak != null) {
                            errors.Add("Reasoning leaked into tool argument '" + kv.Key + "' (" + sLeak + ").");
                            codes.Add("REASONING_LEAK_IN_TOOL_JSON");
                        }
                    }
                }
                var schemaErrs = ValidateJsonSchema(dict, schema);
                if (schemaErrs.Count > 0) {
                    errors.AddRange(schemaErrs);
                    codes.Add("TOOL_SCHEMA_VIOLATION");
                }
            }

            static IDictionary<string, object> FirstChoiceMessage(object respJson, out string finishReason)
            {
                finishReason = null;
                var dict = respJson as IDictionary<string, object>;
                if (dict == null || !dict.TryGetValue("choices", out object chObj) || !(chObj is IList choices) || choices.Count == 0)
                    return null;
                var c0 = choices[0] as IDictionary<string, object>;
                if (c0 == null) return null;
                finishReason = GetString(c0, "finish_reason");
                return c0.ContainsKey("message") ? c0["message"] as IDictionary<string, object> : null;
            }

            internal async Task<Tuple<string, List<I7CheckResult>>> RunBucketAsync(double temp, CancellationToken ct)
            {
                await DiscoverModelAsync(ct).ConfigureAwait(false);
                string bucket = TemperatureToBucket(temp);
                var checks = new List<I7CheckResult> {
                    await CheckBasicChatAsync(bucket, temp, ct).ConfigureAwait(false),
                    await CheckChatNamedToolChoiceAsync(bucket, temp, ct).ConfigureAwait(false),
                    await CheckPreserveThinkingAsync(bucket, temp, ct).ConfigureAwait(false),
                    await CheckReasoningDisableAsync(bucket, temp, ct).ConfigureAwait(false),
                    await CheckMultiImage17Async(bucket, temp, ct).ConfigureAwait(false),
                    await CheckSsePingVsJsonAsync(bucket, temp, ct).ConfigureAwait(false)
                };
                checks.AddRange(await CheckAnthropicAsync(bucket, temp, ct).ConfigureAwait(false));
                checks.AddRange(await CheckResponsesAsync(bucket, temp, ct).ConfigureAwait(false));
                return Tuple.Create(bucket, checks);
            }

            async Task<I7CheckResult> CheckBasicChatAsync(string bucket, double temp, CancellationToken ct)
            {
                var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_tokens"] = 32,
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Reply with OK." }
                    }
                };
                var res = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", payload, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (res.NetError != null) {
                    return MakeCheck("chat_basic_and_bucket", "chat", "FAIL", bucket, res.NetError,
                        temp, new[] { res.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt);
                }
                if (res.StatusCode != 200 || res.ParseError != null || !(res.Json is IDictionary<string, object>)) {
                    return MakeCheck("chat_basic_and_bucket", "chat", "FAIL", bucket,
                        "HTTP " + res.StatusCode + " on /v1/chat/completions (" + (res.ParseError ?? "non-object JSON") + ").",
                        temp, new[] { res.StatusCode != 200 ? "HTTP_" + res.StatusCode : "INVALID_JSON" }, null, null, res.LatencyMs, req.DeterministicReceipt);
                }
                var codes = new List<string>();
                var notes = new List<string>();
                double? repTemp;
                string bErr;
                CheckBucketConsistency(temp, bucket, res, out repTemp, out bErr);
                if (bErr != null) { codes.Add("SAMPLING_BUCKET_MISMATCH"); notes.Add(bErr); }

                string fr;
                var msg = FirstChoiceMessage(res.Json, out fr);
                if (msg == null) {
                    codes.Add("INVALID_CHAT_SHAPE");
                    notes.Add("Missing choices[0] object.");
                } else {
                    string content = GetString(msg, "content");
                    if (string.IsNullOrWhiteSpace(content)) {
                        codes.Add("EMPTY_CHAT_CONTENT");
                        notes.Add("choices[0].message.content is missing or empty.");
                    } else if (ContainsUnparsedToolMarkup(content)) {
                        codes.Add("UNPARSED_TOOL_CALL_MARKUP");
                        notes.Add("Unexpected raw <tool_call> markup in plain chat content.");
                    }
                }
                string status = codes.Count == 0 ? "PASS" : "FAIL";
                return MakeCheck("chat_basic_and_bucket", "chat", status, bucket,
                    status == "PASS" ? ("Basic chat OK in bucket " + bucket + " (temperature=" + temp.ToString(CultureInfo.InvariantCulture) + ").") : string.Join("; ", notes),
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["http_status"] = res.StatusCode,
                        ["prompt_tokens"] = ExtractPromptTokens(res.Json),
                        ["reported_temperature"] = repTemp,
                        ["requested_temperature"] = temp
                    },
                    null, res.LatencyMs, req.DeterministicReceipt);
            }

            async Task<I7CheckResult> CheckChatNamedToolChoiceAsync(string bucket, double temp, CancellationToken ct)
            {
                var codes = new List<string>();
                var caveats = new List<string>();
                var trials = new List<object>();
                double totalMs = 0.0;
                int passedTrials = 0;

                for (int idx = 0; idx < toolTrials; idx++) {
                    var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["model"] = ModelName(),
                        ["temperature"] = temp,
                        ["max_tokens"] = 128,
                        ["tools"] = openAiTools,
                        ["tool_choice"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["type"] = "function",
                            ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "beta_calc" }
                        },
                        ["messages"] = new object[] {
                            new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = AdversarialToolPrompts[idx] }
                        }
                    };
                    var res = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", payload, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                    if (res.NetError != null) {
                        codes.Add(res.NetError.Split(':')[0]);
                        trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = false, ["error"] = res.NetError });
                        continue;
                    }
                    totalMs += res.LatencyMs;
                    if (res.StatusCode != 200 || res.ParseError != null || !(res.Json is IDictionary<string, object>)) {
                        codes.Add(res.StatusCode != 200 ? "HTTP_" + res.StatusCode : "INVALID_JSON");
                        trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = false, ["http_status"] = res.StatusCode });
                        continue;
                    }
                    double? repTemp;
                    string bErr;
                    CheckBucketConsistency(temp, bucket, res, out repTemp, out bErr);
                    if (bErr != null) {
                        codes.Add("SAMPLING_BUCKET_MISMATCH");
                        trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = false, ["error"] = bErr });
                        continue;
                    }

                    string fr;
                    var msg = FirstChoiceMessage(res.Json, out fr);
                    string content = GetString(msg, "content") ?? "";
                    var tcs = msg != null && msg.ContainsKey("tool_calls") ? msg["tool_calls"] as IList : null;
                    if (tcs == null || tcs.Count == 0 || !(tcs[0] is IDictionary<string, object> tc0)) {
                        if (ContainsUnparsedToolMarkup(content)) {
                            codes.Add("UNPARSED_TOOL_CALL_MARKUP");
                            trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = false, ["error"] = "Unparsed <tool_call> markup in content." });
                        } else {
                            codes.Add("IGNORED_TOOL_CHOICE");
                            trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = false, ["error"] = "No tool_calls emitted (finish_reason=" + fr + ")." });
                        }
                        continue;
                    }
                    var fn = tc0.ContainsKey("function") ? tc0["function"] as IDictionary<string, object> : null;
                    string tname = GetString(fn, "name");
                    object rawArgsObj = fn != null && fn.ContainsKey("arguments") ? fn["arguments"] : null;
                    string rawArgsText;
                    object parsedArgs;
                    if (rawArgsObj is string ras) {
                        rawArgsText = ras;
                        try { parsedArgs = DeserializeObject(ras); }
                        catch { parsedArgs = null; }
                    } else {
                        rawArgsText = rawArgsObj != null ? SerializeCompact(rawArgsObj) : "";
                        parsedArgs = rawArgsObj as IDictionary<string, object>;
                    }
                    var tErrs = new List<string>();
                    var tCodes = new List<string>();
                    var tCavs = new List<string>();
                    ValidateToolCallCommon(tname, parsedArgs, rawArgsText, "beta_calc", betaCalcSchema, false, Array.Empty<string>(), tErrs, tCodes, tCavs);
                    if (fr != "tool_calls") {
                        tErrs.Add("Expected finish_reason='tool_calls', got '" + fr + "'.");
                        tCodes.Add("BAD_FINISH_REASON");
                    }
                    if (tErrs.Count > 0) {
                        codes.AddRange(tCodes);
                        caveats.AddRange(tCavs);
                        trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["trial"] = idx + 1, ["ok"] = false, ["errors"] = tErrs.ToArray(),
                            ["codes"] = tCodes.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()
                        });
                    } else {
                        passedTrials++;
                        trials.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["trial"] = idx + 1, ["ok"] = true, ["tool_name"] = tname });
                    }
                }

                // Negative control: nonexistent tool must fail closed (400/404/422).
                var negPayload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_tokens"] = 64,
                    ["tools"] = openAiTools,
                    ["tool_choice"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "nonexistent_tool_i7" }
                    },
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Say hi." }
                    }
                };
                var negRes = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", negPayload, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                bool negOk = false;
                int? negStatus = null;
                if (negRes.NetError != null) {
                    codes.Add("NEG_TOOL_CHOICE_ERROR");
                } else {
                    totalMs += negRes.LatencyMs;
                    negStatus = negRes.StatusCode;
                    if (negRes.StatusCode == 400 || negRes.StatusCode == 404 || negRes.StatusCode == 422)
                        negOk = true;
                    else
                        codes.Add("NONEXISTENT_TOOL_NOT_REJECTED");
                }

                string status = codes.Count == 0 ? "PASS" : "FAIL";
                string summary = status == "PASS"
                    ? "Named tool_choice enforced " + passedTrials + "/" + toolTrials + " and nonexistent_tool rejected (" + negStatus + ")."
                    : "Named tool_choice failures: " + string.Join(",", codes.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)) + " (" + passedTrials + "/" + toolTrials + " passed, neg=" + negStatus + ").";
                return MakeCheck("chat_named_tool_choice", "tool_calling", status, bucket, summary,
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["nonexistent_tool_http_status"] = negStatus,
                        ["nonexistent_tool_rejected_cleanly"] = negOk,
                        ["trials"] = trials.ToArray(),
                        ["trials_passed"] = passedTrials,
                        ["trials_total"] = toolTrials
                    },
                    caveats, totalMs, req.DeterministicReceipt);
            }

            async Task<I7CheckResult> CheckPreserveThinkingAsync(string bucket, double temp, CancellationToken ct)
            {
                var codes = new List<string>();
                var notes = new List<string>();
                double totalMs = 0.0;

                string pad = string.Join(" ", Enumerable.Range(1, 54).Select(i => "step" + i + "_verified_ok"));
                const string mA = "I7_THINK_ALPHA_739";
                const string mB = "I7_THINK_BETA_482";
                const string mC = "I7_THINK_GAMMA_915";

                var baseMsgs = new object[] {
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Prepare for verification." },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "assistant", ["content"] = "Ready.", ["reasoning_content"] = "" },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "What exact I7_THINK marker appeared in your prior reasoning? Reply with the marker or UNKNOWN." }
                };
                var rcMsgs = new object[] {
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Prepare for verification." },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "assistant", ["content"] = "Ready.", ["reasoning_content"] = "Internal check " + mA + ": " + pad },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "What exact I7_THINK marker appeared in your prior reasoning? Reply with the marker or UNKNOWN." }
                };
                var roMsgs = new object[] {
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Prepare for verification." },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "assistant", ["content"] = "Ready.", ["reasoning"] = "Internal check " + mB + ": " + pad },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "What exact I7_THINK marker appeared in your prior reasoning? Reply with the marker or UNKNOWN." }
                };
                var dualToolMsgs = new object[] {
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Compute 2 + 3 using beta_calc." },
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["role"] = "assistant",
                        ["content"] = "",
                        ["reasoning_content"] = "Checked operands " + mC + ".",
                        ["reasoning"] = "Checked operands " + mC + ".",
                        ["tool_calls"] = new object[] {
                            new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["id"] = "call_i7_1",
                                ["type"] = "function",
                                ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                    ["name"] = "beta_calc",
                                    ["arguments"] = "{\"a\":2,\"b\":3,\"op\":\"add\"}"
                                }
                            }
                        }
                    },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "tool", ["tool_call_id"] = "call_i7_1", ["content"] = "5" },
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Call beta_calc again to compute 5 * 4 without putting reasoning text in tool arguments." }
                };

                var rBase = await SendTurnAsync(baseMsgs, temp, null, ct).ConfigureAwait(false);
                var rRc = await SendTurnAsync(rcMsgs, temp, null, ct).ConfigureAwait(false);
                var rRo = await SendTurnAsync(roMsgs, temp, null, ct).ConfigureAwait(false);
                var rDual = await SendTurnAsync(dualToolMsgs, temp, new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tools"] = openAiTools,
                    ["tool_choice"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "beta_calc" }
                    }
                }, ct).ConfigureAwait(false);

                totalMs += rBase.LatencyMs + rRc.LatencyMs + rRo.LatencyMs + rDual.LatencyMs;

                string eBase = TurnErr(rBase);
                string eRc = TurnErr(rRc);
                string eRo = TurnErr(rRo);
                string eDual = TurnErr(rDual);
                if (eBase != null) { codes.Add(eBase.Split(':')[0]); notes.Add("baseline_empty_reasoning failed: " + eBase); }
                if (eRc != null) { codes.Add(eRc.Split(':')[0]); notes.Add("reasoning_content_turn failed: " + eRc); }
                if (eRo != null) { codes.Add(eRo.Split(':')[0]); notes.Add("reasoning_only_turn failed: " + eRo); }
                if (eDual != null) { codes.Add(eDual.Split(':')[0]); notes.Add("dual_reasoning_tool_turn failed: " + eDual); }

                int? basePt = eBase == null ? ExtractPromptTokens(rBase.Json) : null;
                int? rcPt = eRc == null ? ExtractPromptTokens(rRc.Json) : null;
                int? roPt = eRo == null ? ExtractPromptTokens(rRo.Json) : null;
                int? ptDelta = null;
                bool? thinkingRetained = null;
                bool recalledA = false;
                bool recalledB = false;
                bool? dualConsistent = null;

                if (eRc == null) {
                    string fr;
                    var msg = FirstChoiceMessage(rRc.Json, out fr);
                    string content = GetString(msg, "content") ?? "";
                    recalledA = content.IndexOf(mA, StringComparison.Ordinal) >= 0;
                    string leak = ContainsReasoningOrThinkLeak(content);
                    if (leak != null) { codes.Add("THINK_TAG_LEAK_IN_CONTENT"); notes.Add("reasoning_content turn leaked into content (" + leak + ")."); }
                    string rv = GetString(msg, "reasoning");
                    string rcv = GetString(msg, "reasoning_content");
                    if (rv != null && rcv != null) {
                        dualConsistent = rv.Trim() == rcv.Trim();
                        if (!dualConsistent.Value) { codes.Add("DUAL_REASONING_MISMATCH"); notes.Add("Response emitted divergent 'reasoning' and 'reasoning_content' fields."); }
                    }
                }
                if (eRo == null) {
                    string fr;
                    var msg = FirstChoiceMessage(rRo.Json, out fr);
                    string content = GetString(msg, "content") ?? "";
                    recalledB = content.IndexOf(mB, StringComparison.Ordinal) >= 0;
                    string rv = GetString(msg, "reasoning");
                    string rcv = GetString(msg, "reasoning_content");
                    if (rv != null && rcv != null) {
                        if (rv.Trim() != rcv.Trim()) {
                            dualConsistent = false;
                            codes.Add("DUAL_REASONING_MISMATCH");
                            notes.Add("reasoning-only turn emitted divergent dual reasoning fields.");
                        } else if (!dualConsistent.HasValue) {
                            dualConsistent = true;
                        }
                    }
                }
                if (basePt.HasValue && rcPt.HasValue) {
                    ptDelta = rcPt.Value - basePt.Value;
                    if (ptDelta.Value > 0 || recalledA) thinkingRetained = true;
                    else {
                        thinkingRetained = false;
                        codes.Add("REASONING_SILENTLY_DROPPED");
                        notes.Add("prompt_tokens did not increase with reasoning_content (" + basePt.Value + " -> " + rcPt.Value + ") and marker not recalled.");
                    }
                } else if (recalledA) {
                    thinkingRetained = true;
                }
                if (basePt.HasValue && roPt.HasValue && (roPt.Value - basePt.Value) <= 0 && !recalledB) {
                    codes.Add("REASONING_FIELD_SILENTLY_DROPPED");
                    notes.Add("prompt_tokens did not increase with 'reasoning' field (" + basePt.Value + " -> " + roPt.Value + ").");
                }

                if (eDual == null) {
                    string fr;
                    var msg = FirstChoiceMessage(rDual.Json, out fr);
                    string content = GetString(msg, "content") ?? "";
                    if (ContainsReasoningOrThinkLeak(content) != null) {
                        codes.Add("THINK_TAG_LEAK_IN_CONTENT");
                        notes.Add("Dual reasoning tool turn leaked <think> tags into content.");
                    }
                    string rv = GetString(msg, "reasoning");
                    string rcv = GetString(msg, "reasoning_content");
                    if (rv != null && rcv != null) {
                        if (rv.Trim() != rcv.Trim()) {
                            dualConsistent = false;
                            codes.Add("DUAL_REASONING_MISMATCH");
                            notes.Add("Dual reasoning tool turn emitted divergent 'reasoning' and 'reasoning_content'.");
                        } else if (!dualConsistent.HasValue) {
                            dualConsistent = true;
                        }
                    }
                    var tcs = msg != null && msg.ContainsKey("tool_calls") ? msg["tool_calls"] as IList : null;
                    if (tcs != null && tcs.Count > 0 && tcs[0] is IDictionary<string, object> tc0) {
                        var fn = tc0.ContainsKey("function") ? tc0["function"] as IDictionary<string, object> : null;
                        object rawArgsObj = fn != null && fn.ContainsKey("arguments") ? fn["arguments"] : null;
                        string rawArgsText = rawArgsObj is string ras ? ras : SerializeCompact(rawArgsObj);
                        object parsedArgs;
                        try { parsedArgs = rawArgsObj is string s2 ? DeserializeObject(s2) : rawArgsObj; }
                        catch { parsedArgs = null; }
                        var tErrs = new List<string>();
                        var tCodes = new List<string>();
                        var tCavs = new List<string>();
                        ValidateToolCallCommon(GetString(fn, "name"), parsedArgs, rawArgsText, "beta_calc", betaCalcSchema, false, new[] { mA, mB, mC }, tErrs, tCodes, tCavs);
                        if (tErrs.Count > 0) {
                            codes.AddRange(tCodes);
                            notes.AddRange(tErrs);
                        }
                    } else {
                        codes.Add("IGNORED_TOOL_CHOICE");
                        notes.Add("Dual reasoning tool turn did not return tool_calls.");
                    }
                }

                string status;
                string summary;
                if (codes.Count == 0 && !thinkingRetained.HasValue) {
                    status = "NOT_MEASURED";
                    summary = "Server accepted all reasoning variants without leaks, but omitted usage.prompt_tokens and did not recall marker.";
                } else if (codes.Count == 0) {
                    status = "PASS";
                    summary = "preserve_thinking & dual reasoning consistent (prompt_tokens_delta=" + ptDelta + ", dual_consistent=" + dualConsistent + ").";
                } else {
                    status = "FAIL";
                    summary = string.Join("; ", notes);
                }

                return MakeCheck("chat_preserve_thinking_dual_reasoning", "reasoning", status, bucket, summary,
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["baseline_prompt_tokens"] = basePt,
                        ["dual_field_consistent"] = dualConsistent,
                        ["marker_recalled_reasoning"] = recalledB,
                        ["marker_recalled_reasoning_content"] = recalledA,
                        ["prompt_tokens_delta_reasoning_content"] = ptDelta,
                        ["reasoning_content_prompt_tokens"] = rcPt,
                        ["reasoning_only_prompt_tokens"] = roPt,
                        ["thinking_retained"] = thinkingRetained
                    },
                    null, totalMs, req.DeterministicReceipt);
            }

            static string TurnErr(HttpCallResult r)
            {
                if (r.NetError != null) return r.NetError;
                if (r.StatusCode != 200) return "HTTP_" + r.StatusCode;
                if (r.ParseError != null || !(r.Json is IDictionary<string, object>)) return "INVALID_JSON";
                return null;
            }

            Task<HttpCallResult> SendTurnAsync(object[] messages, double temp, Dictionary<string, object> extra, CancellationToken ct)
            {
                var body = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_tokens"] = 96,
                    ["messages"] = messages
                };
                if (extra != null) {
                    foreach (var kv in extra) body[kv.Key] = kv.Value;
                }
                return SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", body, "openai", req.TimeoutSeconds, ct);
            }

            async Task<I7CheckResult> CheckReasoningDisableAsync(string bucket, double temp, CancellationToken ct)
            {
                var arms = new[] {
                    Tuple.Create("think_false", "think", (object)false),
                    Tuple.Create("reasoning_effort_none", "reasoning_effort", (object)"none"),
                    Tuple.Create("enable_thinking_false", "chat_template_kwargs", (object)new Dictionary<string, object>(StringComparer.Ordinal) { ["enable_thinking"] = false })
                };
                var codes = new List<string>();
                var results = new List<object>();
                double totalMs = 0.0;
                for (int i = 0; i < arms.Length; i++) {
                    var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["model"] = ModelName(),
                        ["temperature"] = temp,
                        ["max_tokens"] = 32,
                        ["messages"] = new object[] {
                            new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Reply with OK." }
                        },
                        [arms[i].Item2] = arms[i].Item3
                    };
                    var res = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", payload, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                    if (res.NetError != null) {
                        codes.Add(res.NetError.Split(':')[0]);
                        results.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["arm"] = arms[i].Item1, ["ok"] = false, ["error"] = res.NetError });
                        continue;
                    }
                    totalMs += res.LatencyMs;
                    if (res.StatusCode != 200 || res.ParseError != null || !(res.Json is IDictionary<string, object>)) {
                        codes.Add(res.StatusCode != 200 ? "HTTP_" + res.StatusCode : "INVALID_JSON");
                        results.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["arm"] = arms[i].Item1, ["ok"] = false, ["http_status"] = res.StatusCode });
                        continue;
                    }
                    string fr;
                    var msg = FirstChoiceMessage(res.Json, out fr);
                    string leak = ContainsReasoningOrThinkLeak(GetString(msg, "content") ?? "");
                    if (leak != null) {
                        codes.Add("THINK_TAG_LEAK_WHEN_DISABLED");
                        results.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["arm"] = arms[i].Item1, ["ok"] = false, ["error"] = leak });
                    } else {
                        results.Add(new Dictionary<string, object>(StringComparer.Ordinal) { ["arm"] = arms[i].Item1, ["ok"] = true, ["http_status"] = 200 });
                    }
                }
                string status = codes.Count == 0 ? "PASS" : "FAIL";
                return MakeCheck("chat_reasoning_disable_no_500", "reasoning", status, bucket,
                    status == "PASS" ? "All reasoning-disable arms returned HTTP 200 with zero <think> leaks." : ("Reasoning-disable check failed: " + string.Join(",", codes.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)) + "."),
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["arms"] = results.ToArray() },
                    null, totalMs, req.DeterministicReceipt);
            }

            static object[] BuildImageContent(int count)
            {
                var parts = new List<object>(1 + count * 2) {
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "text",
                        ["text"] = "Inspect all " + count + " tiny PNG images and reply OK."
                    }
                };
                for (int i = 0; i < count; i++) {
                    parts.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "text",
                        ["text"] = "[img_" + i.ToString("D2", CultureInfo.InvariantCulture) + "]"
                    });
                    parts.Add(new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "image_url",
                        ["image_url"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["url"] = MakeTinyPngDataUri(i) }
                    });
                }
                return parts.ToArray();
            }

            async Task<I7CheckResult> CheckMultiImage17Async(string bucket, double temp, CancellationToken ct)
            {
                double totalMs = 0.0;
                var codes = new List<string>();
                var notes = new List<string>();
                string mode = "unknown";

                var p16 = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(), ["temperature"] = temp, ["max_tokens"] = 24,
                    ["messages"] = new object[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = BuildImageContent(16) } }
                };
                var p17 = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(), ["temperature"] = temp, ["max_tokens"] = 24,
                    ["messages"] = new object[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = BuildImageContent(NumMultiImages) } }
                };

                var r16 = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", p16, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                totalMs += r16.LatencyMs;
                int? pt16 = (r16.NetError == null && r16.StatusCode == 200) ? ExtractPromptTokens(r16.Json) : null;
                int? ic16 = (r16.NetError == null && r16.StatusCode == 200) ? ExtractImageCount(r16.Json, r16.Headers) : null;

                var r17 = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", p17, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                totalMs += r17.LatencyMs;
                int? pt17 = null;
                int? ic17 = null;

                if (r17.NetError != null) {
                    codes.Add(r17.NetError.Split(':')[0]);
                    notes.Add("17-image request failed: " + r17.NetError);
                } else {
                    ic17 = ExtractImageCount(r17.Json, r17.Headers);
                    pt17 = ExtractPromptTokens(r17.Json);
                    if (r17.StatusCode == 200 && r17.ParseError == null && r17.Json is IDictionary<string, object>) {
                        mode = "accepted_200";
                        if (ic17.HasValue && ic17.Value < NumMultiImages) {
                            codes.Add("SILENT_IMAGE_DROP");
                            notes.Add("Server reported only " + ic17.Value + "/" + NumMultiImages + " images processed.");
                        }
                        if (pt16.HasValue && pt17.HasValue && pt17.Value <= pt16.Value) {
                            codes.Add("SILENT_IMAGE_DROP");
                            notes.Add("prompt_tokens did not grow from 16 -> 17 images (" + pt16.Value + " -> " + pt17.Value + "); 17th image likely dropped.");
                        }
                    } else if (r17.StatusCode == 400 && r17.Json is IDictionary<string, object> errDoc &&
                               errDoc.TryGetValue("error", out object errObj) && errObj is IDictionary<string, object> errDict) {
                        string emsg = (GetString(errDict, "message") ?? "").ToLowerInvariant();
                        bool isCap = emsg.Contains("image") && (emsg.Contains("limit") || emsg.Contains("max") || emsg.Contains("cap") || emsg.Contains("exceed") || emsg.Contains("16") || emsg.Contains("too many"));
                        if (isCap) mode = "clean_400_cap_rejection";
                        else {
                            codes.Add("UNCLEAR_400_ON_17_IMAGES");
                            notes.Add("HTTP 400 on 17-image history lacked a clear image-cap error message.");
                        }
                    } else if (r17.StatusCode == 500 || r17.StatusCode == 502 || r17.StatusCode == 503 || r17.StatusCode == 504) {
                        codes.Add("HTTP_" + r17.StatusCode + "_IMAGE_CAP");
                        notes.Add("Server returned HTTP " + r17.StatusCode + " on 17-image history (possible pool exhaustion/crash).");
                    } else {
                        codes.Add("UNEXPECTED_HTTP_" + r17.StatusCode);
                        notes.Add("Unexpected HTTP " + r17.StatusCode + " on 17-image history.");
                    }
                }

                string healthEndpoint = "/health";
                var rh = await SendJsonAsync(HttpMethod.Get, "/health", null, "openai", Math.Min(req.TimeoutSeconds, 5.0), ct).ConfigureAwait(false);
                if (rh.NetError == null && rh.StatusCode == 404) {
                    healthEndpoint = "/v1/models";
                    rh = await SendJsonAsync(HttpMethod.Get, "/v1/models", null, "openai", Math.Min(req.TimeoutSeconds, 5.0), ct).ConfigureAwait(false);
                }
                totalMs += rh.LatencyMs;
                bool healthOk = rh.NetError == null && rh.StatusCode == 200;
                if (!healthOk) {
                    codes.Add("POST_17IMG_HEALTH_FAIL");
                    notes.Add("Follow-up " + healthEndpoint + " check failed after 17-image request.");
                }

                var p1 = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(), ["temperature"] = temp, ["max_tokens"] = 16,
                    ["messages"] = new object[] { new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = BuildImageContent(1) } }
                };
                var r1 = await SendJsonAsync(HttpMethod.Post, "/v1/chat/completions", p1, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                totalMs += r1.LatencyMs;
                bool followupOk = r1.NetError == null && r1.StatusCode == 200;
                if (!followupOk) {
                    codes.Add("POST_17IMG_DEADLOCK");
                    notes.Add("Follow-up 1-image request failed after 17-image history (possible deadlock).");
                }

                bool dropEvidence = mode == "clean_400_cap_rejection" || ic17.HasValue || (pt16.HasValue && pt17.HasValue);
                string status;
                string summary;
                if (codes.Count > 0) { status = "FAIL"; summary = string.Join("; ", notes); }
                else if (!dropEvidence) {
                    status = "NOT_MEASURED";
                    summary = "17-image history returned HTTP 200 with healthy follow-up, but server omitted image-count metadata and usage.prompt_tokens.";
                } else {
                    status = "PASS";
                    summary = "17-image history handled cleanly (" + mode + "); post-request health and 1-image probe OK.";
                }

                return MakeCheck("vision_multi_image_17", "vision", status, bucket, summary,
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["followup_1img_ok"] = followupOk,
                        ["health_endpoint"] = healthEndpoint,
                        ["health_ok"] = healthOk,
                        ["http_status_16"] = r16.NetError == null ? (int?)r16.StatusCode : null,
                        ["http_status_17"] = r17.NetError == null ? (int?)r17.StatusCode : null,
                        ["images_processed_16"] = ic16,
                        ["images_processed_17"] = ic17,
                        ["mode"] = mode,
                        ["num_images_tested"] = NumMultiImages,
                        ["png_generator"] = "pure_csharp_rfc1950_zlib",
                        ["prompt_tokens_16"] = pt16,
                        ["prompt_tokens_17"] = pt17
                    },
                    null, totalMs, req.DeterministicReceipt);
            }

            async Task<I7CheckResult> CheckSsePingVsJsonAsync(string bucket, double temp, CancellationToken ct)
            {
                var basePayload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_tokens"] = 32,
                    ["stream"] = true,
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Stream a short two-word greeting." }
                    }
                };
                var progPayload = new Dictionary<string, object>(basePayload, StringComparer.Ordinal) { ["return_progress"] = true };
                bool tryProgress = true;
                bool? returnProgressSupported = null;
                var sw = Stopwatch.StartNew();
                I7SseStreamSummary streamRes;
                try {
                    streamRes = await StreamSseAsync("/v1/chat/completions", progPayload, ct).ConfigureAwait(false);
                    if (streamRes.StatusCode == 400 && streamRes.ErrorBody.ToLowerInvariant().Contains("return_progress")) {
                        returnProgressSupported = false;
                        tryProgress = false;
                        streamRes = await StreamSseAsync("/v1/chat/completions", basePayload, ct).ConfigureAwait(false);
                    }
                } catch (I7RedirectBlockedException ex) {
                    return MakeCheck("sse_ping_vs_real_json", "streaming", "FAIL", bucket, ex.Message,
                        temp, new[] { "REDIRECT_BLOCKED" }, null, null, null, req.DeterministicReceipt);
                } catch (Exception ex) {
                    return MakeCheck("sse_ping_vs_real_json", "streaming", "FAIL", bucket, "SSE stream error: " + redactor.Redact(ex.Message),
                        temp, new[] { "NETWORK_ERROR" }, null, null, null, req.DeterministicReceipt);
                }
                sw.Stop();

                var codes = new List<string>();
                var notes = new List<string>();
                if (streamRes.StatusCode != 200) {
                    codes.Add("HTTP_" + streamRes.StatusCode);
                    notes.Add("Expected HTTP 200 for SSE stream, got " + streamRes.StatusCode + ".");
                    return MakeCheck("sse_ping_vs_real_json", "streaming", "FAIL", bucket, string.Join("; ", notes),
                        temp, codes,
                        new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["http_status"] = streamRes.StatusCode,
                            ["error_body"] = streamRes.ErrorBody
                        },
                        null, sw.Elapsed.TotalMilliseconds, req.DeterministicReceipt);
                }

                if (tryProgress) returnProgressSupported = false;
                int progressFrames = 0;
                int contentDeltas = 0;
                bool finishSeen = false;
                int prevProcessed = -1;
                bool progMonotonicOk = true;

                for (int i = 0; i < streamRes.Events.Count; i++) {
                    var ev = streamRes.Events[i];
                    if (ev.IsComment || ev.Data == "[DONE]") continue;
                    IDictionary<string, object> obj;
                    try { obj = DeserializeObject(ev.Data) as IDictionary<string, object>; }
                    catch { continue; }
                    if (obj == null) continue;

                    object progObj;
                    if (obj.TryGetValue("prompt_progress", out progObj) && progObj is IDictionary<string, object> prog) {
                        progressFrames++;
                        returnProgressSupported = true;
                        int? pTotal = ExtractIntField(prog, "total");
                        int? pProc = ExtractIntField(prog, "processed");
                        int? pCache = ExtractIntField(prog, "cache");
                        int? pMs = ExtractIntField(prog, "time_ms");
                        if (!pTotal.HasValue || pTotal.Value <= 0 ||
                            !pProc.HasValue || pProc.Value < 0 || pProc.Value > pTotal.Value ||
                            !pCache.HasValue || pCache.Value < 0 ||
                            !pMs.HasValue || pMs.Value < 0 ||
                            pProc.Value < prevProcessed) {
                            progMonotonicOk = false;
                        } else {
                            prevProcessed = pProc.Value;
                        }
                    }

                    if (obj.TryGetValue("choices", out object chObj) && chObj is IList choices && choices.Count > 0 &&
                        choices[0] is IDictionary<string, object> c0) {
                        if (c0.TryGetValue("delta", out object dObj) && dObj is IDictionary<string, object> delta) {
                            string txt = GetString(delta, "content") ?? GetString(delta, "reasoning_content") ?? GetString(delta, "reasoning");
                            if (!string.IsNullOrEmpty(txt)) {
                                contentDeltas++;
                                if (ContainsReasoningOrThinkLeak(GetString(delta, "content") ?? "") != null) {
                                    codes.Add("THINK_TAG_LEAK_IN_SSE");
                                    notes.Add("SSE delta.content leaked <think> tags.");
                                }
                            }
                        }
                        if (c0.TryGetValue("finish_reason", out object frObj) && frObj != null)
                            finishSeen = true;
                    }
                }

                if (streamRes.CommentPings > 0 && streamRes.JsonEvents == 0) {
                    codes.Add("SSE_PING_ONLY_HANG");
                    notes.Add("Codex timer trap: received " + streamRes.CommentPings + " ': ping' comment(s) and 0 real JSON events.");
                } else if (streamRes.JsonEvents == 0) {
                    codes.Add("SSE_NO_JSON_EVENTS");
                    notes.Add("SSE stream emitted zero valid JSON data events.");
                }
                if (streamRes.GapExceeded) {
                    codes.Add("SSE_CODEX_TIMER_TRAP_PING_ONLY");
                    notes.Add("Max gap without real JSON event exceeded threshold despite " + streamRes.CommentPings + " ': ping' comment(s).");
                }
                if (streamRes.MalformedDataEvents > 0) {
                    codes.Add("SSE_MALFORMED_JSON");
                    notes.Add("Received " + streamRes.MalformedDataEvents + " malformed SSE JSON frame(s).");
                }
                if (!progMonotonicOk) {
                    codes.Add("SSE_INVALID_PROMPT_PROGRESS");
                    notes.Add("prompt_progress fields missing, out-of-bounds, or non-monotonic.");
                }
                if (streamRes.JsonEvents > 0 && !streamRes.DoneSeen) {
                    codes.Add("SSE_MISSING_DONE");
                    notes.Add("SSE stream ended without [DONE] sentinel.");
                }
                if (streamRes.JsonEvents > 0 && contentDeltas == 0) {
                    codes.Add("SSE_NO_CONTENT_DELTAS");
                    notes.Add("SSE stream emitted JSON frames but zero content/reasoning deltas.");
                }
                if (streamRes.JsonEvents > 0 && !finishSeen) {
                    codes.Add("SSE_MISSING_FINISH_REASON");
                    notes.Add("SSE stream never emitted a non-null finish_reason.");
                }

                string status = codes.Count == 0 ? "PASS" : "FAIL";
                return MakeCheck("sse_ping_vs_real_json", "streaming", status, bucket,
                    status == "PASS"
                        ? ("SSE emitted " + streamRes.JsonEvents + " real JSON events (" + progressFrames + " progress, " + streamRes.CommentPings + " ': ping' comments) with clean [DONE].")
                        : string.Join("; ", notes),
                    temp, codes,
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["comment_ping_count"] = streamRes.CommentPings,
                        ["content_delta_count"] = contentDeltas,
                        ["done_seen"] = streamRes.DoneSeen,
                        ["finish_reason_seen"] = finishSeen,
                        ["http_status"] = streamRes.StatusCode,
                        ["malformed_data_events"] = streamRes.MalformedDataEvents,
                        ["max_non_json_gap_ms"] = req.DeterministicReceipt ? 0.0 : streamRes.MaxNonJsonGapMs,
                        ["progress_json_count"] = progressFrames,
                        ["real_json_event_count"] = streamRes.JsonEvents,
                        ["return_progress_supported"] = returnProgressSupported,
                        ["stop_reason"] = streamRes.StopReason
                    },
                    null, sw.Elapsed.TotalMilliseconds, req.DeterministicReceipt);
            }

            async Task<List<I7CheckResult>> CheckAnthropicAsync(string bucket, double temp, CancellationToken ct)
            {
                var checks = new List<I7CheckResult>();

                // 1. /v1/messages?beta=true shape
                var basic = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["max_tokens"] = 32,
                    ["temperature"] = temp,
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Reply with OK." }
                    }
                };
                var res = await SendJsonAsync(HttpMethod.Post, "/v1/messages?beta=true", basic, "anthropic", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (res.NetError != null) {
                    checks.Add(MakeCheck("anthropic_messages_shape", "anthropic", "FAIL", bucket, res.NetError,
                        temp, new[] { res.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt));
                } else {
                    var codes = new List<string>();
                    var notes = new List<string>();
                    if (res.StatusCode != 200 || res.ParseError != null || !(res.Json is IDictionary<string, object> dict)) {
                        codes.Add(res.StatusCode != 200 ? "HTTP_" + res.StatusCode : "INVALID_JSON");
                        notes.Add("Anthropic /v1/messages?beta=true returned HTTP " + res.StatusCode + ".");
                    } else {
                        if (GetString(dict, "type") != "message") { codes.Add("BAD_ANTHROPIC_TYPE"); notes.Add("Expected type='message'."); }
                        if (GetString(dict, "role") != "assistant") { codes.Add("BAD_ANTHROPIC_ROLE"); notes.Add("Expected role='assistant'."); }
                        bool hasText = false;
                        if (dict.TryGetValue("content", out object cObj) && cObj is IList clist) {
                            foreach (object item in clist) {
                                if (item is IDictionary<string, object> blk && GetString(blk, "type") == "text" && !string.IsNullOrWhiteSpace(GetString(blk, "text"))) {
                                    hasText = true;
                                    break;
                                }
                            }
                        }
                        if (!hasText) { codes.Add("BAD_ANTHROPIC_CONTENT"); notes.Add("Missing non-empty text block in Anthropic content[]."); }
                        object uObj = dict.ContainsKey("usage") ? dict["usage"] : null;
                        if (!ExtractIntField(uObj, "input_tokens").HasValue || !ExtractIntField(uObj, "output_tokens").HasValue) {
                            codes.Add("MISSING_ANTHROPIC_USAGE");
                            notes.Add("Missing integer usage.input_tokens / usage.output_tokens.");
                        }
                        double? repTemp;
                        string bErr;
                        CheckBucketConsistency(temp, bucket, res, out repTemp, out bErr);
                        if (bErr != null) { codes.Add("SAMPLING_BUCKET_MISMATCH"); notes.Add(bErr); }
                    }
                    checks.Add(MakeCheck("anthropic_messages_shape", "anthropic", codes.Count == 0 ? "PASS" : "FAIL", bucket,
                        codes.Count == 0 ? "Anthropic /v1/messages?beta=true shape OK." : string.Join("; ", notes),
                        temp, codes, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = res.StatusCode },
                        null, res.LatencyMs, req.DeterministicReceipt));
                }

                // 2. Forced named tool_choice on /v1/messages (catches agnes_anth {}!)
                var toolPayload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["max_tokens"] = 128,
                    ["temperature"] = temp,
                    ["tools"] = anthropicTools,
                    ["tool_choice"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "tool", ["name"] = "beta_calc" },
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = AdversarialToolPrompts[0] }
                    }
                };
                var tres = await SendJsonAsync(HttpMethod.Post, "/v1/messages", toolPayload, "anthropic", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (tres.NetError != null) {
                    checks.Add(MakeCheck("anthropic_named_tool_choice", "anthropic", "FAIL", bucket, tres.NetError,
                        temp, new[] { tres.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt));
                } else {
                    var tCodes = new List<string>();
                    var tNotes = new List<string>();
                    var tCavs = new List<string>();
                    if (tres.StatusCode != 200 || tres.ParseError != null || !(tres.Json is IDictionary<string, object> tdict)) {
                        tCodes.Add(tres.StatusCode != 200 ? "HTTP_" + tres.StatusCode : "INVALID_JSON");
                        tNotes.Add("Anthropic tool_choice returned HTTP " + tres.StatusCode + ".");
                    } else {
                        var blocks = tdict.ContainsKey("content") ? tdict["content"] as IList : null;
                        IDictionary<string, object> firstTool = null;
                        bool markupLeak = false;
                        if (blocks != null) {
                            foreach (object item in blocks) {
                                var blk = item as IDictionary<string, object>;
                                if (blk == null) continue;
                                if (GetString(blk, "type") == "tool_use" && firstTool == null) firstTool = blk;
                                if (GetString(blk, "type") == "text" && ContainsUnparsedToolMarkup(GetString(blk, "text"))) markupLeak = true;
                            }
                        }
                        if (firstTool == null) {
                            if (markupLeak) { tCodes.Add("UNPARSED_TOOL_CALL_MARKUP"); tNotes.Add("Raw <tool_call> markup leaked in Anthropic text block."); }
                            else { tCodes.Add("IGNORED_TOOL_CHOICE"); tNotes.Add("No tool_use block returned (stop_reason=" + GetString(tdict, "stop_reason") + ")."); }
                        } else {
                            object inp = firstTool.ContainsKey("input") ? firstTool["input"] : null;
                            string rawInp = inp != null ? SerializeCompact(inp) : "";
                            ValidateToolCallCommon(GetString(firstTool, "name"), inp, rawInp, "beta_calc", betaCalcSchema, true, Array.Empty<string>(), tNotes, tCodes, tCavs);
                            if (GetString(tdict, "stop_reason") != "tool_use") {
                                tNotes.Add("Expected stop_reason='tool_use'.");
                                tCodes.Add("BAD_STOP_REASON");
                            }
                        }
                    }
                    checks.Add(MakeCheck("anthropic_named_tool_choice", "anthropic", tCodes.Count == 0 ? "PASS" : "FAIL", bucket,
                        tCodes.Count == 0 ? "Anthropic named tool_choice OK." : string.Join("; ", tNotes),
                        temp, tCodes, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = tres.StatusCode },
                        tCavs, tres.LatencyMs, req.DeterministicReceipt));
                }

                // 3. Optional /v1/messages/count_tokens
                var ctPayload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["system"] = "Be terse.",
                    ["messages"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["role"] = "user", ["content"] = "Count tokens in this short request." }
                    }
                };
                var cres = await SendJsonAsync(HttpMethod.Post, "/v1/messages/count_tokens", ctPayload, "anthropic", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (cres.NetError != null) {
                    checks.Add(MakeCheck("anthropic_count_tokens", "anthropic", "FAIL", bucket, cres.NetError,
                        temp, new[] { cres.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt));
                } else if (cres.StatusCode == 404 || cres.StatusCode == 405 || cres.StatusCode == 501) {
                    checks.Add(MakeCheck("anthropic_count_tokens", "anthropic", "SKIP", bucket,
                        "Optional endpoint /v1/messages/count_tokens returned HTTP " + cres.StatusCode + ".",
                        temp, null, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = cres.StatusCode },
                        null, cres.LatencyMs, req.DeterministicReceipt));
                } else {
                    int? itoks = (cres.StatusCode == 200 && cres.ParseError == null) ? ExtractIntField(cres.Json, "input_tokens") : null;
                    bool ok = itoks.HasValue && itoks.Value > 0;
                    checks.Add(MakeCheck("anthropic_count_tokens", "anthropic", ok ? "PASS" : "FAIL", bucket,
                        ok ? ("/v1/messages/count_tokens returned input_tokens=" + itoks.Value + ".") : ("Bad count_tokens response (HTTP " + cres.StatusCode + ")."),
                        temp, ok ? Array.Empty<string>() : new[] { "INVALID_COUNT_TOKENS" },
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = cres.StatusCode, ["input_tokens"] = itoks },
                        null, cres.LatencyMs, req.DeterministicReceipt));
                }

                return checks;
            }

            async Task<List<I7CheckResult>> CheckResponsesAsync(string bucket, double temp, CancellationToken ct)
            {
                if (req.SkipResponses) {
                    return new List<I7CheckResult> {
                        MakeCheck("responses_api_optional", "responses", "SKIP", bucket, "Skipped by --skip-responses.",
                            temp, null, null, null, null, req.DeterministicReceipt)
                    };
                }
                var checks = new List<I7CheckResult>();
                var basic = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_output_tokens"] = 48,
                    ["input"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "message", ["role"] = "user", ["content"] = "Compute 2+2 and reply briefly." }
                    }
                };
                var res = await SendJsonAsync(HttpMethod.Post, "/v1/responses", basic, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (res.NetError != null) {
                    checks.Add(MakeCheck("responses_shape", "responses", "FAIL", bucket, res.NetError,
                        temp, new[] { res.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt));
                    return checks;
                }
                if ((res.StatusCode == 404 || res.StatusCode == 405 || res.StatusCode == 501) && !req.RequireResponses) {
                    checks.Add(MakeCheck("responses_api_optional", "responses", "SKIP", bucket,
                        "Optional /v1/responses endpoint returned HTTP " + res.StatusCode + ".",
                        temp, null, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = res.StatusCode },
                        null, res.LatencyMs, req.DeterministicReceipt));
                    return checks;
                }

                var codes = new List<string>();
                var notes = new List<string>();
                if (res.StatusCode != 200 || res.ParseError != null || !(res.Json is IDictionary<string, object> dict)) {
                    codes.Add(res.StatusCode != 200 ? "HTTP_" + res.StatusCode : "INVALID_JSON");
                    notes.Add("/v1/responses returned HTTP " + res.StatusCode + ".");
                } else {
                    string rid = GetString(dict, "id");
                    if (string.IsNullOrEmpty(rid) || !rid.StartsWith("resp_", StringComparison.Ordinal)) {
                        codes.Add("BAD_RESPONSE_ID");
                        notes.Add("Expected response id starting with 'resp_'.");
                    }
                    if (GetString(dict, "status") != "completed") {
                        codes.Add("BAD_RESPONSE_STATUS");
                        notes.Add("Expected status='completed'.");
                    }
                    if (!dict.TryGetValue("output", out object outObj) || !(outObj is IList outList) || outList.Count == 0) {
                        codes.Add("MISSING_RESPONSES_OUTPUT");
                        notes.Add("Missing non-empty output[] list.");
                    }
                    object uObj = dict.ContainsKey("usage") ? dict["usage"] : null;
                    if (!ExtractIntField(uObj, "input_tokens").HasValue || !ExtractIntField(uObj, "output_tokens").HasValue) {
                        codes.Add("MISSING_RESPONSES_USAGE");
                        notes.Add("Missing integer usage.input_tokens / usage.output_tokens.");
                    }
                    double? repTemp;
                    string bErr;
                    CheckBucketConsistency(temp, bucket, res, out repTemp, out bErr);
                    if (bErr != null) { codes.Add("SAMPLING_BUCKET_MISMATCH"); notes.Add(bErr); }
                }
                checks.Add(MakeCheck("responses_shape", "responses", codes.Count == 0 ? "PASS" : "FAIL", bucket,
                    codes.Count == 0 ? "OpenAI /v1/responses shape OK." : string.Join("; ", notes),
                    temp, codes, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = res.StatusCode },
                    null, res.LatencyMs, req.DeterministicReceipt));

                // Forced named tool_choice on /v1/responses
                var tPayload = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["model"] = ModelName(),
                    ["temperature"] = temp,
                    ["max_output_tokens"] = 128,
                    ["tools"] = responsesTools,
                    ["tool_choice"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "function", ["name"] = "beta_calc" },
                    ["input"] = new object[] {
                        new Dictionary<string, object>(StringComparer.Ordinal) { ["type"] = "message", ["role"] = "user", ["content"] = AdversarialToolPrompts[0] }
                    }
                };
                var tres = await SendJsonAsync(HttpMethod.Post, "/v1/responses", tPayload, "openai", req.TimeoutSeconds, ct).ConfigureAwait(false);
                if (tres.NetError != null) {
                    checks.Add(MakeCheck("responses_named_tool_choice", "responses", "FAIL", bucket, tres.NetError,
                        temp, new[] { tres.NetError.Split(':')[0] }, null, null, null, req.DeterministicReceipt));
                } else {
                    var tCodes = new List<string>();
                    var tNotes = new List<string>();
                    if (tres.StatusCode != 200 || tres.ParseError != null || !(tres.Json is IDictionary<string, object> tdict)) {
                        tCodes.Add(tres.StatusCode != 200 ? "HTTP_" + tres.StatusCode : "INVALID_JSON");
                        tNotes.Add("/v1/responses named tool_choice returned HTTP " + tres.StatusCode + ".");
                    } else {
                        var outItems = tdict.ContainsKey("output") ? tdict["output"] as IList : null;
                        IDictionary<string, object> fc = null;
                        if (outItems != null) {
                            foreach (object item in outItems) {
                                if (item is IDictionary<string, object> it && GetString(it, "type") == "function_call") { fc = it; break; }
                            }
                        }
                        if (fc == null) { tCodes.Add("IGNORED_TOOL_CHOICE"); tNotes.Add("No function_call item returned by /v1/responses."); }
                        else {
                            object rawArgsObj = fc.ContainsKey("arguments") ? fc["arguments"] : null;
                            string rawArgsText = rawArgsObj is string ras ? ras : SerializeCompact(rawArgsObj);
                            object parsedArgs;
                            try { parsedArgs = rawArgsObj is string s2 ? DeserializeObject(s2) : rawArgsObj; }
                            catch { parsedArgs = null; }
                            var tCavs = new List<string>();
                            ValidateToolCallCommon(GetString(fc, "name"), parsedArgs, rawArgsText, "beta_calc", betaCalcSchema, false, Array.Empty<string>(), tNotes, tCodes, tCavs);
                        }
                    }
                    checks.Add(MakeCheck("responses_named_tool_choice", "responses", tCodes.Count == 0 ? "PASS" : "FAIL", bucket,
                        tCodes.Count == 0 ? "/v1/responses named tool_choice OK." : string.Join("; ", tNotes),
                        temp, tCodes, new Dictionary<string, object>(StringComparer.Ordinal) { ["http_status"] = tres.StatusCode },
                        null, tres.LatencyMs, req.DeterministicReceipt));
                }

                // SSE lifecycle on /v1/responses
                var sPayload = new Dictionary<string, object>(basic, StringComparer.Ordinal) { ["stream"] = true };
                try {
                    var sres = await StreamSseAsync("/v1/responses", sPayload, ct).ConfigureAwait(false);
                    var sCodes = new List<string>();
                    var sNotes = new List<string>();
                    var seenEvents = sres.Events.Where(e => !e.IsComment && !string.IsNullOrEmpty(e.Event)).Select(e => e.Event).ToArray();
                    if (sres.StatusCode != 200) {
                        sCodes.Add("HTTP_" + sres.StatusCode);
                        sNotes.Add("/v1/responses stream returned HTTP " + sres.StatusCode + ".");
                    } else {
                        if (sres.GapExceeded || (sres.CommentPings > 0 && sres.JsonEvents == 0)) {
                            sCodes.Add("SSE_CODEX_TIMER_TRAP_PING_ONLY");
                            sNotes.Add("Responses SSE violated real JSON progress gap.");
                        }
                        if (Array.IndexOf(seenEvents, "response.created") < 0) {
                            sCodes.Add("MISSING_RESPONSE_CREATED");
                            sNotes.Add("Missing response.created SSE event.");
                        }
                        if (Array.IndexOf(seenEvents, "response.completed") < 0) {
                            sCodes.Add("MISSING_RESPONSE_COMPLETED");
                            sNotes.Add("Missing response.completed SSE event.");
                        }
                    }
                    checks.Add(MakeCheck("responses_sse_lifecycle", "responses", sCodes.Count == 0 ? "PASS" : "FAIL", bucket,
                        sCodes.Count == 0 ? "/v1/responses SSE lifecycle OK." : string.Join("; ", sNotes),
                        temp, sCodes,
                        new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["comment_ping_count"] = sres.CommentPings,
                            ["real_json_event_count"] = sres.JsonEvents,
                            ["seen_events"] = seenEvents
                        },
                        null, null, req.DeterministicReceipt));
                } catch (Exception ex) {
                    checks.Add(MakeCheck("responses_sse_lifecycle", "responses", "FAIL", bucket,
                        redactor.Redact(ex.Message), temp, new[] { "SSE_ERROR" }, null, null, null, req.DeterministicReceipt));
                }

                return checks;
            }
        }
    }
}
