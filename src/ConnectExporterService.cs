using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal interface IConnectExporterService
    {
        ConnectExporterBundle ExportAll(
            ConnectTarget target,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null);

        ConnectAppExport ExportApp(
            string appId,
            ConnectTarget target,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null);

        Task<ConnectExporterBundle> FetchLiveExportersAsync(
            Uri serverBaseUri,
            ConnectTarget target,
            string appId = null,
            CancellationToken cancellationToken = default);

        Task<ConnectExporterBundle> ExportWithFallbackAsync(
            Uri serverBaseUri,
            ConnectTarget target,
            string appId = null,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null,
            CancellationToken cancellationToken = default);
    }

    internal sealed class ConnectSecurityAuditException : ArgumentException
    {
        internal ConnectSecurityAuditException(string message) : base(message) { }
    }

    internal sealed class ConnectTarget
    {
        static readonly Regex UnsafeBindRegex = new Regex(
            @"(?:^|[^0-9.])0\.0\.0\.0(?:$|[^0-9.])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex ApiKeyEnvRegex = new Regex(
            @"^[A-Z][A-Z0-9_]*$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 8001;
        public string Scheme { get; set; } = "http";
        public string ModelId { get; set; } = "qwen3-coder-30b-a3b";
        public int ContextLength { get; set; } = 65536;
        public int? MaxOutputTokens { get; set; }
        public string ApiKeyEnv { get; set; } = "ARCANE_API_KEY";
        public string DockerHostAlias { get; set; } = "host.docker.internal";
        public string ObsLanHost { get; set; }
        public bool IncludeVdoNinjaMcp { get; set; } = false;
        public bool AuthRequired { get; set; } = false;
        public bool HonorThinkFalse { get; set; } = false;

        internal int EffectiveMaxOutputTokens =>
            MaxOutputTokens.HasValue ? MaxOutputTokens.Value : Math.Min(16384, ContextLength);

        internal void Validate()
        {
            Host = ValidateHost(Host, nameof(Host));
            DockerHostAlias = ValidateHost(DockerHostAlias, nameof(DockerHostAlias));
            if (ObsLanHost != null) {
                if (string.IsNullOrWhiteSpace(ObsLanHost)) ObsLanHost = null;
                else ObsLanHost = ValidateHost(ObsLanHost, nameof(ObsLanHost));
            }
            if (Port < 1 || Port > 65535)
                throw new ArgumentOutOfRangeException(nameof(Port), "Port must be in 1..65535.");
            string s = (Scheme ?? "").Trim().ToLowerInvariant();
            if (s != "http" && s != "https")
                throw new ArgumentException("Unsupported scheme '" + Scheme + "'; expected http or https.", nameof(Scheme));
            Scheme = s;
            if (string.IsNullOrWhiteSpace(ApiKeyEnv) || !ApiKeyEnvRegex.IsMatch(ApiKeyEnv.Trim()))
                throw new ArgumentException("api_key_env must be an uppercase env var name, got '" + ApiKeyEnv + "'.", nameof(ApiKeyEnv));
            ApiKeyEnv = ApiKeyEnv.Trim();
            if (string.IsNullOrWhiteSpace(ModelId) || ModelId.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch)))
                throw new ArgumentException("ModelId must be non-empty without whitespace or control characters.", nameof(ModelId));
            ModelId = ModelId.Trim();
            if (ContextLength <= 0)
                throw new ArgumentOutOfRangeException(nameof(ContextLength), "ContextLength must be positive.");
            int maxOut = EffectiveMaxOutputTokens;
            if (maxOut <= 0)
                throw new ArgumentOutOfRangeException(nameof(MaxOutputTokens), "MaxOutputTokens must be positive.");
        }

        internal static string ValidateHost(string rawHost, string paramName = "host")
        {
            string cleaned = (rawHost ?? "").Trim();
            if (string.IsNullOrEmpty(cleaned))
                throw new ArgumentException("Host must not be empty.", paramName);
            if (cleaned.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch)))
                throw new ConnectSecurityAuditException("Host must not contain whitespace or control characters.");
            if (cleaned == "0.0.0.0" || cleaned == "::" || cleaned == "[::]" || cleaned == "*" ||
                UnsafeBindRegex.IsMatch(cleaned)) {
                throw new ConnectSecurityAuditException("Unsafe wildcard bind host rejected: '" + cleaned + "'.");
            }
            string unbracketed = (cleaned.StartsWith("[", StringComparison.Ordinal) && cleaned.EndsWith("]", StringComparison.Ordinal))
                ? cleaned.Substring(1, cleaned.Length - 2)
                : cleaned;
            if (IPAddress.TryParse(unbracketed, out IPAddress ip)) {
                if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
                    throw new ConnectSecurityAuditException("Unsafe wildcard bind host rejected: '" + cleaned + "'.");
            }
            if (cleaned.IndexOf("://", StringComparison.Ordinal) >= 0 || cleaned.IndexOf('/') >= 0)
                throw new ArgumentException("Host must be a plain hostname or IP literal without scheme or path.", paramName);
            return unbracketed.Contains(":") ? "[" + unbracketed + "]" : cleaned;
        }

        internal string BaseRoot => Scheme + "://" + Host + ":" + Port.ToString(CultureInfo.InvariantCulture);
        internal string BaseV1 => BaseRoot + "/v1";
        internal string OdysseusDockerV1 => Scheme + "://" + DockerHostAlias + ":" + Port.ToString(CultureInfo.InvariantCulture) + "/v1";
        internal string SsnTtsEndpoint
        {
            get {
                string ttsHost = string.IsNullOrWhiteSpace(ObsLanHost) ? Host : ObsLanHost;
                return Scheme + "://" + ttsHost + ":" + Port.ToString(CultureInfo.InvariantCulture) + "/v1/audio/speech";
            }
        }
    }

    internal sealed class ConnectAppExport
    {
        internal string App { get; set; } = "";
        internal string TargetPath { get; set; } = "";
        internal string WindowsPath { get; set; }
        internal string AuthMode { get; set; } = "none"; // "none" | "local_placeholder" | "env_key" | "env_var"
        internal string ApiKeyEnv { get; set; } = "ARCANE_API_KEY";
        internal string Content { get; set; } = "";
        internal string ContentFormat { get; set; } = "json"; // "toml" | "json" | "jsonc" | "yaml"
        internal object Payload { get; set; }
        internal string[] Notes { get; set; } = Array.Empty<string>();
        internal Dictionary<string, object> Metadata { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);

        internal object ToPublicJsonObject()
        {
            var dict = new Dictionary<string, object>(Metadata, StringComparer.Ordinal) {
                ["app"] = App,
                ["target_path"] = TargetPath,
                ["auth_mode"] = AuthMode,
                ["api_key_env"] = ApiKeyEnv
            };
            if (!string.IsNullOrEmpty(WindowsPath)) dict["windows_path"] = WindowsPath;
            if (Notes != null && Notes.Length > 0) dict["notes"] = Notes;
            if (Payload != null) dict["payload"] = Payload;
            dict["content"] = Content;
            dict["content_format"] = ContentFormat;
            return dict;
        }
    }

    internal sealed class ConnectExporterBundle
    {
        internal string Source { get; set; } = "offline"; // "offline" | "live" | "offline_fallback"
        internal int SchemaVersion { get; set; } = 1;
        internal bool SecurityAuditPassed { get; set; }
        internal string BaseRoot { get; set; } = "";
        internal string BaseV1 { get; set; } = "";
        internal string OllamaBaseUrl { get; set; } = "";
        internal string LiveEndpointUri { get; set; }
        internal string FallbackReason { get; set; }
        internal string[] SupportedApps { get; set; } = ConnectExporterService.SupportedApps.ToArray();
        internal string[] DroppedDeadApps { get; set; } = ConnectExporterService.DroppedDeadApps.ToArray();
        internal Dictionary<string, object> UniversalServerCliFlags { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
        internal Dictionary<string, ConnectAppExport> Exports { get; set; } = new Dictionary<string, ConnectAppExport>(StringComparer.Ordinal);

        internal ConnectAppExport Codex => GetApp(ConnectExporterService.AppCodex);
        internal ConnectAppExport ClaudeCode => GetApp(ConnectExporterService.AppClaudeCode);
        internal ConnectAppExport OpenCode => GetApp(ConnectExporterService.AppOpenCode);
        internal ConnectAppExport Cline => GetApp(ConnectExporterService.AppCline);
        internal ConnectAppExport Odysseus => GetApp(ConnectExporterService.AppOdysseus);
        internal ConnectAppExport Ssn => GetApp(ConnectExporterService.AppSsn);

        internal ConnectAppExport GetApp(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return null;
            Exports.TryGetValue(appId.Trim().ToLowerInvariant(), out var exp);
            return exp;
        }

        internal object ToPublicJsonObject()
        {
            var obj = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["object"] = "connect_exporters_bundle",
                ["schema_version"] = SchemaVersion,
                ["source"] = Source,
                ["security_audit"] = SecurityAuditPassed ? "passed" : "failed",
                ["base_root"] = BaseRoot,
                ["base_v1"] = BaseV1,
                ["ollama_base_url"] = OllamaBaseUrl,
                ["supported_apps"] = SupportedApps,
                ["dropped_dead_apps"] = DroppedDeadApps,
                ["server_flags"] = UniversalServerCliFlags
            };
            if (!string.IsNullOrEmpty(LiveEndpointUri)) obj["live_endpoint_uri"] = LiveEndpointUri;
            if (!string.IsNullOrEmpty(FallbackReason)) obj["fallback_reason"] = FallbackReason;
            foreach (var kv in Exports)
                obj[kv.Key] = kv.Value?.ToPublicJsonObject();
            return obj;
        }
    }

    // Pure-C# mirror of b70-optimization-lab/arcane/serve/connect_exporters.py (4ca12270d9).
    // Supports all 6 active apps (codex, claude_code, opencode, cline, odysseus, ssn),
    // explicitly excludes dead apps (roo_code, continue), enforces wildcard/secret audits,
    // and supports live GET /v1/connect/exporters with automatic offline fallback.
    internal sealed class ConnectExporterService : IConnectExporterService, IDisposable
    {
        internal const string ExportersEndpointPath = "/v1/connect/exporters";
        internal const string LocalPlaceholderToken = "arcane-local";
        internal const int MaxLiveResponseBytes = 4 * 1024 * 1024;

        internal const string AppCodex = "codex";
        internal const string AppClaudeCode = "claude_code";
        internal const string AppOpenCode = "opencode";
        internal const string AppCline = "cline";
        internal const string AppOdysseus = "odysseus";
        internal const string AppSsn = "ssn";

        internal static readonly string[] SupportedApps = {
            AppCodex, AppClaudeCode, AppOpenCode, AppCline, AppOdysseus, AppSsn
        };

        internal static readonly string[] DroppedDeadApps = {
            "continue", "roo_code"
        };

        static readonly HashSet<string> SupportedAppSet =
            new HashSet<string>(SupportedApps, StringComparer.OrdinalIgnoreCase);

        static readonly HashSet<string> DroppedDeadAppSet =
            new HashSet<string>(DroppedDeadApps, StringComparer.OrdinalIgnoreCase);

        static readonly Regex UnsafeBindRegex = new Regex(
            @"(?:^|[^0-9.])0\.0\.0\.0(?:$|[^0-9.])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Tuple<string, Regex>[] SecretPatterns = {
            Tuple.Create("openai_key", new Regex(@"\bsk-(?:proj-|svcacct-)?[A-Za-z0-9_-]{20,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("anthropic_key", new Regex(@"\bsk-ant-[A-Za-z0-9_-]{12,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("github_pat_classic", new Regex(@"\bghp_[A-Za-z0-9]{20,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("github_pat_fine", new Regex(@"\bgithub_pat_[A-Za-z0-9_]{20,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("slack_token", new Regex(@"\bxox[baprs]-[A-Za-z0-9-]{10,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("google_api_key", new Regex(@"\bAIza[0-9A-Za-z_-]{20,}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("aws_access_key", new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.CultureInvariant | RegexOptions.Compiled)),
            Tuple.Create("jwt_token", new Regex(@"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]+\b", RegexOptions.CultureInvariant | RegexOptions.Compiled))
        };

        internal static Dictionary<string, object> UniversalServerCliFlags =>
            new Dictionary<string, object>(StringComparer.Ordinal) {
                ["vision"] = "--vision",
                ["lora"] = "--lora",
                ["auth_token_file"] = "--auth-token-file",
                ["model_name"] = "--model-name",
                ["unsupported_aliases"] = new[] { "--mmproj", "--api-key" }
            };

        internal static Dictionary<string, Dictionary<string, object>> ClaudeRequestClassRouting =>
            new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal) {
                ["main"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tier"] = "primary_local", ["prefer_peer"] = false, ["priority"] = "high", ["preserve_thinking"] = true, ["slot"] = "primary"
                },
                ["subagent"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tier"] = "idle_p2p_peer_or_secondary", ["prefer_peer"] = true, ["priority"] = "normal", ["preserve_thinking"] = true, ["slot"] = "peer_or_secondary"
                },
                ["workflow"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tier"] = "idle_p2p_peer_or_secondary", ["prefer_peer"] = true, ["priority"] = "normal", ["preserve_thinking"] = true, ["slot"] = "peer_or_secondary"
                },
                ["compaction"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tier"] = "fast_local_or_idle_peer", ["prefer_peer"] = true, ["priority"] = "low", ["preserve_thinking"] = false, ["slot"] = "fast_aux"
                },
                ["auxiliary"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["tier"] = "fast_draft_or_idle_peer", ["prefer_peer"] = true, ["priority"] = "low", ["preserve_thinking"] = false, ["slot"] = "fast_aux"
                }
            };

        readonly HttpClient httpClient;
        readonly bool ownsClient;
        readonly TimeSpan requestTimeout;
        int disposed;

        internal ConnectExporterService(HttpMessageHandler handler = null, TimeSpan? timeout = null)
        {
            requestTimeout = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? timeout.Value
                : TimeSpan.FromSeconds(5);
            ownsClient = handler == null;
            httpClient = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            }, disposeHandler: ownsClient) {
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = MaxLiveResponseBytes
            };
        }

        internal static string NormalizeAndValidateAppId(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId))
                throw new ArgumentException("App ID must not be empty.", nameof(appId));
            string norm = appId.Trim().ToLowerInvariant();
            if (DroppedDeadAppSet.Contains(norm))
                throw new ArgumentException("App '" + norm + "' is archived/dropped and excluded from Connect exporters (active apps: " + string.Join(", ", SupportedApps) + ").", nameof(appId));
            if (!SupportedAppSet.Contains(norm))
                throw new ArgumentException("Unsupported app '" + appId + "'; expected one of: " + string.Join(", ", SupportedApps) + ".", nameof(appId));
            return norm;
        }

        internal static int ComputeClaudeAutoCompactWindow(int contextLength)
        {
            if (contextLength <= 0) throw new ArgumentOutOfRangeException(nameof(contextLength));
            int compactWindow = Math.Min(100000, Math.Max(2048, (int)(contextLength * 0.75)));
            if (compactWindow >= contextLength && contextLength > 1)
                compactWindow = Math.Max(1, (int)(contextLength * 0.75));
            return compactWindow;
        }

        internal static int ComputeOpenCodeOutputLimit(int contextLength, int maxOutputTokens)
        {
            if (contextLength <= 0) throw new ArgumentOutOfRangeException(nameof(contextLength));
            if (maxOutputTokens <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
            int outputLimit = Math.Min(maxOutputTokens, Math.Max(512, contextLength / 2));
            if (outputLimit >= contextLength && contextLength > 1)
                outputLimit = Math.Max(1, contextLength / 2);
            return outputLimit;
        }

        static string TomlQuote(string value)
        {
            string escaped = (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
            return "\"" + escaped + "\"";
        }

        internal static string StripJsoncComments(string raw)
        {
            if (raw == null) return "";
            var sb = new StringBuilder(raw.Length);
            bool inString = false;
            bool escape = false;
            int i = 0;
            int n = raw.Length;
            while (i < n) {
                char ch = raw[i];
                if (inString) {
                    sb.Append(ch);
                    if (escape) escape = false;
                    else if (ch == '\\') escape = true;
                    else if (ch == '"') inString = false;
                    i++;
                    continue;
                }
                if (ch == '"') {
                    inString = true;
                    sb.Append(ch);
                    i++;
                } else if (ch == '/' && i + 1 < n && raw[i + 1] == '/') {
                    i += 2;
                    while (i < n && raw[i] != '\r' && raw[i] != '\n') i++;
                } else if (ch == '/' && i + 1 < n && raw[i + 1] == '*') {
                    i += 2;
                    while (i + 1 < n && !(raw[i] == '*' && raw[i + 1] == '/')) i++;
                    i += 2;
                } else {
                    sb.Append(ch);
                    i++;
                }
            }
            return sb.ToString();
        }

        internal static string FormatPrettyJson(string compactJson)
        {
            if (string.IsNullOrEmpty(compactJson)) return "";
            var sb = new StringBuilder(compactJson.Length + 128);
            int indent = 0;
            bool inString = false;
            bool escape = false;

            void WriteIndent()
            {
                for (int k = 0; k < indent; k++) sb.Append("  ");
            }

            for (int i = 0; i < compactJson.Length; i++) {
                char ch = compactJson[i];
                if (inString) {
                    sb.Append(ch);
                    if (escape) escape = false;
                    else if (ch == '\\') escape = true;
                    else if (ch == '"') inString = false;
                    continue;
                }
                switch (ch) {
                    case '"':
                        inString = true;
                        sb.Append(ch);
                        break;
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (i + 1 < compactJson.Length &&
                            ((ch == '{' && compactJson[i + 1] == '}') || (ch == '[' && compactJson[i + 1] == ']'))) {
                            sb.Append(compactJson[++i]);
                        } else {
                            indent++;
                            sb.Append('\n');
                            WriteIndent();
                        }
                        break;
                    case '}':
                    case ']':
                        indent = Math.Max(0, indent - 1);
                        sb.Append('\n');
                        WriteIndent();
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.Append('\n');
                        WriteIndent();
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        static string ToPrettyJson(object obj) => FormatPrettyJson(Json.Write(obj));

        internal static void AuditSecurity(object payload, string label = "bundle")
        {
            var findings = new List<string>();
            WalkAudit(payload, label, findings, 0);
            if (findings.Count > 0)
                throw new ConnectSecurityAuditException(string.Join("; ", findings));
        }

        static void WalkAudit(object node, string path, List<string> findings, int depth)
        {
            if (node == null || depth > 48) return;
            if (node is string str) {
                foreach (var pat in SecretPatterns) {
                    if (pat.Item2.IsMatch(str))
                        findings.Add(path + ": matched secret pattern " + pat.Item1);
                }
                if (UnsafeBindRegex.IsMatch(str))
                    findings.Add(path + ": unsafe 0.0.0.0 wildcard bind/URL detected");
                return;
            }
            if (node is IDictionary<string, object> dict) {
                foreach (var kv in dict)
                    WalkAudit(kv.Value, path + "." + kv.Key, findings, depth + 1);
                return;
            }
            if (node is IDictionary<string, string> sdict) {
                foreach (var kv in sdict)
                    WalkAudit(kv.Value, path + "." + kv.Key, findings, depth + 1);
                return;
            }
            if (node is System.Collections.IEnumerable seq) {
                int idx = 0;
                foreach (var item in seq) {
                    WalkAudit(item, path + "[" + idx.ToString(CultureInfo.InvariantCulture) + "]", findings, depth + 1);
                    idx++;
                }
            }
        }

        internal static ConnectAppExport BuildCodexExport(ConnectTarget target, bool? includeVdoNinjaMcp = null)
        {
            bool useMcp = includeVdoNinjaMcp ?? target.IncludeVdoNinjaMcp;
            string envKeyLine = target.AuthRequired
                ? "env_key = " + TomlQuote(target.ApiKeyEnv)
                : "# env_key = " + TomlQuote(target.ApiKeyEnv) + "  # Uncomment when universal_server.py uses --auth-token-file.";
            var lines = new List<string> {
                "# Target: user-level ~/.codex/config.toml (Windows: %USERPROFILE%\\.codex\\config.toml)",
                "# Project-local .codex/config.toml ignores [model_providers.*] by design.",
                "# Codex CLI v0.118+ removed wire_api = \"chat\" and requires POST /v1/responses,",
                "# custom freeform apply_patch tool support, reasoning passback, and JSON SSE events.",
                "model = " + TomlQuote(target.ModelId),
                "model_provider = \"arcane\"",
                "",
                "[model_providers.arcane]",
                "name = \"Arcane Local\"",
                "base_url = " + TomlQuote(target.BaseV1),
                "wire_api = \"responses\"",
                envKeyLine,
                "stream_idle_timeout_ms = 600000",
                "requires_openai_auth = false",
                "",
                "[features]",
                "# Keep apply_patch enabled; Arcane must preserve type = \"custom\" tools on /v1/responses.",
                "apply_patch_freeform = true",
                ""
            };
            if (useMcp) {
                lines.Add("[mcp_servers.vdoninja_core]");
                lines.Add("command = \"npx\"");
                lines.Add("args = [\"-y\", \"@vdoninja/mcp\", \"--tool-profile\", \"core\"]");
                lines.Add("env = { VDON_MCP_TOOL_PROFILE = \"core\" }");
                lines.Add("");
            }
            string toml = string.Join("\n", lines);
            return new ConnectAppExport {
                App = AppCodex,
                TargetPath = "~/.codex/config.toml",
                WindowsPath = @"%USERPROFILE%\.codex\config.toml",
                AuthMode = target.AuthRequired ? "env_key" : "none",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = toml,
                ContentFormat = "toml",
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["include_vdoninja_mcp"] = useMcp,
                    ["toml"] = toml
                },
                Notes = new[] {
                    "Codex CLI v0.118+ requires POST /v1/responses and wire_api = \"responses\".",
                    "MCP server entries are opt-in (include_vdoninja_mcp)."
                }
            };
        }

        internal static ConnectAppExport BuildClaudeCodeExport(ConnectTarget target)
        {
            int compactWindow = ComputeClaudeAutoCompactWindow(target.ContextLength);
            string authToken = target.AuthRequired ? "${" + target.ApiKeyEnv + "}" : LocalPlaceholderToken;
            var env = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["ANTHROPIC_BASE_URL"] = target.BaseRoot, // Strictly NO /v1 for Claude Code.
                ["ANTHROPIC_AUTH_TOKEN"] = authToken,
                ["ANTHROPIC_MODEL"] = target.ModelId,
                ["CLAUDE_CODE_ENABLE_GATEWAY_MODEL_DISCOVERY"] = "1",
                ["CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS"] = "1",
                ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
                ["CLAUDE_CODE_AUTO_COMPACT_WINDOW"] = compactWindow.ToString(CultureInfo.InvariantCulture),
                ["CLAUDE_CODE_GATEWAY_HINT_HEADERS"] = "1"
            };
            var settings = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["env"] = env
            };
            return new ConnectAppExport {
                App = AppClaudeCode,
                TargetPath = "~/.claude/settings.json",
                WindowsPath = @"%USERPROFILE%\.claude\settings.json",
                AuthMode = target.AuthRequired ? "env_var" : "local_placeholder",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = ToPrettyJson(settings) + "\n",
                ContentFormat = "json",
                Payload = settings,
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["settings"] = settings,
                    ["auto_compact_window"] = compactWindow,
                    ["peer_routing_header"] = "x-claude-code-request-class",
                    ["peer_routing_rules"] = ClaudeRequestClassRouting
                },
                Notes = new[] {
                    "ANTHROPIC_BASE_URL omits /v1 because Claude Code appends /v1/messages?beta=true.",
                    "CLAUDE_CODE_AUTO_COMPACT_WINDOW is scaled to 75% of context and clamped strictly below context."
                }
            };
        }

        internal static ConnectAppExport BuildOpenCodeExport(ConnectTarget target, bool? includeVdoNinjaMcp = null)
        {
            bool useMcp = includeVdoNinjaMcp ?? target.IncludeVdoNinjaMcp;
            int ctxLen = target.ContextLength;
            int outputLimit = ComputeOpenCodeOutputLimit(ctxLen, target.EffectiveMaxOutputTokens);
            string apiKey = target.AuthRequired ? "{env:" + target.ApiKeyEnv + "}" : LocalPlaceholderToken;

            var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["$schema"] = "https://opencode.ai/config.json",
                ["update"] = "disable",
                ["provider"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["arcane"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["npm"] = "@opencode/ai/providers/openai-compatible",
                        ["name"] = "Arcane Local",
                        ["options"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["baseURL"] = target.BaseV1,
                            ["apiKey"] = apiKey,
                            ["headerTimeout"] = 300000,
                            ["chunkTimeout"] = 900000,
                            ["encoding"] = "none"
                        },
                        ["compatibility"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["reasoningField"] = "reasoning_content",
                            ["requireReasoning"] = true,
                            ["requireSignature"] = false,
                            ["maxTokensField"] = "max_completion_tokens",
                            ["requireFinishReason"] = true,
                            ["streamUsage"] = true
                        },
                        ["models"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            [target.ModelId] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                ["name"] = target.ModelId,
                                ["tools"] = true,
                                ["reasoning"] = true,
                                ["limit"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                                    ["context"] = ctxLen,
                                    ["output"] = outputLimit
                                }
                            }
                        }
                    }
                },
                ["model"] = "arcane/" + target.ModelId
            };
            if (useMcp) {
                payload["mcp"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["vdoninja_core"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["type"] = "local",
                        ["command"] = new[] { "npx", "-y", "@vdoninja/mcp", "--tool-profile", "core" },
                        ["enabled"] = true,
                        ["codemode"] = true
                    }
                };
            }

            var headerLines = new List<string> {
                "// Target: ./opencode.jsonc or ~/.config/opencode/opencode.jsonc",
                "// Arcane runs on port " + target.Port.ToString(CultureInfo.InvariantCulture) + " (not auto-probed 11434/1234/8000) and requires explicit",
                "// tools: true + explicit context/output limits to prevent 200K fallback OOMs."
            };
            if (useMcp)
                headerLines.Add("// OpenCode v2 probes MCP 2026-07-28 (server/discover) and wraps tools via codemode.");
            headerLines.Add(ToPrettyJson(payload));
            headerLines.Add("");
            string jsonc = string.Join("\n", headerLines);

            return new ConnectAppExport {
                App = AppOpenCode,
                TargetPath = "opencode.jsonc",
                AuthMode = target.AuthRequired ? "env_var" : "local_placeholder",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = jsonc,
                ContentFormat = "jsonc",
                Payload = payload,
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["include_vdoninja_mcp"] = useMcp,
                    ["jsonc"] = jsonc,
                    ["parsed"] = payload
                },
                Notes = new[] {
                    "Configured for port " + target.Port.ToString(CultureInfo.InvariantCulture) + " with explicit tools=true and limit.output < context.",
                    "MCP server entries are opt-in (include_vdoninja_mcp)."
                }
            };
        }

        internal static ConnectAppExport BuildClineExport(ConnectTarget target)
        {
            string apiKey = target.AuthRequired ? "${" + target.ApiKeyEnv + "}" : LocalPlaceholderToken;
            var settings = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["cline.apiProvider"] = "openai",
                ["cline.openAiBaseUrl"] = target.BaseV1,
                ["cline.openAiApiKey"] = apiKey,
                ["cline.openAiModelId"] = target.ModelId,
                ["cline.useCompactPrompt"] = true,
                ["cline.enableNativeToolCalling"] = true,
                ["cline.reasoningEffort"] = "medium",
                ["cline.openAiModelInfo"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["maxTokens"] = target.EffectiveMaxOutputTokens,
                    ["contextWindow"] = target.ContextLength,
                    ["supportsImages"] = false,
                    ["supportsPromptCache"] = true,
                    ["supportsReasoningEffort"] = true
                }
            };
            string[] notes = {
                "ClinePass/Cline credits retire Jan 15, 2027 (Replit transition); local BYOK remains supported.",
                "Keep cline.useCompactPrompt=true so local <=64K context windows do not choke on full prompt.",
                "Cline isolates MCP servers in cline_mcp_settings.json rather than VS Code settings.json.",
                target.AuthRequired
                    ? "Export " + target.ApiKeyEnv + " or substitute your token when universal_server.py uses --auth-token-file."
                    : "Uses unauthenticated local placeholder 'arcane-local'; enable auth_required and set " + target.ApiKeyEnv + " if server uses --auth-token-file."
            };
            return new ConnectAppExport {
                App = AppCline,
                TargetPath = "~/.cline/data/settings/cline_settings.json",
                AuthMode = target.AuthRequired ? "env_var" : "local_placeholder",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = ToPrettyJson(settings) + "\n",
                ContentFormat = "json",
                Payload = settings,
                Notes = notes,
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["cline_mcp_settings_path"] = "~/.cline/data/settings/cline_mcp_settings.json",
                    ["settings"] = settings
                }
            };
        }

        internal static ConnectAppExport BuildOdysseusExport(ConnectTarget target, bool? honorThinkFalse = null)
        {
            bool useHonorThinkFalse = honorThinkFalse ?? target.HonorThinkFalse;
            var composeLines = new List<string> {
                "# Target: docker-compose.arcane.yml (used alongside Odysseus docker-compose.yml)",
                "# Example: COMPOSE_FILE=docker-compose.yml:docker-compose.arcane.yml docker compose up -d",
                "services:",
                "  odysseus:",
                "    environment:",
                "      APP_BIND: \"127.0.0.1\"",
                "      ARCANE_ENDPOINT_URL: \"" + target.OdysseusDockerV1 + "\""
            };
            if (target.AuthRequired)
                composeLines.Add("      " + target.ApiKeyEnv + ": \"${" + target.ApiKeyEnv + "}\"");
            composeLines.Add("    extra_hosts:");
            composeLines.Add("      - \"host.docker.internal:host-gateway\"");
            composeLines.Add("");
            string yaml = string.Join("\n", composeLines);

            var endpoints = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["primary_agent"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["name"] = "Arcane Ajax-9B",
                    ["base_url"] = target.OdysseusDockerV1,
                    ["model"] = "ajax-9b",
                    ["adapter"] = "ajax-adapter",
                    ["mmproj"] = "ajax-9b-mmproj",
                    ["chat_template_parser"] = "qwen3_coder",
                    ["kv_cache_dtype"] = "fp8",
                    ["context_length"] = Math.Max(target.ContextLength, 65536),
                    ["preserve_thinking"] = true,
                    ["reasoning_field"] = "reasoning_content",
                    ["honor_think_false_and_reasoning_effort_none"] = useHonorThinkFalse,
                    ["thinking_behavior_note"] =
                        "Arcane defaults to preserve_thinking=True; explicit think=false / " +
                        "reasoning_effort='none' suppression is opt-in and template/architecture-dependent " +
                        "(suppressed on nemochonk/muse/inkling/gemma4, and pre-closed " +
                        "<think>\\n\\n</think>\\n\\n on qwen35 only when supported by the chat template).",
                    ["accept_empty_optional_tool_args"] = true,
                    ["preserve_kv_prefix_after_tools"] = true
                },
                ["tool_router"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["name"] = "Arcane Ajax-Router",
                    ["base_url"] = target.OdysseusDockerV1,
                    ["model"] = "ajax-router-0.8b",
                    ["adapter"] = "ajax-router",
                    ["top_k_tools"] = 8,
                    ["total_tools_budget"] = 91
                }
            };

            return new ConnectAppExport {
                App = AppOdysseus,
                TargetPath = "docker-compose.arcane.yml",
                AuthMode = target.AuthRequired ? "env_var" : "none",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = yaml,
                ContentFormat = "yaml",
                Payload = endpoints,
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["version_target"] = "1.0.9",
                    ["docker_compose_override_yaml"] = yaml,
                    ["endpoints"] = endpoints
                },
                Notes = new[] {
                    "preserve_thinking defaults to true; honor_think_false_and_reasoning_effort_none is opt-in (default false)."
                }
            };
        }

        internal static ConnectAppExport BuildSsnExport(ConnectTarget target)
        {
            string ttsUrl = target.SsnTtsEndpoint;
            var queryParts = new[] {
                "session=YOUR_SESSION",
                "speech=en-US",
                "ttsprovider=customtts",
                "openaiendpoint=" + Uri.EscapeDataString(ttsUrl),
                "openaimodel=tts-1",
                "voiceopenai=af_bella",
                "openaiformat=wav",
                "openaispeed=1.0"
            };
            string dockUrl = "dock.html?" + string.Join("&", queryParts);
            var mcpPreset = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["mcpServers"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["vdoninja_core"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["command"] = "npx",
                        ["args"] = new[] { "-y", "@vdoninja/mcp", "--tool-profile", "core", "--read-only" },
                        ["env"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["VDON_MCP_TOOL_PROFILE"] = "core",
                            ["VDON_MCP_TOOL_COUNT"] = "9",
                            ["SSN_READ_ONLY"] = "true"
                        }
                    }
                },
                ["untrusted_chat_guard"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["profile"] = "core",
                    ["expected_tool_count"] = 9,
                    ["observer_role_only"] = true,
                    ["allow_controller_lease"] = false,
                    ["disable_coding_tools_on_chat_turn"] = true,
                    ["enable_censor_bot_prefilter"] = true,
                    ["max_input_chars"] = 1000
                }
            };
            string localhostTrap = (string.IsNullOrWhiteSpace(target.ObsLanHost) &&
                (string.Equals(target.Host, "127.0.0.1", StringComparison.Ordinal) ||
                 string.Equals(target.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
                ? "OBS on a second streaming PC cannot reach 127.0.0.1; pass --obs-lan-host <LAN_IP>."
                : "Using explicit OBS LAN host for multi-PC OBS Browser Source reachability.";

            var payload = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["app"] = AppSsn,
                ["ssapp_min_version"] = "0.4.40",
                ["ssapp_local_control_url"] = "http://127.0.0.1:17777",
                ["ssapp_ws_relay_url"] = "ws://127.0.0.1:3003",
                ["auth_mode"] = target.AuthRequired ? "env_var" : "none",
                ["api_key_env"] = target.ApiKeyEnv,
                ["llm_chat_endpoint"] = target.BaseV1 + "/chat/completions",
                ["tts_endpoint"] = ttsUrl,
                ["obs_dock_url"] = dockUrl,
                ["localhost_trap_warning"] = localhostTrap,
                ["required_extension_toggles"] = new[] {
                    "Enable remote API control of extension",
                    "Send chat messages to API server",
                    "Enable a consuming feature (Primary chat bot / Co-host / Translation)"
                },
                ["mcp_preset"] = mcpPreset
            };

            return new ConnectAppExport {
                App = AppSsn,
                TargetPath = "ssn.preset.json",
                AuthMode = target.AuthRequired ? "env_var" : "none",
                ApiKeyEnv = target.ApiKeyEnv,
                Content = ToPrettyJson(payload) + "\n",
                ContentFormat = "json",
                Payload = payload,
                Notes = new[] { localhostTrap },
                Metadata = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["ssapp_min_version"] = "0.4.40",
                    ["tts_endpoint"] = ttsUrl,
                    ["llm_chat_endpoint"] = target.BaseV1 + "/chat/completions",
                    ["obs_dock_url"] = dockUrl,
                    ["localhost_trap_warning"] = localhostTrap,
                    ["mcp_preset"] = mcpPreset
                }
            };
        }

        internal static Dictionary<string, object> RouteClaudeRequestClass(
            IDictionary<string, string> headers,
            IEnumerable<IDictionary<string, object>> peers = null)
        {
            var rules = ClaudeRequestClassRouting;
            string reqClass = "main";
            if (headers != null) {
                foreach (var kv in headers) {
                    if (string.Equals(kv.Key, "x-claude-code-request-class", StringComparison.OrdinalIgnoreCase)) {
                        string candidate = (kv.Value ?? "").Trim().ToLowerInvariant();
                        if (rules.ContainsKey(candidate)) reqClass = candidate;
                        break;
                    }
                }
            }
            var rule = rules[reqClass];
            IDictionary<string, object> chosenPeer = null;
            if (Equals(rule["prefer_peer"], true) && peers != null) {
                chosenPeer = peers
                    .Where(p =>
                        p != null &&
                        string.Equals(Json.Str(p, "status"), "idle", StringComparison.OrdinalIgnoreCase) &&
                        Json.Flag(p, "trusted") &&
                        !UnsafeBindRegex.IsMatch(Json.Str(p, "url") ?? ""))
                    .OrderBy(p => {
                        object qd = Json.Get(p, "queue_depth");
                        return (qd is int || qd is long) ? Convert.ToInt32(qd, CultureInfo.InvariantCulture) : 0;
                    })
                    .ThenBy(p => {
                        object rtt = Json.Get(p, "rtt_ms");
                        return (rtt is int || rtt is long || rtt is double || rtt is decimal)
                            ? Convert.ToDouble(rtt, CultureInfo.InvariantCulture)
                            : 9999.0;
                    })
                    .FirstOrDefault();
            }
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["request_class"] = reqClass,
                ["target"] = chosenPeer != null ? "p2p_peer" : "local",
                ["peer_id"] = chosenPeer != null ? Json.Str(chosenPeer, "peer_id") : "local-primary",
                ["priority"] = rule["priority"],
                ["preserve_thinking"] = rule["preserve_thinking"],
                ["tier"] = rule["tier"]
            };
        }

        internal static bool VerifyCodexSseKeepalives(string rawSse, out string reason)
        {
            int commentPings = 0;
            int jsonEvents = 0;
            var eventTypes = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rawLine in (rawSse ?? "").Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)) {
                string line = rawLine.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(":", StringComparison.Ordinal)) {
                    commentPings++;
                    continue;
                }
                if (line.StartsWith("data:", StringComparison.Ordinal)) {
                    string payload = line.Substring(5).Trim();
                    if (payload == "[DONE]") continue;
                    object obj;
                    try { obj = Json.Read(payload); }
                    catch (Exception ex) {
                        reason = "Invalid JSON SSE event: " + ex.Message;
                        return false;
                    }
                    if (obj is IDictionary<string, object> dict) {
                        jsonEvents++;
                        string evType = Json.Str(dict, "type");
                        if (!string.IsNullOrEmpty(evType)) eventTypes.Add(evType);
                    }
                }
            }
            bool onlyCommentPings = commentPings > 0 && jsonEvents == 0;
            bool hasCreated = eventTypes.Contains("response.created");
            bool hasCompleted = eventTypes.Contains("response.completed");
            bool hasDelta = eventTypes.Contains("response.output_text.delta") ||
                eventTypes.Contains("response.function_call_arguments.delta") ||
                eventTypes.Contains("response.custom_tool_call_input.delta") ||
                eventTypes.Contains("response.in_progress");
            if (onlyCommentPings) {
                reason = "SSE stream sent only ': ping' comments, which do NOT reset Codex stream_idle_timeout_ms.";
                return false;
            }
            if (!hasCreated || !hasCompleted || !hasDelta) {
                reason = "Incomplete /v1/responses SSE lifecycle: expected response.created, at least one JSON delta/in_progress heartbeat, and response.completed.";
                return false;
            }
            reason = "ok";
            return true;
        }

        internal static bool VerifySsnCorsPnaHeaders(IDictionary<string, string> headers, out string[] errors)
        {
            var errList = new List<string>();
            var norm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (headers != null) {
                foreach (var kv in headers)
                    norm[kv.Key] = (kv.Value ?? "").Trim();
            }
            if (!norm.TryGetValue("access-control-allow-origin", out string acao) || string.IsNullOrEmpty(acao))
                errList.Add("Missing Access-Control-Allow-Origin");

            norm.TryGetValue("access-control-allow-methods", out string methodsRaw);
            var methods = new HashSet<string>(
                (methodsRaw ?? "").Split(',').Select(m => m.Trim().ToUpperInvariant()).Where(m => m.Length > 0),
                StringComparer.Ordinal);
            if (!methods.Contains("POST")) errList.Add("Access-Control-Allow-Methods missing POST");
            if (!methods.Contains("OPTIONS")) errList.Add("Access-Control-Allow-Methods missing OPTIONS");

            norm.TryGetValue("access-control-allow-headers", out string allowHeadersRaw);
            var allowHeaders = new HashSet<string>(
                (allowHeadersRaw ?? "").Split(',').Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0),
                StringComparer.Ordinal);
            if (!allowHeaders.Contains("content-type") && !allowHeaders.Contains("*"))
                errList.Add("Access-Control-Allow-Headers must allow Content-Type (or *)");

            norm.TryGetValue("access-control-allow-private-network", out string pna);
            if (!string.Equals((pna ?? "").ToLowerInvariant(), "true", StringComparison.Ordinal))
                errList.Add("Access-Control-Allow-Private-Network must be 'true', got '" + (pna ?? "") + "'");

            errors = errList.ToArray();
            return errList.Count == 0;
        }

        public ConnectExporterBundle ExportAll(
            ConnectTarget target,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.Validate();

            var exports = new Dictionary<string, ConnectAppExport>(StringComparer.Ordinal) {
                [AppCodex] = BuildCodexExport(target, includeVdoNinjaMcp),
                [AppClaudeCode] = BuildClaudeCodeExport(target),
                [AppOpenCode] = BuildOpenCodeExport(target, includeVdoNinjaMcp),
                [AppCline] = BuildClineExport(target),
                [AppOdysseus] = BuildOdysseusExport(target, honorThinkFalse),
                [AppSsn] = BuildSsnExport(target)
            };

            var bundle = new ConnectExporterBundle {
                Source = "offline",
                SchemaVersion = 1,
                SecurityAuditPassed = true,
                BaseRoot = target.BaseRoot,
                BaseV1 = target.BaseV1,
                OllamaBaseUrl = target.BaseRoot,
                SupportedApps = SupportedApps.ToArray(),
                DroppedDeadApps = DroppedDeadApps.ToArray(),
                UniversalServerCliFlags = UniversalServerCliFlags,
                Exports = exports
            };
            AuditSecurity(bundle.ToPublicJsonObject(), "export_all");
            return bundle;
        }

        public ConnectAppExport ExportApp(
            string appId,
            ConnectTarget target,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            string norm = NormalizeAndValidateAppId(appId);
            var bundle = ExportAll(target, includeVdoNinjaMcp, honorThinkFalse);
            return bundle.Exports[norm];
        }

        internal static Uri BuildLiveExportersUri(Uri serverBaseUri, ConnectTarget target, string appId = null)
        {
            if (serverBaseUri == null) throw new ArgumentNullException(nameof(serverBaseUri));
            target.Validate();
            if (!serverBaseUri.IsAbsoluteUri)
                throw new ArgumentException("Server base URI must be absolute.", nameof(serverBaseUri));
            if (!string.Equals(serverBaseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(serverBaseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) {
                throw new ArgumentException("Server base URI must use http:// or https://.", nameof(serverBaseUri));
            }
            if (!string.IsNullOrEmpty(serverBaseUri.UserInfo))
                throw new ConnectSecurityAuditException("Server base URI must not embed userinfo credentials.");
            ConnectTarget.ValidateHost(serverBaseUri.Host, nameof(serverBaseUri));

            var pairs = new List<string> {
                "host=" + Uri.EscapeDataString(target.Host),
                "scheme=" + Uri.EscapeDataString(target.Scheme),
                "port=" + target.Port.ToString(CultureInfo.InvariantCulture),
                "model=" + Uri.EscapeDataString(target.ModelId),
                "context_length=" + target.ContextLength.ToString(CultureInfo.InvariantCulture),
                "max_output_tokens=" + target.EffectiveMaxOutputTokens.ToString(CultureInfo.InvariantCulture),
                "api_key_env=" + Uri.EscapeDataString(target.ApiKeyEnv),
                "docker_host_alias=" + Uri.EscapeDataString(target.DockerHostAlias)
            };
            if (!string.IsNullOrWhiteSpace(target.ObsLanHost))
                pairs.Add("obs_lan_host=" + Uri.EscapeDataString(target.ObsLanHost));
            if (!string.IsNullOrWhiteSpace(appId)) {
                string normApp = NormalizeAndValidateAppId(appId);
                pairs.Add("app=" + Uri.EscapeDataString(normApp));
            }
            var ub = new UriBuilder(serverBaseUri) {
                Path = ExportersEndpointPath,
                Query = string.Join("&", pairs),
                Fragment = ""
            };
            return ub.Uri;
        }

        static ConnectAppExport ParseLiveAppExport(string appKey, object rawObj, ConnectTarget target)
        {
            if (!(rawObj is IDictionary<string, object> dict))
                throw new InvalidDataException("Live exporter payload for '" + appKey + "' is not a JSON object.");

            string targetPath = Json.Str(dict, "target_path") ?? (appKey + ".json");
            string windowsPath = Json.Str(dict, "windows_path");
            string authMode = Json.Str(dict, "auth_mode") ?? "none";
            string apiKeyEnv = Json.Str(dict, "api_key_env") ?? target.ApiKeyEnv;
            string content = "";
            string contentFormat = "json";
            object payload = null;
            var meta = new Dictionary<string, object>(StringComparer.Ordinal);

            if (appKey == AppCodex) {
                content = Json.Str(dict, "toml") ?? "";
                contentFormat = "toml";
                meta["toml"] = content;
            } else if (appKey == AppClaudeCode) {
                payload = Json.Get(dict, "settings");
                content = payload != null ? ToPrettyJson(payload) + "\n" : "";
                contentFormat = "json";
                if (payload != null) meta["settings"] = payload;
                object hdr = Json.Get(dict, "peer_routing_header");
                if (hdr != null) meta["peer_routing_header"] = hdr;
                object rules = Json.Get(dict, "peer_routing_rules");
                if (rules != null) meta["peer_routing_rules"] = rules;
            } else if (appKey == AppOpenCode) {
                content = Json.Str(dict, "jsonc") ?? "";
                contentFormat = "jsonc";
                payload = Json.Get(dict, "parsed");
                meta["jsonc"] = content;
                if (payload != null) meta["parsed"] = payload;
            } else if (appKey == AppCline) {
                payload = Json.Get(dict, "settings");
                content = payload != null ? ToPrettyJson(payload) + "\n" : "";
                contentFormat = "json";
                if (payload != null) meta["settings"] = payload;
                string mcpPath = Json.Str(dict, "cline_mcp_settings_path");
                if (!string.IsNullOrEmpty(mcpPath)) meta["cline_mcp_settings_path"] = mcpPath;
            } else if (appKey == AppOdysseus) {
                content = Json.Str(dict, "docker_compose_override_yaml") ?? "";
                contentFormat = "yaml";
                payload = Json.Get(dict, "endpoints");
                meta["docker_compose_override_yaml"] = content;
                if (payload != null) meta["endpoints"] = payload;
                string vt = Json.Str(dict, "version_target");
                if (!string.IsNullOrEmpty(vt)) meta["version_target"] = vt;
            } else if (appKey == AppSsn) {
                payload = dict;
                content = ToPrettyJson(dict) + "\n";
                contentFormat = "json";
                foreach (var key in new[] { "ssapp_min_version", "tts_endpoint", "llm_chat_endpoint", "obs_dock_url", "localhost_trap_warning", "mcp_preset" }) {
                    object val = Json.Get(dict, key);
                    if (val != null) meta[key] = val;
                }
            }

            var notes = new List<string>();
            if (Json.Get(dict, "notes") is object[] rawNotes) {
                foreach (var n in rawNotes) {
                    if (n is string ns && !string.IsNullOrEmpty(ns)) notes.Add(ns);
                }
            }

            return new ConnectAppExport {
                App = appKey,
                TargetPath = targetPath,
                WindowsPath = windowsPath,
                AuthMode = authMode,
                ApiKeyEnv = apiKeyEnv,
                Content = content,
                ContentFormat = contentFormat,
                Payload = payload,
                Notes = notes.ToArray(),
                Metadata = meta
            };
        }

        internal static ConnectExporterBundle ParseLiveExportersJson(
            string json,
            ConnectTarget target,
            string liveUri,
            string requestedAppId = null)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("Live /v1/connect/exporters returned an empty body.");
            object rootObj = Json.Read(json);
            if (!(rootObj is IDictionary<string, object> root))
                throw new InvalidDataException("Live /v1/connect/exporters payload is not a JSON object.");

            AuditSecurity(root, "live_connect_exporters");

            string secAudit = Json.Str(root, "security_audit");
            if (!string.Equals(secAudit, "passed", StringComparison.OrdinalIgnoreCase))
                throw new ConnectSecurityAuditException("Live /v1/connect/exporters did not report security_audit=passed.");

            int schemaVer = 1;
            object rawSchema = Json.Get(root, "schema_version");
            if (rawSchema is int si) schemaVer = si;
            else if (rawSchema is long sl) schemaVer = (int)sl;

            string baseRoot = Json.Str(root, "base_root") ?? target.BaseRoot;
            string baseV1 = Json.Str(root, "base_v1") ?? target.BaseV1;
            string ollamaBase = Json.Str(root, "ollama_base_url") ?? baseRoot;

            var exports = new Dictionary<string, ConnectAppExport>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(requestedAppId)) {
                string normApp = NormalizeAndValidateAppId(requestedAppId);
                object presetObj = Json.Get(root, "preset") ?? Json.Get(root, normApp);
                if (presetObj == null)
                    throw new InvalidDataException("Live /v1/connect/exporters response missing preset for '" + normApp + "'.");
                exports[normApp] = ParseLiveAppExport(normApp, presetObj, target);
            } else {
                foreach (string app in SupportedApps) {
                    object appObj = Json.Get(root, app);
                    if (appObj != null)
                        exports[app] = ParseLiveAppExport(app, appObj, target);
                }
                if (exports.Count == 0)
                    throw new InvalidDataException("Live /v1/connect/exporters response contained no supported app presets.");
            }

            var flags = new Dictionary<string, object>(StringComparer.Ordinal);
            if (Json.Get(root, "server_flags") is IDictionary<string, object> rawFlags) {
                foreach (var kv in rawFlags) flags[kv.Key] = kv.Value;
            } else {
                flags = UniversalServerCliFlags;
            }

            return new ConnectExporterBundle {
                Source = "live",
                SchemaVersion = schemaVer,
                SecurityAuditPassed = true,
                BaseRoot = baseRoot,
                BaseV1 = baseV1,
                OllamaBaseUrl = ollamaBase,
                LiveEndpointUri = liveUri,
                SupportedApps = SupportedApps.ToArray(),
                DroppedDeadApps = DroppedDeadApps.ToArray(),
                UniversalServerCliFlags = flags,
                Exports = exports
            };
        }

        public async Task<ConnectExporterBundle> FetchLiveExportersAsync(
            Uri serverBaseUri,
            ConnectTarget target,
            string appId = null,
            CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref disposed) != 0)
                throw new ObjectDisposedException(nameof(ConnectExporterService));
            if (target == null) throw new ArgumentNullException(nameof(target));
            Uri uri = BuildLiveExportersUri(serverBaseUri, target, appId);

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
                timeoutCts.CancelAfter(requestTimeout);
                using (var req = new HttpRequestMessage(HttpMethod.Get, uri)) {
                    req.Headers.TryAddWithoutValidation("Accept", "application/json");
                    using (var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false)) {
                        if (!resp.IsSuccessStatusCode)
                            throw new HttpRequestException("GET /v1/connect/exporters returned HTTP " + ((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture) + ".");
                        if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > MaxLiveResponseBytes)
                            throw new InvalidDataException("Live /v1/connect/exporters response exceeded size limit.");
                        string body = await ReadBoundedStringAsync(resp.Content, MaxLiveResponseBytes, timeoutCts.Token).ConfigureAwait(false);
                        return ParseLiveExportersJson(body, target, uri.AbsoluteUri, appId);
                    }
                }
            }
        }

        static async Task<string> ReadBoundedStringAsync(HttpContent content, int maxBytes, CancellationToken ct)
        {
            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var ms = new MemoryStream()) {
                var buf = new byte[8192];
                int total = 0;
                int n;
                while ((n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0) {
                    total += n;
                    if (total > maxBytes)
                        throw new InvalidDataException("Live /v1/connect/exporters response exceeded " + maxBytes.ToString(CultureInfo.InvariantCulture) + " bytes.");
                    ms.Write(buf, 0, n);
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public async Task<ConnectExporterBundle> ExportWithFallbackAsync(
            Uri serverBaseUri,
            ConnectTarget target,
            string appId = null,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null,
            CancellationToken cancellationToken = default)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            // Always fail-closed on invalid target / wildcard host / dropped dead app before attempting I/O or fallback.
            target.Validate();
            string normApp = string.IsNullOrWhiteSpace(appId) ? null : NormalizeAndValidateAppId(appId);

            string fallbackReason = null;
            if (serverBaseUri != null) {
                // Validate serverBaseUri fail-closed as well.
                BuildLiveExportersUri(serverBaseUri, target, normApp);
                try {
                    return await FetchLiveExportersAsync(serverBaseUri, target, normApp, cancellationToken).ConfigureAwait(false);
                } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                    throw;
                } catch (Exception ex) {
                    fallbackReason = ex.Message;
                }
            } else {
                fallbackReason = "Server base URI not supplied; using offline C# exporters.";
            }

            var offline = ExportAll(target, includeVdoNinjaMcp, honorThinkFalse);
            offline.Source = "offline_fallback";
            offline.FallbackReason = fallbackReason;
            if (normApp != null) {
                offline.Exports = new Dictionary<string, ConnectAppExport>(StringComparer.Ordinal) {
                    [normApp] = offline.Exports[normApp]
                };
            }
            return offline;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            if (ownsClient) {
                try { httpClient.Dispose(); } catch { }
            }
        }
    }
}
