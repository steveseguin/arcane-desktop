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
    sealed class MockConnectExportersHandler : HttpMessageHandler
    {
        internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> OnSend;
        internal int Calls;
        internal Uri LastUri;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUri = request.RequestUri;
            if (OnSend != null) return OnSend(request, cancellationToken);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    static Dictionary<string, string> SnapshotTreeState(string rootDir)
    {
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(rootDir)) return state;
        foreach (string dir in Directory.GetDirectories(rootDir, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            state["D:" + dir] = "dir";
        foreach (string file in Directory.GetFiles(rootDir, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
            byte[] data = File.ReadAllBytes(file);
            state["F:" + file] = data.Length + ":" + ComputeSha256Hex(data);
        }
        return state;
    }

    static async Task CheckTrackM1Backend()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "arcane-m1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try {
            // ===================================================================
            // 1. ZeroDupImportPlanService: catalog + v2 match, GiB savings, read-only
            // ===================================================================
            string ollamaDir = Path.Combine(tmpDir, "ollama");
            string lmStudioDir = Path.Combine(tmpDir, "lmstudio");
            string hfDir = Path.Combine(tmpDir, "hf_hub");
            string refDir = Path.Combine(tmpDir, "refs_should_not_exist");
            Directory.CreateDirectory(Path.Combine(ollamaDir, "blobs"));
            Directory.CreateDirectory(Path.Combine(ollamaDir, "manifests", "registry.ollama.ai", "library", "ajax"));
            Directory.CreateDirectory(Path.Combine(lmStudioDir, "pewdsiepie", "Ajax-9B-GGUF"));
            string hfSnap = Path.Combine(hfDir, "models--custom--v2-model", "snapshots", "abcdef123456");
            string hfBlobs = Path.Combine(hfDir, "models--custom--v2-model", "blobs");
            Directory.CreateDirectory(hfSnap);
            Directory.CreateDirectory(hfBlobs);

            // Identical GGUF in BOTH .ollama and .lmstudio matching Catalog "ajax-9b" by filename (and deduplicated across caches).
            byte[] ajaxBytes = BuildTestGgufBytes("qwen35", "Ajax-9B", paddingBytes: 4096);
            string ajaxSha = ComputeSha256Hex(ajaxBytes);
            string ollamaBlobPath = Path.Combine(ollamaDir, "blobs", "sha256-" + ajaxSha);
            File.WriteAllBytes(ollamaBlobPath, ajaxBytes);
            string ollamaManifestDir = Path.Combine(ollamaDir, "manifests", "registry.ollama.ai", "library", "ajax");
            File.WriteAllText(Path.Combine(ollamaManifestDir, "latest"), Json.Write(new {
                schemaVersion = 2,
                layers = new object[] {
                    new {
                        mediaType = "application/vnd.ollama.image.model",
                        digest = "sha256:" + ajaxSha,
                        size = ajaxBytes.Length
                    }
                }
            }));

            string lmsAjaxPath = Path.Combine(lmStudioDir, "pewdsiepie", "Ajax-9B-GGUF", "ajax-base-Q4_K_M.gguf");
            File.WriteAllBytes(lmsAjaxPath, ajaxBytes);
            // Companion LoRA matching Catalog "ajax-9b" mandatory adapter by filename.
            byte[] loraBytes = BuildTestGgufBytes("qwen35", "ajax-adapter", paddingBytes: 512);
            string lmsLoraPath = Path.Combine(lmStudioDir, "pewdsiepie", "Ajax-9B-GGUF", "ajax-adapter-f32.gguf");
            File.WriteAllBytes(lmsLoraPath, loraBytes);

            // HF Hub GGUF matching a CatalogV2Document entry by exact SHA-256!
            byte[] v2Bytes = BuildTestGgufBytes("gemma4", "gemma-4-e4b", paddingBytes: 2048);
            string v2Sha = ComputeSha256Hex(v2Bytes);
            string hfBlobPath = Path.Combine(hfBlobs, v2Sha);
            File.WriteAllBytes(hfBlobPath, v2Bytes);
            string hfModelPath = Path.Combine(hfSnap, "gemma-4-e4b-local.gguf");
            // Create a direct file copy in snapshot (works without Developer Mode symlink rights).
            File.WriteAllBytes(hfModelPath, v2Bytes);

            // Unmatched GGUF in LM Studio.
            byte[] unknownBytes = BuildTestGgufBytes("llama", "my-custom-tune", paddingBytes: 1024);
            string lmsUnknownDir = Path.Combine(lmStudioDir, "local", "Custom");
            Directory.CreateDirectory(lmsUnknownDir);
            File.WriteAllBytes(Path.Combine(lmsUnknownDir, "my-custom-tune-Q4_K_M.gguf"), unknownBytes);

            string v2Json = Json.Write(new {
                schema = "arcane.catalog.v2",
                schema_version = 2,
                catalog_id = "m1-test-catalog",
                models = new object[] {
                    new {
                        id = "gemma-4-e4b-v2",
                        name = "Gemma 4 E4B (Catalog v2)",
                        architecture = "gemma4",
                        url = "https://huggingface.co/google/gemma-4-E4B-it-GGUF/resolve/main/gemma-4-e4b-it-Q8_0.gguf",
                        sha256 = v2Sha,
                        quantization = "Q8_0",
                        vram_mb = 8192,
                        context_length = 16384,
                        size_bytes = v2Bytes.Length
                    }
                }
            });
            var v2Load = new CatalogV2LoaderService().LoadFromJson(v2Json, "m1-test");
            Check(v2Load.Success && v2Load.Document != null, "M1 ZeroDup: test CatalogV2Document loads cleanly");

            var scanOpts = new LocalModelCacheScanOptions {
                Roots = new[] {
                    new LocalModelCacheRoot { Source = "ollama", Path = ollamaDir },
                    new LocalModelCacheRoot { Source = "lmstudio", Path = lmStudioDir },
                    new LocalModelCacheRoot { Source = "huggingface", Path = hfDir }
                },
                ReferenceDirectory = refDir,
                HashMode = "full"
            };

            var treeBefore = SnapshotTreeState(tmpDir);
            IZeroDupImportPlanService zeroDupSvc = new ZeroDupImportPlanService();
            var plan = zeroDupSvc.BuildImportPlan(scanOpts, v2Load.Document);
            var treeAfter = SnapshotTreeState(tmpDir);

            Check(treeBefore.Count == treeAfter.Count &&
                treeBefore.All(kv => treeAfter.TryGetValue(kv.Key, out string v) && v == kv.Value) &&
                !Directory.Exists(refDir),
                "M1 ZeroDup: BuildImportPlan is strictly read-only (zero disk writes, ReferenceDirectory not created)");

            Check(plan.ReadOnly && !plan.ModifiedFiles && plan.RequiresExplicitUserApproval &&
                plan.SchemaVersion == ZeroDupImportPlan.Schema &&
                plan.Items.All(i => i.Action == "read_only_plan"),
                "M1 ZeroDup: plan flags ReadOnly=true, ModifiedFiles=false, RequiresExplicitUserApproval=true");

            var ajaxMatches = plan.Items.Where(i => i.Role == "model" && i.Match.MatchedId == "ajax-9b").ToArray();
            var v2Match = plan.Items.FirstOrDefault(i => i.Role == "model" && i.Match.MatchedId == "gemma-4-e4b-v2");
            var loraMatch = plan.Items.FirstOrDefault(i => (i.Role == "adapter" || i.Role == "lora") && i.Match.MatchedId == "ajax-9b");
            var unmatchedItem = plan.Items.FirstOrDefault(i => !i.Match.IsMatched);

            Check(ajaxMatches.Length == 2 &&
                ajaxMatches.All(m => m.Match.MatchedSource == "catalog") &&
                ajaxMatches.Any(m => m.CacheSource == "ollama") &&
                ajaxMatches.Any(m => m.CacheSource == "lmstudio") &&
                ajaxMatches.Any(m => m.Match.MatchMethod == "duplicate_group") &&
                ajaxMatches.Count(m => m.DownloadBytesSavedIfReused == ajaxBytes.Length) == 1 &&
                ajaxMatches.Count(m => m.IsDuplicate) == 1,
                "M1 ZeroDup: duplicate ajax-9b across .ollama + .lmstudio propagates match, counts download savings ONCE, and flags duplicate");

            Check(v2Match != null &&
                v2Match.Match.MatchedSource == "catalog_v2" &&
                v2Match.Match.MatchMethod == "sha256" &&
                v2Match.Match.Sha256Verified &&
                v2Match.DownloadBytesSavedIfReused == v2Bytes.Length,
                "M1 ZeroDup: HF Hub GGUF matches CatalogV2Document by exact SHA-256");

            Check(loraMatch != null && loraMatch.Match.MatchedSource == "catalog" &&
                loraMatch.Match.MatchedRole == "lora" &&
                loraMatch.DownloadBytesSavedIfReused == loraBytes.Length,
                "M1 ZeroDup: companion ajax-adapter-f32.gguf matches Catalog ajax-9b LoRA artifact");

            Check(unmatchedItem != null && unmatchedItem.Match.MatchedSource == "unmatched" &&
                unmatchedItem.DownloadBytesSavedIfReused == 0,
                "M1 ZeroDup: unmatched local GGUF appears as unmatched with 0 download savings");

            long expectedDownloadSaved = ajaxBytes.Length + loraBytes.Length + v2Bytes.Length;
            Check(plan.Summary.DownloadBytesSaved == expectedDownloadSaved &&
                Math.Abs(plan.Summary.DownloadGiBSaved - Math.Round(expectedDownloadSaved / 1073741824.0, 4)) < 1e-9 &&
                plan.Summary.DuplicateReclaimableBytes >= ajaxBytes.Length &&
                plan.Summary.CombinedBytesSaved == plan.Summary.DownloadBytesSaved + plan.Summary.DuplicateReclaimableBytes,
                "M1 ZeroDup: exact DownloadBytesSaved, binary GiB conversion, DuplicateReclaimableBytes, and CombinedBytesSaved match");

            var matchedOnlyPlan = zeroDupSvc.BuildImportPlan(scanOpts, v2Load.Document, new ZeroDupImportPlanOptions {
                IncludeUnmatchedModels = false
            });
            Check(matchedOnlyPlan.Items.All(i => i.Match.IsMatched),
                "M1 ZeroDup: IncludeUnmatchedModels=false excludes unmatched items");

            // DesktopReadinessService + SystemReadinessSnapshot JSON wiring
            IDesktopReadinessService readiness = new DesktopReadinessService(new MockFitChecker(), new MockDoctorProbe(), zeroDupSvc);
            var wiredPlan = readiness.BuildZeroDupImportPlan(scanOpts, v2Load.Document);
            var snapWithPlan = new SystemReadinessSnapshot { ZeroDupImportPlan = wiredPlan };
            string snapJson = Json.Write(snapWithPlan.ToPublicJsonObject());
            Check(wiredPlan.Summary.DownloadBytesSaved == expectedDownloadSaved &&
                snapJson.Contains("\"zero_dup_import_plan\"") &&
                snapJson.Contains("\"requires_explicit_user_approval\":true"),
                "M1 ZeroDup: DesktopReadinessService and SystemReadinessSnapshot expose zero_dup_import_plan JSON cleanly");

            // ===================================================================
            // 2. ConnectExporterService: 6 active apps, dead-app exclusion, security, live+fallback
            // ===================================================================
            IConnectExporterService exporter = new ConnectExporterService();
            Check(ConnectExporterService.SupportedApps.Length == 6 &&
                !ConnectExporterService.SupportedApps.Contains("roo_code") &&
                !ConnectExporterService.SupportedApps.Contains("continue") &&
                ConnectExporterService.DroppedDeadApps.Contains("roo_code") &&
                ConnectExporterService.DroppedDeadApps.Contains("continue"),
                "M1 Connect: SupportedApps has exactly 6 active apps and drops dead roo_code/continue");

            var target18005 = new ConnectTarget {
                Host = "127.0.0.1",
                Port = 18005,
                ModelId = "agent-venus-35ba3b",
                ContextLength = 8192
            };
            var bundleOff = exporter.ExportAll(target18005);
            Check(bundleOff.Source == "offline" &&
                bundleOff.SecurityAuditPassed &&
                bundleOff.BaseRoot == "http://127.0.0.1:18005" &&
                bundleOff.BaseV1 == "http://127.0.0.1:18005/v1" &&
                bundleOff.Exports.Count == 6,
                "M1 Connect: ExportAll generates all 6 audited configs at port=18005, ctx=8192");

            // Codex (auth off, MCP off)
            string codexOff = bundleOff.Codex.Content;
            Check(codexOff.Contains("base_url = \"http://127.0.0.1:18005/v1\"") &&
                codexOff.Contains("wire_api = \"responses\"") &&
                codexOff.Contains("# env_key = \"ARCANE_API_KEY\"") &&
                !codexOff.Contains("\nenv_key = \"ARCANE_API_KEY\"") &&
                !codexOff.Contains("[mcp_servers.vdoninja_core]") &&
                !codexOff.Contains("\"npx\""),
                "M1 Connect Codex: unauth comments env_key and omits npx MCP by default");

            // Claude Code (auth off, NO /v1, dynamic compact window)
            var claudeEnvOff = Json.Get(bundleOff.ClaudeCode.Payload, "env");
            Check(Json.Str(claudeEnvOff, "ANTHROPIC_BASE_URL") == "http://127.0.0.1:18005" &&
                !Json.Str(claudeEnvOff, "ANTHROPIC_BASE_URL").EndsWith("/v1", StringComparison.Ordinal) &&
                Json.Str(claudeEnvOff, "ANTHROPIC_AUTH_TOKEN") == "arcane-local" &&
                Json.Str(claudeEnvOff, "ANTHROPIC_AUTH_TOKEN") != "ARCANE_API_KEY" &&
                Json.Str(claudeEnvOff, "CLAUDE_CODE_AUTO_COMPACT_WINDOW") == "6144" &&
                ConnectExporterService.ComputeClaudeAutoCompactWindow(2048) == 1536 &&
                ConnectExporterService.ComputeClaudeAutoCompactWindow(262144) == 100000,
                "M1 Connect Claude Code: NO /v1, arcane-local placeholder, dynamic CLAUDE_CODE_AUTO_COMPACT_WINDOW clamped < ctx");

            // OpenCode (dynamic port comment, stripped JSONC parses cleanly, limit.output < context, MCP off)
            string ocJsoncOff = bundleOff.OpenCode.Content;
            var ocParsedOff = Json.Read(ConnectExporterService.StripJsoncComments(ocJsoncOff));
            var ocArcane = Json.Get(Json.Get(ocParsedOff, "provider"), "arcane");
            var ocOptions = Json.Get(ocArcane, "options");
            var ocLimit = Json.Get(Json.Get(Json.Get(ocArcane, "models"), "agent-venus-35ba3b"), "limit");
            Check(ocJsoncOff.Contains("Arcane runs on port 18005") &&
                !ocJsoncOff.Contains("port 8001") &&
                Json.Str(ocOptions, "baseURL") == "http://127.0.0.1:18005/v1" &&
                Json.Str(ocOptions, "apiKey") == "arcane-local" &&
                Equals(Json.Get(ocLimit, "context"), 8192) &&
                Equals(Json.Get(ocLimit, "output"), 4096) &&
                ConnectExporterService.ComputeOpenCodeOutputLimit(512, 16384) == 256 &&
                Json.Get(ocParsedOff, "mcp") == null &&
                !ocJsoncOff.Contains("\"npx\""),
                "M1 Connect OpenCode: dynamic port 18005 comment, arcane-local, limit.output=4096 < 8192, no npx MCP by default");

            // Cline (auth off)
            Check(Json.Str(bundleOff.Cline.Payload, "cline.openAiBaseUrl") == "http://127.0.0.1:18005/v1" &&
                Json.Str(bundleOff.Cline.Payload, "cline.openAiApiKey") == "arcane-local" &&
                Equals(Json.Get(bundleOff.Cline.Payload, "cline.useCompactPrompt"), true),
                "M1 Connect Cline: unauth uses arcane-local and compact prompt");

            // Odysseus (preserve_thinking=true, honor_think_false=false default, auth off)
            var odyPrimaryOff = Json.Get(bundleOff.Odysseus.Payload, "primary_agent");
            Check(Equals(Json.Get(odyPrimaryOff, "preserve_thinking"), true) &&
                Equals(Json.Get(odyPrimaryOff, "honor_think_false_and_reasoning_effort_none"), false) &&
                bundleOff.Odysseus.Content.Contains("http://host.docker.internal:18005/v1") &&
                !bundleOff.Odysseus.Content.Contains("ARCANE_API_KEY:"),
                "M1 Connect Odysseus: preserve_thinking=true, opt-in honor_think_false=false, auth omitted");

            // SSN (guarded 9-tool read-only preset + localhost warning)
            var ssnGuard = Json.Get(Json.Get(bundleOff.Ssn.Payload, "mcp_preset"), "untrusted_chat_guard");
            Check(Json.Str(bundleOff.Ssn.Payload, "tts_endpoint") == "http://127.0.0.1:18005/v1/audio/speech" &&
                Equals(Json.Get(ssnGuard, "expected_tool_count"), 9) &&
                Equals(Json.Get(ssnGuard, "observer_role_only"), true) &&
                Equals(Json.Get(ssnGuard, "allow_controller_lease"), false),
                "M1 Connect SSN: guarded 9-tool core read-only preset and port 18005 TTS URL");

            // Auth ON + IncludeVdoNinjaMcp ON + HonorThinkFalse ON
            var targetOn = new ConnectTarget {
                Host = "127.0.0.1",
                Port = 18005,
                ModelId = "agent-venus-35ba3b",
                ContextLength = 8192,
                AuthRequired = true,
                IncludeVdoNinjaMcp = true,
                HonorThinkFalse = true,
                ObsLanHost = "192.168.1.50"
            };
            var bundleOn = exporter.ExportAll(targetOn);
            var claudeEnvOn = Json.Get(bundleOn.ClaudeCode.Payload, "env");
            var ocParsedOn = Json.Read(ConnectExporterService.StripJsoncComments(bundleOn.OpenCode.Content));
            var ocArcaneOn = Json.Get(Json.Get(ocParsedOn, "provider"), "arcane");
            var odyPrimaryOn = Json.Get(bundleOn.Odysseus.Payload, "primary_agent");
            Check(bundleOn.Codex.Content.Contains("\nenv_key = \"ARCANE_API_KEY\"") &&
                bundleOn.Codex.Content.Contains("[mcp_servers.vdoninja_core]") &&
                Json.Str(claudeEnvOn, "ANTHROPIC_AUTH_TOKEN") == "${ARCANE_API_KEY}" &&
                Json.Str(Json.Get(ocArcaneOn, "options"), "apiKey") == "{env:ARCANE_API_KEY}" &&
                Json.Get(ocParsedOn, "mcp") != null &&
                Json.Str(bundleOn.Cline.Payload, "cline.openAiApiKey") == "${ARCANE_API_KEY}" &&
                bundleOn.Odysseus.Content.Contains("ARCANE_API_KEY: \"${ARCANE_API_KEY}\"") &&
                Equals(Json.Get(odyPrimaryOn, "honor_think_false_and_reasoning_effort_none"), true) &&
                Json.Str(bundleOn.Ssn.Payload, "tts_endpoint") == "http://192.168.1.50:18005/v1/audio/speech",
                "M1 Connect Auth/MCP/HonorThinkFalse ON: all opt-in flags and env refs emit cleanly");

            // Wildcard host rejection (fail-closed)
            foreach (string badHost in new[] { "0.0.0.0", "::", "[::]", "*", "0:0:0:0:0:0:0:0", " " }) {
                bool rejected = false;
                try { exporter.ExportAll(new ConnectTarget { Host = badHost, Port = 18005 }); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected, "M1 Connect: rejects unsafe/wildcard host '" + badHost + "' fail-closed");
            }
            bool badDockerHostRejected = false;
            try { exporter.ExportAll(new ConnectTarget { DockerHostAlias = "0.0.0.0", Port = 18005 }); }
            catch (ConnectSecurityAuditException) { badDockerHostRejected = true; }
            bool badObsHostRejected = false;
            try { exporter.ExportAll(new ConnectTarget { ObsLanHost = "[::]", Port = 18005 }); }
            catch (ConnectSecurityAuditException) { badObsHostRejected = true; }
            Check(badDockerHostRejected && badObsHostRejected,
                "M1 Connect: rejects wildcard DockerHostAlias and ObsLanHost fail-closed");

            // Dead apps rejected
            foreach (string deadApp in new[] { "roo_code", "continue", "unknown_app" }) {
                bool rejected = false;
                try { exporter.ExportApp(deadApp, target18005); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected, "M1 Connect: rejects dropped/unknown app '" + deadApp + "'");
            }

            // Security audit catches leaked API key and 0.0.0.0
            bool secretCaught = false;
            try { ConnectExporterService.AuditSecurity(new Dictionary<string, object> { ["k"] = "sk-proj-1234567890abcdefghijklmnop" }); }
            catch (ConnectSecurityAuditException) { secretCaught = true; }
            bool ipCaught = false;
            try { ConnectExporterService.AuditSecurity(new Dictionary<string, object> { ["u"] = "http://0.0.0.0:18005/v1" }); }
            catch (ConnectSecurityAuditException) { ipCaught = true; }
            Check(secretCaught && ipCaught, "M1 Connect: AuditSecurity catches leaked secrets and 0.0.0.0 URLs");

            // IPv6 loopback formatting
            var ipv6Bundle = exporter.ExportAll(new ConnectTarget { Host = "::1", Port = 18005, ContextLength = 8192 });
            Check(ipv6Bundle.BaseRoot == "http://[::1]:18005" && ipv6Bundle.BaseV1 == "http://[::1]:18005/v1",
                "M1 Connect: IPv6 loopback ::1 brackets cleanly");

            // Live HTTP fetch vs automatic offline fallback + cancellation pass-through
            string livePayloadJson = Json.Write(new {
                @object = "connect_exporters_bundle",
                schema_version = 1,
                security_audit = "passed",
                base_root = "http://127.0.0.1:18005",
                base_v1 = "http://127.0.0.1:18005/v1",
                ollama_base_url = "http://127.0.0.1:18005",
                codex = new { target_path = "~/.codex/config.toml", auth_mode = "none", toml = "model = \"live-model\"\n" },
                claude_code = new { target_path = "~/.claude/settings.json", auth_mode = "local_placeholder", settings = new { env = new { ANTHROPIC_BASE_URL = "http://127.0.0.1:18005" } } },
                opencode = new { target_path = "opencode.jsonc", auth_mode = "local_placeholder", jsonc = "// live\n{}", parsed = new { } },
                cline = new { target_path = "~/.cline/data/settings/cline_settings.json", auth_mode = "local_placeholder", settings = new { } },
                odysseus = new { target_path = "docker-compose.arcane.yml", auth_mode = "none", docker_compose_override_yaml = "services: {}\n", endpoints = new { } },
                ssn = new { app = "ssn", ssapp_min_version = "0.4.40", tts_endpoint = "http://127.0.0.1:18005/v1/audio/speech" }
            });
            var liveHandler = new MockConnectExportersHandler {
                OnSend = (req, ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(livePayloadJson, Encoding.UTF8, "application/json")
                })
            };
            var liveSvc = new ConnectExporterService(liveHandler);
            var liveBundle = await liveSvc.ExportWithFallbackAsync(new Uri("http://127.0.0.1:18005"), target18005);
            Check(liveBundle.Source == "live" &&
                liveBundle.Exports.Count == 6 &&
                liveBundle.Codex.Content.Contains("live-model") &&
                liveHandler.LastUri.AbsolutePath == "/v1/connect/exporters" &&
                liveHandler.LastUri.Query.Contains("port=18005") &&
                liveHandler.LastUri.Query.Contains("context_length=8192"),
                "M1 Connect: live GET /v1/connect/exporters parses all 6 apps and passes port/context query params");

            // Fallback when server is down (HttpRequestException)
            var downHandler = new MockConnectExportersHandler {
                OnSend = (req, ct) => throw new HttpRequestException("Connection refused")
            };
            var fallbackBundle = await new ConnectExporterService(downHandler)
                .ExportWithFallbackAsync(new Uri("http://127.0.0.1:18005"), target18005);
            Check(fallbackBundle.Source == "offline_fallback" &&
                fallbackBundle.SecurityAuditPassed &&
                fallbackBundle.Exports.Count == 6 &&
                !string.IsNullOrEmpty(fallbackBundle.FallbackReason),
                "M1 Connect: unreachable live server falls back automatically to pure-C# offline exporters");

            // Wildcard host rejected even before fallback/HTTP
            bool preFetchRejected = false;
            try {
                await new ConnectExporterService(liveHandler)
                    .ExportWithFallbackAsync(new Uri("http://127.0.0.1:18005"), new ConnectTarget { Host = "0.0.0.0", Port = 18005 });
            } catch (ConnectSecurityAuditException) { preFetchRejected = true; }
            Check(preFetchRejected, "M1 Connect: ExportWithFallbackAsync rejects wildcard host before HTTP or fallback");

            // Caller cancellation rethrows instead of falling back
            using (var cts = new CancellationTokenSource()) {
                cts.Cancel();
                bool cancelled = false;
                try {
                    await new ConnectExporterService(liveHandler)
                        .ExportWithFallbackAsync(new Uri("http://127.0.0.1:18005"), target18005, cancellationToken: cts.Token);
                } catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled, "M1 Connect: ExportWithFallbackAsync preserves caller cancellation");
            }

            // Protocol helper checks
            Check(!ConnectExporterService.VerifyCodexSseKeepalives(": ping\n\n: ping\n\n", out string pingReason) &&
                pingReason.Contains(": ping") &&
                ConnectExporterService.VerifyCodexSseKeepalives(
                    "data: {\"type\":\"response.created\"}\n\ndata: {\"type\":\"response.output_text.delta\"}\n\ndata: {\"type\":\"response.completed\"}\n\n",
                    out _),
                "M1 Connect: VerifyCodexSseKeepalives rejects comment-only pings and accepts full JSON SSE lifecycle");

            Check(ConnectExporterService.VerifySsnCorsPnaHeaders(new Dictionary<string, string> {
                    ["Access-Control-Allow-Origin"] = "https://socialstream.ninja",
                    ["Access-Control-Allow-Methods"] = "POST, OPTIONS",
                    ["Access-Control-Allow-Headers"] = "Content-Type",
                    ["Access-Control-Allow-Private-Network"] = "true"
                }, out string[] corsErrs) && corsErrs.Length == 0 &&
                !ConnectExporterService.VerifySsnCorsPnaHeaders(new Dictionary<string, string> {
                    ["Access-Control-Allow-Origin"] = "*"
                }, out corsErrs) && corsErrs.Length >= 3,
                "M1 Connect: VerifySsnCorsPnaHeaders validates OBS/Chrome CORS + PNA preflight headers");

            var routeMain = ConnectExporterService.RouteClaudeRequestClass(new Dictionary<string, string> {
                ["x-claude-code-request-class"] = "main"
            });
            var routeSub = ConnectExporterService.RouteClaudeRequestClass(
                new Dictionary<string, string> { ["x-claude-code-request-class"] = "subagent" },
                new[] {
                    new Dictionary<string, object> { ["peer_id"] = "peer-unsafe", ["status"] = "idle", ["trusted"] = true, ["url"] = "http://0.0.0.0:8001" },
                    new Dictionary<string, object> { ["peer_id"] = "peer-good", ["status"] = "idle", ["trusted"] = true, ["url"] = "http://192.168.1.20:8001", ["queue_depth"] = 0, ["rtt_ms"] = 4.2 }
                });
            Check((string)routeMain["target"] == "local" && (string)routeSub["target"] == "p2p_peer" && (string)routeSub["peer_id"] == "peer-good",
                "M1 Connect: RouteClaudeRequestClass routes main locally and skips unsafe wildcard P2P peers");

            // ===================================================================
            // 3. WorkloadPresetCatalog: 4 presets, 5 verified models, f16 KV, fit & connect
            // ===================================================================
            Check(WorkloadPresetCatalog.All.Length == 4 &&
                WorkloadPresetCatalog.FindById("simple_chat") == WorkloadPresetCatalog.SimpleChat &&
                WorkloadPresetCatalog.FindById("coding") == WorkloadPresetCatalog.Coding &&
                WorkloadPresetCatalog.FindById("live_stream_omni") == WorkloadPresetCatalog.LiveStreamOmni &&
                WorkloadPresetCatalog.FindById("multi_app_server") == WorkloadPresetCatalog.MultiAppServer,
                "M1 Presets: catalog exposes SimpleChat, Coding, LiveStreamOmni, MultiAppServer");

            var allReferencedModels = new HashSet<string>(
                WorkloadPresetCatalog.All.SelectMany(p => p.AllModelIds),
                StringComparer.OrdinalIgnoreCase);
            foreach (string expectedModel in new[] { "ajax-9b", "agent-venus-35ba3b", "agnes-3.1-flash", "minicpm-o-5.5", "gemma-4-e4b" }) {
                Check(allReferencedModels.Contains(expectedModel),
                    "M1 Presets: verified model '" + expectedModel + "' is mapped in WorkloadPresetCatalog");
            }

            foreach (var preset in WorkloadPresetCatalog.All) {
                Check(preset.LosslessKv &&
                    preset.KvCacheDtype == "f16" &&
                    preset.RecommendedContext > 0 &&
                    preset.RecommendedSlots >= 1 &&
                    !string.IsNullOrWhiteSpace(preset.DisplayName) &&
                    !string.IsNullOrWhiteSpace(preset.Summary) &&
                    preset.ConnectAppTargets.All(a => ConnectExporterService.SupportedApps.Contains(a)) &&
                    !preset.ConnectAppTargets.Contains("roo_code") &&
                    !preset.ConnectAppTargets.Contains("continue"),
                    "M1 Presets: '" + preset.Id + "' enforces lossless f16 KV, valid ctx/slots, plain-English copy, and active-only Connect targets");
            }

            // Fit integration with real FitCheckerService (32 GiB B70 vs tiny 4 GiB GPU) + Agent-Venus PLE separation
            var realFit = new FitCheckerService();
            var chatBadge32 = WorkloadPresetCatalog.SimpleChat.EvaluateFit(realFit, gpuVramMb: 32768, commitLimitMb: 65536, commitAvailMb: 57344, physTotalMb: 32768);
            var codingBadge32 = WorkloadPresetCatalog.Coding.EvaluateFit(realFit, gpuVramMb: 32768, commitLimitMb: 65536, commitAvailMb: 57344, physTotalMb: 32768);
            var codingBadge4 = WorkloadPresetCatalog.Coding.EvaluateFit(realFit, gpuVramMb: 4096, commitLimitMb: 16384, commitAvailMb: 12288, physTotalMb: 16384);
            var nullBadge = WorkloadPresetCatalog.SimpleChat.EvaluateFit(null);
            Check(chatBadge32.Status == "ok" && chatBadge32.BadgeLabel == "Great fit" &&
                codingBadge32.FitResult != null && codingBadge32.FitResult.Fits &&
                codingBadge32.FitResult.HasAdvisory("PLE_HOST_MAPPED") &&
                codingBadge4.Status == "no_fit" && codingBadge4.BadgeLabel == "Too big for this PC" &&
                nullBadge.Status == "not_evaluated",
                "M1 Presets: optional IFitCheckerService evaluates B70 ok (with Agent-Venus PLE separation), 4 GiB no_fit, and null not_evaluated");

            // EvaluateAllFits + BuildConnectExports integration
            var allBadges = WorkloadPresetCatalog.EvaluateAllFits(realFit, gpuVramMb: 32768, commitLimitMb: 65536, commitAvailMb: 57344, physTotalMb: 32768);
            var codingExports = WorkloadPresetCatalog.Coding.BuildConnectExports(exporter, port: 18005);
            var chatExports = WorkloadPresetCatalog.SimpleChat.BuildConnectExports(exporter, port: 18005);
            var streamExports = WorkloadPresetCatalog.LiveStreamOmni.BuildConnectExports(exporter, port: 18005);
            var serverExports = WorkloadPresetCatalog.MultiAppServer.BuildConnectExports(exporter, port: 18005);
            Check(allBadges.Length == 4 &&
                chatExports.Length == 0 &&
                codingExports.Length == 5 &&
                streamExports.Length == 1 && streamExports[0].App == ConnectExporterService.AppSsn &&
                serverExports.Length == 6,
                "M1 Presets: BuildConnectExports aligns SimpleChat(0 built-in), Coding(5), LiveStreamOmni(ssn), MultiAppServer(6)");
        } finally {
            SafeDeleteJunctionOrDir(tmpDir);
        }
    }
}
