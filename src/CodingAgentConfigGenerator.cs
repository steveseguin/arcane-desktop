using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed class CodingAgentConfigBundle
    {
        internal string AgentId { get; set; }
        internal string DisplayName { get; set; }
        internal string Protocol { get; set; }
        internal string EndpointPath { get; set; }
        internal string BaseUrl { get; set; }
        internal string ModelId { get; set; }
        internal string PlaceholderToken { get; set; }
        internal Dictionary<string, string> EnvironmentVariables { get; set; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
        internal string BashSnippet { get; set; }
        internal string PowerShellSnippet { get; set; }
        internal string ConfigFileName { get; set; }
        internal string ConfigFileContent { get; set; }
        internal string Notes { get; set; }
    }

    // Pure non-UI generator for ready-to-paste local coding-agent endpoint configurations
    // (Claude Code, Codex CLI, OpenCode, Cursor) bound to Arcane Desktop's local port and active model ID.
    // Synchronized with b70-optimization-lab/docs/coding-agents.md; emits zero hardcoded real secrets.
    internal static class CodingAgentConfigGenerator
    {
        internal const string ClaudeCode = "claude-code";
        internal const string CodexCli = "codex-cli";
        internal const string OpenCode = "opencode";
        internal const string Cursor = "cursor";

        internal const string LocalPlaceholderToken = "arcane-local";

        static readonly Regex SafeHostPattern = new Regex(
            @"^[A-Za-z0-9.\-:]+\z",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex SafeModelPattern = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9._:/@-]{0,127}\z",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static string NormalizeHost(string host)
        {
            string h = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim();
            if (h.IndexOf("://", StringComparison.Ordinal) >= 0 || h.IndexOf('/') >= 0 || !SafeHostPattern.IsMatch(h))
                throw new ArgumentException("Host must be a plain hostname or IP literal without scheme or path.", nameof(host));
            UriHostNameType kind = Uri.CheckHostName(h);
            if (kind == UriHostNameType.Unknown ||
                (h.IndexOf(':') >= 0 && kind != UriHostNameType.IPv6) ||
                (kind == UriHostNameType.Dns && (h[0] == '-' || h[0] == '.' || h[h.Length - 1] == '-' || h[h.Length - 1] == '.')))
                throw new ArgumentException("Host must be a valid hostname or IP literal without port, scheme, or path.", nameof(host));
            return h;
        }

        internal static int ValidatePort(int port)
        {
            if (port < 1 || port > 65535)
                throw new ArgumentOutOfRangeException(nameof(port), "Port must be in 1..65535.");
            return port;
        }

        internal static string ValidateModelId(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId))
                throw new ArgumentException("Active model ID is required.", nameof(modelId));
            string trimmed = modelId.Trim();
            if (!SafeModelPattern.IsMatch(trimmed))
                throw new ArgumentException("Model ID contains unsupported or unsafe characters.", nameof(modelId));
            return trimmed;
        }

        static string FormatOrigin(string host, int port)
        {
            string authorityHost = host.Contains(":") && !host.StartsWith("[", StringComparison.Ordinal)
                ? "[" + host + "]"
                : host;
            return "http://" + authorityHost + ":" + port.ToString(CultureInfo.InvariantCulture);
        }

        internal static CodingAgentConfigBundle Generate(
            string agentId,
            int port,
            string modelId,
            string host = "127.0.0.1")
        {
            if (string.IsNullOrWhiteSpace(agentId))
                throw new ArgumentException("Agent ID is required.", nameof(agentId));

            string safeHost = NormalizeHost(host);
            int safePort = ValidatePort(port);
            string safeModel = ValidateModelId(modelId);
            string origin = FormatOrigin(safeHost, safePort);
            string v1Base = origin + "/v1";

            switch (agentId.Trim().ToLowerInvariant()) {
                case ClaudeCode:
                case "claude":
                    return BuildClaudeCode(origin, safeModel);
                case CodexCli:
                case "codex":
                    return BuildCodexCli(v1Base, safeModel);
                case OpenCode:
                    return BuildOpenCode(v1Base, safeModel);
                case Cursor:
                    return BuildCursor(v1Base, safeModel);
                default:
                    throw new ArgumentException("Unknown coding agent target: '" + agentId + "'.", nameof(agentId));
            }
        }

        internal static CodingAgentConfigBundle[] GenerateAll(
            int port,
            string modelId,
            string host = "127.0.0.1")
        {
            return new[] {
                Generate(ClaudeCode, port, modelId, host),
                Generate(CodexCli, port, modelId, host),
                Generate(OpenCode, port, modelId, host),
                Generate(Cursor, port, modelId, host)
            };
        }

        static CodingAgentConfigBundle BuildClaudeCode(string origin, string modelId)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["ANTHROPIC_BASE_URL"] = origin,
                ["ANTHROPIC_AUTH_TOKEN"] = LocalPlaceholderToken,
                ["ANTHROPIC_MODEL"] = modelId
            };
            string bash =
                "export ANTHROPIC_BASE_URL=\"" + origin + "\"\n" +
                "export ANTHROPIC_AUTH_TOKEN=\"" + LocalPlaceholderToken + "\"\n" +
                "claude --model " + modelId;
            string ps =
                "$env:ANTHROPIC_BASE_URL = \"" + origin + "\"\n" +
                "$env:ANTHROPIC_AUTH_TOKEN = \"" + LocalPlaceholderToken + "\"\n" +
                "claude --model " + modelId;
            string settingsJson = Json.Write(new {
                env = new Dictionary<string, object> {
                    ["ANTHROPIC_BASE_URL"] = origin,
                    ["ANTHROPIC_AUTH_TOKEN"] = LocalPlaceholderToken,
                    ["ANTHROPIC_MODEL"] = modelId
                }
            });
            return new CodingAgentConfigBundle {
                AgentId = ClaudeCode,
                DisplayName = "Claude Code",
                Protocol = "Anthropic Messages",
                EndpointPath = "/v1/messages",
                BaseUrl = origin,
                ModelId = modelId,
                PlaceholderToken = LocalPlaceholderToken,
                EnvironmentVariables = env,
                BashSnippet = bash,
                PowerShellSnippet = ps,
                ConfigFileName = ".claude/settings.local.json",
                ConfigFileContent = settingsJson,
                Notes = "Points Claude Code at Arcane's Anthropic Messages endpoint (/v1/messages) with a local placeholder token."
            };
        }

        static CodingAgentConfigBundle BuildCodexCli(string v1Base, string modelId)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["OPENAI_BASE_URL"] = v1Base,
                ["OPENAI_API_KEY"] = LocalPlaceholderToken
            };
            string bash =
                "export OPENAI_BASE_URL=\"" + v1Base + "\"\n" +
                "export OPENAI_API_KEY=\"" + LocalPlaceholderToken + "\"\n" +
                "codex -m " + modelId;
            string ps =
                "$env:OPENAI_BASE_URL = \"" + v1Base + "\"\n" +
                "$env:OPENAI_API_KEY = \"" + LocalPlaceholderToken + "\"\n" +
                "codex -m " + modelId;
            string configToml =
                "model = \"" + modelId + "\"\n" +
                "model_provider = \"arcane\"\n\n" +
                "[model_providers.arcane]\n" +
                "name = \"Arcane Local\"\n" +
                "base_url = \"" + v1Base + "\"\n" +
                "env_key = \"OPENAI_API_KEY\"\n" +
                "wire_api = \"responses\"\n";
            return new CodingAgentConfigBundle {
                AgentId = CodexCli,
                DisplayName = "Codex CLI",
                Protocol = "OpenAI Responses",
                EndpointPath = "/v1/responses",
                BaseUrl = v1Base,
                ModelId = modelId,
                PlaceholderToken = LocalPlaceholderToken,
                EnvironmentVariables = env,
                BashSnippet = bash,
                PowerShellSnippet = ps,
                ConfigFileName = ".codex/config.toml",
                ConfigFileContent = configToml,
                Notes = "Points Codex CLI at Arcane's OpenAI Responses endpoint (/v1/responses) using env_key=OPENAI_API_KEY (no embedded secret)."
            };
        }

        static CodingAgentConfigBundle BuildOpenCode(string v1Base, string modelId)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["OPENAI_BASE_URL"] = v1Base,
                ["OPENAI_API_KEY"] = LocalPlaceholderToken
            };
            string bash =
                "export OPENAI_BASE_URL=\"" + v1Base + "\"\n" +
                "export OPENAI_API_KEY=\"" + LocalPlaceholderToken + "\"\n" +
                "opencode";
            string ps =
                "$env:OPENAI_BASE_URL = \"" + v1Base + "\"\n" +
                "$env:OPENAI_API_KEY = \"" + LocalPlaceholderToken + "\"\n" +
                "opencode";
            var opencodeJson = Json.Write(new Dictionary<string, object> {
                ["$schema"] = "https://opencode.ai/config.json",
                ["model"] = "arcane/" + modelId,
                ["provider"] = new Dictionary<string, object> {
                    ["arcane"] = new Dictionary<string, object> {
                        ["npm"] = "@ai-sdk/openai-compatible",
                        ["name"] = "Arcane Local",
                        ["options"] = new Dictionary<string, object> {
                            ["baseURL"] = v1Base,
                            ["apiKey"] = "{env:OPENAI_API_KEY}"
                        },
                        ["models"] = new Dictionary<string, object> {
                            [modelId] = new Dictionary<string, object> {
                                ["name"] = modelId
                            }
                        }
                    }
                }
            });
            return new CodingAgentConfigBundle {
                AgentId = OpenCode,
                DisplayName = "OpenCode",
                Protocol = "OpenAI Chat Completions",
                EndpointPath = "/v1/chat/completions",
                BaseUrl = v1Base,
                ModelId = modelId,
                PlaceholderToken = LocalPlaceholderToken,
                EnvironmentVariables = env,
                BashSnippet = bash,
                PowerShellSnippet = ps,
                ConfigFileName = "opencode.json",
                ConfigFileContent = opencodeJson,
                Notes = "Points OpenCode at Arcane's OpenAI-compatible endpoint (/v1/chat/completions); reads key via {env:OPENAI_API_KEY}."
            };
        }

        static CodingAgentConfigBundle BuildCursor(string v1Base, string modelId)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["OPENAI_BASE_URL"] = v1Base,
                ["OPENAI_API_KEY"] = LocalPlaceholderToken
            };
            string bash =
                "# Cursor Settings -> Models -> OpenAI API Key\n" +
                "# Override OpenAI Base URL: " + v1Base + "\n" +
                "# API Key (local placeholder): " + LocalPlaceholderToken + "\n" +
                "# Custom Model ID: " + modelId;
            string ps = bash;
            var cursorJson = Json.Write(new Dictionary<string, object> {
                ["openaiBaseUrl"] = v1Base,
                ["apiKeyPlaceholder"] = LocalPlaceholderToken,
                ["model"] = modelId,
                ["endpoint"] = "/v1/chat/completions"
            });
            return new CodingAgentConfigBundle {
                AgentId = Cursor,
                DisplayName = "Cursor",
                Protocol = "OpenAI Chat Completions",
                EndpointPath = "/v1/chat/completions",
                BaseUrl = v1Base,
                ModelId = modelId,
                PlaceholderToken = LocalPlaceholderToken,
                EnvironmentVariables = env,
                BashSnippet = bash,
                PowerShellSnippet = ps,
                ConfigFileName = "cursor-arcane-endpoint.json",
                ConfigFileContent = cursorJson,
                Notes = "In Cursor Settings -> Models -> OpenAI API Key, set Override OpenAI Base URL to " + v1Base + ", key to " + LocalPlaceholderToken + ", and add model " + modelId + "."
            };
        }
    }
}
