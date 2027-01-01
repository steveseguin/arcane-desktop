using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;

namespace ArcaneDesktop
{
    internal sealed class InstalledEngineBundleStatus
    {
        internal string BundleDirectory { get; set; }
        internal string BinDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string TokenizerExecutable { get; set; }
        internal string UniversalServerScript { get; set; }
        internal string ReleaseTag { get; set; }
        internal string AotTarget { get; set; }
        internal string OneApiLayout { get; set; }
        internal bool Valid { get; set; }
        internal bool ManifestVerified { get; set; }
        internal int StagedDllCount { get; set; }
        internal string[] MissingDlls { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string Error { get; set; }
    }

    internal sealed class CatalogModelReadinessItem
    {
        internal string PresetId { get; set; }
        internal string Name { get; set; }
        internal string Tier { get; set; }
        internal string Arch { get; set; }
        internal string Quant { get; set; }
        internal string RecommendedKv { get; set; }
        internal int RecommendedContext { get; set; }
        internal int RecommendedHostCacheMiB { get; set; }
        internal int RecommendedInkSnapMaxMiB { get; set; }
        internal bool SupportsDFlash { get; set; }
        internal bool SupportsOmni { get; set; }
        internal bool SupportsVision { get; set; }
        internal bool SupportsTools { get; set; }
        internal CatalogHardwareFit HardwareFit { get; set; }
        internal bool IsPrimaryReady { get; set; }
        internal bool HasDrafter { get; set; }
        internal bool HasVision { get; set; }
        internal bool IsOmni4TowerReady { get; set; }
        internal string PrimaryModelPath { get; set; }
        internal string DrafterPath { get; set; }
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal string[] MissingRequiredFiles { get; set; } = Array.Empty<string>();
        internal string[] MissingOptionalFiles { get; set; } = Array.Empty<string>();
    }

    internal sealed class SystemReadinessSnapshot
    {
        internal const string SchemaVersion = "arcane.desktop.readiness.v1";

        internal string Schema { get; set; } = SchemaVersion;
        internal string EvaluatedAtUtc { get; set; }
        internal string ExecutionMode { get; set; } // "local_bmg_gpu" | "local_xe1_gpu" | "experimental_igpu" | "driver_missing_or_error" | "remote_fleet_fallback"
        internal ArcGpuClassification RecommendedGpu { get; set; }
        internal ArcGpuClassification[] Adapters { get; set; } = Array.Empty<ArcGpuClassification>();
        internal string GpuDiagnostic { get; set; }
        internal int EstimatedB70Cards { get; set; }
        internal double EstimatedVramGiB { get; set; }
        internal double EstimatedHostRamGiB { get; set; }
        internal InstalledEngineBundleStatus[] Engines { get; set; } = Array.Empty<InstalledEngineBundleStatus>();
        internal InstalledEngineBundleStatus PreferredEngine { get; set; }
        internal bool HasValidEngine => PreferredEngine != null && PreferredEngine.Valid;
        internal CatalogModelReadinessItem[] CatalogModels { get; set; } = Array.Empty<CatalogModelReadinessItem>();
        internal LocalImportedModel[] ImportedLocalModels { get; set; } = Array.Empty<LocalImportedModel>();
        internal int ReadyCatalogModelCount => CatalogModels.Count(m => m.IsPrimaryReady);
        internal int LocalPort { get; set; }
        internal string ActiveModelId { get; set; }
        internal CodingAgentConfigBundle[] CodingAgentConfigs { get; set; } = Array.Empty<CodingAgentConfigBundle>();
        internal string[] NextActions { get; set; } = Array.Empty<string>();

