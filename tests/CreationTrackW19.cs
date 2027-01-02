using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    sealed class W19CountingHandler : HttpMessageHandler
    {
        internal int DisposeCount;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeCount++;
            base.Dispose(disposing);
        }
    }

    static async Task CheckTrackW19Backend()
    {
        CheckW19FitCheckerValidationAndOverflow();
        CheckW19DoctorProbeNonFiniteAndOverflow();
        CheckW19OnboardingCommitFormulaAndCopy();
        await CheckW19DisposableServicesAndFacade();
        CheckW19W17CalibrationOverflowAndDirtyTracker();
        CheckW19U2ProgressStreamValidation();
        CheckW19I4GdnConv1dSiluBounds();
        CheckW19CopyHygieneAndCatalog();
        await CheckW19RealtimeClientLifecycle();
        await CheckW19H7AndM1U3BoundedReads();
        CheckW19AstraBonusFindings();
    }

    static bool W19Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static async Task<bool> W19ThrowsAsync<TEx>(Func<Task> action) where TEx : Exception
    {
        try {
            await action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static bool W19IsPureAscii(string text)
    {
        if (text == null) return true;
        for (int i = 0; i < text.Length; i++) {
            if (text[i] > 127) return false;
        }
        return true;
    }

    // =========================================================================
    // 1. P0-1: FitCheckerService NaN/Inf/overflow/pagefile/dead-ternary hardening
    // =========================================================================

    static void CheckW19FitCheckerValidationAndOverflow()
    {
        var svc = new FitCheckerService(pagefileSystemManagedProbe: () => false);
        double[] badMb = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0, 1e12 };

        for (int i = 0; i < badMb.Length; i++) {
            double bad = badMb[i];
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { CommitLimitMb = bad })),
                "W19 P0-1: FitChecker rejects CommitLimitMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { CommitAvailMb = bad })),
                "W19 P0-1: FitChecker rejects CommitAvailMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { PhysTotalMb = bad })),
                "W19 P0-1: FitChecker rejects PhysTotalMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { VramMb = bad })),
                "W19 P0-1: FitChecker rejects VramMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { VmmReservedVaMb = bad })),
                "W19 P0-1: FitChecker rejects VmmReservedVaMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { HpcBudgetMb = bad })),
                "W19 P0-1: FitChecker rejects HpcBudgetMb=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { HostMappedPleMiB = bad })),
                "W19 P0-1: FitChecker rejects HostMappedPleMiB=" + bad);
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { GpuVramMb = bad })),
                "W19 P0-1: FitChecker rejects GpuVramMb=" + bad);
        }

        // ModelGb upper bound (1e6 GiB = 1.024e9 MiB max).
        double[] badGb = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.5, 2e6 };
        for (int i = 0; i < badGb.Length; i++) {
            double bad = badGb[i];
            Check(W19Throws<ArgumentException>(() => svc.EvaluateLocal(new FitCheckRequest { ModelGb = bad })),
                "W19 P0-1: FitChecker rejects ModelGb=" + bad);
        }

        // BuildFitQueryPath enforces the exact same bounds.
        Check(W19Throws<ArgumentException>(() => FitCheckerService.BuildFitQueryPath(new FitCheckRequest { VramMb = 1e12 })),
            "W19 P0-1: BuildFitQueryPath rejects huge VramMb");
        Check(W19Throws<ArgumentException>(() => FitCheckerService.BuildFitQueryPath(new FitCheckRequest { CommitLimitMb = double.NaN })),
            "W19 P0-1: BuildFitQueryPath rejects NaN CommitLimitMb");

        // Valid upper-bound inputs saturate cleanly at int.MaxValue instead of wrapping negative to false "ok".
        FitCheckResult sat = svc.EvaluateLocal(new FitCheckRequest {
            ModelGb = FitCheckerService.MaxSafeModelGb,
            VmmReservedVaMb = FitCheckerService.MaxSafeMb,
            HpcBudgetMb = FitCheckerService.MaxSafeMb,
            GpuVramMb = 32768.0,
            CommitLimitMb = 65536.0,
            CommitAvailMb = 48000.0,
            PhysTotalMb = 32768.0,
            PagefileSystemManaged = false
        });
        Check(sat.Fit == "no_fit" && !sat.Fits,
            "W19 P0-1: saturated huge fit request reports no_fit (never false ok)");
        Check(sat.RequiredVramMb == 1024001040 && sat.RequiredCommitMb == int.MaxValue,
            "W19 P0-1: huge fit request preserves exact RequiredVramMb and saturates RequiredCommitMb at int.MaxValue");
        Check(sat.VmmReservedVaMb > 0 && sat.HpcBudgetMb > 0,
            "W19 P0-1: saturated VmmReservedVaMb and HpcBudgetMb remain positive");
        Check(sat.HasAdvisory("VRAM_NO_FIT") && sat.HasAdvisory("WDDM_COMMIT_EXCEEDS_LIMIT"),
            "W19 P0-1: saturated huge fit request emits VRAM_NO_FIT and WDDM_COMMIT_EXCEEDS_LIMIT");

        // Large GpuVramMb and CommitAvailMb threshold checks do not overflow (int)(x * 0.90) / (int)(x * 0.85).
        FitCheckResult largeOk = svc.EvaluateLocal(new FitCheckRequest {
            VramMb = 1000.0,
            VmmReservedVaMb = 0.0,
            HpcBudgetMb = 100.0,
            GpuVramMb = 1000000000.0,
            CommitLimitMb = 1000000000.0,
            CommitAvailMb = 1000000000.0,
            PhysTotalMb = 500000000.0,
            PagefileSystemManaged = false
        });
        Check(largeOk.Fit == "ok" && largeOk.Fits && largeOk.GpuVramMb == 1000000000,
            "W19 P0-1: large GpuVramMb and CommitAvailMb evaluate cleanly without threshold overflow");

        // BuildPagefileRemediation computes in long and never wraps negative near int.MaxValue.
        string pfFixed = FitCheckerService.BuildPagefileRemediation(int.MaxValue, 16384, int.MaxValue, false);
        Check(pfFixed.Contains(int.MaxValue.ToString()) && !pfFixed.Contains("at least -"),
            "W19 P0-1: BuildPagefileRemediation clamps deficit+4096 safely with physTotalMb");
        string pfNoPhys = FitCheckerService.BuildPagefileRemediation(int.MaxValue, null, int.MaxValue, true);
        Check(pfNoPhys.Contains(int.MaxValue.ToString()) && !pfNoPhys.Contains("at least -") &&
              pfNoPhys.Contains("system-managed"),
            "W19 P0-1: BuildPagefileRemediation clamps deficit+4096 safely without physTotalMb");

        // ParsePagingFilesSystemManaged dead-ternary cleanup keeps exact behavior.
        Check(FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"?:\pagefile.sys" }) == true,
            "W19 P2-5: ParsePagingFilesSystemManaged recognizes ?: auto");
        Check(FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"C:\pagefile.sys 0 0" }) == true,
            "W19 P2-5: ParsePagingFilesSystemManaged recognizes 0 0 auto");
        Check(FitCheckerService.ParsePagingFilesSystemManaged(new[] { @"C:\pagefile.sys 4096 8192" }) == false,
            "W19 P2-5: ParsePagingFilesSystemManaged returns false for fixed");
        Check(FitCheckerService.ParsePagingFilesSystemManaged(new[] { "   ", "" }) == false,
            "W19 P2-5: ParsePagingFilesSystemManaged returns false for whitespace-only");
        Check(FitCheckerService.ParsePagingFilesSystemManaged(Array.Empty<string>()) == false,
            "W19 P2-5: ParsePagingFilesSystemManaged returns false for empty");
        Check(FitCheckerService.ParsePagingFilesSystemManaged(null) == null,
            "W19 P2-5: ParsePagingFilesSystemManaged returns null for null");

        // ParseFitResponseJson ignores non-finite caller PhysTotalMb instead of casting NaN to int.MinValue.
        string validFitJson = "{\"object\":\"hardware_fit\",\"fit\":\"no_fit\",\"gpu_vram_mb\":16384," +
                              "\"required_vram_mb\":24000,\"required_commit_mb\":26000,\"commit_limit_mb\":20000}";
        FitCheckResult parsedNaNPhys = svc.ParseFitResponseJson(validFitJson, new FitCheckRequest { PhysTotalMb = double.NaN });
        Check(parsedNaNPhys.Fit == "no_fit" && parsedNaNPhys.RequiredCommitMb == 26000,
            "W19 P0-1: ParseFitResponseJson handles NaN request.PhysTotalMb safely");
        FitCheckResult parsedValidCommit = svc.EvaluateLocal(new FitCheckRequest {
            VramMb = 12000.0,
            HpcBudgetMb = 1024.0,
            GpuVramMb = 32768.0,
            CommitLimitMb = 32768.0,
            CommitAvailMb = 24576.0,
            PhysTotalMb = 32768.0,
            PagefileSystemManaged = false
        });
        Check(parsedValidCommit.Fit == "ok" && parsedValidCommit.RequiredCommitMb == 14156,
            "W19 P0-1: normal FitChecker calculation remains unchanged (14156 MiB)");
    }

    // =========================================================================
    // 2. P0-2: DoctorProbeService non-finite/overflow guards (no silent 32768)
    // =========================================================================

    static void CheckW19DoctorProbeNonFiniteAndOverflow()
    {
        var doc = new DoctorProbeService();
        double[] badVals = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0, 1e12 };

        for (int i = 0; i < badVals.Length; i++) {
            double bad = badVals[i];
            DoctorCheckV2 cVram = doc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true, HasCommitProbe = true, CommitLimitMb = 65536, CommitAvailMb = 65536,
                PhysTotalMb = 32768, VramMb = bad
            }).Single(c => c.Id == "win11_wddm_commit_budget");
            Check(cVram.Status == "skip" &&
                  Equals(cVram.Details["severity_note"], "invalid_memory_input") &&
                  Equals(cVram.Details["display_status"], "Not Checked") &&
                  !cVram.Details.ContainsKey("vram_mb") &&
                  K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(cVram.Summary).Clean,
                "W19 P0-2: DoctorProbe skips invalid VramMb=" + bad + " without 32768 fallback");

            DoctorCheckV2 cVmm = doc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true, HasCommitProbe = true, CommitLimitMb = 65536, CommitAvailMb = 65536,
                PhysTotalMb = 32768, VramMb = 16384, VmmReservedVaMb = bad
            }).Single(c => c.Id == "win11_wddm_commit_budget");
            Check(cVmm.Status == "skip" && Equals(cVmm.Details["severity_note"], "invalid_memory_input"),
                "W19 P0-2: DoctorProbe skips invalid VmmReservedVaMb=" + bad);

            DoctorCheckV2 cHpc = doc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true, HasCommitProbe = true, CommitLimitMb = 65536, CommitAvailMb = 65536,
                PhysTotalMb = 32768, VramMb = 16384, HpcBudgetMb = bad
            }).Single(c => c.Id == "win11_wddm_commit_budget");
            Check(cHpc.Status == "skip" && Equals(cHpc.Details["severity_note"], "invalid_memory_input"),
                "W19 P0-2: DoctorProbe skips invalid HpcBudgetMb=" + bad);
        }

        // Non-finite GPU VRAM entry is ignored rather than poisoning totalVramGiB.
        DoctorCheckV2 cBadGpu = doc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 65536, CommitAvailMb = 65536, PhysTotalMb = 32768,
            Gpus = new[] {
                new DoctorGpuSummary { Name = "Bad", VramGiB = double.NaN },
                new DoctorGpuSummary { Name = "Inf", VramGiB = double.PositiveInfinity },
                new DoctorGpuSummary { Name = "Good", VramGiB = 16.0 }
            }
        }).Single(c => c.Id == "win11_wddm_commit_budget");
        Check(cBadGpu.Status == "pass" && Equals(cBadGpu.Details["vram_mb"], 16384),
            "W19 P0-2: DoctorProbe ignores NaN/Inf GPU VramGiB entries and keeps valid 16384 MiB");

        // Huge valid inputs saturate required_commit_mb to int.MaxValue and fail (never wrap negative to pass).
        DoctorCheckV2 cSat = doc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 32768, CommitAvailMb = 24000,
            PhysTotalMb = 32768, VramMb = FitCheckerService.MaxSafeMb,
            VmmReservedVaMb = FitCheckerService.MaxSafeMb, HpcBudgetMb = FitCheckerService.MaxSafeMb
        }).Single(c => c.Id == "win11_wddm_commit_budget");
        Check(cSat.Status == "fail" &&
              Equals(cSat.Details["required_commit_mb"], int.MaxValue) &&
              Equals(cSat.Details["deficit_mb"], int.MaxValue - 32768),
            "W19 P0-2: DoctorProbe saturates huge valid commit budget to int.MaxValue without negative wrap");

        // Intentional omitted VRAM on Windows still preserves legacy 32768 default.
        DoctorCheckV2 cOmitted = doc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true, CommitLimitMb = 65536, CommitAvailMb = 65536, PhysTotalMb = 32768
        }).Single(c => c.Id == "win11_wddm_commit_budget");
        Check(cOmitted.Status == "pass" && Equals(cOmitted.Details["vram_mb"], 32768) &&
              Equals(cOmitted.Details["required_commit_mb"], 35153),
            "W19 P0-2: DoctorProbe preserves 32768 MiB fallback when VRAM is intentionally omitted");

        // Non-finite inputs on non-Windows also skip safely without throwing.
        DoctorCheckV2 cNonWinBad = doc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = false, HasCommitProbe = false, VramMb = double.NaN
        }).Single(c => c.Id == "win11_wddm_commit_budget");
        Check(cNonWinBad.Status == "skip" && Equals(cNonWinBad.Details["severity_note"], "invalid_memory_input"),
            "W19 P0-2: non-Windows DoctorProbe skips NaN VramMb safely");
    }

    // =========================================================================
    // 3. P0-3: ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB & copy
    // =========================================================================

    static void CheckW19OnboardingCommitFormulaAndCopy()
    {
        double[] bad = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.001, 1e12 };
        for (int i = 0; i < bad.Length; i++) {
            double v = bad[i];
            Check(W19Throws<ArgumentOutOfRangeException>(() => ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(v, 0.0, 0.0)),
                "W19 P0-3: ComputeDellT2RequiredCommitMiB rejects vramMb=" + v);
            Check(W19Throws<ArgumentOutOfRangeException>(() => ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(1000.0, v, 0.0)),
                "W19 P0-3: ComputeDellT2RequiredCommitMiB rejects vmmReservedVaMb=" + v);
            Check(W19Throws<ArgumentOutOfRangeException>(() => ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(1000.0, 0.0, v)),
                "W19 P0-3: ComputeDellT2RequiredCommitMiB rejects hpcBudgetMb=" + v);
        }

        Check(ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(0.0, 0.0, 0.0) == 1000.0,
            "W19 P0-3: ComputeDellT2RequiredCommitMiB(0,0,0) == 1000");
        Check(ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(24000.0, 2000.0, 1024.0) == 28310.0,
            "W19 P0-3: ComputeDellT2RequiredCommitMiB matches calibrated 28310 MiB");
        double maxOk = ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(1e9, 1e9, 1e9);
        Check(!double.IsNaN(maxOk) && !double.IsInfinity(maxOk) && maxOk == 3022001000.0,
            "W19 P0-3: ComputeDellT2RequiredCommitMiB at 1e9 inputs returns exact finite result");

        var tightMem = new WindowsMemoryCommitSnapshot {
            Measured = true, TotalPhysicalGiB = 16.0, CommitLimitGiB = 20.0, CommitAvailableGiB = 18.0
        };
        WddmCommitGuardrailResult gr = ArcaneOnboardingService.EvaluateWddmCommitGuardrail(
            tightMem, 32.0, hostRamGiBOverride: 16.0);
        Check(gr.Severity == "critical" &&
              gr.Remediation.Contains("ARCANE_HOST_CACHE_MB") &&
              !gr.Remediation.Contains("B70_HOST_CACHE_MB"),
            "W19 P1-5: EvaluateWddmCommitGuardrail remediation cites ARCANE_HOST_CACHE_MB");
    }

    // =========================================================================
    // 4. P0-5 & P2-2 & P1-7: IDisposable cleanup across services and facade
    // =========================================================================

    static async Task CheckW19DisposableServicesAndFacade()
    {
        // FitCheckerService: IDisposable, idempotent, throws on CheckFitAsync after Dispose, preserves caller handler
        var fitOwned = new FitCheckerService();
        Check(fitOwned is IDisposable, "W19 P0-5: FitCheckerService implements IDisposable");
        fitOwned.Dispose();
        fitOwned.Dispose();
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            fitOwned.CheckFitAsync(new Uri("http://127.0.0.1:8001"), new FitCheckRequest { VramMb = 1000.0 })),
            "W19 P0-5: disposed FitCheckerService throws ObjectDisposedException on CheckFitAsync");
        Check(fitOwned.EvaluateLocal(new FitCheckRequest { VramMb = 1000.0, GpuVramMb = 32768.0 }).Fit == "ok",
            "W19 P0-5: disposed FitCheckerService still permits stateless EvaluateLocal");

        var fitExtHandler = new W19CountingHandler();
        var fitBorrowed = new FitCheckerService(fitExtHandler);
        fitBorrowed.Dispose();
        Check(fitExtHandler.DisposeCount == 0,
            "W19 P0-5: FitCheckerService does not dispose caller-supplied HttpMessageHandler");
        fitExtHandler.Dispose();

        // CatalogV2LoaderService: IDisposable, idempotent, throws on LoadFromUriAsync after Dispose, preserves caller handler
        var catOwned = new CatalogV2LoaderService();
        Check(catOwned is IDisposable, "W19 P0-5: CatalogV2LoaderService implements IDisposable");
        catOwned.Dispose();
        catOwned.Dispose();
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            catOwned.LoadFromUriAsync(new Uri("http://127.0.0.1:8001/catalog.json"))),
            "W19 P0-5: disposed CatalogV2LoaderService throws ObjectDisposedException on LoadFromUriAsync");

        var catExtHandler = new W19CountingHandler();
        var catBorrowed = new CatalogV2LoaderService(handler: catExtHandler);
        catBorrowed.Dispose();
        Check(catExtHandler.DisposeCount == 0,
            "W19 P0-5: CatalogV2LoaderService does not dispose caller-supplied HttpMessageHandler");
        catExtHandler.Dispose();

        // ConnectExporterService: IDisposable, idempotent, throws on FetchLiveExportersAsync after Dispose, preserves caller handler
        var expOwned = new ConnectExporterService();
        Check(expOwned is IDisposable, "W19 P0-5: ConnectExporterService implements IDisposable");
        expOwned.Dispose();
        expOwned.Dispose();
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            expOwned.FetchLiveExportersAsync(new Uri("http://127.0.0.1:8001"), new ConnectTarget())),
            "W19 P0-5: disposed ConnectExporterService throws ObjectDisposedException on FetchLiveExportersAsync");

        var expExtHandler = new W19CountingHandler();
        var expBorrowed = new ConnectExporterService(expExtHandler);
        expBorrowed.Dispose();
        Check(expExtHandler.DisposeCount == 0,
            "W19 P0-5: ConnectExporterService does not dispose caller-supplied HttpMessageHandler");
        expExtHandler.Dispose();

        // ArcaneWorkbenchServices disposes owned FitCheckerService & ConnectExporterService (default ctor and CreateDefault).
        string tmpRoot = Path.Combine(Path.GetTempPath(), "arcane_w19_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpRoot);
        try {
            IFitCheckerService ownedFitRef;
            IConnectExporterService ownedExpRef;
            using (var ws = new ArcaneWorkbenchServices(tmpRoot)) {
                ownedFitRef = ws.FitChecker;
                ownedExpRef = ws.ConnectExporter;
            }
            Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
                ownedFitRef.CheckFitAsync(new Uri("http://127.0.0.1:8001"), new FitCheckRequest { VramMb = 1000.0 })),
                "W19 P0-5: ArcaneWorkbenchServices.Dispose disposes default FitCheckerService");
            Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
                ownedExpRef.FetchLiveExportersAsync(new Uri("http://127.0.0.1:8001"), new ConnectTarget())),
                "W19 P0-5: ArcaneWorkbenchServices.Dispose disposes default ConnectExporterService");

            IFitCheckerService defFitRef;
            IConnectExporterService defExpRef;
            using (var wsDef = ArcaneWorkbenchServices.CreateDefault(tmpRoot)) {
                defFitRef = wsDef.FitChecker;
                defExpRef = wsDef.ConnectExporter;
            }
            Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
                defFitRef.CheckFitAsync(new Uri("http://127.0.0.1:8001"), new FitCheckRequest { VramMb = 1000.0 })),
                "W19 P0-5: CreateDefault facade disposes owned FitCheckerService");
            Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
                defExpRef.FetchLiveExportersAsync(new Uri("http://127.0.0.1:8001"), new ConnectTarget())),
                "W19 P0-5: CreateDefault facade disposes owned ConnectExporterService");

            // Caller-owned ConnectExporterService & FitCheckerService are NOT disposed by facade.
            var callerFit = new FitCheckerService(new W19CountingHandler());
            var callerExp = new ConnectExporterService(new W19CountingHandler());
            using (var wsExt = new ArcaneWorkbenchServices(tmpRoot, fitChecker: callerFit, connectExporter: callerExp)) {
                Check(ReferenceEquals(wsExt.FitChecker, callerFit) && ReferenceEquals(wsExt.ConnectExporter, callerExp),
                    "W19 P0-5: facade preserves caller-supplied fitChecker and connectExporter references");
            }
            FitCheckResult stillLiveFit = await callerFit.CheckFitWithFallbackAsync(
                new Uri("http://127.0.0.1:8001"), new FitCheckRequest { VramMb = 1000.0 });
            Check(stillLiveFit.RawError == null || !stillLiveFit.RawError.Contains("disposed"),
                "W19 P0-5: facade does not dispose caller-owned FitCheckerService");
            ConnectExporterBundle stillLiveExp = await callerExp.ExportWithFallbackAsync(
                new Uri("http://127.0.0.1:8001"), new ConnectTarget());
            Check(stillLiveExp.FallbackReason == null || !stillLiveExp.FallbackReason.Contains("disposed"),
                "W19 P0-5: facade does not dispose caller-owned ConnectExporterService");
            callerFit.Dispose();
            callerExp.Dispose();

            // P2-2: ArcaneWorkbenchServices.disposed field is volatile.
            FieldInfo disposedField = typeof(ArcaneWorkbenchServices).GetField("disposed", BindingFlags.NonPublic | BindingFlags.Instance);
            Check(disposedField != null &&
                  disposedField.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsVolatile)),
                "W19 P2-2: ArcaneWorkbenchServices.disposed is volatile");
        } finally {
            try { Directory.Delete(tmpRoot, true); } catch { }
        }

        // P1-7: ObservationSession implements IDisposable, cancels token on Dispose, and keeps exact LayerLabel glyphs.
        var obs = new ObservationSession("window", (r, ct) => Task.FromResult("{}"), () => Task.CompletedTask, windowLayers: true);
        Check(obs is IDisposable && !obs.Closed.IsCancellationRequested,
            "W19 P1-7: ObservationSession implements IDisposable and starts open");
        obs.Dispose();
        obs.Dispose();
        Check(obs.Closed.IsCancellationRequested,
            "W19 P1-7: ObservationSession.Dispose cancels Closed token idempotently");
    }

    // =========================================================================
    // 5. P1-1 & P2-3: W17 overflow guards and dirty-tracker out-of-order writes
    // =========================================================================

    static void CheckW19W17CalibrationOverflowAndDirtyTracker()
    {
        // Geometry byte overflow in checked {} returns Valid=false cleanly.
        Qwen4RuntimeCalibrationResult ovf = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput {
                WeightsMiB = 1000.0,
                KvMiB = 100.0,
                Ctx = 4096,
                Slots = 1,
                BlockCount = 100000,
                HV = 100000,
                SsmState = 100000
            });
        Check(!ovf.Valid && ovf.ErrorCode == W17V5CalibrationAndResilienceService.ErrQwen4InvalidInput,
            "W19 P1-1: ComputeQwen4RuntimeCalibration catches long byte overflow cleanly");

        // TotalRequiredVramMiB exceeding int.MaxValue fails cleanly instead of wrapping negative.
        Qwen4RuntimeCalibrationResult bigTotal = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput {
                WeightsMiB = (double)int.MaxValue,
                KvMiB = 1024.0,
                Ctx = 4096,
                Slots = 1
            });
        Check(!bigTotal.Valid && bigTotal.ErrorCode == W17V5CalibrationAndResilienceService.ErrQwen4InvalidInput,
            "W19 P1-1: ComputeQwen4RuntimeCalibration rejects total VRAM > int.MaxValue");

        // Normal calibration still passes with valid positive TotalRequiredVramMiB.
        Qwen4RuntimeCalibrationResult okCal = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput {
                WeightsMiB = 19000.0,
                KvMiB = 512.0,
                Ctx = 8192,
                Slots = 1
            });
        Check(okCal.Valid && okCal.TotalRequiredVramMiB > 19512,
            "W19 P1-1: ComputeQwen4RuntimeCalibration normal case succeeds");

        // ComputeEffectivePipelineLayers avoids int overflow on nextnHeads + rankCount - 1.
        EffectivePipelineLayersResult eff1 = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(64, int.MaxValue, 4);
        Check(eff1.Valid && eff1.TrunkLocalHeadsPerRank > 0 && eff1.PhantomLayersAvoided >= 0 && eff1.EffectiveLayers == 64,
            "W19 P1-1: ComputeEffectivePipelineLayers(64, int.MaxValue, 4) avoids int overflow");
        EffectivePipelineLayersResult eff2 = W17V5CalibrationAndResilienceService.ComputeEffectivePipelineLayers(64, int.MaxValue, int.MaxValue);
        Check(eff2.Valid && eff2.TrunkLocalHeadsPerRank == 1 && eff2.EffectiveLayers == 64,
            "W19 P1-1: ComputeEffectivePipelineLayers(64, int.MaxValue, int.MaxValue) avoids int overflow");

        // P2-3: PeersSnapshotDirtyTracker handles out-of-order concurrent completions without rolling back hash or clearing newer dirty state.
        var tracker = new PeersSnapshotDirtyTracker();
        var gen1Entered = new ManualResetEventSlim(false);
        var gen1Release = new ManualResetEventSlim(false);
        PeersSnapshotPersistResult gen1Res = null;
        Task gen1Task = Task.Run(() => {
            gen1Res = tracker.TryPersistSnapshot("{\"v\":1}", 1000L, _ => {
                gen1Entered.Set();
                gen1Release.Wait(5000);
                return Win32RenameAttemptOutcome.Ok();
            });
        });
        Check(gen1Entered.Wait(5000), "W19 P2-3: gen1 write started");
        PeersSnapshotPersistResult gen2Res = tracker.TryPersistSnapshot("{\"v\":2}", 1001L, _ => Win32RenameAttemptOutcome.Ok());
        Check(gen2Res.Succeeded && !gen2Res.DirtyAfter,
            "W19 P2-3: gen2 completed cleanly and cleared dirty flag");
        gen1Release.Set();
        Check(gen1Task.Wait(5000) && gen1Res != null && gen1Res.Succeeded,
            "W19 P2-3: delayed gen1 completed");
        // Verify gen2 hash is still authoritative (gen2 skipped as unchanged; gen1 NOT skipped as unchanged).
        PeersSnapshotPersistResult repeatGen2 = tracker.TryPersistSnapshot("{\"v\":2}", 1002L, _ => Win32RenameAttemptOutcome.Ok());
        Check(repeatGen2.Succeeded && repeatGen2.SkippedUnchanged,
            "W19 P2-3: delayed gen1 did not roll back lastPersistedHash from gen2");
        PeersSnapshotPersistResult repeatGen1 = tracker.TryPersistSnapshot("{\"v\":1}", 1003L, _ => Win32RenameAttemptOutcome.Ok());
        Check(repeatGen1.Succeeded && !repeatGen1.SkippedUnchanged,
            "W19 P2-3: stale gen1 payload is rewritten rather than falsely skipped");

        // Also test gen1 finishing while gen2 is still in flight -> gen1 leaves isDirty == true.
        var gen2Entered = new ManualResetEventSlim(false);
        var gen2Release = new ManualResetEventSlim(false);
        tracker.MarkDirty();
        var g1Early = new ManualResetEventSlim(false);
        var g1Go = new ManualResetEventSlim(false);
        PeersSnapshotPersistResult g1EarlyRes = null;
        Task g1Task = Task.Run(() => {
            g1EarlyRes = tracker.TryPersistSnapshot("{\"v\":3}", 2000L, _ => {
                g1Early.Set();
                g1Go.Wait(5000);
                return Win32RenameAttemptOutcome.Ok();
            });
        });
        Check(g1Early.Wait(5000), "W19 P2-3: early write started");
        Task g2Task = Task.Run(() => {
            tracker.TryPersistSnapshot("{\"v\":4}", 2001L, _ => {
                gen2Entered.Set();
                gen2Release.Wait(5000);
                return Win32RenameAttemptOutcome.Ok();
            });
        });
        Check(gen2Entered.Wait(5000), "W19 P2-3: newer in-flight write started");
        g1Go.Set();
        Check(g1Task.Wait(5000) && g1EarlyRes.DirtyAfter && tracker.IsDirty,
            "W19 P2-3: earlier completion does not clear isDirty while newer write is in flight");
        gen2Release.Set();
        Check(g2Task.Wait(5000) && !tracker.IsDirty,
            "W19 P2-3: newer completion clears isDirty cleanly");
    }

    // =========================================================================
    // 6. P1-2: U2U5U6OversightFitP2pService.ValidateProgressStream bounds
    // =========================================================================

    static void CheckW19U2ProgressStreamValidation()
    {
        double fakeNow = 0.0;
        long fakeWall = 1000L;
        var emitter = new U2ProgressSseEmitter("req-w19", intervalS: 0.5, qualityMode: "Lossless",
            clockS: () => fakeNow, wallMs: () => fakeWall);
        string f1 = emitter.ForceEmit("prefill", promptTokensProcessed: 10, promptTokensTotal: 20);
        fakeNow = 0.5;
        fakeWall = 1500L;
        string f2 = emitter.ForceEmit("decode", promptTokensProcessed: 20, promptTokensTotal: 20, generatedTokens: 5);
        string validSse = f1 + f2 + "data: [DONE]\n\n";

        double[] badVals = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.01 };
        for (int i = 0; i < badVals.Length; i++) {
            double bad = badVals[i];
            string jitCode = null;
            try { U2TelemetrySse.ValidateProgressStream(validSse, 1.0, 1.0, bad); }
            catch (TelemetryErrorException ex) { jitCode = ex.Code; }
            Check(jitCode == "INVALID_JITTER_TOLERANCE",
                "W19 P1-2: ValidateProgressStream rejects jitterToleranceS=" + bad);

            string durCode = null;
            try { U2TelemetrySse.ValidateProgressStream(validSse, 1.0, bad, 0.05); }
            catch (TelemetryErrorException ex) { durCode = ex.Code; }
            Check(durCode == "INVALID_TOTAL_DURATION",
                "W19 P1-2: ValidateProgressStream rejects totalDurationS=" + bad);
        }

        // Huge finite duration must not wrap (int)Math.Floor(spanS * minHz) to negative and bypass SSE_RATE_TOO_LOW.
        string hugeDurCode = null;
        try { U2TelemetrySse.ValidateProgressStream(validSse, 1.0, 1e15, 0.05); }
        catch (TelemetryErrorException ex) { hugeDurCode = ex.Code; }
        Check(hugeDurCode == "SSE_RATE_TOO_LOW",
            "W19 P1-2: huge finite totalDurationS triggers SSE_RATE_TOO_LOW instead of int wrap bypass");

        // Product overflow (spanS * minHz -> +Infinity) must also trigger SSE_RATE_TOO_LOW cleanly.
        string prodOvfCode = null;
        try { U2TelemetrySse.ValidateProgressStream(validSse, 1e10, 1e308, 1.0); }
        catch (TelemetryErrorException ex) { prodOvfCode = ex.Code; }
        Check(prodOvfCode == "SSE_RATE_TOO_LOW",
            "W19 P1-2: spanS * minHz overflow triggers SSE_RATE_TOO_LOW cleanly");

        // Valid stream still succeeds.
        U2ProgressStreamReport okRep = U2TelemetrySse.ValidateProgressStream(validSse, 1.0, 1.0, 0.05);
        Check(okRep.Ok && okRep.EventCount == 2 && okRep.DoneMarkerSeen,
            "W19 P1-2: valid progress stream continues to pass");
    }

    // =========================================================================
    // 7. P1-3: I4I5I6IkcOraclesService.GdnConv1dSiluF64 overflow & buffer checks
    // =========================================================================

    static void CheckW19I4GdnConv1dSiluBounds()
    {
        var x = new[] { 1.0, 2.0, 3.0, 4.0 };
        var w = new[] { 0.5, 0.5, 0.5, 0.5 };
        var st = new[] { 0.1, 0.2 };
        var bias = new[] { 0.0, 0.0 };
        var outOk = new double[4];

        // Overflow checks
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(uint.MaxValue, 2u, 1u, x, w, null, null, outOk) == IkcFopStatus.ErrOverflow,
            "W19 P1-3: GdnConv1dSiluF64 rejects seqLen*channels overflow");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(1u, 0x40000000u, 4u, x, w, null, st, outOk) == IkcFopStatus.ErrOverflow,
            "W19 P1-3: GdnConv1dSiluF64 rejects channels*convKernel overflow");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(1u, 0x80000001u, 1u, x, w, null, null, outOk) == IkcFopStatus.ErrOverflow,
            "W19 P1-3: GdnConv1dSiluF64 rejects channels > int.MaxValue");

        // Short buffers return ErrBadShape (never ErrNonFinite or IndexOutOfRangeException)
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, bias, st, new double[3]) == IkcFopStatus.ErrBadShape,
            "W19 P1-3: short output returns ErrBadShape (not ErrNonFinite)");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, new double[3], w, bias, st, outOk) == IkcFopStatus.ErrBadShape,
            "W19 P1-3: short x returns ErrBadShape");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, new double[3], bias, st, outOk) == IkcFopStatus.ErrBadShape,
            "W19 P1-3: short convW returns ErrBadShape");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, bias, new double[1], outOk) == IkcFopStatus.ErrBadShape,
            "W19 P1-3: short ioConvState returns ErrBadShape");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, new double[1], st, outOk) == IkcFopStatus.ErrBadShape,
            "W19 P1-3: short convBiasOpt returns ErrBadShape");

        // Real NaN inputs still return ErrNonFinite
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, new[] { double.NaN, 0.0, 0.0, 0.0 }, w, bias, st, outOk) == IkcFopStatus.ErrNonFinite,
            "W19 P1-3: NaN x returns ErrNonFinite");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, new[] { double.NaN, 0.0, 0.0, 0.0 }, bias, st, outOk) == IkcFopStatus.ErrNonFinite,
            "W19 P1-3: NaN convW returns ErrNonFinite");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, new[] { double.NaN, 0.0 }, st, outOk) == IkcFopStatus.ErrNonFinite,
            "W19 P1-3: NaN convBiasOpt returns ErrNonFinite");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, bias, new[] { double.PositiveInfinity, 0.0 }, outOk) == IkcFopStatus.ErrNonFinite,
            "W19 P1-3: Inf ioConvState returns ErrNonFinite");

        // Valid kernel=1 and kernel=2 continue to succeed.
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 1u, x, new[] { 0.5, 0.5 }, null, null, outOk) == IkcFopStatus.Ok,
            "W19 P1-3: valid kernel=1 succeeds");
        Check(I4I5I6IkcOraclesService.GdnConv1dSiluF64(2u, 2u, 2u, x, w, bias, new[] { 0.1, 0.2 }, outOk) == IkcFopStatus.Ok,
            "W19 P1-3: valid kernel=2 succeeds");
    }

    // =========================================================================
    // 8. P1-4 & P1-5: H5 disclaimer scrub, K7 regex, and Catalog ARCANE copy
    // =========================================================================

    static void CheckW19CopyHygieneAndCatalog()
    {
        var sim = new H5S4SimulationReport();
        Check(sim.Disclaimer.IndexOf("TurinD8", StringComparison.OrdinalIgnoreCase) < 0 &&
              sim.Disclaimer.Contains("your target 2x B70 hardware") &&
              W19IsPureAscii(sim.Disclaimer) &&
              K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(sim.Disclaimer).Clean,
            "W19 P1-4: H5S4SimulationReport disclaimer is pure ASCII and free of lab machine names");

        string[] leaks = {
            "Verified on TurinD8 rig",
            "Host turind8 reported latency",
            "Snapshot from steve-b70s box",
            "Machine STEVE-B70S online",
            "Dell T2 saw errors",
            "DESKTOP-ESDVGJS note",
            "AI-5090 test"
        };
        for (int i = 0; i < leaks.Length; i++) {
            Check(!K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(leaks[i]).Clean,
                "W19 P1-4: K7 hygiene regex catches '" + leaks[i] + "'");
        }
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Verified on your target 2x B70 hardware.").Clean,
            "W19 P1-4: K7 hygiene regex permits generic hardware copy");

        foreach (Catalog choice in Catalog.Choices) {
            Check(choice.HardwareNote == null || !choice.HardwareNote.Contains("B70_HOST_CACHE_MB"),
                "W19 P1-5: Catalog HardwareNote free of legacy B70_HOST_CACHE_MB for " + choice.Id);
        }
        Catalog q4 = Catalog.FindById("qwen4-35b-a3b");
        Check(q4 != null && q4.HardwareNote.Contains("ARCANE_HOST_CACHE_MB=1024"),
            "W19 P1-5: qwen4-35b-a3b HardwareNote cites ARCANE_HOST_CACHE_MB");
        Catalog nemo = Catalog.FindById("mistral-5-nano-nemochonk-95b");
        CatalogHardwareFit nemoWarn = nemo.CheckHardwareFit(1, 32.0, 64.0, requestedHostCacheMiB: 2048);
        Check(nemoWarn.Warning != null && nemoWarn.Warning.Contains("ARCANE_HOST_CACHE_MB") && !nemoWarn.Warning.Contains("B70_HOST_CACHE_MB"),
            "W19 P1-5: NemoChonk warning cites ARCANE_HOST_CACHE_MB");
        Catalog ink = Catalog.FindById("inkling-2-mini");
        CatalogHardwareFit inkWarn = ink.CheckHardwareFit(1, 32.0, 64.0, requestedHostCacheMiB: 256);
        Check(inkWarn.Warning != null && inkWarn.Warning.Contains("ARCANE_HOST_CACHE_MB") && !inkWarn.Warning.Contains("B70_HOST_CACHE_MB"),
            "W19 P1-5: Inkling cache warning cites ARCANE_HOST_CACHE_MB");
    }

    // =========================================================================
    // 9. P1-6: ArcaneRealtimeClient volatile disposed, lock refcount & URI reset
    // =========================================================================

    static async Task CheckW19RealtimeClientLifecycle()
    {
        // volatile disposed field
        FieldInfo disposedField = typeof(ArcaneRealtimeClient).GetField("disposed", BindingFlags.NonPublic | BindingFlags.Instance);
        Check(disposedField != null &&
              disposedField.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsVolatile)),
            "W19 P1-6: ArcaneRealtimeClient.disposed is volatile");

        // Failed ConnectAsync leaves ConnectedUri/policy cleared.
        using (var client = new ArcaneRealtimeClient()) {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3))) {
                bool threw = false;
                try {
                    await client.ConnectAsync(new Uri("ws://127.0.0.1:1/v1/realtime"),
                        initialVideo: new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.ExactSliceCache },
                        token: cts.Token);
                } catch {
                    threw = true;
                }
                Check(threw && client.ConnectedUri == null && !client.IsConnected &&
                      client.ActiveVideoPolicy == null && !client.IsVideoPolicyConfirmed,
                    "W19 P1-6: failed ConnectAsync leaves ConnectedUri and video policy cleared");
            }
        }

        // Dispose idempotency and post-dispose exceptions.
        var disp = new ArcaneRealtimeClient();
        disp.Dispose();
        disp.Dispose();
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            disp.ConnectAsync(new Uri("ws://127.0.0.1:1/v1/realtime"))),
            "W19 P1-6: disposed ArcaneRealtimeClient throws ObjectDisposedException on ConnectAsync");
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            disp.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.Full })),
            "W19 P1-6: disposed ArcaneRealtimeClient throws ObjectDisposedException on UpdateSessionAsync");
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            disp.CreateResponseAsync("p1")),
            "W19 P1-6: disposed ArcaneRealtimeClient throws ObjectDisposedException on CreateResponseAsync");
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            disp.CancelResponseAsync()),
            "W19 P1-6: disposed ArcaneRealtimeClient throws ObjectDisposedException on CancelResponseAsync");
        Check(await W19ThrowsAsync<ObjectDisposedException>(() =>
            disp.SendJsonAsync("{\"type\":\"ping\"}")),
            "W19 P1-6: disposed ArcaneRealtimeClient throws ObjectDisposedException on SendJsonAsync");
        // CloseAsync after Dispose completes cleanly without throwing.
        await disp.CloseAsync();
        Check(!disp.IsConnected && disp.ConnectedUri == null,
            "W19 P1-6: CloseAsync after Dispose completes cleanly");

        // Concurrent Dispose calls never throw.
        var raceClient = new ArcaneRealtimeClient();
        Task[] disposers = Enumerable.Range(0, 8).Select(_ => Task.Run(() => raceClient.Dispose())).ToArray();
        Task.WaitAll(disposers);
        Check(!raceClient.IsConnected,
            "W19 P1-6: concurrent Dispose calls are safe and idempotent");
    }

    // =========================================================================
    // 10. P1-8: H7TwoLaneP2pService & M1U3ReasoningAndRouterService maxBytes+1
    // =========================================================================

    static async Task CheckW19H7AndM1U3BoundedReads()
    {
        string tmpFile = Path.Combine(Path.GetTempPath(), "arcane_w19_h7_" + Guid.NewGuid().ToString("N") + ".txt");
        try {
            File.WriteAllText(tmpFile, "hello arcane", new UTF8Encoding(false));
            string full = H7TwoLaneP2pService.ReadTextBomAware(tmpFile, int.MaxValue);
            Check(full == "hello arcane",
                "W19 P1-8: H7 ReadTextBomAware(int.MaxValue) reads file cleanly without int overflow");

            bool rejectedOverCap = false;
            try { H7TwoLaneP2pService.ReadTextBomAware(tmpFile, 4); }
            catch (H7ProtocolException) { rejectedOverCap = true; }
            Check(rejectedOverCap,
                "W19 P1-8: H7 ReadTextBomAware rejects file exceeding maxBytes cap");
        } finally {
            try { File.Delete(tmpFile); } catch { }
        }

        // Invoke private static AjaxRouterHarness.ReadBoundedBytesAsync directly for int.MaxValue and small cap.
        MethodInfo readBounded = typeof(AjaxRouterHarness).GetMethod(
            "ReadBoundedBytesAsync",
            BindingFlags.NonPublic | BindingFlags.Static);
        Check(readBounded != null, "W19 P1-8: located M1U3 ReadBoundedBytesAsync");
        if (readBounded != null) {
            byte[] payload = Encoding.UTF8.GetBytes("router-ok");
            using (var content = new ByteArrayContent(payload)) {
                var task = (Task<byte[]>)readBounded.Invoke(null, new object[] { content, int.MaxValue, CancellationToken.None });
                byte[] got = await task;
                Check(Encoding.UTF8.GetString(got) == "router-ok",
                    "W19 P1-8: M1U3 ReadBoundedBytesAsync(int.MaxValue) reads cleanly without overflow");
            }
            using (var content = new ByteArrayContent(payload)) {
                var task = (Task<byte[]>)readBounded.Invoke(null, new object[] { content, 4, CancellationToken.None });
                bool threwCap = false;
                try { await task; }
                catch (InvalidOperationException ex) { threwCap = ex.Message.Contains("byte cap"); }
                Check(threwCap,
                    "W19 P1-8: M1U3 ReadBoundedBytesAsync enforces small maxBytes cap");
            }
            using (var content = new ByteArrayContent(Array.Empty<byte>())) {
                var task = (Task<byte[]>)readBounded.Invoke(null, new object[] { content, 0, CancellationToken.None });
                byte[] got = await task;
                Check(got.Length == 0,
                    "W19 P1-8: M1U3 ReadBoundedBytesAsync(0) permits empty body without crash");
            }
        }
    }

    // =========================================================================
    // 11. Astra Bonus Cloud Swarm F Hardening Findings
    // =========================================================================

    static void CheckW19AstraBonusFindings()
    {
        // Astra-1: DoctorGpuSummary.Busy is nullable bool? with BusyStatus ("unknown" | "busy" | "free")
        var docSvc = new DoctorProbeService();
        string docJson = Json.Write(new {
            schema_version = 2,
            os = "windows",
            checks_v2 = Array.Empty<object>(),
            gpus = new object[] {
                new { index = 0, name = "UnknownBusy" },
                new { index = 1, name = "NullBusy", busy = (object)null },
                new { index = 2, name = "TrueBusy", busy = true },
                new { index = 3, name = "FalseBusy", busy = false }
            }
        });
        DoctorReportV2 rep = docSvc.ParseDoctorJsonV2(docJson);
        Check(rep.Gpus.Length == 4 &&
              !rep.Gpus[0].Busy.HasValue && rep.Gpus[0].BusyStatus == "unknown" &&
              !rep.Gpus[1].Busy.HasValue && rep.Gpus[1].BusyStatus == "unknown" &&
              rep.Gpus[2].Busy == true && rep.Gpus[2].BusyStatus == "busy" &&
              rep.Gpus[3].Busy == false && rep.Gpus[3].BusyStatus == "free",
            "W19 Astra-1: DoctorGpuSummary.Busy preserves null/missing as unknown instead of free");

        // Astra-2: Win32 ERROR_ACCESS_DENIED (5) is classified transient for atomic rename retries
        Win32AtomicRetryDecision d5 = Win32AtomicStatePolicy.ClassifyRenameError(null, 5);
        Check(d5.IsTransient && d5.ShouldRetry && !d5.ShouldFailFast && d5.NormalizedCode == "ERROR_ACCESS_DENIED",
            "W19 Astra-2: Win32 ERROR_ACCESS_DENIED (5) is transient with normalized code");
        Check(Win32AtomicStatePolicy.IsTransientRenameError("EPERM", 5),
            "W19 Astra-2: EPERM paired with Win32 5 is transient");
        Check(!Win32AtomicStatePolicy.IsTransientRenameError("ENOSPC", 5),
            "W19 Astra-2: symbolic ENOSPC still fails fast over Win32 5");

        // Astra-3: 1e308 * 1024 = +Infinity guards in FitCheckerService and W17 calibration
        var fitSvc = new FitCheckerService();
        Check(W19Throws<ArgumentException>(() => fitSvc.EvaluateLocal(new FitCheckRequest { ModelGb = 1e308 })),
            "W19 Astra-3: FitChecker rejects ModelGb=1e308 before *1024 overflow");
        Check(W19Throws<ArgumentException>(() => fitSvc.EvaluateLocal(new FitCheckRequest { VramMb = 1e308 })),
            "W19 Astra-3: FitChecker rejects VramMb=1e308");
        Qwen4RuntimeCalibrationResult w17HugeW = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { WeightsMiB = 1e308, KvMiB = 100.0, Ctx = 4096, Slots = 1 });
        Qwen4RuntimeCalibrationResult w17HugeKv = W17V5CalibrationAndResilienceService.ComputeQwen4RuntimeCalibration(
            new Qwen4CalibrationInput { WeightsMiB = 100.0, KvMiB = 1e308, Ctx = 4096, Slots = 1 });
        Check(!w17HugeW.Valid && w17HugeW.ErrorCode == W17V5CalibrationAndResilienceService.ErrQwen4InvalidInput &&
              !w17HugeKv.Valid && w17HugeKv.ErrorCode == W17V5CalibrationAndResilienceService.ErrQwen4InvalidInput,
            "W19 Astra-3: W17 calibration rejects 1e308 WeightsMiB/KvMiB without +Infinity cast wrap");

        // Astra-5: LocalApi ChatRequest fine reasoning_effort mappings for Qwen3.8 and NemoChonk
        var baseMsgs = new object[] { new { role = "user", content = "hi" } };
        var q38Model = new BrowserModel("Qwen3.8-27B", "qwen35", new Features { Thinking = true });
        var q38Cases = new[] {
            Tuple.Create("minimal", "low"),
            Tuple.Create("low", "low"),
            Tuple.Create("medium", "medium"),
            Tuple.Create("high", "xhigh"),
            Tuple.Create("xhigh", "xhigh"),
            Tuple.Create("max", "xhigh"),
            Tuple.Create("ultra", "xhigh")
        };
        foreach (var tc in q38Cases) {
            var req = new ChatRequest(Json.Read(Json.Write(new { messages = baseMsgs, reasoning_effort = tc.Item1 })), q38Model);
            Check(req.Options.Thinking == "On" && req.Options.ReasoningEffort == tc.Item2,
                "W19 Astra-5: LocalApi maps Qwen3.8 reasoning_effort=" + tc.Item1 + " -> " + tc.Item2);
        }

        var nemoModel = new BrowserModel("Mistral-5-Nano-NemoChonk-95B", "nemochonk", new Features { Thinking = true });
        var nemoCases = new[] {
            Tuple.Create("minimal", "low"),
            Tuple.Create("low", "low"),
            Tuple.Create("medium", "high"),
            Tuple.Create("high", "high"),
            Tuple.Create("xhigh", "max"),
            Tuple.Create("max", "max"),
            Tuple.Create("ultra", "max")
        };
        foreach (var tc in nemoCases) {
            var req = new ChatRequest(Json.Read(Json.Write(new { messages = baseMsgs, reasoning_effort = tc.Item1 })), nemoModel);
            Check(req.Options.Thinking == "On" && req.Options.ReasoningEffort == tc.Item2,
                "W19 Astra-5: LocalApi maps NemoChonk reasoning_effort=" + tc.Item1 + " -> " + tc.Item2);
        }

        // Astra-6: Catalog metadata alignment for minicpm-o-5.5-omni and deepseek-v4.1-flash-1214
        Catalog omni = Catalog.FindById("minicpm-o-5.5-omni");
        Check(omni != null && omni.Arch == "qwen35moe" && omni.MinVramGiB >= 24 && omni.FullVramGiB >= 24,
            "W19 Astra-6: minicpm-o-5.5-omni uses arch=qwen35moe and >=24 GiB VRAM floor");
        Catalog ds = Catalog.FindById("deepseek-v4.1-flash-1214");
        Check(ds != null && ds.RecommendedKv == "f16",
            "W19 Astra-6: deepseek-v4.1-flash-1214 recommends lossless f16 KV");
    }
}
