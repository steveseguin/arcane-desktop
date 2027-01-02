using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static async Task CheckWaveC4BackendFixes()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane-wave-c4-" + Guid.NewGuid().ToString("N"));
        string zipDir = Path.Combine(tmpRoot, "zips");
        Directory.CreateDirectory(zipDir);

        var b70Healthy = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E223&SUBSYS_17018086&REV_00\6&B70OK&0&00080030",
            "Intel Arc Pro B70", "32.0.101.9261", "OK", 0);
        var b70Code10 = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E223&SUBSYS_17018086&REV_00\6&B70BAD&0&00080031",
            "Microsoft Basic Display Adapter", "10.0.26100.1", "Error", 10);
        var b70LowerBad = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E220&SUBSYS_17018086&REV_00\6&E220BAD&0&00080032",
            "Intel Arc BMG-G31", "32.0.101.9261", "Error", 43);
        var g21Bad = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E202&SUBSYS_00008086",
            "Microsoft Basic Display Adapter", "10.0.26100.1", "Error", 10);
        var g21Healthy = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_E209&SUBSYS_00008086",
            "Intel Arc B580", "32.0.101.9261", "OK", 0);
        var b580Probe = new ArcGpuProbeResult { Adapters = new[] { g21Healthy }, Recommended = g21Healthy };
        var b70Probe = new ArcGpuProbeResult { Adapters = new[] { b70Healthy }, Recommended = b70Healthy };
        var igpuHealthy = IntelArcGpuClassifier.Classify(
            @"PCI\VEN_8086&DEV_7D67&SUBSYS_D0001458&REV_06\3&11583659&0&10",
            "Intel(R) Graphics", "32.0.101.9261", "OK", 0);

        try {
            // --- #20: Deterministic mixed healthy/faulty B70 WMI readiness ---
            Check(IntelArcGpuClassifier.SelectBestTarget(new[] { b70Code10, b70Healthy }) == b70Healthy &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { b70Healthy, b70Code10 }) == b70Healthy &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { b70LowerBad, b70Healthy }) == b70Healthy &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { b70Code10, b70LowerBad }).DriverNeedsInstall &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { igpuHealthy, b70Code10 }) == b70Code10 &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { g21Bad, g21Healthy }) == g21Healthy &&
                IntelArcGpuClassifier.SelectBestTarget(new[] { g21Healthy, b70Healthy }) == b70Healthy &&
                IntelArcGpuClassifier.SelectBestTarget(Array.Empty<ArcGpuClassification>()) == null,
                "C4 #20: SelectBestTarget deterministically passes all 8 healthy/faulty WMI ordering cases");

            var mixRoot = Path.Combine(tmpRoot, "eng_c4_20");
            var mixZip = Path.Combine(zipDir, "c4-g31-v212.zip");
            CreateSyntheticWin11BundleZip(mixZip, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31");
            Check((await WindowsEngineInstaller.InstallFromZipAsync(mixZip, mixRoot)).Success, "C4 setup: install v2.12 g31 bundle");

            var mixModels = Path.Combine(tmpRoot, "models_c4_20");
            WriteMinimalGgufFile(Path.Combine(mixModels, "Qwen3-0.6B-Q4_K_M.gguf"), "qwen3");

            var probeBadFirst = new ArcGpuProbeResult { Adapters = new[] { b70Code10, b70Healthy } };
            var probeGoodFirst = new ArcGpuProbeResult { Adapters = new[] { b70Healthy, b70Code10 } };
            var snapBadFirst = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { mixModels }, gpuProbeOverride: probeBadFirst, hostRamGiBOverride: 64.0);
            var snapGoodFirst = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { mixModels }, gpuProbeOverride: probeGoodFirst, hostRamGiBOverride: 64.0);
            var snapBadFirstJson = Json.Read(Json.Write(snapBadFirst.ToPublicJsonObject()));
            var nonReadyArr = Json.Get(Json.Get(snapBadFirstJson, "gpu"), "non_ready_adapters") as object[];

            Check(snapBadFirst.ExecutionMode == "local_bmg_gpu" &&
                snapGoodFirst.ExecutionMode == "local_bmg_gpu" &&
                snapBadFirst.EstimatedB70Cards == 1 &&
                snapGoodFirst.EstimatedB70Cards == 1 &&
                snapBadFirst.RecommendedGpu.DriverNeedsInstall == false &&
                snapGoodFirst.RecommendedGpu.DriverNeedsInstall == false &&
                snapBadFirst.NextActions.Any(a => a.Contains("ConfigManagerErrorCode=10")) &&
                snapGoodFirst.NextActions.Any(a => a.Contains("ConfigManagerErrorCode=10")) &&
                nonReadyArr != null && nonReadyArr.Length == 1,
                "C4 #20: ProbeSystem yields identical healthy B70 readiness regardless of WMI order while surfacing faulty secondary adapter warning");

            // --- #14: Complete 9/9 serve/*.py validation in WindowsEngineInstaller ---
            string inst14 = Path.Combine(tmpRoot, "inst_14");
            string base14 = Path.Combine(zipDir, "c4-14-good.zip");
            CreateSyntheticWin11BundleZip(base14, enginePayload: "GOOD-9-OF-9");
            var ok14 = await WindowsEngineInstaller.InstallFromZipAsync(base14, inst14);
            Check(ok14.Success && WindowsEngineInstaller.FindMissingOrEmptyServerModules(ok14.InstallDirectory).Length == 0,
                "C4 #14: Complete 9/9 serve/*.py bundle installs cleanly");

            string sentinel = Path.Combine(ok14.InstallDirectory, "sentinel-14.txt");
            File.WriteAllText(sentinel, "INTACT");
            foreach (string mod in WindowsEngineInstaller.RequiredServerModules) {
                string missZip = Path.Combine(zipDir, "miss-" + Path.GetFileName(mod) + ".zip");
                CreateSyntheticWin11BundleZip(missZip, enginePayload: "BAD-MISSING", omitServeModule: mod);
                var rMiss = await WindowsEngineInstaller.InstallFromZipAsync(missZip, inst14);
                Check(!rMiss.Success && rMiss.Error.Contains(mod),
                    "C4 #14: Installer rejects bundle missing required serve module " + mod);

                string zeroZip = Path.Combine(zipDir, "zero-" + Path.GetFileName(mod) + ".zip");
                CreateSyntheticWin11BundleZip(zeroZip, enginePayload: "BAD-ZERO", zeroByteServeModule: mod);
                var rZero = await WindowsEngineInstaller.InstallFromZipAsync(zeroZip, inst14);
                Check(!rZero.Success && rZero.Error.Contains(mod),
                    "C4 #14: Installer rejects bundle with 0-byte required serve module " + mod);
            }
            string noSrvMapZip = Path.Combine(zipDir, "nosrvmap.zip");
            CreateSyntheticWin11BundleZip(noSrvMapZip, omitServerManifest: true);
            var rNoSrvMap = await WindowsEngineInstaller.InstallFromZipAsync(noSrvMapZip, inst14);
            Check(!rNoSrvMap.Success && rNoSrvMap.Error.Contains("'server'"),
                "C4 #14: Installer rejects bundle missing manifest.server map");
            Check(File.Exists(sentinel) &&
                File.ReadAllText(Path.Combine(ok14.InstallDirectory, "bin", "arcane.exe")) == "GOOD-9-OF-9" &&
                Directory.GetDirectories(inst14, ".staging-*").Length == 0 &&
                Directory.GetDirectories(inst14, ".backup-*").Length == 0,
                "C4 #14: All incomplete server-module upgrades leave existing 9/9 install untouched");

            // --- #23: Windows AOT bundle target matching (bmg_g31 vs bmg_g21 vs xelpg vs spir64 vs disagreement vs unknown) ---
            string inst23G21Only = Path.Combine(tmpRoot, "inst23_g21_only");
            string zipG21V212 = Path.Combine(zipDir, "c4-23-g21-v212.zip");
            string zipG31V211 = Path.Combine(zipDir, "c4-23-g31-v211.zip");
            string zipG31V212 = Path.Combine(zipDir, "c4-23-g31-v212.zip");
            string zipXelpg = Path.Combine(zipDir, "c4-23-xelpg.zip");
            string zipUnknown = Path.Combine(zipDir, "c4-23-unknown.zip");
            string zipDisagree = Path.Combine(zipDir, "c4-23-disagree.zip");
            string zipBadG31 = Path.Combine(zipDir, "c4-23-bad-g31.zip");
            CreateSyntheticWin11BundleZip(zipG21V212, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g21");
            CreateSyntheticWin11BundleZip(zipG31V211, releaseTag: "arcane-v2.11-universal", gpuTargetName: "bmg_g31");
            CreateSyntheticWin11BundleZip(zipG31V212, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31");
            CreateSyntheticWin11BundleZip(zipXelpg, releaseTag: "arcane-v2.12-universal", gpuTargetName: "xelpg");
            CreateSyntheticWin11BundleZip(zipUnknown, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31", omitManifestTarget: true);
            CreateSyntheticWin11BundleZip(zipDisagree, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31", provenanceAotTargetOverride: "intel_gpu_bmg_g21");
            CreateSyntheticWin11BundleZip(zipBadG31, releaseTag: "arcane-v2.12-universal", gpuTargetName: "bmg_g31", zeroByteUmf: true);

            Check((await WindowsEngineInstaller.InstallFromZipAsync(zipG21V212, inst23G21Only)).Success, "C4 setup: install G21-only bundle");
            var models23 = Path.Combine(tmpRoot, "models23");
            WriteMinimalGgufFile(Path.Combine(models23, "Qwen3-0.6B-Q4_K_M.gguf"), "qwen3");

            var snapG31OnG21 = ArcaneOnboardingService.ProbeSystem(inst23G21Only, new[] { models23 }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var planG31OnG21 = ArcaneOnboardingService.BuildVerifiedLaunchPlan("qwen3-0.6b-compact", inst23G21Only, new[] { models23 }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(!snapG31OnG21.HasValidEngine &&
                snapG31OnG21.EngineCompatibilityError != null &&
                snapG31OnG21.EngineCompatibilityError.Contains("bmg_g31") &&
                snapG31OnG21.EngineCompatibilityError.Contains("bmg_g21") &&
                !planG31OnG21.Success && planG31OnG21.Error.Contains("bmg_g31"),
                "C4 #23: G31 host with only valid G21 bundle reports incompatible engine and refuses verified launch");

            // Newer mismatched G21 (v2.12) vs older compatible G31 (v2.11) -> selects compatible G31!
            string inst23Both = Path.Combine(tmpRoot, "inst23_both");
            Check((await WindowsEngineInstaller.InstallFromZipAsync(zipG21V212, inst23Both)).Success &&
                (await WindowsEngineInstaller.InstallFromZipAsync(zipG31V211, inst23Both)).Success,
                "C4 setup: install newer G21 + older G31 bundles");
            var snapBothG31 = ArcaneOnboardingService.ProbeSystem(inst23Both, new[] { models23 }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var snapBothG21 = ArcaneOnboardingService.ProbeSystem(inst23Both, new[] { models23 }, gpuProbeOverride: b580Probe, hostRamGiBOverride: 64.0);
            Check(snapBothG31.HasValidEngine && snapBothG31.PreferredEngine.NormalizedTarget == "bmg_g31" &&
                snapBothG31.PreferredEngine.ReleaseTag == "arcane-v2.11-universal" &&
                snapBothG21.HasValidEngine && snapBothG21.PreferredEngine.NormalizedTarget == "bmg_g21" &&
                snapBothG21.PreferredEngine.ReleaseTag == "arcane-v2.12-universal",
                "C4 #23: Selector prefers older compatible G31 on B70 and G21 on B580 over mismatched newer bundle");

            // Xe-LPG (spir64 compile target) must NOT satisfy B70 G31 portable fallback!
            string inst23Xelpg = Path.Combine(tmpRoot, "inst23_xelpg");
            Check((await WindowsEngineInstaller.InstallFromZipAsync(zipXelpg, inst23Xelpg)).Success, "C4 setup: install xelpg bundle");
            var snapXelpgOnG31 = ArcaneOnboardingService.ProbeSystem(inst23Xelpg, new[] { models23 }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var igpuProbe = new ArcGpuProbeResult { Adapters = new[] { igpuHealthy }, Recommended = igpuHealthy };
            var snapXelpgOnIgpu = ArcaneOnboardingService.ProbeSystem(inst23Xelpg, new[] { models23 }, gpuProbeOverride: igpuProbe, hostRamGiBOverride: 64.0);
            Check(!snapXelpgOnG31.HasValidEngine && snapXelpgOnIgpu.HasValidEngine && snapXelpgOnIgpu.PreferredEngine.NormalizedTarget == "xelpg",
                "C4 #23: Experimental xelpg bundle is never conflated with portable spir64 fallback for B70");

            // Pure selector regression matrix: invalid G31 + valid G21, unknown target, metadata disagreement
            var synthInvalidG31 = new InstalledEngineBundleStatus { BundleDirectory = @"C:\e\g31-bad", ReleaseTag = "arcane-v2.12-universal", Valid = false, ManifestVerified = true, UniversalServerScript = @"C:\e\g31-bad\serve\universal_server.py", NormalizedTarget = "bmg_g31" };
            var synthValidG21 = new InstalledEngineBundleStatus { BundleDirectory = @"C:\e\g21", ReleaseTag = "arcane-v2.12-universal", Valid = true, ManifestVerified = true, UniversalServerScript = @"C:\e\g21\serve\universal_server.py", NormalizedTarget = "bmg_g21" };
            var synthValidG31 = new InstalledEngineBundleStatus { BundleDirectory = @"C:\e\g31", ReleaseTag = "arcane-v2.12-universal", Valid = true, ManifestVerified = true, UniversalServerScript = @"C:\e\g31\serve\universal_server.py", NormalizedTarget = "bmg_g31" };
            var synthUnknown = new InstalledEngineBundleStatus { BundleDirectory = @"C:\e\unk", ReleaseTag = "arcane-v2.12-universal", Valid = true, ManifestVerified = true, UniversalServerScript = @"C:\e\unk\serve\universal_server.py", NormalizedTarget = null };
            var synthDisagree = new InstalledEngineBundleStatus { BundleDirectory = @"C:\e\dis", ReleaseTag = "arcane-v2.12-universal", Valid = false, ManifestVerified = true, HasTargetDisagreement = true, UniversalServerScript = @"C:\e\dis\serve\universal_server.py", NormalizedTarget = null };

            Check(ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthValidG21 }, b70Healthy, out _) == null &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthValidG21, synthValidG31 }, b70Healthy, out _) == synthValidG31 &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthValidG31, synthValidG21 }, b70Healthy, out _) == synthValidG31 &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthValidG31, synthValidG21 }, g21Healthy, out _) == synthValidG21 &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthInvalidG31, synthValidG21 }, b70Healthy, out _) == null &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthUnknown }, b70Healthy, out string unkErr) == null && unkErr.Contains("unknown") &&
                ArcaneOnboardingService.SelectCompatibleEngine(new[] { synthDisagree }, b70Healthy, out string disErr) == null && disErr.Contains("conflicting"),
                "C4 #23: SelectCompatibleEngine passes complete target compatibility matrix incl. invalid/unknown/disagreement");

            // On-disk metadata disagreement check via InspectInstalledEngines
            string inst23Dis = Path.Combine(tmpRoot, "inst23_dis");
            Directory.CreateDirectory(inst23Dis);
            using (var zfs = File.OpenRead(zipDisagree))
            using (var za = new System.IO.Compression.ZipArchive(zfs, System.IO.Compression.ZipArchiveMode.Read)) {
                foreach (var entry in za.Entries) {
                    if (entry.FullName.EndsWith("/")) continue;
                    string dest = Path.Combine(inst23Dis, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (var es = entry.Open())
                    using (var dsOut = File.Create(dest))
                        es.CopyTo(dsOut);
                }
            }
            var disStatuses = ArcaneOnboardingService.InspectInstalledEngines(inst23Dis);
            Check(disStatuses.Length == 1 && disStatuses[0].HasTargetDisagreement && !disStatuses[0].Valid && disStatuses[0].NormalizedTarget == null,
                "C4 #23: InspectInstalledEngines flags manifest vs provenance target disagreement and rejects bundle");

            // --- #22: MiniCPM Omni real tower args (--vision, --audio, --tts talker, --token2wav, no --omni, spaces in paths, reordered TtsPaths) ---
            string omniSpaceDir = Path.Combine(tmpRoot, "omni with spaces");
            var omniPreset = Catalog.FindById("minicpm-o-5.5-omni");
            foreach (var art in omniPreset.BundleFiles)
                WriteMinimalGgufFile(Path.Combine(omniSpaceDir, art.RelativeLocalPath), art.Role == "main" ? "minicpm5" : "minicpmo5");
            // Also drop a stray drafter to verify Omni mode does NOT emit --draft!
            WriteMinimalGgufFile(Path.Combine(omniSpaceDir, "dflash-stray.gguf"), "minicpm5");

            var omniSpacePlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "minicpm-o-5.5-omni", mixRoot, new[] { omniSpaceDir }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(omniSpacePlan.Success && omniSpacePlan.OmniMode && omniSpacePlan.EffectiveKv == "f16" &&
                !omniSpacePlan.StartInfo.Arguments.Contains("--omni") &&
                !omniSpacePlan.StartInfo.Arguments.Contains("--draft") &&
                omniSpacePlan.StartInfo.Arguments.Contains("--vision \"" + Path.Combine(omniSpaceDir, "vision", "MiniCPM-o-5_5-vision-F16.gguf") + "\"") &&
                omniSpacePlan.StartInfo.Arguments.Contains("--audio \"" + Path.Combine(omniSpaceDir, "audio", "MiniCPM-o-5_5-audio-F16.gguf") + "\"") &&
                omniSpacePlan.StartInfo.Arguments.Contains("--tts \"" + Path.Combine(omniSpaceDir, "tts", "MiniCPM-o-5_5-tts-F16.gguf") + "\"") &&
                omniSpacePlan.StartInfo.Arguments.Contains("--token2wav \"" + Path.Combine(omniSpaceDir, "token2wav-gguf") + "\""),
                "C4 #22: MiniCPM Omni quotes paths with spaces and emits exact --vision, --audio, --tts (talker), --token2wav with no --omni or --draft");

            var reorderedTalker = ArcaneOnboardingService.ResolveMiniCpmTalkerPath(new[] {
                Path.Combine(omniSpaceDir, "tts", "MiniCPM-o-5_5-projector-F16.gguf"),
                Path.Combine(omniSpaceDir, "tts", "MiniCPM-o-5_5-tts-F16.gguf")
            });
            Check(string.Equals(Path.GetFileName(reorderedTalker), "MiniCPM-o-5_5-tts-F16.gguf", StringComparison.OrdinalIgnoreCase),
                "C4 #22: ResolveMiniCpmTalkerPath always picks talker file over projector regardless of array order");

            var omniDisabledPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "minicpm-o-5.5-omni", mixRoot, new[] { omniSpaceDir }, enableOmniIfReady: false, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(omniDisabledPlan.Success && !omniDisabledPlan.OmniMode &&
                !omniDisabledPlan.StartInfo.Arguments.Contains("--omni") &&
                !omniDisabledPlan.StartInfo.Arguments.Contains("--audio") &&
                !omniDisabledPlan.StartInfo.Arguments.Contains("--tts") &&
                !omniDisabledPlan.StartInfo.Arguments.Contains("--token2wav") &&
                omniDisabledPlan.StartInfo.Arguments.Contains("--vision "),
                "C4 #22: Omni disabled omits --audio, --tts, and --token2wav while keeping --vision");

            // Missing TTS talker file fails closed
            string omniNoTalker = Path.Combine(tmpRoot, "omni_no_talker");
            foreach (var art in omniPreset.BundleFiles.Where(a => a.FileName != "MiniCPM-o-5_5-tts-F16.gguf"))
                WriteMinimalGgufFile(Path.Combine(omniNoTalker, art.RelativeLocalPath), art.Role == "main" ? "minicpm5" : "minicpmo5");
            var noTalkerPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan(
                "minicpm-o-5.5-omni", mixRoot, new[] { omniNoTalker }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(!noTalkerPlan.Success && noTalkerPlan.Error.Contains("MiniCPM-o-5_5-tts-F16.gguf"),
                "C4 #22: MiniCPM Omni fails closed when talker file is missing");

            // --- #19: NemoChonk defaults to f16 KV, rejects q8/q8_0/fp4, omits B70_HOST_CACHE_MB ---
            var nemoPreset = Catalog.FindById("mistral-5-nano-nemochonk-95b");
            var nemoFit = nemoPreset.CheckHardwareFit(2, 64, 64, requestedHostCacheMiB: 2048);
            Check(nemoPreset.RecommendedKv == "f16" &&
                nemoPreset.RecommendedHostCacheMiB == 0 &&
                !nemoPreset.RecommendedServerEnv().ContainsKey("B70_HOST_CACHE_MB") &&
                !nemoPreset.RecommendedServerEnv(requestedHostCacheMiB: 2048).ContainsKey("B70_HOST_CACHE_MB") &&
                nemoFit.EffectiveHostCacheMiB == 0 &&
                nemoFit.Warning != null && nemoFit.Warning.Contains("host-prefix cache"),
                "C4 #19: NemoChonk catalog preset defaults to f16 KV with host cache disabled (0 MiB, no B70_HOST_CACHE_MB env)");

            string nemoDir = Path.Combine(tmpRoot, "nemo_c4");
            WriteMinimalGgufFile(Path.Combine(nemoDir, "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL-00001-of-00002.gguf"), "nemochonk");
            WriteMinimalGgufFile(Path.Combine(nemoDir, "Mistral-5-Nano-NemoChonk-95B-UD-Q4_K_XL-00002-of-00002.gguf"), "nemochonk");

            var nemoDefPlan = ArcaneOnboardingService.BuildVerifiedLaunchPlan("mistral-5-nano-nemochonk-95b", mixRoot, new[] { nemoDir }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var nemoF16Trim = ArcaneOnboardingService.BuildVerifiedLaunchPlan("mistral-5-nano-nemochonk-95b", mixRoot, new[] { nemoDir }, kvDtype: " F16 ", gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var nemoQ8 = ArcaneOnboardingService.BuildVerifiedLaunchPlan("mistral-5-nano-nemochonk-95b", mixRoot, new[] { nemoDir }, kvDtype: "q8", gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var nemoQ80 = ArcaneOnboardingService.BuildVerifiedLaunchPlan("mistral-5-nano-nemochonk-95b", mixRoot, new[] { nemoDir }, kvDtype: "q8_0", gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            var nemoFp4 = ArcaneOnboardingService.BuildVerifiedLaunchPlan("mistral-5-nano-nemochonk-95b", mixRoot, new[] { nemoDir }, kvDtype: "fp4", gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            Check(nemoDefPlan.Success && nemoDefPlan.EffectiveKv == "f16" &&
                nemoDefPlan.EffectiveHostCacheMiB == 0 &&
                nemoDefPlan.StartInfo.Arguments.Contains("--kv f16") &&
                !nemoDefPlan.RecommendedEnv.ContainsKey("B70_HOST_CACHE_MB") &&
                !nemoDefPlan.StartInfo.EnvironmentVariables.ContainsKey("B70_HOST_CACHE_MB") &&
                nemoF16Trim.Success && nemoF16Trim.EffectiveKv == "f16" && nemoF16Trim.StartInfo.Arguments.Contains("--kv f16") &&
                !nemoQ8.Success && nemoQ8.Error.Contains("f16") &&
                !nemoQ80.Success && nemoQ80.Error.Contains("f16") &&
                !nemoFp4.Success && nemoFp4.Error.Contains("f16"),
                "C4 #19: NemoChonk launch plan emits exact --kv f16 with no B70_HOST_CACHE_MB and rejects q8/q8_0/fp4 fail-closed");

            // --- #18: Strict GGUF shard completeness matrix ---
            var m16 = LocalModelScanner.ValidateShardFileSet(@"C:\m", Enumerable.Range(1, 6).Select(i => $"DS-0000{i}-of-00006.gguf"));
            var m15 = LocalModelScanner.ValidateShardFileSet(@"C:\m", Enumerable.Range(1, 5).Select(i => $"DS-0000{i}-of-00006.gguf"));
            var m0_5 = LocalModelScanner.ValidateShardFileSet(@"C:\m", Enumerable.Range(0, 6).Select(i => $"DS-0000{i}-of-00006.gguf"));
            var m15_7 = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { 1, 2, 3, 4, 5, 7 }.Select(i => $"DS-0000{i}-of-00006.gguf"));
            var mDup5 = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { 1, 2, 3, 4, 5, 5 }.Select(i => $"DS-0000{i}-of-00006.gguf"));
            var mTot0 = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { "DS-00001-of-00000.gguf" });
            var m1_1 = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { "DS-00001-of-00001.gguf" });
            var m12_1 = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { "DS-00001-of-00001.gguf", "DS-00002-of-00001.gguf" });
            var mCross = LocalModelScanner.ValidateShardFileSet(@"C:\m", Enumerable.Range(1, 5).Select(i => $"DS-0000{i}-of-00006.gguf").Concat(new[] { "DS-00006-of-00007.gguf" }));
            var mNo1 = LocalModelScanner.ValidateShardFileSet(@"C:\m", Enumerable.Range(2, 5).Select(i => $"DS-0000{i}-of-00006.gguf"));
            var mPlain = LocalModelScanner.ValidateShardFileSet(@"C:\m", new[] { "PlainModel.gguf" });

            Check(m16.Length == 1 && m16[0].ShardsComplete &&
                m15.Length == 1 && !m15[0].ShardsComplete &&
                m0_5.Length == 1 && !m0_5[0].ShardsComplete && !string.IsNullOrEmpty(m0_5[0].ShardWarning) &&
                m15_7.Length == 1 && !m15_7[0].ShardsComplete && !string.IsNullOrEmpty(m15_7[0].ShardWarning) &&
                mDup5.Length == 1 && !mDup5[0].ShardsComplete && !string.IsNullOrEmpty(mDup5[0].ShardWarning) &&
                mTot0.Length == 1 && !mTot0[0].ShardsComplete && !string.IsNullOrEmpty(mTot0[0].ShardWarning) &&
                m1_1.Length == 1 && m1_1[0].ShardsComplete &&
                m12_1.Length == 1 && !m12_1[0].ShardsComplete &&
                mCross.Length == 1 && !mCross[0].ShardsComplete &&
                mNo1.Length == 0 &&
                mPlain.Length == 1 && mPlain[0].ShardsComplete,
                "C4 #18: ValidateShardFileSet passes all 11 shard completeness regression matrix rows");

            // On-disk 0-byte shard test
            string zeroShardDir = Path.Combine(tmpRoot, "zero_shard_ds");
            for (int i = 1; i <= 6; i++) {
                string fp = Path.Combine(zeroShardDir, $"DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-0000{i}-of-00006.gguf");
                if (i == 6) { Directory.CreateDirectory(zeroShardDir); File.WriteAllBytes(fp, Array.Empty<byte>()); }
                else WriteMinimalGgufFile(fp, "deepseek41");
            }
            var zeroShardScan = LocalModelScanner.ScanLocalModelDirectory(zeroShardDir);
            Check(zeroShardScan.Models.Length == 1 && !zeroShardScan.Models[0].ShardsComplete &&
                zeroShardScan.Warnings.Any(w => w.Contains("empty or truncated")),
                "C4 #18: On-disk 0-byte sibling shard keeps DeepSeek bundle incomplete with warning");

            // --- #17: Coherent single-candidate selection across directories A and B ---
            string dirA = Path.Combine(tmpRoot, "ds_dir_A_incomplete");
            WriteMinimalGgufFile(Path.Combine(dirA, "DeepSeek-V4.1-Flash-1214-UD-IQ2_XXS-00001-of-00006.gguf"), "deepseek41");

            string dirB = Path.Combine(tmpRoot, "ds_dir_B_complete_alt");
            for (int i = 1; i <= 6; i++)
                WriteMinimalGgufFile(Path.Combine(dirB, $"DeepSeek-V4.1-Flash-1214-UD-Q4_K_XL-0000{i}-of-00006.gguf"), "deepseek41");

            string dirBMalformed = Path.Combine(tmpRoot, "ds_dir_B_malformed");
            foreach (int i in new[] { 1, 2, 3, 4, 5, 7 })
                WriteMinimalGgufFile(Path.Combine(dirBMalformed, $"DeepSeek-V4.1-Flash-local-0000{i}-of-00006.gguf"), "deepseek41");

            string dirBWronArch = Path.Combine(tmpRoot, "ds_dir_B_wrong_arch");
            for (int i = 1; i <= 6; i++)
                WriteMinimalGgufFile(Path.Combine(dirBWronArch, $"DeepSeek-V4.1-Flash-wrong-0000{i}-of-00006.gguf"), "qwen3");

            // A only -> incomplete
            var dsA = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirA }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");
            // B only -> ready from B
            var dsB = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirB }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");
            // A + B in BOTH orders -> MUST pick B coherently (path in B, MissingRequiredFiles empty, NEVER A!)
            var dsAB = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirA, dirB }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");
            var dsBA = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirB, dirA }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");
            var sixB70Probe = new ArcGpuProbeResult {
                Adapters = Enumerable.Range(0, 6).Select(i => IntelArcGpuClassifier.Classify(
                    @"PCI\VEN_8086&DEV_E223&SUBSYS_17018086&REV_00\6&B70" + i + @"&0&0008003" + i,
                    "Intel Arc Pro B70", "32.0.101.9261", "OK", 0)).ToArray(),
                Recommended = b70Healthy
            };
            var dsPlanAB = ArcaneOnboardingService.BuildVerifiedLaunchPlan("deepseek-v4.1-flash-1214", mixRoot, new[] { dirA, dirB }, gpuProbeOverride: sixB70Probe, hostRamGiBOverride: 64.0);
            var dsPlanInsufficient = ArcaneOnboardingService.BuildVerifiedLaunchPlan("deepseek-v4.1-flash-1214", mixRoot, new[] { dirA, dirB }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0);
            // A + malformed B (1-5,7 of 6) -> MUST NOT report ready, MUST refuse launch!
            var dsAMal = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirA, dirBMalformed }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");
            var dsPlanAMal = ArcaneOnboardingService.BuildVerifiedLaunchPlan("deepseek-v4.1-flash-1214", mixRoot, new[] { dirA, dirBMalformed }, gpuProbeOverride: sixB70Probe, hostRamGiBOverride: 64.0);
            // A + wrong-arch B -> MUST NOT report ready!
            var dsAWrong = ArcaneOnboardingService.ProbeSystem(mixRoot, new[] { dirA, dirBWronArch }, gpuProbeOverride: b70Probe, hostRamGiBOverride: 64.0).CatalogModels.First(m => m.PresetId == "deepseek-v4.1-flash-1214");

            Check(!dsA.IsPrimaryReady && dsA.MissingRequiredFiles.Length == 5 &&
                dsB.IsPrimaryReady && dsB.PrimaryModelPath.StartsWith(dirB, StringComparison.OrdinalIgnoreCase) && dsB.MissingRequiredFiles.Length == 0 &&
                dsAB.IsPrimaryReady && dsAB.PrimaryModelPath.StartsWith(dirB, StringComparison.OrdinalIgnoreCase) && dsAB.MissingRequiredFiles.Length == 0 &&
                dsBA.IsPrimaryReady && dsBA.PrimaryModelPath.StartsWith(dirB, StringComparison.OrdinalIgnoreCase) && dsBA.MissingRequiredFiles.Length == 0 &&
                dsPlanAB.Success && dsPlanAB.ModelPath.StartsWith(dirB, StringComparison.OrdinalIgnoreCase) &&
                dsPlanAB.StartInfo.Arguments.Contains("--cards 0,1,2,3,4,5") &&
                !dsPlanInsufficient.Success && dsPlanInsufficient.Error.Contains("220 GiB") &&
                !dsAMal.IsPrimaryReady && dsAMal.MissingRequiredFiles.Length == 5 && !dsPlanAMal.Success &&
                !dsAWrong.IsPrimaryReady,
                "C4 #17 & #18: Readiness and launch plan always select a single coherent qualified candidate, enforce #16 fit/EP6 cards, and reject malformed/wrong-arch alternates");

            // --- #24: Production readiness context factory wires actual engine & model paths ---
            string bundleDir24 = Directory.GetDirectories(mixRoot).First();
            string bundleExe24 = Path.Combine(bundleDir24, "bin", "arcane.exe");
            string modelFile24 = Path.Combine(mixModels, "Qwen3-0.6B-Q4_K_M.gguf");

            var snap24 = ArcaneOnboardingService.BuildProductionReadinessSnapshot(
                configuredEngineExe: bundleExe24,
                installedEngineExe: null,
                selectedLocalModelPath: modelFile24,
                libraryRoots: new[] { Path.Combine(tmpRoot, "empty_lib") },
                localPort: 8019,
                activeModelId: "qwen3-0.6b-compact",
                gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0);
            Check(snap24.EngineEvaluationState == "evaluated" &&
                snap24.ModelEvaluationState == "evaluated" &&
                snap24.HasValidEngine &&
                snap24.ReadyCatalogModelCount == 1 &&
                !snap24.NextActions.Any(a => a.IndexOf("Install the verified Windows 11 portable", StringComparison.OrdinalIgnoreCase) >= 0) &&
                !snap24.NextActions.Any(a => a.IndexOf("Download a flagship bundle", StringComparison.OrdinalIgnoreCase) >= 0),
                "C4 #24: BuildProductionReadinessSnapshot resolves real engine/model paths from exe+model selection with no contradictory install advice");

            var snap24Unset = ArcaneOnboardingService.BuildProductionReadinessSnapshot(
                configuredEngineExe: null,
                installedEngineExe: null,
                selectedLocalModelPath: null,
                libraryRoots: null,
                localPort: 8019,
                activeModelId: null,
                gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0);
            Check(snap24Unset.EngineEvaluationState == "not_evaluated" &&
                snap24Unset.ModelEvaluationState == "not_evaluated" &&
                snap24Unset.NextActions.Any(a => a.Contains("not supplied")),
                "C4 #24: Missing engine/model context reports not_evaluated instead of falsely confirming absence");

            // Legacy manifestless standalone layout reported distinctly as unverified_legacy
            string legacyDir24 = Path.Combine(tmpRoot, "legacy_standalone");
            Directory.CreateDirectory(legacyDir24);
            foreach (string fn in new[] { "arcane.exe", "arcane_tokenizer.exe", "libmmd.dll", "sycl9.dll", "ur_win_proxy_loader.dll", "ur_loader_shared.dll", "umf.dll", "libhwloc-15.dll" })
                File.WriteAllBytes(Path.Combine(legacyDir24, fn), new byte[] { 0x4D, 0x5A, 1, 2 });
            var snap24Legacy = ArcaneOnboardingService.BuildProductionReadinessSnapshot(
                configuredEngineExe: Path.Combine(legacyDir24, "arcane.exe"),
                installedEngineExe: null,
                selectedLocalModelPath: modelFile24,
                libraryRoots: Array.Empty<string>(),
                localPort: 8019,
                activeModelId: "qwen3-0.6b-compact",
                gpuProbeOverride: b70Probe,
                hostRamGiBOverride: 64.0);
            Check(!snap24Legacy.HasValidEngine &&
                snap24Legacy.Engines.Length == 1 &&
                snap24Legacy.Engines[0].LayoutKind == "unverified_legacy" &&
                !snap24Legacy.Engines[0].ManifestVerified &&
                snap24Legacy.EngineCompatibilityError.Contains("without manifest.json"),
                "C4 #24: Legacy standalone engine lacking manifest.json is represented distinctly as unverified_legacy");

            // --- Dell T2 R6 Win11 WDDM commit formula ---
            double t2Exact1 = ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(24000.0, 2000.0, 1024.0);
            double expected1 = Math.Ceiling(1.011 * (24000.0 + 2000.0) + 1024.0 + 1000.0); // 28310
            double t2Exact2 = ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(19456.0, 0.0, 1024.0);
            double expected2 = Math.Ceiling(1.011 * 19456.0 + 1024.0 + 1000.0); // 21695
            var t2Mem = new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = 15.8, AvailablePhysicalGiB = 10.0,
                CommitLimitGiB = 27.0, CommitAvailableGiB = 20.0, Measured = true
            };
            var t2Guard = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(
                t2Mem, 32.0, Catalog.FindById("qwen4-35b-a3b"),
                vmmReservedVaMiB: 2000.0, hpcBudgetMiBOverride: 1024.0, vramMiBOverride: 24000.0);
            var t2Json = Json.Read(Json.Write(t2Guard.ToPublicJsonObject()));
            Check(t2Exact1 == expected1 && t2Exact1 == 28310.0 &&
                t2Exact2 == expected2 && t2Exact2 == 21695.0 &&
                t2Guard.RequiredCommitMiB == 28310.0 &&
                Math.Abs(t2Guard.RequiredCommitGiB - (28310.0 / 1024.0)) < 1e-9 &&
                t2Guard.Severity == "critical" &&
                Convert.ToDouble(Json.Get(t2Json, "required_commit_mb")) == 28310.0,
                "C4 Dell T2 R6 formula: ComputeDellT2RequiredCommitMiB and EvaluateWddmCommitGuardrail match Math.Ceiling(1.011 * (vramMb + vmmReservedVaMb) + hpcBudgetMb + 1000.0)");
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }
    }
}
