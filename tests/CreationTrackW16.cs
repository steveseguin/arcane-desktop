using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW16Backend()
    {
        CheckW16R14tCtxValidation();
        CheckW16R14rWhea17ActiveBurstWording();
        CheckW16R14noAjax9bOcrGeometry();
        CheckW16R14qPrefixCacheTemperature();
        CheckW16Issue936K3StressGateDrain();
        CheckW16Issue937M8MonotonicRing();
        CheckW16Wave15CalibrationAndPle();
        CheckW16WorkbenchFacadeAndDispose();
    }

    static bool W16Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static bool W16NoParserJargon(string text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        return text.IndexOf("FormatException", StringComparison.OrdinalIgnoreCase) < 0 &&
               text.IndexOf("OverflowException", StringComparison.OrdinalIgnoreCase) < 0 &&
               text.IndexOf("Int32", StringComparison.OrdinalIgnoreCase) < 0 &&
               text.IndexOf("uint32_t", StringComparison.OrdinalIgnoreCase) < 0 &&
               text.IndexOf("regex", StringComparison.OrdinalIgnoreCase) < 0;
    }

    static string W16WheaEvent(int eventId, long recordId, string systemTime, string severity = null)
    {
        string effSev = severity ?? (eventId == 17 ? "Corrected" : "Fatal");
        return "<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\">" +
               "<System>" +
               "<Provider Name=\"Microsoft-Windows-WHEA-Logger\" />" +
               "<EventID>" + eventId + "</EventID>" +
               "<TimeCreated SystemTime=\"" + systemTime + "\" />" +
               "<EventRecordID>" + recordId + "</EventRecordID>" +
               "</System>" +
               "<EventData>" +
               "<Data Name=\"ErrorSource\">PCI Express Root Port</Data>" +
               "<Data Name=\"Severity\">" + effSev + "</Data>" +
               "<Data Name=\"Bus\">2</Data><Data Name=\"Device\">0</Data><Data Name=\"Function\">0</Data>" +
               "</EventData></Event>";
    }

    static string W16SamplePowercfg(string acHex)
    {
        return "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)\r\n" +
               "  Subgroup GUID: 501a4d13-42af-4429-9fd1-a8218c268e20  (PCI Express)\r\n" +
               "    Power Setting GUID: ee12f906-d277-404b-b6da-e5fa1a576df5  (Link State Power Management)\r\n" +
               "      Current AC Power Setting Index: " + acHex + "\r\n" +
               "      Current DC Power Setting Index: 0x00000002\r\n";
    }

    // =========================================================================
    // 1. R14T --ctx validation guard
    // =========================================================================

    static void CheckW16R14tCtxValidation()
    {
        // Valid fixed values
        string[] validFixed = { "1", "2", "512", "4096", "32768", "131072", "2097152", "004096" };
        int[] expectedFixed = { 1, 2, 512, 4096, 32768, 131072, 2097152, 4096 };
        for (int i = 0; i < validFixed.Length; i++) {
            CtxValidationResult r = W16ParityAndGuardsService.ValidateCtxArg(validFixed[i]);
            Check(r.Valid && !r.IsAuto && r.Mode == "fixed" && r.Tokens == expectedFixed[i],
                "W16 R14T: accepts valid --ctx '" + validFixed[i] + "' -> " + expectedFixed[i]);
            Check(r.ErrorCode == null && r.ErrorMessage == null,
                "W16 R14T: valid --ctx '" + validFixed[i] + "' clears error fields");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.Summary).Clean,
                "W16 R14T: valid --ctx '" + validFixed[i] + "' summary passes hygiene");
        }

        // auto mode handling
        CtxValidationResult autoOk = W16ParityAndGuardsService.ValidateCtxArg("auto", allowAuto: true);
        Check(autoOk.Valid && autoOk.IsAuto && autoOk.Mode == "auto" && !autoOk.Tokens.HasValue,
            "W16 R14T: 'auto' valid as distinct mode when allowAuto=true");
        Check(W16ParityAndGuardsService.ValidateCtxArg("AUTO", allowAuto: true).IsAuto,
            "W16 R14T: 'AUTO' valid case-insensitively when allowAuto=true");
        Check(W16ParityAndGuardsService.ValidateCtxArg("Auto", allowAuto: true).Valid,
            "W16 R14T: 'Auto' valid case-insensitively when allowAuto=true");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(autoOk.Summary).Clean,
            "W16 R14T: 'auto' summary passes hygiene");

        CtxValidationResult autoNo = W16ParityAndGuardsService.ValidateCtxArg("auto", allowAuto: false);
        Check(!autoNo.Valid && !autoNo.IsAuto && autoNo.Mode == "invalid" && autoNo.ErrorCode == W16ParityAndGuardsService.ErrCtxAutoNotAllowed,
            "W16 R14T: 'auto' rejected when allowAuto=false");
        Check(W16NoParserJargon(autoNo.ErrorMessage) && K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(autoNo.ErrorMessage).Clean,
            "W16 R14T: 'auto' disallowed message is calm and jargon-free");

        // Empty and whitespace rejections
        string[] empties = { null, "", " ", "   ", "\t", "\r\n" };
        for (int i = 0; i < empties.Length; i++) {
            CtxValidationResult r = W16ParityAndGuardsService.ValidateCtxArg(empties[i], allowAuto: true);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrCtxEmpty && W16NoParserJargon(r.ErrorMessage),
                "W16 R14T: rejects empty/whitespace input idx=" + i);
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                "W16 R14T: empty/whitespace error passes hygiene idx=" + i);
        }

        // Non-positive rejections
        string[] nonPos = { "0", "0000", "-1", "-4096" };
        for (int i = 0; i < nonPos.Length; i++) {
            CtxValidationResult r = W16ParityAndGuardsService.ValidateCtxArg(nonPos[i]);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrCtxNotPositive && W16NoParserJargon(r.ErrorMessage),
                "W16 R14T: rejects non-positive '" + nonPos[i] + "'");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                "W16 R14T: non-positive error passes hygiene '" + nonPos[i] + "'");
        }

        // Non-integer rejections
        string[] nonInt = { "abc", "4096.5", "4096.0", "4,096", "+4096", "1e4", "0x1000", "4096k", " 4096", "4096 ", "\u0664\u0660\u0669\u0666" };
        for (int i = 0; i < nonInt.Length; i++) {
            CtxValidationResult r = W16ParityAndGuardsService.ValidateCtxArg(nonInt[i], allowAuto: true);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrCtxNotInteger && W16NoParserJargon(r.ErrorMessage),
                "W16 R14T: rejects non-integer idx=" + i);
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                "W16 R14T: non-integer error passes hygiene idx=" + i);
        }
        Check(W16ParityAndGuardsService.ValidateCtxArg("4096.5").ErrorMessage.Contains("without decimals"),
            "W16 R14T: decimal rejection mentions whole number without decimals");

        // Out-of-range rejections (no OverflowException)
        string[] tooBig = { "2097153", "4194304", "999999999999", "99999999999999999999999999" };
        for (int i = 0; i < tooBig.Length; i++) {
            CtxValidationResult r = W16ParityAndGuardsService.ValidateCtxArg(tooBig[i]);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrCtxOutOfRange && W16NoParserJargon(r.ErrorMessage),
                "W16 R14T: rejects out-of-range '" + tooBig[i] + "' without throwing");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                "W16 R14T: out-of-range error passes hygiene '" + tooBig[i] + "'");
        }

        // ValidateCtxTokens overloads
        Check(W16ParityAndGuardsService.ValidateCtxTokens(1).Valid, "W16 R14T: ValidateCtxTokens(1) valid");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(8192).Tokens == 8192, "W16 R14T: ValidateCtxTokens(8192) exact");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(2097152).Valid, "W16 R14T: ValidateCtxTokens(2097152) valid");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(null).ErrorCode == W16ParityAndGuardsService.ErrCtxEmpty,
            "W16 R14T: ValidateCtxTokens(null) returns CTX_EMPTY");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(0).ErrorCode == W16ParityAndGuardsService.ErrCtxNotPositive,
            "W16 R14T: ValidateCtxTokens(0) returns CTX_NOT_POSITIVE");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(-1).ErrorCode == W16ParityAndGuardsService.ErrCtxNotPositive,
            "W16 R14T: ValidateCtxTokens(-1) returns CTX_NOT_POSITIVE");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(int.MinValue).ErrorCode == W16ParityAndGuardsService.ErrCtxNotPositive,
            "W16 R14T: ValidateCtxTokens(int.MinValue) returns CTX_NOT_POSITIVE");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(2097153).ErrorCode == W16ParityAndGuardsService.ErrCtxOutOfRange,
            "W16 R14T: ValidateCtxTokens(2097153) returns CTX_OUT_OF_RANGE");
        Check(W16ParityAndGuardsService.ValidateCtxTokens(int.MaxValue).ErrorCode == W16ParityAndGuardsService.ErrCtxOutOfRange,
            "W16 R14T: ValidateCtxTokens(int.MaxValue) returns CTX_OUT_OF_RANGE");

        var ctxJson = (IDictionary<string, object>)autoOk.ToPublicJsonObject();
        Check(Equals(ctxJson["valid"], true) && Equals(ctxJson["is_auto"], true) &&
              Equals(ctxJson["mode"], "auto") && Equals(ctxJson["max_tokens"], 2097152),
              "W16 R14T: ToPublicJsonObject exposes valid/is_auto/mode/max_tokens");
    }

    // =========================================================================
    // 2. R14R active PCIe notice burst calm wording parity
    // =========================================================================

    static void CheckW16R14rWhea17ActiveBurstWording()
    {
        var docSvc = new DoctorProbeService();

        // High active burst (12,451 total, 12,451 in last 1h)
        DoctorCheckV2 burst12k = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 12451, Whea17Recent1hCount = 12451
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(burst12k.Status == "fail", "W16 R14R: 12,451 burst preserves machine Status 'fail'");
        Check(Equals(burst12k.Details["display_status"], "Action Recommended (non-fatal)"),
            "W16 R14R: 12,451 burst display_status is calm non-fatal");
        Check(Equals(burst12k.Details["non_fatal"], true), "W16 R14R: 12,451 burst keeps non_fatal=true");
        Check(Equals(burst12k.Details["active_burst"], true), "W16 R14R: 12,451 burst sets active_burst=true");
        Check(Equals(burst12k.Details["recent_1h_count"], 12451), "W16 R14R: 12,451 burst records recent_1h_count");
        Check(burst12k.Summary.Contains("12,451"), "W16 R14R: 12,451 burst formats count with thousands separator");
        Check(burst12k.Summary.Contains("auto-corrected") && burst12k.Summary.Contains("did not crash"),
            "W16 R14R: 12,451 burst reassures user PC did not crash and retries are auto-corrected");
        Check(burst12k.Summary.Contains("paused until fixed"),
            "W16 R14R: 12,451 burst advises pausing heavy sustained GPU runs until fixed");
        Check(burst12k.Summary.Contains("Event ID 17") && burst12k.Summary.Contains("Event ID 18/19/47"),
            "W16 R14R: 12,451 burst distinguishes Event ID 17 from uncorrectable/fatal Event ID 18/19/47");
        Check(burst12k.Remediation.Contains("Run PowerShell as Administrator") &&
              burst12k.Remediation.Contains("seating") &&
              burst12k.Remediation.Contains("power cables") &&
              !burst12k.Remediation.Contains("&&"),
              "W16 R14R: 12,451 burst remediation gives PS Admin powercfg + seating/cables without &&");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { burst12k.Summary, burst12k.Remediation, (string)burst12k.Details["plain_english_summary"] }).Clean,
            "W16 R14R: 12,451 burst text passes ValidateUserFacingTextHygiene");

        // Exact boundary recent_1h_count == 5 vs 4 vs 0
        DoctorCheckV2 burst5 = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 12451, Whea17Recent1hCount = 5
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(burst5.Details["active_burst"], true), "W16 R14R: recent_1h_count=5 triggers active_burst");

        DoctorCheckV2 hist4 = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 12451, Whea17Recent1hCount = 4
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(hist4.Details["active_burst"], false) && hist4.Summary.Contains("12,451"),
            "W16 R14R: recent_1h_count=4 is below active_burst threshold and formats 12,451");

        DoctorCheckV2 hist0 = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 12451, Whea17Recent1hCount = 0
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(hist0.Details["active_burst"], false) && Equals(hist0.Details["recent_1h_count"], 0) && hist0.Status == "fail",
            "W16 R14R: historical 12,451 with recent_1h=0 is not marked active_burst");

        DoctorCheckV2 lowTotalHighRecent = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 2, Whea17Recent1hCount = 7
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(lowTotalHighRecent.Details["active_burst"], true) && lowTotalHighRecent.Status == "fail",
            "W16 R14R: recent_1h_count=7 activates burst wording even when count=2");

        DoctorCheckV2 count4NoRecent = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 4
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(count4NoRecent.Details["active_burst"], false), "W16 R14R: count=4 without recent_1h is not active_burst");

        DoctorCheckV2 count5NoRecent = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 5
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(Equals(count5NoRecent.Details["active_burst"], true), "W16 R14R: count=5 without recent_1h triggers active_burst");

        DoctorCheckV2 count0 = docSvc.EvaluateLocalChecks(new DoctorProbeInputs {
            IsWindows = true, HasWheaProbe = true, Whea17Count = 0, Whea17Recent1hCount = 0
        }).Single(c => c.Id == "whea_17_cold_ramp");
        Check(count0.Status == "pass" && Equals(count0.Details["active_burst"], false),
            "W16 R14R: count=0 stays pass with active_burst=false");

        // FormatAge10To80DoctorCheck fallback respects active_burst flag
        var fallbackBurst = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "whea_17_cold_ramp",
            Status = "fail",
            Summary = "",
            Details = new Dictionary<string, object> { ["active_burst"] = true, ["non_fatal"] = true }
        });
        Check(fallbackBurst.PlainEnglishSummary == K7DoctorAspmAndCanaryService.Whea17ActiveBurstCalmExplanation,
            "W16 R14R: FormatAge10To80DoctorCheck fallback picks active-burst calm copy");

        var fallbackCalm = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorCheck(new DoctorCheckV2 {
            Id = "whea_17_cold_ramp",
            Status = "warn",
            Summary = "",
            Details = new Dictionary<string, object> { ["active_burst"] = false, ["non_fatal"] = true }
        });
        Check(fallbackCalm.PlainEnglishSummary == K7DoctorAspmAndCanaryService.Whea17CalmExplanation,
            "W16 R14R: FormatAge10To80DoctorCheck fallback picks standard calm copy when not active_burst");

        // K7 correlator checks
        Check(!K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(0), "W16 R14R: IsWhea17ActiveBurst(0) false");
        Check(!K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(4), "W16 R14R: IsWhea17ActiveBurst(4) false");
        Check(K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(5), "W16 R14R: IsWhea17ActiveBurst(5) true");
        Check(K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(12451), "W16 R14R: IsWhea17ActiveBurst(12451) true");

        var susSb = new StringBuilder("<Events>");
        for (int i = 0; i < 60; i++)
            susSb.Append(W16WheaEvent(17, 1000 + i, string.Format("2027-01-02T04:15:{0:D2}.{1:D3}Z", 50 + (i / 6), (i % 6) * 100)));
        susSb.Append("</Events>");
        K7AspmWheaCorrelationResult susRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            susSb.ToString(), powercfgOutput: W16SamplePowercfg("0x00000000"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(susRes.AerWhea.ActiveBurst && susRes.AerWhea.Recent1hCount == 60,
            "W16 R14R: K7 sustained burst computes recent_1h_count=60 and active_burst=true");
        Check(susRes.Findings[0].Code == "WHEA17_SUSTAINED_CORRECTED" && susRes.Findings[0].Severity == "warn",
            "W16 R14R: K7 sustained burst preserves code and warn severity");
        Check(susRes.Findings[0].Message.Contains("auto-corrected") &&
              susRes.Findings[0].Message.Contains("did not crash") &&
              susRes.Findings[0].Message.Contains("Event ID 18/19/47"),
              "W16 R14R: K7 sustained burst finding message calmly distinguishes Event ID 17 vs 18/19/47");
        Check(susRes.Findings[0].Remediation.Contains("Administrator") &&
              susRes.Findings[0].Remediation.Contains("seating") &&
              susRes.Findings[0].Remediation.Contains("power cables") &&
              !susRes.Findings[0].Remediation.Contains("&&"),
              "W16 R14R: K7 sustained burst remediation has PS Admin + seating/cables + zero &&");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { susRes.PlainEnglishSummary, susRes.BeginnerHint, susRes.Findings[0].Message, susRes.Findings[0].Remediation }).Clean,
            "W16 R14R: K7 sustained burst passes hygiene");

        // Cold-ramp active burst with ASPM=0x0 still alerts calmly (not "All Clear")
        var coldBurstSb = new StringBuilder("<Events>");
        for (int i = 0; i < 10; i++)
            coldBurstSb.Append(W16WheaEvent(17, 2000 + i, string.Format("2027-01-02T04:10:00.{0:D3}Z", i * 50)));
        coldBurstSb.Append("</Events>");
        K7AspmWheaCorrelationResult coldBurst0 = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            coldBurstSb.ToString(), powercfgOutput: W16SamplePowercfg("0x00000000"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(coldBurst0.AerWhea.Classification == "cold_ramp_benign" && coldBurst0.AerWhea.ActiveBurst &&
              coldBurst0.DisplayStatusLabel == "Action Recommended (non-fatal)" &&
              coldBurst0.Findings[0].Code == "WHEA17_COLD_RAMP_BENIGN",
              "W16 R14R: K7 10-event cold-ramp within 1h with ASPM=0x0 surfaces calm Action Recommended");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { coldBurst0.PlainEnglishSummary, coldBurst0.Findings[0].Message, coldBurst0.Findings[0].Remediation }).Clean,
            "W16 R14R: K7 cold-ramp burst ASPM=0x0 passes hygiene");

        K7Age10To80DoctorSummary sumCold0 = K7DoctorAspmAndCanaryService.FormatAge10To80DoctorSummary(new K7DoctorGuardReport {
            AspmWhea = coldBurst0,
            Findings = coldBurst0.Findings
        });
        Check(sumCold0.HygienePassed && sumCold0.AdminHint.Contains("Run PowerShell as Administrator"),
            "W16 R14R: FormatAge10To80DoctorSummary includes AdminHint on active burst even with ASPM=0x0");

        // Cold-ramp active burst with ASPM=0x2
        K7AspmWheaCorrelationResult coldBurst2 = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            coldBurstSb.ToString(), powercfgOutput: W16SamplePowercfg("0x00000002"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(coldBurst2.AerWhea.ActiveBurst && coldBurst2.Findings[0].Code == "WIN11_ASPM_AC_0X2_WHEA17_COLD_RAMP" &&
              coldBurst2.Findings[0].Message.Contains("18/19/47"),
              "W16 R14R: K7 cold-ramp burst ASPM=0x2 preserves code and distinguishes fatal IDs");

        // Small cold-ramp (4 events) is not active burst
        var smallSb = new StringBuilder("<Events>");
        for (int i = 0; i < 4; i++)
            smallSb.Append(W16WheaEvent(17, 3000 + i, string.Format("2027-01-02T04:10:00.{0:D3}Z", i * 50)));
        smallSb.Append("</Events>");
        K7AspmWheaCorrelationResult smallRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            smallSb.ToString(), powercfgOutput: W16SamplePowercfg("0x00000000"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(!smallRes.AerWhea.ActiveBurst && smallRes.AerWhea.Recent1hCount == 4 && smallRes.DisplayStatusLabel == "All Clear",
            "W16 R14R: K7 4-event settled cold ramp with ASPM=0x0 stays All Clear");

        // Uncorrected fatal (Event ID 18) distinguishes from corrected Event ID 17
        K7AspmWheaCorrelationResult fatalRes = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            W16WheaEvent(18, 4000, "2027-01-02T04:15:00Z"), powercfgOutput: W16SamplePowercfg("0x00000000"));
        Check(fatalRes.AerWhea.Classification == "uncorrected_fatal" && !fatalRes.AerWhea.ActiveBurst &&
              fatalRes.DisplayStatusLabel == "Action Needed" && fatalRes.Findings[0].Code == "WHEA_UNCORRECTED_FATAL" &&
              fatalRes.Findings[0].Severity == "critical",
              "W16 R14R: K7 Event ID 18 stays critical uncorrected_fatal");
        Check(fatalRes.PlainEnglishSummary.Contains("Event ID 18/19/47") && fatalRes.PlainEnglishSummary.Contains("Event ID 17"),
            "W16 R14R: K7 fatal summary explicitly separates Event ID 18/19/47 from Event ID 17");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { fatalRes.PlainEnglishSummary, fatalRes.Findings[0].Message, fatalRes.Findings[0].Remediation }).Clean,
            "W16 R14R: K7 fatal text passes hygiene");

        Dictionary<string, object> aerJson = susRes.AerWhea.ToPublicJsonObject();
        Check(Equals(aerJson["recent_1h_count"], 60) && Equals(aerJson["active_burst"], true),
            "W16 R14R: K7AerWheaSummary.ToPublicJsonObject exposes recent_1h_count and active_burst");
    }

    // =========================================================================
    // 3. R14N/O Ajax-9B < 576-row pad-to-1024 OCR tip
    // =========================================================================

    static void CheckW16R14noAjax9bOcrGeometry()
    {
        // Fail-closed invalid dimensions
        int[][] badDims = {
            new[] { 0, 100 }, new[] { 100, 0 }, new[] { 0, 0 },
            new[] { -10, 500 }, new[] { 500, -1 }, new[] { int.MinValue, 512 }, new[] { 512, int.MinValue }
        };
        for (int i = 0; i < badDims.Length; i++) {
            int w = badDims[i][0], h = badDims[i][1];
            Ajax9bImageOcrGeometryAdvisory r = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bImageOcrGeometry(w, h);
            Check(!r.Valid && r.ErrorCode == R14HAjaxAndV4HybridAdvisoryService.ErrInvalidImageDimensions &&
                  !r.PadRequiredForFineOcr && r.RecommendedPadHeightPx == 0 && r.PaddingRowsToAdd == 0 &&
                  r.Severity == "invalid" && r.VisionOcrNote == "",
                  "W16 R14N/O: fails closed on invalid dims (" + w + "x" + h + ")");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { r.ErrorMessage, r.Summary, r.Remediation }).Clean,
                "W16 R14N/O: invalid dim copy passes hygiene (" + w + "x" + h + ")");
        }

        // Short strips (< 576) advise pad to 1024
        int[][] shortDims = {
            new[] { 1024, 1 }, new[] { 1280, 128 }, new[] { 800, 320 }, new[] { 1920, 575 }
        };
        for (int i = 0; i < shortDims.Length; i++) {
            int w = shortDims[i][0], h = shortDims[i][1];
            Ajax9bImageOcrGeometryAdvisory r = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bImageOcrGeometry(w, h);
            Check(r.Valid && r.PadRequiredForFineOcr && r.RecommendedPadHeightPx == 1024 &&
                  r.PaddingRowsToAdd == 1024 - h && r.Severity == "warn" && r.ShortStripThresholdPx == 576,
                  "W16 R14N/O: short-strip (" + w + "x" + h + ") recommends pad to 1024");
            Check(r.Summary.Contains("mmproj-ajax-f16") && r.Summary.Contains("1024") &&
                  r.Summary.Contains("llama.cpp CPU token-for-token") &&
                  r.Summary.Contains("not an Arcane bug") && r.Summary.Contains("not a <576-row bug") &&
                  r.Summary.Contains("Natural photos") && r.Summary.Contains("0.3px Gaussian blur") &&
                  r.Summary.Contains("bicubic") && r.Summary.Contains("Venus") && r.Summary.Contains("Agnes") &&
                  r.VisionOcrNote == R14HAjaxAndV4HybridAdvisoryService.Ajax9bVisionOcrNote,
                  "W16 R14N/O: short-strip (" + w + "x" + h + ") reflects llama.cpp parity, anti-aliasing tip, and Venus/Agnes note");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { r.Summary, r.Remediation }).Clean,
                "W16 R14N/O: short-strip (" + w + "x" + h + ") passes hygiene");
        }

        // Threshold and above (>= 576) do not require padding, still surface conservative OCR advisory
        int[][] tallDims = {
            new[] { 1920, 576 }, new[] { 1024, 768 }, new[] { 1024, 1024 }, new[] { 3840, 2160 }
        };
        for (int i = 0; i < tallDims.Length; i++) {
            int w = tallDims[i][0], h = tallDims[i][1];
            Ajax9bImageOcrGeometryAdvisory r = R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bImageOcrGeometry(w, h);
            Check(r.Valid && !r.PadRequiredForFineOcr && r.RecommendedPadHeightPx == h &&
                  r.PaddingRowsToAdd == 0 && r.Severity == "info",
                  "W16 R14N/O: height >= 576 (" + w + "x" + h + ") sets PadRequiredForFineOcr=false");
            Check(r.Summary.Contains("llama.cpp CPU token-for-token") &&
                  r.Summary.Contains("not an Arcane bug") && r.Summary.Contains("not a <576-row bug") &&
                  r.Summary.Contains("natural photos") && r.Summary.Contains("0.3px Gaussian blur") &&
                  r.Summary.Contains("bicubic") && r.Summary.Contains("Venus") && r.Summary.Contains("Agnes") &&
                  r.VisionOcrNote == R14HAjaxAndV4HybridAdvisoryService.Ajax9bVisionOcrNote,
                  "W16 R14N/O: height >= 576 (" + w + "x" + h + ") retains honest llama.cpp parity and OCR advisory");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(new[] { r.Summary, r.Remediation }).Clean,
                "W16 R14N/O: height >= 576 (" + w + "x" + h + ") passes hygiene");
        }

        var ocrJson = (IDictionary<string, object>)R14HAjaxAndV4HybridAdvisoryService.EvaluateAjax9bImageOcrGeometry(1280, 300).ToPublicJsonObject();
        Check(Equals(ocrJson["pad_required_for_fine_ocr"], true) &&
              Equals(ocrJson["recommended_pad_height_px"], 1024) &&
              Equals(ocrJson["padding_rows_to_add"], 724) &&
              Equals(ocrJson["short_strip_threshold_px"], 576),
              "W16 R14N/O: ToPublicJsonObject exposes geometry fields");
    }

    // =========================================================================
    // 4. R14Q T=0 vs T>0 prefix-cache temperature guidance
    // =========================================================================

    static void CheckW16R14qPrefixCacheTemperature()
    {
        double[] badNonFinite = { double.NaN, double.PositiveInfinity, double.NegativeInfinity };
        for (int i = 0; i < badNonFinite.Length; i++) {
            PrefixCacheTemperatureGuidance r = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(badNonFinite[i], true);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrTempNonFinite && r.SamplingMode == "invalid",
                "W16 R14Q: rejects non-finite temperature idx=" + i);
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                "W16 R14Q: non-finite temp error passes hygiene idx=" + i);
        }

        double[] badNeg = { -0.0001, -1.0, -100.0 };
        for (int i = 0; i < badNeg.Length; i++) {
            PrefixCacheTemperatureGuidance r = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(badNeg[i], false);
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrTempNegative && r.SamplingMode == "invalid",
                "W16 R14Q: rejects negative temperature " + badNeg[i]);
        }

        // Greedy T=0 and -0.0 canonicalization
        PrefixCacheTemperatureGuidance gOn = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(0.0, true);
        Check(gOn.Valid && gOn.Temperature == 0.0 && gOn.SamplingMode == "greedy" &&
              gOn.DeterministicContinuation && gOn.BitExactPrefixReuse && gOn.AcceleratesTtft &&
              !gOn.FixedSeedRequiredForRepeatability && !gOn.IsPrefixCacheBug,
              "W16 R14Q: T=0 with prefix cache enabled is bit-exact and deterministic");
        Check(gOn.GuidanceNote.Contains("bit-exact") && gOn.GuidanceNote.Contains("deterministic") &&
              gOn.GuidanceNote.Contains("parity benchmarks") && gOn.GuidanceNote.Contains("tool calls"),
              "W16 R14Q: T=0 note mentions bit-exact reuse, parity benchmarks, and agent tool calls");
        Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(gOn.GuidanceNote).Clean,
            "W16 R14Q: T=0 enabled note passes hygiene");

        PrefixCacheTemperatureGuidance gNegZero = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(-0.0, true);
        Check(gNegZero.Valid && BitConverter.DoubleToInt64Bits(gNegZero.Temperature) == 0L && gNegZero.SamplingMode == "greedy",
            "W16 R14Q: -0.0 canonicalizes to +0.0 greedy mode");

        PrefixCacheTemperatureGuidance gOff = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(0.0, false);
        Check(gOff.Valid && gOff.DeterministicContinuation && !gOff.BitExactPrefixReuse && !gOff.AcceleratesTtft,
            "W16 R14Q: T=0 with prefix cache disabled stays deterministic with cache flags false");

        // Sampled T>0
        double[] sampledTemps = { 1e-9, 0.6, 0.7, 1.0, 2.5 };
        for (int i = 0; i < sampledTemps.Length; i++) {
            double t = sampledTemps[i];
            PrefixCacheTemperatureGuidance sOn = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(t, true);
            Check(sOn.Valid && sOn.SamplingMode == "sampled" && !sOn.DeterministicContinuation &&
                  !sOn.BitExactPrefixReuse && sOn.AcceleratesTtft && sOn.FixedSeedRequiredForRepeatability &&
                  !sOn.IsPrefixCacheBug,
                  "W16 R14Q: T=" + t + " with prefix cache enabled accelerates TTFT without bit-exact claims");
            Check(sOn.GuidanceNote.Contains("TTFT") && sOn.GuidanceNote.Contains("seed") &&
                  sOn.GuidanceNote.Contains("not a prefix-cache bug"),
                  "W16 R14Q: T=" + t + " note clarifies natural variance and fixed RNG seed");
            Check(K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(sOn.GuidanceNote).Clean,
                "W16 R14Q: T=" + t + " note passes hygiene");

            PrefixCacheTemperatureGuidance sOff = W16ParityAndGuardsService.EvaluatePrefixCacheTemperatureGuidance(t, false);
            Check(sOff.Valid && sOff.SamplingMode == "sampled" && !sOff.AcceleratesTtft && sOff.FixedSeedRequiredForRepeatability,
                "W16 R14Q: T=" + t + " with prefix cache disabled sets AcceleratesTtft=false");
        }

        var tJson = (IDictionary<string, object>)gOn.ToPublicJsonObject();
        Check(Equals(tJson["sampling_mode"], "greedy") && Equals(tJson["bit_exact_prefix_reuse"], true) &&
              Equals(tJson["is_prefix_cache_bug"], false),
              "W16 R14Q: ToPublicJsonObject exposes temperature guidance fields");
    }

    // =========================================================================
    // 5. Issue #936: K3 BatcherMeetsStressGate requires completed zero-fault drain
    // =========================================================================

    static K3WBatcher W16MakeStressReadyBatcher()
    {
        var b = new K3WBatcher();
        b.Init(K3WBatcherConfig.CreateDefault(true));
        b.Stats.TotalCmds = K3WddmConstants.StressMinTotalCmds;
        b.Stats.TotalSubmits = K3WddmConstants.StressMinTotalCmds / K3WddmConstants.StressMinCmdsPerSubmit; // exactly 40 cmds/submit
        b.Stats.MaxInFlight = K3WddmConstants.RingSize;
        b.Stats.FaultCount = 0UL;
        return b;
    }

    static void CheckW16Issue936K3StressGateDrain()
    {
        Check(!K3WddmBatchAndCacheOracleService.BatcherMeetsStressGate(null), "W16 #936: null batcher rejected");
        Check(!new K3WBatcher().MeetsStressGate(), "W16 #936: uninitialized batcher rejected");

        K3WBatcher ok = W16MakeStressReadyBatcher();
        Check(ok.IsDrained() && ok.MeetsStressGate(), "W16 #936: drained zero-fault stress batcher passes gate");

        // Open recording slot blocks qualification
        K3WBatcher rec = W16MakeStressReadyBatcher();
        rec.HasRecordingSlot = true;
        Check(!rec.IsDrained() && !rec.MeetsStressGate(), "W16 #936: open recording slot blocks stress gate");

        // In-flight batch blocks qualification
        K3WBatcher inf = W16MakeStressReadyBatcher();
        inf.InFlight = 1UL;
        Check(!inf.IsDrained() && !inf.MeetsStressGate(), "W16 #936: in-flight batch blocks stress gate");

        // DrainState Required / InProgress block qualification
        K3WBatcher dReq = W16MakeStressReadyBatcher();
        dReq.DrainState = K3WDrainState.Required;
        Check(!dReq.IsDrained() && !dReq.MeetsStressGate(), "W16 #936: DrainState.Required blocks stress gate");

        K3WBatcher dProg = W16MakeStressReadyBatcher();
        dProg.DrainState = K3WDrainState.InProgress;
        Check(!dProg.IsDrained() && !dProg.MeetsStressGate(), "W16 #936: DrainState.InProgress blocks stress gate");

        // Fault latch / FaultCount / MaxInFlight / threshold boundaries
        K3WBatcher flt = W16MakeStressReadyBatcher();
        flt.Faulted = true;
        Check(!flt.MeetsStressGate(), "W16 #936: faulted batcher rejected");

        K3WBatcher fc = W16MakeStressReadyBatcher();
        fc.Stats.FaultCount = 1UL;
        Check(!fc.MeetsStressGate(), "W16 #936: nonzero FaultCount rejected");

        K3WBatcher mif = W16MakeStressReadyBatcher();
        mif.Stats.MaxInFlight = K3WddmConstants.RingSize + 1UL;
        Check(!mif.MeetsStressGate(), "W16 #936: MaxInFlight > RingSize rejected");

        K3WBatcher lowCmds = W16MakeStressReadyBatcher();
        lowCmds.Stats.TotalCmds = K3WddmConstants.StressMinTotalCmds - 1UL;
        Check(!lowCmds.MeetsStressGate(), "W16 #936: TotalCmds below 1.5M rejected");

        K3WBatcher lowRatio = W16MakeStressReadyBatcher();
        lowRatio.Stats.TotalSubmits += 1UL;
        Check(!lowRatio.MeetsStressGate(), "W16 #936: cmds/submit below 40 rejected");

        // Real Append (40 cmds to preserve >=40 cmds/submit ratio) -> Flush -> Signal -> SyncAll transition
        K3WBatcher live = W16MakeStressReadyBatcher();
        live.Config.PpMarksEnabled = false;
        uint slot = 0u;
        bool appended40 = true;
        for (int c = 0; c < 40; c++) {
            if (live.AppendCmd(K3WCmdKind.Kernel, 0u, 100UL, out slot) != K3WStatus.Ok) {
                appended40 = false;
                break;
            }
        }
        Check(appended40, "W16 #936: append 40 live cmds");
        Check(!live.MeetsStressGate(), "W16 #936: recording live batch blocks gate");
        Check(live.Flush(101UL, false) == K3WStatus.Ok, "W16 #936: flush live batch");
        Check(!live.MeetsStressGate(), "W16 #936: submitted unsignaled live batch blocks gate");
        Check(live.SignalSlot(slot) == K3WStatus.Ok && live.SyncAll(102UL, null) == K3WStatus.Ok,
            "W16 #936: signal and SyncAll drains live batch");
        Check(live.IsDrained() && live.MeetsStressGate(), "W16 #936: after SyncAll drain, gate passes");
    }

    // =========================================================================
    // 6. Issue #937: M8LastLoopKvGuard keeps valid_start monotonic on append
    // =========================================================================

    static void CheckW16Issue937M8MonotonicRing()
    {
        var ring = new M8LastLoopKvGuard();
        Check(M8Dory2GdpService.KvGuardInit(ring, M8KvMode.LastLoop, 2u, 3u, true) == M8Status.Ok,
            "W16 #937: init ring kvCap=3");

        for (uint p = 0u; p < 5u; p++) {
            Check(M8Dory2GdpService.KvWriteDirectChecked(ring, p, 1u, 2u, 4u, new[] { (double)p, p + 0.25 }, new[] { p * 10.0, 1.0 }) == M8Status.Ok,
                "W16 #937: commit pos " + p);
        }
        Check(ring.ValidStart == 2u && ring.CommittedLen == 5u && ring.RingWraps == 2UL,
            "W16 #937: initial wrap watermark valid_start=2 committed=5");

        // Truncate back to 3, then refill pos 3 (4 - 3 = 1 < 2!)
        Check(M8Dory2GdpService.KvTruncate(ring, 3u) == M8Status.Ok && ring.CommittedLen == 3u && ring.ValidStart == 2u,
            "W16 #937: truncate to 3 preserves valid_start=2");
        Check(M8Dory2GdpService.KvWriteDirectChecked(ring, 3u, 1u, 2u, 4u, new[] { 33.0, 33.5 }, new[] { 330.0, 2.0 }) == M8Status.Ok,
            "W16 #937: refill pos 3 succeeds");
        Check(ring.CommittedLen == 4u && ring.ValidStart == 2u,
            "W16 #937: valid_start stays monotonic at 2 instead of regressing to 1");

        double[] rk, rv;
        int roff;
        Check(M8Dory2GdpService.KvReadForAttn(ring, 4u, 1u, out rk, out rv, out roff) == M8Status.ErrBadPos,
            "W16 #937: evicted pos 1 remains unreadable after truncate+refill");
        Check(M8Dory2GdpService.KvTruncate(ring, 1u) == M8Status.ErrBadPos,
            "W16 #937: truncate to evicted pos 1 remains rejected");
        Check(M8Dory2GdpService.KvReadForAttn(ring, 4u, 3u, out rk, out rv, out roff) == M8Status.Ok &&
              rk[roff] == 33.0 && rv[roff] == 330.0,
              "W16 #937: refilled pos 3 readable with exact new vector");

        // Append pos 4 and 5 -> valid_start advances monotonically to 3
        Check(M8Dory2GdpService.KvWriteDirectChecked(ring, 4u, 1u, 2u, 4u, new[] { 44.0, 44.5 }, new[] { 440.0, 3.0 }) == M8Status.Ok &&
              ring.ValidStart == 2u, "W16 #937: append pos 4 keeps valid_start=2");
        Check(M8Dory2GdpService.KvWriteDirectChecked(ring, 5u, 1u, 2u, 4u, new[] { 55.0, 55.5 }, new[] { 550.0, 4.0 }) == M8Status.Ok &&
              ring.ValidStart == 3u, "W16 #937: append pos 5 advances valid_start to 3");
        Check(M8Dory2GdpService.KvTruncate(ring, 3u) == M8Status.Ok &&
              M8Dory2GdpService.KvWriteDirectChecked(ring, 3u, 1u, 2u, 4u, new[] { 93.0, 93.5 }, new[] { 930.0, 5.0 }) == M8Status.Ok &&
              M8Dory2GdpService.KvWriteDirectChecked(ring, 4u, 1u, 2u, 4u, new[] { 94.0, 94.5 }, new[] { 940.0, 6.0 }) == M8Status.Ok &&
              ring.ValidStart == 3u &&
              M8Dory2GdpService.KvReadForAttn(ring, 5u, 2u, out rk, out rv, out roff) == M8Status.ErrBadPos &&
              M8Dory2GdpService.KvTruncate(ring, 2u) == M8Status.ErrBadPos,
              "W16 #937: second truncate+refill cycle keeps pos 2 permanently evicted");

        // Multi-cycle invariant fuzz (kvCap=4, 20 cycles)
        var fuzz = new M8LastLoopKvGuard();
        Check(M8Dory2GdpService.KvGuardInit(fuzz, M8KvMode.LastLoop, 2u, 4u, true) == M8Status.Ok,
            "W16 #937: init fuzz ring kvCap=4");
        uint prevValid = 0u;
        bool monoOk = true;
        for (uint p = 0u; p < 6u; p++)
            monoOk &= M8Dory2GdpService.KvWriteDirectChecked(fuzz, p, 1u, 2u, 4u, new[] { (double)p, 0.0 }, new[] { (double)p, 1.0 }) == M8Status.Ok;
        for (int cyc = 0; cyc < 20; cyc++) {
            uint target = fuzz.ValidStart;
            monoOk &= M8Dory2GdpService.KvTruncate(fuzz, target) == M8Status.Ok;
            for (int add = 0; add < 3; add++) {
                uint np = fuzz.CommittedLen;
                monoOk &= M8Dory2GdpService.KvWriteDirectChecked(fuzz, np, 1u, 2u, 4u, new[] { (double)np, cyc }, new[] { (double)np, 2.0 }) == M8Status.Ok;
                if (fuzz.ValidStart < prevValid) monoOk = false;
                prevValid = fuzz.ValidStart;
            }
        }
        Check(monoOk && fuzz.ValidStart >= 2u, "W16 #937: valid_start never decreased across 20 rollback+refill cycles");

        // Linear mode unaffected
        var linear = new M8LastLoopKvGuard();
        Check(M8Dory2GdpService.KvGuardInit(linear, M8KvMode.LastLoop, 2u, 3u, false) == M8Status.Ok &&
              M8Dory2GdpService.KvWriteDirectChecked(linear, 0u, 1u, 2u, 4u, new[] { 1.0, 2.0 }, new[] { 3.0, 4.0 }) == M8Status.Ok &&
              linear.ValidStart == 0u &&
              M8Dory2GdpService.KvWriteDirectChecked(linear, 3u, 1u, 2u, 4u, new[] { 1.0, 2.0 }, new[] { 3.0, 4.0 }) == M8Status.ErrBadPos,
              "W16 #937: linear mode keeps valid_start=0 and rejects pos >= kvCap");
    }

    // =========================================================================
    // 7. Wave 15 Dense K1 / M8 / M9 calibration summary & Qwen4 PLE helper
    // =========================================================================

    static void CheckW16Wave15CalibrationAndPle()
    {
        Wave15CalibrationSummary cal = W16ParityAndGuardsService.BuildWave15CalibrationSummary();
        Check(cal.M8TotalLayers == 52u && cal.M8InputLayers + cal.M8RecurrentLayers + cal.M8OutputLayers == 52u &&
              cal.M8DefaultTrapLoops == 4u && cal.M8RecommendedLoops == 2u && cal.M8MaxLoops == 4u &&
              cal.M8MonotonicValidStartIssue937,
              "W16 Cal: M8 52L/4-loop constants match M8Dory2GdpService");
        Check(cal.M8InputGdpLayers == 6u && cal.M8InputAttnLayers == 2u &&
              cal.M8RecurrentGdpLayers == 11u && cal.M8RecurrentAttnLayers == 3u &&
              cal.M8OutputGdpLayers == 6u && cal.M8OutputAttnLayers == 1u &&
              cal.M8NV == 96u && cal.M8DV == 32u && cal.M8NK == 8u && cal.M8DK == 64u &&
              cal.M8MHh == 3u && cal.M8KConv == 4u && cal.M8NKv == 8u && cal.M8HeadDim == 128u,
              "W16 Cal: M8 GDP/attn layer & head constants match repo");
        Check(cal.M9NumLayers == 52u && cal.M9NumMambaLayers == 23u &&
              cal.M9NumMoeLayers == 23u && cal.M9NumAttnLayers == 6u &&
              cal.M9NumMambaLayers + cal.M9NumMoeLayers + cal.M9NumAttnLayers == 52u &&
              cal.M9DModel == 2688u && cal.M9VocabSize == 131072u && cal.M9DState == 128u &&
              cal.M9ChunkSize == 256u && cal.M9ExpertCount == 128u && cal.M9ExpertUsed == 6u,
              "W16 Cal: M9 52L/23-Mamba2 constants match M9NemotronHService");
        Check(cal.M9StateFootprint != null && cal.M9StateFootprint.F16BytesAll23L > 0UL &&
              cal.M9StateFootprint.F32BytesAll23L == cal.M9StateFootprint.F16BytesAll23L * 2UL &&
              cal.M9StateFootprint.F64BytesAll23L == cal.M9StateFootprint.F16BytesAll23L * 4UL,
              "W16 Cal: M9 state footprint obeys exact 1:2:4 fp16:fp32:fp64 ratio");
        Check(cal.Qwen4Arch == "qwen4exp" &&
              cal.Qwen4DefaultPleVramMode == "host" &&
              cal.Qwen4PartialPleHostRatio == 0.5 &&
              cal.Qwen4AgentVenusDefaultPleMiB == FitCheckerService.AgentVenusDefaultPleMiB &&
              cal.Qwen4V4S0Fp16ThresholdBytes == 2747269UL &&
              cal.Qwen4K1Phase2WcsWcaProvenance == W16ParityAndGuardsService.Qwen4WcsWcaProvenanceTag,
              "W16 Cal: Qwen4 PLE/V4 constants match verified repo values with honest provenance");
        Check(cal.K3StressMinTotalCmds == 1500000UL && cal.K3StressMinCmdsPerSubmit == 40u &&
              cal.K3RingSize == 8u && cal.K3StressGateRequiresDrainIssue936,
              "W16 Cal: K3 stress gate constants and #936 flag verified");
        Check(cal.Ajax9bShortStripThresholdPx == 576 && cal.Ajax9bRecommendedPadHeightPx == 1024 &&
              cal.Ajax9bOcrParityNote.Contains("llama.cpp CPU token-for-token") &&
              cal.Ajax9bOcrParityNote.Contains("not an Arcane bug") &&
              cal.Ajax9bOcrParityNote.Contains("0/10 crisp vs 10/10") &&
              cal.MinCtxTokens == 1 && cal.MaxCtxTokens == 2097152,
              "W16 Cal: Ajax-9B OCR llama.cpp parity note & R14T ctx constants verified");

        var calJson = (IDictionary<string, object>)cal.ToPublicJsonObject();
        Check(calJson.ContainsKey("qwen4_k1_phase2") && calJson.ContainsKey("k3_stress_gate") &&
              calJson.ContainsKey("m8_dory2_52l") && calJson.ContainsKey("m9_cascade3_52l") &&
              calJson.ContainsKey("ajax9b_ocr_geometry") && calJson.ContainsKey("ctx_bounds"),
              "W16 Cal: ToPublicJsonObject exposes all 6 calibration sections");

        // Qwen4 PLE helper
        Qwen4PleHostMappingResult pleHost = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(9523.2, "host");
        Check(pleHost.Valid && pleHost.PleVramMode == "host" && pleHost.HostMappedPleMiB == 9523.2 && pleHost.GpuResidentPleMiB == 0.0,
            "W16 PLE: host mode maps 100% to host RAM");
        Qwen4PleHostMappingResult pleDefault = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(1000.0, null);
        Check(pleDefault.Valid && pleDefault.PleVramMode == "host" && pleDefault.HostMappedPleMiB == 1000.0,
            "W16 PLE: null mode defaults to host");
        Qwen4PleHostMappingResult plePart = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(1000.0, "PARTIAL");
        Check(plePart.Valid && plePart.PleVramMode == "partial" && plePart.HostMappedPleMiB == 500.0 && plePart.GpuResidentPleMiB == 500.0,
            "W16 PLE: partial mode splits 50/50 case-insensitively");
        Qwen4PleHostMappingResult pleFull = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(1000.0, "full");
        Check(pleFull.Valid && pleFull.PleVramMode == "full" && pleFull.HostMappedPleMiB == 0.0 && pleFull.GpuResidentPleMiB == 1000.0,
            "W16 PLE: full mode keeps 100% in GPU VRAM");
        Qwen4PleHostMappingResult pleZero = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(-0.0, "host");
        Check(pleZero.Valid && BitConverter.DoubleToInt64Bits(pleZero.DeclaredPleMiB) == 0L,
            "W16 PLE: -0.0 canonicalizes to +0.0");

        double[] badPle = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0 };
        for (int i = 0; i < badPle.Length; i++) {
            Qwen4PleHostMappingResult r = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(badPle[i], "host");
            Check(!r.Valid && r.ErrorCode == W16ParityAndGuardsService.ErrPleInvalidValue &&
                  K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(r.ErrorMessage).Clean,
                  "W16 PLE: rejects invalid MiB idx=" + i);
        }
        Qwen4PleHostMappingResult badMode = W16ParityAndGuardsService.ComputeQwen4HostMappedPleMiB(100.0, "disk");
        Check(!badMode.Valid && badMode.ErrorCode == W16ParityAndGuardsService.ErrPleInvalidMode &&
              K7DoctorAspmAndCanaryService.ValidateUserFacingTextHygiene(badMode.ErrorMessage).Clean,
              "W16 PLE: rejects unsupported mode 'disk'");
    }

    // =========================================================================
    // 8. Facade Wiring & ThrowIfDisposed()
    // =========================================================================

    static void CheckW16WorkbenchFacadeAndDispose()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane_w16_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(tmp)) {
                Check(svc.W16ParityService != null, "W16 Facade: exposes W16ParityService");
                Check(svc.ValidateCtxArg("4096").Tokens == 4096 && svc.ValidateCtxArg("auto", allowAuto: true).IsAuto,
                    "W16 Facade: ValidateCtxArg wired");
                Check(svc.ValidateCtxTokens(8192).Valid && !svc.ValidateCtxTokens(0).Valid,
                    "W16 Facade: ValidateCtxTokens wired");
                Check(svc.EvaluateAjax9bImageOcrGeometry(1280, 400).PadRequiredForFineOcr &&
                      !svc.EvaluateAjax9bImageOcrGeometry(1280, 576).PadRequiredForFineOcr,
                    "W16 Facade: EvaluateAjax9bImageOcrGeometry wired");
                Check(svc.EvaluatePrefixCacheTemperatureGuidance(0.0, true).BitExactPrefixReuse &&
                      !svc.EvaluatePrefixCacheTemperatureGuidance(0.7, true).BitExactPrefixReuse,
                    "W16 Facade: EvaluatePrefixCacheTemperatureGuidance wired");
                Check(svc.ComputeQwen4HostMappedPleMiB(2000.0, "partial").HostMappedPleMiB == 1000.0,
                    "W16 Facade: ComputeQwen4HostMappedPleMiB wired");
                Check(svc.GetWave15CalibrationSummary().M8TotalLayers == 52u &&
                      svc.GetWave15CalibrationSummary().M9NumMambaLayers == 23u,
                    "W16 Facade: GetWave15CalibrationSummary wired");
            }

            Check(W16Throws<ObjectDisposedException>(() => svc.ValidateCtxArg("4096")),
                "W16 dispose guard: ValidateCtxArg");
            Check(W16Throws<ObjectDisposedException>(() => svc.ValidateCtxTokens(4096)),
                "W16 dispose guard: ValidateCtxTokens");
            Check(W16Throws<ObjectDisposedException>(() => svc.EvaluateAjax9bImageOcrGeometry(1024, 512)),
                "W16 dispose guard: EvaluateAjax9bImageOcrGeometry");
            Check(W16Throws<ObjectDisposedException>(() => svc.EvaluatePrefixCacheTemperatureGuidance(0.0, true)),
                "W16 dispose guard: EvaluatePrefixCacheTemperatureGuidance");
            Check(W16Throws<ObjectDisposedException>(() => svc.ComputeQwen4HostMappedPleMiB(100.0, "host")),
                "W16 dispose guard: ComputeQwen4HostMappedPleMiB");
            Check(W16Throws<ObjectDisposedException>(() => svc.GetWave15CalibrationSummary()),
                "W16 dispose guard: GetWave15CalibrationSummary");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