        // Read-only sanitized JSON projection for LocalApi GET /v1/arcane/readiness.
        // Strictly omits secrets, real API keys, and raw process environment dumps.
        internal object ToPublicJsonObject()
        {
            return new {
                schema = Schema,
                evaluated_at_utc = EvaluatedAtUtc,
                execution_mode = ExecutionMode,
                gpu = new {
                    recommended = RecommendedGpu == null ? null : new {
                        vendor_id = RecommendedGpu.VendorId,
                        device_id = RecommendedGpu.DeviceId,
                        arch = RecommendedGpu.Arch,
                        sycl_target = RecommendedGpu.SyclTarget,
                        sku_label = RecommendedGpu.SkuLabel,
                        supported = RecommendedGpu.Supported,
                        experimental = RecommendedGpu.IsExperimental,
                        pnp_status = RecommendedGpu.PnpStatus,
                        config_manager_error_code = RecommendedGpu.ConfigManagerErrorCode,
                        is_basic_display_adapter = RecommendedGpu.IsBasicDisplayAdapter,
                        driver_needs_install = RecommendedGpu.DriverNeedsInstall,
                        driver_remediation = RecommendedGpu.DriverRemediation,
                        reason = RecommendedGpu.Reason
                    },
                    adapter_count = Adapters.Length,
                    estimated_b70_cards = EstimatedB70Cards,
                    estimated_vram_gib = Math.Round(EstimatedVramGiB, 1),
                    estimated_host_ram_gib = Math.Round(EstimatedHostRamGiB, 1),
                    diagnostic = GpuDiagnostic
                },
                engine = new {
                    ready = HasValidEngine,
                    installed_count = Engines.Length,
                    preferred = PreferredEngine == null ? null : new {
                        valid = PreferredEngine.Valid,
                        manifest_verified = PreferredEngine.ManifestVerified,
                        release_tag = PreferredEngine.ReleaseTag,
                        aot_target = PreferredEngine.AotTarget,
                        oneapi_layout = PreferredEngine.OneApiLayout,
                        staged_dll_count = PreferredEngine.StagedDllCount,
                        missing_dlls = PreferredEngine.MissingDlls,
                        warnings = PreferredEngine.Warnings,
                        has_universal_server = !string.IsNullOrEmpty(PreferredEngine.UniversalServerScript),
                        error = PreferredEngine.Error
                    }
                },
                models = new {
                    catalog_count = CatalogModels.Length,
                    ready_catalog_count = ReadyCatalogModelCount,
                    imported_local_count = ImportedLocalModels.Length,
                    catalog = CatalogModels.Select(m => new {
                        id = m.PresetId,
                        name = m.Name,
                        tier = m.Tier,
                        arch = m.Arch,
                        quant = m.Quant,
                        recommended_kv = m.RecommendedKv,
                        recommended_context = m.RecommendedContext,
                        recommended_host_cache_mb = m.RecommendedHostCacheMiB,
                        recommended_ink_snap_max_mb = m.RecommendedInkSnapMaxMiB,
                        is_primary_ready = m.IsPrimaryReady,
                        has_drafter = m.HasDrafter,
                        has_vision = m.HasVision,
                        is_omni_4tower_ready = m.IsOmni4TowerReady,
                        missing_required_count = m.MissingRequiredFiles.Length,
                        fit = m.HardwareFit == null ? null : new {
                            fits = m.HardwareFit.Fits,
                            mode = m.HardwareFit.Mode,
                            recommended_quant = m.HardwareFit.RecommendedQuant,
                            effective_host_cache_mb = m.HardwareFit.EffectiveHostCacheMiB,
                            effective_ink_snap_max_mb = m.HardwareFit.EffectiveInkSnapMaxMiB,
                            warning = m.HardwareFit.Warning
                        }
                    }).ToArray(),
                    imported = ImportedLocalModels.Select(im => new {
                        file_name = im.FileName,
                        arch = im.Architecture,
                        total_bytes = im.TotalBytes,
                        matched_preset_id = im.MatchedPresetId,
                        shards_complete = im.ShardsComplete,
                        shard_count = im.ShardPaths.Length,
                        expected_shard_count = im.ExpectedShardCount,
                        has_drafter = im.HasDrafter,
                        has_vision = im.HasVision,
                        is_omni_4tower_ready = im.IsOmni4TowerReady
                    }).ToArray()
                },
                coding_agents = new {
                    local_port = LocalPort,
                    active_model_id = ActiveModelId,
                    configs = CodingAgentConfigs.Select(c => new {
                        agent_id = c.AgentId,
                        display_name = c.DisplayName,
                        protocol = c.Protocol,
                        endpoint_path = c.EndpointPath,
                        base_url = c.BaseUrl,
                        model_id = c.ModelId,
                        config_file_name = c.ConfigFileName,
                        bash_snippet = c.BashSnippet,
                        powershell_snippet = c.PowerShellSnippet,
                        config_file_content = c.ConfigFileContent,
                        notes = c.Notes
                    }).ToArray()
                },
                next_actions = NextActions
            };
        }
    }

