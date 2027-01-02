using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW13Backend()
    {
        CheckW13Win1Whea17CalmWording();
        CheckW13Win2WddmCommitCalmWording();
        CheckW13Win3PowercfgAdminPromptAndPs51();
        CheckW13Win4ZeroMachineDebugLeaksAndHygiene();
        CheckW13Win5OversightPlainEnglishLabels();
        CheckW13WorkbenchFacadeAndDispose();
    }

    static bool W13Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static string W13WheaEvent(int eventId = 17, long recordId = 100, string systemTime = "2027-01-02T04:15:00.000Z", string severity = "Corrected")
    {
        return "<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\">" +
               "<System>" +
               "<Provider Name=\"Microsoft-Windows-WHEA-Logger\" Guid=\"{c26c4f3c-3f66-4e99-8f8a-39405cfed220}\"/>" +
               "<EventID>" + eventId + "</EventID>" +
               "<TimeCreated SystemTime=\"" + systemTime + "\"/>" +
               "<EventRecordID>" + recordId + "</EventRecordID>" +
               "</System>" +
               "<EventData>" +
               "<Data Name=\"ErrorSeverity\">" + severity + "</Data>" +
               "<Data Name=\"PrimaryBus\">0x2</Data>" +
               "<Data Name=\"PrimaryDevice\">0x0</Data>" +
               "<Data Name=\"PrimaryFunction\">0x0</Data>" +
               "</EventData>" +
               "</Event>";
    }

    static string W13SamplePowercfg(string acHex)
    {
        return "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)\r\n" +
               "  Subgroup GUID: 501a4d13-42af-4429-9fd1-a8218c268e20  (PCI Express)\r\n" +
               "    GUID Alias: SUB_PCIEXPRESS\r\n" +
               "    Power Setting GUID: ee12f906-d277-404b-b6da-e5fa1a576df5  (Link State Power Management)\r\n" +
               "      GUID Alias: ASPM\r\n" +
               "      Current AC Power Setting Index: " + acHex + "\r\n" +
               "      Current DC Power Setting Index: 0x00000002\r\n";
    }

    // =========================================================================
    // Win 1: doctor whea_17 calm plain-English wording
    // =========================================================================

    static void CheckW13Win1Whea17CalmWording()
    {
        var docSvc = new DoctorProbeService();

        var zeroChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 0
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 whea0 = zeroChecks["whea_17_cold_ramp"];
        Check(whea0.Status == "pass", "W13 Win1: whea_17 count=0 preserves machine status 'pass'");
        Check(Equals(whea0.Details["display_status"], "All Clear"), "W13 Win1: whea_17 count=0 display_status is 'All Clear'");
        Check(Equals(whea0.Details["non_fatal"], true), "W13 Win1: whea_17 count=0 marks non_fatal=true");
        Check(whea0.Summary.IndexOf("healthy", StringComparison.OrdinalIgnoreCase) >= 0,
            "W13 Win1: whea_17 count=0 summary reassures user");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(whea0.Summary).Clean,
            "W13 Win1: whea_17 count=0 summary passes hygiene");

        var warnChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 2
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 whea2 = warnChecks["whea_17_cold_ramp"];
        Check(whea2.Status == "warn", "W13 Win1: whea_17 count=2 preserves machine status 'warn'");
        Check(Equals(whea2.Details["display_status"], "Needs Attention (non-fatal)"),
            "W13 Win1: whea_17 count=2 display_status is calm non-fatal");
        Check(whea2.Summary.IndexOf("your PC is safe", StringComparison.OrdinalIgnoreCase) >= 0 &&
              whea2.Summary.Contains("PCIe Link State Power Management") &&
              !whea2.Summary.Contains("FAIL"),
            "W13 Win1: whea_17 count=2 summary uses calm plain-English explanation without raw FAIL");
        Check(whea2.Remediation.Contains("Administrator") && !whea2.Remediation.Contains("&&"),
            "W13 Win1: whea_17 count=2 remediation includes Admin prompt and zero &&");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { whea2.Summary, whea2.Remediation }).Clean,
            "W13 Win1: whea_17 count=2 summary+remediation pass hygiene");

        var highChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 25
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 whea25 = highChecks["whea_17_cold_ramp"];
        Check(whea25.Status == "fail", "W13 Win1: whea_17 count=25 preserves backward-compatible machine status 'fail'");
        Check(Equals(whea25.Details["display_status"], "Action Recommended (non-fatal)"),
            "W13 Win1: whea_17 count=25 display_status is 'Action Recommended (non-fatal)'");
        Check(whea25.Summary.Contains("Action Recommended (non-fatal)") &&
              whea25.Summary.Contains("correctable graphics-card bus retries") &&
              whea25.Summary.IndexOf("your PC is safe", StringComparison.OrdinalIgnoreCase) >= 0 &&
              !whea25.Summary.Contains("FAIL"),
            "W13 Win1: whea_17 count=25 summary avoids harsh FAIL jargon");
        Check(Equals(whea25.Details["non_fatal"], true), "W13 Win1: whea_17 count=25 remains marked non_fatal=true");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { whea25.Summary, whea25.Remediation }).Clean,
            "W13 Win1: whea_17 count=25 summary+remediation pass hygiene");

        var skipChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = false, HasWheaProbe = false
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        Check(skipChecks["whea_17_cold_ramp"].Status == "skip" &&
              Equals(skipChecks["whea_17_cold_ramp"].Details["display_status"], "Not Checked"),
            "W13 Win1: whea_17 skipped sets display_status='Not Checked'");

        // K7 correlator calm wording across cold_ramp_benign, sustained_corrected, unmeasured
        var coldRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            "<Events>" + W13WheaEvent(17, 1, "2027-01-02T04:15:00.100Z") + "</Events>",
            powercfgOutput: W13SamplePowercfg("0x00000002"),
            measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(coldRes.DisplayStatusLabel == "Action Recommended (non-fatal)",
            "W13 Win1: K7 cold-ramp with ASPM=0x2 uses calm DisplayStatusLabel");
        Check(coldRes.PlainEnglishSummary.IndexOf("your PC is safe", StringComparison.OrdinalIgnoreCase) >= 0 &&
              coldRes.BeginnerHint.Contains("PCIe Link State Power Management"),
            "W13 Win1: K7 cold-ramp plain-English summary and hint reassure user");
        Check(coldRes.Findings[0].Message.Contains("Your PC is safe") &&
              !coldRes.Findings[0].Message.Contains("FAIL"),
            "W13 Win1: K7 cold-ramp finding message stays calm");

        var susSb = new StringBuilder("<Events>");
        for (int i = 0; i < 60; i++)
            susSb.Append(W13WheaEvent(17, 500 + i, string.Format("2027-01-02T04:15:{0:D2}.{1:D3}Z", 50 + (i / 6), (i % 6) * 100)));
        susSb.Append("</Events>");
        var susRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            susSb.ToString(), powercfgOutput: W13SamplePowercfg("0x00000002"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(susRes.AerWhea.Classification == "sustained_corrected" &&
              susRes.DisplayStatusLabel == "Needs Attention (non-fatal)" &&
              susRes.PlainEnglishSummary.IndexOf("your PC is safe", StringComparison.OrdinalIgnoreCase) >= 0 &&
              susRes.Findings[0].Severity == "warn",
            "W13 Win1: K7 sustained_corrected preserves warn severity with calm non-fatal copy");

        var unmRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(null, powercfgOutput: W13SamplePowercfg("0x00000000"));
        Check(unmRes.DisplayStatusLabel == "Not Checked" && !unmRes.Measured,
            "W13 Win1: K7 unmeasured WHEA uses DisplayStatusLabel='Not Checked'");
    }

    // =========================================================================
    // Win 2: doctor WDDM commit calm plain-English wording
    // =========================================================================

    static void CheckW13Win2WddmCommitCalmWording()
    {
        var docSvc = new DoctorProbeService();

        var tightChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true,
            CommitLimitMb = 12000, CommitAvailMb = 10000, PhysTotalMb = 16384, VramMb = 12288
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 wddmFail = tightChecks["win11_wddm_commit_budget"];
        Check(wddmFail.Status == "fail", "W13 Win2: tight commit limit preserves backward-compatible status 'fail'");
        Check(Equals(wddmFail.Details["display_status"], "Action Recommended (non-fatal)"),
            "W13 Win2: tight commit limit display_status is calm non-fatal");
        Check(wddmFail.Summary.Contains("Windows memory is tight for big AI models") &&
              wddmFail.Summary.IndexOf("close heavy browser tabs or pick a smaller model", StringComparison.OrdinalIgnoreCase) >= 0 &&
              !wddmFail.Summary.Contains("FAIL") &&
              !wddmFail.Summary.Contains("Dell T2"),
            "W13 Win2: tight commit limit summary gives everyday plain-English advice");
        Check(wddmFail.Remediation.Contains("Close heavy browser tabs or pick a smaller model"),
            "W13 Win2: tight commit limit remediation starts with immediate simple action");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { wddmFail.Summary, wddmFail.Remediation }).Clean,
            "W13 Win2: tight commit limit summary+remediation pass hygiene");

        var warnChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true,
            CommitLimitMb = 32768, CommitAvailMb = 10000, PhysTotalMb = 16384, VramMb = 12288
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 wddmWarn = warnChecks["win11_wddm_commit_budget"];
        Check(wddmWarn.Status == "warn", "W13 Win2: low available commit preserves status 'warn'");
        Check(Equals(wddmWarn.Details["display_status"], "Needs Attention (non-fatal)"),
            "W13 Win2: low available commit display_status is calm non-fatal");
        Check(wddmWarn.Summary.Contains("Windows memory is tight right now for big AI models") &&
              wddmWarn.Summary.Contains("Close heavy browser tabs or pick a smaller model"),
            "W13 Win2: low available commit summary uses friendly language");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { wddmWarn.Summary, wddmWarn.Remediation }).Clean,
            "W13 Win2: low available commit passes hygiene");

        var okChecks = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = true,
            CommitLimitMb = 32768, CommitAvailMb = 24000, PhysTotalMb = 16384, VramMb = 12288
        }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        DoctorCheckV2 wddmOk = okChecks["win11_wddm_commit_budget"];
        Check(wddmOk.Status == "pass" && Equals(wddmOk.Details["display_status"], "All Clear") &&
              wddmOk.Summary.Contains("enough room"),
            "W13 Win2: sufficient commit uses calm 'All Clear' wording");

        var skipNonWin = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = false, HasCommitProbe = false
        }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_wddm_commit_budget"];
        Check(skipNonWin.Status == "skip" && !skipNonWin.Summary.Contains("Dell T2"),
            "W13 Win2: non-Windows skip summary has zero Dell T2 leak");

        var skipNoLimit = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasCommitProbe = false, VramMb = 12288
        }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_wddm_commit_budget"];
        Check(skipNoLimit.Status == "skip" && !skipNoLimit.Summary.Contains("Dell T2"),
            "W13 Win2: unavailable commit limit skip summary has zero Dell T2 leak");

        // Legacy raw WDDM check transformed via FormatAge10To80DoctorCheck
        var legacyItem = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "win11_wddm_commit_budget",
            Status = "fail",
            Summary = "FAIL: Dell T2 OS commit limit 13959 MiB exceeded",
            Remediation = "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0 && powercfg /setactive SCHEME_CURRENT"
        });
        Check(legacyItem.DisplayStatus == "Action Recommended (non-fatal)" &&
              legacyItem.PlainEnglishSummary.Contains("Windows memory is tight for big AI models") &&
              !legacyItem.PlainEnglishSummary.Contains("Dell T2") &&
              !legacyItem.PlainEnglishSummary.Contains("FAIL") &&
              legacyItem.ActionStep.Contains("Administrator") &&
              !legacyItem.ActionStep.Contains("&&"),
            "W13 Win2: FormatAge10To80DoctorCheck calmly translates legacy raw WDDM check and sanitizes action step");
    }

    // =========================================================================
    // Win 3: powercfg ASPM remediation explicitly says Run PowerShell as Administrator
    // =========================================================================

    static void CheckW13Win3PowercfgAdminPromptAndPs51()
    {
        Check(DoctorProbeService.AspmRemediation.Contains("Run PowerShell as Administrator") &&
              DoctorProbeService.AspmRemediation.Contains("Terminal (Admin)") &&
              DoctorProbeService.AspmRemediation.Contains("PowerShell (Admin)") &&
              DoctorProbeService.AspmRemediation.Contains(";") &&
              !DoctorProbeService.AspmRemediation.Contains("&&"),
            "W13 Win3: DoctorProbeService.AspmRemediation requires PowerShell Admin and uses PS 5.1 semicolon");

        var docSvc = new DoctorProbeService();
        foreach (int idx in new[] { 1, 2, 3 }) {
            var chk = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true, HasAspmProbe = true, AspmAcIndex = idx
            }).ToDictionary(c => c.Id, StringComparer.Ordinal)["win11_pcie_aspm_ac"];
            Check(chk.Remediation.Contains("Run PowerShell as Administrator") &&
                  chk.Remediation.Contains("powercfg") &&
                  !chk.Remediation.Contains("&&"),
                "W13 Win3: win11_pcie_aspm_ac index=" + idx + " remediation includes Admin prompt and zero &&");
        }

        // K7 correlator across all branches emitting powercfg
        var cases = new[] {
            K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events>" + W13WheaEvent(17, 1) + "</Events>", W13SamplePowercfg("0x00000002")),
            K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", W13SamplePowercfg("0x00000002")),
            K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events>" + W13WheaEvent(18, 2) + "</Events>", W13SamplePowercfg("0x00000000"))
        };
        var susSb = new StringBuilder("<Events>");
        for (int i = 0; i < 60; i++)
            susSb.Append(W13WheaEvent(17, 900 + i, string.Format("2027-01-02T04:15:{0:D2}.{1:D3}Z", 50 + (i / 6), (i % 6) * 100)));
        susSb.Append("</Events>");
        var susCase = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(susSb.ToString(), W13SamplePowercfg("0x00000002"), measurementEndUtc: "2027-01-02T04:16:00Z");

        foreach (var res in cases.Concat(new[] { susCase })) {
            Check(res.OptionalUserRemediationInstructions.Contains("Run PowerShell as Administrator") &&
                  res.OptionalUserRemediationInstructions.Contains(";") &&
                  !res.OptionalUserRemediationInstructions.Contains("&&"),
                "W13 Win3: OptionalUserRemediationInstructions requires Admin and zero && (" + res.AerWhea.Classification + ")");
            Check(!res.OptionalUserRemediationCommand.Contains("&&") &&
                  res.OptionalUserRemediationCommand.Contains(";"),
                "W13 Win3: OptionalUserRemediationCommand keeps raw PS 5.1 semicolon (" + res.AerWhea.Classification + ")");
            foreach (var f in res.Findings) {
                if (f.Remediation.IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) >= 0) {
                    Check(f.Remediation.Contains("Run PowerShell as Administrator") &&
                          f.Remediation.Contains("PowerShell (Admin)") &&
                          !f.Remediation.Contains("&&"),
                        "W13 Win3: K7 finding " + f.Code + " includes Admin prompt and zero &&");
                }
            }
        }

        // EnsurePowercfgAdminPrompt helper behavior
        string wrapped = K7DoctorAspmAndCanaryService.EnsurePowercfgAdminPrompt(
            "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0 && powercfg /setactive SCHEME_CURRENT");
        Check(wrapped.Contains("Run PowerShell as Administrator") && wrapped.Contains(";") && !wrapped.Contains("&&"),
            "W13 Win3: EnsurePowercfgAdminPrompt prepends Admin guidance and converts && to ;");
        Check(K7DoctorAspmAndCanaryService.EnsurePowercfgAdminPrompt("Close extra browser tabs.") == "Close extra browser tabs.",
            "W13 Win3: EnsurePowercfgAdminPrompt leaves non-powercfg text unchanged");
        Check(K7DoctorAspmAndCanaryService.EnsurePowercfgAdminPrompt(wrapped) == wrapped,
            "W13 Win3: EnsurePowercfgAdminPrompt is idempotent");
        Check(K7DoctorAspmAndCanaryService.EnsurePowercfgAdminPrompt(null) == "",
            "W13 Win3: EnsurePowercfgAdminPrompt handles null safely");

        // EvaluateGuard final pass also guarantees admin prompt + UserFriendlySummary.AdminHint
        var guard = K7DoctorAspmAndCanaryService.EvaluateGuard(new K7DoctorGuardRequest {
            WheaXml = "<Events>" + W13WheaEvent(17, 1) + "</Events>",
            PowercfgOutput = W13SamplePowercfg("0x00000002")
        });
        Check(guard.UserFriendlySummary != null &&
              guard.UserFriendlySummary.AdminHint.Contains("Run PowerShell as Administrator") &&
              guard.UserFriendlySummary.HygienePassed,
            "W13 Win3: EvaluateGuard populates UserFriendlySummary.AdminHint with Admin prompt");
        Check(guard.Findings.All(f =>
                f.Remediation.IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) < 0 ||
                (f.Remediation.Contains("Administrator") && !f.Remediation.Contains("&&"))),
            "W13 Win3: EvaluateGuard guarantees every powercfg finding has Admin prompt and zero &&");
    }

    // =========================================================================
    // Win 4: Zero machine-specific Dell T2 debug text & hygiene validator
    // =========================================================================

    static void CheckW13Win4ZeroMachineDebugLeaksAndHygiene()
    {
        var docSvc = new DoctorProbeService();
        var badInputs = new DoctorProbeInputs {
            IsWindows = true,
            HasNeoProbe = true, NeoVersion = "26.44.40734.8",
            HasDriverProbe = true,
            Drivers = new[] { new DoctorDriverInfo { Desc = "Intel Arc Pro B70", MatchingDeviceId = @"PCI\VEN_8086&DEV_E223", Version = "32.0.101.9261" } },
            HasZeLoaderProbe = true,
            ZeLoaderSystem32 = new DoctorDllInfo { Path = @"C:\Windows\System32\ze_loader.dll", Exists = true, Version = "1.2.3.0", Exports = DoctorProbeService.RequiredL0Exports },
            HasWheaProbe = true, Whea17Count = 12,
            HasAspmProbe = true, AspmAcIndex = 2,
            HasCommitProbe = true, CommitLimitMb = 12000, CommitAvailMb = 8000, PhysTotalMb = 16384, VramMb = 12288,
            Gpus = new[] { new DoctorGpuSummary { Index = 0, Vendor = "0x8086", Name = "Intel Arc Pro B70", IsB70 = true, VramGiB = 12.0 } }
        };
        DoctorCheckV2[] checks = docSvc.EvaluateLocalChecks(badInputs);
        var aspmChk = checks.First(c => c.Id == "win11_pcie_aspm_ac");
        Check(aspmChk.Status == "warn" && aspmChk.Summary.Contains("0x2") &&
              !aspmChk.Summary.Contains("Dell T2") && !aspmChk.Summary.Contains("11,802"),
            "W13 Win4: win11_pcie_aspm_ac retains 0x2 with zero Dell T2 / lab numbers");

        var allStrings = new List<string>();
        foreach (var c in checks) {
            allStrings.Add(c.Summary);
            allStrings.Add(c.Remediation);
        }
        var hygieneAll = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(allStrings);
        Check(hygieneAll.Clean,
            "W13 Win4: all 11 DoctorProbeService checks pass text hygiene (violations=" +
            string.Join(",", hygieneAll.Violations.Select(v => v.Code + ":" + v.MatchedToken)) + ")");

        // FitCheckerService advisory has zero Dell T2 / R6B leak
        var fitRes = new FitCheckerService().EvaluateLocal(new FitCheckRequest {
            Model = "Qwen3.5-9B-Q4_K_M.gguf", Kv = "q8_0", Mode = "lossless", Ctx = 8192, Slots = 1, GpuVramMb = 16384
        }, new WindowsMemoryCommitSnapshot { Measured = true, TotalPhysicalGiB = 16.0, CommitLimitGiB = 64.0, CommitAvailableGiB = 48.0 });
        var qwenAdv = fitRes.Advisories.FirstOrDefault(a => a.Code == "QWEN35_BALANCED_SLOWDOWN");
        Check(qwenAdv != null &&
              K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { qwenAdv.Message, qwenAdv.Remediation }).Clean,
            "W13 Win4: FitCheckerService QWEN35_BALANCED_SLOWDOWN has zero Dell T2 / R6B leak");

        // ValidateUserFacingTextHygiene catches every forbidden leak pattern
        var leak1 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Dell T2 saw 11,802 errors");
        Check(!leak1.Clean && leak1.Violations.Any(v => v.Code == "MACHINE_DEBUG_LEAK"),
            "W13 Win4: hygiene rejects 'Dell T2'");
        var leak2 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Host DESKTOP-ESDVGJS reported warning");
        Check(!leak2.Clean && leak2.Violations.Any(v => v.Code == "MACHINE_DEBUG_LEAK"),
            "W13 Win4: hygiene rejects 'DESKTOP-ESDVGJS'");
        var leak3 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Tested on AI-5090 rig");
        Check(!leak3.Clean && leak3.Violations.Any(v => v.Code == "MACHINE_DEBUG_LEAK"),
            "W13 Win4: hygiene rejects 'AI-5090'");
        var leak4 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Wave W13 / Track W12 R6B note");
        Check(!leak4.Clean && leak4.Violations.Any(v => v.Code == "INTERNAL_DEBUG_JARGON"),
            "W13 Win4: hygiene rejects internal wave/track/round tags");
        var leak5 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Run powercfg /setactive SCHEME_CURRENT");
        Check(!leak5.Clean && leak5.Violations.Any(v => v.Code == "POWERCFG_MISSING_ADMIN_PROMPT"),
            "W13 Win4: hygiene rejects powercfg without Admin prompt");
        var leak6 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Run PowerShell as Administrator: powercfg /a && powercfg /b");
        Check(!leak6.Clean && leak6.Violations.Any(v => v.Code == "POWERCFG_UNSAFE_PS51_CHAIN"),
            "W13 Win4: hygiene rejects powercfg chained with &&");
        var leak7 = K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Status: FAIL");
        Check(!leak7.Clean && leak7.Violations.Any(v => v.Code == "HARSH_RAW_FAIL_LABEL"),
            "W13 Win4: hygiene rejects harsh raw FAIL badge");

        // FormatAge10To80StatusLabel matrix (both nonFatal=true and nonFatal=false)
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("pass", true) == "All Clear", "W13 Win4: status pass -> All Clear");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("ok", false) == "All Clear", "W13 Win4: status ok -> All Clear");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("skip", true) == "Not Checked", "W13 Win4: status skip -> Not Checked");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("not_measured", true) == "Not Checked", "W13 Win4: status not_measured -> Not Checked");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("info", true) == "Good to Know", "W13 Win4: status info -> Good to Know");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("warn", true) == "Needs Attention (non-fatal)", "W13 Win4: status warn nonFatal -> Needs Attention (non-fatal)");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("warn", false) == "Needs Attention", "W13 Win4: status warn fatal -> Needs Attention");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("fail", true) == "Action Recommended (non-fatal)", "W13 Win4: status fail nonFatal -> Action Recommended (non-fatal)");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("fail", false) == "Action Needed", "W13 Win4: status fail fatal -> Action Needed");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("critical", true) == "Action Recommended (non-fatal)", "W13 Win4: status critical nonFatal -> Action Recommended (non-fatal)");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("critical", false) == "Action Needed", "W13 Win4: status critical fatal -> Action Needed");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80StatusLabel("unknown_x", true) == "Not Checked", "W13 Win4: unknown status -> Not Checked");

        // ValidateUserFacingTextHygiene allows normal calm user copy and null/empty
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene((string)null).Clean, "W13 Win4: hygiene allows null");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("").Clean, "W13 Win4: hygiene allows empty");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("If this check fails, try restarting.").Clean, "W13 Win4: hygiene allows lowercase prose 'fails'");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene("Open Terminal (Admin) and run: powercfg /query SCHEME_CURRENT SUB_PCIEXPRESS ASPM").Clean,
            "W13 Win4: hygiene accepts (Admin) powercfg without &&");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene((IEnumerable<string>)null).Clean, "W13 Win4: hygiene batch allows null");

        // Legacy raw whea_17 & win11_pcie_aspm_ac scrub + null check handling
        var legacyWhea = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "whea_17_cold_ramp", Status = "fail", Summary = "FAIL: Dell T2 R6 saw 11,802 WHEA-17"
        });
        Check(legacyWhea.PlainEnglishSummary.IndexOf("your PC is safe", StringComparison.OrdinalIgnoreCase) >= 0 && !legacyWhea.PlainEnglishSummary.Contains("Dell T2"),
            "W13 Win4: legacy whea_17 check gets calm plain-English rewrite");
        var legacyAspm = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "win11_pcie_aspm_ac", Status = "warn", Summary = "Dell T2 R6 ASPM 0x2 FAIL"
        });
        Check(legacyAspm.PlainEnglishSummary.Contains("PCIe Link State Power Management") && !legacyAspm.PlainEnglishSummary.Contains("Dell T2"),
            "W13 Win4: legacy win11_pcie_aspm_ac check gets calm plain-English rewrite");
        var legacyOther = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "custom_check", Status = "warn", Summary = "Dell T2 Wave W13 FAIL notice"
        });
        Check(!legacyOther.PlainEnglishSummary.Contains("Dell T2") &&
              !legacyOther.PlainEnglishSummary.Contains("Wave W13") &&
              !legacyOther.PlainEnglishSummary.Contains("FAIL"),
            "W13 Win4: fallback scrubber removes machine leaks, wave tags, and raw FAIL");
        Check(K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(null).DisplayStatus == "Not Checked",
            "W13 Win4: FormatAge10To80DoctorCheck handles null safely");

        // FormatAge10To80DoctorSummary across full check list + null + JSON serialization
        var nullSum = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary((K7DoctorGuardReport)null);
        Check(nullSum.DisplayStatus == "Not Checked" && nullSum.HygienePassed, "W13 Win4: null report summary is safe");
        var allClearSum = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(new[] {
            new DoctorCheckV2 { Id = "whea_17_cold_ramp", Status = "pass", Summary = "OK" }
        });
        Check(allClearSum.DisplayStatus == "All Clear" && allClearSum.AdminHint == "" && allClearSum.HygienePassed,
            "W13 Win4: all-pass checks emit All Clear with empty AdminHint");
        var summary = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(checks);
        Check(summary.HygienePassed &&
              summary.DisplayStatus == "Action Recommended (non-fatal)" &&
              summary.AdminHint.Contains("Run PowerShell as Administrator") &&
              summary.Checks.Length == checks.Length,
            "W13 Win4: FormatAge10To80DoctorSummary aggregates non-fatal checks cleanly with HygienePassed=true");
        string summaryJson = K7DoctorAspmAndCanaryService.SerializeAsciiJson(summary.ToPublicJsonObject());
        Check(W9Compat.IsAllAscii(summaryJson) &&
              K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(summaryJson).Clean,
            "W13 Win4: summary JSON is pure ASCII and passes hygiene");
    }

    // =========================================================================
    // Win 5: /ui Oversight plain-English labels (backward-compatible JSON)
    // =========================================================================

    static void CheckW13Win5OversightPlainEnglishLabels()
    {
        // Idle / unmeasured state
        var idleView = U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest {
            ActiveModel = "Ajax-9B", QualityPill = "Balanced", KvDtype = "q8_0"
        });
        Check(idleView.OverallBadge == "Checking..." &&
              idleView.SlotsLabel == "Active chats: Not measured" &&
              idleView.MemoryLabel == "Memory: Not measured" &&
              idleView.MemoryReuseLabel == "Memory reuse: Not measured" &&
              idleView.SpeedLabel == "Speed: Not measured" &&
              idleView.HealthLabel == "Hardware health: Not checked yet" &&
              idleView.PcMemoryLabel == "PC memory: Not measured" &&
              idleView.SharingLabel == "Device sharing: Off",
            "W13 Win5: unmeasured oversight renders calm 'Not measured' / 'Not checked yet' copy");

        // Busy fast healthy state (76.9 tok/s -> 57.7 words/sec!)
        var busySnap = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest {
            ActiveModel = "Qwen3.8-27B", QualityPill = "Lossless", KvDtype = "fp16",
            ActiveSlots = 1, MaxSlots = 4,
            ContextUsedTokens = 5374, ContextMaxTokens = 6553,
            KvHitPct = 74.5, TokS = 76.9, FaultDelta = 0,
            CommitMiB = 10000, CommitLimitMiB = 32768,
            P2pEnabled = true, P2pPaused = false, P2pPeerCount = 2, P2pActiveJobs = 1
        });
        // Machine JSON fields remain 100% intact!
        var tp = (Dictionary<string, object>)busySnap["throughput"];
        Check(Equals(busySnap["fault_status"], "OK") && Equals(busySnap["fault_delta"], 0) &&
              Equals(tp["active_slots"], 1L) && Equals(tp["max_slots"], 4L) &&
              Equals(tp["tok_s"], 76.9) && Equals(tp["words_per_sec_approx"], 57.7),
            "W13 Win5: BuildOversightSnapshot preserves all machine-readable JSON fields");
        Check(busySnap.ContainsKey("plain_english"),
            "W13 Win5: BuildOversightSnapshot embeds plain_english card object");

        var busyView = U2TelemetrySse.FormatOversightPlainEnglish(busySnap);
        Check(busyView.OverallBadge == "All clear", "W13 Win5: busy healthy badge is 'All clear'");
        Check(busyView.SlotsLabel == "1 of 4 chats active", "W13 Win5: renders '1 of 4 chats active'");
        Check(busyView.MemoryLabel == "Memory 82% used", "W13 Win5: renders 'Memory 82% used'");
        Check(busyView.MemoryReuseLabel == "Memory reuse: 74.5% cached", "W13 Win5: renders friendly memory reuse label");
        Check(busyView.SpeedLabel == "Speed: 57.7 words/sec (fast)", "W13 Win5: renders 'Speed: 57.7 words/sec (fast)'");
        Check(busyView.SpeedDetail == "~76.9 tokens/sec", "W13 Win5: keeps tokens/sec as optional detail");
        Check(busyView.HealthLabel == "Hardware health: All clear", "W13 Win5: renders 'Hardware health: All clear'");
        Check(busyView.PcMemoryLabel.StartsWith("PC memory: Plenty of room", StringComparison.Ordinal),
            "W13 Win5: renders calm PC memory plenty-of-room label");
        Check(busyView.SharingLabel == "Device sharing: Active (2 connected, 1 busy)",
            "W13 Win5: renders friendly device sharing label");

        // Zero active chats + idle speed + paused P2P + tight memory + non-fatal health attention
        var tightView = U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest {
            ActiveModel = "Qwen3.8-27B", QualityPill = "Balanced", KvDtype = "q8_0",
            ActiveSlots = 0, MaxSlots = 4,
            ContextUsedTokens = 900, ContextMaxTokens = 1000,
            TokS = 0.0, FaultDelta = 3,
            CommitMiB = 14000, CommitLimitMiB = 16000,
            P2pEnabled = true, P2pPaused = true, P2pPauseReason = "sk-shouldredact1234567890"
        });
        Check(tightView.SlotsLabel == "No chats active (4 available)", "W13 Win5: 0/4 slots reads clearly");
        Check(tightView.MemoryLabel == "Memory 90% used (getting full)", "W13 Win5: >=85% flags getting full");
        Check(tightView.SpeedLabel == "Speed: Idle", "W13 Win5: 0 tok/s reads 'Speed: Idle'");
        Check(tightView.HealthLabel == "Hardware health: Needs attention (3 correctable notice(s), non-fatal)",
            "W13 Win5: fault_delta>0 stays calm non-fatal");
        Check(tightView.PcMemoryLabel.StartsWith("PC memory: Getting tight (88% used)", StringComparison.Ordinal),
            "W13 Win5: 88% commit reads getting tight");
        Check(tightView.SharingLabel.Contains("Device sharing: Paused") &&
              !tightView.SharingLabel.Contains("sk-shouldredact1234567890"),
            "W13 Win5: paused P2P redacts secrets");
        Check(tightView.OverallBadge == "Action Recommended (non-fatal)",
            "W13 Win5: non-fatal fault shifts overall badge calmly");

        // Very tight PC memory (>=95%) + VRAM fallback when context_fullness_pct missing
        var veryTightView = U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest {
            ActiveModel = "BigModel", QualityPill = "Balanced", KvDtype = "q8_0",
            TokS = 18.0, FaultDelta = 0,
            Gpus = new[] { new U2OversightGpuInput { Index = 0, VramUsedMiB = 15680, VramTotalMiB = 16000 } },
            PredictedCommitMiB = 16500, CommitLimitMiB = 16000
        });
        Check(veryTightView.MemoryLabel == "Memory 98% used (nearly full)",
            "W13 Win5: falls back to GPU VRAM% and marks >=95% nearly full");
        Check(veryTightView.PcMemoryLabel.Contains("Very tight for big AI models"),
            "W13 Win5: predicted > limit marks PC memory very tight");
        Check(veryTightView.SpeedLabel.Contains("(smooth)"),
            "W13 Win5: 18 tok/s labeled smooth");
        Check(veryTightView.OverallBadge == "Good (memory getting tight)",
            "W13 Win5: tight memory with fault_delta=0 uses calm memory-tight badge");

        // Brisk & relaxed speed tiers + singular chat labels + null snapshot safety
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest { TokS = 6.0 }).SpeedLabel.Contains("(relaxed)"),
            "W13 Win5: 6 tok/s labeled relaxed");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest { TokS = 32.0 }).SpeedLabel.Contains("(brisk)"),
            "W13 Win5: 32 tok/s labeled brisk");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest { ActiveSlots = 1 }).SlotsLabel == "1 chat active",
            "W13 Win5: singular 1 active chat without max_slots");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest { ActiveSlots = 3 }).SlotsLabel == "3 chats active",
            "W13 Win5: plural 3 active chats without max_slots");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new U2OversightSnapshotRequest { ActiveSlots = 0 }).SlotsLabel == "No chats active",
            "W13 Win5: 0 active chats without max_slots");
        Check(U2TelemetrySse.FormatOversightPlainEnglish((IDictionary<string, object>)null).OverallBadge == "Checking...",
            "W13 Win5: null snapshot formats safely as Checking...");
        Check(busyView.Cards.Count == 8 && busyView.ToPublicJsonObject().ContainsKey("cards"),
            "W13 Win5: plain_english view exposes all 8 cards in dictionary and JSON");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new Dictionary<string, object>(StringComparer.Ordinal) {
            ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["words_per_sec_approx"] = 0.0 }
        }).SpeedLabel == "Speed: Idle", "W13 Win5: words_per_sec_approx=0 without tok_s reads Idle");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new Dictionary<string, object>(StringComparer.Ordinal) {
            ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["words_per_sec_approx"] = 5.0 }
        }).SpeedLabel.Contains("(relaxed)"), "W13 Win5: words_per_sec_approx=5 without tok_s reads relaxed");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new Dictionary<string, object>(StringComparer.Ordinal) {
            ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["words_per_sec_approx"] = 12.0 }
        }).SpeedLabel.Contains("(smooth)"), "W13 Win5: words_per_sec_approx=12 without tok_s reads smooth");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new Dictionary<string, object>(StringComparer.Ordinal) {
            ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["words_per_sec_approx"] = 24.0 }
        }).SpeedLabel.Contains("(brisk)"), "W13 Win5: words_per_sec_approx=24 without tok_s reads brisk");
        Check(U2TelemetrySse.FormatOversightPlainEnglish(new Dictionary<string, object>(StringComparer.Ordinal) {
            ["throughput"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["words_per_sec_approx"] = 57.7 }
        }).SpeedLabel == "Speed: 57.7 words/sec (fast)", "W13 Win5: words_per_sec_approx=57.7 without tok_s reads fast");

        // Verify zero raw jargon keys leak into rendered cards and JSON passes hygiene & ASCII check
        var allCardText = busyView.Cards.Values.Concat(tightView.Cards.Values).Concat(veryTightView.Cards.Values).ToArray();
        Check(allCardText.All(t =>
                !t.Contains("active_slots=") && !t.Contains("kv_pct=") && !t.Contains("tok_s=") && !t.Contains("whea17=")),
            "W13 Win5: zero raw counter jargon leaks into plain-English cards");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(allCardText).Clean,
            "W13 Win5: all plain-English oversight cards pass text hygiene");
        Check(W9Compat.IsAllAscii(W9Compat.DumpsAsciiJson(busySnap)),
            "W13 Win5: oversight snapshot with plain_english serializes to pure ASCII JSON");

        // Backward compatibility: legacy snapshot WITHOUT plain_english still passes ValidateOversightSnapshot
        var legacySnap = new Dictionary<string, object>(busySnap, StringComparer.Ordinal);
        legacySnap.Remove("plain_english");
        U2TelemetrySse.ValidateOversightSnapshot(legacySnap);
        Check(true, "W13 Win5: legacy snapshot without plain_english remains valid");

        // Chat-creep guard also covers plain_english section
        var creepSnap = U2TelemetrySse.BuildOversightSnapshot(new U2OversightSnapshotRequest { ActiveModel = "M", FaultDelta = 0 });
        ((Dictionary<string, object>)creepSnap["plain_english"])["messages"] = "bad";
        Check(W9Catch<TelemetryErrorException>(() => U2TelemetrySse.ValidateOversightSnapshot(creepSnap))?.Code == "UI_BOUNDARY_CHAT_CREEP",
            "W13 Win5: UI boundary guard rejects chat-creep key inside plain_english");
    }

    // =========================================================================
    // Facade integration & Dispose safety
    // =========================================================================

    static void CheckW13WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane-w13-facade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            var svc = new ArcaneWorkbenchServices(tmp);
            var checks = new DoctorProbeService().EvaluateLocalChecks(new DoctorProbeInputs {
                IsWindows = true, HasWheaProbe = true, Whea17Count = 4,
                HasAspmProbe = true, AspmAcIndex = 2,
                HasCommitProbe = true, CommitLimitMb = 12000, CommitAvailMb = 8000, PhysTotalMb = 16384, VramMb = 12288
            });

            var sum = svc.FormatAge10To80DoctorSummary(checks);
            Check(sum.HygienePassed && sum.AdminHint.Contains("Run PowerShell as Administrator"),
                "W13 facade: FormatAge10To80DoctorSummary(checks) returns clean summary");

            var guard = svc.EvaluateK7DoctorGuard(new K7DoctorGuardRequest {
                WheaXml = "<Events>" + W13WheaEvent(17, 1) + "</Events>",
                PowercfgOutput = W13SamplePowercfg("0x00000002")
            });
            Check(guard.UserFriendlySummary != null && guard.UserFriendlySummary.HygienePassed,
                "W13 facade: EvaluateK7DoctorGuard attaches UserFriendlySummary");
            Check(svc.FormatAge10To80DoctorSummary(guard).DisplayStatus == "Action Recommended (non-fatal)",
                "W13 facade: FormatAge10To80DoctorSummary(report) matches calm label");

            Check(svc.ValidateUserFacingTextHygiene("All clear").Clean &&
                  !svc.ValidateUserFacingTextHygiene("Dell T2 debug").Clean,
                "W13 facade: ValidateUserFacingTextHygiene enforces hygiene");
            Check(!svc.ValidateUserFacingTextHygiene(new[] { "ok", "AI-5090" }).Clean,
                "W13 facade: ValidateUserFacingTextHygiene(batch) detects leaks");

            var view = svc.FormatOversightPlainEnglish(new U2OversightSnapshotRequest {
                ActiveSlots = 1, MaxSlots = 4, TokS = 76.9, FaultDelta = 0
            });
            Check(view.SlotsLabel == "1 of 4 chats active" && view.SpeedLabel == "Speed: 57.7 words/sec (fast)",
                "W13 facade: FormatOversightPlainEnglish(request) returns friendly labels");

            var snap = svc.BuildOversightSnapshot(new U2OversightSnapshotRequest {
                ActiveSlots = 2, MaxSlots = 4, FaultDelta = 0
            });
            Check(svc.FormatOversightPlainEnglish(snap).SlotsLabel == "2 of 4 chats active",
                "W13 facade: FormatOversightPlainEnglish(snapshot) returns friendly labels");

            svc.Dispose();
            Check(W13Throws<ObjectDisposedException>(() => svc.FormatAge10To80DoctorSummary(checks)),
                "W13 facade: FormatAge10To80DoctorSummary(checks) throws after Dispose");
            Check(W13Throws<ObjectDisposedException>(() => svc.FormatAge10To80DoctorSummary(guard)),
                "W13 facade: FormatAge10To80DoctorSummary(report) throws after Dispose");
            Check(W13Throws<ObjectDisposedException>(() => svc.ValidateUserFacingTextHygiene("x")),
                "W13 facade: ValidateUserFacingTextHygiene throws after Dispose");
            Check(W13Throws<ObjectDisposedException>(() => svc.ValidateUserFacingTextHygiene(new[] { "x" })),
                "W13 facade: ValidateUserFacingTextHygiene(batch) throws after Dispose");
            Check(W13Throws<ObjectDisposedException>(() => svc.FormatOversightPlainEnglish(new U2OversightSnapshotRequest())),
                "W13 facade: FormatOversightPlainEnglish(request) throws after Dispose");
            Check(W13Throws<ObjectDisposedException>(() => svc.FormatOversightPlainEnglish(snap)),
                "W13 facade: FormatOversightPlainEnglish(snapshot) throws after Dispose");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
