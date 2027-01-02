using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class P2PPeersMockHandler : HttpMessageHandler
    {
        internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Responder;
        internal HttpMethod LastMethod;
        internal string LastPathAndQuery;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastMethod = request.Method;
            LastPathAndQuery = request.RequestUri.PathAndQuery;
            return Responder(request, cancellationToken);
        }
    }

    static async Task CheckWave1BV212Backend()
    {
        // 1. Ajax-9B catalog entry + Mistral 5 Nano (NemoChonk 95B) display label + LoraAdapterSpec parsing.
        var ajax = Catalog.FindById("ajax-9b");
        Check(ajax != null &&
            ajax.Arch == "qwen35" &&
            ajax.SupportsLora &&
            ajax.SupportsVision &&
            ajax.MinEngineRelease == ArcaneReleaseVersion.V212EngineRelease &&
            ajax.FileName == "ajax-base-Q4_K_M.gguf" &&
            ajax.Source == "pewdsiepie/Ajax-9B-GGUF" &&
            ajax.BundleFiles.Any(b => b.Role == "main" && b.FileName == "ajax-base-Q4_K_M.gguf") &&
            ajax.BundleFiles.Any(b => b.Role == "vision" && b.FileName == "mmproj-ajax-f16.gguf") &&
            ajax.BundleFiles.Any(b => b.Role == "lora" && b.FileName == "ajax-adapter-f32.gguf"),
            "Catalog registers Ajax-9B (qwen35, v2.12+, vision + optional LoRA adapter)");

        var nemo = Catalog.FindById("mistral-5-nano-nemochonk-95b");
        Check(nemo != null &&
            nemo.Name.StartsWith("Mistral 5 Nano (NemoChonk 95B)", StringComparison.Ordinal) &&
            nemo.HardwareNote.Contains("Mistral 5 Nano (NemoChonk 95B)") &&
            nemo.HardwareNote.Contains("EP2/EP4"),
            "Catalog preserves Mistral 5 Nano (NemoChonk 95B) display label with v2.12 EP2/EP4 note");

        var lBareWin = LoraAdapterSpec.Parse(@"C:\models\ajax-adapter-f32.gguf");
        var lScaled = LoraAdapterSpec.Parse(@"C:\models\ajax-adapter-f32.gguf:0.5");
        var lZero = LoraAdapterSpec.Parse("/tmp/ajax9b/ajax-adapter-f32.gguf:0.0");
        var lNeg = LoraAdapterSpec.Parse("/tmp/ajax9b/ajax-adapter-f32.gguf:-0.25");
        Check(lBareWin.Path == @"C:\models\ajax-adapter-f32.gguf" && !lBareWin.HasExplicitScale && lBareWin.Scale == 1.0f &&
            lScaled.Path == @"C:\models\ajax-adapter-f32.gguf" && lScaled.HasExplicitScale && lScaled.Scale == 0.5f &&
            lZero.HasExplicitScale && lZero.Scale == 0.0f &&
            lNeg.HasExplicitScale && lNeg.Scale == -0.25f &&
            lScaled.ToCliValue() == @"C:\models\ajax-adapter-f32.gguf:0.5",
            "LoraAdapterSpec parses Windows/POSIX paths and explicit float scales matching universal_server.py");

        string[] badSpecs = {
            "", "-adapter.gguf", "C:\\models\\a.gguf:nan", "C:\\models\\a.gguf:inf",
            "C:\\models\\a.gguf:1e-50", "C:\\models\\a.gguf:3.4028236e38", "C:\\models\\bad\npath.gguf", ":1.0"
        };
        foreach (string bad in badSpecs) {
            bool rejected = false;
            try { LoraAdapterSpec.Parse(bad); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "LoraAdapterSpec rejects invalid spec '" + bad.Replace("\n", "\\n") + "'");
        }

        // 2. LocalModelScanner + v2.12 installer asset selection + atomic v2.12 bmg_g31 & bmg_g21 install + Ajax-9B --lora launch plan.
        Check(WindowsEngineInstaller.V212Win64BmgG31ZipName == "arcane-v2.12-universal-bmg_g31-win64-x86_64.zip" &&
            WindowsEngineInstaller.V212Win64BmgG21ZipName == "arcane-v2.12-universal-bmg_g21-win64-x86_64.zip" &&
            WindowsEngineInstaller.GetPortableZipFileName("intel_gpu_bmg_g31") == WindowsEngineInstaller.V212Win64BmgG31ZipName &&
            WindowsEngineInstaller.GetPortableZipFileName("intel_gpu_bmg_g21") == WindowsEngineInstaller.V212Win64BmgG21ZipName &&
            WindowsEngineInstaller.GetPortableZipFileName("xe_lpg") == "arcane-v2.12-universal-xelpg-win64-x86_64.zip" &&
            WindowsEngineInstaller.GetPortableZipFileName("bmg_g21", "v2.11-universal") == "arcane-v2.11-universal-bmg_g21-win64-x86_64.zip",
            "WindowsEngineInstaller formats v2.12 bmg_g31/bmg_g21/xelpg portable ZIP asset names accurately");

        var b70Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E223&SUBSYS_00008086", "Intel Arc Pro B70");
        var b60Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E211&SUBSYS_00008086", "Intel Arc Pro B60");
        var b580Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_E20B&SUBSYS_00008086", "Intel Arc B580");
        var a770Gpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_56A0&SUBSYS_00008086", "Intel Arc A770");
        var arlGpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_8086&DEV_7D67&SUBSYS_00008086", "Intel(R) Graphics");
        var nvGpu = IntelArcGpuClassifier.Classify(@"PCI\VEN_10DE&DEV_2B85&SUBSYS_000010DE", "NVIDIA RTX");
        Check(WindowsEngineInstaller.SelectPortableZipAssetName(b70Gpu) == WindowsEngineInstaller.V212Win64BmgG31ZipName &&
            WindowsEngineInstaller.SelectPortableZipAssetName(b60Gpu) == WindowsEngineInstaller.V212Win64BmgG21ZipName &&
            WindowsEngineInstaller.SelectPortableZipAssetName(b580Gpu) == WindowsEngineInstaller.V212Win64BmgG21ZipName &&
            WindowsEngineInstaller.SelectPortableZipAssetName(a770Gpu) == "arcane-v2.12-universal-spir64-win64-x86_64.zip" &&
            WindowsEngineInstaller.SelectPortableZipAssetName(arlGpu) == "arcane-v2.12-universal-xelpg-win64-x86_64.zip" &&
            WindowsEngineInstaller.SelectPortableZipAssetName(nvGpu) == null &&
            WindowsEngineInstaller.SelectBestPortableZipForHost(new[] { nvGpu, arlGpu, b60Gpu }) == WindowsEngineInstaller.V212Win64BmgG21ZipName &&
            WindowsEngineInstaller.SelectBestPortableZipForHost(new[] { b60Gpu, b70Gpu }) == WindowsEngineInstaller.V212Win64BmgG31ZipName,
            "WindowsEngineInstaller selects v2.12 bmg_g31/bmg_g21/xelpg/spir64 asset names preserving GPU priority");

        Check(WindowsEngineInstaller.IsSupportedPortableZipName(WindowsEngineInstaller.V212Win64BmgG31ZipName, out string rt1, out string ta1) &&
            rt1 == "arcane-v2.12-universal" && ta1 == "bmg_g31" &&
            WindowsEngineInstaller.IsSupportedPortableZipName(WindowsEngineInstaller.V212Win64BmgG21ZipName, out string rt2, out string ta2) &&
            rt2 == "arcane-v2.12-universal" && ta2 == "bmg_g21" &&
            !WindowsEngineInstaller.IsSupportedPortableZipName("evil-unknown-win64-x86_64.zip", out _, out _),
            "WindowsEngineInstaller.IsSupportedPortableZipName parses v2.12 bmg_g31/bmg_g21 filenames and rejects invalid names");

        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-wave1b-" + Guid.NewGuid().ToString("N"));
        string zipDir = Path.Combine(tmpRoot, "zips");
        string installRoot = Path.Combine(tmpRoot, "engines");
        string modelsRoot = Path.Combine(tmpRoot, "models");
        Directory.CreateDirectory(zipDir);
        Directory.CreateDirectory(installRoot);
        Directory.CreateDirectory(modelsRoot);

        try {
            // Install synthetic v2.11 first -> verify v2.12 minimum rejects v2.11 while default v2.11 minimum accepts it.
            string v211Zip = Path.Combine(zipDir, "arcane-v2.11-universal-bmg_g31-win64-x86_64.zip");
            CreateSyntheticWin11BundleZip(v211Zip, releaseTag: "arcane-v2.11-universal", gpuTargetName: "bmg_g31");
            var v211Rejected = await WindowsEngineInstaller.InstallFromZipAsync(
                v211Zip, installRoot, minimumRelease: ArcaneReleaseVersion.V212EngineRelease);
            var v211Accepted = await WindowsEngineInstaller.InstallFromZipAsync(v211Zip, installRoot);
            Check(!v211Rejected.Success && v211Rejected.Error.Contains("older than required minimum") &&
                v211Accepted.Success && v211Accepted.ReleaseTag == "arcane-v2.11-universal",
                "WindowsEngineInstaller enforces v2.12 minimum opt-in while preserving v2.11 default backward compatibility");

            // Populate Ajax-9B + vision + LoRA adapter and NemoChonk files.
            string ajaxDir = Path.Combine(modelsRoot, "ajax9b");
            WriteMinimalGgufFile(Path.Combine(ajaxDir, "ajax-base-Q4_K_M.gguf"), "qwen35");
            WriteMinimalGgufFile(Path.Combine(ajaxDir, "mmproj-ajax-f16.gguf"), "clip");
            string ajaxLora = Path.Combine(ajaxDir, "ajax-adapter-f32.gguf");
            WriteMinimalGgufFile(ajaxLora, "qwen35");

            string nemoDir = Path.Combine(modelsRoot, "nemo");
            WriteMinimalGgufFile(Path.Combine(nemoDir, "NemoChonk-Nano-95B-A7B-Preview.gguf"), "nemochonk");

            var scan = LocalModelScanner.ScanLocalModelDirectory(modelsRoot);
            var scannedAjax = scan.Models.FirstOrDefault(m => m.MatchedPresetId == "ajax-9b");
            var scannedNemo = scan.Models.FirstOrDefault(m => m.MatchedPresetId == "mistral-5-nano-nemochonk-95b");
            Check(scan.Models.Length == 2 &&
                scannedAjax != null && scannedAjax.HasVision && scannedAjax.HasLora && scannedAjax.LoraPaths.Length == 1 &&
                scannedNemo != null && scannedNemo.MatchedPresetName.StartsWith("Mistral 5 Nano (NemoChonk 95B)", StringComparison.Ordinal),
                "LocalModelScanner discovers Ajax-9B with vision+LoRA companions (not duplicating adapter) and matches NemoChonk");

            // Ajax-9B on v2.11 engine must fail closed (needs v2.12+).
            var b70Probe = new ArcGpuProbeResult { Adapters = new[] { b70Gpu }, Recommended = b70Gpu };
            var ajaxNeedsV212 = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "ajax-9b", installRoot, new[] { modelsRoot }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(!ajaxNeedsV212.Success && ajaxNeedsV212.Error.Contains("arcane-v2.12-universal"),
                "BuildVerifiedLaunchPlan rejects Ajax-9B when only v2.11 engine is installed");

            // Install synthetic v2.12 bmg_g31 AND bmg_g21 ZIPs.
            string v212G31Zip = Path.Combine(zipDir, WindowsEngineInstaller.V212Win64BmgG31ZipName);
            string v212G21Zip = Path.Combine(zipDir, WindowsEngineInstaller.V212Win64BmgG21ZipName);
            string g31Sha = CreateSyntheticWin11BundleZip(v212G31Zip, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31");
            string g21Sha = CreateSyntheticWin11BundleZip(v212G21Zip, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g21");
            var resG31 = await WindowsEngineInstaller.InstallFromZipAsync(
                v212G31Zip, installRoot, expectedZipSha256: g31Sha, minimumRelease: ArcaneReleaseVersion.V212EngineRelease);
            var resG21 = await WindowsEngineInstaller.InstallFromZipAsync(
                v212G21Zip, installRoot, expectedZipSha256: g21Sha, minimumRelease: ArcaneReleaseVersion.V212EngineRelease);
            Check(resG31.Success && resG31.TargetArch == "bmg_g31" && resG31.ReleaseTag == "arcane-v2.12-universal" &&
                resG21.Success && resG21.TargetArch == "bmg_g21" && resG21.ReleaseTag == "arcane-v2.12-universal",
                "WindowsEngineInstaller atomically installs both v2.12 bmg_g31 and bmg_g21 Windows portable ZIPs");

            var installedEngines = ArcaneOnboardingService.InspectInstalledEngines(installRoot);
            Check(installedEngines.Length == 3 && installedEngines[0].ReleaseTag == "arcane-v2.12-universal",
                "ArcaneOnboardingService prefers v2.12-universal over v2.11-universal");

            // Ajax-9B with explicit repeatable --lora and with preferLora=true.
            var ajaxExplicit = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "ajax-9b", installRoot, new[] { modelsRoot },
                gpuProbeOverride: b70Probe,
                loraSpecs: new[] { ajaxLora + ":0.5", ajaxLora + ":0.0" },
                hostRamGiBOverride: 64.0);
            var ajaxAutoLora = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "ajax-9b", installRoot, new[] { modelsRoot },
                gpuProbeOverride: b70Probe,
                preferLora: true,
                hostRamGiBOverride: 64.0);
            var ajaxBadLora = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "ajax-9b", installRoot, new[] { modelsRoot },
                gpuProbeOverride: b70Probe,
                loraSpecs: new[] { "-bad.gguf" },
                hostRamGiBOverride: 64.0);
            Check(ajaxExplicit.Success &&
                ajaxExplicit.LoraSpecs.Length == 2 &&
                ajaxExplicit.StartInfo.Arguments.Contains("--lora") &&
                ajaxExplicit.StartInfo.Arguments.Contains(":0.5") &&
                ajaxExplicit.StartInfo.Arguments.Contains(":0") &&
                ajaxExplicit.StartInfo.Arguments.Contains("--vision") &&
                ajaxAutoLora.Success && ajaxAutoLora.LoraSpecs.Length == 1 &&
                !ajaxBadLora.Success && ajaxBadLora.Error.Contains("Invalid --lora"),
                "BuildVerifiedLaunchPlan wires Ajax-9B repeatable --lora specs, preferLora discovery, and fail-closed validation");

            // 3. 16 GB RAM Win11 WDDM commit/pagefile guardrail.
            var mem16Tight = new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = 15.8,
                AvailablePhysicalGiB = 10.2,
                CommitLimitGiB = 19.8,
                CommitAvailableGiB = 14.0,
                Measured = true
            };
            var mem16Padded = new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = 15.8,
                AvailablePhysicalGiB = 10.5,
                CommitLimitGiB = 51.8,
                CommitAvailableGiB = 45.0,
                Measured = true
            };
            var mem64 = new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = 64.0,
                AvailablePhysicalGiB = 54.0,
                CommitLimitGiB = 80.0,
                CommitAvailableGiB = 70.0,
                Measured = true
            };

            var q4Preset = Catalog.FindById("qwen4-35b-a3b");
            var critQ4 = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(mem16Tight, 32.0, q4Preset);
            var warnAjax = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(mem16Tight, 32.0, ajax);
            var ok16Padded = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(mem16Padded, 32.0, q4Preset);
            var ok64 = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(mem64, 32.0, q4Preset);
            Check(critQ4.Severity == "critical" && critQ4.IsLowRamWithLargeVram &&
                critQ4.Message.Contains("16 GB-class RAM") && critQ4.Remediation.Contains("32768 MB") &&
                warnAjax.Severity == "warning" && warnAjax.IsLowRamWithLargeVram &&
                ok16Padded.Severity == "ok" &&
                ok64.Severity == "ok" && !ok64.IsLowRamWithLargeVram,
                "WDDM commit/pagefile guardrail flags tight 16 GB+32 GB B70 hosts with actionable remediation and clears padded/64 GB hosts");

            var snap16 = ArcaneOnboardingService.ProbeSystem(
                installRoot: installRoot,
                modelDirs: new[] { modelsRoot },
                activeModelId: "qwen4-35b-a3b",
                gpuProbeOverride: b70Probe,
                memoryCommitOverride: mem16Tight);
            var snap16Json = Json.Read(Json.Write(snap16.ToPublicJsonObject()));
            var wddmJson = Json.Get(Json.Get(snap16Json, "memory"), "wddm_guardrail");
            Check(snap16.WddmCommitGuardrail.Severity == "critical" &&
                Json.Str(wddmJson, "severity") == "critical" &&
                Equals(Json.Get(wddmJson, "is_low_ram_with_large_vram"), true) &&
                snap16.NextActions.Any(a => a.Contains("32768 MB")),
                "ArcaneOnboardingService readiness snapshot and public JSON expose 16 GB WDDM commit guardrail and remediation");

            var liveMem = ArcaneOnboardingService.QueryWindowsMemoryCommit();
            Check(liveMem != null && liveMem.TotalPhysicalGiB > 0.0 && (!liveMem.Measured || liveMem.CommitLimitGiB >= liveMem.TotalPhysicalGiB * 0.9),
                "ArcaneOnboardingService.QueryWindowsMemoryCommit reads Windows memory/commit metrics safely");

            // Non-blocking warning vs opt-in fail-closed on critical WDDM commit exhaustion.
            string q4Dir = Path.Combine(modelsRoot, "qwen4_wddm");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf"), "qwen4exp");
            WriteMinimalGgufFile(Path.Combine(q4Dir, "Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf"), "qwen4exp");
            var planWarn = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "qwen4-35b-a3b", installRoot, new[] { modelsRoot },
                gpuProbeOverride: b70Probe, memoryCommitOverride: mem16Tight, failOnCriticalWddmCommit: false);
            var planBlock = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "qwen4-35b-a3b", installRoot, new[] { modelsRoot },
                gpuProbeOverride: b70Probe, memoryCommitOverride: mem16Tight, failOnCriticalWddmCommit: true);
            Check(planWarn.Success && !string.IsNullOrEmpty(planWarn.WddmCommitWarning) &&
                planWarn.Warnings.Length >= 1 &&
                !planBlock.Success && planBlock.Error.Contains("32768 MB"),
                "BuildVerifiedLaunchPlan attaches WDDM commit preflight warning by default and fails closed when opt-in enforced");
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }

        // 4. ArcaneP2PBridgeClient GET /v1/p2p/peers contract tests.
        const string phase1bJson =
            "{\"object\":\"list\",\"mode\":\"auto\",\"peer_count\":1,\"data\":[" +
            "{\"id\":\"prov-edc1b29fafa7\",\"online\":true,\"status\":\"idle\"," +
            "\"models\":[\"muse-glimmer-1.5-30b-int4-q4_k\"]," +
            "\"ewma_rtt_ms\":null,\"gpu\":\"card2-b70-03:00.0\",\"lane\":\"idle\"," +
            "\"allowlisted\":true,\"last_seen_age_s\":null}]}";
        Check(ArcaneP2PBridgeClient.TryParsePeersJson(phase1bJson, out P2PPeersSnapshot p1b, out string p1bErr) &&
            p1bErr == null && p1b.Object == "list" && p1b.Mode == "auto" && p1b.PeerCount == 1 &&
            p1b.OnlinePeerCount == 1 && p1b.Data[0].Id == "prov-edc1b29fafa7" &&
            p1b.Data[0].Online && p1b.Data[0].Allowlisted &&
            p1b.Data[0].EwmaRttMs == null && p1b.Data[0].LastSeenAgeSeconds == null &&
            p1b.Data[0].SupportsModel("muse-glimmer-1.5-30b-int4-q4_k") &&
            !p1b.Data[0].SupportsModel("other-model"),
            "ArcaneP2PBridgeClient parses exact Phase 1B GET /v1/p2p/peers JSON fixture");

        const string multiPeerJson =
            "{\"object\":\"list\",\"mode\":\"auto\",\"peer_count\":4,\"data\":[" +
            "{\"id\":\"peer-busy\",\"online\":true,\"status\":\"busy\",\"models\":[\"qwen4\"],\"ewma_rtt_ms\":12.5,\"gpu\":\"b70\",\"lane\":\"busy\",\"allowlisted\":true,\"last_seen_age_s\":0.4}," +
            "{\"id\":\"peer-unlisted\",\"online\":true,\"status\":\"idle\",\"models\":[\"qwen4\"],\"ewma_rtt_ms\":1.0,\"gpu\":\"b70\",\"lane\":\"idle\",\"allowlisted\":false,\"last_seen_age_s\":0.2}," +
            "{\"id\":\"peer-slow\",\"online\":true,\"status\":\"idle\",\"models\":[\"qwen4\"],\"ewma_rtt_ms\":42.0,\"gpu\":\"b70\",\"lane\":\"idle\",\"allowlisted\":true,\"last_seen_age_s\":1.1}," +
            "{\"id\":\"peer-fast\",\"online\":true,\"status\":\"idle\",\"models\":[\"qwen4\"],\"ewma_rtt_ms\":18.2,\"gpu\":\"b70\",\"lane\":\"idle\",\"allowlisted\":true,\"last_seen_age_s\":0.5}" +
            "]}";
        Check(ArcaneP2PBridgeClient.TryParsePeersJson(multiPeerJson, out P2PPeersSnapshot mp, out _) &&
            mp.Data.Select(d => d.Id).SequenceEqual(new[] { "peer-busy", "peer-fast", "peer-slow", "peer-unlisted" }) &&
            ArcaneP2PBridgeClient.SelectBestPeer(mp, "qwen4")?.Id == "peer-fast",
            "ArcaneP2PBridgeClient sorts peers by id and deterministically selects idle allowlisted lowest-RTT peer");

        Check(!ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"wrong\",\"data\":[]}", out _, out _) &&
            !ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"list\",\"data\":[{\"online\":true}]}", out _, out _) &&
            !ArcaneP2PBridgeClient.TryParsePeersJson("not-json", out _, out _) &&
            !ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"list\",\"data\":[{\"id\":\"x\",\"ewma_rtt_ms\":NaN}]}", out _, out _) &&
            !ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"list\",\"data\":[{\"id\":\"x\",\"ewma_rtt_ms\":Infinity}]}", out _, out _) &&
            !ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"list\",\"data\":[{\"id\":\"x\",\"ewma_rtt_ms\":1e500}]}", out _, out _) &&
            ArcaneP2PBridgeClient.TryParsePeersJson("{\"object\":\"list\",\"data\":[{\"id\":\"x\",\"gpu\":\"B70-NaN-safe\",\"online\":true,\"allowlisted\":true,\"ewma_rtt_ms\":1.5e1,\"last_seen_age_s\":2.5e-1}]}", out P2PPeersSnapshot sciSnap, out _) &&
            sciSnap.Data[0].EwmaRttMs == 15.0 && sciSnap.Data[0].LastSeenAgeSeconds == 0.25,
            "ArcaneP2PBridgeClient rejects invalid / non-finite / malformed /v1/p2p/peers JSON payloads while allowing quoted NaN text and finite scientific notation");

        bool remoteRejected = false;
        try { using (new ArcaneP2PBridgeClient("https://example.com")) { } }
        catch (ArgumentException) { remoteRejected = true; }
        bool pathRejected = false;
        try { using (new ArcaneP2PBridgeClient("http://127.0.0.1:8081/v1")) { } }
        catch (ArgumentException) { pathRejected = true; }
        Check(remoteRejected && pathRejected,
            "ArcaneP2PBridgeClient enforces loopback-origin-only SSRF guard");

        var handler = new P2PPeersMockHandler {
            Responder = (_, __) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(phase1bJson, Encoding.UTF8, "application/json")
            })
        };
        using (var client = new ArcaneP2PBridgeClient("http://127.0.0.1:8081", handler)) {
            var okRes = await client.GetPeersAsync();
            Check(okRes.Success && okRes.StatusCode == 200 &&
                handler.LastMethod == HttpMethod.Get &&
                handler.LastPathAndQuery == "/v1/p2p/peers" &&
                okRes.Snapshot.PeerCount == 1,
                "ArcaneP2PBridgeClient.GetPeersAsync sends exact GET /v1/p2p/peers and returns typed snapshot");

            handler.Responder = (_, __) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var err503 = await client.GetPeersAsync();
            Check(!err503.Success && err503.StatusCode == 503 && err503.Error.Contains("503"),
                "ArcaneP2PBridgeClient.GetPeersAsync handles HTTP 503 gracefully without throwing");

            handler.Responder = (_, __) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("{bad json", Encoding.UTF8, "application/json")
            });
            var badJsonRes = await client.GetPeersAsync();
            Check(!badJsonRes.Success && badJsonRes.StatusCode == 200 && badJsonRes.Error.Contains("Invalid JSON"),
                "ArcaneP2PBridgeClient.GetPeersAsync handles malformed 200 JSON gracefully");

            handler.Responder = (_, __) => Task.FromException<HttpResponseMessage>(new HttpRequestException("refused"));
            var downRes = await client.GetPeersAsync();
            Check(!downRes.Success && downRes.StatusCode == 0 && downRes.Error.Contains("Could not reach"),
                "ArcaneP2PBridgeClient.GetPeersAsync handles unreachable bridge gracefully");

            using (var cts = new CancellationTokenSource()) {
                cts.Cancel();
                bool cancelled = false;
                try { await client.GetPeersAsync(cts.Token); }
                catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled, "ArcaneP2PBridgeClient.GetPeersAsync propagates caller cancellation");
            }
        }

        using (var shortTimeoutClient = new ArcaneP2PBridgeClient("http://127.0.0.1:8081",
            new P2PPeersMockHandler {
                Responder = async (_, ct) => {
                    await Task.Delay(5000, ct);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }
            },
            TimeSpan.FromMilliseconds(50))) {
            var timeoutRes = await shortTimeoutClient.GetPeersAsync();
            Check(!timeoutRes.Success && timeoutRes.Error.Contains("Timed out"),
                "ArcaneP2PBridgeClient.GetPeersAsync handles proxy timeout gracefully");
        }
    }
}
