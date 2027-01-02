using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static int ReserveLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static async Task CheckWaveHNOnboardingAndReadinessApi()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-wave-hn-" + Guid.NewGuid().ToString("N"));
        string zipDir = Path.Combine(tmpRoot, "zips");
        string installRoot = Path.Combine(tmpRoot, "engines");
        string modelsRoot = Path.Combine(tmpRoot, "models");
        Directory.CreateDirectory(zipDir);
        Directory.CreateDirectory(installRoot);
        Directory.CreateDirectory(modelsRoot);

        try {
            // 1. Atomic Win11 portable engine ZIP install -> verified installed bundle under installRoot
            string engineZip = Path.Combine(zipDir, "arcane-v2.11-universal-bmg_g31-win64-x86_64.zip");
            string engineSha = CreateSyntheticWin11BundleZip(engineZip);
            var installed = await WindowsEngineInstaller.InstallFromZipAsync(engineZip, installRoot, expectedZipSha256: engineSha);
            Check(installed.Success, "Wave HN E2E: WindowsEngineInstaller installs synthetic v2.11 bundle");

            // 2. Populate synthetic local model directories: Qwen4 (2 shards + DBlaze-V4 + vision), Inkling-2-Mini (+ DFlash2), MiniCPM-o 5.5 (all 10 4-tower files)
            string q4Dir = Path.Combine(modelsRoot, "qwen4");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf"), "qwen4exp");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"), "qwen4exp");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "mmproj-BF16.gguf"), "clip");
            Directory.CreateDirectory(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B"));
            File.WriteAllText(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B", "config.json"), "{}");
            File.WriteAllText(Path.Combine(q4Dir, "DBlaze-V4-Qwen4-35B-A3B", "model.safetensors"), "DFLASH2");

            string inkDir = Path.Combine(modelsRoot, "inkling");
            WriteMinimalGgufFile(Path.Combine(inkDir, "Inkling-2-Mini-UD-IQ4_XS.gguf"), "inkling2");
            WriteMinimalGgufFile(Path.Combine(inkDir, "dflash2-Inkling-2-Mini-Q8_0.gguf"), "inkling2");

            string omniDir = Path.Combine(modelsRoot, "minicpmo");
            var omniPreset = Catalog.FindById("minicpm-o-5.5-omni");
            foreach (var art in omniPreset.BundleFiles)
                WriteMinimalGgufFile(Path.Combine(omniDir, art.RelativeLocalPath), art.Role == "main" ? "qwen35moe" : "minicpmo5");

            // 3. ProbeSystem with synthetic 1x Arc Pro B70 GPU vs non-Intel remote-fleet fallback
            var b70Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E223&SUBSYS_00008086", "Intel Arc Pro B70");
            var b70Probe = new ArcGpuProbeResult { Adapters = new[] { b70Gpu }, Recommended = b70Gpu };
            int apiPort = ReserveLoopbackPort();

            var snapshot = ArcaneOnboardingService.ProbeSystem(
                installRoot: installRoot,
                modelDirs: new[] { modelsRoot },
                localPort: apiPort,
                activeModelId: "qwen4-35b-a3b",
                gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0);

            Check(snapshot.ExecutionMode == "local_bmg_gpu" &&
                snapshot.HasValidEngine &&
                snapshot.PreferredEngine.OneApiLayout == "2026.3+" &&
                snapshot.PreferredEngine.ManifestVerified &&
                snapshot.CatalogModels.Length == Catalog.Choices.Length &&
                snapshot.ReadyCatalogModelCount == 3 &&
                snapshot.ImportedLocalModels.Length == 3 &&
                snapshot.CodingAgentConfigs.Length == 4,
                "ArcaneOnboardingService.ProbeSystem unifies GPU detect, installed engine, 10-entry catalog readiness, local scan, and 4 coding-agent configs");

            var nvGpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_10DE&DEV_1E02&SUBSYS_000010DE", "NVIDIA TITAN RTX");
            var remoteSnap = ArcaneOnboardingService.ProbeSystem(
                installRoot: null,
                modelDirs: null,
                localPort: apiPort,
                gpuProbeOverride: new ArcGpuProbeResult { Adapters = new[] { nvGpu }, Recommended = nvGpu, Diagnostic = "No Intel GPU" },
                hostRamGiBOverride: 64.0);
            Check(remoteSnap.ExecutionMode == "remote_fleet_fallback" &&
                !remoteSnap.HasValidEngine &&
                remoteSnap.NextActions.Any(a => a.IndexOf("ninja-p2p", StringComparison.OrdinalIgnoreCase) >= 0),
                "ArcaneOnboardingService.ProbeSystem reports remote_fleet_fallback with ninja-p2p guidance on non-Intel hosts");

            // 4. BuildVerifiedLaunchPlan: Qwen4 (+ --dflash + --vision), Inkling (+ INK_SNAP_MAX_MB=1536 + --draft), MiniCPM-o 5.5 (+ --omni + --kv f16)
            var q4Plan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "qwen4-35b-a3b", installRoot, new[] { modelsRoot },
                port: apiPort, isolatedMode: true, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(q4Plan.Success &&
                q4Plan.StartInfo != null &&
                q4Plan.StartInfo.Arguments.StartsWith("-I -B ") &&
                q4Plan.StartInfo.Arguments.Contains("--dflash") &&
                q4Plan.StartInfo.Arguments.Contains("--vision") &&
                q4Plan.StartInfo.EnvironmentVariables["B70_HOST_CACHE_MB"] == "1024",
                "BuildVerifiedLaunchPlan wires Qwen4 35B-A3B with -I -B, DBlaze-V4 --dflash, --vision, and B70_HOST_CACHE_MB=1024");

            var inkPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "inkling-2-mini", installRoot, new[] { modelsRoot },
                port: apiPort, isolatedMode: true, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(inkPlan.Success &&
                inkPlan.StartInfo.Arguments.Contains("--draft") &&
                inkPlan.StartInfo.EnvironmentVariables["INK_SNAP_MAX_MB"] == "1536" &&
                inkPlan.StartInfo.EnvironmentVariables["B70_HOST_CACHE_MB"] == "1024",
                "BuildVerifiedLaunchPlan wires Inkling-2-Mini with --draft and INK_SNAP_MAX_MB=1536");

            var omniPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "minicpm-o-5.5-omni", installRoot, new[] { modelsRoot },
                port: apiPort, isolatedMode: true, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(omniPlan.Success &&
                omniPlan.OmniMode &&
                omniPlan.EffectiveKv == "f16" &&
                !omniPlan.StartInfo.Arguments.Contains("--omni") &&
                omniPlan.StartInfo.Arguments.Contains("--kv f16") &&
                omniPlan.StartInfo.Arguments.Contains("--vision ") &&
                omniPlan.StartInfo.Arguments.Contains("--audio ") &&
                omniPlan.StartInfo.Arguments.Contains("--tts ") &&
                omniPlan.StartInfo.Arguments.Contains("MiniCPM-o-5_5-tts-F16.gguf") &&
                !omniPlan.StartInfo.Arguments.Contains("MiniCPM-o-5_5-projector-F16.gguf") &&
                omniPlan.StartInfo.Arguments.Contains("--token2wav "),
                "BuildVerifiedLaunchPlan wires MiniCPM-o 5.5 4-tower omni with --vision, --audio, --tts (talker), --token2wav, --kv f16, and no --omni");

            // 5. Fail-closed launch plan checks (missing engine, incomplete model, incomplete 4-tower omni, unknown ID)
            var noEngine = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "qwen4-35b-a3b", Path.Combine(tmpRoot, "no_engine_dir"), new[] { modelsRoot }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var missingModel = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "deepseek-v4.1-flash-1214", installRoot, new[] { modelsRoot }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var unknownModel = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "does-not-exist", installRoot, new[] { modelsRoot }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(!noEngine.Success && noEngine.Error.Contains("No valid installed Arcane Windows engine") &&
                !missingModel.Success && missingModel.Error.Contains("incomplete or not installed") &&
                !unknownModel.Success && unknownModel.Error.Contains("Unknown Arcane catalog model ID"),
                "BuildVerifiedLaunchPlan fails closed with actionable errors when engine is missing, model is incomplete, or ID is unknown");

            string partialOmniDir = Path.Combine(tmpRoot, "partial_omni");
            foreach (var art in omniPreset.BundleFiles.Take(9))
                WriteMinimalGgufFile(Path.Combine(partialOmniDir, art.RelativeLocalPath), art.Role == "main" ? "qwen35moe" : "minicpmo5");
            var partialOmniPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "minicpm-o-5.5-omni", installRoot, new[] { partialOmniDir }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(!partialOmniPlan.Success && partialOmniPlan.Error.Contains("prompt_cache.gguf"),
                "BuildVerifiedLaunchPlan fails closed on incomplete 9/10 MiniCPM-o 5.5 4-tower bundle");

            // 6. Live LocalApi GET /v1/arcane/readiness end-to-end HTTP check (read-only, zero secrets/env leaks!)
            var cfg = new ServiceOptions {
                Port = apiPort,
                LoopbackApps = true,
                Origins = "",
                Voice = Speech.Auto
            };
            using (var speech = new Speech())
            using (var api = new LocalApi(cfg, speech, (req, ct) => { }))
            using (var http = new HttpClient()) {
                api.ReadinessProvider = () => snapshot;
                string url = "http://127.0.0.1:" + apiPort + "/v1/arcane/readiness";

                using (var resp = await http.GetAsync(url)) {
                    string body = await resp.Content.ReadAsStringAsync();
                    var doc = Json.Read(body);
                    var eng = Json.Get(doc, "engine");
                    var pref = Json.Get(eng, "preferred");
                    var models = Json.Get(doc, "models");
                    var agents = Json.Get(doc, "coding_agents");
                    var agentList = Json.Get(agents, "configs") as object[];

                    Check(resp.StatusCode == HttpStatusCode.OK &&
                        Json.Str(doc, "schema") == SystemReadinessSnapshot.SchemaVersion &&
                        Json.Str(doc, "execution_mode") == "local_bmg_gpu" &&
                        Equals(Json.Get(eng, "ready"), true) &&
                        Json.Str(pref, "oneapi_layout") == "2026.3+" &&
                        Equals(Json.Get(models, "catalog_count"), Catalog.Choices.Length) &&
                        Equals(Json.Get(models, "ready_catalog_count"), 3) &&
                        agentList != null && agentList.Length == 4,
                        "LocalApi GET /v1/arcane/readiness returns complete sanitized readiness JSON across GPU, engine, catalog, and coding agents");

                    // Strict zero-secret / zero-raw-env check
                    string[] forbidden = { "sk-proj-", "sk-ant-", "AIza", "ghp_", "NINJA_PASSWORD", "USERPROFILE", "APPDATA" };
                    Check(!forbidden.Any(f => body.IndexOf(f, StringComparison.Ordinal) >= 0),
                        "LocalApi GET /v1/arcane/readiness leaks zero secrets or raw environment dumps");
                }

                // Read-only enforcement: POST /v1/arcane/readiness returns 404
                using (var postResp = await http.PostAsync(url, new StringContent("{}"))) {
                    Check(postResp.StatusCode == HttpStatusCode.NotFound,
                        "LocalApi /v1/arcane/readiness is strictly read-only (POST rejected with 404)");
                }

                // Disallowed cross-origin enforcement: returns 403
                using (var req = new HttpRequestMessage(HttpMethod.Get, url)) {
                    req.Headers.Add("Origin", "https://evil.example.invalid");
                    using (var corsResp = await http.SendAsync(req)) {
                        Check(corsResp.StatusCode == HttpStatusCode.Forbidden,
                            "LocalApi /v1/arcane/readiness enforces existing Origin allowlist (403 on unlisted Origin)");
                    }
                }
            }

            // 7. Wave HO: B70 physically installed (PCI\VEN_8086&DEV_E223) but bound to Microsoft Basic Display Adapter / ConfigManagerErrorCode=10
            var b70BasicDisp = IntelArcGpuClassifier.Classify(
                @"PCI\VEN_8086&DEV_E223&SUBSYS_17018086&REV_00\6&94C280&0&00080030",
                "Microsoft Basic Display Adapter",
                "10.0.26100.1",
                "Error",
                10);
            var arlIgpu = IntelArcGpuClassifier.Classify(
                @"PCI\VEN_8086&DEV_7D67&SUBSYS_D0001458&REV_06\3&11583659&0&10",
                "Intel(R) Graphics",
                "32.0.101.9261",
                "OK",
                0);
            var b70DriverErrProbe = new ArcGpuProbeResult {
                Adapters = new[] { arlIgpu, b70BasicDisp },
                Recommended = IntelArcGpuClassifier.SelectBestTarget(new[] { arlIgpu, b70BasicDisp }),
                Diagnostic = b70BasicDisp.DriverRemediation
            };
            Check(b70BasicDisp.Arch == "bmg_g31" &&
                b70BasicDisp.Supported &&
                b70BasicDisp.IsBasicDisplayAdapter &&
                b70BasicDisp.ConfigManagerErrorCode == 10 &&
                b70BasicDisp.DriverNeedsInstall &&
                b70BasicDisp.DriverRemediation.Contains("8086:E223") &&
                b70BasicDisp.DriverRemediation.Contains("Intel Arc Pro Graphics Driver for Windows"),
                "IntelArcGpuClassifier flags physical B70 (8086:E223) on Microsoft Basic Display Adapter (Code 10) with actionable driver remediation");

            var driverErrSnap = ArcaneOnboardingService.ProbeSystem(
                installRoot: installRoot,
                modelDirs: new[] { modelsRoot },
                localPort: apiPort,
                activeModelId: "qwen4-35b-a3b",
                gpuProbeOverride: b70DriverErrProbe,
                hostRamGiBOverride: 64.0);
            var driverErrJson = Json.Read(Json.Write(driverErrSnap.ToPublicJsonObject()));
            var recObj = Json.Get(Json.Get(driverErrJson, "gpu"), "recommended");
            Check(driverErrSnap.ExecutionMode == "driver_missing_or_error" &&
                driverErrSnap.EstimatedB70Cards == 0 &&
                driverErrSnap.NextActions.Any(a => a.Contains("8086:E223") && a.Contains("Intel Arc Pro Graphics Driver")) &&
                Json.Str(driverErrJson, "execution_mode") == "driver_missing_or_error" &&
                Equals(Json.Get(recObj, "driver_needs_install"), true) &&
                Equals(Json.Get(recObj, "is_basic_display_adapter"), true) &&
                Equals(Json.Get(recObj, "config_manager_error_code"), 10),
                "ArcaneOnboardingService reports driver_missing_or_error with exact PCI ID and remediation in both snapshot and public readiness JSON");

            var blockedPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "qwen4-35b-a3b", installRoot, new[] { modelsRoot }, gpuProbeOverride: b70DriverErrProbe, hostRamGiBOverride: 64.0);
            Check(!blockedPlan.Success &&
                blockedPlan.Error.Contains("8086:E223") &&
                blockedPlan.Error.Contains("Intel Arc Pro Graphics Driver"),
                "BuildVerifiedLaunchPlan fails closed with driver remediation when B70 is stuck on Microsoft Basic Display Adapter");

            // 8. Live read-only WMI ProbeLocalGpus() check (validates real DEV_E223 on AI-5090 when present; safe on CI runners without B70).
            var liveProbe = IntelArcGpuClassifier.ProbeLocalGpus();
            var liveB70 = liveProbe.Adapters.FirstOrDefault(a => string.Equals(a.DeviceId, "E223", StringComparison.OrdinalIgnoreCase));
            if (liveB70 != null) {
                bool expectedNeedsDriver = liveB70.IsBasicDisplayAdapter || liveB70.ConfigManagerErrorCode != 0 ||
                    string.Equals(liveB70.PnpStatus, "Error", StringComparison.OrdinalIgnoreCase);
                Check(liveB70.Arch == "bmg_g31" &&
                    liveB70.SyclTarget == "intel_gpu_bmg_g31" &&
                    liveProbe.Recommended != null &&
                    liveProbe.Recommended.DeviceId == "E223" &&
                    liveB70.DriverNeedsInstall == expectedNeedsDriver,
                    "Live WMI ProbeLocalGpus detects physical Arc Pro B70 (8086:E223) as bmg_g31 and accurately reports driver status");
            }
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }
    }
}
