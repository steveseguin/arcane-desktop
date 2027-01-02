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

    // Unified Wave R3 backend facade coordinating U9 env/path shims, model cache scanning,
    // zero-duplication import planning, Doctor v2 checks, Fit Checker, Connect exporters,
    // workload presets, arcane-cap-v1 loopback peer discovery, strict tool_choice + SWAN
    // speculative read-only execution, SSE prompt_progress tracking, and loopback-locked Omni sessions.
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
        readonly bool ownsPeerListService;
        readonly bool ownsSpeculativeSession;
        readonly object stateLock = new object();

        WorkbenchPreflightSnapshot lastPreflight;
        bool disposed;

        internal string WorkspaceRoot { get; }
        internal string BaseHomeDir => baseHomeDir;
        internal IFitCheckerService FitChecker => fitChecker;
        internal IDoctorProbeService DoctorProbe => doctorProbe;
        internal ILocalModelCacheScanner CacheScanner => cacheScanner;
        internal IZeroDupImportPlanService ZeroDupPlanner => zeroDupPlanner;
        internal IConnectExporterService ConnectExporter => connectExporter;
        internal IArcaneCapV1PeerListService PeerListService => peerListService;
        internal SwanSpeculativeSession SpeculativeSession => speculativeSession;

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
            Func<string, bool> directoryExists = null,
            Func<string, bool> fileExists = null)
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

            this.fitChecker = fitChecker ?? new FitCheckerService();
            this.doctorProbe = doctorProbe ?? new DoctorProbeService();
            this.cacheScanner = cacheScanner ?? new LocalModelCacheScanner();
            this.zeroDupPlanner = zeroDupPlanner ?? new ZeroDupImportPlanService(this.cacheScanner);
            this.connectExporter = connectExporter ?? new ConnectExporterService();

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
            Func<string, bool> fileExists = null)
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
                directoryExists: directoryExists,
                fileExists: fileExists);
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
        }
    }
}