    internal sealed class VerifiedLaunchPlan
    {
        internal bool Success { get; set; }
        internal string Error { get; set; }
        internal string PresetId { get; set; }
        internal string ModelPath { get; set; }
        internal string DrafterPath { get; set; }
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string UniversalServerScript { get; set; }
        internal string OneApiLayout { get; set; }
        internal int EffectiveHostCacheMiB { get; set; }
        internal int EffectiveInkSnapMaxMiB { get; set; }
        internal string EffectiveKv { get; set; }
        internal bool OmniMode { get; set; }
        internal string[] ExtraArguments { get; set; } = Array.Empty<string>();
        internal Dictionary<string, string> RecommendedEnv { get; set; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
        internal ProcessStartInfo StartInfo { get; set; }
    }

    // Unified pure C# onboarding & launch-planning service tying together:
    //   IntelArcGpuClassifier + WindowsEngineInstaller + WindowsEngineRuntime +
    //   Catalog + ModelBundleFetcher + LocalModelScanner + CodingAgentConfigGenerator.
    internal static class ArcaneOnboardingService
    {
        static string QuoteArg(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (!value.Any(c => char.IsWhiteSpace(c) || c == '"')) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        static double EstimateTotalHostRamGiB()
        {
            try {
                using (var q = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                using (var res = q.Get()) {
                    foreach (ManagementObject row in res) using (row) {
                        if (row["TotalPhysicalMemory"] != null) {
                            double bytes = Convert.ToDouble(row["TotalPhysicalMemory"], CultureInfo.InvariantCulture);
                            if (bytes > 0) return bytes / (1024.0 * 1024.0 * 1024.0);
                        }
                    }
                }
            } catch { }
            return 32.0; // Safe conservative default if WMI is restricted.
        }

        static void EstimateIntelGpuResources(
            ArcGpuClassification[] adapters,
            out int b70Cards,
            out double totalVramGiB)
        {
            b70Cards = 0;
            totalVramGiB = 0.0;
            if (adapters == null) return;
            foreach (var a in adapters) {
                if (a == null || a.DriverNeedsInstall) continue;
                switch (a.Arch) {
                    case "bmg_g31":
                        b70Cards++;
                        totalVramGiB += 32.0;
                        break;
                    case "bmg_g21":
                        if (string.Equals(a.DeviceId, "E211", StringComparison.OrdinalIgnoreCase)) totalVramGiB += 24.0;
                        else if (string.Equals(a.DeviceId, "E212", StringComparison.OrdinalIgnoreCase)) totalVramGiB += 16.0;
                        else if (string.Equals(a.DeviceId, "E20C", StringComparison.OrdinalIgnoreCase)) totalVramGiB += 10.0;
                        else totalVramGiB += 12.0;
                        break;
                    case "xe1":
                        totalVramGiB += string.Equals(a.DeviceId, "56A0", StringComparison.OrdinalIgnoreCase) ? 16.0 : 8.0;
                        break;
                    case "xe_lpg":
                        totalVramGiB = Math.Max(totalVramGiB, 4.0);
                        break;
                }
            }
        }

        static string ClassifyExecutionMode(ArcGpuClassification rec)
        {
            if (rec == null || !rec.Supported) return "remote_fleet_fallback";
            if (rec.DriverNeedsInstall) return "driver_missing_or_error";
            switch (rec.Arch) {
                case "bmg_g31":
                case "bmg_g21":
                    return "local_bmg_gpu";
                case "xe1":
                    return "local_xe1_gpu";
                case "xe_lpg":
                    return "experimental_igpu";
                default:
                    return "remote_fleet_fallback";
            }
        }

        internal static InstalledEngineBundleStatus[] InspectInstalledEngines(string installRoot = null)
        {
            var results = new List<InstalledEngineBundleStatus>();
            var seenBins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void InspectBundleDir(string bundleDir)
            {
                if (string.IsNullOrWhiteSpace(bundleDir) || !Directory.Exists(bundleDir)) return;
                string fullBundle = Path.GetFullPath(bundleDir);
                string binDir = Directory.Exists(Path.Combine(fullBundle, "bin"))
                    ? Path.Combine(fullBundle, "bin")
                    : fullBundle;
                if (!seenBins.Add(Path.GetFullPath(binDir))) return;

                var val = WindowsEngineRuntime.ValidateEngineDirectory(binDir, requireTokenizer: true);
                string manifestPath = Path.Combine(fullBundle, "manifest.json");
                bool manifestOk = false;
                string releaseTag = Path.GetFileName(fullBundle);
                string manifestErr = null;
                if (File.Exists(manifestPath)) {
                    manifestOk = ArcaneReleaseVersion.VerifyReleaseManifestFile(
                        fullBundle, manifestPath, out string tag, out manifestErr,
                        ArcaneReleaseVersion.RecommendedEngineRelease);
                    if (!string.IsNullOrWhiteSpace(tag)) releaseTag = tag;
                }

                string servePy = Path.Combine(fullBundle, "serve", "universal_server.py");
                if (!File.Exists(servePy)) servePy = null;

                bool strictlyValid = val.Valid &&
                    (val.Warnings == null || val.Warnings.Length == 0) &&
                    (!File.Exists(manifestPath) || manifestOk);

                string err = val.Error;
                if (string.IsNullOrEmpty(err) && val.Warnings != null && val.Warnings.Length > 0)
                    err = string.Join("; ", val.Warnings);
                if (string.IsNullOrEmpty(err) && File.Exists(manifestPath) && !manifestOk)
                    err = manifestErr;

                results.Add(new InstalledEngineBundleStatus {
                    BundleDirectory = fullBundle,
                    BinDirectory = binDir,
                    EngineExecutable = val.EngineExecutable,
                    TokenizerExecutable = val.TokenizerExecutable,
                    UniversalServerScript = servePy,
                    ReleaseTag = releaseTag,
                    AotTarget = val.AotTarget,
                    OneApiLayout = val.OneApiLayout,
                    Valid = strictlyValid,
                    ManifestVerified = manifestOk,
                    StagedDllCount = val.StagedDlls?.Length ?? 0,
                    MissingDlls = val.MissingDlls ?? Array.Empty<string>(),
                    Warnings = val.Warnings ?? Array.Empty<string>(),
                    Error = err
                });
            }

            if (!string.IsNullOrWhiteSpace(installRoot) && Directory.Exists(installRoot)) {
                if (File.Exists(Path.Combine(installRoot, "manifest.json")) ||
                    File.Exists(Path.Combine(installRoot, "arcane.exe")) ||
                    Directory.Exists(Path.Combine(installRoot, "bin"))) {
                    InspectBundleDir(installRoot);
                }
                try {
                    foreach (string sub in Directory.GetDirectories(installRoot)) {
                        string name = Path.GetFileName(sub);
                        if (name.StartsWith(".", StringComparison.Ordinal)) continue; // skip .staging / .backup
                        if (File.Exists(Path.Combine(sub, "manifest.json")) ||
                            Directory.Exists(Path.Combine(sub, "bin")) ||
                            File.Exists(Path.Combine(sub, "arcane.exe"))) {
                            InspectBundleDir(sub);
                        }
                    }
                } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            // Sort: valid + manifestVerified + hasUniversalServer first, then newest semver tag first.
            return results
                .OrderByDescending(e => e.Valid)
                .ThenByDescending(e => e.ManifestVerified)
                .ThenByDescending(e => !string.IsNullOrEmpty(e.UniversalServerScript))
                .ThenByDescending(e => e.ReleaseTag ?? "", Comparer<string>.Create(ArcaneReleaseVersion.Compare))
                .ToArray();
        }

        internal static SystemReadinessSnapshot ProbeSystem(
            string installRoot = null,
            IEnumerable<string> modelDirs = null,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null)
        {
            var gpuProbe = gpuProbeOverride ?? IntelArcGpuClassifier.ProbeLocalGpus();
            var adapters = gpuProbe?.Adapters ?? Array.Empty<ArcGpuClassification>();
            var recGpu = gpuProbe?.Recommended ?? IntelArcGpuClassifier.SelectBestTarget(adapters);
            string execMode = ClassifyExecutionMode(recGpu);

            EstimateIntelGpuResources(adapters, out int b70Cards, out double estVram);
            double vramGiB = vramGiBOverride ?? estVram;
            double hostRamGiB = hostRamGiBOverride ?? EstimateTotalHostRamGiB();

            var engines = InspectInstalledEngines(installRoot);
            var preferredEngine = engines.FirstOrDefault(e => e.Valid);

            var dirs = (modelDirs ?? Array.Empty<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var importedAll = new List<LocalImportedModel>();
            var seenPrimaryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs) {
                var scan = LocalModelScanner.ScanLocalModelDirectory(dir);
                foreach (var m in scan.Models) {
                    if (seenPrimaryPaths.Add(m.PrimaryPath))
                        importedAll.Add(m);
                }
            }

            var catalogItems = new List<CatalogModelReadinessItem>();
            foreach (var preset in Catalog.Choices) {
                var fit = preset.CheckHardwareFit(b70Cards, vramGiB, hostRamGiB);
                ModelBundleReadiness bestReadiness = null;

                // Check direct modelDirs AND any directory where LocalModelScanner matched this preset!
                var candidateDirs = new List<string>(dirs);
                foreach (var im in importedAll.Where(x => string.Equals(x.MatchedPresetId, preset.Id, StringComparison.OrdinalIgnoreCase))) {
                    if (!candidateDirs.Contains(im.Directory, StringComparer.OrdinalIgnoreCase))
                        candidateDirs.Add(im.Directory);
                }

                foreach (string dir in candidateDirs) {
                    var r = ModelBundleFetcher.InspectBundleReadiness(preset, dir);
                    if (bestReadiness == null ||
                        (r.IsOmni4TowerReady && !bestReadiness.IsOmni4TowerReady) ||
                        (r.IsPrimaryReady && !bestReadiness.IsPrimaryReady) ||
                        (r.IsPrimaryReady == bestReadiness.IsPrimaryReady && r.MissingRequiredFiles.Length < bestReadiness.MissingRequiredFiles.Length)) {
                        bestReadiness = r;
                    }
                }

                var matchedImported = importedAll.FirstOrDefault(x =>
                    string.Equals(x.MatchedPresetId, preset.Id, StringComparison.OrdinalIgnoreCase) && x.ShardsComplete);

                bool isPrimaryReady = (bestReadiness != null && bestReadiness.IsPrimaryReady) ||
                    (matchedImported != null && matchedImported.ShardsComplete && !preset.SupportsOmni);
                string primaryPath = bestReadiness?.PrimaryModelPath ?? matchedImported?.PrimaryPath;
                string drafterPath = bestReadiness?.DrafterPath ?? matchedImported?.DrafterPath;
                string visionPath = bestReadiness?.VisionPath ?? matchedImported?.VisionPath;
                string audioPath = bestReadiness?.AudioPath ?? matchedImported?.AudioPath;
                string[] ttsPaths = (bestReadiness?.TtsPaths != null && bestReadiness.TtsPaths.Length > 0)
                    ? bestReadiness.TtsPaths
                    : (matchedImported?.TtsPaths ?? Array.Empty<string>());
                string tok2wavDir = bestReadiness?.Token2WavDirectory ?? matchedImported?.Token2WavDirectory;
                bool isOmniReady = (bestReadiness != null && bestReadiness.IsOmni4TowerReady) ||
                    (matchedImported != null && matchedImported.IsOmni4TowerReady);

                catalogItems.Add(new CatalogModelReadinessItem {
                    PresetId = preset.Id,
                    Name = preset.Name,
                    Tier = preset.Tier,
                    Arch = preset.Arch,
                    Quant = preset.Quant,
                    RecommendedKv = preset.RecommendedKv,
                    RecommendedContext = preset.RecommendedContext,
                    RecommendedHostCacheMiB = preset.RecommendedHostCacheMiB,
                    RecommendedInkSnapMaxMiB = preset.RecommendedInkSnapMaxMiB,
                    SupportsDFlash = preset.SupportsDFlash,
                    SupportsOmni = preset.SupportsOmni,
                    SupportsVision = preset.SupportsVision,
                    SupportsTools = preset.SupportsTools,
                    HardwareFit = fit,
                    IsPrimaryReady = isPrimaryReady,
                    HasDrafter = !string.IsNullOrEmpty(drafterPath),
                    HasVision = !string.IsNullOrEmpty(visionPath),
                    IsOmni4TowerReady = isOmniReady,
                    PrimaryModelPath = primaryPath,
                    DrafterPath = drafterPath,
                    VisionPath = visionPath,
                    AudioPath = audioPath,
                    TtsPaths = ttsPaths,
                    Token2WavDirectory = tok2wavDir,
                    MissingRequiredFiles = bestReadiness?.MissingRequiredFiles ??
                        (isPrimaryReady ? Array.Empty<string>() : preset.BundleFiles.Where(f => f.Required).Select(f => f.RelativeLocalPath).ToArray()),
                    MissingOptionalFiles = bestReadiness?.MissingOptionalFiles ?? Array.Empty<string>()
                });
            }

            int safePort = (localPort >= 1 && localPort <= 65535) ? localPort : 8001;
            string effectiveModel = !string.IsNullOrWhiteSpace(activeModelId)
                ? activeModelId.Trim()
                : (catalogItems.FirstOrDefault(m => m.IsPrimaryReady)?.PresetId ?? "qwen4-35b-a3b");
            try { effectiveModel = CodingAgentConfigGenerator.ValidateModelId(effectiveModel); }
            catch (ArgumentException) { effectiveModel = "local"; }

            var agentConfigs = CodingAgentConfigGenerator.GenerateAll(safePort, effectiveModel);

            var nextActions = new List<string>();
            if (execMode == "driver_missing_or_error" && recGpu != null) {
                nextActions.Add(recGpu.DriverRemediation ?? ("Install the Intel Arc Pro Graphics Driver for Windows for PCI " + recGpu.VendorId + ":" + recGpu.DeviceId + "."));
            } else if (execMode == "remote_fleet_fallback") {
                nextActions.Add("No local Intel Arc GPU detected; connect Arcane Desktop to a remote 1x-6x B70 peer via ninja-p2p or Arcane Server URL.");
            } else if (preferredEngine == null) {
                nextActions.Add("Install the verified Windows 11 portable Arcane Engine ZIP for " + (recGpu?.Arch ?? "bmg_g31") + " via WindowsEngineInstaller.");
            }
            if (catalogItems.All(m => !m.IsPrimaryReady) && importedAll.Count == 0) {
                nextActions.Add("Download a flagship bundle via ModelBundleFetcher or point LocalModelScanner at an existing local GGUF folder.");
            }
            if (nextActions.Count == 0) {
                nextActions.Add("System ready: launch '" + effectiveModel + "' and connect Claude Code, Codex CLI, OpenCode, or Cursor to http://127.0.0.1:" + safePort + ".");
            }

            return new SystemReadinessSnapshot {
                EvaluatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ExecutionMode = execMode,
                RecommendedGpu = recGpu,
                Adapters = adapters,
                GpuDiagnostic = gpuProbe?.Diagnostic,
                EstimatedB70Cards = b70Cards,
                EstimatedVramGiB = vramGiB,
                EstimatedHostRamGiB = hostRamGiB,
                Engines = engines,
                PreferredEngine = preferredEngine,
                CatalogModels = catalogItems.ToArray(),
                ImportedLocalModels = importedAll.ToArray(),
                LocalPort = safePort,
                ActiveModelId = effectiveModel,
                CodingAgentConfigs = agentConfigs,
                NextActions = nextActions.ToArray()
            };
        }

        internal static VerifiedLaunchPlan BuildVerifiedLaunchPlan(
            string modelId,
            string installRoot,
            IEnumerable<string> modelDirs,
            string pythonExecutable = "python",
            int port = 8001,
            int? contextLength = null,
            int card = 0,
            string kvDtype = null,
            bool isolatedMode = true,
            bool preferDrafter = true,
            bool enableOmniIfReady = true,
            ArcGpuProbeResult gpuProbeOverride = null)
        {
            var plan = new VerifiedLaunchPlan { PresetId = modelId ?? "" };
            var preset = Catalog.FindById(modelId);
            if (preset == null) {
                plan.Error = "Unknown Arcane catalog model ID: '" + (modelId ?? "") + "'.";
                return plan;
            }

            var snapshot = ProbeSystem(
                installRoot: installRoot,
                modelDirs: modelDirs,
                localPort: port,
                activeModelId: preset.Id,
                gpuProbeOverride: gpuProbeOverride);

            if (snapshot.ExecutionMode == "driver_missing_or_error" && snapshot.RecommendedGpu != null) {
                plan.Error = snapshot.RecommendedGpu.DriverRemediation ??
                    "Intel Arc GPU driver is missing or in an error state; install Intel Arc Pro Graphics Driver for Windows.";
                return plan;
            }

            var engine = snapshot.PreferredEngine;
            if (engine == null || !engine.Valid) {
                string detail = snapshot.Engines.Length > 0 && !string.IsNullOrEmpty(snapshot.Engines[0].Error)
                    ? " (" + snapshot.Engines[0].Error + ")"
                    : "";
                plan.Error = "No valid installed Arcane Windows engine found under '" + (installRoot ?? "") +
                    "'. Install a verified arcane-v2.11-universal portable ZIP first" + detail + ".";
                return plan;
            }
            if (string.IsNullOrEmpty(engine.UniversalServerScript) || !File.Exists(engine.UniversalServerScript)) {
                plan.Error = "Installed engine bundle '" + engine.ReleaseTag + "' is missing serve/universal_server.py.";
                return plan;
            }

            var modelItem = snapshot.CatalogModels.FirstOrDefault(m =>
                string.Equals(m.PresetId, preset.Id, StringComparison.OrdinalIgnoreCase));
            if (modelItem == null || !modelItem.IsPrimaryReady || string.IsNullOrEmpty(modelItem.PrimaryModelPath)) {
                string missing = (modelItem != null && modelItem.MissingRequiredFiles.Length > 0)
                    ? string.Join(", ", modelItem.MissingRequiredFiles)
                    : preset.FileName;
                plan.Error = "Model bundle '" + preset.Name + "' is incomplete or not installed. Missing required file(s): " + missing + ".";
                return plan;
            }

            bool omniActive = false;
            if (preset.SupportsOmni && enableOmniIfReady) {
                if (!modelItem.IsOmni4TowerReady) {
                    string missing = modelItem.MissingRequiredFiles.Length > 0
                        ? string.Join(", ", modelItem.MissingRequiredFiles)
                        : "4-tower omni companion files";
                    plan.Error = "MiniCPM-o 5.5 4-tower omni bundle is incomplete. Missing: " + missing + ".";
                    return plan;
                }
                omniActive = true;
            }

            int effectiveCtx = contextLength ?? preset.RecommendedContext;
            string effectiveKv = omniActive
                ? "f16"
                : (string.IsNullOrWhiteSpace(kvDtype) ? preset.RecommendedKv : kvDtype.Trim());

            ProcessStartInfo psi;
            try {
                psi = WindowsEngineRuntime.BuildUniversalServerLaunch(
                    pythonExecutable: pythonExecutable,
                    universalServerPy: engine.UniversalServerScript,
                    engineExe: engine.EngineExecutable,
                    modelPath: modelItem.PrimaryModelPath,
                    port: port,
                    contextLength: effectiveCtx,
                    card: card,
                    kvDtype: effectiveKv,
                    preset: preset,
                    isolatedMode: isolatedMode,
                    validatePaths: true);
            } catch (Exception ex) {
                plan.Error = "Failed to build verified launch plan: " + ex.Message;
                return plan;
            }

            var extraArgs = new List<string>();
            if (preferDrafter && modelItem.HasDrafter) {
                if (Directory.Exists(modelItem.DrafterPath)) {
                    extraArgs.Add("--dflash");
                    extraArgs.Add(QuoteArg(modelItem.DrafterPath));
                } else if (File.Exists(modelItem.DrafterPath)) {
                    extraArgs.Add("--draft");
                    extraArgs.Add(QuoteArg(modelItem.DrafterPath));
                }
            }
            if (omniActive) {
                extraArgs.Add("--omni");
                if (!string.IsNullOrEmpty(modelItem.VisionPath)) {
                    extraArgs.Add("--vision");
                    extraArgs.Add(QuoteArg(modelItem.VisionPath));
                }
            } else if (modelItem.HasVision && File.Exists(modelItem.VisionPath)) {
                extraArgs.Add("--vision");
                extraArgs.Add(QuoteArg(modelItem.VisionPath));
            }

            if (extraArgs.Count > 0)
                psi.Arguments = psi.Arguments + " " + string.Join(" ", extraArgs);

            var recEnv = preset.RecommendedServerEnv();
            plan.Success = true;
            plan.ModelPath = modelItem.PrimaryModelPath;
            plan.DrafterPath = modelItem.DrafterPath;
            plan.VisionPath = modelItem.VisionPath;
            plan.AudioPath = modelItem.AudioPath;
            plan.TtsPaths = modelItem.TtsPaths;
            plan.Token2WavDirectory = modelItem.Token2WavDirectory;
            plan.EngineExecutable = engine.EngineExecutable;
            plan.UniversalServerScript = engine.UniversalServerScript;
            plan.OneApiLayout = engine.OneApiLayout;
            plan.EffectiveHostCacheMiB = preset.RecommendedHostCacheMiB;
            plan.EffectiveInkSnapMaxMiB = preset.RecommendedInkSnapMaxMiB;
            plan.EffectiveKv = effectiveKv;
            plan.OmniMode = omniActive;
            plan.ExtraArguments = extraArgs.ToArray();
            plan.RecommendedEnv = recEnv;
            plan.StartInfo = psi;
            return plan;
        }
    }
}
