using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Windows physical RAM + virtual memory commit-limit snapshot (from Win32 GlobalMemoryStatusEx).
    internal sealed class WindowsMemoryCommitSnapshot
    {
        internal double TotalPhysicalGiB { get; set; }
        internal double AvailablePhysicalGiB { get; set; }
        internal double CommitLimitGiB { get; set; }     // ullTotalPageFile (Physical RAM + Pagefile)
        internal double CommitAvailableGiB { get; set; } // ullAvailPageFile (remaining commit charge headroom)
        internal bool Measured { get; set; }

        internal double EstimatedPagefileGiB => Math.Max(0.0, CommitLimitGiB - TotalPhysicalGiB);
        internal double CommittedGiB => Math.Max(0.0, CommitLimitGiB - CommitAvailableGiB);
    }

    // Preflight guardrail for Windows 11 WDDM commit charge / pagefile sizing,
    // especially on 16 GB RAM hosts paired with a 32 GB VRAM Intel Arc Pro B70.
    internal sealed class WddmCommitGuardrailResult
    {
        internal string Severity { get; set; } // "ok" | "warning" | "critical"
        internal bool IsLowRamWithLargeVram { get; set; }
        internal double TotalPhysicalGiB { get; set; }
        internal double TotalVramGiB { get; set; }
        internal double CommitLimitGiB { get; set; }
        internal double CommitAvailableGiB { get; set; }
        internal double EstimatedPagefileGiB { get; set; }
        internal double RequiredCommitMiB { get; set; }
        internal double RequiredCommitGiB { get; set; }
        internal int? SuggestedHostCacheMiB { get; set; }
        internal string Message { get; set; }
        internal string Remediation { get; set; }

        internal object ToPublicJsonObject()
        {
            return new {
                severity = Severity,
                is_low_ram_with_large_vram = IsLowRamWithLargeVram,
                total_physical_gib = Math.Round(TotalPhysicalGiB, 1),
                total_vram_gib = Math.Round(TotalVramGiB, 1),
                commit_limit_gib = Math.Round(CommitLimitGiB, 1),
                commit_available_gib = Math.Round(CommitAvailableGiB, 1),
                estimated_pagefile_gib = Math.Round(EstimatedPagefileGiB, 1),
                required_commit_mb = RequiredCommitMiB,
                required_commit_gib = Math.Round(RequiredCommitGiB, 1),
                suggested_host_cache_mb = SuggestedHostCacheMiB,
                message = Message,
                remediation = Remediation
            };
        }
    }
    internal sealed class InstalledEngineBundleStatus
    {
        internal string BundleDirectory { get; set; }
        internal string BinDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string TokenizerExecutable { get; set; }
        internal string UniversalServerScript { get; set; }
        internal string ReleaseTag { get; set; }
        internal string AotTarget { get; set; }
        internal string ManifestGpuTarget { get; set; }
        internal string ManifestGpuTargetName { get; set; }
        internal string NormalizedTarget { get; set; } // "bmg_g31" | "bmg_g21" | "xelpg" | "spir64" | null
        internal bool HasTargetDisagreement { get; set; }
        internal string LayoutKind { get; set; } // "verified_bundle" | "unverified_legacy" | "incomplete_bundle" | "invalid"
        internal string OneApiLayout { get; set; }
        internal bool Valid { get; set; }
        internal bool ManifestVerified { get; set; }
        internal int StagedDllCount { get; set; }
        internal string[] MissingDlls { get; set; } = Array.Empty<string>();
        internal string[] MissingServerModules { get; set; } = Array.Empty<string>();
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string Error { get; set; }
    }

    internal sealed class ReadinessDiscoveryContext
    {
        internal string PrimaryInstallRoot { get; set; }
        internal string[] EngineBundleDirs { get; set; } = Array.Empty<string>();
        internal string[] ModelDirs { get; set; } = Array.Empty<string>();
        internal bool EngineContextEvaluated { get; set; }
        internal bool ModelContextEvaluated { get; set; }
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
        internal bool SupportsLora { get; set; }
        internal CatalogHardwareFit HardwareFit { get; set; }
        internal WddmCommitGuardrailResult WddmCommitGuardrail { get; set; }
        internal bool IsPrimaryReady { get; set; }
        internal bool HasDrafter { get; set; }
        internal bool HasLora { get; set; }
        internal bool HasVision { get; set; }
        internal bool IsOmni4TowerReady { get; set; }
        internal bool IsCanonicalArtifactMatch { get; set; }
        internal bool HasVerifiedCanonicalDigest { get; set; }
        internal string SelectedVariant { get; set; }
        internal string PrimaryModelPath { get; set; }
        internal string DrafterPath { get; set; }
        internal string[] LoraPaths { get; set; } = Array.Empty<string>();
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal string[] MissingRequiredFiles { get; set; } = Array.Empty<string>();
        internal string[] MissingOptionalFiles { get; set; } = Array.Empty<string>();
    }

    internal sealed class ReadinessDiagnosticItem
    {
        internal string Source { get; set; } // "doctor" | "fit"
        internal string Code { get; set; }
        internal string Severity { get; set; } // "fail" | "warn" | "info"
        internal string Summary { get; set; } = "";
        internal string Remediation { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new {
                source = Source,
                code = Code,
                severity = Severity,
                summary = Summary,
                remediation = Remediation
            };
        }
    }

    internal sealed class ReadinessDiagnosticsSummary
    {
        internal string Status { get; set; } = "not_evaluated"; // "ready" | "ready_with_warnings" | "blocked" | "not_evaluated"
        internal bool IsBlocked { get; set; }
        internal bool HasWarnings { get; set; }
        internal string DoctorEvaluationState { get; set; } = "not_evaluated"; // "evaluated" | "not_evaluated" | "error"
        internal string DoctorError { get; set; }
        internal DoctorReportV2 DoctorReport { get; set; }
        internal DoctorCheckV2[] DoctorChecks { get; set; } = Array.Empty<DoctorCheckV2>();
        internal DoctorFindingsSummary DoctorFindings { get; set; }
        internal string FitEvaluationState { get; set; } = "not_evaluated"; // "evaluated" | "not_evaluated" | "error"
        internal string FitError { get; set; }
        internal FitCheckResult FitResult { get; set; }
        internal ReadinessDiagnosticItem[] BlockingIssues { get; set; } = Array.Empty<ReadinessDiagnosticItem>();
        internal ReadinessDiagnosticItem[] Warnings { get; set; } = Array.Empty<ReadinessDiagnosticItem>();
        internal string[] Remediations { get; set; } = Array.Empty<string>();

        static object ProjectDoctorCheck(DoctorCheckV2 c)
        {
            if (c == null) return null;
            return new {
                id = c.Id,
                status = c.Status,
                summary = c.Summary,
                remediation = c.Remediation
            };
        }

        internal object ToPublicJsonObject()
        {
            var findings = DoctorFindings;
            return new {
                status = Status,
                is_blocked = IsBlocked,
                has_warnings = HasWarnings,
                doctor = new {
                    evaluation_state = DoctorEvaluationState,
                    error = DoctorError,
                    pass_count = findings != null ? findings.PassCount : 0,
                    warn_count = findings != null ? findings.WarnCount : 0,
                    fail_count = findings != null ? findings.FailCount : 0,
                    skip_count = findings != null ? findings.SkipCount : 0,
                    key_checks = new {
                        win11_b70_driver = ProjectDoctorCheck(findings?.Win11B70Driver),
                        ze_loader_conflict = ProjectDoctorCheck(findings?.ZeLoaderConflict),
                        win11_pcie_aspm_ac = ProjectDoctorCheck(findings?.Win11PcieAspmAc),
                        whea_17_cold_ramp = ProjectDoctorCheck(findings?.Whea17),
                        win11_wddm_commit_budget = ProjectDoctorCheck(findings?.Win11WddmCommitBudget),
                        amd_opencl_pal_subgroup_canary = ProjectDoctorCheck(findings?.AmdOpenClPalSubgroupCanary)
                    },
                    checks = (DoctorChecks ?? Array.Empty<DoctorCheckV2>()).Where(c => c != null).Select(ProjectDoctorCheck).ToArray()
                },
                fit = FitResult == null ? new {
                    evaluation_state = FitEvaluationState,
                    error = FitError,
                    fits = (bool?)null,
                    fit = (string)null,
                    source = (string)null,
                    model = (string)null,
                    gpu_vram_mb = (int?)null,
                    required_vram_mb = (int?)null,
                    required_commit_mb = (int?)null,
                    commit_limit_mb = (int?)null,
                    commit_avail_mb = (int?)null,
                    formula = (string)null,
                    slots = (int?)null,
                    ctx = (int?)null,
                    kv = (string)null,
                    mode = (string)null,
                    advisories = Array.Empty<object>(),
                    warnings = Array.Empty<string>(),
                    remediation = Array.Empty<string>()
                } : new {
                    evaluation_state = FitEvaluationState,
                    error = FitError,
                    fits = (bool?)FitResult.Fits,
                    fit = FitResult.Fit,
                    source = FitResult.Source,
                    model = FitResult.Model,
                    gpu_vram_mb = (int?)FitResult.GpuVramMb,
                    required_vram_mb = (int?)FitResult.RequiredVramMb,
                    required_commit_mb = (int?)FitResult.RequiredCommitMb,
                    commit_limit_mb = FitResult.CommitLimitMb,
                    commit_avail_mb = FitResult.CommitAvailMb,
                    formula = FitResult.Formula,
                    slots = (int?)FitResult.Slots,
                    ctx = (int?)FitResult.Ctx,
                    kv = FitResult.Kv,
                    mode = FitResult.Mode,
                    advisories = (FitResult.Advisories ?? Array.Empty<FitAdvisory>()).Where(a => a != null).Select(a => (object)new {
                        severity = a.Severity,
                        code = a.Code,
                        message = a.Message,
                        remediation = a.Remediation
                    }).ToArray(),
                    warnings = FitResult.Warnings ?? Array.Empty<string>(),
                    remediation = FitResult.Remediation ?? Array.Empty<string>()
                },
                blocking_issues = (BlockingIssues ?? Array.Empty<ReadinessDiagnosticItem>()).Select(i => i.ToPublicJsonObject()).ToArray(),
                warnings = (Warnings ?? Array.Empty<ReadinessDiagnosticItem>()).Select(i => i.ToPublicJsonObject()).ToArray(),
                remediations = Remediations ?? Array.Empty<string>()
            };
        }
    }

    internal interface IDesktopReadinessService
    {
        SystemReadinessSnapshot BuildProductionReadinessSnapshot(
            string configuredEngineExe,
            string installedEngineExe,
            string selectedLocalModelPath,
            IEnumerable<string> libraryRoots,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            FitCheckRequest fitCheckRequest = null,
            DoctorReportV2 doctorReportOverride = null,
            DoctorProbeInputs doctorInputsOverride = null);

        Task<SystemReadinessSnapshot> EvaluateAsync(
            string installRoot = null,
            IEnumerable<string> modelDirs = null,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            IEnumerable<string> extraEngineRoots = null,
            FitCheckRequest fitCheckRequest = null,
            Uri fitServerBaseUri = null,
            string b70Executable = "b70",
            TimeSpan? doctorTimeout = null,
            CancellationToken cancellationToken = default);

        ZeroDupImportPlan BuildZeroDupImportPlan(
            LocalModelCacheScanOptions scanOptions = null,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null);
    }

    // Injectable readiness evaluator wiring IFitCheckerService, IDoctorProbeService,
    // and IZeroDupImportPlanService into Desktop readiness.
    internal sealed class DesktopReadinessService : IDesktopReadinessService
    {
        readonly IFitCheckerService fitChecker;
        readonly IDoctorProbeService doctorProbe;
        readonly IZeroDupImportPlanService zeroDupImportPlan;

        internal DesktopReadinessService()
            : this(new FitCheckerService(), new DoctorProbeService(), new ZeroDupImportPlanService())
        {
        }

        internal DesktopReadinessService(IFitCheckerService fitChecker, IDoctorProbeService doctorProbe)
            : this(fitChecker, doctorProbe, new ZeroDupImportPlanService())
        {
        }

        internal DesktopReadinessService(
            IFitCheckerService fitChecker,
            IDoctorProbeService doctorProbe,
            IZeroDupImportPlanService zeroDupImportPlan)
        {
            this.fitChecker = fitChecker ?? new FitCheckerService();
            this.doctorProbe = doctorProbe ?? new DoctorProbeService();
            this.zeroDupImportPlan = zeroDupImportPlan ?? new ZeroDupImportPlanService();
        }

        public ZeroDupImportPlan BuildZeroDupImportPlan(
            LocalModelCacheScanOptions scanOptions = null,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null)
        {
            return zeroDupImportPlan.BuildImportPlan(scanOptions, catalogV2Document, planOptions);
        }

        public SystemReadinessSnapshot BuildProductionReadinessSnapshot(
            string configuredEngineExe,
            string installedEngineExe,
            string selectedLocalModelPath,
            IEnumerable<string> libraryRoots,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            FitCheckRequest fitCheckRequest = null,
            DoctorReportV2 doctorReportOverride = null,
            DoctorProbeInputs doctorInputsOverride = null)
        {
            return ArcaneOnboardingService.BuildProductionReadinessSnapshot(
                configuredEngineExe: configuredEngineExe,
                installedEngineExe: installedEngineExe,
                selectedLocalModelPath: selectedLocalModelPath,
                libraryRoots: libraryRoots,
                localPort: localPort,
                activeModelId: activeModelId,
                gpuProbeOverride: gpuProbeOverride,
                vramGiBOverride: vramGiBOverride,
                hostRamGiBOverride: hostRamGiBOverride,
                memoryCommitOverride: memoryCommitOverride,
                fitCheckerService: fitChecker,
                doctorProbeService: doctorProbe,
                fitCheckRequest: fitCheckRequest,
                doctorReportOverride: doctorReportOverride,
                doctorInputsOverride: doctorInputsOverride);
        }

        public async Task<SystemReadinessSnapshot> EvaluateAsync(
            string installRoot = null,
            IEnumerable<string> modelDirs = null,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            IEnumerable<string> extraEngineRoots = null,
            FitCheckRequest fitCheckRequest = null,
            Uri fitServerBaseUri = null,
            string b70Executable = "b70",
            TimeSpan? doctorTimeout = null,
            CancellationToken cancellationToken = default)
        {
            var baseSnapshot = ArcaneOnboardingService.ProbeSystem(
                installRoot: installRoot,
                modelDirs: modelDirs,
                localPort: localPort,
                activeModelId: activeModelId,
                gpuProbeOverride: gpuProbeOverride,
                vramGiBOverride: vramGiBOverride,
                hostRamGiBOverride: hostRamGiBOverride,
                memoryCommitOverride: memoryCommitOverride,
                extraEngineRoots: extraEngineRoots);

            var effFitRequest = ArcaneOnboardingService.BuildDefaultFitCheckRequest(
                fitCheckRequest, baseSnapshot.ActiveModelId, baseSnapshot.EstimatedVramGiB, baseSnapshot.MemoryCommit);

            FitCheckResult fitResult = null;
            string fitErr = null;
            string fitState = "not_evaluated";
            if (effFitRequest != null) {
                try {
                    fitResult = await fitChecker.CheckFitWithFallbackAsync(
                        fitServerBaseUri, effFitRequest, baseSnapshot.MemoryCommit, cancellationToken).ConfigureAwait(false);
                    fitState = fitResult != null ? "evaluated" : "not_evaluated";
                } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                    throw;
                } catch (Exception ex) {
                    fitState = "error";
                    fitErr = ex.Message;
                }
            }

            DoctorReportV2 doctorReport = null;
            string doctorErr = null;
            string doctorState = "not_evaluated";
            try {
                doctorReport = await doctorProbe.RunDoctorProbeAsync(
                    b70Executable, doctorTimeout, cancellationToken).ConfigureAwait(false);
                doctorState = doctorReport != null ? "evaluated" : "not_evaluated";
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                doctorState = "error";
                doctorErr = ex.Message;
            }

            ArcaneOnboardingService.ApplyDiagnosticsToSnapshot(
                baseSnapshot, doctorReport, doctorState, doctorErr, fitResult, fitState, fitErr);
            return baseSnapshot;
        }
    }

    internal sealed class SystemReadinessSnapshot
    {
        internal const string SchemaVersion = "arcane.desktop.readiness.v1";

        internal string Schema { get; set; } = SchemaVersion;
        internal string EvaluatedAtUtc { get; set; }
        internal string ExecutionMode { get; set; } // "local_bmg_gpu" | "local_xe1_gpu" | "experimental_igpu" | "driver_missing_or_error" | "remote_fleet_fallback"
        internal string ReadinessStatus { get; set; } = "ready"; // "ready" | "ready_with_warnings" | "blocked"
        internal ReadinessDiagnosticsSummary Diagnostics { get; set; }
        internal ArcGpuClassification RecommendedGpu { get; set; }
        internal ArcGpuClassification[] Adapters { get; set; } = Array.Empty<ArcGpuClassification>();
        internal string GpuDiagnostic { get; set; }
        internal int EstimatedB70Cards { get; set; }
        internal double EstimatedVramGiB { get; set; }
        internal double EstimatedHostRamGiB { get; set; }
        internal WindowsMemoryCommitSnapshot MemoryCommit { get; set; }
        internal WddmCommitGuardrailResult WddmCommitGuardrail { get; set; }
        internal InstalledEngineBundleStatus[] Engines { get; set; } = Array.Empty<InstalledEngineBundleStatus>();
        internal InstalledEngineBundleStatus PreferredEngine { get; set; }
        internal string EngineEvaluationState { get; set; } = "evaluated"; // "evaluated" | "not_evaluated"
        internal string EngineCompatibilityError { get; set; }
        internal bool HasValidEngine => PreferredEngine != null && PreferredEngine.Valid;
        internal CatalogModelReadinessItem[] CatalogModels { get; set; } = Array.Empty<CatalogModelReadinessItem>();
        internal LocalImportedModel[] ImportedLocalModels { get; set; } = Array.Empty<LocalImportedModel>();
        internal ZeroDupImportPlan ZeroDupImportPlan { get; set; }
        internal string ModelEvaluationState { get; set; } = "evaluated"; // "evaluated" | "not_evaluated"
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
                readiness_status = ReadinessStatus,
                diagnostics = Diagnostics?.ToPublicJsonObject(),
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
                    non_ready_adapters = Adapters
                        .Where(a => a != null && a.Supported && a.DriverNeedsInstall)
                        .OrderBy(a => a.DeviceId ?? "", StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.RawInput ?? "", StringComparer.OrdinalIgnoreCase)
                        .Select(a => new {
                            vendor_id = a.VendorId,
                            device_id = a.DeviceId,
                            arch = a.Arch,
                            pnp_status = a.PnpStatus,
                            config_manager_error_code = a.ConfigManagerErrorCode,
                            is_basic_display_adapter = a.IsBasicDisplayAdapter,
                            driver_remediation = a.DriverRemediation
                        }).ToArray(),
                    diagnostic = GpuDiagnostic
                },
                engine = new {
                    ready = HasValidEngine,
                    evaluation_state = EngineEvaluationState,
                    compatibility_error = EngineCompatibilityError,
                    installed_count = Engines.Length,
                    preferred = PreferredEngine == null ? null : new {
                        valid = PreferredEngine.Valid,
                        manifest_verified = PreferredEngine.ManifestVerified,
                        layout_kind = PreferredEngine.LayoutKind,
                        release_tag = PreferredEngine.ReleaseTag,
                        aot_target = PreferredEngine.AotTarget,
                        manifest_gpu_target = PreferredEngine.ManifestGpuTarget,
                        manifest_gpu_target_name = PreferredEngine.ManifestGpuTargetName,
                        normalized_target = PreferredEngine.NormalizedTarget,
                        has_target_disagreement = PreferredEngine.HasTargetDisagreement,
                        oneapi_layout = PreferredEngine.OneApiLayout,
                        staged_dll_count = PreferredEngine.StagedDllCount,
                        missing_dlls = PreferredEngine.MissingDlls,
                        missing_server_modules = PreferredEngine.MissingServerModules,
                        warnings = PreferredEngine.Warnings,
                        has_universal_server = !string.IsNullOrEmpty(PreferredEngine.UniversalServerScript),
                        error = PreferredEngine.Error
                    }
                },
                models = new {
                    evaluation_state = ModelEvaluationState,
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
                        supports_lora = m.SupportsLora,
                        is_primary_ready = m.IsPrimaryReady,
                        has_drafter = m.HasDrafter,
                        has_lora = m.HasLora,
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
                        },
                        wddm_guardrail = m.WddmCommitGuardrail?.ToPublicJsonObject()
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
                        has_lora = im.HasLora,
                        has_vision = im.HasVision,
                        is_omni_4tower_ready = im.IsOmni4TowerReady
                    }).ToArray()
                },
                memory = MemoryCommit == null ? null : new {
                    total_physical_gib = Math.Round(MemoryCommit.TotalPhysicalGiB, 1),
                    available_physical_gib = Math.Round(MemoryCommit.AvailablePhysicalGiB, 1),
                    commit_limit_gib = Math.Round(MemoryCommit.CommitLimitGiB, 1),
                    commit_available_gib = Math.Round(MemoryCommit.CommitAvailableGiB, 1),
                    estimated_pagefile_gib = Math.Round(MemoryCommit.EstimatedPagefileGiB, 1),
                    committed_gib = Math.Round(MemoryCommit.CommittedGiB, 1),
                    measured = MemoryCommit.Measured,
                    wddm_guardrail = WddmCommitGuardrail?.ToPublicJsonObject()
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
                zero_dup_import_plan = ZeroDupImportPlan?.ToPublicJsonObject(),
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
        internal string[] LoraSpecs { get; set; } = Array.Empty<string>();
        internal string VisionPath { get; set; }
        internal string AudioPath { get; set; }
        internal string[] TtsPaths { get; set; } = Array.Empty<string>();
        internal string Token2WavDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string UniversalServerScript { get; set; }
        internal string OneApiLayout { get; set; }
        internal int[] SelectedCards { get; set; } = Array.Empty<int>();
        internal string Topology { get; set; } = "";
        internal string QualificationStatus { get; set; } = "estimate"; // "verified_receipt" | "estimate"
        internal string ActualVariant { get; set; } = "";
        internal long ActualModelBytes { get; set; }
        internal string VariantNote { get; set; } = "";
        internal int EffectiveHostCacheMiB { get; set; }
        internal int EffectiveInkSnapMaxMiB { get; set; }
        internal string EffectiveKv { get; set; }
        internal bool OmniMode { get; set; }
        internal WddmCommitGuardrailResult WddmCommitGuardrail { get; set; }
        internal string WddmCommitWarning { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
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
        internal const double LowHostRamThresholdGiB = 18.0; // Captures 16 GB DIMMs reporting ~15.6-16.0 GiB after firmware/iGPU reserve.
        internal const double LargeVramThresholdGiB = 24.0;  // 32 GB Arc Pro B70 / large discrete GPUs.
        internal const double RecommendedMinPagefileGiB = 24.0;
        internal const double RecommendedCommitLimitGiB = 48.0;
        internal const double BaselineOsCommitReserveGiB = 4.0;
        internal const double BaselineLargeGgufCommitGiB = 24.0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        internal static WindowsMemoryCommitSnapshot QueryWindowsMemoryCommit()
        {
            try {
                var status = new MEMORYSTATUSEX();
                status.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0) {
                    const double GiB = 1024.0 * 1024.0 * 1024.0;
                    return new WindowsMemoryCommitSnapshot {
                        TotalPhysicalGiB = status.ullTotalPhys / GiB,
                        AvailablePhysicalGiB = status.ullAvailPhys / GiB,
                        CommitLimitGiB = status.ullTotalPageFile / GiB,
                        CommitAvailableGiB = status.ullAvailPageFile / GiB,
                        Measured = true
                    };
                }
            } catch { }
            return new WindowsMemoryCommitSnapshot {
                TotalPhysicalGiB = EstimateTotalHostRamGiB(),
                Measured = false
            };
        }

        internal const double MaxSafeCommitInputMiB = int.MaxValue;

        // Exact calibrated Dell T2 R6 Win11 WDDM commit charge formula (MiB).
        internal static double ComputeDellT2RequiredCommitMiB(
            double vramMb,
            double vmmReservedVaMb = 0.0,
            double hpcBudgetMb = 0.0)
        {
            if (double.IsNaN(vramMb) || double.IsInfinity(vramMb) || vramMb < 0.0 || vramMb > MaxSafeCommitInputMiB)
                throw new ArgumentOutOfRangeException(nameof(vramMb), "vramMb must be a finite number in [0, int.MaxValue].");
            if (double.IsNaN(vmmReservedVaMb) || double.IsInfinity(vmmReservedVaMb) || vmmReservedVaMb < 0.0 || vmmReservedVaMb > MaxSafeCommitInputMiB)
                throw new ArgumentOutOfRangeException(nameof(vmmReservedVaMb), "vmmReservedVaMb must be a finite number in [0, int.MaxValue].");
            if (double.IsNaN(hpcBudgetMb) || double.IsInfinity(hpcBudgetMb) || hpcBudgetMb < 0.0 || hpcBudgetMb > MaxSafeCommitInputMiB)
                throw new ArgumentOutOfRangeException(nameof(hpcBudgetMb), "hpcBudgetMb must be a finite number in [0, int.MaxValue].");
            double result = Math.Ceiling(1.011 * (vramMb + vmmReservedVaMb) + hpcBudgetMb + 1000.0);
            if (double.IsNaN(result) || double.IsInfinity(result))
                throw new OverflowException("Required commit charge calculation overflowed to a non-finite value.");
            return result;
        }

        internal static WddmCommitGuardrailResult EvaluateWddmCommitGuardrail(
            WindowsMemoryCommitSnapshot mem,
            double totalVramGiB,
            Catalog preset = null,
            double? hostRamGiBOverride = null,
            double? vmmReservedVaMiB = null,
            double? hpcBudgetMiBOverride = null,
            double? vramMiBOverride = null)
        {
            double totalPhys = hostRamGiBOverride ?? (mem?.TotalPhysicalGiB ?? 32.0);
            double commitLimit = mem?.CommitLimitGiB ?? 0.0;
            double commitAvail = mem?.CommitAvailableGiB ?? 0.0;
            double pagefileGiB = (mem != null && mem.Measured) ? Math.Max(0.0, commitLimit - totalPhys) : 0.0;
            bool measured = mem != null && mem.Measured && commitLimit > 0.0;
            bool lowRamLargeVram = totalPhys > 0.0 && totalPhys <= LowHostRamThresholdGiB && totalVramGiB >= LargeVramThresholdGiB;

            double vramMb;
            double vmmReservedVaMb = Math.Max(0.0, vmmReservedVaMiB ?? 0.0);
            double hpcBudgetMb;
            string workloadLabel = "large GGUF models";
            int? suggestedCacheMiB = null;
            if (preset != null) {
                long modelBytes = preset.Size > 0 ? preset.Size : preset.RequiredBundleBytes;
                vramMb = vramMiBOverride ?? Math.Max(0.0, modelBytes / (1024.0 * 1024.0));
                hpcBudgetMb = hpcBudgetMiBOverride ?? (preset.RecommendedHostCacheMiB + preset.RecommendedInkSnapMaxMiB);
                workloadLabel = preset.Name;
                if (lowRamLargeVram && preset.RecommendedHostCacheMiB > 512)
                    suggestedCacheMiB = 512;
            } else {
                vramMb = vramMiBOverride ?? (totalVramGiB > 0.0 ? totalVramGiB * 1024.0 : BaselineLargeGgufCommitGiB * 1024.0);
                hpcBudgetMb = hpcBudgetMiBOverride ?? 0.0;
                if (lowRamLargeVram)
                    suggestedCacheMiB = 512;
            }

            double requiredCommitMiB = ComputeDellT2RequiredCommitMiB(vramMb, vmmReservedVaMb, hpcBudgetMb);
            double requiredCommitGiB = requiredCommitMiB / 1024.0;

            string remediation =
                "Increase Windows Virtual Memory (pagefile) on a fast NVMe SSD " +
                "(System Properties -> Advanced -> Performance Settings -> Advanced -> Virtual memory -> Custom size: " +
                "Initial 32768 MB / Maximum 65536 MB, targeting >=48 GiB total commit limit, then reboot) or upgrade host RAM to >=32 GiB. " +
                "Close memory-heavy apps before loading large GGUFs, or pick a smaller quant (e.g. Ajax-9B Q4_K_M, Gemma 4 12B Q4_K_M) / lower ARCANE_HOST_CACHE_MB.";

            var result = new WddmCommitGuardrailResult {
                Severity = "ok",
                IsLowRamWithLargeVram = lowRamLargeVram,
                TotalPhysicalGiB = totalPhys,
                TotalVramGiB = totalVramGiB,
                CommitLimitGiB = commitLimit,
                CommitAvailableGiB = commitAvail,
                EstimatedPagefileGiB = pagefileGiB,
                RequiredCommitMiB = requiredCommitMiB,
                RequiredCommitGiB = requiredCommitGiB,
                SuggestedHostCacheMiB = suggestedCacheMiB
            };

            if (measured && (requiredCommitGiB > commitLimit || requiredCommitGiB > commitAvail)) {
                result.Severity = "critical";
                string hostTag = lowRamLargeVram
                    ? string.Format(CultureInfo.InvariantCulture,
                        "16 GB-class RAM ({0:0.0} GiB) + {1:0.0} GiB Arc GPU WDDM commit risk: ", totalPhys, totalVramGiB)
                    : "Windows WDDM commit headroom insufficient: ";
                result.Message = hostTag + string.Format(CultureInfo.InvariantCulture,
                    "{0} needs ~{1:0.0} GiB peak commit charge, exceeding Windows commit limit {2:0.0} GiB / available commit {3:0.0} GiB (est. pagefile {4:0.0} GiB).",
                    workloadLabel, requiredCommitGiB, commitLimit, commitAvail, pagefileGiB);
                result.Remediation = remediation;
                return result;
            }

            if (lowRamLargeVram && (!measured || commitLimit < RecommendedCommitLimitGiB || pagefileGiB < RecommendedMinPagefileGiB)) {
                result.Severity = "warning";
                result.Message = measured
                    ? string.Format(CultureInfo.InvariantCulture,
                        "16 GB-class RAM ({0:0.0} GiB) paired with {1:0.0} GiB VRAM GPU has limited Windows WDDM commit headroom " +
                        "(commit limit {2:0.0} GiB, available {3:0.0} GiB, est. pagefile {4:0.0} GiB; recommended >=48 GiB commit / >=32 GiB pagefile for large GGUFs).",
                        totalPhys, totalVramGiB, commitLimit, commitAvail, pagefileGiB)
                    : string.Format(CultureInfo.InvariantCulture,
                        "16 GB-class RAM ({0:0.0} GiB) paired with {1:0.0} GiB VRAM GPU detected; Windows commit limit could not be verified. " +
                        "Ensure a >=32 GiB pagefile (>=48 GiB commit limit) before loading large GGUFs.",
                        totalPhys, totalVramGiB);
                result.Remediation = remediation;
                return result;
            }

            if (measured && commitAvail > 0.0 && requiredCommitGiB > commitAvail * 0.85) {
                result.Severity = "warning";
                result.Message = string.Format(CultureInfo.InvariantCulture,
                    "{0} (~{1:0.0} GiB estimated commit) uses >85% of currently available Windows commit headroom ({2:0.0} GiB of {3:0.0} GiB limit).",
                    workloadLabel, requiredCommitGiB, commitAvail, commitLimit);
                result.Remediation = remediation;
                return result;
            }

            result.Message = null;
            result.Remediation = null;
            return result;
        }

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

        internal static string NormalizeEngineTarget(string rawTarget)
        {
            if (string.IsNullOrWhiteSpace(rawTarget)) return null;
            string t = rawTarget.Trim().ToLowerInvariant();
            if (t.StartsWith("intel_gpu_", StringComparison.Ordinal))
                t = t.Substring("intel_gpu_".Length);
            switch (t) {
                case "bmg_g31": return "bmg_g31";
                case "bmg_g21": return "bmg_g21";
                case "xelpg":
                case "xe_lpg": return "xelpg";
                case "lnl_m": return "lnl_m";
                case "spir64": return "spir64";
                default: return null;
            }
        }

        internal static string ResolveBundleRootFromExecutable(string engineExecutableOrDir)
        {
            if (string.IsNullOrWhiteSpace(engineExecutableOrDir)) return null;
            try {
                string full = Path.GetFullPath(engineExecutableOrDir.Trim().Trim('"'));
                string dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
                if (string.IsNullOrWhiteSpace(dir)) return null;
                if (string.Equals(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "bin", StringComparison.OrdinalIgnoreCase)) {
                    string parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrWhiteSpace(parent) &&
                        (File.Exists(Path.Combine(parent, "manifest.json")) ||
                         Directory.Exists(Path.Combine(parent, "serve")))) {
                        return parent;
                    }
                }
                return dir;
            } catch {
                return null;
            }
        }

        // Production context factory reused by LocalApi GET /v1/arcane/readiness (issue #24).
        internal static ReadinessDiscoveryContext ResolveProductionReadinessContext(
            string configuredEngineExe,
            string installedEngineExe,
            string selectedLocalModelPath,
            IEnumerable<string> libraryRoots)
        {
            var engineDirs = new List<string>();
            var seenEngines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in new[] { configuredEngineExe, installedEngineExe }) {
                string root = ResolveBundleRootFromExecutable(raw);
                if (!string.IsNullOrWhiteSpace(root) && seenEngines.Add(root))
                    engineDirs.Add(root);
            }

            var modelDirs = new List<string>();
            var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(selectedLocalModelPath)) {
                try {
                    string selDir = Directory.Exists(selectedLocalModelPath)
                        ? Path.GetFullPath(selectedLocalModelPath)
                        : Path.GetDirectoryName(Path.GetFullPath(selectedLocalModelPath));
                    if (!string.IsNullOrWhiteSpace(selDir) && seenModels.Add(selDir))
                        modelDirs.Add(selDir);
                } catch { }
            }
            if (libraryRoots != null) {
                foreach (string raw in libraryRoots) {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    try {
                        string full = Path.GetFullPath(raw);
                        if (seenModels.Add(full))
                            modelDirs.Add(full);
                    } catch { }
                }
            }

            return new ReadinessDiscoveryContext {
                PrimaryInstallRoot = engineDirs.FirstOrDefault(),
                EngineBundleDirs = engineDirs.ToArray(),
                ModelDirs = modelDirs.ToArray(),
                EngineContextEvaluated = engineDirs.Count > 0,
                ModelContextEvaluated = modelDirs.Count > 0
            };
        }

        internal static SystemReadinessSnapshot BuildProductionReadinessSnapshot(
            string configuredEngineExe,
            string installedEngineExe,
            string selectedLocalModelPath,
            IEnumerable<string> libraryRoots,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            IFitCheckerService fitCheckerService = null,
            IDoctorProbeService doctorProbeService = null,
            FitCheckRequest fitCheckRequest = null,
            DoctorReportV2 doctorReportOverride = null,
            DoctorProbeInputs doctorInputsOverride = null)
        {
            var ctx = ResolveProductionReadinessContext(
                configuredEngineExe, installedEngineExe, selectedLocalModelPath, libraryRoots);
            return ProbeSystem(
                installRoot: ctx.PrimaryInstallRoot,
                modelDirs: ctx.ModelContextEvaluated ? ctx.ModelDirs : null,
                localPort: localPort,
                activeModelId: activeModelId,
                gpuProbeOverride: gpuProbeOverride,
                vramGiBOverride: vramGiBOverride,
                hostRamGiBOverride: hostRamGiBOverride,
                memoryCommitOverride: memoryCommitOverride,
                extraEngineRoots: ctx.EngineBundleDirs.Length > 1 ? ctx.EngineBundleDirs.Skip(1) : null,
                fitCheckerService: fitCheckerService,
                doctorProbeService: doctorProbeService,
                fitCheckRequest: fitCheckRequest,
                doctorReportOverride: doctorReportOverride,
                doctorInputsOverride: doctorInputsOverride);
        }

        internal static InstalledEngineBundleStatus SelectCompatibleEngine(
            IEnumerable<InstalledEngineBundleStatus> engines,
            ArcGpuClassification gpu,
            out string compatibilityError)
        {
            compatibilityError = null;
            var all = (engines ?? Array.Empty<InstalledEngineBundleStatus>()).Where(e => e != null).ToArray();
            if (gpu == null || !gpu.Supported) {
                return null;
            }

            string requiredTarget = gpu.Arch == "bmg_g31" ? "bmg_g31"
                : gpu.Arch == "bmg_g21" ? "bmg_g21"
                : gpu.Arch == "xe_lpg" ? "xelpg"
                : gpu.Arch == "xe1" ? "spir64"
                : NormalizeEngineTarget(gpu.SyclTarget);

            var qualified = all.Where(e =>
                e.Valid &&
                e.ManifestVerified &&
                !e.HasTargetDisagreement &&
                !string.IsNullOrEmpty(e.UniversalServerScript) &&
                !string.IsNullOrEmpty(e.NormalizedTarget)).ToArray();

            int MatchRank(InstalledEngineBundleStatus e)
            {
                if (string.Equals(e.NormalizedTarget, requiredTarget, StringComparison.Ordinal))
                    return 2; // Exact target specialization match
                if (requiredTarget == "lnl_m" && string.Equals(e.NormalizedTarget, "xelpg", StringComparison.Ordinal))
                    return 1;
                if (string.Equals(e.NormalizedTarget, "spir64", StringComparison.Ordinal) &&
                    (requiredTarget == "bmg_g31" || requiredTarget == "bmg_g21" || requiredTarget == "xelpg"))
                    return 1; // Qualified portable SPIR64 fallback (never conflated with xelpg or wrong BMG target)
                return 0;
            }

            var match = qualified
                .Select(e => new { Engine = e, Rank = MatchRank(e) })
                .Where(x => x.Rank > 0)
                .OrderByDescending(x => x.Rank)
                .ThenByDescending(x => x.Engine.ReleaseTag ?? "", Comparer<string>.Create(ArcaneReleaseVersion.Compare))
                .ThenBy(x => x.Engine.BundleDirectory ?? "", StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Engine)
                .FirstOrDefault();

            if (match != null) return match;

            if (all.Length > 0) {
                if (all.Any(e => e.HasTargetDisagreement)) {
                    compatibilityError = "Installed engine bundle has conflicting target metadata (manifest vs build provenance) and cannot be verified for '" +
                        (requiredTarget ?? gpu.Arch) + "'. Reinstall the matching verified Windows portable ZIP.";
                } else if (all.Any(e => e.LayoutKind == "unverified_legacy")) {
                    compatibilityError = "Detected legacy standalone engine without manifest.json (unverified for target '" +
                        (requiredTarget ?? gpu.Arch) + "'). Install the verified Windows portable ZIP for '" + (requiredTarget ?? gpu.Arch) + "'.";
                } else if (all.Any(e => e.Valid && e.ManifestVerified && string.IsNullOrEmpty(e.NormalizedTarget))) {
                    compatibilityError = "Installed engine bundle has unknown AOT target metadata and cannot be verified for '" +
                        (requiredTarget ?? gpu.Arch) + "'. Install the matching Windows portable ZIP for '" + (requiredTarget ?? gpu.Arch) + "'.";
                } else {
                    string foundTargets = string.Join(", ", all
                        .Where(e => e.Valid && e.ManifestVerified && !string.IsNullOrEmpty(e.NormalizedTarget))
                        .Select(e => e.NormalizedTarget)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(foundTargets)) {
                        compatibilityError = "Installed engine bundle target(s) [" + foundTargets +
                            "] do not match detected GPU target '" + (requiredTarget ?? gpu.Arch) +
                            "'. Install the Windows portable ZIP for '" + (requiredTarget ?? gpu.Arch) + "'.";
                    }
                }
            }
            return null;
        }

        internal static InstalledEngineBundleStatus[] InspectInstalledEngines(
            string installRoot = null,
            IEnumerable<string> extraRoots = null)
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
                bool hasManifest = File.Exists(manifestPath);
                bool manifestOk = false;
                string releaseTag = Path.GetFileName(fullBundle);
                string manifestErr = null;
                string manifestGpuTarget = null;
                string manifestGpuTargetName = null;
                if (hasManifest) {
                    manifestOk = ArcaneReleaseVersion.VerifyReleaseManifestFile(
                        fullBundle, manifestPath, out string tag, out manifestErr,
                        ArcaneReleaseVersion.RecommendedEngineRelease);
                    if (!string.IsNullOrWhiteSpace(tag)) releaseTag = tag;
                    try {
                        object mObj = Json.Read(File.ReadAllText(manifestPath));
                        manifestGpuTarget = Json.Str(mObj, "gpu_target");
                        manifestGpuTargetName = Json.Str(mObj, "gpu_target_name");
                    } catch { }
                }

                string servePy = Path.Combine(fullBundle, "serve", "universal_server.py");
                if (!File.Exists(servePy)) servePy = null;
                string[] missingServe = hasManifest
                    ? WindowsEngineInstaller.FindMissingOrEmptyServerModules(fullBundle)
                    : Array.Empty<string>();

                var allWarnings = new List<string>(val.Warnings ?? Array.Empty<string>());
                string normTargetName = NormalizeEngineTarget(manifestGpuTargetName);
                string normManifestTarget = NormalizeEngineTarget(manifestGpuTarget);
                string normProvTarget = NormalizeEngineTarget(val.AotTarget);
                bool hasDisagreement = false;

                // Validate agreement between manifest.gpu_target_name, manifest.gpu_target, and binary provenance aot_target.
                // Note: xelpg / xe_lpg intentionally compiles with sycl target spir64.
                if (normTargetName != null && normManifestTarget != null) {
                    bool compatiblePair = string.Equals(normTargetName, normManifestTarget, StringComparison.Ordinal) ||
                        (normTargetName == "xelpg" && normManifestTarget == "spir64");
                    if (!compatiblePair) {
                        hasDisagreement = true;
                        allWarnings.Add("Engine target metadata disagreement: manifest gpu_target_name '" +
                            manifestGpuTargetName + "' conflicts with gpu_target '" + manifestGpuTarget + "'.");
                    }
                }
                if (normProvTarget != null && normManifestTarget != null &&
                    !string.Equals(normProvTarget, normManifestTarget, StringComparison.Ordinal)) {
                    hasDisagreement = true;
                    allWarnings.Add("Engine target metadata disagreement: build provenance aot_target '" +
                        val.AotTarget + "' conflicts with manifest gpu_target '" + manifestGpuTarget + "'.");
                } else if (normProvTarget != null && normTargetName != null &&
                    !string.Equals(normProvTarget, normTargetName, StringComparison.Ordinal) &&
                    !(normTargetName == "xelpg" && normProvTarget == "spir64")) {
                    hasDisagreement = true;
                    allWarnings.Add("Engine target metadata disagreement: build provenance aot_target '" +
                        val.AotTarget + "' conflicts with manifest gpu_target_name '" + manifestGpuTargetName + "'.");
                }

                string normalizedTarget = hasDisagreement
                    ? null
                    : (normTargetName ?? normManifestTarget ?? normProvTarget);

                string layoutKind;
                bool strictlyValid;
                string err = val.Error;

                if (!hasManifest) {
                    if (val.Valid && (val.Warnings == null || val.Warnings.Length == 0)) {
                        layoutKind = "unverified_legacy";
                        strictlyValid = false;
                        if (string.IsNullOrEmpty(err))
                            err = "Legacy standalone engine lacks manifest.json (unverified bundle).";
                    } else {
                        layoutKind = "invalid";
                        strictlyValid = false;
                    }
                } else if (!manifestOk) {
                    layoutKind = "invalid";
                    strictlyValid = false;
                    if (string.IsNullOrEmpty(err)) err = manifestErr;
                } else if (hasDisagreement) {
                    layoutKind = "invalid";
                    strictlyValid = false;
                    if (string.IsNullOrEmpty(err)) err = string.Join("; ", allWarnings);
                } else if (missingServe.Length > 0) {
                    layoutKind = "incomplete_bundle";
                    strictlyValid = false;
                    if (string.IsNullOrEmpty(err)) {
                        err = "Incomplete serve module set (" +
                            (WindowsEngineInstaller.RequiredServerModules.Length - missingServe.Length) + "/" +
                            WindowsEngineInstaller.RequiredServerModules.Length + "): missing " +
                            string.Join(", ", missingServe) + ".";
                    }
                } else if (!val.Valid || (val.Warnings != null && val.Warnings.Length > 0)) {
                    layoutKind = "invalid";
                    strictlyValid = false;
                    if (string.IsNullOrEmpty(err) && val.Warnings != null && val.Warnings.Length > 0)
                        err = string.Join("; ", val.Warnings);
                } else {
                    layoutKind = "verified_bundle";
                    strictlyValid = true;
                }

                results.Add(new InstalledEngineBundleStatus {
                    BundleDirectory = fullBundle,
                    BinDirectory = binDir,
                    EngineExecutable = val.EngineExecutable,
                    TokenizerExecutable = val.TokenizerExecutable,
                    UniversalServerScript = servePy,
                    ReleaseTag = releaseTag,
                    AotTarget = val.AotTarget,
                    ManifestGpuTarget = manifestGpuTarget,
                    ManifestGpuTargetName = manifestGpuTargetName,
                    NormalizedTarget = normalizedTarget,
                    HasTargetDisagreement = hasDisagreement,
                    LayoutKind = layoutKind,
                    OneApiLayout = val.OneApiLayout,
                    Valid = strictlyValid,
                    ManifestVerified = manifestOk,
                    StagedDllCount = val.StagedDlls?.Length ?? 0,
                    MissingDlls = val.MissingDlls ?? Array.Empty<string>(),
                    MissingServerModules = missingServe,
                    Warnings = allWarnings.ToArray(),
                    Error = err
                });
            }

            void ScanRoot(string root)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
                if (File.Exists(Path.Combine(root, "manifest.json")) ||
                    File.Exists(Path.Combine(root, "arcane.exe")) ||
                    Directory.Exists(Path.Combine(root, "bin"))) {
                    InspectBundleDir(root);
                }
                try {
                    foreach (string sub in Directory.GetDirectories(root)) {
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

            ScanRoot(installRoot);
            if (extraRoots != null) {
                foreach (string extra in extraRoots)
                    ScanRoot(extra);
            }

            // Sort: valid + manifestVerified + hasUniversalServer first, then newest semver tag first, then deterministic path.
            return results
                .OrderByDescending(e => e.Valid)
                .ThenByDescending(e => e.ManifestVerified)
                .ThenByDescending(e => !string.IsNullOrEmpty(e.UniversalServerScript))
                .ThenByDescending(e => e.ReleaseTag ?? "", Comparer<string>.Create(ArcaneReleaseVersion.Compare))
                .ThenBy(e => e.BundleDirectory ?? "", StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        internal static FitCheckRequest BuildDefaultFitCheckRequest(
            FitCheckRequest supplied,
            string activeModelId,
            double estimatedVramGiB,
            WindowsMemoryCommitSnapshot memCommit)
        {
            if (supplied != null) {
                var req = new FitCheckRequest {
                    Model = !string.IsNullOrWhiteSpace(supplied.Model) ? supplied.Model : activeModelId,
                    ModelGb = supplied.ModelGb,
                    VramMb = supplied.VramMb,
                    VmmReservedVaMb = supplied.VmmReservedVaMb,
                    HpcBudgetMb = supplied.HpcBudgetMb,
                    Slots = supplied.Slots,
                    Ctx = supplied.Ctx,
                    Kv = supplied.Kv,
                    Mode = supplied.Mode,
                    Quality = supplied.Quality,
                    PleVramMode = supplied.PleVramMode,
                    HostMappedPleMiB = supplied.HostMappedPleMiB,
                    GpuVramMb = supplied.GpuVramMb ?? (estimatedVramGiB > 0.0 ? (double?)(estimatedVramGiB * 1024.0) : null),
                    CommitLimitMb = supplied.CommitLimitMb ?? (memCommit != null && memCommit.Measured ? (double?)(memCommit.CommitLimitGiB * 1024.0) : null),
                    CommitAvailMb = supplied.CommitAvailMb ?? (memCommit != null && memCommit.Measured ? (double?)(memCommit.CommitAvailableGiB * 1024.0) : null),
                    PhysTotalMb = supplied.PhysTotalMb ?? (memCommit != null && memCommit.TotalPhysicalGiB > 0.0 ? (double?)(memCommit.TotalPhysicalGiB * 1024.0) : null),
                    PagefileSystemManaged = supplied.PagefileSystemManaged
                };
                return req;
            }
            var preset = Catalog.FindById(activeModelId);
            if (preset == null) return null;
            return new FitCheckRequest {
                Model = preset.Id,
                Slots = 1,
                Ctx = Math.Max(1, preset.RecommendedContext),
                Kv = string.IsNullOrWhiteSpace(preset.RecommendedKv) ? "q8_0" : preset.RecommendedKv,
                HpcBudgetMb = Math.Max(0, preset.RecommendedHostCacheMiB + preset.RecommendedInkSnapMaxMiB),
                GpuVramMb = estimatedVramGiB > 0.0 ? (double?)(estimatedVramGiB * 1024.0) : null,
                CommitLimitMb = memCommit != null && memCommit.Measured ? (double?)(memCommit.CommitLimitGiB * 1024.0) : null,
                CommitAvailMb = memCommit != null && memCommit.Measured ? (double?)(memCommit.CommitAvailableGiB * 1024.0) : null,
                PhysTotalMb = memCommit != null && memCommit.TotalPhysicalGiB > 0.0 ? (double?)(memCommit.TotalPhysicalGiB * 1024.0) : null
            };
        }

        internal static void ApplyDiagnosticsToSnapshot(
            SystemReadinessSnapshot snapshot,
            DoctorReportV2 doctorReport,
            string doctorEvaluationState,
            string doctorError,
            FitCheckResult fitResult,
            string fitEvaluationState,
            string fitError)
        {
            if (snapshot == null) return;
            var blocking = new List<ReadinessDiagnosticItem>();
            var warnings = new List<ReadinessDiagnosticItem>();
            var remediations = new List<string>();

            void AddRem(string text)
            {
                if (!string.IsNullOrWhiteSpace(text) && !remediations.Contains(text, StringComparer.Ordinal))
                    remediations.Add(text);
            }

            DoctorCheckV2[] doctorChecks = doctorReport?.ChecksV2 ?? Array.Empty<DoctorCheckV2>();
            DoctorFindingsSummary doctorFindings = doctorReport?.ClassifyKeyFindings();
            if (doctorEvaluationState == "error" && !string.IsNullOrWhiteSpace(doctorError)) {
                warnings.Add(new ReadinessDiagnosticItem {
                    Source = "doctor",
                    Code = "DOCTOR_PROBE_ERROR",
                    Severity = "warn",
                    Summary = "Doctor probe unavailable: " + doctorError,
                    Remediation = "Verify the b70 CLI is installed or run diagnostics manually."
                });
                AddRem("Verify the b70 CLI is installed or run diagnostics manually.");
            }
            foreach (var chk in doctorChecks) {
                if (chk == null) continue;
                if (string.Equals(chk.Status, "fail", StringComparison.OrdinalIgnoreCase)) {
                    blocking.Add(new ReadinessDiagnosticItem {
                        Source = "doctor",
                        Code = chk.Id,
                        Severity = "fail",
                        Summary = chk.Summary ?? ("Doctor check '" + chk.Id + "' failed."),
                        Remediation = chk.Remediation ?? ""
                    });
                    AddRem(chk.Remediation);
                } else if (string.Equals(chk.Status, "warn", StringComparison.OrdinalIgnoreCase)) {
                    warnings.Add(new ReadinessDiagnosticItem {
                        Source = "doctor",
                        Code = chk.Id,
                        Severity = "warn",
                        Summary = chk.Summary ?? ("Doctor check '" + chk.Id + "' reported a warning."),
                        Remediation = chk.Remediation ?? ""
                    });
                    AddRem(chk.Remediation);
                }
            }
            if (doctorReport != null && doctorReport.Warnings != null) {
                foreach (string w in doctorReport.Warnings) {
                    if (string.IsNullOrWhiteSpace(w)) continue;
                    if (warnings.Any(x => string.Equals(x.Summary, w, StringComparison.Ordinal))) continue;
                    warnings.Add(new ReadinessDiagnosticItem {
                        Source = "doctor",
                        Code = "DOCTOR_WARNING",
                        Severity = "warn",
                        Summary = w,
                        Remediation = ""
                    });
                }
            }

            if (fitEvaluationState == "error" && !string.IsNullOrWhiteSpace(fitError)) {
                warnings.Add(new ReadinessDiagnosticItem {
                    Source = "fit",
                    Code = "FIT_CHECK_ERROR",
                    Severity = "warn",
                    Summary = "Hardware fit check unavailable: " + fitError,
                    Remediation = "Confirm /v1/fit endpoint or local memory parameters."
                });
                AddRem("Confirm /v1/fit endpoint or local memory parameters.");
            }
            if (fitResult != null) {
                bool addedCriticalFit = false;
                bool addedWarnFit = false;
                if (fitResult.Advisories != null) {
                    foreach (var adv in fitResult.Advisories) {
                        if (adv == null) continue;
                        if (string.Equals(adv.Severity, "critical", StringComparison.OrdinalIgnoreCase)) {
                            blocking.Add(new ReadinessDiagnosticItem {
                                Source = "fit",
                                Code = adv.Code ?? "FIT_CRITICAL",
                                Severity = "fail",
                                Summary = adv.Message ?? "Hardware fit check failed.",
                                Remediation = adv.Remediation ?? ""
                            });
                            AddRem(adv.Remediation);
                            addedCriticalFit = true;
                        } else if (string.Equals(adv.Severity, "warn", StringComparison.OrdinalIgnoreCase)) {
                            warnings.Add(new ReadinessDiagnosticItem {
                                Source = "fit",
                                Code = adv.Code ?? "FIT_WARNING",
                                Severity = "warn",
                                Summary = adv.Message ?? "Hardware fit advisory.",
                                Remediation = adv.Remediation ?? ""
                            });
                            AddRem(adv.Remediation);
                            addedWarnFit = true;
                        }
                    }
                }
                if (!fitResult.Fits && !addedCriticalFit) {
                    string summary = fitResult.Warnings != null && fitResult.Warnings.Length > 0
                        ? string.Join(" ", fitResult.Warnings)
                        : "Model does not fit within detected GPU VRAM / OS commit budget.";
                    string rem = fitResult.Remediation != null && fitResult.Remediation.Length > 0
                        ? string.Join(" ", fitResult.Remediation)
                        : "";
                    blocking.Add(new ReadinessDiagnosticItem {
                        Source = "fit",
                        Code = "FIT_NO_FIT",
                        Severity = "fail",
                        Summary = summary,
                        Remediation = rem
                    });
                    AddRem(rem);
                } else if (fitResult.Fits && string.Equals(fitResult.Fit, "warn", StringComparison.OrdinalIgnoreCase) && !addedWarnFit) {
                    string summary = fitResult.Warnings != null && fitResult.Warnings.Length > 0
                        ? string.Join(" ", fitResult.Warnings)
                        : "Hardware fit check reported warnings.";
                    string rem = fitResult.Remediation != null && fitResult.Remediation.Length > 0
                        ? string.Join(" ", fitResult.Remediation)
                        : "";
                    warnings.Add(new ReadinessDiagnosticItem {
                        Source = "fit",
                        Code = "FIT_WARNING",
                        Severity = "warn",
                        Summary = summary,
                        Remediation = rem
                    });
                    AddRem(rem);
                }
            }

            bool diagBlocked = blocking.Count > 0;
            bool diagWarn = warnings.Count > 0;
            bool anyEvaluated = doctorEvaluationState == "evaluated" || doctorEvaluationState == "error" ||
                fitEvaluationState == "evaluated" || fitEvaluationState == "error";
            string diagStatus = !anyEvaluated ? "not_evaluated"
                : diagBlocked ? "blocked"
                : diagWarn ? "ready_with_warnings"
                : "ready";

            snapshot.Diagnostics = new ReadinessDiagnosticsSummary {
                Status = diagStatus,
                IsBlocked = diagBlocked,
                HasWarnings = diagWarn,
                DoctorEvaluationState = doctorEvaluationState ?? "not_evaluated",
                DoctorError = doctorError,
                DoctorReport = doctorReport,
                DoctorChecks = doctorChecks,
                DoctorFindings = doctorFindings,
                FitEvaluationState = fitEvaluationState ?? "not_evaluated",
                FitError = fitError,
                FitResult = fitResult,
                BlockingIssues = blocking.ToArray(),
                Warnings = warnings.ToArray(),
                Remediations = remediations.ToArray()
            };

            bool baseBlocked = string.Equals(snapshot.ExecutionMode, "driver_missing_or_error", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(snapshot.EngineEvaluationState, "evaluated", StringComparison.OrdinalIgnoreCase) && !snapshot.HasValidEngine) ||
                (snapshot.WddmCommitGuardrail != null && string.Equals(snapshot.WddmCommitGuardrail.Severity, "critical", StringComparison.OrdinalIgnoreCase));
            bool baseWarn = snapshot.WddmCommitGuardrail != null && string.Equals(snapshot.WddmCommitGuardrail.Severity, "warning", StringComparison.OrdinalIgnoreCase);

            snapshot.ReadinessStatus = (diagBlocked || baseBlocked) ? "blocked"
                : (diagWarn || baseWarn) ? "ready_with_warnings"
                : "ready";

            if (blocking.Count > 0 || warnings.Count > 0) {
                var actions = new List<string>(snapshot.NextActions ?? Array.Empty<string>());
                // Drop generic "System ready: ..." line when diagnostics surfaced blockers or warnings.
                if (blocking.Count > 0)
                    actions.RemoveAll(a => a != null && a.StartsWith("System ready:", StringComparison.Ordinal));
                foreach (var b in blocking) {
                    string msg = string.IsNullOrWhiteSpace(b.Remediation) ? b.Summary : (b.Summary + " " + b.Remediation);
                    if (!actions.Contains(msg, StringComparer.Ordinal))
                        actions.Add(msg);
                }
                foreach (var w in warnings) {
                    string msg = string.IsNullOrWhiteSpace(w.Remediation) ? w.Summary : (w.Summary + " " + w.Remediation);
                    if (!actions.Contains(msg, StringComparer.Ordinal))
                        actions.Add(msg);
                }
                snapshot.NextActions = actions.ToArray();
            }
        }

        internal static SystemReadinessSnapshot ProbeSystem(
            string installRoot = null,
            IEnumerable<string> modelDirs = null,
            int localPort = 8001,
            string activeModelId = null,
            ArcGpuProbeResult gpuProbeOverride = null,
            double? vramGiBOverride = null,
            double? hostRamGiBOverride = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            IEnumerable<string> extraEngineRoots = null,
            IFitCheckerService fitCheckerService = null,
            IDoctorProbeService doctorProbeService = null,
            FitCheckRequest fitCheckRequest = null,
            DoctorReportV2 doctorReportOverride = null,
            DoctorProbeInputs doctorInputsOverride = null)
        {
            var gpuProbe = gpuProbeOverride ?? IntelArcGpuClassifier.ProbeLocalGpus();
            var adapters = gpuProbe?.Adapters ?? Array.Empty<ArcGpuClassification>();
            var recGpu = gpuProbe?.Recommended ?? IntelArcGpuClassifier.SelectBestTarget(adapters);
            string execMode = ClassifyExecutionMode(recGpu);

            EstimateIntelGpuResources(adapters, out int b70Cards, out double estVram);
            double vramGiB = vramGiBOverride ?? estVram;
            var memCommit = memoryCommitOverride ?? QueryWindowsMemoryCommit();
            double hostRamGiB = hostRamGiBOverride ?? (memCommit.TotalPhysicalGiB > 0 ? memCommit.TotalPhysicalGiB : EstimateTotalHostRamGiB());

            bool engineCtxEvaluated = !string.IsNullOrWhiteSpace(installRoot) ||
                (extraEngineRoots != null && extraEngineRoots.Any(r => !string.IsNullOrWhiteSpace(r)));
            bool modelCtxEvaluated = modelDirs != null;

            var engines = InspectInstalledEngines(installRoot, extraEngineRoots);
            string engineCompatError = null;
            var preferredEngine = SelectCompatibleEngine(engines, recGpu, out engineCompatError);

            var dirs = (modelDirs ?? Array.Empty<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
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
                ModelBundleReadiness bestCatalog = null;

                // Evaluate each candidate directory independently and deterministically.
                var candidateDirs = new List<string>(dirs);
                foreach (var im in importedAll.Where(x => string.Equals(x.MatchedPresetId, preset.Id, StringComparison.OrdinalIgnoreCase))) {
                    if (!candidateDirs.Contains(im.Directory, StringComparer.OrdinalIgnoreCase))
                        candidateDirs.Add(im.Directory);
                }
                candidateDirs.Sort(StringComparer.OrdinalIgnoreCase);

                foreach (string dir in candidateDirs) {
                    var r = ModelBundleFetcher.InspectBundleReadiness(preset, dir);
                    if (bestCatalog == null ||
                        (r.IsOmni4TowerReady && !bestCatalog.IsOmni4TowerReady) ||
                        (r.IsOmni4TowerReady == bestCatalog.IsOmni4TowerReady && r.IsPrimaryReady && !bestCatalog.IsPrimaryReady) ||
                        (r.IsOmni4TowerReady == bestCatalog.IsOmni4TowerReady && r.IsPrimaryReady == bestCatalog.IsPrimaryReady && r.MissingRequiredFiles.Length < bestCatalog.MissingRequiredFiles.Length)) {
                        bestCatalog = r;
                    }
                }

                // Coherent single-candidate selection (#17): NEVER combine paths/readiness/missing files from different directories.
                bool catalogQualified = bestCatalog != null &&
                    bestCatalog.IsPrimaryReady &&
                    (!preset.SupportsOmni || bestCatalog.IsOmni4TowerReady);

                LocalImportedModel selectedImported = null;
                bool requiresLoraArtifact = preset.BundleFiles != null &&
                    preset.BundleFiles.Any(a => a.Required && string.Equals(a.Role, "lora", StringComparison.OrdinalIgnoreCase));
                if (!catalogQualified) {
                    selectedImported = importedAll
                        .Where(x =>
                            string.Equals(x.MatchedPresetId, preset.Id, StringComparison.OrdinalIgnoreCase) &&
                            x.ShardsComplete &&
                            (!preset.SupportsOmni || x.IsOmni4TowerReady) &&
                            (!requiresLoraArtifact || x.HasLora) &&
                            (string.IsNullOrEmpty(x.Architecture) ||
                             string.Equals(x.Architecture, "unknown", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(x.Architecture, preset.Arch, StringComparison.OrdinalIgnoreCase)))
                        .OrderByDescending(x => x.IsOmni4TowerReady)
                        .ThenBy(x => x.Directory ?? "", StringComparer.OrdinalIgnoreCase)
                        .ThenBy(x => x.PrimaryPath ?? "", StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();
                }

                bool isPrimaryReady;
                bool isOmniReady;
                bool isCanonicalMatch = false;
                string selectedVariant;
                string primaryPath;
                string drafterPath;
                string[] loraPaths;
                string visionPath;
                string audioPath;
                string[] ttsPaths;
                string tok2wavDir;
                string[] missingReq;
                string[] missingOpt;

                if (catalogQualified) {
                    isPrimaryReady = bestCatalog.IsPrimaryReady;
                    isOmniReady = bestCatalog.IsOmni4TowerReady;
                    primaryPath = bestCatalog.PrimaryModelPath;
                    var mainArt = preset.BundleFiles?.FirstOrDefault(f => string.Equals(f.Role, "main", StringComparison.OrdinalIgnoreCase));
                    if (mainArt != null && !string.IsNullOrEmpty(primaryPath)) {
                        string foundName = Path.GetFileName(primaryPath);
                        isCanonicalMatch = string.Equals(foundName, mainArt.FileName, StringComparison.OrdinalIgnoreCase);
                    }
                    selectedVariant = InferModelVariant(preset, primaryPath);
                    drafterPath = bestCatalog.DrafterPath;
                    loraPaths = bestCatalog.LoraPaths ?? Array.Empty<string>();
                    visionPath = bestCatalog.VisionPath;
                    audioPath = bestCatalog.AudioPath;
                    ttsPaths = bestCatalog.TtsPaths ?? Array.Empty<string>();
                    tok2wavDir = bestCatalog.Token2WavDirectory;
                    missingReq = bestCatalog.MissingRequiredFiles ?? Array.Empty<string>();
                    missingOpt = bestCatalog.MissingOptionalFiles ?? Array.Empty<string>();
                } else if (selectedImported != null) {
                    isPrimaryReady = selectedImported.ShardsComplete;
                    isOmniReady = selectedImported.IsOmni4TowerReady;
                    primaryPath = selectedImported.PrimaryPath;
                    selectedVariant = InferModelVariant(preset, primaryPath);
                    drafterPath = selectedImported.DrafterPath;
                    loraPaths = selectedImported.LoraPaths ?? Array.Empty<string>();
                    visionPath = selectedImported.VisionPath;
                    audioPath = selectedImported.AudioPath;
                    ttsPaths = selectedImported.TtsPaths ?? Array.Empty<string>();
                    tok2wavDir = selectedImported.Token2WavDirectory;
                    missingReq = Array.Empty<string>();
                    missingOpt = Array.Empty<string>();
                } else if (bestCatalog != null) {
                    isPrimaryReady = false;
                    isOmniReady = false;
                    primaryPath = bestCatalog.PrimaryModelPath;
                    selectedVariant = InferModelVariant(preset, primaryPath);
                    drafterPath = bestCatalog.DrafterPath;
                    loraPaths = bestCatalog.LoraPaths ?? Array.Empty<string>();
                    visionPath = bestCatalog.VisionPath;
                    audioPath = bestCatalog.AudioPath;
                    ttsPaths = bestCatalog.TtsPaths ?? Array.Empty<string>();
                    tok2wavDir = bestCatalog.Token2WavDirectory;
                    missingReq = bestCatalog.MissingRequiredFiles ?? Array.Empty<string>();
                    missingOpt = bestCatalog.MissingOptionalFiles ?? Array.Empty<string>();
                } else {
                    isPrimaryReady = false;
                    isOmniReady = false;
                    primaryPath = null;
                    selectedVariant = preset.Quant;
                    drafterPath = null;
                    loraPaths = Array.Empty<string>();
                    visionPath = null;
                    audioPath = null;
                    ttsPaths = Array.Empty<string>();
                    tok2wavDir = null;
                    missingReq = preset.BundleFiles.Where(f => f.Required).Select(f => f.RelativeLocalPath).ToArray();
                    missingOpt = Array.Empty<string>();
                }

                var wddmGuardrail = EvaluateWddmCommitGuardrail(memCommit, vramGiB, preset, hostRamGiB);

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
                    SupportsLora = preset.SupportsLora,
                    HardwareFit = fit,
                    WddmCommitGuardrail = wddmGuardrail,
                    IsPrimaryReady = isPrimaryReady,
                    HasDrafter = !string.IsNullOrEmpty(drafterPath),
                    HasLora = loraPaths.Length > 0,
                    HasVision = !string.IsNullOrEmpty(visionPath),
                    IsOmni4TowerReady = isOmniReady,
                    IsCanonicalArtifactMatch = isCanonicalMatch,
                    HasVerifiedCanonicalDigest = false,
                    SelectedVariant = selectedVariant,
                    PrimaryModelPath = primaryPath,
                    DrafterPath = drafterPath,
                    LoraPaths = loraPaths,
                    VisionPath = visionPath,
                    AudioPath = audioPath,
                    TtsPaths = ttsPaths,
                    Token2WavDirectory = tok2wavDir,
                    MissingRequiredFiles = missingReq,
                    MissingOptionalFiles = missingOpt
                });
            }

            int safePort = (localPort >= 1 && localPort <= 65535) ? localPort : 8001;
            string effectiveModel = !string.IsNullOrWhiteSpace(activeModelId)
                ? activeModelId.Trim()
                : (catalogItems.FirstOrDefault(m => m.IsPrimaryReady)?.PresetId ?? "qwen4-35b-a3b");
            try { effectiveModel = CodingAgentConfigGenerator.ValidateModelId(effectiveModel); }
            catch (ArgumentException) { effectiveModel = "local"; }

            var agentConfigs = CodingAgentConfigGenerator.GenerateAll(safePort, effectiveModel);

            var activePreset = Catalog.FindById(activeModelId)
                ?? Catalog.FindById(catalogItems.FirstOrDefault(m => m.IsPrimaryReady)?.PresetId);
            var hostWddmGuardrail = EvaluateWddmCommitGuardrail(memCommit, vramGiB, activePreset, hostRamGiB);

            var nextActions = new List<string>();
            if (execMode == "driver_missing_or_error" && recGpu != null) {
                nextActions.Add(recGpu.DriverRemediation ?? ("Install the Intel Arc Pro Graphics Driver for Windows for PCI " + recGpu.VendorId + ":" + recGpu.DeviceId + "."));
            } else if (execMode == "remote_fleet_fallback") {
                nextActions.Add("No local Intel Arc GPU detected; connect Arcane Desktop to a remote 1x-6x B70 peer via ninja-p2p or Arcane Server URL.");
            } else if (!engineCtxEvaluated) {
                nextActions.Add("Engine install path was not supplied for local readiness evaluation.");
            } else if (preferredEngine == null) {
                nextActions.Add(!string.IsNullOrEmpty(engineCompatError)
                    ? engineCompatError
                    : "Install the verified Windows 11 portable Arcane Engine ZIP for " + (recGpu?.Arch ?? "bmg_g31") + " via WindowsEngineInstaller.");
            }
            // Report warnings for every non-ready supported adapter even when recommended adapter is healthy (#20).
            foreach (var faulty in adapters
                .Where(a => a != null && a.Supported && a.DriverNeedsInstall)
                .OrderByDescending(a => string.Equals(a.Arch, "bmg_g31", StringComparison.OrdinalIgnoreCase))
                .ThenBy(a => a.DeviceId ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.RawInput ?? "", StringComparer.OrdinalIgnoreCase)) {
                string msg = faulty.DriverRemediation ??
                    ("Install the Intel Arc Pro Graphics Driver for Windows for PCI " + faulty.VendorId + ":" + faulty.DeviceId + ".");
                if (!nextActions.Contains(msg, StringComparer.Ordinal))
                    nextActions.Add(msg);
            }
            if (!modelCtxEvaluated && execMode != "remote_fleet_fallback") {
                nextActions.Add("Model library paths were not supplied for local readiness evaluation.");
            } else if (modelCtxEvaluated && catalogItems.All(m => !m.IsPrimaryReady) && importedAll.Count == 0) {
                nextActions.Add("Download a flagship bundle via ModelBundleFetcher or point LocalModelScanner at an existing local GGUF folder.");
            }
            if (hostWddmGuardrail.Severity != "ok" && !string.IsNullOrEmpty(hostWddmGuardrail.Message)) {
                nextActions.Add(hostWddmGuardrail.Message + " " + hostWddmGuardrail.Remediation);
            }
            if (nextActions.Count == 0) {
                nextActions.Add("System ready: launch '" + effectiveModel + "' and connect Claude Code, Codex CLI, OpenCode, or Cursor to http://127.0.0.1:" + safePort + ".");
            }

            var snapshot = new SystemReadinessSnapshot {
                EvaluatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ExecutionMode = execMode,
                ReadinessStatus = (execMode == "driver_missing_or_error" ||
                    (engineCtxEvaluated && preferredEngine == null) ||
                    (hostWddmGuardrail != null && hostWddmGuardrail.Severity == "critical")) ? "blocked"
                    : (hostWddmGuardrail != null && hostWddmGuardrail.Severity == "warning") ? "ready_with_warnings"
                    : "ready",
                RecommendedGpu = recGpu,
                Adapters = adapters,
                GpuDiagnostic = gpuProbe?.Diagnostic,
                EstimatedB70Cards = b70Cards,
                EstimatedVramGiB = vramGiB,
                EstimatedHostRamGiB = hostRamGiB,
                MemoryCommit = memCommit,
                WddmCommitGuardrail = hostWddmGuardrail,
                Engines = engines,
                PreferredEngine = preferredEngine,
                EngineEvaluationState = engineCtxEvaluated ? "evaluated" : "not_evaluated",
                EngineCompatibilityError = engineCompatError,
                CatalogModels = catalogItems.ToArray(),
                ImportedLocalModels = importedAll.ToArray(),
                ModelEvaluationState = modelCtxEvaluated ? "evaluated" : "not_evaluated",
                LocalPort = safePort,
                ActiveModelId = effectiveModel,
                CodingAgentConfigs = agentConfigs,
                NextActions = nextActions.ToArray()
            };

            bool shouldRunDiagnostics = fitCheckerService != null ||
                doctorProbeService != null ||
                fitCheckRequest != null ||
                doctorReportOverride != null ||
                doctorInputsOverride != null;
            if (shouldRunDiagnostics) {
                DoctorReportV2 docReport = doctorReportOverride;
                string docState = docReport != null ? "evaluated" : "not_evaluated";
                string docErr = null;
                if (docReport == null && doctorInputsOverride != null) {
                    var docSvc = doctorProbeService ?? new DoctorProbeService();
                    try {
                        var evaluatedChecks = docSvc.EvaluateLocalChecks(doctorInputsOverride) ?? Array.Empty<DoctorCheckV2>();
                        docReport = new DoctorReportV2 {
                            SchemaVersion = DoctorProbeService.SchemaVersion,
                            Os = doctorInputsOverride.IsWindows ? "windows" : "posix",
                            Gpus = doctorInputsOverride.Gpus ?? Array.Empty<DoctorGpuSummary>(),
                            ChecksV2 = evaluatedChecks
                        };
                        docState = "evaluated";
                    } catch (Exception ex) {
                        docState = "error";
                        docErr = ex.Message;
                    }
                }

                FitCheckResult fitResult = null;
                string fitState = "not_evaluated";
                string fitErr = null;
                var effFitReq = BuildDefaultFitCheckRequest(fitCheckRequest, effectiveModel, vramGiB, memCommit);
                if (effFitReq != null && (fitCheckerService != null || fitCheckRequest != null)) {
                    var fitSvc = fitCheckerService ?? new FitCheckerService();
                    try {
                        fitResult = fitSvc.EvaluateLocal(effFitReq, memCommit);
                        fitState = fitResult != null ? "evaluated" : "not_evaluated";
                    } catch (Exception ex) {
                        fitState = "error";
                        fitErr = ex.Message;
                    }
                }

                ApplyDiagnosticsToSnapshot(snapshot, docReport, docState, docErr, fitResult, fitState, fitErr);
            }

            return snapshot;
        }

        internal static string InferModelVariant(Catalog preset, string primaryModelPath)
        {
            string name = string.IsNullOrEmpty(primaryModelPath) ? "" : Path.GetFileName(primaryModelPath);
            string lower = name.ToLowerInvariant();
            if (preset == null) return string.IsNullOrEmpty(name) ? "unknown" : name;
            if (preset.Id == "gemma-4-26b-a4b") {
                if (lower.Contains("q8_k_xl") || lower.Contains("q8_0")) return "UD-Q8_K_XL";
                if (lower.Contains("ud-q4_k_m")) return "UD-Q4_K_M";
                if (lower.Contains("q4_k_m") || lower.Contains("q4_k") || lower.Contains("iq4")) return "Q4_K_M";
            } else if (preset.Id == "qwen4-35b-a3b") {
                if (lower.Contains("xebit4")) return "XeBit4";
                if (lower.Contains("ud-q4_k_xl")) return "UD-Q4_K_XL";
            } else if (preset.Id == "deepseek-v4.1-flash-1214") {
                if (lower.Contains("ud-q4_k_xl")) return "UD-Q4_K_XL";
                if (lower.Contains("ud-iq2_xxs")) return "UD-IQ2_XXS";
            }
            return preset.Quant ?? "unknown";
        }

        internal static long EstimateActualModelBytes(Catalog preset, string variant, string primaryModelPath)
        {
            if (preset != null) {
                if (preset.Id == "qwen4-35b-a3b" && string.Equals(variant, "UD-Q4_K_XL", StringComparison.OrdinalIgnoreCase))
                    return 36239364384L; // 24,719,106,144 + 11,520,258,240 B (33.751 GiB)
                if (preset.Id == "gemma-4-26b-a4b") {
                    if (string.Equals(variant, "UD-Q8_K_XL", StringComparison.OrdinalIgnoreCase))
                        return Catalog.Gemma26BCanonicalQ8Bytes;
                    if (string.Equals(variant, "UD-Q4_K_M", StringComparison.OrdinalIgnoreCase))
                        return Catalog.Gemma26BPublisherQ4.SizeBytes;
                }
            }
            if (!string.IsNullOrEmpty(primaryModelPath) && File.Exists(primaryModelPath)) {
                try {
                    long actual = new FileInfo(primaryModelPath).Length;
                    if (actual > 0) return actual;
                } catch { }
            }
            return preset != null ? (preset.Size > 0 ? preset.Size : preset.RequiredBundleBytes) : 0L;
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
            ArcGpuProbeResult gpuProbeOverride = null,
            IEnumerable<string> loraSpecs = null,
            bool? preferLora = null,
            WindowsMemoryCommitSnapshot memoryCommitOverride = null,
            bool failOnCriticalWddmCommit = false,
            IEnumerable<int> cards = null,
            double? hostRamGiBOverride = null,
            double? vramGiBOverride = null)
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
                gpuProbeOverride: gpuProbeOverride,
                vramGiBOverride: vramGiBOverride,
                hostRamGiBOverride: hostRamGiBOverride,
                memoryCommitOverride: memoryCommitOverride);

            if (snapshot.ExecutionMode == "driver_missing_or_error" && snapshot.RecommendedGpu != null) {
                plan.Error = snapshot.RecommendedGpu.DriverRemediation ??
                    "Intel Arc GPU driver is missing or in an error state; install Intel Arc Pro Graphics Driver for Windows.";
                return plan;
            }

            var engine = snapshot.PreferredEngine;
            if (engine == null || !engine.Valid) {
                if (!string.IsNullOrEmpty(snapshot.EngineCompatibilityError)) {
                    plan.Error = snapshot.EngineCompatibilityError;
                    return plan;
                }
                string detail = snapshot.Engines.Length > 0 && !string.IsNullOrEmpty(snapshot.Engines[0].Error)
                    ? " (" + snapshot.Engines[0].Error + ")"
                    : "";
                plan.Error = "No valid installed Arcane Windows engine found under '" + (installRoot ?? "") +
                    "'. Install a verified arcane-v2.12-universal (or v2.11+) portable ZIP first" + detail + ".";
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

            var warnings = new List<string>();
            if (modelItem.HardwareFit == null || !modelItem.HardwareFit.Fits) {
                plan.Warnings = warnings.ToArray();
                plan.Error = (modelItem.HardwareFit != null && !string.IsNullOrEmpty(modelItem.HardwareFit.Warning))
                    ? modelItem.HardwareFit.Warning
                    : ("Hardware fit check failed for '" + preset.Name + "'.");
                return plan;
            }

            // Explicit variant detection, multi-card topology planning, and qualification status (#16).
            string actualVariant = InferModelVariant(preset, modelItem.PrimaryModelPath);
            long actualModelBytes = EstimateActualModelBytes(preset, actualVariant, modelItem.PrimaryModelPath);
            plan.ActualVariant = actualVariant;
            plan.ActualModelBytes = actualModelBytes;

            var compatibleAdapters = (snapshot.Adapters ?? Array.Empty<ArcGpuClassification>())
                .Where(a => a != null && a.Supported && !a.DriverNeedsInstall &&
                    snapshot.RecommendedGpu != null &&
                    string.Equals(a.Arch, snapshot.RecommendedGpu.Arch, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            int compatibleCount = compatibleAdapters.Length;
            int maxAllowedCards = Math.Max(1, preset.MaxB70Cards);

            int[] selectedCards;
            if (cards != null) {
                try {
                    WindowsEngineRuntime.FormatCardsArg(cards); // validates 1..8, >=0, no duplicates
                    selectedCards = cards.ToArray();
                } catch (Exception ex) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Invalid --cards selection: " + ex.Message;
                    return plan;
                }
                if (selectedCards.Length > maxAllowedCards) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Model preset '" + preset.Name + "' supports at most " + maxAllowedCards +
                        " card(s), but " + selectedCards.Length + " were requested (--cards " +
                        WindowsEngineRuntime.FormatCardsArg(selectedCards) + ").";
                    return plan;
                }
                if (compatibleCount > 0 && selectedCards.Any(idx => idx >= compatibleCount)) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Requested GPU card index exceeds available compatible " +
                        (snapshot.RecommendedGpu?.Arch ?? "Intel") + " card count (" + compatibleCount + ").";
                    return plan;
                }
            } else {
                if (card < 0) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Card index must be >= 0.";
                    return plan;
                }
                if (compatibleCount > 0 && card >= compatibleCount) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Requested GPU card index " + card + " exceeds available compatible " +
                        (snapshot.RecommendedGpu?.Arch ?? "Intel") + " card count (" + compatibleCount + ").";
                    return plan;
                }

                if (preset.Id == "deepseek-v4.1-flash-1214" && snapshot.EstimatedB70Cards >= 6 && compatibleCount >= 6) {
                    selectedCards = new[] { 0, 1, 2, 3, 4, 5 };
                } else if (preset.Id == "deepseek-v4.1-flash-1214" && snapshot.EstimatedB70Cards >= 2 && compatibleCount >= 2) {
                    int n = Math.Min(Math.Min(snapshot.EstimatedB70Cards, compatibleCount), maxAllowedCards);
                    selectedCards = Enumerable.Range(0, n).ToArray();
                } else if (preset.Id == "gemma-4-26b-a4b" &&
                           string.Equals(actualVariant, "UD-Q8_K_XL", StringComparison.OrdinalIgnoreCase) &&
                           snapshot.EstimatedB70Cards >= 2 && compatibleCount >= 2) {
                    selectedCards = new[] { 0, 1 };
                } else if (preset.Id == "mistral-5-nano-nemochonk-95b" &&
                           snapshot.EstimatedB70Cards >= 2 && compatibleCount >= 2 &&
                           snapshot.EstimatedVramGiB >= preset.FullVramGiB) {
                    int n = Math.Min(Math.Min(snapshot.EstimatedB70Cards, compatibleCount), maxAllowedCards);
                    selectedCards = Enumerable.Range(0, n).ToArray();
                } else {
                    selectedCards = new[] { card };
                }
            }

            int effectiveCtx = contextLength ?? preset.RecommendedContext;
            string topology;
            string qualificationStatus = "estimate";
            string variantNote = "";

            if (preset.Id == "deepseek-v4.1-flash-1214") {
                if (selectedCards.Length == 6 && snapshot.EstimatedVramGiB >= preset.FullVramGiB) {
                    topology = "ep6";
                    qualificationStatus = "verified_receipt";
                    variantNote = "Verified 6x B70 EP6 topology (receipt a5c5f936).";
                } else if (selectedCards.Length == 1) {
                    topology = "hybrid_host_offload";
                    qualificationStatus = "estimate";
                    variantNote = "Estimate only: 1x B70 host-RAM offload; verified receipt a5c5f936 uses 6x B70 EP6.";
                    warnings.Add(variantNote);
                } else {
                    topology = "ep" + selectedCards.Length + "_estimate";
                    qualificationStatus = "estimate";
                    variantNote = "Estimate only: " + selectedCards.Length + "-card DeepSeek topology is not receipt-verified (verified receipt a5c5f936 uses 6x B70 EP6).";
                    warnings.Add(variantNote);
                }
            } else if (preset.Id == "gemma-4-26b-a4b") {
                if (string.Equals(actualVariant, "UD-Q8_K_XL", StringComparison.OrdinalIgnoreCase)) {
                    if (selectedCards.Length >= 2) {
                        topology = "tp2";
                        qualificationStatus = "verified_receipt";
                        variantNote = "Verified 2x B70 TP2 UD-Q8_K_XL topology (receipt 5e49dea0).";
                    } else {
                        if (effectiveCtx > 32768) {
                            plan.Warnings = warnings.ToArray();
                            plan.Error = "Gemma 4 26B-A4B UD-Q8_K_XL on 1x B70 at context " + effectiveCtx +
                                " exceeds verified single-card reserve (receipt 3fc84dced failed at 34K prompt / 65K ctx). Select 2x B70 TP2 (--cards 0,1), use Q4_K_M, or lower context <=32768.";
                            return plan;
                        }
                        topology = "single";
                        qualificationStatus = "estimate";
                        variantNote = "Estimate only: UD-Q8_K_XL is receipt-verified on 2x B70 TP2 (5e49dea0); single-card Q8 failed reserve at 34K/65K (3fc84dced).";
                        warnings.Add(variantNote);
                    }
                } else {
                    topology = selectedCards.Length == 1 ? "single" : ("tp" + selectedCards.Length + "_estimate");
                    qualificationStatus = "estimate";
                    variantNote = "Local Gemma 4 26B-A4B " + actualVariant + " artifact (distinct from canonical pinned UD-Q8_K_XL TP2 receipt 5e49dea0).";
                    warnings.Add(variantNote);
                }
            } else if (preset.Id == "qwen4-35b-a3b") {
                if (string.Equals(actualVariant, "XeBit4", StringComparison.OrdinalIgnoreCase)) {
                    topology = selectedCards.Length == 1 ? "single" : ("tp" + selectedCards.Length + "_estimate");
                    qualificationStatus = selectedCards.Length == 1 ? "verified_receipt" : "estimate";
                    variantNote = "Verified 1x B70 XeBit4 receipt 4ed8b483 (~19 GiB, 472.53 t/s).";
                } else if (string.Equals(actualVariant, "UD-Q4_K_XL", StringComparison.OrdinalIgnoreCase)) {
                    double q4GiB = actualModelBytes / (1024.0 * 1024.0 * 1024.0);
                    double selectedVram = compatibleCount > 0
                        ? (snapshot.EstimatedVramGiB * selectedCards.Length / compatibleCount)
                        : snapshot.EstimatedVramGiB;
                    if (selectedVram < q4GiB && snapshot.EstimatedHostRamGiB + 0.5 < preset.MinHostRamGiB) {
                        plan.Warnings = warnings.ToArray();
                        plan.Error = string.Format(CultureInfo.InvariantCulture,
                            "Qwen4 35B-A3B UD-Q4_K_XL shards total {0:0.00} GiB, exceeding selected GPU VRAM ({1:0.0} GiB) without >= {2} GiB host RAM for offload.",
                            q4GiB, selectedVram, preset.MinHostRamGiB);
                        return plan;
                    }
                    topology = selectedCards.Length >= 2 ? "tp2" : (selectedVram >= q4GiB ? "single" : "hybrid_host_offload");
                    qualificationStatus = "estimate";
                    variantNote = string.Format(CultureInfo.InvariantCulture,
                        "Estimate only: downloaded UD-Q4_K_XL shards total {0:0.000} GiB (different representation from ~19 GiB XeBit4 receipt 4ed8b483); do not inherit XeBit4 fit or 472.53 t/s throughput.",
                        q4GiB);
                    warnings.Add(variantNote);
                } else {
                    topology = selectedCards.Length == 1 ? "single" : ("tp" + selectedCards.Length + "_estimate");
                    qualificationStatus = "estimate";
                }
            } else if (preset.Id == "mistral-5-nano-nemochonk-95b") {
                if (selectedCards.Length >= 2 && snapshot.EstimatedVramGiB >= preset.FullVramGiB) {
                    topology = "ep" + selectedCards.Length;
                    qualificationStatus = "estimate";
                } else {
                    topology = "hybrid_host_offload";
                    qualificationStatus = "estimate";
                }
            } else {
                topology = selectedCards.Length == 1 ? "single" : ("tp" + selectedCards.Length + "_estimate");
                qualificationStatus = "estimate";
            }

            plan.SelectedCards = selectedCards;
            plan.Topology = topology;
            plan.QualificationStatus = qualificationStatus;
            plan.VariantNote = variantNote;

            var wddm = modelItem.WddmCommitGuardrail ?? EvaluateWddmCommitGuardrail(
                snapshot.MemoryCommit, snapshot.EstimatedVramGiB, preset, snapshot.EstimatedHostRamGiB);
            plan.WddmCommitGuardrail = wddm;
            if (wddm != null && wddm.Severity != "ok" && !string.IsNullOrEmpty(wddm.Message)) {
                string combinedWarn = string.IsNullOrEmpty(wddm.Remediation)
                    ? wddm.Message
                    : wddm.Message + " " + wddm.Remediation;
                plan.WddmCommitWarning = combinedWarn;
                warnings.Add(combinedWarn);
                if (failOnCriticalWddmCommit && wddm.Severity == "critical") {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = combinedWarn;
                    return plan;
                }
            }

            var effectiveLoras = new List<string>();
            bool hasRequiredLora = preset.BundleFiles != null &&
                preset.BundleFiles.Any(a => a.Required && string.Equals(a.Role, "lora", StringComparison.OrdinalIgnoreCase));
            try {
                if (loraSpecs != null) {
                    foreach (string raw in loraSpecs)
                        effectiveLoras.Add(LoraAdapterSpec.Parse(raw).ToCliValue());
                } else if (preset.SupportsLora && modelItem.HasLora && (preferLora == true || (!preferLora.HasValue && hasRequiredLora))) {
                    foreach (string path in modelItem.LoraPaths)
                        effectiveLoras.Add(LoraAdapterSpec.Parse(path).ToCliValue());
                }
            } catch (ArgumentException ex) {
                plan.Warnings = warnings.ToArray();
                plan.Error = "Invalid --lora adapter specification: " + ex.Message;
                return plan;
            }

            string loraGuardErr = CheckLoraDoubleApplyGuard(modelItem.PrimaryModelPath, effectiveLoras);
            if (loraGuardErr != null) {
                plan.Warnings = warnings.ToArray();
                plan.Error = loraGuardErr;
                return plan;
            }

            if (effectiveLoras.Count > 0 && !preset.SupportsLora && !string.Equals(preset.Arch, "qwen35", StringComparison.OrdinalIgnoreCase)) {
                plan.Warnings = warnings.ToArray();
                plan.Error = "Model preset '" + preset.Name + "' (arch '" + preset.Arch + "') does not support GGUF --lora adapters.";
                return plan;
            }

            if (!string.IsNullOrEmpty(preset.MinEngineRelease) &&
                !ArcaneReleaseVersion.IsAtLeast(engine.ReleaseTag, preset.MinEngineRelease)) {
                plan.Warnings = warnings.ToArray();
                plan.Error = "Model preset '" + preset.Name + "' requires engine release '" +
                    preset.MinEngineRelease + "' or newer (installed: '" + (engine.ReleaseTag ?? "unknown") + "').";
                return plan;
            }

            bool omniActive = false;
            string omniTalkerTtsPath = null;
            if (preset.SupportsOmni && enableOmniIfReady) {
                if (!modelItem.IsOmni4TowerReady) {
                    string missing = modelItem.MissingRequiredFiles.Length > 0
                        ? string.Join(", ", modelItem.MissingRequiredFiles)
                        : "4-tower omni companion files";
                    plan.Error = "MiniCPM-o 5.5 4-tower omni bundle is incomplete. Missing: " + missing + ".";
                    return plan;
                }
                omniTalkerTtsPath = ResolveMiniCpmTalkerPath(modelItem.TtsPaths);
                var missingTowers = new List<string>();
                if (string.IsNullOrEmpty(modelItem.VisionPath) || !File.Exists(modelItem.VisionPath))
                    missingTowers.Add("vision");
                if (string.IsNullOrEmpty(modelItem.AudioPath) || !File.Exists(modelItem.AudioPath))
                    missingTowers.Add("audio");
                if (string.IsNullOrEmpty(omniTalkerTtsPath) || !File.Exists(omniTalkerTtsPath))
                    missingTowers.Add("tts (MiniCPM-o-5_5-tts-F16.gguf)");
                if (string.IsNullOrEmpty(modelItem.Token2WavDirectory) || !Directory.Exists(modelItem.Token2WavDirectory))
                    missingTowers.Add("token2wav");
                if (missingTowers.Count > 0) {
                    plan.Error = "MiniCPM-o 5.5 4-tower omni bundle is missing required native tower path(s): " +
                        string.Join(", ", missingTowers) + ".";
                    return plan;
                }
                string bundleDir = Path.GetDirectoryName(Path.GetFullPath(modelItem.PrimaryModelPath));
                string bundlePrefix = bundleDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                foreach (string towerPath in new[] { modelItem.VisionPath, modelItem.AudioPath, omniTalkerTtsPath, modelItem.Token2WavDirectory }) {
                    string fullTower = Path.GetFullPath(towerPath);
                    if (!fullTower.StartsWith(bundlePrefix, StringComparison.OrdinalIgnoreCase)) {
                        plan.Error = "MiniCPM-o 5.5 companion path '" + fullTower +
                            "' does not reside inside the selected bundle directory '" + bundleDir + "'.";
                        return plan;
                    }
                }
                omniActive = true;
            }

            bool isNemochonk = string.Equals(preset.Arch, "nemochonk", StringComparison.OrdinalIgnoreCase);
            string effectiveKv = omniActive
                ? "f16"
                : (string.IsNullOrWhiteSpace(kvDtype) ? preset.RecommendedKv : kvDtype.Trim());

            if (isNemochonk) {
                if (!string.Equals(effectiveKv, "f16", StringComparison.OrdinalIgnoreCase)) {
                    plan.Warnings = warnings.ToArray();
                    plan.Error = "Model preset '" + preset.Name + "' (arch 'nemochonk') only supports '--kv f16' on the current native engine (requested '" +
                        effectiveKv + "'). Remove the override or pass kvDtype='f16'.";
                    return plan;
                }
                effectiveKv = "f16";
            }

            ProcessStartInfo psi;
            try {
                psi = WindowsEngineRuntime.BuildUniversalServerLaunch(
                    pythonExecutable: pythonExecutable,
                    universalServerPy: engine.UniversalServerScript,
                    engineExe: engine.EngineExecutable,
                    modelPath: modelItem.PrimaryModelPath,
                    port: port,
                    contextLength: effectiveCtx,
                    card: selectedCards[0],
                    kvDtype: effectiveKv,
                    preset: preset,
                    isolatedMode: isolatedMode,
                    validatePaths: true,
                    loraSpecs: effectiveLoras.Count > 0 ? effectiveLoras : null,
                    cards: selectedCards);
            } catch (Exception ex) {
                plan.Error = "Failed to build verified launch plan: " + ex.Message;
                return plan;
            }

            var extraArgs = new List<string>();
            if (!omniActive && preferDrafter && modelItem.HasDrafter) {
                if (Directory.Exists(modelItem.DrafterPath)) {
                    extraArgs.Add("--dflash");
                    extraArgs.Add(QuoteArg(modelItem.DrafterPath));
                } else if (File.Exists(modelItem.DrafterPath)) {
                    extraArgs.Add("--draft");
                    extraArgs.Add(QuoteArg(modelItem.DrafterPath));
                }
            }
            if (omniActive) {
                // Match universal_server.py contract exactly: --vision, --audio, --tts (talker), --token2wav (never --omni).
                extraArgs.Add("--vision");
                extraArgs.Add(QuoteArg(modelItem.VisionPath));
                extraArgs.Add("--audio");
                extraArgs.Add(QuoteArg(modelItem.AudioPath));
                extraArgs.Add("--tts");
                extraArgs.Add(QuoteArg(omniTalkerTtsPath));
                extraArgs.Add("--token2wav");
                extraArgs.Add(QuoteArg(modelItem.Token2WavDirectory));
            } else if (modelItem.HasVision && File.Exists(modelItem.VisionPath)) {
                extraArgs.Add("--vision");
                extraArgs.Add(QuoteArg(modelItem.VisionPath));
            }

            if (extraArgs.Count > 0)
                psi.Arguments = psi.Arguments + " " + string.Join(" ", extraArgs);

            var recEnv = preset.RecommendedServerEnv();
            plan.Success = true;
            plan.ModelPath = modelItem.PrimaryModelPath;
            plan.DrafterPath = omniActive ? null : modelItem.DrafterPath;
            plan.LoraSpecs = effectiveLoras.ToArray();
            plan.VisionPath = modelItem.VisionPath;
            plan.AudioPath = omniActive ? modelItem.AudioPath : null;
            plan.TtsPaths = omniActive ? modelItem.TtsPaths : Array.Empty<string>();
            plan.Token2WavDirectory = omniActive ? modelItem.Token2WavDirectory : null;
            plan.EngineExecutable = engine.EngineExecutable;
            plan.UniversalServerScript = engine.UniversalServerScript;
            plan.OneApiLayout = engine.OneApiLayout;
            plan.EffectiveHostCacheMiB = isNemochonk ? 0 : preset.RecommendedHostCacheMiB;
            plan.EffectiveInkSnapMaxMiB = preset.RecommendedInkSnapMaxMiB;
            plan.EffectiveKv = effectiveKv;
            plan.OmniMode = omniActive;
            plan.Warnings = warnings.ToArray();
            plan.ExtraArguments = extraArgs.ToArray();
            plan.RecommendedEnv = recEnv;
            plan.StartInfo = psi;
            return plan;
        }

        internal static string CheckLoraDoubleApplyGuard(string primaryModelPath, IEnumerable<string> effectiveLoras)
        {
            if (effectiveLoras == null || !effectiveLoras.Any()) return null;
            if (Catalog.IsPreMergedSkyCuaModel(primaryModelPath)) {
                return "Double-apply guard: pre-merged SkyCUA model '" +
                    Path.GetFileName(primaryModelPath) +
                    "' already contains LoRA weights; refusing to pass --lora again.";
            }
            foreach (string lora in effectiveLoras) {
                string scaleErr = Catalog.CheckSkyCuaLoraScaleGuard(lora);
                if (scaleErr != null) return scaleErr;
            }
            return null;
        }

        internal static string ResolveMiniCpmTalkerPath(IEnumerable<string> ttsPaths)
        {
            var candidates = (ttsPaths ?? Array.Empty<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToArray();
            // Prefer exact canonical talker filename over projector regardless of array order (#22).
            var exactTalker = candidates.FirstOrDefault(p =>
                string.Equals(Path.GetFileName(p), "MiniCPM-o-5_5-tts-F16.gguf", StringComparison.OrdinalIgnoreCase));
            if (exactTalker != null) return exactTalker;

            var nonProjector = candidates
                .Where(p => {
                    string name = Path.GetFileName(p) ?? "";
                    return name.IndexOf("projector", StringComparison.OrdinalIgnoreCase) < 0 &&
                        name.IndexOf("-tts-", StringComparison.OrdinalIgnoreCase) >= 0;
                })
                .ToArray();
            return nonProjector.Length == 1 ? nonProjector[0] : null;
        }
    }
}
