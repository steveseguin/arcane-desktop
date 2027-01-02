using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class WorkbenchEnvironmentNotice
    {
        internal string CanonicalName { get; set; } = "";
        internal string LegacyName { get; set; } = "";
        internal string MatchedVariable { get; set; }
        internal EnvironmentValueSource Source { get; set; }
        internal bool HasBothSet { get; set; }
        internal bool UsedLegacyFallback { get; set; }
        internal bool IsSecret { get; set; }
        internal string RedactedValue { get; set; }
        internal string DeprecationWarning { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["canonical_name"] = CanonicalName,
                ["legacy_name"] = LegacyName,
                ["matched_variable"] = MatchedVariable,
                ["source"] = Source.ToString(),
                ["has_both_set"] = HasBothSet,
                ["used_legacy_fallback"] = UsedLegacyFallback,
                ["is_secret"] = IsSecret,
                ["redacted_value"] = RedactedValue,
                ["deprecation_warning"] = DeprecationWarning
            };
        }
    }

    internal sealed class WorkbenchPreflightRequest
    {
        internal string[] EnvKeysToInspect { get; set; }
        internal bool IncludeCacheScan { get; set; } = true;
        internal LocalModelCacheScanOptions CacheScanOptions { get; set; }
        internal CatalogV2Document CatalogV2Document { get; set; }
        internal ZeroDupImportPlanOptions ZeroDupPlanOptions { get; set; }
        internal DoctorProbeInputs DoctorInputs { get; set; }
        internal FitCheckRequest FitRequest { get; set; }
        internal string SelectedPresetId { get; set; }
        internal WindowsMemoryCommitSnapshot CommitOverride { get; set; }
    }

    internal sealed class WorkbenchPreflightSnapshot
    {
        internal DateTimeOffset GeneratedAtUtc { get; set; }
        internal string OverallStatus { get; set; } = "ok"; // "ok" | "warn" | "fail"
        internal WorkbenchEnvironmentNotice[] EnvironmentNotices { get; set; } = Array.Empty<WorkbenchEnvironmentNotice>();
        internal Dictionary<ArcanePathKind, PathResolutionResult> ResolvedPaths { get; set; } =
            new Dictionary<ArcanePathKind, PathResolutionResult>();
        internal ArcanePathKind[] LegacyPathFallbacks { get; set; } = Array.Empty<ArcanePathKind>();
        internal string[] DeprecationWarnings { get; set; } = Array.Empty<string>();
        internal LocalModelCacheScanReport CacheScanReport { get; set; }
        internal ZeroDupImportPlan ZeroDupPlan { get; set; }
        internal DoctorCheckV2[] DoctorChecks { get; set; } = Array.Empty<DoctorCheckV2>();
        internal int DoctorPassCount { get; set; }
        internal int DoctorWarnCount { get; set; }
        internal int DoctorFailCount { get; set; }
        internal int DoctorSkipCount { get; set; }
        internal FitCheckResult FitResult { get; set; }
        internal WorkloadPreset SelectedPreset { get; set; }
        internal WorkloadFitBadge SelectedPresetFitBadge { get; set; }

        internal object ToPublicJsonObject()
        {
            var pathsObj = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kv in ResolvedPaths) {
                PathResolutionResult r = kv.Value;
                if (r == null) continue;
                pathsObj[kv.Key.ToString().ToLowerInvariant()] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["canonical_env"] = r.CanonicalEnvName,
                    ["legacy_env"] = r.LegacyEnvName,
                    ["resolved_path"] = ArcaneWorkbenchServices.RedactSafe(r.ResolvedPath),
                    ["canonical_path"] = ArcaneWorkbenchServices.RedactSafe(r.CanonicalPath),
                    ["legacy_path"] = ArcaneWorkbenchServices.RedactSafe(r.LegacyPath),
                    ["source"] = r.Source.ToString(),
                    ["used_legacy_fallback"] = r.UsedLegacyFallback,
                    ["needs_migration"] = r.NeedsMigration,
                    ["deprecation_warning"] = ArcaneWorkbenchServices.RedactSafe(r.DeprecationWarning)
                };
            }

            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["generated_at_utc"] = GeneratedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                ["overall_status"] = OverallStatus,
                ["environment_notices"] = (EnvironmentNotices ?? Array.Empty<WorkbenchEnvironmentNotice>())
                    .Select(n => n.ToPublicJsonObject()).ToArray(),
                ["resolved_paths"] = pathsObj,
                ["legacy_path_fallbacks"] = (LegacyPathFallbacks ?? Array.Empty<ArcanePathKind>())
                    .Select(k => k.ToString().ToLowerInvariant()).ToArray(),
                ["deprecation_warnings"] = (DeprecationWarnings ?? Array.Empty<string>())
                    .Select(ArcaneWorkbenchServices.RedactSafe).ToArray(),
                ["cache_scan_summary"] = CacheScanReport?.Summary?.ToPublicJsonObject(),
                ["zerodup_plan_summary"] = ZeroDupPlan?.Summary?.ToPublicJsonObject(),
                ["doctor_summary"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["pass"] = DoctorPassCount,
                    ["warn"] = DoctorWarnCount,
                    ["fail"] = DoctorFailCount,
                    ["skip"] = DoctorSkipCount
                },
                ["fit"] = FitResult == null ? null : new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["status"] = FitResult.Fit,
                    ["fits"] = FitResult.Fits,
                    ["source"] = FitResult.Source,
                    ["gpu_vram_mb"] = FitResult.GpuVramMb,
                    ["required_vram_mb"] = FitResult.RequiredVramMb,
                    ["required_commit_mb"] = FitResult.RequiredCommitMb,
                    ["warnings"] = (FitResult.Warnings ?? Array.Empty<string>())
                        .Select(ArcaneWorkbenchServices.RedactSafe).ToArray()
                },
                ["selected_preset"] = SelectedPreset?.Id,
                ["selected_preset_fit_badge"] = SelectedPresetFitBadge?.ToPublicJsonObject()
            };
        }
    }

    internal sealed class WorkbenchToolTurnRequest
    {
        internal string DraftId { get; set; }
        internal object Tools { get; set; }
        internal object ToolChoice { get; set; }
        internal string DraftToolName { get; set; }
        internal IDictionary<string, object> DraftArgs { get; set; }
        internal string DraftRawStream { get; set; }
        internal string FinalToolName { get; set; }
        internal IDictionary<string, object> FinalArgs { get; set; }
        internal string FinalRawStream { get; set; }
        internal TimeSpan? Timeout { get; set; }
    }

    internal sealed class WorkbenchToolTurnResult
    {
        internal bool Accepted { get; set; }
        internal bool Committed { get; set; }
        internal string Stage { get; set; } = ""; // "tool_choice_validation" | "tool_choice_policy" | "swan_stage" | "swan_finalize"
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal ToolChoiceValidationResult ToolChoiceResult { get; set; }
        internal SwanSpeculativeHandle SpeculativeHandle { get; set; }
        internal SwanCommitDecision CommitDecision { get; set; }
        internal string RedactedOutput { get; set; }
    }

    internal sealed class WorkbenchFleetPeersResult
    {
        internal ArcaneCapV1FetchResult FetchResult { get; set; }
        internal ArcaneCapV1PeerEntry[] RankedPeers { get; set; } = Array.Empty<ArcaneCapV1PeerEntry>();
        internal bool Success => FetchResult != null && FetchResult.Success;
    }

    internal sealed class WorkbenchPresetSelection
    {
        internal WorkloadPreset Preset { get; set; }
        internal WorkloadModelChoice ModelChoice { get; set; }
        internal WorkloadFitBadge FitBadge { get; set; }
        internal ConnectAppExport[] ConnectExports { get; set; } = Array.Empty<ConnectAppExport>();
    }

    internal sealed class WorkbenchDiagnosticSummary
    {
        internal DateTimeOffset GeneratedAtUtc { get; set; }
        internal string OverallStatus { get; set; } = "ok";
        internal int LegacyEnvCount { get; set; }
        internal int LegacyPathCount { get; set; }
        internal string[] DeprecationWarnings { get; set; } = Array.Empty<string>();
        internal Dictionary<string, string> RedactedPaths { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal Dictionary<string, string> RedactedEnvVars { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal string CacheSummaryLine { get; set; } = "";
        internal string DoctorSummaryLine { get; set; } = "";
        internal string FitSummaryLine { get; set; } = "";
        internal string SummaryText { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["generated_at_utc"] = GeneratedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                ["overall_status"] = OverallStatus,
                ["legacy_env_count"] = LegacyEnvCount,
                ["legacy_path_count"] = LegacyPathCount,
                ["deprecation_warnings"] = DeprecationWarnings ?? Array.Empty<string>(),
                ["paths"] = RedactedPaths ?? new Dictionary<string, string>(StringComparer.Ordinal),
                ["env"] = RedactedEnvVars ?? new Dictionary<string, string>(StringComparer.Ordinal),
                ["cache_summary"] = CacheSummaryLine ?? "",
                ["doctor_summary"] = DoctorSummaryLine ?? "",
                ["fit_summary"] = FitSummaryLine ?? "",
                ["summary_text"] = SummaryText ?? ""
            };
        }
    }

    internal sealed class WorkbenchHybridMoEPlan
    {
        internal bool Accepted { get; set; }
        internal H4Status ResidencyStatus { get; set; }
        internal H4Status DispatchStatus { get; set; }
        internal bool DispatchEvaluated { get; set; }
        internal H4Assignment[] Assignments { get; set; } = Array.Empty<H4Assignment>();
        internal H4PlanSummary ResidencySummary { get; set; }
        internal H4DispatchPlan DispatchPlan { get; set; }
        internal H1HopTransportPlan HopTransportPlan { get; set; }
        internal string RejectionCode { get; set; }
        internal string RejectionReason { get; set; }

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["accepted"] = Accepted,
                ["residency_status"] = H4AsymmetricMoEPlannerService.StatusStr(ResidencyStatus),
                ["dispatch_evaluated"] = DispatchEvaluated,
                ["dispatch_status"] = DispatchEvaluated ? H4AsymmetricMoEPlannerService.StatusStr(DispatchStatus) : null,
                ["dispatch_mode"] = DispatchEvaluated && DispatchPlan.Valid == 1 ? DispatchPlan.Mode.ToString() : null,
                ["tier0_experts"] = ResidencySummary.Tier0Experts,
                ["tier1_experts"] = ResidencySummary.Tier1Experts,
                ["tier2_experts"] = ResidencySummary.Tier2Experts,
                ["hop_transport"] = HopTransportPlan?.ToPublicJsonObject(),
                ["rejection_code"] = RejectionCode,
                ["rejection_reason"] = RejectionReason
            };
        }
    }

    internal sealed class WorkbenchStickyRouteResult
    {
        internal bool Succeeded { get; set; }
        internal H6RoutingDecision Decision { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
        internal string RedactedDiagnostic { get; set; } = "";

        internal object ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["succeeded"] = Succeeded,
                ["peer_id"] = Decision?.PeerId,
                ["model_id"] = Decision?.ModelId,
                ["score"] = Decision?.Score,
                ["sticky_hit"] = Decision != null && Decision.StickyHit,
                ["sticky_override"] = Decision != null && Decision.StickyOverride,
                ["aux_offloaded"] = Decision != null && Decision.AuxOffloaded,
                ["session_digest"] = Decision?.SessionDigest,
                ["reason"] = Decision?.Reason,
                ["circuit_state"] = Decision != null ? H6ParallaxConstants.ToWire(Decision.CircuitState) : null,
                ["error_code"] = ErrorCode,
                ["error_message"] = ErrorMessage,
                ["redacted_diagnostic"] = RedactedDiagnostic ?? ""
            };
        }
    }

    // Unified backend facade coordinating U9 env/path shims, model cache scanning,
    // zero-duplication import planning, Doctor v2 checks, Fit Checker, Connect exporters,
    // workload presets, arcane-cap-v1 loopback peer discovery, strict tool_choice + SWAN
    // speculative read-only execution, SSE prompt_progress tracking, loopback-locked Omni
    // sessions, and Wave S4/T2/U1/U2/V1/V2/W1 services (IKC, turn coordinator, H1 hop advisor,
    // support bundle exporter, K2 Never-OOM, H4 MoE planner, M2 GGUF oracle, H6 sticky router,
    // K15 KVQSA routing, K11 LoomKV TileStream/FragPack, K2b/K12b BigRabbit/Coda,
    // H8 LAN PP Waterfill Scheduler & Trust Tiers 0/1/2, K8 PlateauTree GDN,
    // H5 Cross-Vendor 4-Gate Parity Suite, I7 Black-Box Conformance Kit,
    // U8 Energy & Agent Usage Telemetry, and M1/U1/U3 Reasoning, Ajax-Router & Odysseus Bridge).
    internal sealed class ArcaneWorkbenchServices : IDisposable
    {
        internal static readonly string[] DefaultInspectedEnvKeys = {
            ArcanePathShim.HomeCanonical,
            ArcanePathShim.CacheDirCanonical,
            ArcanePathShim.ModelsDirCanonical,
            ArcanePathShim.ConfigDirCanonical,
            ArcanePathShim.LogsDirCanonical,
            ArcaneEnvironmentCompat.HostCacheMbCanonical,
            ArcaneEnvironmentCompat.ApiKeyCanonical,
            ArcaneEnvironmentCompat.EndpointUrlCanonical,
            ArcaneEnvironmentCompat.ZeroArchiveCanonical,
            ArcaneEnvironmentCompat.EnginePathCanonical
        };

        internal static readonly string[] AllRegistryEnvKeys = {
            ArcaneEnvironmentCompat.ProfCanonical,
            ArcaneEnvironmentCompat.HostCacheMbCanonical,
            ArcaneEnvironmentCompat.InkWideKvQ4Canonical,
            ArcaneEnvironmentCompat.TpP2pHcFusedCanonical,
            ArcaneEnvironmentCompat.Df2AttnFastCanonical,
            ArcaneEnvironmentCompat.Dsv41EpFusedHcCombineCanonical,
            ArcaneEnvironmentCompat.Dsv41Ep6ParallelDispatchCanonical,
            ArcaneEnvironmentCompat.OfflineCanonical,
            ArcaneEnvironmentCompat.LogLevelCanonical,
            ArcaneEnvironmentCompat.QuietDeprecationsCanonical
        };

        static readonly ArcanePathKind[] AllPathKinds = {
            ArcanePathKind.Home,
            ArcanePathKind.Cache,
            ArcanePathKind.Models,
            ArcanePathKind.Config,
            ArcanePathKind.Logs
        };

        static readonly string[] SecretEnvKeyTokens = {
            "API_KEY", "APIKEY", "SECRET", "TOKEN", "PASSWORD", "PASSWD", "PWD", "CREDENTIAL", "AUTH", "PRIVATE_KEY"
        };

        readonly IDictionary<string, string> env;
        readonly string baseHomeDir;
        readonly Func<string, bool> directoryExists;
        readonly Func<string, bool> fileExists;
        readonly IFitCheckerService fitChecker;
        readonly IDoctorProbeService doctorProbe;
        readonly ILocalModelCacheScanner cacheScanner;
        readonly IZeroDupImportPlanService zeroDupPlanner;
        readonly IConnectExporterService connectExporter;
        readonly IArcaneCapV1PeerListService peerListService;
        readonly Func<MiniCpmOmniSessionOptions, IMiniCpmOmniSessionService> omniSessionFactory;
        readonly SwanSpeculativeSession speculativeSession;
        readonly IkcReceiptVerifierService ikcVerifier;
        readonly WorkbenchAgentTurnCoordinator turnCoordinator;
        readonly H1HybridHopTransportAdvisor hopAdvisor;
        readonly SupportBundleExporterService supportBundleExporter;
        readonly H6ParallaxStickyRouterService stickyRouter;
        readonly U8UsageTelemetryTracker usageTracker;
        readonly K3WddmBatchAndCacheOracleService wddmOracle;
        readonly M1WatchlistCatalogOracleService watchlistOracle;
        readonly H7TwoLaneP2pService h7P2pService;
        readonly U9ArcaneEnvRenameService u9EnvRenameService;
        readonly M8M9M10NextGenArchService nextGenArchService;
        readonly IkcIq3sHadamardOracleService iq3sHadamardOracle;
        readonly K4K5MoeAndPrefillGuardService k4k5GuardService;
        readonly I4I5I6IkcOraclesService i4i5i6OraclesService;
        readonly R14HAjaxAndV4HybridAdvisoryService r14hV4AdvisoryService;
        readonly W16ParityAndGuardsService w16ParityService;
        readonly W17V5CalibrationAndResilienceService w17ResilienceService;
        readonly W18AutoAttachAndWin11SecurityService w18SecurityService;
        readonly U6PauseWhenBusyGovernor pauseGovernor = new U6PauseWhenBusyGovernor();
        readonly M11Registry m11Registry = M11AudioOmniCompatService.BuildDefaultRegistry();
        readonly bool ownsFitChecker;
        readonly bool ownsConnectExporter;
        readonly bool ownsPeerListService;
        readonly bool ownsSpeculativeSession;
        readonly object stateLock = new object();

        WorkbenchPreflightSnapshot lastPreflight;
        volatile bool disposed;

        internal string WorkspaceRoot { get; }
        internal string BaseHomeDir => baseHomeDir;
        internal IFitCheckerService FitChecker => fitChecker;
        internal IDoctorProbeService DoctorProbe => doctorProbe;
        internal ILocalModelCacheScanner CacheScanner => cacheScanner;
        internal IZeroDupImportPlanService ZeroDupPlanner => zeroDupPlanner;
        internal IConnectExporterService ConnectExporter => connectExporter;
        internal IArcaneCapV1PeerListService PeerListService => peerListService;
        internal SwanSpeculativeSession SpeculativeSession => speculativeSession;
        internal IkcReceiptVerifierService IkcVerifier => ikcVerifier;
        internal WorkbenchAgentTurnCoordinator TurnCoordinator => turnCoordinator;
        internal H1HybridHopTransportAdvisor HopAdvisor => hopAdvisor;
        internal SupportBundleExporterService SupportBundleExporter => supportBundleExporter;
        internal H6ParallaxStickyRouterService StickyRouter => stickyRouter;
        internal U8UsageTelemetryTracker UsageTracker => usageTracker;
        internal K3WddmBatchAndCacheOracleService WddmOracle => wddmOracle;
        internal M1WatchlistCatalogOracleService WatchlistOracle => watchlistOracle;
        internal H7TwoLaneP2pService H7P2pService => h7P2pService;
        internal U9ArcaneEnvRenameService U9EnvRenameService => u9EnvRenameService;
        internal M8M9M10NextGenArchService NextGenArchService => nextGenArchService;
        internal IkcIq3sHadamardOracleService Iq3sHadamardOracle => iq3sHadamardOracle;
        internal K4K5MoeAndPrefillGuardService K4K5GuardService => k4k5GuardService;
        internal I4I5I6IkcOraclesService I4I5I6OraclesService => i4i5i6OraclesService;
        internal R14HAjaxAndV4HybridAdvisoryService R14HV4AdvisoryService => r14hV4AdvisoryService;
        internal W16ParityAndGuardsService W16ParityService => w16ParityService;
        internal W17V5CalibrationAndResilienceService W17ResilienceService => w17ResilienceService;
        internal W18AutoAttachAndWin11SecurityService W18SecurityService => w18SecurityService;

        internal WorkbenchPreflightSnapshot LastPreflight
        {
            get { lock (stateLock) { return lastPreflight; } }
        }

        internal ArcaneWorkbenchServices(
            string workspaceRoot,
            IDictionary<string, string> env = null,
            string baseHomeDir = null,
            IFitCheckerService fitChecker = null,
            IDoctorProbeService doctorProbe = null,
            ILocalModelCacheScanner cacheScanner = null,
            IZeroDupImportPlanService zeroDupPlanner = null,
            IConnectExporterService connectExporter = null,
            IArcaneCapV1PeerListService peerListService = null,
            Func<MiniCpmOmniSessionOptions, IMiniCpmOmniSessionService> omniSessionFactory = null,
            SwanSpeculativeSession speculativeSession = null,
            SwanSpeculativeOptions swanOptions = null,
            bool ownsPeerListService = false,
            bool ownsSpeculativeSession = true,
            bool ownsFitChecker = false,
            bool ownsConnectExporter = false,
            Func<string, bool> directoryExists = null,
            Func<string, bool> fileExists = null,
            IkcReceiptVerifierService ikcVerifier = null,
            WorkbenchAgentTurnCoordinator turnCoordinator = null,
            H1HybridHopTransportAdvisor hopAdvisor = null,
            SupportBundleExporterService supportBundleExporter = null,
            H6ParallaxStickyRouterService stickyRouter = null,
            U8UsageTelemetryTracker usageTracker = null,
            K3WddmBatchAndCacheOracleService wddmOracle = null,
            M1WatchlistCatalogOracleService watchlistOracle = null,
            H7TwoLaneP2pService h7P2pService = null,
            U9ArcaneEnvRenameService u9EnvRenameService = null,
            M8M9M10NextGenArchService nextGenArchService = null,
            IkcIq3sHadamardOracleService iq3sHadamardOracle = null,
            K4K5MoeAndPrefillGuardService k4k5GuardService = null,
            I4I5I6IkcOraclesService i4i5i6OraclesService = null,
            R14HAjaxAndV4HybridAdvisoryService r14hV4AdvisoryService = null,
            W16ParityAndGuardsService w16ParityService = null,
            W17V5CalibrationAndResilienceService w17ResilienceService = null,
            W18AutoAttachAndWin11SecurityService w18SecurityService = null)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot))
                throw new ArgumentException("workspaceRoot must not be empty.", nameof(workspaceRoot));
            string fullRoot = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(fullRoot))
                throw new DirectoryNotFoundException("workspaceRoot does not exist: " + fullRoot);

            WorkspaceRoot = fullRoot;
            this.env = env == null ? null : new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
            this.baseHomeDir = string.IsNullOrWhiteSpace(baseHomeDir) ? null : Path.GetFullPath(baseHomeDir);
            this.directoryExists = directoryExists;
            this.fileExists = fileExists;

            if (fitChecker != null) {
                this.fitChecker = fitChecker;
                this.ownsFitChecker = ownsFitChecker;
            } else {
                this.fitChecker = new FitCheckerService();
                this.ownsFitChecker = true;
            }
            this.doctorProbe = doctorProbe ?? new DoctorProbeService();
            this.cacheScanner = cacheScanner ?? new LocalModelCacheScanner();
            this.zeroDupPlanner = zeroDupPlanner ?? new ZeroDupImportPlanService(this.cacheScanner);
            if (connectExporter != null) {
                this.connectExporter = connectExporter;
                this.ownsConnectExporter = ownsConnectExporter;
            } else {
                this.connectExporter = new ConnectExporterService();
                this.ownsConnectExporter = true;
            }

            if (peerListService != null) {
                this.peerListService = peerListService;
                this.ownsPeerListService = ownsPeerListService;
            } else {
                this.peerListService = new ArcaneCapV1PeerListService(new ArcaneCapV1PeerListOptions {
                    AllowRemoteEndpoint = false
                });
                this.ownsPeerListService = true;
            }

            this.omniSessionFactory = omniSessionFactory ?? (opts => new MiniCpmOmniSessionService(null, opts));

            if (speculativeSession != null) {
                this.speculativeSession = speculativeSession;
                this.ownsSpeculativeSession = ownsSpeculativeSession;
            } else {
                this.speculativeSession = new SwanSpeculativeSession(fullRoot, swanOptions);
                this.ownsSpeculativeSession = true;
            }

            this.ikcVerifier = ikcVerifier ?? new IkcReceiptVerifierService();
            this.hopAdvisor = hopAdvisor ?? new H1HybridHopTransportAdvisor();
            this.supportBundleExporter = supportBundleExporter ?? new SupportBundleExporterService();
            this.stickyRouter = stickyRouter ?? new H6ParallaxStickyRouterService();
            this.usageTracker = usageTracker ?? new U8UsageTelemetryTracker();
            this.wddmOracle = wddmOracle ?? new K3WddmBatchAndCacheOracleService();
            this.watchlistOracle = watchlistOracle ?? new M1WatchlistCatalogOracleService();
            this.h7P2pService = h7P2pService ?? new H7TwoLaneP2pService();
            this.u9EnvRenameService = u9EnvRenameService ?? new U9ArcaneEnvRenameService();
            this.nextGenArchService = nextGenArchService ?? new M8M9M10NextGenArchService();
            this.iq3sHadamardOracle = iq3sHadamardOracle ?? new IkcIq3sHadamardOracleService();
            this.k4k5GuardService = k4k5GuardService ?? new K4K5MoeAndPrefillGuardService();
            this.i4i5i6OraclesService = i4i5i6OraclesService ?? new I4I5I6IkcOraclesService();
            this.r14hV4AdvisoryService = r14hV4AdvisoryService ?? new R14HAjaxAndV4HybridAdvisoryService();
            this.w16ParityService = w16ParityService ?? new W16ParityAndGuardsService();
            this.w17ResilienceService = w17ResilienceService ?? new W17V5CalibrationAndResilienceService();
            this.w18SecurityService = w18SecurityService ?? new W18AutoAttachAndWin11SecurityService();
            this.turnCoordinator = turnCoordinator ?? new WorkbenchAgentTurnCoordinator(this);
        }

        internal static ArcaneWorkbenchServices CreateDefault(
            string workspaceRoot,
            IDictionary<string, string> env = null,
            string baseHomeDir = null,
            HttpMessageHandler fitHandler = null,
            HttpMessageHandler connectHandler = null,
            HttpMessageHandler peerHandler = null,
            SwanSpeculativeOptions swanOptions = null,
            ArcaneCapV1PeerListOptions peerOptions = null,
            Func<IRealtimeTransport> realtimeTransportFactory = null,
            Func<string, bool> directoryExists = null,
            Func<string, bool> fileExists = null,
            IkcReceiptVerifierService ikcVerifier = null,
            WorkbenchAgentTurnCoordinator turnCoordinator = null,
            H1HybridHopTransportAdvisor hopAdvisor = null,
            SupportBundleExporterService supportBundleExporter = null,
            H6ParallaxStickyRouterService stickyRouter = null,
            U8UsageTelemetryTracker usageTracker = null,
            K3WddmBatchAndCacheOracleService wddmOracle = null,
            M1WatchlistCatalogOracleService watchlistOracle = null,
            H7TwoLaneP2pService h7P2pService = null,
            U9ArcaneEnvRenameService u9EnvRenameService = null,
            M8M9M10NextGenArchService nextGenArchService = null,
            IkcIq3sHadamardOracleService iq3sHadamardOracle = null,
            K4K5MoeAndPrefillGuardService k4k5GuardService = null,
            I4I5I6IkcOraclesService i4i5i6OraclesService = null,
            R14HAjaxAndV4HybridAdvisoryService r14hV4AdvisoryService = null,
            W16ParityAndGuardsService w16ParityService = null,
            W17V5CalibrationAndResilienceService w17ResilienceService = null,
            W18AutoAttachAndWin11SecurityService w18SecurityService = null)
        {
            var fitSvc = new FitCheckerService(fitHandler);
            var doctorSvc = new DoctorProbeService();
            var scanner = new LocalModelCacheScanner();
            var planner = new ZeroDupImportPlanService(scanner);
            var exporter = new ConnectExporterService(connectHandler);
            var effPeerOptions = peerOptions == null
                ? new ArcaneCapV1PeerListOptions { AllowRemoteEndpoint = false }
                : new ArcaneCapV1PeerListOptions {
                    AllowRemoteEndpoint = false,
                    Timeout = peerOptions.Timeout,
                    MaxPayloadBytes = peerOptions.MaxPayloadBytes,
                    DefaultStaleTtl = peerOptions.DefaultStaleTtl
                };
            var peerSvc = new ArcaneCapV1PeerListService(effPeerOptions, peerHandler);
            Func<MiniCpmOmniSessionOptions, IMiniCpmOmniSessionService> omniFactory =
                opts => new MiniCpmOmniSessionService(realtimeTransportFactory, opts);

            return new ArcaneWorkbenchServices(
                workspaceRoot: workspaceRoot,
                env: env,
                baseHomeDir: baseHomeDir,
                fitChecker: fitSvc,
                doctorProbe: doctorSvc,
                cacheScanner: scanner,
                zeroDupPlanner: planner,
                connectExporter: exporter,
                peerListService: peerSvc,
                omniSessionFactory: omniFactory,
                speculativeSession: null,
                swanOptions: swanOptions,
                ownsPeerListService: true,
                ownsSpeculativeSession: true,
                ownsFitChecker: true,
                ownsConnectExporter: true,
                directoryExists: directoryExists,
                fileExists: fileExists,
                ikcVerifier: ikcVerifier,
                turnCoordinator: turnCoordinator,
                hopAdvisor: hopAdvisor,
                supportBundleExporter: supportBundleExporter,
                stickyRouter: stickyRouter,
                usageTracker: usageTracker,
                wddmOracle: wddmOracle,
                watchlistOracle: watchlistOracle,
                h7P2pService: h7P2pService,
                u9EnvRenameService: u9EnvRenameService,
                nextGenArchService: nextGenArchService,
                iq3sHadamardOracle: iq3sHadamardOracle,
                k4k5GuardService: k4k5GuardService,
                i4i5i6OraclesService: i4i5i6OraclesService,
                r14hV4AdvisoryService: r14hV4AdvisoryService,
                w16ParityService: w16ParityService,
                w17ResilienceService: w17ResilienceService,
                w18SecurityService: w18SecurityService);
        }

        internal static string RedactSafe(string text)
        {
            if (text == null) return null;
            return SwanSpeculativeToolGuard.RedactSecrets(text);
        }

        internal static bool IsSecretEnvKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            string upper = key.Trim().ToUpperInvariant();
            for (int i = 0; i < SecretEnvKeyTokens.Length; i++) {
                if (upper.IndexOf(SecretEnvKeyTokens[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        static string RedactEnvValue(string canonicalName, string legacyName, string value)
        {
            if (value == null) return null;
            if (IsSecretEnvKey(canonicalName) || IsSecretEnvKey(legacyName))
                return value.Length == 0 ? "" : "[REDACTED]";
            return RedactSafe(value);
        }

        EnvironmentLookupResult LookupEnv(string name)
        {
            return env != null
                ? ArcaneEnvironmentCompat.LookupFromDictionary(env, name)
                : ArcaneEnvironmentCompat.Lookup(name);
        }

        internal WorkbenchEnvironmentNotice[] InspectEnvironmentCompat(IEnumerable<string> envKeys = null)
        {
            ThrowIfDisposed();
            var keys = envKeys ?? DefaultInspectedEnvKeys;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var notices = new List<WorkbenchEnvironmentNotice>();

            foreach (string key in keys) {
                if (string.IsNullOrWhiteSpace(key)) continue;
                string canonical;
                string legacy;
                ArcaneEnvironmentCompat.NormalizePair(key, out canonical, out legacy);
                if (!seen.Add(canonical)) continue;

                EnvironmentLookupResult lookup = LookupEnv(canonical);
                bool isSecret = IsSecretEnvKey(canonical) || IsSecretEnvKey(legacy);
                string redactedVal = lookup.Source == EnvironmentValueSource.Default
                    ? null
                    : RedactEnvValue(canonical, legacy, lookup.Value);

                notices.Add(new WorkbenchEnvironmentNotice {
                    CanonicalName = lookup.CanonicalName,
                    LegacyName = lookup.LegacyName,
                    MatchedVariable = lookup.MatchedVariable,
                    Source = lookup.Source,
                    HasBothSet = lookup.HasBothSet,
                    UsedLegacyFallback = lookup.UsedLegacyFallback,
                    IsSecret = isSecret,
                    RedactedValue = redactedVal,
                    DeprecationWarning = RedactSafe(lookup.DeprecationWarning)
                });
            }

            return notices.ToArray();
        }

        internal Dictionary<ArcanePathKind, PathResolutionResult> ResolveAllPaths()
        {
            ThrowIfDisposed();
            var map = new Dictionary<ArcanePathKind, PathResolutionResult>(AllPathKinds.Length);
            for (int i = 0; i < AllPathKinds.Length; i++) {
                ArcanePathKind kind = AllPathKinds[i];
                map[kind] = ArcanePathShim.Resolve(kind, env, baseHomeDir, directoryExists, fileExists);
            }
            return map;
        }

        bool CheckDirectoryExists(string path)
        {
            if (directoryExists != null) return directoryExists(path);
            return Directory.Exists(path);
        }

        static bool IsDirectoryLikelyWritableReadOnlyCheck(string path)
        {
            try {
                if (!Directory.Exists(path)) return false;
                var attrs = File.GetAttributes(path);
                return (attrs & FileAttributes.ReadOnly) == 0;
            } catch {
                return false;
            }
        }

        DoctorProbeInputs BuildDefaultDoctorInputs(PathResolutionResult cachePathRes)
        {
            string cachePath = cachePathRes != null ? cachePathRes.ResolvedPath : "";
            bool cacheExists = !string.IsNullOrEmpty(cachePath) && CheckDirectoryExists(cachePath);
            string parentDir = "";
            if (!string.IsNullOrEmpty(cachePath)) {
                try { parentDir = Path.GetDirectoryName(cachePath) ?? ""; }
                catch { parentDir = ""; }
            }
            bool parentExists = !string.IsNullOrEmpty(parentDir) && CheckDirectoryExists(parentDir);

            var doctorEnv = env != null
                ? new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return new DoctorProbeInputs {
                Environ = doctorEnv,
                IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT,
                NeoCacheDirExists = cacheExists,
                NeoCacheDirIsDirectory = cacheExists,
                NeoCacheDirWritable = cacheExists && (directoryExists != null || IsDirectoryLikelyWritableReadOnlyCheck(cachePath)),
                NeoCacheDirParentExists = parentExists,
                NeoCacheDirParentWritable = parentExists && (directoryExists != null || IsDirectoryLikelyWritableReadOnlyCheck(parentDir))
            };
        }

        internal WorkbenchPreflightSnapshot RunWorkbenchPreflight(WorkbenchPreflightRequest request = null)
        {
            ThrowIfDisposed();
            var req = request ?? new WorkbenchPreflightRequest();

            WorkbenchEnvironmentNotice[] envNotices = InspectEnvironmentCompat(req.EnvKeysToInspect);
            Dictionary<ArcanePathKind, PathResolutionResult> paths = ResolveAllPaths();

            var legacyPathFallbacks = AllPathKinds
                .Where(k => paths[k].UsedLegacyFallback || paths[k].NeedsMigration)
                .ToArray();

            var warningSet = new List<string>();
            foreach (var n in envNotices) {
                if (!string.IsNullOrEmpty(n.DeprecationWarning) && !warningSet.Contains(n.DeprecationWarning))
                    warningSet.Add(n.DeprecationWarning);
            }
            foreach (var k in AllPathKinds) {
                string w = RedactSafe(paths[k].DeprecationWarning);
                if (!string.IsNullOrEmpty(w) && !warningSet.Contains(w))
                    warningSet.Add(w);
            }

            LocalModelCacheScanReport scanReport = null;
            ZeroDupImportPlan importPlan = null;
            if (req.IncludeCacheScan) {
                LocalModelCacheScanOptions scanOpts = req.CacheScanOptions ?? new LocalModelCacheScanOptions {
                    Roots = new[] {
                        new LocalModelCacheRoot {
                            Source = "lmstudio",
                            Path = paths[ArcanePathKind.Models].ResolvedPath
                        }
                    },
                    ReferenceDirectory = Path.Combine(paths[ArcanePathKind.Cache].ResolvedPath, "model-refs")
                };
                scanReport = cacheScanner.Scan(scanOpts);
                importPlan = zeroDupPlanner.BuildImportPlanFromReport(
                    scanReport,
                    req.CatalogV2Document,
                    req.ZeroDupPlanOptions);
            }

            DoctorProbeInputs docInputs = req.DoctorInputs ?? BuildDefaultDoctorInputs(paths[ArcanePathKind.Cache]);
            DoctorCheckV2[] doctorChecks = doctorProbe.EvaluateLocalChecks(docInputs) ?? Array.Empty<DoctorCheckV2>();
            int passCount = doctorChecks.Count(c => c != null && string.Equals(c.Status, "pass", StringComparison.OrdinalIgnoreCase));
            int warnCount = doctorChecks.Count(c => c != null && string.Equals(c.Status, "warn", StringComparison.OrdinalIgnoreCase));
            int failCount = doctorChecks.Count(c => c != null && string.Equals(c.Status, "fail", StringComparison.OrdinalIgnoreCase));
            int skipCount = doctorChecks.Count(c => c != null && string.Equals(c.Status, "skip", StringComparison.OrdinalIgnoreCase));

            WorkloadPreset preset = string.IsNullOrWhiteSpace(req.SelectedPresetId)
                ? WorkloadPresetCatalog.SimpleChat
                : WorkloadPresetCatalog.FindById(req.SelectedPresetId);
            if (preset == null)
                throw new ArgumentException("Unknown workload preset '" + req.SelectedPresetId + "'.", nameof(request));

            FitCheckRequest fitReq = req.FitRequest ?? preset.BuildFitCheckRequest();
            FitCheckResult fitResult = fitChecker.EvaluateLocal(fitReq, req.CommitOverride);
            WorkloadFitBadge fitBadge = WorkloadPresetCatalog.BuildFitBadge(
                preset.Id,
                fitReq.Model ?? preset.PrimaryModel?.ModelId ?? "",
                fitResult);

            string overall = "ok";
            if (failCount > 0 || (fitResult != null && !fitResult.Fits))
                overall = "fail";
            else if (warnCount > 0 ||
                     (fitResult != null && string.Equals(fitResult.Fit, "warn", StringComparison.OrdinalIgnoreCase)) ||
                     warningSet.Count > 0 ||
                     legacyPathFallbacks.Length > 0)
                overall = "warn";

            var snapshot = new WorkbenchPreflightSnapshot {
                GeneratedAtUtc = DateTimeOffset.UtcNow,
                OverallStatus = overall,
                EnvironmentNotices = envNotices,
                ResolvedPaths = paths,
                LegacyPathFallbacks = legacyPathFallbacks,
                DeprecationWarnings = warningSet.ToArray(),
                CacheScanReport = scanReport,
                ZeroDupPlan = importPlan,
                DoctorChecks = doctorChecks,
                DoctorPassCount = passCount,
                DoctorWarnCount = warnCount,
                DoctorFailCount = failCount,
                DoctorSkipCount = skipCount,
                FitResult = fitResult,
                SelectedPreset = preset,
                SelectedPresetFitBadge = fitBadge
            };

            lock (stateLock) {
                lastPreflight = snapshot;
            }
            return snapshot;
        }

        internal WorkbenchToolTurnResult ValidateAndSpeculateToolTurn(WorkbenchToolTurnRequest request)
        {
            ThrowIfDisposed();
            if (request == null) throw new ArgumentNullException(nameof(request));

            ToolChoiceValidationResult tc = ToolChoiceValidator.Validate(request.ToolChoice, request.Tools);
            if (!tc.IsValid) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_validation",
                    ErrorCode = tc.ErrorCode,
                    ErrorMessage = RedactSafe(tc.ErrorMessage),
                    ToolChoiceResult = tc
                };
            }

            if (string.IsNullOrWhiteSpace(request.DraftId)) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "missing_draft_id",
                    ErrorMessage = "draft_id must be a non-empty string.",
                    ToolChoiceResult = tc
                };
            }

            if (tc.Kind == ToolChoiceKind.None) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "tool_choice_none_blocks_call",
                    ErrorMessage = "tool_choice='none' prohibits speculative or finalized tool execution.",
                    ToolChoiceResult = tc
                };
            }

            string draftName = request.DraftToolName;
            string finalName = request.FinalToolName;
            if (string.IsNullOrWhiteSpace(draftName)) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "missing_draft_tool_name",
                    ErrorMessage = "Draft tool name is required.",
                    ToolChoiceResult = tc
                };
            }

            string[] available = tc.AvailableTools ?? Array.Empty<string>();
            if (Array.BinarySearch(available, draftName, StringComparer.Ordinal) < 0) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "undeclared_draft_tool",
                    ErrorMessage = "Draft tool '" + RedactSafe(draftName) + "' is not declared in tools.",
                    ToolChoiceResult = tc
                };
            }

            if (tc.Kind == ToolChoiceKind.NamedFunction &&
                !string.Equals(draftName, tc.FunctionName, StringComparison.Ordinal)) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "tool_choice_name_mismatch",
                    ErrorMessage = "Draft tool '" + RedactSafe(draftName) + "' does not match required tool_choice '" +
                        RedactSafe(tc.FunctionName) + "'.",
                    ToolChoiceResult = tc
                };
            }

            if (string.IsNullOrWhiteSpace(finalName)) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "missing_final_tool_name",
                    ErrorMessage = "Final tool name is required.",
                    ToolChoiceResult = tc
                };
            }

            if (Array.BinarySearch(available, finalName, StringComparer.Ordinal) < 0) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "undeclared_final_tool",
                    ErrorMessage = "Final tool '" + RedactSafe(finalName) + "' is not declared in tools.",
                    ToolChoiceResult = tc
                };
            }

            if (tc.Kind == ToolChoiceKind.NamedFunction &&
                !string.Equals(finalName, tc.FunctionName, StringComparison.Ordinal)) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "tool_choice_policy",
                    ErrorCode = "tool_choice_name_mismatch",
                    ErrorMessage = "Final tool '" + RedactSafe(finalName) + "' does not match required tool_choice '" +
                        RedactSafe(tc.FunctionName) + "'.",
                    ToolChoiceResult = tc
                };
            }

            SwanSpeculativeHandle handle = speculativeSession.SubmitDraft(
                request.DraftId,
                draftName,
                request.DraftArgs,
                request.DraftRawStream);

            if (!handle.Accepted) {
                return new WorkbenchToolTurnResult {
                    Accepted = false,
                    Committed = false,
                    Stage = "swan_stage",
                    ErrorCode = handle.ReasonCode ?? "policy_blocked",
                    ErrorMessage = RedactSafe(handle.RejectedReason),
                    ToolChoiceResult = tc,
                    SpeculativeHandle = handle
                };
            }

            SwanCommitDecision decision = speculativeSession.Finalize(
                request.DraftId,
                finalName,
                request.FinalArgs,
                request.Timeout,
                request.FinalRawStream);

            string redactedOut = decision.Committed && decision.Output is string strOut
                ? RedactSafe(strOut)
                : null;

            return new WorkbenchToolTurnResult {
                Accepted = true,
                Committed = decision.Committed,
                Stage = "swan_finalize",
                ErrorCode = decision.Committed ? null : decision.Status.ToString(),
                ErrorMessage = decision.Committed ? null : RedactSafe(decision.DiscardedReason),
                ToolChoiceResult = tc,
                SpeculativeHandle = handle,
                CommitDecision = decision,
                RedactedOutput = redactedOut
            };
        }

        internal ConnectExporterBundle ExportConnectConfigs(
            ConnectTarget target,
            string appId = null,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null)
        {
            ThrowIfDisposed();
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (string.IsNullOrWhiteSpace(appId))
                return connectExporter.ExportAll(target, includeVdoNinjaMcp, honorThinkFalse);

            string norm = ConnectExporterService.NormalizeAndValidateAppId(appId);
            ConnectExporterBundle all = connectExporter.ExportAll(target, includeVdoNinjaMcp, honorThinkFalse);
            all.Exports = new Dictionary<string, ConnectAppExport>(StringComparer.Ordinal) {
                [norm] = all.Exports[norm]
            };
            return all;
        }

        internal Task<ConnectExporterBundle> ExportConnectConfigsAsync(
            Uri serverBaseUri,
            ConnectTarget target,
            string appId = null,
            bool? includeVdoNinjaMcp = null,
            bool? honorThinkFalse = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            return connectExporter.ExportWithFallbackAsync(
                serverBaseUri, target, appId, includeVdoNinjaMcp, honorThinkFalse, cancellationToken);
        }

        internal async Task<WorkbenchFleetPeersResult> FetchLoopbackFleetPeersAsync(
            string endpointUrl,
            ArcaneCapV1PeerFilter filter = null,
            DateTimeOffset? asOfUtc = null,
            TimeSpan? staleTtl = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            Uri validated;
            string errCode;
            string errMsg;
            if (!ArcaneCapV1PeerListService.TryValidateEndpointUri(
                endpointUrl, allowRemoteEndpoint: false, out validated, out errCode, out errMsg)) {
                return new WorkbenchFleetPeersResult {
                    FetchResult = new ArcaneCapV1FetchResult {
                        Success = false,
                        ErrorCode = errCode,
                        Error = RedactSafe(errMsg)
                    },
                    RankedPeers = Array.Empty<ArcaneCapV1PeerEntry>()
                };
            }

            ArcaneCapV1FetchResult fetch = await peerListService.FetchPeersAsync(
                validated.AbsoluteUri, asOfUtc, staleTtl, cancellationToken).ConfigureAwait(false);
            if (fetch != null && !fetch.Success && fetch.Error != null)
                fetch.Error = RedactSafe(fetch.Error);

            ArcaneCapV1PeerEntry[] ranked = (fetch != null && fetch.Success && fetch.Snapshot != null)
                ? (peerListService.FilterAndSortPeers(fetch.Snapshot, filter) ?? Array.Empty<ArcaneCapV1PeerEntry>())
                : Array.Empty<ArcaneCapV1PeerEntry>();

            return new WorkbenchFleetPeersResult {
                FetchResult = fetch,
                RankedPeers = ranked
            };
        }

        internal WorkbenchPresetSelection SelectWorkloadPreset(
            string presetId,
            string modelId = null,
            double? gpuVramMb = null,
            double? commitLimitMb = null,
            double? commitAvailMb = null,
            double? physTotalMb = null,
            bool? pagefileSystemManaged = null,
            WindowsMemoryCommitSnapshot commitOverride = null,
            int port = 8001,
            string host = "127.0.0.1",
            string scheme = "http",
            bool authRequired = false,
            bool? includeVdoNinjaMcp = null,
            bool honorThinkFalse = false,
            string obsLanHost = null)
        {
            ThrowIfDisposed();
            WorkloadPreset preset = WorkloadPresetCatalog.FindById(presetId);
            if (preset == null)
                throw new ArgumentException("Unknown workload preset '" + (presetId ?? "") + "'.", nameof(presetId));

            WorkloadModelChoice chosen = preset.PrimaryModel;
            if (!string.IsNullOrWhiteSpace(modelId)) {
                string normModel = modelId.Trim();
                chosen = new[] { preset.PrimaryModel }
                    .Concat(preset.AlternativeModels ?? Array.Empty<WorkloadModelChoice>())
                    .FirstOrDefault(m => m != null && string.Equals(m.ModelId, normModel, StringComparison.OrdinalIgnoreCase));
                if (chosen == null)
                    throw new ArgumentException("Model '" + normModel + "' is not configured in preset '" + preset.Id + "'.", nameof(modelId));
            }

            WorkloadFitBadge badge = preset.EvaluateFit(
                fitChecker,
                chosen,
                gpuVramMb,
                commitLimitMb,
                commitAvailMb,
                physTotalMb,
                pagefileSystemManaged,
                commitOverride);

            ConnectAppExport[] exports;
            if (preset.ConnectAppTargets == null || preset.ConnectAppTargets.Length == 0) {
                exports = Array.Empty<ConnectAppExport>();
            } else if (ReferenceEquals(chosen, preset.PrimaryModel)) {
                exports = preset.BuildConnectExports(
                    connectExporter, port, host, scheme, authRequired, includeVdoNinjaMcp, honorThinkFalse, obsLanHost);
            } else {
                var target = new ConnectTarget {
                    Host = host,
                    Port = port,
                    Scheme = scheme,
                    ModelId = chosen?.ModelId ?? "ajax-9b",
                    ContextLength = preset.RecommendedContext,
                    ObsLanHost = obsLanHost,
                    IncludeVdoNinjaMcp = includeVdoNinjaMcp ?? preset.RecommendedVdoNinjaMcpOptIn,
                    AuthRequired = authRequired,
                    HonorThinkFalse = honorThinkFalse
                };
                ConnectExporterBundle bundle = connectExporter.ExportAll(
                    target, includeVdoNinjaMcp ?? preset.RecommendedVdoNinjaMcpOptIn, honorThinkFalse);
                exports = preset.ConnectAppTargets
                    .Select(app => bundle.GetApp(app))
                    .Where(e => e != null)
                    .ToArray();
            }

            return new WorkbenchPresetSelection {
                Preset = preset,
                ModelChoice = chosen,
                FitBadge = badge,
                ConnectExports = exports
            };
        }

        internal PromptProgressTracker CreateProgressTracker()
        {
            ThrowIfDisposed();
            return new PromptProgressTracker();
        }

        internal IMiniCpmOmniSessionService CreateOmniSession(
            string endpointOrBaseUrl,
            MiniCpmOmniSessionOptions options = null)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(endpointOrBaseUrl))
                throw new ArgumentException("Realtime endpoint URL is required.", nameof(endpointOrBaseUrl));
            // Check raw input before inner .Trim() so leading/trailing control chars (e.g. "\n", "\r") fail closed.
            if (endpointOrBaseUrl.Any(char.IsControl))
                throw new ArgumentException("Realtime endpoint URL must not contain control characters.", nameof(endpointOrBaseUrl));

            // Strictly enforce loopback-only realtime URIs at the facade boundary even if caller
            // passes AllowRemoteWss=true inside options.
            Uri validated = MiniCpmOmniSessionService.ValidateRealtimeEndpointUri(
                endpointOrBaseUrl, allowRemoteWss: false);
            if (!string.IsNullOrEmpty(validated.UserInfo))
                throw new ArgumentException("Realtime endpoint URL must not contain embedded credentials.", nameof(endpointOrBaseUrl));

            MiniCpmOmniSessionOptions effOptions = CloneOptionsLockedToLoopback(options);
            return omniSessionFactory(effOptions);
        }

        static MiniCpmOmniSessionOptions CloneOptionsLockedToLoopback(MiniCpmOmniSessionOptions src)
        {
            if (src == null) return new MiniCpmOmniSessionOptions { AllowRemoteWss = false };
            var copy = new MiniCpmOmniSessionOptions {
                Model = src.Model,
                Modalities = src.Modalities == null ? null : (string[])src.Modalities.Clone(),
                Voice = src.Voice,
                Instructions = src.Instructions,
                InputAudioFormat = src.InputAudioFormat,
                OutputAudioFormat = src.OutputAudioFormat,
                TurnDetection = src.TurnDetection == null ? null : new OmniTurnDetectionConfig {
                    Type = src.TurnDetection.Type,
                    Threshold = src.TurnDetection.Threshold,
                    PrefixPaddingMs = src.TurnDetection.PrefixPaddingMs,
                    SilenceDurationMs = src.TurnDetection.SilenceDurationMs,
                    CreateResponse = src.TurnDetection.CreateResponse,
                    InterruptResponse = src.TurnDetection.InterruptResponse
                },
                PreserveThinking = src.PreserveThinking,
                ZeroArchive = src.ZeroArchive,
                TargetWidth = src.TargetWidth,
                TargetHeight = src.TargetHeight,
                AllowRemoteWss = false,
                MaxQueuedVideoFrames = src.MaxQueuedVideoFrames,
                MaxImageFrameBytes = src.MaxImageFrameBytes,
                ClientOptions = src.ClientOptions ?? new OmniRealtimeClientOptions()
            };
            copy.Validate();
            return copy;
        }

        internal WorkbenchDiagnosticSummary BuildDiagnosticSummary(WorkbenchPreflightSnapshot preflight = null)
        {
            ThrowIfDisposed();
            WorkbenchPreflightSnapshot snap = preflight ?? LastPreflight;

            WorkbenchEnvironmentNotice[] notices = snap != null && snap.EnvironmentNotices != null
                ? snap.EnvironmentNotices
                : InspectEnvironmentCompat();
            Dictionary<ArcanePathKind, PathResolutionResult> paths = snap != null && snap.ResolvedPaths != null
                ? snap.ResolvedPaths
                : ResolveAllPaths();

            var redactedEnv = new Dictionary<string, string>(StringComparer.Ordinal);
            int legacyEnvCount = 0;
            var warnings = new List<string>();
            foreach (var n in notices) {
                if (n == null) continue;
                if (n.UsedLegacyFallback || n.HasBothSet) legacyEnvCount++;
                if (n.Source != EnvironmentValueSource.Default) {
                    string keyLabel = n.MatchedVariable ?? n.CanonicalName;
                    redactedEnv[keyLabel] = RedactEnvValue(n.CanonicalName, n.LegacyName, n.RedactedValue ?? "");
                }
                if (!string.IsNullOrEmpty(n.DeprecationWarning)) {
                    string cleanW = RedactSafe(n.DeprecationWarning);
                    if (!warnings.Contains(cleanW)) warnings.Add(cleanW);
                }
            }

            // Also scan any extra non-default env entries passed to the facade so secrets in arbitrary
            // ARCANE_*/B70_* keys are redacted and never leak verbatim.
            if (env != null) {
                foreach (var kv in env) {
                    if (redactedEnv.ContainsKey(kv.Key)) continue;
                    if (kv.Value == null) continue;
                    redactedEnv[kv.Key] = RedactEnvValue(kv.Key, kv.Key, kv.Value);
                }
            }

            var redactedPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            int legacyPathCount = 0;
            foreach (var k in AllPathKinds) {
                PathResolutionResult r;
                if (!paths.TryGetValue(k, out r) || r == null) continue;
                if (r.UsedLegacyFallback || r.NeedsMigration) legacyPathCount++;
                redactedPaths[k.ToString().ToLowerInvariant()] = RedactSafe(r.ResolvedPath) + " (" + r.Source + ")";
                if (!string.IsNullOrEmpty(r.DeprecationWarning)) {
                    string cleanW = RedactSafe(r.DeprecationWarning);
                    if (!warnings.Contains(cleanW)) warnings.Add(cleanW);
                }
            }

            string cacheLine = "cache: not_scanned";
            if (snap?.CacheScanReport?.Summary != null) {
                var cs = snap.CacheScanReport.Summary;
                var zp = snap.ZeroDupPlan?.Summary;
                cacheLine = string.Format(
                    CultureInfo.InvariantCulture,
                    "cache: models={0}, duplicates={1}, planned_items={2}, download_saved_gib={3:0.00}, reclaimable_gib={4:0.00}",
                    cs.TotalModelEntries,
                    cs.DuplicateModelEntries,
                    zp?.TotalPlannedItems ?? 0,
                    zp?.DownloadGiBSaved ?? 0.0,
                    cs.TotalReclaimableGiBIfLinked);
            }

            string doctorLine = "doctor: not_run";
            if (snap != null && snap.DoctorChecks != null && snap.DoctorChecks.Length > 0) {
                doctorLine = string.Format(
                    CultureInfo.InvariantCulture,
                    "doctor: pass={0}, warn={1}, fail={2}, skip={3}",
                    snap.DoctorPassCount,
                    snap.DoctorWarnCount,
                    snap.DoctorFailCount,
                    snap.DoctorSkipCount);
            }

            string fitLine = "fit: not_run";
            if (snap?.FitResult != null) {
                fitLine = string.Format(
                    CultureInfo.InvariantCulture,
                    "fit: status={0}, source={1}, req_vram_mb={2}, gpu_vram_mb={3}, req_commit_mb={4}",
                    snap.FitResult.Fit,
                    snap.FitResult.Source,
                    snap.FitResult.RequiredVramMb,
                    snap.FitResult.GpuVramMb,
                    snap.FitResult.RequiredCommitMb);
            }

            string overall = snap != null
                ? snap.OverallStatus
                : (warnings.Count > 0 || legacyPathCount > 0 || legacyEnvCount > 0 ? "warn" : "ok");

            var sb = new StringBuilder();
            sb.Append("Arcane Workbench Diagnostic Summary [status=").Append(overall).AppendLine("]");
            sb.Append("legacy_env_count=").Append(legacyEnvCount)
              .Append(" legacy_path_count=").Append(legacyPathCount).AppendLine();
            sb.AppendLine(cacheLine);
            sb.AppendLine(doctorLine);
            sb.AppendLine(fitLine);
            foreach (var kv in redactedPaths.OrderBy(p => p.Key, StringComparer.Ordinal))
                sb.Append("path.").Append(kv.Key).Append('=').AppendLine(kv.Value);
            foreach (var kv in redactedEnv.OrderBy(e => e.Key, StringComparer.Ordinal))
                sb.Append("env.").Append(kv.Key).Append('=').AppendLine(kv.Value);
            for (int i = 0; i < warnings.Count; i++)
                sb.Append("warning=").AppendLine(warnings[i]);

            string summaryText = RedactSafe(sb.ToString().TrimEnd());

            return new WorkbenchDiagnosticSummary {
                GeneratedAtUtc = DateTimeOffset.UtcNow,
                OverallStatus = overall,
                LegacyEnvCount = legacyEnvCount,
                LegacyPathCount = legacyPathCount,
                DeprecationWarnings = warnings.Select(RedactSafe).ToArray(),
                RedactedPaths = redactedPaths,
                RedactedEnvVars = redactedEnv,
                CacheSummaryLine = RedactSafe(cacheLine),
                DoctorSummaryLine = RedactSafe(doctorLine),
                FitSummaryLine = RedactSafe(fitLine),
                SummaryText = summaryText
            };
        }

        // =====================================================================
        // Wave S4 / T2 / U1 / U2 / V1 / V2 Unified Facade Operations
        // =====================================================================

        internal K2FitEvaluation EvaluateNeverOomBudget(
            FitCheckRequest request,
            WindowsMemoryCommitSnapshot commitOverride = null,
            ulong vramOffloadedMiB = 0UL,
            ulong missingExpertMiB = 0UL,
            uint ringMode = 1u)
        {
            ThrowIfDisposed();
            return K2NeverOomGovernorService.EvaluateFitCommit(
                request,
                commitOverride,
                vramOffloadedMiB,
                missingExpertMiB,
                ringMode);
        }

        static bool TryMapHopActivationDtype(H4Dtype dtype, out H1ActivationDtype mapped)
        {
            switch (dtype) {
                case H4Dtype.Fp16:
                    mapped = H1ActivationDtype.Fp16;
                    return true;
                case H4Dtype.Bf16:
                    mapped = H1ActivationDtype.Bf16;
                    return true;
                case H4Dtype.Fp32:
                    mapped = H1ActivationDtype.Fp32;
                    return true;
                default:
                    mapped = H1ActivationDtype.Fp16;
                    return false;
            }
        }

        internal WorkbenchHybridMoEPlan PlanHybridAsymmetricMoE(
            in H4ModelSpec model,
            in H4BudgetSpec budget,
            H4ExpertEntry[] experts,
            H4DispatchInput? dispatchInput = null,
            HopPayloadSpec hopSpecOverride = null,
            bool coResidentServerDetected = false,
            double secondaryGpuFreeVramMiB = 16384.0)
        {
            ThrowIfDisposed();
            var result = new WorkbenchHybridMoEPlan();

            if (experts == null) {
                result.Accepted = false;
                result.ResidencyStatus = H4Status.ErrNullArg;
                result.RejectionCode = "h4_residency_failed";
                result.RejectionReason = RedactSafe(H4AsymmetricMoEPlannerService.StatusStr(H4Status.ErrNullArg));
                return result;
            }

            ulong totalExpertsU64 = (ulong)model.NumLayers * model.ExpertsPerLayer;
            if (totalExpertsU64 == 0UL || totalExpertsU64 > H4AsymmetricMoEPlannerService.MaxTotalExperts) {
                result.Accepted = false;
                result.ResidencyStatus = H4Status.ErrInvalidModel;
                result.RejectionCode = "h4_residency_failed";
                result.RejectionReason = RedactSafe(H4AsymmetricMoEPlannerService.StatusStr(H4Status.ErrInvalidModel));
                return result;
            }

            uint totalExperts = (uint)totalExpertsU64;
            var assignments = new H4Assignment[totalExperts];
            var summary = default(H4PlanSummary);
            H4Status resStatus = H4AsymmetricMoEPlannerService.PlanResidency(
                in model,
                in budget,
                experts,
                (uint)experts.Length,
                assignments,
                totalExperts,
                ref summary);
            result.ResidencyStatus = resStatus;
            if (resStatus != H4Status.Ok) {
                result.Accepted = false;
                result.RejectionCode = "h4_residency_failed";
                result.RejectionReason = RedactSafe(H4AsymmetricMoEPlannerService.StatusStr(resStatus));
                return result;
            }
            result.Assignments = assignments;
            result.ResidencySummary = summary;

            if (dispatchInput.HasValue) {
                result.DispatchEvaluated = true;
                var dIn = dispatchInput.Value;
                var dPlan = default(H4DispatchPlan);
                H4Status dispStatus = H4AsymmetricMoEPlannerService.PlanDispatch(in dIn, ref dPlan);
                result.DispatchStatus = dispStatus;
                if (dispStatus != H4Status.Ok) {
                    result.Accepted = false;
                    result.RejectionCode = "h4_dispatch_failed";
                    result.RejectionReason = RedactSafe(H4AsymmetricMoEPlannerService.StatusStr(dispStatus));
                    return result;
                }
                result.DispatchPlan = dPlan;
            }

            HopPayloadSpec effectiveHopSpec = hopSpecOverride;
            if (effectiveHopSpec == null) {
                H4Dtype actDt = dispatchInput.HasValue ? dispatchInput.Value.ActivationDtype : model.ActivationDtype;
                H1ActivationDtype hopDt;
                if (!TryMapHopActivationDtype(actDt, out hopDt)) {
                    result.Accepted = false;
                    result.RejectionCode = "unsupported_hop_activation_dtype";
                    result.RejectionReason = RedactSafe(
                        "Cannot derive H1 hop payload spec from H4 activation dtype '" + actDt +
                        "'; pass an explicit hopSpecOverride.");
                    return result;
                }

                uint batchTokens = dispatchInput.HasValue
                    ? (dispatchInput.Value.Tier1RoutedTokens > 0u ? dispatchInput.Value.Tier1RoutedTokens : dispatchInput.Value.BatchM)
                    : 1u;
                uint hiddenDim = dispatchInput.HasValue ? dispatchInput.Value.HiddenDim : model.HiddenDim;
                if (batchTokens > int.MaxValue || hiddenDim > int.MaxValue) {
                    result.Accepted = false;
                    result.RejectionCode = "payload_size_overflow";
                    result.RejectionReason = "Derived hop payload dimensions exceed Int32.MaxValue.";
                    return result;
                }

                effectiveHopSpec = new HopPayloadSpec {
                    BatchTokens = (int)Math.Max(1u, batchTokens),
                    HiddenDim = (int)Math.Max(1u, hiddenDim),
                    ActivationDtype = hopDt,
                    CoResidentServerDetected = coResidentServerDetected,
                    SecondaryGpuFreeVramMiB = secondaryGpuFreeVramMiB
                };
            }

            H1HopTransportPlan hopPlan = hopAdvisor.Plan(effectiveHopSpec);
            result.HopTransportPlan = hopPlan;
            if (!hopPlan.Accepted) {
                result.Accepted = false;
                result.RejectionCode = hopPlan.RejectionCode ?? "hop_plan_rejected";
                result.RejectionReason = RedactSafe(hopPlan.RejectionReason ?? "H1 hop transport plan rejected.");
                return result;
            }

            result.Accepted = true;
            return result;
        }

        static bool HasInvalidDriveOrAdsColon(string rawPath)
        {
            int idx = rawPath.IndexOf(':');
            if (idx < 0) return false;
            bool drivePrefix = idx == 1 && rawPath.Length >= 2 &&
                ((rawPath[0] >= 'A' && rawPath[0] <= 'Z') || (rawPath[0] >= 'a' && rawPath[0] <= 'z'));
            return !drivePrefix || rawPath.IndexOf(':', 2) >= 0;
        }

        static bool HasTraversalSegment(string rawPath)
        {
            string[] parts = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++) {
                string seg = parts[i];
                if (seg == "..") return true;
                if (seg.Length >= 2 && seg.StartsWith("..", StringComparison.Ordinal) && seg.TrimEnd('.', ' ').Length == 0)
                    return true;
            }
            return false;
        }

        static bool TryValidateSafeModelPath(
            string rawPath,
            string allowedBaseDirectory,
            out string fullPath,
            out Gm2Status failStatus,
            out string failMessage)
        {
            fullPath = null;
            failStatus = Gm2Status.ErrInvalidName;
            failMessage = null;

            if (string.IsNullOrWhiteSpace(rawPath)) {
                failStatus = Gm2Status.ErrNullArg;
                failMessage = "Model path must not be empty.";
                return false;
            }
            if (SwanSpeculativeToolGuard.HasControlChar(rawPath) || SwanSpeculativeToolGuard.HasInvisibleOrBidiChar(rawPath)) {
                failMessage = "Model path must not contain control or invisible/BiDi characters.";
                return false;
            }
            if (rawPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                rawPath.StartsWith("//?/", StringComparison.Ordinal) ||
                rawPath.StartsWith("//./", StringComparison.Ordinal) ||
                rawPath.StartsWith(@"\??\", StringComparison.Ordinal)) {
                failMessage = "Windows device paths are forbidden for GGUF compatibility preflight.";
                return false;
            }
            if (rawPath.StartsWith(@"\\", StringComparison.Ordinal) || rawPath.StartsWith("//", StringComparison.Ordinal)) {
                failMessage = "UNC network paths are forbidden for GGUF compatibility preflight.";
                return false;
            }
            if (HasInvalidDriveOrAdsColon(rawPath)) {
                failMessage = "Alternate data stream ':' marker is forbidden in GGUF model path.";
                return false;
            }
            if (HasTraversalSegment(rawPath)) {
                failMessage = "Path traversal ('..') is forbidden in GGUF model path.";
                return false;
            }

            try {
                string resolved = Path.GetFullPath(rawPath);
                string root = Path.GetPathRoot(resolved);
                bool isDriveRoot = !string.IsNullOrEmpty(root) &&
                    string.Equals(
                        resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase);
                fullPath = isDriveRoot
                    ? root
                    : resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            } catch (Exception ex) {
                failMessage = "Invalid GGUF model path: " + ex.Message;
                return false;
            }

            if (!string.IsNullOrEmpty(allowedBaseDirectory)) {
                string baseFull;
                Gm2Status baseStatus;
                string baseMsg;
                if (!TryValidateSafeModelPath(allowedBaseDirectory, null, out baseFull, out baseStatus, out baseMsg)) {
                    failStatus = baseStatus;
                    failMessage = "Invalid allowedBaseDirectory: " + baseMsg;
                    return false;
                }
                if (!SwanSpeculativeToolGuard.IsWithinRoot(fullPath, baseFull)) {
                    failMessage = "GGUF model path escapes allowedBaseDirectory.";
                    return false;
                }
            }

            // Walk path and ancestors checking reparse points without trimming drive root trailing '\'.
            string current = fullPath;
            for (int step = 0; step < 256 && !string.IsNullOrEmpty(current); step++) {
                try {
                    if (File.Exists(current) || Directory.Exists(current)) {
                        FileAttributes attrs = File.GetAttributes(current);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) {
                            failMessage = "Reparse point (symlink/junction) forbidden in GGUF model path: " + current;
                            return false;
                        }
                    }
                } catch (UnauthorizedAccessException) {
                    failMessage = "Access denied inspecting GGUF model path attributes.";
                    return false;
                } catch (IOException) {
                    failMessage = "I/O error inspecting GGUF model path attributes.";
                    return false;
                }

                string root = Path.GetPathRoot(current);
                if (!string.IsNullOrEmpty(root) &&
                    string.Equals(
                        current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase)) {
                    break;
                }

                DirectoryInfo parent = Directory.GetParent(current);
                if (parent == null) break;
                string next = parent.FullName;
                if (string.Equals(next, current, StringComparison.OrdinalIgnoreCase)) break;
                current = next;
            }

            return true;
        }

        internal Gm2PreflightReport AuditGgufModelCompatibility(
            string modelPath,
            Gm2PreflightOptions options = null,
            string allowedBaseDirectory = null)
        {
            ThrowIfDisposed();
            string safePath;
            Gm2Status failStatus;
            string failMsg;
            if (!TryValidateSafeModelPath(modelPath, allowedBaseDirectory, out safePath, out failStatus, out failMsg)) {
                return new Gm2PreflightReport {
                    Verdict = Gm2PreflightVerdict.Fail,
                    Status = failStatus,
                    Alignment = 32UL,
                    Message = RedactSafe(failMsg)
                };
            }

            Gm2PreflightReport report = GgufM2CompatOracleService.PreflightGgufFile(safePath, options);
            if (report != null && report.Message != null)
                report.Message = RedactSafe(report.Message);
            return report;
        }

        internal KvqGateEvaluation EvaluateKvqsaRoutingGate(in KvqGateConfig config)
        {
            ThrowIfDisposed();
            return K15KvqsaRoutingService.EvaluateGateResult(in config);
        }

        internal KvqTopKResult SelectKvqsaTopKPages(
            in KvqGateConfig gateConfig,
            in KvqIndexTag tableTag,
            in KvqIndexTag expectedTag,
            float[] scores,
            uint kOlder,
            KvqSelectOrder order = KvqSelectOrder.AscPageId,
            bool includeSelectedScores = false)
        {
            ThrowIfDisposed();
            var gateDec = default(KvqGateDecision);
            KvqStatus gateSt = K15KvqsaRoutingService.EvaluateGate(in gateConfig, ref gateDec);
            if (gateSt != KvqStatus.Ok) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = gateSt,
                    StatusText = K15KvqsaRoutingService.StatusStr(gateSt)
                };
            }
            if (!gateDec.Enabled) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = KvqStatus.ErrGateDisabled,
                    StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.ErrGateDisabled),
                    GateDecision = gateDec
                };
            }

            if (scores == null) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = KvqStatus.ErrNullPtr,
                    StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.ErrNullPtr),
                    GateDecision = gateDec
                };
            }
            if (gateConfig.CtxLen != tableTag.CtxLen || gateConfig.PRecentTokens != tableTag.PRecentTokens) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = KvqStatus.ErrShapeMismatch,
                    StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.ErrShapeMismatch),
                    GateDecision = gateDec
                };
            }

            var pin = default(KvqPinRange);
            KvqStatus pinSt = K15KvqsaRoutingService.ComputePinRange(
                tableTag.CtxLen, tableTag.PageSize, tableTag.PRecentTokens, ref pin);
            if (pinSt != KvqStatus.Ok) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = pinSt,
                    StatusText = K15KvqsaRoutingService.StatusStr(pinSt),
                    GateDecision = gateDec
                };
            }
            if (tableTag.NumPages != pin.TotalPages || scores.Length != (int)pin.TotalPages) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = KvqStatus.ErrShapeMismatch,
                    StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.ErrShapeMismatch),
                    GateDecision = gateDec
                };
            }
            if (kOlder > pin.OlderCount) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = KvqStatus.ErrKOutOfBounds,
                    StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.ErrKOutOfBounds),
                    GateDecision = gateDec
                };
            }

            uint totalSelected = pin.PinnedCount + kOlder;
            var outIds = new uint[totalSelected];
            float[] outScores = includeSelectedScores ? new float[totalSelected] : null;
            uint[] scratch = kOlder > 0u ? new uint[kOlder] : null;
            var meta = default(KvqSelectMeta);

            KvqStatus rc = K15KvqsaRoutingService.RunGatedTopK(
                in gateConfig,
                in tableTag,
                in expectedTag,
                scores,
                scores.Length,
                kOlder,
                order,
                ref gateDec,
                outIds,
                outScores,
                ref meta,
                scratch);
            if (rc != KvqStatus.Ok) {
                return new KvqTopKResult {
                    Succeeded = false,
                    Status = rc,
                    StatusText = K15KvqsaRoutingService.StatusStr(rc),
                    GateDecision = gateDec
                };
            }

            return new KvqTopKResult {
                Succeeded = true,
                Status = KvqStatus.Ok,
                StatusText = K15KvqsaRoutingService.StatusStr(KvqStatus.Ok),
                GateDecision = gateDec,
                Meta = meta,
                SelectedPageIds = outIds,
                SelectedScores = outScores ?? Array.Empty<float>()
            };
        }

        internal WorkbenchStickyRouteResult RouteStickyFleetRequest(
            H6RoutingRequest request,
            double? now = null,
            ISet<string> excludePeerIds = null,
            bool reserve = false)
        {
            ThrowIfDisposed();
            try {
                H6RoutingDecision decision = stickyRouter.Route(request, now, excludePeerIds, reserve);
                string diag = string.Format(
                    CultureInfo.InvariantCulture,
                    "sticky_route=ok peer={0} model={1} score={2:0.####} reason={3} sticky_hit={4} aux_offloaded={5} circuit={6}",
                    decision.PeerId,
                    decision.ModelId,
                    decision.Score,
                    decision.Reason,
                    decision.StickyHit ? "true" : "false",
                    decision.AuxOffloaded ? "true" : "false",
                    H6ParallaxConstants.ToWire(decision.CircuitState));
                if (!string.IsNullOrEmpty(decision.SessionDigest))
                    diag += " session_digest=" + decision.SessionDigest;

                return new WorkbenchStickyRouteResult {
                    Succeeded = true,
                    Decision = decision,
                    RedactedDiagnostic = RedactSafe(H6TelemetryScrubber.ScrubSensitiveText(diag))
                };
            } catch (H6RouterException ex) {
                string safeMsg = RedactSafe(H6TelemetryScrubber.ScrubSensitiveText(ex.SafeMessage));
                string safeDiag = RedactSafe(H6TelemetryScrubber.ScrubSensitiveText(
                    "sticky_route=failed error_code=" + ex.Code + " error=" + safeMsg));
                return new WorkbenchStickyRouteResult {
                    Succeeded = false,
                    ErrorCode = ex.Code,
                    ErrorMessage = safeMsg,
                    RedactedDiagnostic = safeDiag
                };
            }
        }

        internal IkcKernelScanVerificationResult VerifyIkcReceipt(
            string rawJson,
            bool strictZeroSpill = true)
        {
            ThrowIfDisposed();
            IkcKernelScanVerificationResult res = ikcVerifier.VerifyKernelScanReceiptJson(rawJson, strictZeroSpill);
            if (res != null && res.ErrorMessage != null)
                res.ErrorMessage = RedactSafe(res.ErrorMessage);
            return res;
        }

        internal IkcCrossVendorVerificationResult VerifyIkcCrossVendorReceipt(
            string rawJson,
            double minSqnrDb = IkcReceiptVerifierService.DefaultMinSqnrDb,
            IkcCrossVendorVerifyOptions options = null)
        {
            ThrowIfDisposed();
            IkcCrossVendorVerificationResult res = ikcVerifier.VerifyCrossVendorReceiptJson(rawJson, minSqnrDb, options);
            if (res != null && res.ErrorMessage != null)
                res.ErrorMessage = RedactSafe(res.ErrorMessage);
            return res;
        }

        internal SupportBundleDocument ExportRedactedSupportBundle(SupportBundleExportRequest request = null)
        {
            ThrowIfDisposed();
            var src = request ?? new SupportBundleExportRequest();
            WorkbenchPreflightSnapshot snap = src.PreflightSnapshot ?? LastPreflight;
            WorkbenchDiagnosticSummary diag = src.DiagnosticSummary ?? BuildDiagnosticSummary(snap);

            var enriched = new SupportBundleExportRequest {
                Workbench = src.Workbench ?? this,
                PreflightSnapshot = snap,
                DiagnosticSummary = diag,
                ExtraEnvironmentVars = src.ExtraEnvironmentVars,
                IkcKernelScan = src.IkcKernelScan,
                IkcCrossVendor = src.IkcCrossVendor,
                NumericsReport = src.NumericsReport,
                HopPlan = src.HopPlan,
                HopTelemetry = src.HopTelemetry,
                CustomNotes = src.CustomNotes,
                ErrorStrings = src.ErrorStrings,
                ScrubLocalUserPaths = src.ScrubLocalUserPaths,
                LocalUserNameOverride = src.LocalUserNameOverride,
                GeneratedAtUtc = src.GeneratedAtUtc,
                MaxBundleBytes = src.MaxBundleBytes
            };
            return supportBundleExporter.BuildBundle(enriched);
        }

        internal SupportBundleWriteResult WriteRedactedSupportBundle(
            string targetDirectory,
            SupportBundleExportRequest request = null,
            string allowedBaseDirectory = null,
            string fileStem = SupportBundleExporterService.DefaultFileStem)
        {
            ThrowIfDisposed();
            SupportBundleDocument bundle = ExportRedactedSupportBundle(request);
            return supportBundleExporter.WriteBundleToDirectory(
                bundle,
                targetDirectory,
                allowedBaseDirectory,
                fileStem,
                request != null ? request.MaxBundleBytes : SupportBundleExporterService.DefaultMaxBundleBytes);
        }

        internal LoomKvEncodeResult CompressLoomKvTile(
            ushort[] bf16Data,
            in LkvTsTileDesc desc,
            LkvCodebook codebook = null,
            bool forceRaw = false)
        {
            ThrowIfDisposed();
            return LoomKvTileStreamService.EncodeTile(bf16Data, in desc, codebook, forceRaw);
        }

        internal LoomKvDecodeResult DecompressLoomKvTile(
            byte[] wireBytes,
            LkvTsExpected expected = null,
            int? wireLengthOverride = null)
        {
            ThrowIfDisposed();
            return LoomKvTileStreamService.DecodeTile(wireBytes, expected, wireLengthOverride);
        }

        internal LoomKvCompressionEstimate EstimateLoomKvCompression(
            ushort[] bf16Sample,
            uint rows,
            uint cols)
        {
            ThrowIfDisposed();
            LoomKvCompressionEstimate est = LoomKvTileStreamService.EstimateCompression(bf16Sample, rows, cols);
            if (est != null && est.ProvenanceTag != null)
                est.ProvenanceTag = RedactSafe(est.ProvenanceTag);
            return est;
        }

        internal BigRabbitMoEPlanResult PlanBigRabbitMoEBatch(
            BrGpuSku sku,
            uint ctxTokens,
            uint maxDemandBatch,
            BrMoeModelConfig? modelOverride = null,
            double initAlphaMiss = 1.4,
            double initBetaStep = 5.6,
            double lambdaForget = 0.95,
            double initCovDiag = 10.0)
        {
            ThrowIfDisposed();
            BigRabbitMoEPlanResult plan = BigRabbitCodaPlannerService.PlanMoEBatch(
                sku, ctxTokens, maxDemandBatch, modelOverride,
                initAlphaMiss, initBetaStep, lambdaForget, initCovDiag);
            if (plan != null && plan.Note != null)
                plan.Note = RedactSafe(plan.Note);
            return plan;
        }

        internal CodaOffloadSimReport SimulateCodaKvOffload(in CodaSimConfig config)
        {
            ThrowIfDisposed();
            CodaOffloadSimReport report = BigRabbitCodaPlannerService.SimulateCodaOffloadReport(in config);
            if (report != null && report.Note != null)
                report.Note = RedactSafe(report.Note);
            return report;
        }

        internal H8LanWaterfillPlanResult PlanLanPipelineWaterfill(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy = null,
            double alphaPrefillBlend = 0.0,
            string solver = "dp_hamilton")
        {
            ThrowIfDisposed();
            H8LanWaterfillPlanResult res = H8LanPpWaterfillService.TryPlanLanPp(
                peers, model, policy, alphaPrefillBlend, solver);
            if (res != null) {
                if (res.ErrorMessage != null)
                    res.ErrorMessage = RedactSafe(res.ErrorMessage);
                if (res.RedactedDiagnostic != null)
                    res.RedactedDiagnostic = RedactSafe(res.RedactedDiagnostic);
                if (res.Plan != null) {
                    if (res.Plan.PrivacyDisclosure != null)
                        res.Plan.PrivacyDisclosure = RedactSafe(res.Plan.PrivacyDisclosure);
                    if (res.Plan.Telemetry != null)
                        res.Plan.Telemetry = (Dictionary<string, object>)H8LanPpWaterfillService.ScrubTelemetry(res.Plan.Telemetry);
                    if (res.Plan.Warnings != null) {
                        var safeWarnings = new string[res.Plan.Warnings.Length];
                        for (int i = 0; i < res.Plan.Warnings.Length; i++)
                            safeWarnings[i] = RedactSafe(res.Plan.Warnings[i]);
                        res.Plan.Warnings = safeWarnings;
                    }
                }
            }
            return res;
        }

        internal H8TrustEvaluationResult EvaluateLanTrustTier(
            IList<H8PeerSpec> peers,
            H8ModelSpec model,
            H8TrustPolicy policy = null)
        {
            ThrowIfDisposed();
            H8TrustEvaluationResult res = H8LanPpWaterfillService.EvaluateTrustTier(peers, model, policy);
            if (res != null) {
                if (res.ErrorMessage != null)
                    res.ErrorMessage = RedactSafe(res.ErrorMessage);
                if (res.RedactedDiagnostic != null)
                    res.RedactedDiagnostic = RedactSafe(res.RedactedDiagnostic);
                if (res.PrivacyDisclosure != null)
                    res.PrivacyDisclosure = RedactSafe(res.PrivacyDisclosure);
                if (res.Telemetry != null)
                    res.Telemetry = (Dictionary<string, object>)H8LanPpWaterfillService.ScrubTelemetry(res.Telemetry);
                if (res.Warnings != null) {
                    var safeWarnings = new string[res.Warnings.Length];
                    for (int i = 0; i < res.Warnings.Length; i++)
                        safeWarnings[i] = RedactSafe(res.Warnings[i]);
                    res.Warnings = safeWarnings;
                }
            }
            return res;
        }

        internal K8PlateauTreeGdnEvaluation EvaluatePlateauTreeGdn(K8PlateauTreeGdnRequest request)
        {
            ThrowIfDisposed();
            K8PlateauTreeGdnEvaluation eval = K8PlateauTreeGdnService.Evaluate(request);
            if (eval != null && eval.Diagnostic != null)
                eval.Diagnostic = RedactSafe(eval.Diagnostic);
            return eval;
        }

        internal H5SuiteReceipt EvaluateCrossVendorFourGate(
            H5SuiteRequest request,
            H5SuiteOptions options = null)
        {
            ThrowIfDisposed();
            H5SuiteReceipt receipt = H5CrossVendorFourGateService.EvaluateSuite(request, options);
            ScrubH5Receipt(receipt);
            return receipt;
        }

        internal H5SuiteReceipt EvaluateCrossVendorFourGateJson(
            string rawJson,
            string baseDir = null,
            H5SuiteOptions options = null)
        {
            ThrowIfDisposed();
            H5SuiteReceipt receipt = H5CrossVendorFourGateService.EvaluateSuiteJson(rawJson, baseDir, options);
            ScrubH5Receipt(receipt);
            return receipt;
        }

        static void ScrubH5Receipt(H5SuiteReceipt receipt)
        {
            if (receipt == null) return;
            if (receipt.Warnings != null) {
                for (int i = 0; i < receipt.Warnings.Length; i++) {
                    if (receipt.Warnings[i] != null && receipt.Warnings[i].Message != null)
                        receipt.Warnings[i].Message = RedactSafe(receipt.Warnings[i].Message);
                }
            }
            if (receipt.Findings != null) {
                for (int i = 0; i < receipt.Findings.Length; i++) {
                    if (receipt.Findings[i] != null && receipt.Findings[i].Message != null)
                        receipt.Findings[i].Message = RedactSafe(receipt.Findings[i].Message);
                }
            }
        }

        internal I7ConformanceReceipt EvaluateBlackBoxConformance(I7ConformanceRequest request)
        {
            ThrowIfDisposed();
            I7ConformanceReceipt receipt = I7BlackBoxConformanceService.Evaluate(request);
            ScrubI7Receipt(receipt);
            return receipt;
        }

        internal async Task<I7ConformanceReceipt> EvaluateBlackBoxConformanceAsync(
            I7ConformanceRequest request,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            I7ConformanceReceipt receipt = await I7BlackBoxConformanceService
                .EvaluateAsync(request, cancellationToken)
                .ConfigureAwait(false);
            ScrubI7Receipt(receipt);
            return receipt;
        }

        static void ScrubI7Receipt(I7ConformanceReceipt receipt)
        {
            if (receipt == null) return;
            if (receipt.ErrorMessage != null)
                receipt.ErrorMessage = RedactSafe(receipt.ErrorMessage);
            if (receipt.Warnings != null) {
                for (int i = 0; i < receipt.Warnings.Length; i++)
                    receipt.Warnings[i] = RedactSafe(receipt.Warnings[i]);
            }
            if (receipt.ValidationErrors != null) {
                for (int i = 0; i < receipt.ValidationErrors.Length; i++)
                    receipt.ValidationErrors[i] = RedactSafe(receipt.ValidationErrors[i]);
            }
            if (receipt.Checks != null) {
                for (int i = 0; i < receipt.Checks.Length; i++) {
                    if (receipt.Checks[i] != null && receipt.Checks[i].Summary != null)
                        receipt.Checks[i].Summary = RedactSafe(receipt.Checks[i].Summary);
                }
            }
        }

        // =====================================================================
        // Wave W4: U8 Energy & Agent Usage + M1/U1/U3 Reasoning / Router / Bridge
        // =====================================================================

        internal U8UsageEvent RecordAgentUsageAndEnergy(U8UsageRecordRequest request, bool failSafe = false)
        {
            ThrowIfDisposed();
            return failSafe
                ? usageTracker.RecordRequestSafe(request)
                : usageTracker.RecordRequest(request);
        }

        internal U8ExportResult ExportAgentUsageMetrics(
            string format = "json",
            double? nowTs = null,
            double? windowS = null,
            int maxAgents = 8,
            string metricPrefix = "arcane_usage",
            int indent = 0)
        {
            ThrowIfDisposed();
            string fmt = (format ?? "json").Trim().ToLowerInvariant();
            switch (fmt) {
                case "json":
                    return new U8ExportResult {
                        Format = "json",
                        ContentType = "application/json",
                        Payload = RedactSafe(usageTracker.ExportJson(nowTs, windowS, indent))
                    };
                case "ui":
                case "ui_strip": {
                    var stripObj = usageTracker.ExportUiStrip(nowTs, windowS, maxAgents);
                    return new U8ExportResult {
                        Format = "ui",
                        ContentType = "application/json",
                        Payload = RedactSafe(U8JsonWriter.Serialize(stripObj, indent)),
                        UiStripObject = stripObj
                    };
                }
                case "prometheus":
                case "prom":
                    return new U8ExportResult {
                        Format = "prometheus",
                        ContentType = "text/plain; version=0.0.4",
                        Payload = RedactSafe(usageTracker.ExportPrometheus(nowTs, windowS, metricPrefix))
                    };
                case "top":
                case "b70_top":
                    return new U8ExportResult {
                        Format = "top",
                        ContentType = "text/plain; charset=utf-8",
                        Payload = RedactSafe(usageTracker.FormatB70TopTable(nowTs, windowS))
                    };
                default:
                    throw new ArgumentException("Unknown usage export format '" + RedactSafe(format) + "'.", nameof(format));
            }
        }

        internal NormalizedReasoning NormalizeReasoningRequest(ReasoningNormalizeRequest request)
        {
            ThrowIfDisposed();
            NormalizedReasoning res = ReasoningNormalizer.Normalize(request);
            if (res != null && res.Warnings != null) {
                for (int i = 0; i < res.Warnings.Length; i++)
                    res.Warnings[i] = RedactSafe(res.Warnings[i]);
            }
            return res;
        }

        internal AjaxRouterResult FilterToolsWithAjaxRouter(
            AjaxRouterRequest request,
            HttpMessageHandler handler = null)
        {
            ThrowIfDisposed();
            AjaxRouterResult res = AjaxRouterHarness.FilterToolsWithRouter(request, handler);
            ScrubAjaxRouterResult(res);
            return res;
        }

        internal async Task<AjaxRouterResult> FilterToolsWithAjaxRouterAsync(
            AjaxRouterRequest request,
            HttpMessageHandler handler = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            AjaxRouterResult res = await AjaxRouterHarness
                .FilterToolsWithRouterAsync(request, handler, cancellationToken)
                .ConfigureAwait(false);
            ScrubAjaxRouterResult(res);
            return res;
        }

        static void ScrubAjaxRouterResult(AjaxRouterResult res)
        {
            if (res == null) return;
            if (res.RouterReason != null)
                res.RouterReason = RedactSafe(AjaxRouterHarness.RedactSecrets(res.RouterReason));
            if (res.ErrorRedacted != null)
                res.ErrorRedacted = RedactSafe(AjaxRouterHarness.RedactSecrets(res.ErrorRedacted));
            if (res.SchemaErrors != null) {
                for (int i = 0; i < res.SchemaErrors.Length; i++)
                    res.SchemaErrors[i] = RedactSafe(AjaxRouterHarness.RedactSecrets(res.SchemaErrors[i]));
            }
        }

        internal BridgeValidationResult ValidateOdysseusDockerBridge(BridgeValidationRequest request)
        {
            ThrowIfDisposed();
            BridgeValidationResult res = OdysseusBridgeValidator.Validate(request);
            if (res != null) {
                if (res.AuthTokenSummary != null && res.AuthTokenSummary.Error != null)
                    res.AuthTokenSummary.Error = RedactSafe(res.AuthTokenSummary.Error);
                if (res.Findings != null) {
                    for (int i = 0; i < res.Findings.Length; i++) {
                        if (res.Findings[i] != null && res.Findings[i].Message != null)
                            res.Findings[i].Message = RedactSafe(res.Findings[i].Message);
                    }
                }
            }
            return res;
        }

        // =====================================================================
        // Wave W5: K3 WDDM Batch/Cache Oracle + M1/M11/M13 Watchlist Policy Oracle
        // =====================================================================

        internal K3WPolicyEvaluationResult EvaluateWddmBatchAndCachePolicy(K3WPolicyEvaluationRequest request)
        {
            ThrowIfDisposed();
            K3WPolicyEvaluationResult res = wddmOracle.EvaluatePolicy(request);
            if (res != null) {
                if (res.Summary != null)
                    res.Summary = RedactSafe(res.Summary);
                if (res.RejectionReasons != null) {
                    for (int i = 0; i < res.RejectionReasons.Length; i++)
                        res.RejectionReasons[i] = RedactSafe(res.RejectionReasons[i]);
                }
            }
            return res;
        }

        internal M1WatchlistValidationResult ValidateWatchlistCatalogEntry(
            M1WatchlistEntry entry,
            M1WatchlistValidationOptions options = null)
        {
            ThrowIfDisposed();
            M1WatchlistValidationResult res = watchlistOracle.ValidateEntry(entry, options);
            if (res != null) {
                if (res.Errors != null) {
                    for (int i = 0; i < res.Errors.Length; i++)
                        res.Errors[i] = RedactSafe(res.Errors[i]);
                }
                if (res.Warnings != null) {
                    for (int i = 0; i < res.Warnings.Length; i++)
                        res.Warnings[i] = RedactSafe(res.Warnings[i]);
                }
                if (res.RequiredNotices != null) {
                    for (int i = 0; i < res.RequiredNotices.Length; i++)
                        res.RequiredNotices[i] = RedactSafe(res.RequiredNotices[i]);
                }
            }
            return res;
        }

        // =====================================================================
        // Wave W8: M7 v1.1 Streaming Loop-Breaker / Tier-1 Presets +
        //          K13 Launch-Budget / KL-Gate / Intel KB 000103639 Disambiguator
        // =====================================================================

        internal M7StreamingLoopBreaker CreateStreamingLoopBreaker(
            M7LoopBreakerConfig config = null,
            string requestId = null,
            string presetId = null)
        {
            ThrowIfDisposed();
            M7LoopBreakerConfig effective = config;
            if (effective == null && !string.IsNullOrWhiteSpace(presetId))
                effective = M7LoopBreakerConfig.ForPresetId(presetId);
            return new M7StreamingLoopBreaker(effective, requestId);
        }

        internal M7PreserveThinkingResult EnforcePreserveThinkingPolicy(
            IDictionary<string, object> requestKwargs,
            bool allowUnsafeSkipThinking = false)
        {
            ThrowIfDisposed();
            M7PreserveThinkingResult res = M7StreamingLoopBreaker.EnforcePreserveThinking(
                requestKwargs, allowUnsafeSkipThinking);
            if (res != null && res.Warnings != null) {
                for (int i = 0; i < res.Warnings.Length; i++)
                    res.Warnings[i] = RedactSafe(res.Warnings[i]);
            }
            return res;
        }

        internal M7VerificationResult VerifyTier1PresetPolicy(M7Tier1Preset preset)
        {
            ThrowIfDisposed();
            M7VerificationResult res = M7Tier1PresetVerifier.VerifyPresetPolicy(preset);
            ScrubM7VerificationResult(res);
            return res;
        }

        internal M7VerificationResult VerifyTier1PresetPolicy(M7PresetManifest manifest)
        {
            ThrowIfDisposed();
            M7VerificationResult res = M7Tier1PresetVerifier.VerifyManifestOffline(
                manifest ?? M7Tier1PresetVerifier.GetBuiltInManifest());
            ScrubM7VerificationResult(res);
            return res;
        }

        static void ScrubM7VerificationResult(M7VerificationResult res)
        {
            if (res == null || res.Errors == null) return;
            for (int i = 0; i < res.Errors.Length; i++)
                res.Errors[i] = RedactSafe(K13ContribRolloutValidator.ScrubSensitiveText(res.Errors[i]));
        }

        internal K13LaunchBudgetGateResult EvaluateLaunchBudgetGate(
            string candidateJson,
            string baselineManifestJson,
            K13LaunchBudgetOptions options = null,
            string candidatePath = "candidate.json",
            string baselinePath = "baseline_manifest.json")
        {
            ThrowIfDisposed();
            K13LaunchBudgetGateResult res = K13LaunchBudgetEvaluator.EvaluateJson(
                candidateJson, baselineManifestJson, options, candidatePath, baselinePath);
            ScrubK13Findings(res != null ? res.Findings : null);
            return res;
        }

        internal K13LaunchBudgetGateResult EvaluateLaunchBudgetCsvGate(
            string candidateCsv,
            string metaJson,
            string baselineCsvOrManifestJson,
            K13LaunchBudgetOptions options = null,
            string candidatePath = "candidate.csv",
            string baselinePath = "baseline.csv")
        {
            ThrowIfDisposed();
            K13LaunchBudgetGateResult res = K13LaunchBudgetEvaluator.EvaluateCsv(
                candidateCsv, metaJson, baselineCsvOrManifestJson, options, candidatePath, baselinePath);
            ScrubK13Findings(res != null ? res.Findings : null);
            return res;
        }

        internal K13KlGateResult EvaluateStreamingKlGate(
            Stream refStream,
            Stream candStream,
            int vocabSize,
            K13KlGateOptions options = null)
        {
            ThrowIfDisposed();
            K13KlGateResult res = K13KlGateEvaluator.EvaluateStreams(refStream, candStream, vocabSize, options);
            ScrubK13Findings(res != null ? res.Findings : null);
            return res;
        }

        internal K13KlGateResult EvaluateStreamingKlGate(
            float[] refLogits,
            float[] candLogits,
            int vocabSize,
            K13KlGateOptions options = null)
        {
            ThrowIfDisposed();
            K13KlGateResult res = K13KlGateEvaluator.EvaluateArrays(refLogits, candLogits, vocabSize, options);
            ScrubK13Findings(res != null ? res.Findings : null);
            return res;
        }

        internal K13B65DisambiguationResult DisambiguateB65GpuHardware(K13B65DisambiguationRequest request)
        {
            ThrowIfDisposed();
            K13B65DisambiguationResult res = K13ContribRolloutValidator.DisambiguateB65Hardware(request);
            if (res != null) {
                if (res.Diagnostic != null)
                    res.Diagnostic = RedactSafe(K13ContribRolloutValidator.ScrubSensitiveText(res.Diagnostic));
                if (res.EvidenceSignals != null) {
                    for (int i = 0; i < res.EvidenceSignals.Length; i++)
                        res.EvidenceSignals[i] = RedactSafe(K13ContribRolloutValidator.ScrubSensitiveText(res.EvidenceSignals[i]));
                }
                ScrubK13Findings(res.Findings);
            }
            return res;
        }

        internal K13ContribValidationResult ValidateContribReceiptJson(
            string rawJson,
            string filePath = "contrib.json",
            bool strictWarnings = false)
        {
            ThrowIfDisposed();
            K13ContribValidationResult res = K13ContribRolloutValidator.ValidateContribJson(
                rawJson, filePath, strictWarnings);
            ScrubK13Findings(res != null ? res.Findings : null);
            return res;
        }

        static void ScrubK13Findings(K13Finding[] findings)
        {
            if (findings == null) return;
            for (int i = 0; i < findings.Length; i++) {
                if (findings[i] != null && findings[i].Message != null)
                    findings[i].Message = RedactSafe(K13ContribRolloutValidator.ScrubSensitiveText(findings[i].Message));
            }
        }

        // =====================================================================
        // Wave W9: U2+U5+U6 Oversight / Fit-Card / Safe-Trash / LAN PIN / Pause
        //          + M11 v1.1 Audio / Omni Compat & License-Collision Guard
        // =====================================================================

        internal Dictionary<string, object> BuildOversightSnapshot(U2OversightSnapshotRequest request)
        {
            ThrowIfDisposed();
            Dictionary<string, object> snap = U2TelemetrySse.BuildOversightSnapshot(request);
            return (Dictionary<string, object>)U2TelemetrySse.RedactSecrets(snap);
        }

        internal U2OversightPlainEnglishView FormatOversightPlainEnglish(U2OversightSnapshotRequest request)
        {
            ThrowIfDisposed();
            return U2TelemetrySse.FormatOversightPlainEnglish(request);
        }

        internal U2OversightPlainEnglishView FormatOversightPlainEnglish(IDictionary<string, object> snapshot)
        {
            ThrowIfDisposed();
            return U2TelemetrySse.FormatOversightPlainEnglish(snapshot);
        }

        internal U5FitCardBundle EvaluateFitCardAndCommit(U5FitCardRequest request)
        {
            ThrowIfDisposed();
            U5FitCardBundle bundle = U5FitAndStorage.BuildFitCard(request);
            object warningsObj;
            if (bundle != null && bundle.FitV1 != null &&
                bundle.FitV1.TryGetValue("warnings", out warningsObj) &&
                warningsObj is List<object> warnList) {
                for (int i = 0; i < warnList.Count; i++) {
                    var w = warnList[i] as Dictionary<string, object>;
                    object msgObj;
                    if (w != null && w.TryGetValue("message", out msgObj) && msgObj is string ms)
                        w["message"] = RedactSafe(U2TelemetrySse.RedactSecretsInText(ms));
                }
            }
            return bundle;
        }

        internal U6VerifyProofResult VerifyLanPinAttempt(
            U6PairingSessionManager session,
            string challengeId,
            string clientId,
            string clientNonce,
            string proofHex,
            string peerCertFp = null)
        {
            ThrowIfDisposed();
            if (session == null) throw new ArgumentNullException(nameof(session));
            U6VerifyProofResult res = session.TryVerifyProof(challengeId, clientId, clientNonce, proofHex, peerCertFp);
            if (res != null && res.ErrorMessage != null)
                res.ErrorMessage = RedactSafe(U2TelemetrySse.RedactSecretsInText(res.ErrorMessage));
            return res;
        }

        internal U6GovernorStatus EvaluatePauseWhenBusy(
            U6SystemLoadSample sample,
            U6GovernorConfig configOverride = null)
        {
            ThrowIfDisposed();
            U6PauseWhenBusyGovernor targetGov = configOverride != null
                ? new U6PauseWhenBusyGovernor(configOverride)
                : pauseGovernor;
            U6GovernorStatus status = targetGov.Update(sample);
            if (status != null && status.DetailReason != null)
                status.DetailReason = RedactSafe(U2TelemetrySse.RedactSecretsInText(status.DetailReason));
            return status;
        }

        internal M11ArtifactValidationResult ValidateAudioOmniArtifact(M11ArtifactValidationRequest request)
        {
            ThrowIfDisposed();
            M11ArtifactValidationResult res = M11AudioOmniCompatService.ValidateArtifact(request, m11Registry);
            if (res != null) {
                ScrubW9Strings(res.Warnings);
                ScrubW9Strings(res.Errors);
                if (res.RepoCheck != null && res.RepoCheck.Reason != null)
                    res.RepoCheck.Reason = RedactSafe(M11AudioOmniCompatService.RedactConformanceText(res.RepoCheck.Reason));
                if (res.FileCheck != null && res.FileCheck.Reason != null)
                    res.FileCheck.Reason = RedactSafe(M11AudioOmniCompatService.RedactConformanceText(res.FileCheck.Reason));
                if (res.PolicyCheck != null)
                    ScrubW9Strings(res.PolicyCheck.Reasons);
                if (res.CohereCheck != null)
                    ScrubW9Strings(res.CohereCheck.Errors);
            }
            return res;
        }

        internal M11WavInfo ValidateWavPayload(
            byte[] wavBytes,
            int minSampleRate = M11AudioOmniCompatService.MinSampleRate,
            int maxSampleRate = M11AudioOmniCompatService.MaxSampleRate,
            double minDurationSec = M11AudioOmniCompatService.MinAudioDurationS,
            double maxDurationSec = M11AudioOmniCompatService.MaxAudioDurationS)
        {
            ThrowIfDisposed();
            return M11AudioOmniCompatService.ParseAndValidateWav(
                wavBytes, minSampleRate, maxSampleRate, minDurationSec, maxDurationSec);
        }

        static void ScrubW9Strings(string[] items)
        {
            if (items == null) return;
            for (int i = 0; i < items.Length; i++) {
                if (items[i] != null)
                    items[i] = RedactSafe(M11AudioOmniCompatService.RedactConformanceText(items[i]));
            }
        }

        // =====================================================================
        // Wave W10: K7 Doctor ASPM / WHEA 17 XML UTC / 8x DPAS Canary +
        //           Seam FP32 Merkle & TensorBridge FP8 / K6 UE8M0 Oracle
        // =====================================================================

        internal K7DoctorGuardReport EvaluateK7DoctorGuard(K7DoctorGuardRequest request)
        {
            ThrowIfDisposed();
            if (request == null) throw new ArgumentNullException(nameof(request));
            K7DoctorGuardReport report = K7DoctorAspmAndCanaryService.EvaluateGuard(request);
            if (report != null) {
                if (report.Findings != null) {
                    for (int i = 0; i < report.Findings.Length; i++) {
                        if (report.Findings[i] == null) continue;
                        report.Findings[i].Message = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.Findings[i].Message));
                        report.Findings[i].Remediation = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.Findings[i].Remediation));
                    }
                }
                if (report.Errors != null) {
                    for (int i = 0; i < report.Errors.Length; i++) {
                        if (report.Errors[i] != null)
                            report.Errors[i] = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.Errors[i]));
                    }
                }
                if (report.AspmWhea != null && report.AspmWhea.BeginnerHint != null)
                    report.AspmWhea.BeginnerHint = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.AspmWhea.BeginnerHint));
                if (report.AspmWhea != null && report.AspmWhea.PlainEnglishSummary != null)
                    report.AspmWhea.PlainEnglishSummary = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.AspmWhea.PlainEnglishSummary));
                if (report.CacheGuard != null && report.CacheGuard.Error != null)
                    report.CacheGuard.Error = RedactSafe(K7DoctorAspmAndCanaryService.RedactSafe(report.CacheGuard.Error));
                report.UserFriendlySummary = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(report);
            }
            return report;
        }

        internal K7Age10To80DoctorSummary FormatAge10To80DoctorSummary(K7DoctorGuardReport report)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(report);
        }

        internal K7Age10To80DoctorSummary FormatAge10To80DoctorSummary(IEnumerable<DoctorCheckV2> checks)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(checks);
        }

        internal K7UserFacingTextHygieneResult ValidateUserFacingTextHygiene(string text)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(text);
        }

        internal K7UserFacingTextHygieneResult ValidateUserFacingTextHygiene(IEnumerable<string> texts)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(texts);
        }

        internal K7WheaParseResult ParseWhea17XmlUtc(
            string xmlText,
            bool requireWheaProvider = true,
            string targetBdf = null)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.ParseWheaXml(xmlText, requireWheaProvider, targetBdf);
        }

        internal K7WheaParseResult ParseWhea17XmlUtc(
            byte[] xmlBytes,
            bool requireWheaProvider = true,
            string targetBdf = null)
        {
            ThrowIfDisposed();
            return K7DoctorAspmAndCanaryService.ParseWheaXml(xmlBytes, requireWheaProvider, targetBdf);
        }

        internal SeamStatus VerifySeamMerkleProof(
            byte[] leafHash,
            int leafIndex,
            int leafCount,
            SeamMerkleProof proof,
            byte[] expectedRoot)
        {
            ThrowIfDisposed();
            return SeamTensorBridgeOracleService.VerifyProof(leafHash, leafIndex, leafCount, proof, expectedRoot);
        }

        internal TbFp8ConvertResult ConvertTensorBridgeFp8(
            byte srcCode,
            TbDtype srcFmt,
            TbDtype dstFmt,
            TbConvMode mode = TbConvMode.Saturate,
            uint flags = TbConvFlags.None)
        {
            ThrowIfDisposed();
            return SeamTensorBridgeOracleService.ConvertFp8Element(srcCode, srcFmt, dstFmt, mode, flags);
        }

        internal TbFoldedScaleResult SplitK6Ue8m0Scale(
            byte e8m0,
            byte biasFold = SeamTensorBridgeOracleService.Ue8m0E2m1Fp32BiasFold)
        {
            ThrowIfDisposed();
            return SeamTensorBridgeOracleService.CheckUe8m0SplitScale(e8m0, biasFold);
        }

        // =====================================================================
        // Wave W12: H7 v1.1 Two-Lane P2P Wire Protocol & LAN PP Planner +
        //           U9 Canonical ARCANE_* Env Registry, Warn-Once & Linter
        // =====================================================================

        internal H7BinFrame ValidateH7Frame(byte[] raw, uint? expectedSeq = null, bool requireCrc = true)
        {
            ThrowIfDisposed();
            return H7TwoLaneP2pService.DecodeBinFrame(raw, expectedSeq, H7Constants.ArcaneBinSctpSafeFloor, requireCrc);
        }

        internal H7DropRebuildReport RunH7DropRebuildCheck(
            H7TransientDropSession session,
            Action closeOldLanes,
            Action openFreshTwoLanes,
            Func<double> clockMs = null)
        {
            ThrowIfDisposed();
            if (session == null) throw new ArgumentNullException(nameof(session));
            return session.OnTransientDropAndRebuild(closeOldLanes, openFreshTwoLanes, clockMs);
        }

        internal H7PeerCapability ValidateH7Capability(
            string json,
            string localIceType = null,
            double? localSrttMs = null,
            long rxMs = 0)
        {
            ThrowIfDisposed();
            return h7P2pService.ValidatePeerCapability(json, localIceType, localSrttMs, rxMs);
        }

        internal H7DataChannelSpec[] ValidateH7ChannelLayout(IList<H7DataChannelSpec> channels)
        {
            ThrowIfDisposed();
            return h7P2pService.CheckChannelLayout(channels);
        }

        internal H7PpPlan PlanH7LanPipeline(
            IList<H7PpPeer> peers,
            H7ModelPpProfile model,
            double alpha = 0.0,
            bool useMeasuredSpeed = true)
        {
            ThrowIfDisposed();
            return h7P2pService.PlanPipeline(peers, model, alpha, useMeasuredSpeed);
        }

        internal H7PeerCapability SelectH7Peer(
            IList<H7PeerCapability> peers,
            H7InferenceRequest req,
            long nowMs,
            ISet<string> excludePeerIds = null,
            string prevStickyPeer = null)
        {
            ThrowIfDisposed();
            return h7P2pService.ChoosePeer(peers, req, nowMs, excludePeerIds, prevStickyPeer);
        }

        internal EnvironmentLookupResult LookupStrictArcaneEnv(
            string bareSuffix,
            string defaultValue = null,
            bool quiet = false,
            string[] argv = null,
            Func<string, string> getter = null,
            TextWriter stderrWriter = null)
        {
            ThrowIfDisposed();
            return ArcaneEnvironmentCompat.LookupStrictSuffix(bareSuffix, defaultValue, quiet, argv, getter, stderrWriter);
        }

        internal U9EnvResolveResult ResolveU9Env(
            string suffix,
            Func<string, string> envProvider = null,
            string fallback = null,
            bool quiet = false,
            IList<string> argv = null,
            TextWriter warnStream = null)
        {
            ThrowIfDisposed();
            return u9EnvRenameService.Resolve(suffix, envProvider, fallback, quiet, argv, warnStream);
        }

        internal U9LintFinding[] AuditU9EnvText(
            string language,
            string text,
            string filePath = "<memory>",
            U9EnvRegistry registry = null)
        {
            ThrowIfDisposed();
            return U9ArcaneEnvRenameService.AuditText(language, text, filePath, registry ?? u9EnvRenameService.Registry);
        }

        internal U9AuditReport AuditU9EnvDirectory(
            string rootDir,
            U9EnvRegistry registry = null,
            IList<string> excludeGlobs = null,
            bool includeFrozen = false)
        {
            ThrowIfDisposed();
            return u9EnvRenameService.AuditDirectory(rootDir, registry ?? u9EnvRenameService.Registry, excludeGlobs, includeFrozen);
        }

        // =====================================================================
        // Wave W14: M8 Dory2 GDP + M9 Nemotron-H + M10 GLM-5-Next +
        //           IKC IQ3_S >=1280 Chunk Parity & prism.hadamard FWHT
        // =====================================================================

        internal M8Status ResolveDory2LoopTrap(
            uint rawGgufNumLoops,
            uint overrideLoops,
            uint maxLoops,
            bool useRecommendedDefault,
            out M8TrapResolution resolution)
        {
            ThrowIfDisposed();
            return nextGenArchService.ResolveDory2LoopTrap(rawGgufNumLoops, overrideLoops, maxLoops, useRecommendedDefault, out resolution);
        }

        internal M8Status PlanDory2Slots(M8SlotPlanRequest req, out M8SlotPlan plan)
        {
            ThrowIfDisposed();
            return nextGenArchService.PlanDory2Slots(req, out plan);
        }

        internal M9Cascade3StateFootprint GetCascade3StateFootprint()
        {
            ThrowIfDisposed();
            return nextGenArchService.GetCascade3StateFootprint();
        }

        internal M9Status CheckCascade3PromptNoBos(string prompt)
        {
            ThrowIfDisposed();
            return nextGenArchService.CheckCascade3PromptNoBos(prompt);
        }

        internal M9Status ParseCascade3Xml(string text, M9XmlLimits limits, out M9XmlParser parser)
        {
            ThrowIfDisposed();
            return nextGenArchService.ParseCascade3Xml(text, limits, out parser);
        }

        internal M10Status ValidateGlm5NextArchAlias(string arch, out M10ArchResult result)
        {
            ThrowIfDisposed();
            return nextGenArchService.ValidateGlm5NextArchAlias(arch, out result);
        }

        internal M10Status ValidateGlm5NextFingerprint(M10ArchKind archKind, M10ArchFingerprint fp)
        {
            ThrowIfDisposed();
            return nextGenArchService.ValidateGlm5NextFingerprint(archKind, fp);
        }

        internal M10ModelMeta GetGlm53FlashMeta()
        {
            ThrowIfDisposed();
            return nextGenArchService.GetGlm53FlashMeta();
        }

        internal M10Status ValidateGlm53ModelMeta(M10ModelMeta meta)
        {
            ThrowIfDisposed();
            return nextGenArchService.ValidateGlm53ModelMeta(meta);
        }

        internal M10Status EstimateGlm53Footprint(M10FleetSpec fleet, M10FootprintReq req, out M10FootprintEst est)
        {
            ThrowIfDisposed();
            return nextGenArchService.EstimateGlm53Footprint(fleet, req, out est);
        }

        internal IkcIhStatus DequantizeIq3SBlockF64(IkcBlockIq3S block, double[] output)
        {
            ThrowIfDisposed();
            return iq3sHadamardOracle.DequantizeBlockF64(block, output);
        }

        internal IkcIhStatus CheckIq3SChunkParity(
            float[] candF32,
            double[] refF64,
            int seqLen,
            int nOut,
            int chunkSize,
            IkcIhParityPolicy policy,
            out IkcIhParityStats statsOut)
        {
            ThrowIfDisposed();
            return iq3sHadamardOracle.VerifyParity(candF32, refF64, seqLen, nOut, chunkSize, policy, out statsOut);
        }

        internal IkcIhStatus ValidatePrismHadamardMeta(IkcIhPrismMeta meta)
        {
            ThrowIfDisposed();
            return iq3sHadamardOracle.CheckPrismMetadata(meta);
        }

        internal IkcIhStatus ApplyBlockFwhtF64(
            double[] input,
            double[] output,
            int nTotal,
            int blockSize,
            sbyte[] signs,
            IkcIhHdmdMode mode,
            bool normalize = true)
        {
            ThrowIfDisposed();
            return iq3sHadamardOracle.ApplyBlockFwhtF64(input, output, nTotal, blockSize, signs, mode, normalize);
        }

        // =====================================================================
        // Wave W15: K4/K5 MoE Streaming & Prefill Guard + I4/I5/I6 IKC Oracles
        //           + R14H Ajax-9B Default + V4 s0_fp16 Hybrid Advisory + r14b
        // =====================================================================

        internal K4Status ComputeK4CtxAutoPlan(K4CtxAutoConfig cfg, out K4CtxAutoPlan plan)
        {
            ThrowIfDisposed();
            return k4k5GuardService.ComputeCtxAutoPlan(cfg, out plan);
        }

        internal K4Status EvaluateK4XcpuLinkPolicy(K4LinkPolicyInput input, out K4LinkPolicyDecision decision)
        {
            ThrowIfDisposed();
            return k4k5GuardService.EvaluateXcpuLinkPolicy(input, out decision);
        }

        internal K4Status ComputeK4HostPinBudgetMib(ulong ramTotalMib, ulong missingExpertMib, ulong wddmDesktopCapMib, out ulong reserveMib, out ulong budgetMib)
        {
            ThrowIfDisposed();
            return k4k5GuardService.ComputeHostPinBudgetMib(ramTotalMib, missingExpertMib, wddmDesktopCapMib, out reserveMib, out budgetMib);
        }

        internal K4Status CalcK4MoePcieBytes(K4PcieAccountingInput input, out K4PcieAccountingResult result)
        {
            ThrowIfDisposed();
            return k4k5GuardService.CalcMoePcieBytes(input, out result);
        }

        internal K5Status ValidateK5PrefillKernel(K5KernelDesc desc, uint launchWgs, out K5GuardReport report)
        {
            ThrowIfDisposed();
            return k4k5GuardService.ValidatePrefillKernel(desc, launchWgs, out report);
        }

        internal K5Status PlanK5L2Strip(uint targetSku, uint nStrip, uint k, out K5L2StripPlan plan)
        {
            ThrowIfDisposed();
            return k4k5GuardService.PlanL2Strip(targetSku, nStrip, k, out plan);
        }

        internal K5Status MapK5PrefillTile(K5TileMapReq req, out K5TileMapOut outMap)
        {
            ThrowIfDisposed();
            return k4k5GuardService.MapPrefillTile(req, out outMap);
        }

        internal K5Status VerifyK5PrefillVectorPack(byte[] blob, uint expectedPackId, double[] scratchF64, sbyte[] scratchI8, out K5VecReport report)
        {
            ThrowIfDisposed();
            return k4k5GuardService.VerifyPrefillVectorPack(blob, expectedPackId, scratchF64, scratchI8, out report);
        }

        internal IkcFopStatus VerifyI4GdnChunkWyParity(IkcFopGdnParams p, double[] q, double[] k, double[] v, double[] gIn, double[] betaIn, double[] initState, double tolAbs, double tolRelRms, out IkcFopCmpMetrics metrics)
        {
            ThrowIfDisposed();
            return i4i5i6OraclesService.VerifyGdnChunkWyParity(p, q, k, v, gIn, betaIn, initState, tolAbs, tolRelRms, out metrics);
        }

        internal Ikc5Status CheckI5Exl3VerifyParity(Ikc5VerifyParityCfg cfg, uint vocabSize, float[] row1, float[] rowm, out Ikc5VerifyParityReport report)
        {
            ThrowIfDisposed();
            return i4i5i6OraclesService.CheckExl3VerifyParity(cfg, vocabSize, row1, rowm, out report);
        }

        internal IkcLoStatus DecodeI6OcpMxfp4(uint rows, uint k, byte[] packedE2m1, byte[] scalesUe8m0, IkcLoLayout scaleLayout, uint flags, double[] dstF64)
        {
            ThrowIfDisposed();
            return i4i5i6OraclesService.DecodeOcpMxfp4(rows, k, packedE2m1, scalesUe8m0, scaleLayout, flags, dstF64);
        }

        internal IkcLoStatus DecodeI6OcpMxfp8(uint rows, uint k, IkcLoDtype elemDtype, byte[] elemsFp8, byte[] scalesUe8m0, IkcLoLayout scaleLayout, uint flags, double[] dstF64)
        {
            ThrowIfDisposed();
            return i4i5i6OraclesService.DecodeOcpMxfp8(rows, k, elemDtype, elemsFp8, scalesUe8m0, scaleLayout, flags, dstF64);
        }

        internal IkcLoStatus DecodeI6Nvfp4(uint rows, uint k, byte[] packedE2m1, byte[] scalesE4m3fn, IkcLoLayout scaleLayout, float tensorScaleF32, uint flags, double[] dstF64)
        {
            ThrowIfDisposed();
            return i4i5i6OraclesService.DecodeNvfp4(rows, k, packedE2m1, scalesE4m3fn, scaleLayout, tensorScaleF32, flags, dstF64);
        }

        internal Ajax9bDefaultAdvisory EvaluateAjax9bDefaultAdvisory(string modelOrArch, int slots, string kv = null, string mode = null, bool isWindowsArc = true)
        {
            ThrowIfDisposed();
            return r14hV4AdvisoryService.EvaluateAjax9b(modelOrArch, slots, kv, mode, isWindowsArc);
        }

        internal V4S0CodecSelection SelectAdaptiveS0BoundaryCodec(ulong chunkBytes, string userOverrideCodec = null)
        {
            ThrowIfDisposed();
            return r14hV4AdvisoryService.SelectS0BoundaryCodec(chunkBytes, userOverrideCodec);
        }

        internal string ClassifyPagefileProbeState(bool hasPagefileProbe, long? pagefileBytes, bool? systemManaged)
        {
            ThrowIfDisposed();
            return DoctorProbeService.ClassifyPagefileProbeState(hasPagefileProbe, pagefileBytes, systemManaged);
        }

        // =====================================================================
        // Wave W16: R14T --ctx guard + Ajax-9B OCR anti-aliasing geometry (llama.cpp parity)
        //           + R14Q T=0 vs T>0 prefix-cache note + Wave 15 calibration
        // =====================================================================

        internal CtxValidationResult ValidateCtxArg(string rawValue, bool allowAuto = false)
        {
            ThrowIfDisposed();
            return w16ParityService.ValidateCtx(rawValue, allowAuto);
        }

        internal CtxValidationResult ValidateCtxTokens(int? tokens)
        {
            ThrowIfDisposed();
            return w16ParityService.ValidateCtx(tokens);
        }

        internal Ajax9bImageOcrGeometryAdvisory EvaluateAjax9bImageOcrGeometry(int widthPx, int heightPx)
        {
            ThrowIfDisposed();
            return r14hV4AdvisoryService.EvaluateImageOcrGeometry(widthPx, heightPx);
        }

        internal PrefixCacheTemperatureGuidance EvaluatePrefixCacheTemperatureGuidance(double temperature, bool prefixCacheEnabled)
        {
            ThrowIfDisposed();
            return w16ParityService.EvaluatePrefixCacheTemperature(temperature, prefixCacheEnabled);
        }

        internal Qwen4PleHostMappingResult ComputeQwen4HostMappedPleMiB(double declaredPleMiB, string pleVramMode = null)
        {
            ThrowIfDisposed();
            return w16ParityService.ComputePleHostMapping(declaredPleMiB, pleVramMode);
        }

        internal Wave15CalibrationSummary GetWave15CalibrationSummary()
        {
            ThrowIfDisposed();
            return w16ParityService.GetWave15CalibrationSummary();
        }

        // =====================================================================
        // Wave W17: V5-Hybrid-GPU adaptive s0 ring + qwen4exp calibration
        //           + cli_r14f v1.2 ASCII pipe fallback + Win32 atomic retry
        // =====================================================================

        internal V5BoundaryDecisionResult ResolveV5BoundaryDecision(
            string requestedMode,
            long rawChunkBytes,
            int rows,
            long thresholdBytes = W17V5CalibrationAndResilienceService.V5DefaultAutoThresholdBytes)
        {
            ThrowIfDisposed();
            return w17ResilienceService.ResolveBoundaryDecision(requestedMode, rawChunkBytes, rows, thresholdBytes);
        }

        internal V5BndPolicyTelemetry ParseV5BndPolicyLine(string stdoutLine)
        {
            ThrowIfDisposed();
            return w17ResilienceService.ParseBndPolicyLine(stdoutLine);
        }

        internal CoResidentS1VramGuardResult EvaluateCoResidentS1VramGuard(
            double freeVramMiB,
            double hardCapMiB,
            double analyticalS1MiB,
            double palOverheadMarginMiB = W17V5CalibrationAndResilienceService.V5DefaultPalOverheadMarginMiB)
        {
            ThrowIfDisposed();
            return w17ResilienceService.EvaluateS1VramGuard(freeVramMiB, hardCapMiB, analyticalS1MiB, palOverheadMarginMiB);
        }

        internal Qwen4RuntimeCalibrationResult ComputeQwen4VramCalibration(Qwen4CalibrationInput input)
        {
            ThrowIfDisposed();
            return w17ResilienceService.CalibrateQwen4Runtime(input);
        }

        internal EffectivePipelineLayersResult ComputeEffectivePipelineLayers(
            int totalLayers,
            int nextnHeads,
            int rankCount)
        {
            ThrowIfDisposed();
            return w17ResilienceService.EffectivePipelineLayers(totalLayers, nextnHeads, rankCount);
        }

        internal string FormatConsoleSafeText(string text, bool utf8Supported)
        {
            ThrowIfDisposed();
            return w17ResilienceService.FormatConsoleSafe(text, utf8Supported);
        }

        internal string FormatPlatformExampleModelPath(
            bool isWindows,
            string fileName = W17V5CalibrationAndResilienceService.DefaultExampleModelFileName)
        {
            ThrowIfDisposed();
            return w17ResilienceService.FormatExampleModelPath(isWindows, fileName);
        }

        internal Win32AtomicRetryDecision ClassifyWin32RenameError(string errorCode, int? win32ErrorCode = null)
        {
            ThrowIfDisposed();
            return w17ResilienceService.ClassifyRenameError(errorCode, win32ErrorCode);
        }

        internal int[] GetWin32AtomicBackoffScheduleMs()
        {
            ThrowIfDisposed();
            return w17ResilienceService.GetBackoffScheduleMs();
        }

        internal PeersSnapshotDirtyTracker CreatePeersSnapshotDirtyTracker(
            long warningRateLimitMs = Win32AtomicStatePolicy.DefaultWarningRateLimitMs)
        {
            ThrowIfDisposed();
            return w17ResilienceService.CreateDirtyTracker(warningRateLimitMs);
        }

        // =====================================================================
        // Wave W18: pull_autoattach companion auto-ON & collision guard
        //           + cli_p0 v1.1 Win11 safe ZIP & U7 transactional swap plan
        //           + P0-1 spaced home-path PII scrubber & #934 PCI VRAM matcher
        // =====================================================================

        internal CollisionCheckResult CheckArtifactCollisionGuard(
            long sizeBytes,
            string sha256 = null,
            string expectedRepoId = null,
            string expectedRfilename = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.CheckArtifactCollision(sizeBytes, sha256, expectedRepoId, expectedRfilename);
        }

        internal CollisionCheckResult VerifyArtifactFileSha256Strict(
            string filePath,
            string expectedSha256 = null,
            string expectedRepoId = null,
            string expectedRfilename = null,
            Func<string, bool> isReparseOrSymlink = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.VerifyFileSha256Strict(
                filePath, expectedSha256, expectedRepoId, expectedRfilename, isReparseOrSymlink);
        }

        internal CompanionSelectionResult ResolveCompanionSelection(
            CompanionEntryDescriptor entry,
            CompanionSelectionOptions options = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.ResolveCompanionSelection(entry, options);
        }

        internal AutoAttachFlagsResult BuildCompanionAutoAttachFlags(
            CompanionEntryDescriptor entry,
            bool noLora = false,
            bool noVision = false,
            bool noDrafter = false,
            bool requireExists = true,
            bool failClosedOnMissing = false,
            Func<string, bool> fileExists = null,
            Func<string, long> fileLength = null,
            Func<string, bool> isReparseOrSymlink = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.BuildAutoAttachCliFlags(
                entry, noLora, noVision, noDrafter, requireExists, failClosedOnMissing,
                fileExists, fileLength, isReparseOrSymlink);
        }

        internal StrictUtf8DecodeResult DecodeUtf8StrictRejectBom(byte[] data, string source = "<bytes>")
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.DecodeUtf8StrictRejectBom(data, source);
        }

        internal ZipEntryValidationResult ValidateZipEntryNameWin11(
            string entryName,
            string lfhRawName = null,
            string extra0x7075UnicodeName = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.ValidateZipEntryNameWin11(
                entryName, lfhRawName, extra0x7075UnicodeName);
        }

        internal ZipEntryValidationResult ValidateZipEntryMetadataWin11(
            string entryName,
            ushort flagBits,
            uint externalAttributes,
            string lfhRawName = null,
            string extra0x7075UnicodeName = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.ValidateZipEntryMetadataWin11(
                entryName, flagBits, externalAttributes, lfhRawName, extra0x7075UnicodeName);
        }

        internal Zip0x7075ParseResult ParseAndValidateZip0x7075Extra(byte[] extraBytes, byte[] origNameBytes)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.ParseAndValidateZip0x7075Extra(extraBytes, origNameBytes);
        }

        internal TransactionalSwapPlan PlanTransactionalSwap(
            string activeDir,
            string stagedDir,
            string backupDir,
            bool stagingHashVerified = true,
            bool activeDirExists = true)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.PlanTransactionalSwap(
                activeDir, stagedDir, backupDir, stagingHashVerified, activeDirExists);
        }

        internal string ScrubSpacedHomePathPii(string text, string userName = null, string homeDir = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.ScrubSpacedHomePathPii(text, userName, homeDir);
        }

        internal string[] AuditSpacedHomePathPii(string text, string userName = null, string homeDir = null)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.AuditSpacedHomePathPii(text, userName, homeDir);
        }

        internal PciVramMatchResult[] MatchDuplicatePciVramDeterministic(
            IReadOnlyList<PciAdapterCandidate> adapters,
            IReadOnlyList<RegistryVramRecord> registryRecords)
        {
            ThrowIfDisposed();
            return W18AutoAttachAndWin11SecurityService.MatchDuplicatePciVramDeterministic(adapters, registryRecords);
        }

        void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ArcaneWorkbenchServices));
        }

        public void Dispose()
        {
            lock (stateLock) {
                if (disposed) return;
                disposed = true;
            }
            if (ownsSpeculativeSession && speculativeSession != null) {
                try { speculativeSession.Dispose(); } catch { }
            }
            if (ownsPeerListService && peerListService != null) {
                try { peerListService.Dispose(); } catch { }
            }
            if (ownsFitChecker && fitChecker is IDisposable fitDisposable) {
                try { fitDisposable.Dispose(); } catch { }
            }
            if (ownsConnectExporter && connectExporter is IDisposable exportDisposable) {
                try { exportDisposable.Dispose(); } catch { }
            }
        }
    }
}
