using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckTrackO1Backend()
    {
        CheckTrackO1EnvCompat();
        CheckTrackO1ToolChoiceValidation();
        await CheckTrackO1ArcaneCapV1PeerListService();
    }

    static void CheckTrackO1EnvCompat()
    {
        // 1. Name normalization (ARCANE_*, B70_*, bare suffix, invalid rejection)
        ArcaneEnvironmentCompat.NormalizePair("ARCANE_HOST_CACHE_MB", out string c1, out string l1);
        ArcaneEnvironmentCompat.NormalizePair("B70_HOST_CACHE_MB", out string c2, out string l2);
        ArcaneEnvironmentCompat.NormalizePair("HOST_CACHE_MB", out string c3, out string l3);
        Check(c1 == "ARCANE_HOST_CACHE_MB" && l1 == "B70_HOST_CACHE_MB" &&
            c2 == "ARCANE_HOST_CACHE_MB" && l2 == "B70_HOST_CACHE_MB" &&
            c3 == "ARCANE_HOST_CACHE_MB" && l3 == "B70_HOST_CACHE_MB" &&
            ArcaneEnvironmentCompat.ToCanonicalName("B70_API_KEY") == "ARCANE_API_KEY" &&
            ArcaneEnvironmentCompat.ToLegacyName("ARCANE_API_KEY") == "B70_API_KEY",
            "O1 U9: NormalizePair/ToCanonicalName/ToLegacyName map ARCANE_*, B70_*, and bare suffixes cleanly");

        foreach (string badName in new[] { "", "   ", "ARCANE_", "B70_", "BAD NAME", "A=B", "BAD\nKEY", "1INVALID" }) {
            bool threw = false;
            try { ArcaneEnvironmentCompat.ToCanonicalName(badName); }
            catch (ArgumentException) { threw = true; }
            Check(threw, "O1 U9: rejects invalid env name '" + badName.Replace("\n", "\\n") + "'");
        }

        // 2. Precedence: ARCANE_* wins over B70_*, whitespace-only treated as unset unless raw=true
        Func<IDictionary<string, string>, Func<string, string>> makeGetter = dict => key => {
            string val;
            return dict.TryGetValue(key, out val) ? val : null;
        };

        var onlyArcane = new Dictionary<string, string> { ["ARCANE_HOST_CACHE_MB"] = " 2048 " };
        var rArc = ArcaneEnvironmentCompat.Lookup("B70_HOST_CACHE_MB", "512", false, makeGetter(onlyArcane));
        Check(rArc.Source == EnvironmentValueSource.Arcane && rArc.Value == "2048" &&
            rArc.MatchedVariable == "ARCANE_HOST_CACHE_MB" && !rArc.UsedLegacyFallback &&
            !rArc.HasBothSet && rArc.DeprecationWarning == null,
            "O1 U9: canonical ARCANE_* resolves trimmed with Source=Arcane and no deprecation warning");

        var onlyLegacy = new Dictionary<string, string> { ["B70_HOST_CACHE_MB"] = "1024" };
        var rLeg = ArcaneEnvironmentCompat.Lookup("ARCANE_HOST_CACHE_MB", "512", false, makeGetter(onlyLegacy));
        Check(rLeg.Source == EnvironmentValueSource.LegacyB70 && rLeg.Value == "1024" &&
            rLeg.MatchedVariable == "B70_HOST_CACHE_MB" && rLeg.UsedLegacyFallback &&
            !rLeg.HasBothSet && rLeg.DeprecationWarning != null && rLeg.DeprecationWarning.Contains("deprecated"),
            "O1 U9: legacy B70_* falls back transparently with Source=LegacyB70 and deprecation warning");

        var bothSame = new Dictionary<string, string> {
            ["ARCANE_HOST_CACHE_MB"] = "4096",
            ["B70_HOST_CACHE_MB"] = "4096"
        };
        var rBothSame = ArcaneEnvironmentCompat.Lookup("ARCANE_HOST_CACHE_MB", "512", false, makeGetter(bothSame));
        Check(rBothSame.Source == EnvironmentValueSource.Arcane && rBothSame.Value == "4096" &&
            rBothSame.HasBothSet && rBothSame.DeprecationWarning == null,
            "O1 U9: matching ARCANE_* and B70_* select ARCANE_* cleanly without conflict warning");

        var bothDiff = new Dictionary<string, string> {
            ["ARCANE_HOST_CACHE_MB"] = "4096",
            ["B70_HOST_CACHE_MB"] = "1024"
        };
        var rBothDiff = ArcaneEnvironmentCompat.Lookup("B70_HOST_CACHE_MB", "512", false, makeGetter(bothDiff));
        Check(rBothDiff.Source == EnvironmentValueSource.Arcane && rBothDiff.Value == "4096" &&
            rBothDiff.HasBothSet && rBothDiff.DeprecationWarning != null && rBothDiff.DeprecationWarning.Contains("different values"),
            "O1 U9: conflicting ARCANE_* and B70_* prefer ARCANE_* and emit conflict deprecation warning");

        var wsArcane = new Dictionary<string, string> {
            ["ARCANE_HOST_CACHE_MB"] = "   ",
            ["B70_HOST_CACHE_MB"] = "1536"
        };
        var rWsFallback = ArcaneEnvironmentCompat.Lookup("ARCANE_HOST_CACHE_MB", "512", false, makeGetter(wsArcane));
        var rWsRaw = ArcaneEnvironmentCompat.Lookup("ARCANE_HOST_CACHE_MB", "512", true, makeGetter(wsArcane));
        Check(rWsFallback.Source == EnvironmentValueSource.LegacyB70 && rWsFallback.Value == "1536" &&
            rWsRaw.Source == EnvironmentValueSource.Arcane && rWsRaw.Value == "   ",
            "O1 U9: whitespace-only ARCANE_* falls back to B70_* by default and stays verbatim when raw=true");

        var rDef = ArcaneEnvironmentCompat.LookupFromDictionary(new Dictionary<string, string>(), "ARCANE_API_KEY", "fallback");
        Check(rDef.Source == EnvironmentValueSource.Default && rDef.Value == "fallback" && rDef.MatchedVariable == null,
            "O1 U9: unset pair returns default value with Source=Default");

        // 3. Typed helpers: GetInt / TryGetInt / GetBool
        Check(ArcaneEnvironmentCompat.GetInt("ARCANE_HOST_CACHE_MB", 256, 512, 8192, makeGetter(onlyLegacy)) == 1024 &&
            ArcaneEnvironmentCompat.GetInt("ARCANE_HOST_CACHE_MB", 256, 2048, 8192, makeGetter(onlyLegacy)) == 256 &&
            ArcaneEnvironmentCompat.GetInt("ARCANE_HOST_CACHE_MB", 256, null, null, makeGetter(new Dictionary<string, string> {
                ["ARCANE_HOST_CACHE_MB"] = "not-an-int",
                ["B70_HOST_CACHE_MB"] = "1024"
            })) == 256,
            "O1 U9: GetInt respects bounds and does not bypass invalid explicit ARCANE_* to legacy B70_*");

        Check(ArcaneEnvironmentCompat.GetBool("ARCANE_ZERO_ARCHIVE", false, makeGetter(new Dictionary<string, string> { ["B70_ZERO_ARCHIVE"] = "yes" })) &&
            !ArcaneEnvironmentCompat.GetBool("ARCANE_ZERO_ARCHIVE", true, makeGetter(new Dictionary<string, string> { ["ARCANE_ZERO_ARCHIVE"] = "off" })) &&
            ArcaneEnvironmentCompat.GetBool("ARCANE_ZERO_ARCHIVE", true, makeGetter(new Dictionary<string, string> { ["ARCANE_ZERO_ARCHIVE"] = "maybe" })),
            "O1 U9: GetBool parses truthy/falsy values across ARCANE_* and B70_* aliases");

        // 4. SetWithLegacyAlias / RemovePair + Catalog.RecommendedServerEnv integration
        var emitted = new Dictionary<string, string>(StringComparer.Ordinal);
        ArcaneEnvironmentCompat.SetWithLegacyAlias(emitted, "ARCANE_HOST_CACHE_MB", "2048");
        Check(emitted["ARCANE_HOST_CACHE_MB"] == "2048" && emitted["B70_HOST_CACHE_MB"] == "2048" &&
            ArcaneEnvironmentCompat.ReadHostCacheMb(emitted).Value == "2048",
            "O1 U9: SetWithLegacyAlias writes both ARCANE_* and B70_* keys");
        ArcaneEnvironmentCompat.RemovePair(emitted, "B70_HOST_CACHE_MB");
        Check(!emitted.ContainsKey("ARCANE_HOST_CACHE_MB") && !emitted.ContainsKey("B70_HOST_CACHE_MB"),
            "O1 U9: RemovePair removes both canonical and legacy keys");

        var inkPreset = Catalog.FindById("inkling-2-mini");
        var inkEnv = inkPreset.RecommendedServerEnv();
        var nemoPreset = Catalog.FindById("mistral-5-nano-nemochonk-95b");
        var nemoEnv = nemoPreset.RecommendedServerEnv(requestedHostCacheMiB: 2048);
        Check(inkEnv["ARCANE_HOST_CACHE_MB"] == "1024" && inkEnv["B70_HOST_CACHE_MB"] == "1024" &&
            !nemoEnv.ContainsKey("ARCANE_HOST_CACHE_MB") && !nemoEnv.ContainsKey("B70_HOST_CACHE_MB"),
            "O1 U9: Catalog.RecommendedServerEnv emits both ARCANE_HOST_CACHE_MB and B70_HOST_CACHE_MB, and omits both on NemoChonk");

        var bridgeEnv = ArcaneP2PBridgeClient.BuildBridgeEnvironment(new ArcaneP2PBridgeOptions { ZeroArchive = true });
        Check(bridgeEnv[ArcaneEnvironmentCompat.ZeroArchiveCanonical] == "1",
            "O1 U9: ArcaneP2PBridgeClient emits ARCANE_ZERO_ARCHIVE=1 via shared constant");
    }

    static void CheckTrackO1ToolChoiceValidation()
    {
        const string toolsJson = "[" +
            "{\"type\":\"function\",\"function\":{\"name\":\"search_docs\",\"parameters\":{\"type\":\"object\"}}}," +
            "{\"type\":\"function\",\"function\":{\"name\":\"get_weather\",\"parameters\":{\"type\":\"object\"}}}" +
            "]";

        // 1. Positive matrix: unspecified/null, auto, none, required (with tools), valid named function
        var rNull = ToolChoiceValidator.ValidateJson("null", toolsJson);
        var rAuto = ToolChoiceValidator.ValidateJson("\"auto\"", toolsJson);
        var rNone = ToolChoiceValidator.ValidateJson("\"none\"", "[]");
        var rReq = ToolChoiceValidator.ValidateJson("\"required\"", toolsJson);
        var rNamed = ToolChoiceValidator.ValidateJson("{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}", toolsJson);
        Check(rNull.IsValid && rNull.Kind == ToolChoiceKind.Unspecified &&
            rAuto.IsValid && rAuto.Kind == ToolChoiceKind.Auto &&
            rNone.IsValid && rNone.Kind == ToolChoiceKind.None &&
            rReq.IsValid && rReq.Kind == ToolChoiceKind.Required &&
            rNamed.IsValid && rNamed.Kind == ToolChoiceKind.NamedFunction && rNamed.FunctionName == "get_weather" &&
            rNamed.AvailableTools.SequenceEqual(new[] { "get_weather", "search_docs" }) &&
            rNamed.NormalizedToolChoiceJson == "{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}",
            "O1 U1: accepts null/auto/none/required (with tools) and declared named function object");

        // 2. Negative matrix: string modes & required without tools
        Check(!ToolChoiceValidator.ValidateJson("\"required\"", "[]").IsValid &&
            ToolChoiceValidator.ValidateJson("\"required\"", null).ErrorCode == "tool_choice_required_without_tools",
            "O1 U1: rejects tool_choice='required' when declared tools list is empty or omitted");

        foreach (string badMode in new[] { "\"AUTO\"", "\" auto \"", "\"any\"", "\"function\"", "\"\"", "\"   \"" }) {
            var res = ToolChoiceValidator.ValidateJson(badMode, toolsJson);
            Check(!res.IsValid && res.ErrorCode == "unknown_tool_choice_mode",
                "O1 U1: rejects unknown string tool_choice literal " + badMode);
        }

        // 3. Negative matrix: undeclared, case mismatch, no tools, duplicate tools
        var rUnknown = ToolChoiceValidator.ValidateJson("{\"type\":\"function\",\"function\":{\"name\":\"delete_all\"}}", toolsJson);
        string errJson = rUnknown.ToOpenAiErrorJson();
        Check(!rUnknown.IsValid && rUnknown.ErrorCode == "tool_choice_undeclared_function" &&
            rUnknown.ErrorMessage.Contains("get_weather, search_docs") &&
            errJson.Contains("invalid_request_error") && errJson.Contains("tool_choice_undeclared_function"),
            "O1 U1: rejects undeclared tool_choice function with sorted available tools list and OpenAI error JSON");

        var rCase = ToolChoiceValidator.ValidateJson("{\"type\":\"function\",\"function\":{\"name\":\"Get_Weather\"}}", toolsJson);
        Check(!rCase.IsValid && rCase.ErrorCode == "tool_choice_undeclared_function",
            "O1 U1: enforces exact case-sensitive match for named tool_choice");

        var rNoTools = ToolChoiceValidator.ValidateJson("{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}", "[]");
        Check(!rNoTools.IsValid && rNoTools.ErrorCode == "tool_choice_no_declared_tools",
            "O1 U1: rejects named tool_choice when no tools are declared");

        const string dupToolsJson = "[" +
            "{\"type\":\"function\",\"function\":{\"name\":\"dup_fn\"}}," +
            "{\"type\":\"function\",\"function\":{\"name\":\"dup_fn\"}}" +
            "]";
        var rDupTools = ToolChoiceValidator.ValidateJson("\"auto\"", dupToolsJson);
        Check(!rDupTools.IsValid && rDupTools.ErrorCode == "duplicate_tool_name" && rDupTools.ErrorMessage.Contains("dup_fn"),
            "O1 U1: rejects duplicate tool declarations even for string mode tool_choice");

        // 4. Negative matrix: malformed structured objects, extra fields, wrong types, invalid names
        var negativeCases = new[] {
            Tuple.Create("123", "invalid_tool_choice_type"),
            Tuple.Create("true", "invalid_tool_choice_type"),
            Tuple.Create("[]", "invalid_tool_choice_type"),
            Tuple.Create("{}", "tool_choice_missing_type"),
            Tuple.Create("{\"type\":\"auto\",\"function\":{\"name\":\"get_weather\"}}", "tool_choice_invalid_type"),
            Tuple.Create("{\"type\":123,\"function\":{\"name\":\"get_weather\"}}", "tool_choice_invalid_type"),
            Tuple.Create("{\"type\":\"function\"}", "tool_choice_missing_function"),
            Tuple.Create("{\"type\":\"function\",\"function\":\"get_weather\"}", "tool_choice_missing_function"),
            Tuple.Create("{\"type\":\"function\",\"function\":{}}", "tool_choice_missing_function_name"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"\"}}", "tool_choice_invalid_function_name"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"bad name\"}}", "tool_choice_invalid_function_name"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"bad.name\"}}", "tool_choice_invalid_function_name"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"" + new string('a', 65) + "\"}}", "tool_choice_invalid_function_name"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"get_weather\"},\"mode\":\"auto\"}", "tool_choice_extra_field"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":\"get_weather\",\"arguments\":\"{}\"}}", "tool_choice_extra_field"),
            Tuple.Create("{bad json", "invalid_json"),
            Tuple.Create("{\"type\":\"function\",\"type\":\"function\",\"function\":{\"name\":\"get_weather\"}}", "duplicate_json_key"),
            Tuple.Create("{\"type\":\"function\",\"function\":{\"name\":NaN}}", "invalid_json")
        };
        foreach (var tc in negativeCases) {
            var res = ToolChoiceValidator.ValidateJson(tc.Item1, toolsJson);
            Check(!res.IsValid && res.ErrorCode == tc.Item2,
                "O1 U1: rejects '" + (tc.Item1.Length > 40 ? tc.Item1.Substring(0, 40) + "..." : tc.Item1) +
                "' with " + tc.Item2 + " (got " + (res.ErrorCode ?? "valid") + ")");
        }

        // 5. Full request payload validation & normalization
        string fullReq = "{\"model\":\"local\",\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}],\"tools\":" +
            toolsJson + ",\"tool_choice\":{\"type\":\"function\",\"function\":{\"name\":\"search_docs\"}}}";
        var normRes = ToolChoiceValidator.ValidateAndNormalizeRequestJson(fullReq);
        Check(normRes.IsValid && normRes.Kind == ToolChoiceKind.NamedFunction &&
            normRes.FunctionName == "search_docs" &&
            normRes.NormalizedRequest.ContainsKey("messages") &&
            normRes.NormalizedRequestJson.Contains("\"tool_choice\":{\"type\":\"function\",\"function\":{\"name\":\"search_docs\"}}"),
            "O1 U1: ValidateAndNormalizeRequestJson validates and preserves full chat request payload");

        string nullChoiceReq = "{\"model\":\"local\",\"tool_choice\":null,\"tools\":" + toolsJson + "}";
        var nullChoiceRes = ToolChoiceValidator.ValidateAndNormalizeRequestJson(nullChoiceReq);
        Check(nullChoiceRes.IsValid && !nullChoiceRes.NormalizedRequest.ContainsKey("tool_choice"),
            "O1 U1: ValidateAndNormalizeRequestJson drops explicit null tool_choice cleanly");

        // 6. Generation.Validate integration
        var genOk = new Generation {
            ToolText = toolsJson,
            ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("get_weather")
        };
        genOk.Validate(new Features { Tools = true });
        Check(genOk.ToolChoice is IDictionary<string, object> &&
            Json.Str(Json.Get(genOk.ToolChoice, "function"), "name") == "get_weather",
            "O1 U1: Generation.Validate accepts and normalizes valid declared named tool_choice");

        bool genBadRejected = false;
        try {
            var genBad = new Generation {
                ToolText = toolsJson,
                ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("nonexistent_fn")
            };
            genBad.Validate(new Features { Tools = true });
        } catch (ArgumentException ex) { genBadRejected = ex.Message.Contains("get_weather"); }
        Check(genBadRejected, "O1 U1: Generation.Validate rejects undeclared named tool_choice");

        bool genNoCapRejected = false;
        try {
            var genNoCap = new Generation { ToolChoice = "auto" };
            genNoCap.Validate(new Features { Tools = false });
        } catch (ArgumentException) { genNoCapRejected = true; }
        Check(genNoCapRejected, "O1 U1: Generation.Validate rejects tool_choice when model lacks tool capability");
    }

    static async Task CheckTrackO1ArcaneCapV1PeerListService()
    {
        // 1. SSRF / loopback URI guard
        Check(ArcaneCapV1PeerListService.ValidateEndpointUri("http://127.0.0.1:8081/v1/fleet/peers").Host == "127.0.0.1" &&
            ArcaneCapV1PeerListService.ValidateEndpointUri("http://localhost:8081/v1/fleet/peers").Host == "localhost" &&
            ArcaneCapV1PeerListService.ValidateEndpointUri("http://[::1]:8081/v1/fleet/peers").IsLoopback &&
            ArcaneCapV1PeerListService.ValidateEndpointUri("https://127.0.0.1:8443/v1/fleet/peers").Scheme == "https" &&
            ArcaneCapV1PeerListService.ValidateEndpointUri("https://fleet.example.com/v1/fleet/peers", allowRemoteEndpoint: true).Scheme == "https",
            "O1 cap-v1 URI: allows loopback http/https and explicitly opted-in remote https");

        foreach (string badUri in new[] {
            "",
            "http://example.com/v1/fleet/peers",
            "https://example.com/v1/fleet/peers",
            "http://192.168.1.50:8081/v1/fleet/peers",
            "http://localhost.evil.com:8081/v1/fleet/peers",
            "http://0.0.0.0:8081/v1/fleet/peers",
            "http://[::]:8081/v1/fleet/peers",
            "http://*:8081/v1/fleet/peers",
            "http://user:pass@127.0.0.1:8081/v1/fleet/peers",
            "http://127.0.0.1:8081/v1/fleet/peers#frag",
            "ftp://127.0.0.1:8081/v1/fleet/peers"
        }) {
            bool rejected = false;
            try { ArcaneCapV1PeerListService.ValidateEndpointUri(badUri, allowRemoteEndpoint: false); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "O1 cap-v1 URI: rejects '" + badUri + "' fail-closed");
        }

        Check(!ArcaneCapV1PeerListService.TryValidateEndpointUri("http://fleet.example.com/v1/fleet/peers", true, out _, out string rc1, out _) &&
            rc1 == "non_loopback_rejected" &&
            !ArcaneCapV1PeerListService.TryValidateEndpointUri("https://0.0.0.0:8443/v1/fleet/peers", true, out _, out string rc2, out _) &&
            rc2 == "non_loopback_rejected",
            "O1 cap-v1 URI: rejects remote cleartext http:// and wildcard https:// even when AllowRemoteEndpoint=true");

        // 2. Snapshot JSON parsing, capability filtering, staleness TTL pruning, deterministic sort
        var asOf = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        string validPayload = Json.Write(new {
            schema = "arcane-cap-v1",
            generated_at_utc = "2027-01-02T10:00:00Z",
            peers = new object[] {
                new {
                    peer_id = "turind8-gpu",
                    display_name = "TurinD8 B70",
                    runtime = "arcane-v2.13",
                    provider = "arcane-local",
                    host = "127.0.0.1:8001",
                    gpus = new object[] { new { name = "Intel Arc Pro B70", vram_gb = 32 } },
                    models = new[] { "qwen4-35b-a3b", "minicpm-o-5.5" },
                    capabilities = new[] { "code", "gpu", "subagents", "handoff-v1", "voice", "vision" },
                    status = "online",
                    last_seen_utc = "2027-01-02T09:59:50Z",
                    latency_ms = 12.5
                },
                new {
                    peer_id = "win11-gpu-fast",
                    display_name = "Win11 B70",
                    runtime = "arcane-v2.13",
                    provider = "arcane-local",
                    host = "127.0.0.1:8002",
                    gpus = new object[] { new { name = "Intel Arc Pro B70", vram_mb = 32768 } },
                    models = new[] { "qwen4-35b-a3b" },
                    capabilities = new[] { "code", "gpu", "handoff-v1" },
                    status = "online",
                    last_seen_utc = "2027-01-02T09:59:55Z",
                    latency_ms = 4.2
                },
                new {
                    peer_id = "mac-busy",
                    display_name = "Mac Busy",
                    runtime = "arcane-mac-1.0",
                    provider = "metal",
                    host = "127.0.0.1:8003",
                    gpus = new object[] { "Apple M4 Max 64GB" },
                    total_vram_gb = 64,
                    models = new[] { "qwen4-35b-a3b" },
                    capabilities = new[] { "code", "gpu", "handoff-v1" },
                    status = "busy",
                    last_seen_utc = "2027-01-02T09:59:45Z",
                    latency_ms = 8.0
                },
                new {
                    peer_id = "stale-node",
                    display_name = "Old Node",
                    runtime = "arcane-v2.12",
                    provider = "arcane-local",
                    host = "127.0.0.1:8004",
                    gpus = new object[] { "Intel Arc Pro B70" },
                    models = new[] { "qwen4-35b-a3b" },
                    capabilities = new[] { "code", "gpu", "handoff-v1" },
                    status = "online",
                    last_seen_utc = "2027-01-02T09:55:00Z",
                    latency_ms = 1.0
                },
                new {
                    peer_id = "offline-node",
                    display_name = "Offline Node",
                    runtime = "arcane-v2.12",
                    provider = "arcane-local",
                    host = "127.0.0.1:8005",
                    capabilities = new[] { "code" },
                    status = "offline",
                    last_seen_utc = "2027-01-02T08:00:00Z",
                    latency_ms = 2.0
                }
            }
        });

        using (var svc = new ArcaneCapV1PeerListService(new ArcaneCapV1PeerListOptions {
            Timeout = TimeSpan.FromMilliseconds(300),
            MaxPayloadBytes = 8192,
            DefaultStaleTtl = TimeSpan.FromSeconds(60)
        })) {
            var parsed = svc.ParseSnapshotJson(validPayload, asOf, TimeSpan.FromSeconds(60));
            Check(parsed.Success && parsed.Snapshot.Peers.Length == 5 &&
                parsed.Snapshot.OnlineCount == 2 && parsed.Snapshot.BusyCount == 1 &&
                parsed.Snapshot.StaleCount == 1 && parsed.Snapshot.OfflineCount == 1 &&
                parsed.Snapshot.Peers.Single(p => p.PeerId == "stale-node").IsStale &&
                parsed.Snapshot.Peers.Single(p => p.PeerId == "offline-node").Status == ArcaneCapV1PeerStatus.Offline,
                "O1 cap-v1 Parse: parses full peer contract and marks expired online peer as stale without overwriting offline");

            var gpuHandoff = svc.FilterAndSortPeers(parsed.Snapshot, new ArcaneCapV1PeerFilter {
                RequiredCapabilities = new[] { "gpu", "handoff-v1" },
                RequiredModel = "qwen4-35b-a3b",
                MinVramGb = 32
            });
            Check(gpuHandoff.Select(p => p.PeerId).SequenceEqual(new[] { "turind8-gpu", "win11-gpu-fast", "mac-busy" }),
                "O1 cap-v1 Sort: ranks online before busy, more capabilities before fewer, and excludes stale/offline by default");

            var withStale = svc.FilterAndSortPeers(parsed.Snapshot, new ArcaneCapV1PeerFilter {
                RequiredCapabilities = new[] { "handoff-v1" },
                IncludeBusy = false,
                IncludeStale = true
            });
            Check(withStale.Select(p => p.PeerId).SequenceEqual(new[] { "turind8-gpu", "win11-gpu-fast", "stale-node" }),
                "O1 cap-v1 Filter: respects IncludeBusy=false and IncludeStale=true deterministically");

            var ad = parsed.Snapshot.Peers.Single(p => p.PeerId == "turind8-gpu").ToAdvertisement();
            Check(ad.Protocol == "arcane-cap-v1" && ad.PeerId == "turind8-gpu" && ad.HasFeature("handoff-v1"),
                "O1 cap-v1 Interop: ToAdvertisement produces valid ArcaneCapabilityAdvertisement");

            // Schema failure cases
            Check(svc.ParseSnapshotJson("{\"schema\":\"wrong-v0\",\"peers\":[]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\"}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"../evil\",\"status\":\"online\"}]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"p1\",\"status\":\"online\"},{\"peer_id\":\"p1\",\"status\":\"online\"}]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"p1\",\"status\":\"mystery\"}]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"p1\",\"status\":\"online\",\"latency_ms\":-1}]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"p1\",\"status\":\"online\",\"last_seen_utc\":\"not-a-date\"}]}").ErrorCode == "invalid_schema" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"peers\":[{\"peer_id\":\"p1\",\"status\":\"online\",\"latency_ms\":NaN}]}").ErrorCode == "invalid_json" &&
                svc.ParseSnapshotJson("{\"schema\":\"arcane-cap-v1\",\"schema\":\"arcane-cap-v1\",\"peers\":[]}").ErrorCode == "duplicate_json_key",
                "O1 cap-v1 Fail-Closed: rejects bad schema, traversal/dup peer IDs, invalid status/latency/timestamp, NaN, and duplicate keys");

            // 3. Live loopback HttpListener mock-server integration tests
            string baseUrl = "http://127.0.0.1:" + FreePort();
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
                                if (path == "/v1/fleet/peers") {
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.ContentType = "application/json; charset=utf-8";
                                    ctx.Response.Close(Encoding.UTF8.GetBytes(validPayload), false);
                                } else if (path == "/malformed") {
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.ContentType = "application/json";
                                    ctx.Response.Close(Encoding.UTF8.GetBytes("{broken json"), false);
                                } else if (path == "/dup") {
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.ContentType = "application/json";
                                    ctx.Response.Close(Encoding.UTF8.GetBytes("{\"schema\":\"arcane-cap-v1\",\"peers\":[],\"peers\":[]}"), false);
                                } else if (path == "/oversized") {
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.ContentType = "application/json";
                                    string huge = "{\"schema\":\"arcane-cap-v1\",\"pad\":\"" + new string('x', 10000) + "\",\"peers\":[]}";
                                    ctx.Response.Close(Encoding.UTF8.GetBytes(huge), false);
                                } else if (path == "/badutf8") {
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.ContentType = "application/json";
                                    ctx.Response.Close(new byte[] { 0xFF, 0xFE, 0x80 }, false);
                                } else if (path == "/unavail") {
                                    ctx.Response.StatusCode = 503;
                                    ctx.Response.ContentType = "application/json";
                                    ctx.Response.Close(Encoding.UTF8.GetBytes("{\"error\":\"busy\"}"), false);
                                } else if (path == "/redirect") {
                                    ctx.Response.StatusCode = 302;
                                    ctx.Response.Headers["Location"] = "https://example.com/ssrf";
                                    ctx.Response.Close();
                                } else if (path == "/slow") {
                                    await Task.Delay(1200, serverCts.Token).ConfigureAwait(false);
                                    ctx.Response.StatusCode = 200;
                                    ctx.Response.Close(Encoding.UTF8.GetBytes(validPayload), false);
                                } else {
                                    ctx.Response.StatusCode = 404;
                                    ctx.Response.Close();
                                }
                            } catch {
                                try { ctx.Response.Abort(); } catch { }
                            }
                        });
                    }
                });

                try {
                    var okRes = await svc.FetchPeersAsync(baseUrl + "/v1/fleet/peers", asOf, TimeSpan.FromSeconds(60));
                    Check(okRes.Success && okRes.StatusCode == 200 && okRes.Snapshot.Peers.Length == 5 &&
                        okRes.Snapshot.OnlineCount == 2 && okRes.Snapshot.StaleCount == 1,
                        "O1 Live Loopback: fetches 200 OK arcane-cap-v1 peer list and applies staleness TTL");

                    var badJsonRes = await svc.FetchPeersAsync(baseUrl + "/malformed");
                    Check(!badJsonRes.Success && badJsonRes.StatusCode == 200 && badJsonRes.ErrorCode == "invalid_json",
                        "O1 Live Loopback: malformed JSON fails closed with invalid_json");

                    var dupRes = await svc.FetchPeersAsync(baseUrl + "/dup");
                    Check(!dupRes.Success && dupRes.StatusCode == 200 && dupRes.ErrorCode == "duplicate_json_key",
                        "O1 Live Loopback: duplicate JSON key fails closed with duplicate_json_key");

                    var bigRes = await svc.FetchPeersAsync(baseUrl + "/oversized");
                    Check(!bigRes.Success && bigRes.ErrorCode == "payload_too_large",
                        "O1 Live Loopback: oversized response body rejected before unbounded buffering");

                    var utf8Res = await svc.FetchPeersAsync(baseUrl + "/badutf8");
                    Check(!utf8Res.Success && utf8Res.ErrorCode == "invalid_utf8",
                        "O1 Live Loopback: invalid UTF-8 bytes fail closed with invalid_utf8");

                    var err503 = await svc.FetchPeersAsync(baseUrl + "/unavail");
                    Check(!err503.Success && err503.StatusCode == 503 && err503.ErrorCode == "http_error",
                        "O1 Live Loopback: HTTP 503 fails closed cleanly with StatusCode=503");

                    var redir = await svc.FetchPeersAsync(baseUrl + "/redirect");
                    Check(!redir.Success && redir.StatusCode == 302 && redir.ErrorCode == "http_error",
                        "O1 Live Loopback: HTTP 302 redirect is NOT followed (SSRF guard)");

                    var slow = await svc.FetchPeersAsync(baseUrl + "/slow");
                    Check(!slow.Success && slow.ErrorCode == "timeout",
                        "O1 Live Loopback: slow endpoint exceeding Timeout fails closed with timeout");

                    var ssrf = await svc.FetchPeersAsync("http://example.com/v1/fleet/peers");
                    Check(!ssrf.Success && ssrf.ErrorCode == "non_loopback_rejected",
                        "O1 Live Loopback: non-loopback URI fails closed client-side without network call");
                } finally {
                    serverCts.Cancel();
                    listener.Stop();
                    try { await serverTask; } catch { }
                    serverCts.Dispose();
                }
            }
        }
    }
}
