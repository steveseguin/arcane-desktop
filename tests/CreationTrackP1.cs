using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckTrackP1Backend()
    {
        CheckTrackP1PromptProgressUnit();
        CheckTrackP1ArcanePathShim();
        await CheckTrackP1LoopbackConformance();
    }

    static void CheckTrackP1PromptProgressUnit()
    {
        // 1. total == 0 clamps safely with no NaN/Infinity/division-by-zero
        var zero = new PromptProgressEvent(total: 0, cache: 0, processed: 0, timeMs: 0);
        Check(zero.ProgressFraction == 0.0 && zero.Percent == 0.0 &&
            !zero.IsComplete && !zero.IsCacheOnlyComplete &&
            zero.CompletedTokens == 0 && zero.RemainingTokens == 0 &&
            zero.PrefillTokensPerSecond == 0.0 && !zero.EstimatedRemainingMs.HasValue,
            "P1 U2: total=0 clamps safely without NaN/Infinity or false completion");

        // 2. 100% cache hit
        var cached = new PromptProgressEvent(total: 512, cache: 512, processed: 0, timeMs: 0);
        Check(cached.ProgressFraction == 1.0 && cached.Percent == 100.0 &&
            cached.IsComplete && cached.IsCacheOnlyComplete &&
            cached.CompletedTokens == 512 && cached.RemainingTokens == 0 &&
            cached.PrefillTokensPerSecond == 0.0 && cached.EstimatedRemainingMs == 0.0,
            "P1 U2: 100% cache hit reports complete with 100% progress and 0 ms ETA");

        // 3. Partial prefill rate & ETA computation
        var mid = new PromptProgressEvent(total: 1000, cache: 200, processed: 300, timeMs: 150.0);
        Check(mid.CompletedTokens == 500 && mid.RemainingTokens == 500 &&
            Math.Abs(mid.ProgressFraction - 0.5) < 1e-9 &&
            Math.Abs(mid.Percent - 50.0) < 1e-9 &&
            !mid.IsComplete &&
            Math.Abs(mid.PrefillTokensPerSecond - 2000.0) < 1e-6 &&
            mid.EstimatedRemainingMs.HasValue && Math.Abs(mid.EstimatedRemainingMs.Value - 250.0) < 1e-6,
            "P1 U2: computes exact fraction, percent, prefill tok/s, and remaining ETA");

        // 4. Overflow clamping when processed + cache > total
        var over = new PromptProgressEvent(total: 100, cache: 60, processed: 60, timeMs: 30.0);
        Check(over.ProgressFraction == 1.0 && over.Percent == 100.0 &&
            over.IsComplete && over.RemainingTokens == 0 && over.EstimatedRemainingMs == 0.0,
            "P1 U2: processed+cache exceeding total clamps fraction/percent to 1.0/100% safely");

        // 5. Ignored lines: null, blank, comments, control fields, [DONE], non-progress chunks, null prompt_progress
        string[] ignoredLines = {
            null,
            "",
            "   ",
            ": keep-alive",
            ":",
            "event: message_start",
            "id: evt-1",
            "retry: 1000",
            "data: ",
            "data: [DONE]",
            "data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}",
            "data: {\"prompt_progress\":null}"
        };
        foreach (string line in ignoredLines) {
            PromptProgressEvent ev;
            string err;
            var status = PromptProgressSseParser.ParseSseLine(line, out ev, out err);
            Check(status == PromptProgressParseStatus.Ignored && ev == null && err == null,
                "P1 U2: ignores non-progress SSE line '" + (line ?? "<null>") + "'");
        }

        // 6. Supported frame shapes: nested OpenAI chunk, standalone wrapper, typed frame, bare frame
        string[] validLines = {
            "data: {\"choices\":[{\"delta\":{}}],\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}}",
            "data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}}",
            "data: {\"type\":\"prompt_progress\",\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}",
            "data: {\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}"
        };
        foreach (string line in validLines) {
            PromptProgressEvent ev;
            string err;
            Check(PromptProgressSseParser.TryParseSseLine(line, out ev, out err) &&
                ev != null && ev.Total == 1000 && ev.Cache == 200 && ev.Processed == 300 &&
                Math.Abs(ev.TimeMs - 150.0) < 1e-9 && err == null,
                "P1 U2: parses valid prompt_progress SSE shape: " + line);
        }

        // 7. Reject malformed / negative / fractional / non-finite / duplicate-key payloads fail-closed
        string[] invalidLines = {
            "not-an-sse-line",
            "data: {broken",
            "data: {\"prompt_progress\":\"bad\"}",
            "data: {\"prompt_progress\":[]}",
            "data: {\"prompt_progress\":{}}",
            "data: {\"prompt_progress\":{\"total\":100}}",
            "data: {\"prompt_progress\":{\"total\":-1,\"cache\":0,\"processed\":0,\"time_ms\":0}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":-5,\"processed\":0,\"time_ms\":0}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":-2,\"time_ms\":0}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":10,\"time_ms\":-0.5}}",
            "data: {\"prompt_progress\":{\"total\":100.5,\"cache\":0,\"processed\":10,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":10.25,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":NaN,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":10,\"time_ms\":Infinity}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":10,\"time_ms\":-Infinity}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":undefined,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":100,\"total\":200,\"cache\":0,\"processed\":10,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":true,\"cache\":0,\"processed\":10,\"time_ms\":5}}",
            "data: {\"prompt_progress\":{\"total\":100,\"cache\":0,\"processed\":\"10\",\"time_ms\":5}}"
        };
        foreach (string line in invalidLines) {
            PromptProgressEvent ev;
            string err;
            var status = PromptProgressSseParser.ParseSseLine(line, out ev, out err);
            Check(status == PromptProgressParseStatus.Error && ev == null && !string.IsNullOrEmpty(err),
                "P1 U2: rejects invalid SSE line fail-closed: " + line);
        }

        // 8. Monotonic tracker progression, regression rejection, and Reset()
        var tracker = new PromptProgressTracker();
        PromptProgressParseStatus st;
        PromptProgressEvent tracked;
        string tErr;
        Check(tracker.TryProcessSseLine("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":0,\"time_ms\":0}}", out st, out tracked, out tErr) &&
            tracker.TryProcessSseLine("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":400,\"time_ms\":100}}", out st, out tracked, out tErr) &&
            tracker.TryProcessSseLine("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":800,\"time_ms\":200}}", out st, out tracked, out tErr) &&
            tracker.UpdateCount == 3 && tracker.Latest.IsComplete,
            "P1 U2: tracker accepts monotonic multi-step progression to completion");

        // Regression in processed + cache
        Check(!tracker.TryUpdate(new PromptProgressEvent(1000, 200, 700, 250), out tErr) &&
            tErr.Contains("regressed") && tracker.UpdateCount == 3 && tracker.Latest.CompletedTokens == 1000,
            "P1 U2: tracker rejects backwards regression in processed+cache without mutating Latest");

        // Regression in total
        Check(!tracker.TryUpdate(new PromptProgressEvent(900, 200, 800, 250), out tErr) &&
            tErr.Contains("total regressed"),
            "P1 U2: tracker rejects shrinking prompt total");

        // Regression in time_ms
        Check(!tracker.TryUpdate(new PromptProgressEvent(1000, 200, 800, 199.0), out tErr) &&
            tErr.Contains("time_ms regressed"),
            "P1 U2: tracker rejects backwards time_ms");

        // Reset allows fresh prefill stream
        tracker.Reset();
        Check(!tracker.HasProgress && tracker.UpdateCount == 0 &&
            tracker.TryUpdate(new PromptProgressEvent(500, 0, 100, 20), out tErr) &&
            tracker.Latest.Total == 500 && tracker.UpdateCount == 1,
            "P1 U2: tracker Reset clears state and accepts a new prefill sequence");

        // Default Generation.ReturnProgress stays false and omits return_progress in serialized JSON
        using (var server = new ArcaneServer("http://127.0.0.1:8001")) {
            server.Model = "qwen4";
            string defaultReqJson = server.Request(new[] { new Turn("user", "hi") }, 32, new Generation());
            string progressReqJson = server.Request(new[] { new Turn("user", "hi") }, 32, new Generation { ReturnProgress = true });
            Check(!defaultReqJson.Contains("return_progress") &&
                progressReqJson.Contains("\"return_progress\":true"),
                "P1 U2: ArcaneServer.Request omits return_progress by default and emits true only when requested");
        }
    }

    static void CheckTrackP1ArcanePathShim()
    {
        string fakeHome = @"C:\Users\TestUser";
        string canHome = Path.Combine(fakeHome, ".arcane");
        string legHome = Path.Combine(fakeHome, ".b70");
        Func<string, bool> noDirs = _ => false;
        Func<string, bool> noFiles = _ => false;

        // 1. Default canonical when nothing set and neither directory exists
        foreach (ArcanePathKind kind in new[] { ArcanePathKind.Home, ArcanePathKind.Cache, ArcanePathKind.Models, ArcanePathKind.Config, ArcanePathKind.Logs }) {
            var res = ArcanePathShim.Resolve(kind, new Dictionary<string, string>(), fakeHome, noDirs, noFiles);
            string sub = ArcanePathShim.GetDefaultSubdirectoryName(kind);
            string expectedCan = sub == null ? canHome : Path.Combine(canHome, sub);
            string expectedLeg = sub == null ? legHome : Path.Combine(legHome, sub);
            Check(res.Source == PathResolutionSource.DefaultCanonical &&
                res.ResolvedPath == expectedCan && res.CanonicalPath == expectedCan && res.LegacyPath == expectedLeg &&
                !res.UsedLegacyFallback && !res.NeedsMigration && res.DeprecationWarning == null,
                "P1 U9: default resolution for " + kind + " returns canonical ~/.arcane path");
        }

        // 2. Env precedence: ARCANE_* > B70_* > existing .arcane > existing .b70 > default
        var bothEnv = new Dictionary<string, string> {
            ["ARCANE_MODELS_DIR"] = @"D:\arcane-models",
            ["B70_MODELS_DIR"] = @"E:\b70-models"
        };
        var rBoth = ArcanePathShim.Resolve(ArcanePathKind.Models, bothEnv, fakeHome, p => true, noFiles);
        Check(rBoth.Source == PathResolutionSource.EnvArcane &&
            rBoth.ResolvedPath == @"D:\arcane-models" &&
            !rBoth.UsedLegacyFallback && !rBoth.NeedsMigration &&
            rBoth.DeprecationWarning != null && rBoth.DeprecationWarning.Contains("different values"),
            "P1 U9: ARCANE_MODELS_DIR beats B70_MODELS_DIR and surfaces conflict deprecation warning");

        var legacyEnv = new Dictionary<string, string> { ["B70_CACHE_DIR"] = @"E:\legacy-cache" };
        var rLegacyEnv = ArcanePathShim.Resolve(ArcanePathKind.Cache, legacyEnv, fakeHome, p => true, noFiles);
        Check(rLegacyEnv.Source == PathResolutionSource.EnvLegacyB70 &&
            rLegacyEnv.ResolvedPath == @"E:\legacy-cache" &&
            rLegacyEnv.UsedLegacyFallback && rLegacyEnv.NeedsMigration &&
            rLegacyEnv.DeprecationWarning != null && rLegacyEnv.DeprecationWarning.Contains("deprecated"),
            "P1 U9: B70_CACHE_DIR resolves with EnvLegacyB70, NeedsMigration=true, and deprecation warning");

        // 3. ARCANE_HOME / B70_HOME cascade into subdirectories when dir-specific env vars are unset
        var arcaneHomeEnv = new Dictionary<string, string> { ["ARCANE_HOME"] = @"D:\custom-arcane" };
        var rCascade = ArcanePathShim.Resolve(ArcanePathKind.Logs, arcaneHomeEnv, fakeHome, noDirs, noFiles);
        Check(rCascade.Source == PathResolutionSource.EnvArcane &&
            rCascade.ResolvedPath == Path.Combine(@"D:\custom-arcane", "logs") &&
            !rCascade.UsedLegacyFallback && !rCascade.NeedsMigration,
            "P1 U9: ARCANE_HOME cascades cleanly into Logs subdirectory");

        var b70HomeEnv = new Dictionary<string, string> { ["B70_HOME"] = @"E:\custom-b70" };
        var rLegCascade = ArcanePathShim.Resolve(ArcanePathKind.Config, b70HomeEnv, fakeHome, noDirs, noFiles);
        Check(rLegCascade.Source == PathResolutionSource.EnvLegacyB70 &&
            rLegCascade.ResolvedPath == Path.Combine(@"E:\custom-b70", "config") &&
            rLegCascade.UsedLegacyFallback && rLegCascade.NeedsMigration &&
            rLegCascade.DeprecationWarning != null && rLegCascade.DeprecationWarning.Contains("B70_HOME"),
            "P1 U9: B70_HOME cascades cleanly into Config subdirectory with deprecation warning");

        // 4. Specific B70_CONFIG_DIR overrides ARCANE_HOME
        var mixedEnv = new Dictionary<string, string> {
            ["ARCANE_HOME"] = @"D:\custom-arcane",
            ["B70_CONFIG_DIR"] = @"E:\override-cfg"
        };
        var rMixed = ArcanePathShim.Resolve(ArcanePathKind.Config, mixedEnv, fakeHome, noDirs, noFiles);
        Check(rMixed.Source == PathResolutionSource.EnvLegacyB70 &&
            rMixed.ResolvedPath == @"E:\override-cfg",
            "P1 U9: specific dir env override takes precedence over ARCANE_HOME");

        // 5. Existing ~/.arcane beats ~/.b70; existing ~/.b70 falls back when ~/.arcane missing
        string legCfg = Path.Combine(legHome, "config");
        string canCfg = Path.Combine(canHome, "config");
        var rOnlyLeg = ArcanePathShim.Resolve(ArcanePathKind.Config, new Dictionary<string, string>(), fakeHome,
            p => string.Equals(p, legCfg, StringComparison.OrdinalIgnoreCase), noFiles);
        Check(rOnlyLeg.Source == PathResolutionSource.LegacyFallbackExisting &&
            rOnlyLeg.ResolvedPath == legCfg && rOnlyLeg.UsedLegacyFallback && rOnlyLeg.NeedsMigration &&
            rOnlyLeg.DeprecationWarning != null && rOnlyLeg.DeprecationWarning.Contains("migrate"),
            "P1 U9: falls back transparently to existing ~/.b70/config when ~/.arcane/config is absent");

        var rBothDirs = ArcanePathShim.Resolve(ArcanePathKind.Config, new Dictionary<string, string>(), fakeHome,
            p => string.Equals(p, legCfg, StringComparison.OrdinalIgnoreCase) || string.Equals(p, canCfg, StringComparison.OrdinalIgnoreCase),
            noFiles);
        Check(rBothDirs.Source == PathResolutionSource.CanonicalExisting &&
            rBothDirs.ResolvedPath == canCfg && !rBothDirs.UsedLegacyFallback && !rBothDirs.NeedsMigration &&
            rBothDirs.DeprecationWarning == null,
            "P1 U9: prefers existing ~/.arcane/config over ~/.b70/config");

        // 6. Strict traversal / NUL / control / ADS / rooted rejection on ResolveSubpath
        string[] badSubpaths = {
            null,
            "",
            "   ",
            ".",
            "..",
            "../secret.json",
            @"..\secret.json",
            "models/../../escape.gguf",
            "/etc/passwd",
            @"\Windows\System32\cmd.exe",
            @"C:\evil\file.json",
            "C:relative-drive.json",
            "config.json\0.txt",
            "config\n.json",
            "config\t.json",
            "settings.json:hiddenstream",
            "dir/file<bad>.json",
            "dir/file*.json"
        };
        foreach (string bad in badSubpaths) {
            bool threw = false;
            try { ArcanePathShim.ResolveSubpath(ArcanePathKind.Config, bad, new Dictionary<string, string>(), fakeHome, noDirs, noFiles); }
            catch (ArgumentException) { threw = true; }
            Check(threw, "P1 U9: ResolveSubpath blocks unsafe subpath '" + (bad ?? "<null>").Replace("\0", "\\0").Replace("\n", "\\n").Replace("\t", "\\t") + "'");
        }

        // Reject ADS ':' and control chars in env var values
        foreach (string badEnvPath in new[] { @"C:\arcane:ads", @"relative:stream", "C:\\bad\0path", "C:\\bad\npath" }) {
            bool threw = false;
            try { ArcanePathShim.Resolve(ArcanePathKind.Home, new Dictionary<string, string> { ["ARCANE_HOME"] = badEnvPath }, fakeHome, noDirs, noFiles); }
            catch (ArgumentException) { threw = true; }
            Check(threw, "P1 U9: rejects unsafe ARCANE_HOME value '" + badEnvPath.Replace("\0", "\\0").Replace("\n", "\\n") + "'");
        }

        // 7. Real temp-directory existence & per-file fallback test
        string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-p1-shim-" + Guid.NewGuid().ToString("N"));
        try {
            string tmpLegCfgDir = Path.Combine(tempRoot, ".b70", "config");
            string tmpCanCfgDir = Path.Combine(tempRoot, ".arcane", "config");
            string tmpLegFile = Path.Combine(tmpLegCfgDir, "legacy-only.json");
            string tmpBothLegFile = Path.Combine(tmpLegCfgDir, "shared.json");
            string tmpBothCanFile = Path.Combine(tmpCanCfgDir, "shared.json");
            Directory.CreateDirectory(tmpLegCfgDir);
            Directory.CreateDirectory(tmpCanCfgDir);
            File.WriteAllText(tmpLegFile, "{\"v\":1}", Encoding.UTF8);
            File.WriteAllText(tmpBothLegFile, "{\"v\":\"old\"}", Encoding.UTF8);
            File.WriteAllText(tmpBothCanFile, "{\"v\":\"new\"}", Encoding.UTF8);

            var emptyEnv = new Dictionary<string, string>();
            var subFallback = ArcanePathShim.ResolveSubpath(ArcanePathKind.Config, "legacy-only.json", emptyEnv, tempRoot);
            Check(subFallback.Source == PathResolutionSource.LegacyFallbackExisting &&
                subFallback.ResolvedPath == Path.GetFullPath(tmpLegFile) &&
                subFallback.UsedLegacyFallback && subFallback.NeedsMigration,
                "P1 U9 TempDir: per-file ResolveSubpath falls back to .b70 file when canonical .arcane dir exists without that file");

            var subCanWins = ArcanePathShim.ResolveSubpath(ArcanePathKind.Config, "shared.json", emptyEnv, tempRoot);
            Check(subCanWins.Source == PathResolutionSource.CanonicalExisting &&
                subCanWins.ResolvedPath == Path.GetFullPath(tmpBothCanFile) &&
                !subCanWins.UsedLegacyFallback && !subCanWins.NeedsMigration,
                "P1 U9 TempDir: per-file ResolveSubpath prefers .arcane file when both exist");

            var subMissing = ArcanePathShim.ResolveSubpath(ArcanePathKind.Config, "nested/new.json", emptyEnv, tempRoot);
            Check(subMissing.Source == PathResolutionSource.DefaultCanonical &&
                subMissing.ResolvedPath == Path.GetFullPath(Path.Combine(tmpCanCfgDir, "nested", "new.json")),
                "P1 U9 TempDir: missing nested subpath defaults to canonical .arcane target");

            // Explicit ARCANE_CONFIG_DIR must NOT leak into legacy .b70 even if file is missing there
            string tmpOverrideDir = Path.Combine(tempRoot, "explicit-cfg");
            Directory.CreateDirectory(tmpOverrideDir);
            var subExplicit = ArcanePathShim.ResolveSubpath(ArcanePathKind.Config, "legacy-only.json",
                new Dictionary<string, string> { ["ARCANE_CONFIG_DIR"] = tmpOverrideDir }, tempRoot);
            Check(subExplicit.Source == PathResolutionSource.EnvArcane &&
                subExplicit.ResolvedPath == Path.GetFullPath(Path.Combine(tmpOverrideDir, "legacy-only.json")) &&
                !subExplicit.UsedLegacyFallback,
                "P1 U9 TempDir: explicit ARCANE_CONFIG_DIR stays strictly isolated from .b70 fallback");
        } finally {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    static async Task CheckTrackP1LoopbackConformance()
    {
        string baseUrl = "http://127.0.0.1:" + FreePort();
        string capturedChatStreamBody = null;
        string capturedAnthropicApiKey = null;
        string capturedAnthropicVersion = null;
        string capturedAnthropicDisallowedHeader = null;
        string capturedResponsesBody = null;
        string[] chatStreamMode = { "" };

        using (var listener = new HttpListener()) {
            listener.Prefixes.Add(baseUrl + "/");
            listener.Start();
            var serverCts = new CancellationTokenSource();
            var serverTask = Task.Run(async () => {
                while (!serverCts.IsCancellationRequested) {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                    catch { break; }
                    _ = Task.Run(async () => {
                        try {
                            string path = ctx.Request.Url.AbsolutePath;
                            string query = ctx.Request.Url.Query ?? "";
                            string bodyText = "";
                            if (ctx.Request.HasEntityBody) {
                                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                                    bodyText = await reader.ReadToEndAsync().ConfigureAwait(false);
                            }

                            if (ctx.Request.HttpMethod == "GET" && path == "/health") {
                                WriteJson(ctx.Response, 200, new {
                                    status = "ready",
                                    model = "qwen4-35b-a3b",
                                    arch = "qwen35moe",
                                    arcane_version = "2.13.0",
                                    slots = 2,
                                    max_context = 131072,
                                    tool_dialect = "openai",
                                    capabilities = new { sampling = true, json_schema = true },
                                    client_capabilities = new { chat = true, thinking_control = true }
                                });
                                return;
                            }

                            if (path == "/v1/chat/completions") {
                                if (query.Contains("mode=err400")) {
                                    WriteJson(ctx.Response, 400, new { error = new { type = "invalid_request_error", code = "bad_request", message = "Invalid temperature" } });
                                    return;
                                }
                                if (query.Contains("mode=err422")) {
                                    WriteJson(ctx.Response, 422, new { error = new { type = "invalid_request_error", code = "unprocessable_entity", message = "Schema validation failed" } });
                                    return;
                                }
                                if (query.Contains("mode=err503")) {
                                    ctx.Response.Headers["Retry-After"] = "2";
                                    WriteJson(ctx.Response, 503, new { error = new { type = "server_error", code = "server_busy", message = "All slots busy" } });
                                    return;
                                }
                                string activeMode = Volatile.Read(ref chatStreamMode[0]);
                                if (query.Contains("mode=regress_progress") || activeMode == "regress_progress") {
                                    var sse = new StringBuilder();
                                    sse.Append("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":400,\"time_ms\":100}}\n\n");
                                    sse.Append("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":200,\"time_ms\":120}}\n\n");
                                    sse.Append("data: [DONE]\n\n");
                                    WriteSse(ctx.Response, sse.ToString());
                                    return;
                                }
                                if (query.Contains("mode=nan_progress") || activeMode == "nan_progress") {
                                    string sse = "data: {\"prompt_progress\":{\"total\":1000,\"cache\":0,\"processed\":NaN,\"time_ms\":50}}\n\ndata: [DONE]\n\n";
                                    WriteSse(ctx.Response, sse);
                                    return;
                                }

                                var parsedReq = Json.Read(bodyText);
                                bool stream = Json.Flag(parsedReq, "stream");

                                // Strict named tool_choice enforcement on /v1/chat/completions
                                if (Json.Get(parsedReq, "tool_choice") != null) {
                                    var tcRes = ToolChoiceValidator.ValidateAndNormalizeRequestJson(bodyText);
                                    if (!tcRes.IsValid) {
                                        WriteRawJson(ctx.Response, 400, tcRes.ToOpenAiErrorJson());
                                        return;
                                    }
                                }

                                if (stream) {
                                    capturedChatStreamBody = bodyText;
                                    var sse = new StringBuilder();
                                    sse.Append(": keep-alive\n\n");
                                    sse.Append("data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":0,\"time_ms\":0}}\n\n");
                                    sse.Append("data: {\"choices\":[{\"index\":0,\"delta\":{}}],\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}}\n\n");
                                    sse.Append("data: {\"choices\":[{\"index\":0,\"delta\":{}}],\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":800,\"time_ms\":400}}\n\n");
                                    sse.Append("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello \"}}]}\n\n");
                                    sse.Append("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Arcane!\"},\"finish_reason\":\"stop\"}]}\n\n");
                                    sse.Append("data: {\"choices\":[],\"usage\":{\"prompt_tokens\":1000,\"completion_tokens\":2,\"total_tokens\":1002}}\n\n");
                                    sse.Append("data: [DONE]\n\n");
                                    WriteSse(ctx.Response, sse.ToString());
                                    return;
                                }

                                WriteJson(ctx.Response, 200, new {
                                    id = "chatcmpl-p1-1",
                                    @object = "chat.completion",
                                    model = "qwen4-35b-a3b",
                                    choices = new[] {
                                        new {
                                            index = 0,
                                            finish_reason = "tool_calls",
                                            message = new {
                                                role = "assistant",
                                                content = (string)null,
                                                tool_calls = new[] {
                                                    new {
                                                        id = "call_1",
                                                        type = "function",
                                                        function = new { name = "get_weather", arguments = "{\"city\":\"Austin\"}" }
                                                    }
                                                }
                                            }
                                        }
                                    },
                                    usage = new { prompt_tokens = 128, completion_tokens = 16, total_tokens = 144 },
                                    timings = new { predicted_per_second = 74.5 }
                                });
                                return;
                            }

                            if (path == "/v1/messages") {
                                capturedAnthropicApiKey = ctx.Request.Headers["x-api-key"];
                                capturedAnthropicVersion = ctx.Request.Headers["anthropic-version"];
                                capturedAnthropicDisallowedHeader = ctx.Request.Headers["X-Secret-Leak"];

                                if (string.IsNullOrEmpty(capturedAnthropicVersion)) {
                                    WriteJson(ctx.Response, 400, new {
                                        type = "error",
                                        error = new { type = "invalid_request_error", message = "Missing anthropic-version header" }
                                    });
                                    return;
                                }
                                if (query.Contains("mode=err401") || capturedAnthropicApiKey == "bad-key") {
                                    WriteJson(ctx.Response, 401, new {
                                        type = "error",
                                        error = new { type = "authentication_error", message = "Invalid x-api-key" }
                                    });
                                    return;
                                }

                                var reqObj = Json.Read(bodyText);
                                bool stream = Json.Flag(reqObj, "stream");
                                if (stream) {
                                    var sse = new StringBuilder();
                                    sse.Append("event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_p1_1\",\"type\":\"message\",\"role\":\"assistant\",\"usage\":{\"input_tokens\":50,\"output_tokens\":0,\"cache_read_input_tokens\":30}}}\n\n");
                                    sse.Append("event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n");
                                    sse.Append("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi \"}}\n\n");
                                    sse.Append("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Claude!\"}}\n\n");
                                    sse.Append("event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n");
                                    sse.Append("event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":2}}\n\n");
                                    sse.Append("event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
                                    WriteSse(ctx.Response, sse.ToString());
                                    return;
                                }

                                WriteJson(ctx.Response, 200, new {
                                    id = "msg_p1_1",
                                    type = "message",
                                    role = "assistant",
                                    model = "qwen4-35b-a3b",
                                    stop_reason = "tool_use",
                                    content = new object[] {
                                        new { type = "text", text = "Checking weather." },
                                        new { type = "tool_use", id = "toolu_1", name = "get_weather", input = new { city = "Austin" } }
                                    },
                                    usage = new { input_tokens = 120, output_tokens = 24, cache_read_input_tokens = 64 }
                                });
                                return;
                            }

                            if (path == "/v1/responses") {
                                capturedResponsesBody = bodyText;
                                var reqObj = Json.Read(bodyText);
                                if (Json.Get(reqObj, "input") == null) {
                                    WriteJson(ctx.Response, 400, new {
                                        error = new { type = "invalid_request_error", code = "missing_input", message = "input is required" }
                                    });
                                    return;
                                }
                                bool stream = Json.Flag(reqObj, "stream");
                                if (stream) {
                                    var sse = new StringBuilder();
                                    sse.Append("event: response.created\ndata: {\"type\":\"response.created\",\"response\":{\"id\":\"resp_p1_1\",\"status\":\"in_progress\"}}\n\n");
                                    sse.Append("event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"Reasoned \"}\n\n");
                                    sse.Append("event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"reply.\"}\n\n");
                                    sse.Append("event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"id\":\"resp_p1_1\",\"status\":\"completed\",\"usage\":{\"input_tokens\":40,\"output_tokens\":12,\"output_tokens_details\":{\"reasoning_tokens\":8}}}}\n\n");
                                    WriteSse(ctx.Response, sse.ToString());
                                    return;
                                }

                                WriteJson(ctx.Response, 200, new {
                                    id = "resp_p1_1",
                                    @object = "response",
                                    status = "completed",
                                    model = "qwen4-35b-a3b",
                                    output = new object[] {
                                        new {
                                            type = "reasoning",
                                            id = "rs_1",
                                            summary = new[] { new { type = "summary_text", text = "Thought briefly." } }
                                        },
                                        new {
                                            type = "message",
                                            id = "msg_1",
                                            role = "assistant",
                                            content = new[] { new { type = "output_text", text = "42" } }
                                        }
                                    },
                                    usage = new {
                                        input_tokens = 32,
                                        output_tokens = 18,
                                        total_tokens = 50,
                                        output_tokens_details = new { reasoning_tokens = 12 }
                                    }
                                });
                                return;
                            }

                            ctx.Response.StatusCode = 404;
                            ctx.Response.Close();
                        } catch {
                            try { ctx.Response.Abort(); } catch { }
                        }
                    });
                }
            });

            try {
                var token = CancellationToken.None;
                using (var http = new HttpClient { BaseAddress = new Uri(baseUrl + "/") })
                using (var server = new ArcaneServer(baseUrl)) {
                    await server.Connect(token);
                    Check(server.SupportsResponsesApi && server.Caps.Tools && server.Caps.Thinking,
                        "P1 Loopback: ArcaneServer connects to loopback conformance server cleanly");

                    // --- 1A. OpenAI /v1/chat/completions non-stream 200 + tool_calls + timings ---
                    string declaredToolsJson = "[{\"type\":\"function\",\"function\":{\"name\":\"get_weather\",\"parameters\":{\"type\":\"object\"}}}]";
                    string okChatReq = "{\"model\":\"qwen4-35b-a3b\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"weather?\"}],\"tools\":" +
                        declaredToolsJson + ",\"tool_choice\":{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}}";
                    using (var resp = await http.PostAsync("v1/chat/completions", new StringContent(okChatReq, Encoding.UTF8, "application/json"))) {
                        var body = Json.Read(await resp.Content.ReadAsStringAsync());
                        var c0 = ((object[])Json.Get(body, "choices"))[0];
                        var tc0 = ((object[])Json.Get(Json.Get(c0, "message"), "tool_calls"))[0];
                        Check(resp.StatusCode == HttpStatusCode.OK &&
                            Json.Str(c0, "finish_reason") == "tool_calls" &&
                            Json.Str(Json.Get(tc0, "function"), "name") == "get_weather" &&
                            Equals(Json.Get(Json.Get(body, "usage"), "total_tokens"), 144) &&
                            Math.Abs(Convert.ToDouble(Json.Get(Json.Get(body, "timings"), "predicted_per_second"), CultureInfo.InvariantCulture) - 74.5) < 1e-6,
                            "P1 OpenAI non-stream: verifies choices, finish_reason, tool_calls, usage, and timings.predicted_per_second");
                    }

                    // --- 1B. OpenAI strict tool_choice rejection (undeclared + malformed) ---
                    string badToolChoiceReq = "{\"model\":\"qwen4-35b-a3b\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"weather?\"}],\"tools\":" +
                        declaredToolsJson + ",\"tool_choice\":{\"type\":\"function\",\"function\":{\"name\":\"delete_db\"}}}";
                    using (var resp = await http.PostAsync("v1/chat/completions", new StringContent(badToolChoiceReq, Encoding.UTF8, "application/json"))) {
                        var err = Json.Get(Json.Read(await resp.Content.ReadAsStringAsync()), "error");
                        Check(resp.StatusCode == HttpStatusCode.BadRequest &&
                            Json.Str(err, "type") == "invalid_request_error" &&
                            Json.Str(err, "code") == "tool_choice_undeclared_function",
                            "P1 OpenAI tool_choice: undeclared named function returns 400 invalid_request_error");
                    }

                    string malformedChoiceReq = "{\"model\":\"qwen4-35b-a3b\",\"stream\":false,\"messages\":[{\"role\":\"user\",\"content\":\"x\"}],\"tools\":" +
                        declaredToolsJson + ",\"tool_choice\":{\"type\":\"function\",\"function\":{}}}";
                    using (var resp = await http.PostAsync("v1/chat/completions", new StringContent(malformedChoiceReq, Encoding.UTF8, "application/json"))) {
                        var err = Json.Get(Json.Read(await resp.Content.ReadAsStringAsync()), "error");
                        Check(resp.StatusCode == HttpStatusCode.BadRequest &&
                            Json.Str(err, "code") == "tool_choice_missing_function_name",
                            "P1 OpenAI tool_choice: malformed named function returns 400 tool_choice_missing_function_name");
                    }

                    // --- 1C. OpenAI SSE streaming with return_progress: true via ArcaneServer.Generate ---
                    var progressEvents = new List<PromptProgressEvent>();
                    server.OnPromptProgress = ev => progressEvents.Add(ev);
                    string streamedText = "";
                    int genTokens = await server.Generate(
                        new[] { new Turn("user", "Say hello") },
                        32,
                        new Generation { ReturnProgress = true },
                        new Turn("assistant", ""),
                        (part, reasoning) => { if (!reasoning) streamedText += part; },
                        token);
                    server.OnPromptProgress = null;

                    Check(capturedChatStreamBody != null && capturedChatStreamBody.Contains("\"return_progress\":true") &&
                        streamedText == "Hello Arcane!" && genTokens == 2 && server.Caps.PromptTokens == 1000 &&
                        progressEvents.Count == 3 &&
                        progressEvents.Select(p => p.CompletedTokens).SequenceEqual(new long[] { 200, 500, 1000 }) &&
                        server.LastPromptProgress != null && server.LastPromptProgress.IsComplete &&
                        Math.Abs(server.LastPromptProgress.PrefillTokensPerSecond - 2000.0) < 1e-6,
                        "P1 OpenAI SSE + U2: live return_progress streams monotonic prompt_progress, content deltas, usage, and [DONE]");

                    // --- 1D. OpenAI error envelopes 400 / 422 / 503 ---
                    using (var r400 = await http.PostAsync("v1/chat/completions?mode=err400", new StringContent("{}", Encoding.UTF8, "application/json"))) {
                        var e = Json.Get(Json.Read(await r400.Content.ReadAsStringAsync()), "error");
                        Check(r400.StatusCode == HttpStatusCode.BadRequest && Json.Str(e, "code") == "bad_request",
                            "P1 OpenAI errors: parses 400 error envelope");
                    }
                    using (var r422 = await http.PostAsync("v1/chat/completions?mode=err422", new StringContent("{}", Encoding.UTF8, "application/json"))) {
                        var e = Json.Get(Json.Read(await r422.Content.ReadAsStringAsync()), "error");
                        Check((int)r422.StatusCode == 422 && Json.Str(e, "code") == "unprocessable_entity",
                            "P1 OpenAI errors: parses 422 error envelope");
                    }
                    using (var r503 = await http.PostAsync("v1/chat/completions?mode=err503", new StringContent("{}", Encoding.UTF8, "application/json"))) {
                        var e = Json.Get(Json.Read(await r503.Content.ReadAsStringAsync()), "error");
                        Check(r503.StatusCode == HttpStatusCode.ServiceUnavailable &&
                            Json.Str(e, "code") == "server_busy" &&
                            ServerAdvice.Failure(503, "server_busy", r503).Message.Contains("2 seconds"),
                            "P1 OpenAI errors: parses 503 server_busy envelope with Retry-After");
                    }

                    // --- 1E. Live loopback fail-closed on regressing & NaN prompt_progress SSE frames ---
                    using (var regressResp = await http.PostAsync("v1/chat/completions?mode=regress_progress", new StringContent("{}", Encoding.UTF8, "application/json"))) {
                        string rawSse = await regressResp.Content.ReadAsStringAsync();
                        var tr = new PromptProgressTracker();
                        PromptProgressParseStatus s1, s2;
                        PromptProgressEvent p1, p2;
                        string e1, e2;
                        string[] lines = rawSse.Split(new[] { "\n" }, StringSplitOptions.RemoveEmptyEntries);
                        bool ok1 = tr.TryProcessSseLine(lines[0], out s1, out p1, out e1);
                        bool ok2 = tr.TryProcessSseLine(lines[1], out s2, out p2, out e2);
                        Check(ok1 && s1 == PromptProgressParseStatus.Parsed && !ok2 && s2 == PromptProgressParseStatus.Error && e2.Contains("regressed"),
                            "P1 U2 Loopback: tracker fails closed on regressing prompt_progress SSE stream");
                    }
                    using (var nanResp = await http.PostAsync("v1/chat/completions?mode=nan_progress", new StringContent("{}", Encoding.UTF8, "application/json"))) {
                        string rawSse = await nanResp.Content.ReadAsStringAsync();
                        string firstLine = rawSse.Split(new[] { "\n" }, StringSplitOptions.RemoveEmptyEntries)[0];
                        PromptProgressEvent ev;
                        string err;
                        Check(PromptProgressSseParser.ParseSseLine(firstLine, out ev, out err) == PromptProgressParseStatus.Error,
                            "P1 U2 Loopback: parser fails closed on NaN prompt_progress SSE frame");
                    }
                    // Also confirm ArcaneServer.Generate itself rejects regressing and NaN prompt_progress streams fail-closed.
                    try {
                        Volatile.Write(ref chatStreamMode[0], "regress_progress");
                        bool regressThrew = false;
                        try {
                            await server.Generate(new[] { new Turn("user", "hi") }, 32,
                                new Generation { ReturnProgress = true }, new Turn("assistant", ""), (_, __) => { }, token);
                        } catch (IOException ex) {
                            regressThrew = ex.Message.Contains("Non-monotonic prompt_progress");
                        }
                        Check(regressThrew, "P1 U2 Loopback: ArcaneServer.Generate fails closed on regressing prompt_progress SSE");

                        Volatile.Write(ref chatStreamMode[0], "nan_progress");
                        bool nanThrew = false;
                        try {
                            await server.Generate(new[] { new Turn("user", "hi") }, 32,
                                new Generation { ReturnProgress = true }, new Turn("assistant", ""), (_, __) => { }, token);
                        } catch (IOException) {
                            nanThrew = true;
                        }
                        Check(nanThrew, "P1 U2 Loopback: ArcaneServer.Generate fails closed on NaN prompt_progress SSE");
                    } finally {
                        Volatile.Write(ref chatStreamMode[0], "");
                    }

                    // --- 2A. Anthropic /v1/messages non-stream (headers, text + tool_use, usage) ---
                    using (var msgReq = new HttpRequestMessage(HttpMethod.Post, "v1/messages")) {
                        msgReq.Headers.Add("x-api-key", "sk-ant-test-key");
                        msgReq.Headers.Add("anthropic-version", "2023-06-01");
                        msgReq.Content = new StringContent(Json.Write(new {
                            model = "qwen4-35b-a3b",
                            max_tokens = 128,
                            messages = new[] { new { role = "user", content = "weather?" } }
                        }), Encoding.UTF8, "application/json");
                        using (var resp = await http.SendAsync(msgReq)) {
                            var body = Json.Read(await resp.Content.ReadAsStringAsync());
                            var blocks = (object[])Json.Get(body, "content");
                            var usage = Json.Get(body, "usage");
                            Check(resp.StatusCode == HttpStatusCode.OK &&
                                capturedAnthropicApiKey == "sk-ant-test-key" &&
                                capturedAnthropicVersion == "2023-06-01" &&
                                Json.Str(body, "type") == "message" &&
                                Json.Str(body, "stop_reason") == "tool_use" &&
                                blocks.Length == 2 &&
                                Json.Str(blocks[0], "type") == "text" &&
                                Json.Str(blocks[1], "type") == "tool_use" &&
                                Json.Str(blocks[1], "name") == "get_weather" &&
                                Equals(Json.Get(usage, "input_tokens"), 120) &&
                                Equals(Json.Get(usage, "output_tokens"), 24) &&
                                Equals(Json.Get(usage, "cache_read_input_tokens"), 64),
                                "P1 Anthropic non-stream: verifies headers, text+tool_use content blocks, stop_reason, and cache_read_input_tokens");
                        }
                    }

                    // --- 2B. Anthropic /v1/messages SSE streaming sequence ---
                    using (var msgReq = new HttpRequestMessage(HttpMethod.Post, "v1/messages")) {
                        msgReq.Headers.Add("x-api-key", "sk-ant-test-key");
                        msgReq.Headers.Add("anthropic-version", "2023-06-01");
                        msgReq.Content = new StringContent(Json.Write(new {
                            model = "qwen4-35b-a3b",
                            max_tokens = 64,
                            stream = true,
                            messages = new[] { new { role = "user", content = "hi" } }
                        }), Encoding.UTF8, "application/json");
                        using (var resp = await http.SendAsync(msgReq)) {
                            string sse = await resp.Content.ReadAsStringAsync();
                            var events = new List<string>();
                            var textOut = new StringBuilder();
                            foreach (string rawLine in sse.Split(new[] { "\n" }, StringSplitOptions.None)) {
                                string line = rawLine.TrimEnd('\r');
                                if (line.StartsWith("event:", StringComparison.Ordinal))
                                    events.Add(line.Substring(6).Trim());
                                else if (line.StartsWith("data:", StringComparison.Ordinal)) {
                                    var obj = Json.Read(line.Substring(5).Trim());
                                    if (Json.Str(obj, "type") == "content_block_delta")
                                        textOut.Append(Json.Str(Json.Get(obj, "delta"), "text"));
                                }
                            }
                            Check(resp.StatusCode == HttpStatusCode.OK &&
                                events.SequenceEqual(new[] {
                                    "message_start", "content_block_start", "content_block_delta",
                                    "content_block_delta", "content_block_stop", "message_delta", "message_stop"
                                }) &&
                                textOut.ToString() == "Hi Claude!",
                                "P1 Anthropic SSE: verifies ordered message/content_block event sequence and text assembly");
                        }
                    }

                    // --- 2C. Anthropic error envelope + ArcaneServer.ProxyPostAsync header whitelist ---
                    using (var msgReq = new HttpRequestMessage(HttpMethod.Post, "v1/messages?mode=err401")) {
                        msgReq.Headers.Add("x-api-key", "bad-key");
                        msgReq.Headers.Add("anthropic-version", "2023-06-01");
                        msgReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                        using (var resp = await http.SendAsync(msgReq)) {
                            var body = Json.Read(await resp.Content.ReadAsStringAsync());
                            Check(resp.StatusCode == HttpStatusCode.Unauthorized &&
                                Json.Str(body, "type") == "error" &&
                                Json.Str(Json.Get(body, "error"), "type") == "authentication_error",
                                "P1 Anthropic errors: parses type=error authentication_error envelope");
                        }
                    }
                    using (var proxied = await server.ProxyPostAsync(
                        "v1/messages",
                        Encoding.UTF8.GetBytes("{\"model\":\"qwen4-35b-a3b\",\"max_tokens\":16,\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}]}"),
                        new Dictionary<string, string> {
                            ["anthropic-version"] = "2023-06-01",
                            ["X-Secret-Leak"] = "should-be-stripped"
                        },
                        token)) {
                        Check(proxied.StatusCode == HttpStatusCode.OK &&
                            capturedAnthropicVersion == "2023-06-01" &&
                            capturedAnthropicDisallowedHeader == null,
                            "P1 Anthropic ProxyPostAsync: forwards anthropic-version and strips disallowed headers");
                    }

                    // --- 3A. OpenAI /v1/responses non-stream via ArcaneServer.PostResponsesAsync ---
                    byte[] respReqBytes = Encoding.UTF8.GetBytes(Json.Write(new {
                        model = "qwen4-35b-a3b",
                        instructions = "Be concise.",
                        input = "What is 6 * 7?",
                        reasoning = new { effort = "medium" }
                    }));
                    using (var resp = await server.PostResponsesAsync(respReqBytes, null, token)) {
                        var reqSeen = Json.Read(capturedResponsesBody);
                        var body = Json.Read(await resp.Content.ReadAsStringAsync());
                        var outputItems = (object[])Json.Get(body, "output");
                        var msgContent = (object[])Json.Get(outputItems[1], "content");
                        var rTokens = Json.Get(Json.Get(Json.Get(body, "usage"), "output_tokens_details"), "reasoning_tokens");
                        Check(resp.StatusCode == HttpStatusCode.OK &&
                            Json.Str(reqSeen, "instructions") == "Be concise." &&
                            Json.Str(reqSeen, "input") == "What is 6 * 7?" &&
                            Json.Str(Json.Get(reqSeen, "reasoning"), "effort") == "medium" &&
                            Json.Str(body, "status") == "completed" &&
                            outputItems.Length == 2 &&
                            Json.Str(outputItems[0], "type") == "reasoning" &&
                            Json.Str(msgContent[0], "text") == "42" &&
                            Equals(rTokens, 12),
                            "P1 Responses non-stream: verifies input/instructions/reasoning request, completed output, and reasoning_tokens");
                    }

                    // --- 3B. OpenAI /v1/responses SSE streaming ---
                    byte[] respStreamBytes = Encoding.UTF8.GetBytes(Json.Write(new {
                        model = "qwen4-35b-a3b",
                        instructions = "Think step by step.",
                        input = "Hi",
                        reasoning = new { effort = "low" },
                        stream = true
                    }));
                    using (var resp = await server.PostResponsesAsync(respStreamBytes, null, token)) {
                        string sse = await resp.Content.ReadAsStringAsync();
                        var events = new List<string>();
                        var textOut = new StringBuilder();
                        object completedReasoningTokens = null;
                        foreach (string rawLine in sse.Split(new[] { "\n" }, StringSplitOptions.None)) {
                            string line = rawLine.TrimEnd('\r');
                            if (line.StartsWith("event:", StringComparison.Ordinal))
                                events.Add(line.Substring(6).Trim());
                            else if (line.StartsWith("data:", StringComparison.Ordinal)) {
                                var obj = Json.Read(line.Substring(5).Trim());
                                string type = Json.Str(obj, "type");
                                if (type == "response.output_text.delta")
                                    textOut.Append(Json.Str(obj, "delta"));
                                else if (type == "response.completed")
                                    completedReasoningTokens = Json.Get(Json.Get(Json.Get(Json.Get(obj, "response"), "usage"), "output_tokens_details"), "reasoning_tokens");
                            }
                        }
                        Check(resp.StatusCode == HttpStatusCode.OK &&
                            events.SequenceEqual(new[] {
                                "response.created", "response.output_text.delta",
                                "response.output_text.delta", "response.completed"
                            }) &&
                            textOut.ToString() == "Reasoned reply." &&
                            Equals(completedReasoningTokens, 8),
                            "P1 Responses SSE: verifies response.created -> output_text.delta -> response.completed sequence and reasoning_tokens");
                    }

                    // --- 3C. OpenAI /v1/responses malformed 400 error ---
                    byte[] badRespBytes = Encoding.UTF8.GetBytes("{\"model\":\"qwen4-35b-a3b\"}");
                    using (var resp = await server.PostResponsesAsync(badRespBytes, null, token)) {
                        var err = Json.Get(Json.Read(await resp.Content.ReadAsStringAsync()), "error");
                        Check(resp.StatusCode == HttpStatusCode.BadRequest &&
                            Json.Str(err, "code") == "missing_input" &&
                            Json.Str(err, "type") == "invalid_request_error",
                            "P1 Responses errors: missing input returns 400 invalid_request_error envelope");
                    }
                }
            } finally {
                serverCts.Cancel();
                listener.Stop();
                try { await serverTask; } catch { }
                serverCts.Dispose();
            }
        }
    }

    static void WriteJson(HttpListenerResponse response, int statusCode, object payload)
    {
        WriteRawJson(response, statusCode, Json.Write(payload));
    }

    static void WriteRawJson(HttpListenerResponse response, int statusCode, string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.Close(bytes, false);
    }

    static void WriteSse(HttpListenerResponse response, string body)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        response.StatusCode = 200;
        response.ContentType = "text/event-stream; charset=utf-8";
        response.Close(bytes, false);
    }
}
