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
    static async Task CheckTrackR3Backend()
    {
        CheckTrackR3FactoryAndDisposal();
        CheckTrackR3UnifiedPreflight();
        CheckTrackR3DiagnosticSummaryAndRedaction();
        CheckTrackR3ToolingSafetyGate();
        await CheckTrackR3FleetExportAndPresets();
        CheckTrackR3ProgressAndOmniFactory();
    }

    static string CreateTempR3Dir(string suffix)
    {
        string path = Path.Combine(Path.GetTempPath(), "arcane-r3-" + suffix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    static void SafeDeleteR3Dir(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); } catch { }
    }

    static object[] MakeR3ToolList(params string[] names)
    {
        return names.Select(n => (object)new Dictionary<string, object>(StringComparer.Ordinal) {
            ["type"] = "function",
            ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["name"] = n,
                ["parameters"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "object"
                }
            }
        }).ToArray();
    }

    static void CheckTrackR3FactoryAndDisposal()
    {
        bool emptyRejected = false;
        try { ArcaneWorkbenchServices.CreateDefault("   "); }
        catch (ArgumentException) { emptyRejected = true; }
        Check(emptyRejected, "R3 factory: rejects blank workspaceRoot");

        string missing = Path.Combine(Path.GetTempPath(), "arcane-r3-missing-" + Guid.NewGuid().ToString("N"));
        bool missingRejected = false;
        try { ArcaneWorkbenchServices.CreateDefault(missing); }
        catch (DirectoryNotFoundException) { missingRejected = true; }
        Check(missingRejected, "R3 factory: rejects non-existent workspaceRoot");

        string ws = CreateTempR3Dir("factory");
        string home = CreateTempR3Dir("factory-home");
        try {
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["ARCANE_HOST_CACHE_MB"] = "2048"
            };
            ArcaneWorkbenchServices svc = ArcaneWorkbenchServices.CreateDefault(ws, env, home);
            Check(svc.WorkspaceRoot == Path.GetFullPath(ws).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) &&
                svc.BaseHomeDir == Path.GetFullPath(home) &&
                svc.FitChecker != null &&
                svc.DoctorProbe != null &&
                svc.CacheScanner != null &&
                svc.ZeroDupPlanner != null &&
                svc.ConnectExporter != null &&
                svc.PeerListService != null &&
                svc.SpeculativeSession != null &&
                svc.LastPreflight == null,
                "R3 factory: CreateDefault wires all backend services in isolated workspace");

            svc.Dispose();
            svc.Dispose(); // Idempotent double dispose
            bool threwAfterDispose = false;
            try { svc.ResolveAllPaths(); }
            catch (ObjectDisposedException) { threwAfterDispose = true; }
            Check(threwAfterDispose, "R3 factory: Dispose is idempotent and guards subsequent calls");

            bool diagAfterDispose = false;
            try { svc.BuildDiagnosticSummary(); }
            catch (ObjectDisposedException) { diagAfterDispose = true; }
            Check(diagAfterDispose, "R3 factory: BuildDiagnosticSummary throws ObjectDisposedException after Dispose");

            // Non-owned injected disposables survive facade disposal.
            using (var externalPeers = new ArcaneCapV1PeerListService(new ArcaneCapV1PeerListOptions { AllowRemoteEndpoint = true }))
            using (var externalSwan = new SwanSpeculativeSession(ws)) {
                var custom = new ArcaneWorkbenchServices(
                    workspaceRoot: ws,
                    env: env,
                    baseHomeDir: home,
                    peerListService: externalPeers,
                    speculativeSession: externalSwan,
                    ownsPeerListService: false,
                    ownsSpeculativeSession: false);
                custom.Dispose();
                var parsed = externalPeers.ParseSnapshotJson(Json.Write(new {
                    schema = "arcane-cap-v1",
                    peers = new object[0]
                }));
                SwanSpeculativeHandle postHandle = externalSwan.SubmitDraft(
                    "ext-1", "list_dir", new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "." });
                Check(parsed.Success && postHandle.Accepted,
                    "R3 factory: non-owned injected peer and SWAN services remain usable after facade Dispose");
            }
        } finally {
            SafeDeleteR3Dir(ws);
            SafeDeleteR3Dir(home);
        }
    }

    static void CheckTrackR3UnifiedPreflight()
    {
        string ws = CreateTempR3Dir("preflight");
        string home = CreateTempR3Dir("preflight-home");
        string cacheRootA = Path.Combine(ws, "cache-lm");
        string cacheRootB = Path.Combine(ws, "cache-hf");
        try {
            // 1. Clean canonical ~/.arcane layout + ARCANE_* env -> OverallStatus "ok".
            string canonicalRoot = Path.Combine(home, ".arcane");
            Directory.CreateDirectory(Path.Combine(canonicalRoot, "cache"));
            Directory.CreateDirectory(Path.Combine(canonicalRoot, "models"));
            Directory.CreateDirectory(Path.Combine(canonicalRoot, "config"));
            Directory.CreateDirectory(Path.Combine(canonicalRoot, "logs"));

            var cleanEnv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["ARCANE_HOST_CACHE_MB"] = "2048",
                ["SYCL_UR_USE_LEVEL_ZERO_V2"] = "0"
            };
            var healthyDoctorInputs = new DoctorProbeInputs {
                Environ = cleanEnv,
                IsWindows = false,
                HasNeoProbe = true,
                NeoVersion = "26.48.0",
                HasDriverProbe = false,
                NeoCacheDirExists = true,
                NeoCacheDirIsDirectory = true,
                NeoCacheDirWritable = true,
                NeoCacheDirParentExists = true,
                NeoCacheDirParentWritable = true
            };
            var okFit = new FitCheckRequest {
                Model = "ajax-9b",
                VramMb = 6000,
                GpuVramMb = 32768,
                CommitLimitMb = 65536,
                CommitAvailMb = 49152,
                PhysTotalMb = 65536,
                PagefileSystemManaged = true,
                Slots = 1,
                Ctx = 8192,
                Kv = "f16",
                Mode = "lossless"
            };

            using (var svc = ArcaneWorkbenchServices.CreateDefault(ws, cleanEnv, home)) {
                WorkbenchPreflightSnapshot snap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                    DoctorInputs = healthyDoctorInputs,
                    FitRequest = okFit,
                    SelectedPresetId = "simple_chat"
                });
                Check(snap.OverallStatus == "ok" &&
                    snap.LegacyPathFallbacks.Length == 0 &&
                    snap.DeprecationWarnings.Length == 0 &&
                    snap.DoctorFailCount == 0 &&
                    snap.DoctorWarnCount == 0 &&
                    snap.FitResult.Fit == "ok" &&
                    snap.SelectedPreset.Id == "simple_chat" &&
                    snap.SelectedPresetFitBadge.Status == "ok" &&
                    ReferenceEquals(svc.LastPreflight, snap),
                    "R3 preflight: clean canonical ~/.arcane + ARCANE_* env produces OverallStatus=ok and caches LastPreflight");

                Check(snap.ResolvedPaths[ArcanePathKind.Home].Source == PathResolutionSource.CanonicalExisting &&
                    snap.ResolvedPaths[ArcanePathKind.Models].Source == PathResolutionSource.CanonicalExisting &&
                    snap.ResolvedPaths[ArcanePathKind.Cache].Source == PathResolutionSource.CanonicalExisting &&
                    snap.ResolvedPaths[ArcanePathKind.Config].Source == PathResolutionSource.CanonicalExisting &&
                    snap.ResolvedPaths[ArcanePathKind.Logs].Source == PathResolutionSource.CanonicalExisting,
                    "R3 preflight: resolves all 5 ArcanePathKind dirs from canonical ~/.arcane");

                string pubJson = Json.Write(snap.ToPublicJsonObject());
                Check(pubJson.Contains("\"overall_status\":\"ok\"") &&
                    pubJson.Contains("\"selected_preset\":\"simple_chat\"") &&
                    pubJson.Contains("\"doctor_summary\""),
                    "R3 preflight: ToPublicJsonObject serializes cleanly with Json.Write");

                // IncludeCacheScan=false skips scanning cleanly.
                WorkbenchPreflightSnapshot noScan = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                    IncludeCacheScan = false,
                    DoctorInputs = healthyDoctorInputs,
                    FitRequest = okFit
                });
                Check(noScan.CacheScanReport == null && noScan.ZeroDupPlan == null,
                    "R3 preflight: IncludeCacheScan=false skips model cache scan and zero-dup plan");

                // Unknown preset fails closed.
                bool badPreset = false;
                try {
                    svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                        IncludeCacheScan = false,
                        SelectedPresetId = "does_not_exist"
                    });
                } catch (ArgumentException) { badPreset = true; }
                Check(badPreset, "R3 preflight: unknown SelectedPresetId throws ArgumentException");
            }

            // 2. Legacy ~/.b70 fallback + legacy B70_* env + conflict + real duplicate GGUF scan & zero-dup dry-run.
            string legacyHome = CreateTempR3Dir("legacy-home");
            try {
                Directory.CreateDirectory(Path.Combine(legacyHome, ".b70", "cache"));
                Directory.CreateDirectory(Path.Combine(legacyHome, ".b70", "models"));

                Directory.CreateDirectory(cacheRootA);
                string hfSnapDir = Path.Combine(cacheRootB, "models--custom--ajax", "snapshots", "abc123");
                Directory.CreateDirectory(hfSnapDir);
                byte[] gguf = BuildTestGgufBytes("qwen35", "Ajax-9B", paddingBytes: 2048);
                File.WriteAllBytes(Path.Combine(cacheRootA, "ajax-base-Q4_K_M.gguf"), gguf);
                File.WriteAllBytes(Path.Combine(hfSnapDir, "ajax-copy-Q4_K_M.gguf"), gguf);
                var beforeTree = SnapshotTreeState(ws);

                var legacyEnv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                    ["B70_HOST_CACHE_MB"] = "1024",
                    ["ARCANE_ENDPOINT_URL"] = "http://127.0.0.1:8001",
                    ["B70_ENDPOINT_URL"] = "http://127.0.0.1:9001"
                };

                using (var svc = ArcaneWorkbenchServices.CreateDefault(ws, legacyEnv, legacyHome)) {
                    WorkbenchPreflightSnapshot snap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                        CacheScanOptions = new LocalModelCacheScanOptions {
                            Roots = new[] {
                                new LocalModelCacheRoot { Source = "lmstudio", Path = cacheRootA },
                                new LocalModelCacheRoot { Source = "huggingface", Path = cacheRootB }
                            },
                            ReferenceDirectory = Path.Combine(ws, "refs-never-created")
                        },
                        DoctorInputs = healthyDoctorInputs,
                        FitRequest = okFit
                    });

                    var hostNotice = snap.EnvironmentNotices.Single(n => n.CanonicalName == "ARCANE_HOST_CACHE_MB");
                    var epNotice = snap.EnvironmentNotices.Single(n => n.CanonicalName == "ARCANE_ENDPOINT_URL");
                    Check(hostNotice.UsedLegacyFallback && hostNotice.Source == EnvironmentValueSource.LegacyB70 &&
                        !string.IsNullOrEmpty(hostNotice.DeprecationWarning),
                        "R3 preflight: legacy B70_HOST_CACHE_MB sets UsedLegacyFallback and deprecation warning");
                    Check(epNotice.HasBothSet && epNotice.Source == EnvironmentValueSource.Arcane &&
                        epNotice.DeprecationWarning != null && epNotice.DeprecationWarning.Contains("different values"),
                        "R3 preflight: conflicting ARCANE_* and B70_* prefers ARCANE_* with conflict warning");
                    Check(snap.LegacyPathFallbacks.Contains(ArcanePathKind.Home) &&
                        snap.LegacyPathFallbacks.Contains(ArcanePathKind.Cache) &&
                        snap.LegacyPathFallbacks.Contains(ArcanePathKind.Models) &&
                        snap.OverallStatus == "warn" &&
                        snap.DeprecationWarnings.Length >= 4,
                        "R3 preflight: legacy ~/.b70 fallback triggers migration warnings and OverallStatus=warn");
                    Check(snap.CacheScanReport != null &&
                        snap.CacheScanReport.ReadOnly &&
                        !snap.CacheScanReport.ModifiedFiles &&
                        snap.CacheScanReport.Summary.TotalModelEntries == 2 &&
                        snap.CacheScanReport.Summary.DuplicateModelEntries == 1 &&
                        snap.ZeroDupPlan != null &&
                        snap.ZeroDupPlan.ReadOnly &&
                        !snap.ZeroDupPlan.ModifiedFiles &&
                        snap.ZeroDupPlan.Summary.TotalScannedModels == 2 &&
                        snap.ZeroDupPlan.Summary.DuplicateEntryCount == 1,
                        "R3 preflight: real temp GGUF scan + ZeroDupImportPlan detects duplicate strictly read-only");

                    var afterTree = SnapshotTreeState(ws);
                    Check(beforeTree.Count == afterTree.Count &&
                        beforeTree.All(kv => afterTree.ContainsKey(kv.Key) && afterTree[kv.Key] == kv.Value) &&
                        !Directory.Exists(Path.Combine(ws, "refs-never-created")),
                        "R3 preflight: cache scan + zero-dup dry-run leaves workspace disk state untouched");

                    // Doctor failure forces OverallStatus="fail".
                    var badDoctor = new DoctorProbeInputs {
                        Environ = cleanEnv,
                        IsWindows = true,
                        HasDriverProbe = true,
                        Drivers = new[] {
                            new DoctorDriverInfo {
                                Desc = "Intel(R) Arc(TM) Pro B70",
                                MatchingDeviceId = "PCI\\VEN_8086&DEV_E223",
                                Version = "32.0.101.5000",
                                Broken = true
                            }
                        },
                        NeoCacheDirExists = true,
                        NeoCacheDirIsDirectory = true,
                        NeoCacheDirWritable = true
                    };
                    WorkbenchPreflightSnapshot failDocSnap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                        IncludeCacheScan = false,
                        DoctorInputs = badDoctor,
                        FitRequest = okFit
                    });
                    Check(failDocSnap.DoctorFailCount >= 1 && failDocSnap.OverallStatus == "fail",
                        "R3 preflight: Doctor v2 check failure forces OverallStatus=fail");

                    // Fit no_fit forces OverallStatus="fail" and badge "no_fit".
                    var noFitReq = new FitCheckRequest {
                        Model = "huge-model",
                        ModelGb = 90.0,
                        GpuVramMb = 16384,
                        CommitLimitMb = 32768,
                        CommitAvailMb = 16384,
                        Slots = 2,
                        Ctx = 32768,
                        Kv = "f16",
                        Mode = "lossless"
                    };
                    WorkbenchPreflightSnapshot noFitSnap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                        IncludeCacheScan = false,
                        DoctorInputs = healthyDoctorInputs,
                        FitRequest = noFitReq
                    });
                    Check(!noFitSnap.FitResult.Fits && noFitSnap.SelectedPresetFitBadge.Status == "no_fit" &&
                        noFitSnap.OverallStatus == "fail",
                        "R3 preflight: FitChecker no_fit forces OverallStatus=fail and badge=no_fit");

                    // Fit warn (tight VRAM headroom >90%).
                    var warnFitReq = new FitCheckRequest {
                        Model = "tight-model",
                        VramMb = 30000,
                        GpuVramMb = 32768,
                        CommitLimitMb = 131072,
                        CommitAvailMb = 98304,
                        PhysTotalMb = 65536,
                        Slots = 1,
                        Ctx = 8192,
                        Kv = "f16",
                        Mode = "lossless"
                    };
                    WorkbenchPreflightSnapshot warnFitSnap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                        IncludeCacheScan = false,
                        DoctorInputs = healthyDoctorInputs,
                        FitRequest = warnFitReq
                    });
                    Check(warnFitSnap.FitResult.Fit == "warn" && warnFitSnap.SelectedPresetFitBadge.Status == "warn" &&
                        warnFitSnap.OverallStatus == "warn",
                        "R3 preflight: FitChecker warn produces OverallStatus=warn and badge=warn");
                }
            } finally {
                SafeDeleteR3Dir(legacyHome);
            }
        } finally {
            SafeDeleteR3Dir(ws);
            SafeDeleteR3Dir(home);
        }
    }

    static void CheckTrackR3DiagnosticSummaryAndRedaction()
    {
        string ws = CreateTempR3Dir("diag");
        string home = CreateTempR3Dir("diag-home");
        try {
            Directory.CreateDirectory(Path.Combine(home, ".b70", "cache"));

            const string fakeOpenAiKey = "sk-proj-R3SuperSecretOpenAiKey9988776655";
            const string fakeGitHubPat = "ghp_R3FakeGitHubToken1234567890abcdef";
            const string fakePassword = "SuperSecretDbPassword42!";
            const string fakeQueryKey = "QueryApiKeyCanary987654";
            const string fakeBasicAuth = "BasicAuthCanaryPass!";
            const string fakeCustomToken = "CustomTokenCanaryXYZ789";

            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["ARCANE_API_KEY"] = fakeOpenAiKey,
                ["B70_API_KEY"] = fakeGitHubPat,
                ["ARCANE_ENDPOINT_URL"] = "https://alice:" + fakeBasicAuth + "@example.invalid/v1?api_key=" + fakeQueryKey,
                ["B70_HOST_CACHE_MB"] = "1536",
                ["DB_PASSWORD"] = fakePassword,
                ["CUSTOM_TOKEN"] = fakeCustomToken,
                ["ARCANE_ENGINE_PATH"] = "C:\\tools\\arcane.exe --note " + fakeOpenAiKey
            };

            using (var svc = ArcaneWorkbenchServices.CreateDefault(ws, env, home)) {
                // Works before any preflight has been run.
                WorkbenchDiagnosticSummary cold = svc.BuildDiagnosticSummary();
                Check(cold.LegacyEnvCount >= 1 && cold.LegacyPathCount >= 1 &&
                    cold.CacheSummaryLine == "cache: not_scanned" &&
                    cold.DoctorSummaryLine == "doctor: not_run" &&
                    cold.FitSummaryLine == "fit: not_run",
                    "R3 diagnostics: BuildDiagnosticSummary works cleanly without prior preflight");

                WorkbenchPreflightSnapshot snap = svc.RunWorkbenchPreflight(new WorkbenchPreflightRequest {
                    IncludeCacheScan = false,
                    DoctorInputs = new DoctorProbeInputs { Environ = new Dictionary<string, string>(), IsWindows = false },
                    FitRequest = new FitCheckRequest {
                        VramMb = 4096, GpuVramMb = 32768, CommitLimitMb = 65536, CommitAvailMb = 49152,
                        Slots = 1, Ctx = 8192, Kv = "f16", Mode = "lossless"
                    }
                });

                var apiNotice = snap.EnvironmentNotices.Single(n => n.CanonicalName == "ARCANE_API_KEY");
                Check(apiNotice.IsSecret && apiNotice.RedactedValue == "[REDACTED]",
                    "R3 diagnostics: preflight EnvironmentNotice masks ARCANE_API_KEY as [REDACTED]");

                WorkbenchDiagnosticSummary summary = svc.BuildDiagnosticSummary(snap);
                string json = Json.Write(summary.ToPublicJsonObject());
                string combined = summary.SummaryText + "\n" + json + "\n" + Json.Write(snap.ToPublicJsonObject());

                string[] canaries = {
                    fakeOpenAiKey,
                    fakeGitHubPat,
                    fakePassword,
                    fakeQueryKey,
                    fakeBasicAuth,
                    fakeCustomToken
                };
                bool leaked = canaries.Any(c => combined.Contains(c));
                Check(!leaked, "R3 diagnostics: zero secret canaries leak in SummaryText, preflight JSON, or diagnostic JSON");

                Check(summary.RedactedEnvVars["ARCANE_API_KEY"] == "[REDACTED]" &&
                    summary.RedactedEnvVars["B70_API_KEY"] == "[REDACTED]" &&
                    summary.RedactedEnvVars["DB_PASSWORD"] == "[REDACTED]" &&
                    summary.RedactedEnvVars["CUSTOM_TOKEN"] == "[REDACTED]" &&
                    summary.RedactedEnvVars["ARCANE_ENDPOINT_URL"].Contains("[REDACTED]") &&
                    summary.RedactedEnvVars["ARCANE_ENGINE_PATH"].Contains("[REDACTED_API_KEY]"),
                    "R3 diagnostics: masks secret-named keys and redacts embedded URL/token secrets");

                Check(summary.DoctorSummaryLine.StartsWith("doctor: pass=", StringComparison.Ordinal) &&
                    summary.FitSummaryLine.StartsWith("fit: status=ok", StringComparison.Ordinal) &&
                    summary.SummaryText.Contains("Arcane Workbench Diagnostic Summary") &&
                    summary.SummaryText.Contains("path.cache="),
                    "R3 diagnostics: emits structured doctor, fit, and path summary lines");
            }
        } finally {
            SafeDeleteR3Dir(ws);
            SafeDeleteR3Dir(home);
        }
    }

    static void CheckTrackR3ToolingSafetyGate()
    {
        string parent = CreateTempR3Dir("swan-parent");
        string ws = Path.Combine(parent, "ws");
        string outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(ws);
        Directory.CreateDirectory(Path.Combine(ws, ".ssh"));
        Directory.CreateDirectory(outside);

        const string secretKey = "sk-proj-R3FileSecretCanary112233445566";
        const string ghToken = "ghp_R3FileGitHubCanary1122334455667788";
        File.WriteAllText(Path.Combine(ws, "notes.txt"), "alpha line\nbeta line\ngamma line\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, "leaky.txt"),
            "hello world\nAPI_KEY=" + secretKey + "\nTOKEN=" + ghToken + "\n",
            new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".env"), "SECRET=never_read\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(ws, ".ssh", "id_rsa"), "PRIVATE KEY BODY\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outside, "outside.txt"), "OUTSIDE_SECRET", new UTF8Encoding(false));

        try {
            var driftTarget = Path.Combine(ws, "drift.txt");
            File.WriteAllText(driftTarget, "version-1\n", new UTF8Encoding(false));

            using (var svc = ArcaneWorkbenchServices.CreateDefault(ws)) {
                object[] roTools = MakeR3ToolList("read_file", "stat_file", "list_dir");

                // 1. Named tool_choice + exact read-only match -> commits.
                WorkbenchToolTurnResult hit = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-hit-1",
                    Tools = roTools,
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("read_file"),
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt", ["start_line"] = 1, ["end_line"] = 2 },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["end_line"] = 2, ["path"] = "notes.txt", ["start_line"] = 1 }
                });
                Check(hit.Accepted && hit.Committed && hit.Stage == "swan_finalize" &&
                    hit.CommitDecision.Status == SwanCommitStatus.Committed &&
                    hit.CommitDecision.SpecFingerprint == hit.CommitDecision.FinalFingerprint &&
                    hit.RedactedOutput != null && hit.RedactedOutput.Contains("alpha line") &&
                    hit.RedactedOutput.Contains("beta line") && !hit.RedactedOutput.Contains("gamma line"),
                    "R3 tooling: named tool_choice + reordered-key read_file hits SWAN cache and commits exact lines");

                // 2. Secret redaction in committed read_file output.
                WorkbenchToolTurnResult redacted = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-redact-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "leaky.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "leaky.txt" }
                });
                Check(redacted.Accepted && redacted.Committed &&
                    redacted.RedactedOutput.Contains("hello world") &&
                    !redacted.RedactedOutput.Contains(secretKey) &&
                    !redacted.RedactedOutput.Contains(ghToken) &&
                    redacted.RedactedOutput.Contains("[REDACTED]"),
                    "R3 tooling: redacts API keys and GitHub tokens from committed read_file output");

                // 3. Argument drift rollback.
                WorkbenchToolTurnResult drift = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-drift-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt", ["start_line"] = 1 },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt", ["start_line"] = 2 }
                });
                Check(drift.Accepted && !drift.Committed &&
                    drift.CommitDecision.Status == SwanCommitStatus.ArgumentDrift &&
                    drift.CommitDecision.Output == null &&
                    drift.RedactedOutput == null,
                    "R3 tooling: argument drift rolls back speculative execution with null output");

                // 4. Tool name mismatch under auto.
                WorkbenchToolTurnResult mismatch = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-mismatch-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "stat_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(mismatch.Accepted && !mismatch.Committed &&
                    mismatch.CommitDecision.Status == SwanCommitStatus.ToolNameMismatch,
                    "R3 tooling: final tool name mismatch rolls back cleanly");

                // 5. Workspace snapshot drift rollback via underlying session.
                SwanSpeculativeHandle wsHandle = svc.SpeculativeSession.SubmitDraft(
                    "r3-wsdrift-1", "read_file",
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "drift.txt" });
                Thread.Sleep(25);
                File.WriteAllText(driftTarget, "version-2-mutated-content\n", new UTF8Encoding(false));
                SwanCommitDecision wsDecision = svc.SpeculativeSession.Finalize(
                    "r3-wsdrift-1", "read_file",
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "drift.txt" });
                Check(wsHandle.Accepted && !wsDecision.Committed &&
                    wsDecision.Status == SwanCommitStatus.WorkspaceDrift,
                    "R3 tooling: workspace file mutation between draft and finalize triggers WorkspaceDrift rollback");

                // 6. Strict tool_choice validation failure (undeclared function in tool_choice).
                WorkbenchToolTurnResult badTc = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-badtc-1",
                    Tools = roTools,
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("missing_tool"),
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!badTc.Accepted && !badTc.Committed &&
                    badTc.Stage == "tool_choice_validation" &&
                    badTc.ErrorCode == "tool_choice_undeclared_function",
                    "R3 tooling: invalid named tool_choice fails closed at tool_choice_validation stage");

                // 7. Extra field in tool_choice fails closed.
                var extraTc = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = "read_file" },
                    ["extra"] = true
                };
                WorkbenchToolTurnResult extraTcRes = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-extratc-1",
                    Tools = roTools,
                    ToolChoice = extraTc,
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!extraTcRes.Accepted && extraTcRes.ErrorCode == "tool_choice_extra_field",
                    "R3 tooling: extra field in tool_choice rejected fail-closed");

                // 8. tool_choice='none' blocks call.
                WorkbenchToolTurnResult noneRes = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-none-1",
                    Tools = roTools,
                    ToolChoice = "none",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!noneRes.Accepted && noneRes.Stage == "tool_choice_policy" &&
                    noneRes.ErrorCode == "tool_choice_none_blocks_call",
                    "R3 tooling: tool_choice='none' blocks tool execution fail-closed");

                // 9. Named tool_choice mismatch against draft tool.
                WorkbenchToolTurnResult tcMismatch = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-tcmis-1",
                    Tools = roTools,
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("stat_file"),
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!tcMismatch.Accepted && tcMismatch.Stage == "tool_choice_policy" &&
                    tcMismatch.ErrorCode == "tool_choice_name_mismatch",
                    "R3 tooling: tool_choice named mismatch rejects draft fail-closed");

                // 10. Undeclared draft & final tool rejected.
                WorkbenchToolTurnResult undeclaredDraft = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-undec-d",
                    Tools = MakeR3ToolList("stat_file"),
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                WorkbenchToolTurnResult undeclaredFinal = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-undec-f",
                    Tools = MakeR3ToolList("read_file"),
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "stat_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!undeclaredDraft.Accepted && undeclaredDraft.ErrorCode == "undeclared_draft_tool" &&
                    !undeclaredFinal.Accepted && undeclaredFinal.ErrorCode == "undeclared_final_tool",
                    "R3 tooling: undeclared draft and final tools rejected fail-closed");

                // 11. Mutating tools declared in tools[] still blocked by SWAN allowlist.
                WorkbenchToolTurnResult mutating = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-mut-1",
                    Tools = MakeR3ToolList("write_file", "bash"),
                    ToolChoice = ToolChoiceValidator.BuildNamedFunctionChoice("write_file"),
                    DraftToolName = "write_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = "write_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!mutating.Accepted && mutating.Stage == "swan_stage" &&
                    mutating.ErrorCode == "blocked_mutating_or_dangerous_tool",
                    "R3 tooling: declared mutating write_file rejected fail-closed at swan_stage");

                // 12. Secret file access blocked (.env & .ssh/id_rsa).
                WorkbenchToolTurnResult envBlock = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-sec-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = ".env" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = ".env" }
                });
                WorkbenchToolTurnResult sshBlock = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-sec-2",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = ".ssh/id_rsa" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = ".ssh/id_rsa" }
                });
                Check(!envBlock.Accepted && envBlock.ErrorCode == "blocked_secret_file" &&
                    !sshBlock.Accepted && sshBlock.ErrorCode == "blocked_secret_file",
                    "R3 tooling: .env and .ssh/id_rsa secret files blocked fail-closed");

                // 13. Path traversal blocked.
                WorkbenchToolTurnResult trav = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-trav-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = "read_file",
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "../outside/outside.txt" },
                    FinalToolName = "read_file",
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "../outside/outside.txt" }
                });
                Check(!trav.Accepted && trav.Stage == "swan_stage" && trav.ErrorCode == "blocked_path_traversal",
                    "R3 tooling: parent-directory traversal blocked fail-closed");

                // 14. Unicode homoglyph tool name rejected.
                const string spoofedReadFile = "r\u0435ad_file"; // Cyrillic 'е'
                WorkbenchToolTurnResult homoglyph = svc.ValidateAndSpeculateToolTurn(new WorkbenchToolTurnRequest {
                    DraftId = "r3-homo-1",
                    Tools = roTools,
                    ToolChoice = "auto",
                    DraftToolName = spoofedReadFile,
                    DraftArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" },
                    FinalToolName = spoofedReadFile,
                    FinalArgs = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = "notes.txt" }
                });
                Check(!homoglyph.Accepted && !homoglyph.Committed,
                    "R3 tooling: Unicode homoglyph tool name rejected fail-closed");
            }
        } finally {
            SafeDeleteR3Dir(parent);
        }
    }

    static async Task CheckTrackR3FleetExportAndPresets()
    {
        string ws = CreateTempR3Dir("fleet");
        int port = FreePort();
        string baseUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);

        bool return500ForExporters = false;
        bool returnDuplicateKeyForPeers = false;
        DateTimeOffset nowUtc = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);

        try {
            using (var listener = new HttpListener()) {
            listener.Prefixes.Add(baseUrl + "/");
            listener.Start();

            using (var serverCts = new CancellationTokenSource()) {
                Task serverLoop = Task.Run(async () => {
                    while (!serverCts.IsCancellationRequested) {
                        HttpListenerContext ctx;
                        try { ctx = await listener.GetContextAsync().ConfigureAwait(false); }
                        catch { break; }

                        using (var resp = ctx.Response) {
                            string path = ctx.Request.Url.AbsolutePath;
                            resp.ContentType = "application/json";
                            byte[] bodyBytes;

                            if (path == "/v1/connect/exporters") {
                                if (return500ForExporters) {
                                    resp.StatusCode = 500;
                                    bodyBytes = Encoding.UTF8.GetBytes("{\"error\":\"boom\"}");
                                } else {
                                    resp.StatusCode = 200;
                                    bodyBytes = Encoding.UTF8.GetBytes(Json.Write(new {
                                        schema_version = 1,
                                        security_audit = "passed",
                                        base_root = baseUrl,
                                        base_v1 = baseUrl + "/v1",
                                        ollama_base_url = baseUrl,
                                        codex = new {
                                            target_path = "~/.codex/config.toml",
                                            auth_mode = "none",
                                            api_key_env = "ARCANE_API_KEY",
                                            toml = "model = \"live-model\"\nwire_api = \"responses\"\n"
                                        },
                                        claude_code = new {
                                            target_path = "~/.claude/settings.json",
                                            auth_mode = "local_placeholder",
                                            api_key_env = "ARCANE_API_KEY",
                                            settings = new {
                                                env = new Dictionary<string, object> {
                                                    ["ANTHROPIC_BASE_URL"] = baseUrl,
                                                    ["ANTHROPIC_MODEL"] = "live-model"
                                                }
                                            }
                                        }
                                    }));
                                }
                            } else if (path == "/v1/fleet/peers") {
                                resp.StatusCode = 200;
                                if (returnDuplicateKeyForPeers) {
                                    bodyBytes = Encoding.UTF8.GetBytes("{\"schema\":\"arcane-cap-v1\",\"schema\":\"arcane-cap-v1\",\"peers\":[]}");
                                } else {
                                    bodyBytes = Encoding.UTF8.GetBytes(Json.Write(new {
                                        schema = "arcane-cap-v1",
                                        generated_at_utc = nowUtc.ToString("o", CultureInfo.InvariantCulture),
                                        peers = new object[] {
                                            new {
                                                peer_id = "peer-busy",
                                                display_name = "Busy Node",
                                                runtime = "arcane",
                                                provider = "intel-b70",
                                                host = "127.0.0.1",
                                                gpus = new[] { new { name = "Arc Pro B70", vram_gb = 32.0 } },
                                                models = new[] { "agent-venus-35ba3b" },
                                                capabilities = new[] { "chat", "vision", "tools" },
                                                status = "busy",
                                                last_seen_utc = nowUtc.AddSeconds(-5).ToString("o", CultureInfo.InvariantCulture),
                                                latency_ms = 8.0
                                            },
                                            new {
                                                peer_id = "peer-expired",
                                                display_name = "Expired Node",
                                                runtime = "arcane",
                                                provider = "intel-b70",
                                                host = "127.0.0.1",
                                                gpus = new[] { new { name = "Arc Pro B70", vram_gb = 32.0 } },
                                                models = new[] { "agent-venus-35ba3b" },
                                                capabilities = new[] { "chat", "tools" },
                                                status = "online",
                                                last_seen_utc = nowUtc.AddSeconds(-180).ToString("o", CultureInfo.InvariantCulture),
                                                latency_ms = 2.0
                                            },
                                            new {
                                                peer_id = "peer-online-fast",
                                                display_name = "Fast Online Node",
                                                runtime = "arcane",
                                                provider = "intel-b70",
                                                host = "127.0.0.1",
                                                gpus = new[] { new { name = "Arc Pro B70", vram_gb = 32.0 } },
                                                models = new[] { "agent-venus-35ba3b" },
                                                capabilities = new[] { "chat", "tools" },
                                                status = "online",
                                                last_seen_utc = nowUtc.AddSeconds(-10).ToString("o", CultureInfo.InvariantCulture),
                                                latency_ms = 12.0
                                            },
                                            new {
                                                peer_id = "peer-online-rich",
                                                display_name = "Rich Online Node",
                                                runtime = "arcane",
                                                provider = "intel-b70",
                                                host = "127.0.0.1",
                                                gpus = new[] { new { name = "Arc Pro B70", vram_gb = 32.0 } },
                                                models = new[] { "agent-venus-35ba3b" },
                                                capabilities = new[] { "chat", "vision", "tools", "omni" },
                                                status = "online",
                                                last_seen_utc = nowUtc.AddSeconds(-8).ToString("o", CultureInfo.InvariantCulture),
                                                latency_ms = 20.0
                                            },
                                            new {
                                                peer_id = "peer-offline",
                                                display_name = "Offline Node",
                                                runtime = "arcane",
                                                provider = "intel-b70",
                                                host = "127.0.0.1",
                                                gpus = new[] { new { name = "Arc Pro B70", vram_gb = 32.0 } },
                                                models = new[] { "agent-venus-35ba3b" },
                                                capabilities = new[] { "chat", "tools" },
                                                status = "offline",
                                                last_seen_utc = nowUtc.AddSeconds(-300).ToString("o", CultureInfo.InvariantCulture),
                                                latency_ms = 99.0
                                            }
                                        }
                                    }));
                                }
                            } else {
                                resp.StatusCode = 404;
                                bodyBytes = Encoding.UTF8.GetBytes("{\"error\":\"not_found\"}");
                            }

                            resp.ContentLength64 = bodyBytes.Length;
                            await resp.OutputStream.WriteAsync(bodyBytes, 0, bodyBytes.Length).ConfigureAwait(false);
                        }
                    }
                });

                try {
                    using (var svc = ArcaneWorkbenchServices.CreateDefault(ws)) {
                        var target = new ConnectTarget {
                            Host = "127.0.0.1",
                            Port = port,
                            Scheme = "http",
                            ModelId = "agent-venus-35ba3b",
                            ContextLength = 32768
                        };

                        // Offline all-6 export
                        ConnectExporterBundle offlineAll = svc.ExportConnectConfigs(target);
                        Check(offlineAll.Source == "offline" && offlineAll.SecurityAuditPassed &&
                            offlineAll.Exports.Count == 6 &&
                            offlineAll.Codex != null && offlineAll.ClaudeCode != null &&
                            offlineAll.OpenCode != null && offlineAll.Cline != null &&
                            offlineAll.Odysseus != null && offlineAll.Ssn != null,
                            "R3 export: offline ExportConnectConfigs emits all 6 supported apps with passing audit");

                        // Single-app export & dead-app rejection
                        ConnectExporterBundle single = svc.ExportConnectConfigs(target, appId: "claude_code");
                        Check(single.Exports.Count == 1 && single.ClaudeCode != null,
                            "R3 export: single-app ExportConnectConfigs filters to requested app");

                        bool deadRejected = false;
                        try { svc.ExportConnectConfigs(target, appId: "roo_code"); }
                        catch (ArgumentException) { deadRejected = true; }
                        Check(deadRejected, "R3 export: rejects dropped dead app 'roo_code'");

                        bool wildcardRejected = false;
                        try {
                            svc.ExportConnectConfigs(new ConnectTarget { Host = "0.0.0.0", Port = port, ModelId = "ajax-9b" });
                        } catch (ConnectSecurityAuditException) { wildcardRejected = true; }
                        Check(wildcardRejected, "R3 export: rejects unsafe wildcard 0.0.0.0 host");

                        // Live loopback HttpListener fetch for /v1/connect/exporters
                        ConnectExporterBundle live = await svc.ExportConnectConfigsAsync(new Uri(baseUrl), target);
                        Check(live.Source == "live" && live.SecurityAuditPassed &&
                            live.Codex != null && live.Codex.Content.Contains("live-model") &&
                            live.ClaudeCode != null && live.ClaudeCode.Content.Contains("live-model"),
                            "R3 export: live loopback HttpListener fetch parses /v1/connect/exporters");

                        // Live HTTP 500 -> graceful offline_fallback
                        return500ForExporters = true;
                        ConnectExporterBundle fallback = await svc.ExportConnectConfigsAsync(new Uri(baseUrl), target, appId: "codex");
                        return500ForExporters = false;
                        Check(fallback.Source == "offline_fallback" && !string.IsNullOrEmpty(fallback.FallbackReason) &&
                            fallback.Exports.Count == 1 && fallback.Codex != null,
                            "R3 export: HTTP 500 from loopback exporter falls back cleanly to offline_fallback");

                        // Live loopback HttpListener fetch for arcane-cap-v1 /v1/fleet/peers + TTL pruning + deterministic ranking
                        WorkbenchFleetPeersResult peersRes = await svc.FetchLoopbackFleetPeersAsync(
                            baseUrl + "/v1/fleet/peers",
                            filter: new ArcaneCapV1PeerFilter {
                                RequiredCapabilities = new[] { "tools" },
                                RequiredModel = "agent-venus-35ba3b",
                                IncludeBusy = true,
                                IncludeStale = false,
                                IncludeOffline = false,
                                AsOfUtc = nowUtc,
                                StaleTtl = TimeSpan.FromSeconds(60)
                            },
                            asOfUtc: nowUtc,
                            staleTtl: TimeSpan.FromSeconds(60));
                        Check(peersRes.Success &&
                            peersRes.FetchResult.Snapshot.StaleCount == 1 &&
                            peersRes.RankedPeers.Select(p => p.PeerId).SequenceEqual(
                                new[] { "peer-online-rich", "peer-online-fast", "peer-busy" }),
                            "R3 fleet: loopback arcane-cap-v1 fetch prunes TTL-expired peer and ranks online by capability count before busy");

                        // Duplicate JSON key rejected from loopback peer endpoint
                        returnDuplicateKeyForPeers = true;
                        WorkbenchFleetPeersResult dupRes = await svc.FetchLoopbackFleetPeersAsync(baseUrl + "/v1/fleet/peers");
                        returnDuplicateKeyForPeers = false;
                        Check(!dupRes.Success && dupRes.FetchResult.ErrorCode == "duplicate_json_key",
                            "R3 fleet: duplicate JSON key from loopback peer server fails closed");

                        // Non-loopback, wildcard, and credentialed URIs rejected even with remote-enabled injected peer service
                        using (var remoteCapablePeer = new ArcaneCapV1PeerListService(new ArcaneCapV1PeerListOptions { AllowRemoteEndpoint = true }))
                        using (var guarded = new ArcaneWorkbenchServices(ws, peerListService: remoteCapablePeer, ownsPeerListService: false)) {
                            string[] blockedUrls = {
                                "http://example.com/v1/fleet/peers",
                                "https://example.com/v1/fleet/peers",
                                "http://0.0.0.0:8001/v1/fleet/peers",
                                "http://user:pass@127.0.0.1:8001/v1/fleet/peers"
                            };
                            bool allBlocked = true;
                            foreach (string badUrl in blockedUrls) {
                                WorkbenchFleetPeersResult r = await guarded.FetchLoopbackFleetPeersAsync(badUrl);
                                if (r.Success || string.IsNullOrEmpty(r.FetchResult.ErrorCode))
                                    allBlocked = false;
                            }
                            Check(allBlocked, "R3 fleet: facade enforces loopback-only SSRF guard even with remote-capable injected peer service");
                        }

                        // Workload preset selection
                        WorkbenchPresetSelection codingSel = svc.SelectWorkloadPreset(
                            "coding",
                            gpuVramMb: 32768,
                            commitLimitMb: 65536,
                            commitAvailMb: 49152,
                            physTotalMb: 65536,
                            pagefileSystemManaged: true,
                            port: port);
                        Check(codingSel.Preset.Id == "coding" &&
                            codingSel.ModelChoice.ModelId == "agent-venus-35ba3b" &&
                            codingSel.FitBadge.Status == "ok" &&
                            codingSel.ConnectExports.Length == 5 &&
                            codingSel.ConnectExports.All(e => e.App != ConnectExporterService.AppSsn),
                            "R3 presets: coding preset selects Agent-Venus 35B-A3B, fits B70, and emits 5 coding app configs");

                        WorkbenchPresetSelection codingAlt = svc.SelectWorkloadPreset(
                            "coding",
                            modelId: "agnes-3.1-flash",
                            gpuVramMb: 32768,
                            commitLimitMb: 65536,
                            commitAvailMb: 49152,
                            port: port);
                        Check(codingAlt.ModelChoice.ModelId == "agnes-3.1-flash" &&
                            codingAlt.ConnectExports.Any(e => e.App == ConnectExporterService.AppCodex && e.Content.Contains("agnes-3.1-flash")),
                            "R3 presets: alternative modelId propagates into generated Connect app exports");

                        WorkbenchPresetSelection simpleSel = svc.SelectWorkloadPreset("simple_chat");
                        Check(simpleSel.Preset.UsesBuiltInChatOnly && simpleSel.ConnectExports.Length == 0,
                            "R3 presets: simple_chat emits zero external Connect configs");

                        WorkbenchPresetSelection multiNoFit = svc.SelectWorkloadPreset(
                            "multi_app_server",
                            gpuVramMb: 8192,
                            commitLimitMb: 16384,
                            commitAvailMb: 8192);
                        Check(multiNoFit.ConnectExports.Length == 6 && multiNoFit.FitBadge.Status == "no_fit",
                            "R3 presets: multi_app_server emits all 6 exports and flags no_fit on 8 GiB VRAM");

                        bool badModelRejected = false;
                        try { svc.SelectWorkloadPreset("coding", modelId: "not-in-coding"); }
                        catch (ArgumentException) { badModelRejected = true; }
                        Check(badModelRejected, "R3 presets: rejects modelId not configured in selected preset");
                    }
                } finally {
                    serverCts.Cancel();
                    try { listener.Stop(); } catch { }
                    try { await serverLoop.ConfigureAwait(false); } catch { }
                }
            }
            }
        } finally {
            SafeDeleteR3Dir(ws);
        }
    }

    static void CheckTrackR3ProgressAndOmniFactory()
    {
        string ws = CreateTempR3Dir("progress-omni");
        try {
            using (var svc = ArcaneWorkbenchServices.CreateDefault(ws)) {
                // 1. Independent PromptProgressTracker instances & monotonic SSE lifecycle
                PromptProgressTracker t1 = svc.CreateProgressTracker();
                PromptProgressTracker t2 = svc.CreateProgressTracker();
                Check(!ReferenceEquals(t1, t2) && !t1.HasProgress && !t2.HasProgress,
                    "R3 progress: CreateProgressTracker returns distinct fresh trackers");

                PromptProgressParseStatus s1, s2, s3;
                PromptProgressEvent e1, e2, e3;
                string err1, err2, err3;
                bool ok1 = t1.TryProcessSseLine(
                    "data: {\"choices\":[{\"delta\":{}}],\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":300,\"time_ms\":150}}",
                    out s1, out e1, out err1);
                bool ok2 = t1.TryProcessSseLine(
                    "data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":800,\"time_ms\":400}}",
                    out s2, out e2, out err2);
                bool regressed = t1.TryProcessSseLine(
                    "data: {\"prompt_progress\":{\"total\":1000,\"cache\":200,\"processed\":700,\"time_ms\":500}}",
                    out s3, out e3, out err3);
                Check(ok1 && s1 == PromptProgressParseStatus.Parsed && Math.Abs(e1.Percent - 50.0) < 1e-6 &&
                    ok2 && s2 == PromptProgressParseStatus.Parsed && e2.IsComplete &&
                    !regressed && s3 == PromptProgressParseStatus.Error &&
                    t1.UpdateCount == 2 && !t2.HasProgress,
                    "R3 progress: tracks monotonic SSE prompt_progress and rejects backward token regression");

                t1.Reset();
                bool okAfterReset = t1.TryProcessSseLine(
                    "data: {\"total\":400,\"cache\":100,\"processed\":100,\"time_ms\":50}",
                    out s1, out e1, out err1);
                Check(okAfterReset && t1.UpdateCount == 1 && e1.Total == 400,
                    "R3 progress: Reset clears state for a new SSE generation");

                // 2. Omni loopback-only URI enforcement
                string[] validLoopback = {
                    "ws://127.0.0.1:8001/v1/realtime",
                    "ws://localhost:8001/v1/realtime",
                    "ws://[::1]:8001/v1/realtime",
                    "wss://127.0.0.1:8443/v1/realtime"
                };
                foreach (string uri in validLoopback) {
                    using (IMiniCpmOmniSessionService omni = svc.CreateOmniSession(uri)) {
                        Check(omni != null && !omni.IsConnected,
                            "R3 omni: CreateOmniSession accepts loopback URI " + uri);
                    }
                }

                // Caller's options object with AllowRemoteWss=true must NOT bypass facade guard or be mutated.
                var remoteOpt = new MiniCpmOmniSessionOptions { AllowRemoteWss = true };
                string[] blockedOmni = {
                    "ws://example.com:8001/v1/realtime",
                    "wss://example.com:8443/v1/realtime",
                    "ws://0.0.0.0:8001/v1/realtime",
                    "ws://[::]:8001/v1/realtime",
                    "ws://user:pass@127.0.0.1:8001/v1/realtime",
                    "ws://127.0.0.1:8001/v1/realtime\n"
                };
                bool allOmniBlocked = true;
                foreach (string bad in blockedOmni) {
                    bool threw = false;
                    try {
                        using (svc.CreateOmniSession(bad, remoteOpt)) { }
                    } catch (ArgumentException) { threw = true; }
                    if (!threw) allOmniBlocked = false;
                }
                Check(allOmniBlocked && remoteOpt.AllowRemoteWss,
                    "R3 omni: facade rejects remote/wildcard/credentialed/control-char URIs without mutating caller options");
            }
        } finally {
            SafeDeleteR3Dir(ws);
        }
    }
}
