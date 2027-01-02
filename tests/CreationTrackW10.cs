using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static partial class Smoke
{
    static void CheckTrackW10Backend()
    {
        CheckTrackW10K7WheaXmlAndAspm();
        CheckTrackW10K7CacheTrailingSpaceAndJunctions();
        CheckTrackW10K7CanaryDigestsAndDoctorV2Schema();
        CheckTrackW10SeamSha256Fp32AndMerkle();
        CheckTrackW10TensorBridgeFp8AndK6Ue8m0();
        CheckTrackW10WorkbenchFacadeAndDispose();
    }

    static bool W10Throws<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return false;
        } catch (TEx) {
            return true;
        }
    }

    static TEx W10Catch<TEx>(Action action) where TEx : Exception
    {
        try {
            action();
            return null;
        } catch (TEx ex) {
            return ex;
        }
    }

    static string W10WheaEventXml(
        int eventId = 17,
        long recordId = 100,
        string systemTime = "2027-01-02T04:15:00.1234567Z",
        string provider = "Microsoft-Windows-WHEA-Logger",
        string primaryDevice = @"PCI\VEN_8086&amp;DEV_E220 0000:02:00.0",
        int? ecrcCount = null,
        string severity = null,
        Dictionary<string, string> extraData = null,
        bool withNs = true)
    {
        string nsAttr = withNs ? " xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\"" : "";
        var sb = new StringBuilder();
        sb.Append("<Data Name=\"PrimaryDeviceName\">").Append(primaryDevice).Append("</Data>");
        if (ecrcCount.HasValue)
            sb.Append("<Data Name=\"ECRCCount\">").Append(ecrcCount.Value).Append("</Data>");
        if (severity != null)
            sb.Append("<Data Name=\"ErrorSeverity\">").Append(severity).Append("</Data>");
        if (extraData != null) {
            foreach (var kv in extraData)
                sb.Append("<Data Name=\"").Append(kv.Key).Append("\">").Append(kv.Value).Append("</Data>");
        }
        return "<Event" + nsAttr + "><System>" +
               "<Provider Name=\"" + provider + "\"/>" +
               "<EventID Qualifiers=\"0\">" + eventId + "</EventID>" +
               "<EventRecordID>" + recordId + "</EventRecordID>" +
               "<TimeCreated SystemTime=\"" + systemTime + "\"/>" +
               "</System><EventData>" + sb + "</EventData></Event>";
    }

    static string W10SamplePowercfg(string acHex = "0x00000002", string dcHex = "0x00000002")
    {
        return "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)\n" +
               "  Subgroup GUID: 501a4d13-42af-4429-9fd1-a8218c268e20  (PCI Express)\n" +
               "    Power Setting GUID: ee12f906-d277-404b-b6da-e5fa1a576df5  (Link State Power Management)\n" +
               "    Current AC Power Setting Index: " + acHex + "\n" +
               "    Current DC Power Setting Index: " + dcHex + "\n";
    }

    static byte[] W10WithBom(byte[] bom, Encoding enc, string text)
    {
        byte[] body = enc.GetBytes(text);
        byte[] full = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, full, 0, bom.Length);
        Buffer.BlockCopy(body, 0, full, bom.Length, body.Length);
        return full;
    }

    static string W10Hex(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
        return sb.ToString();
    }

    static bool W10U32IsNaN(uint b)
    {
        return (b & 0x7F800000u) == 0x7F800000u && (b & 0x007FFFFFu) != 0u;
    }

    static double W10Pow2Exact(int exp2)
    {
        double v = 1.0;
        if (exp2 >= 0) { for (int i = 0; i < exp2; i++) v *= 2.0; }
        else { for (int i = 0; i < -exp2; i++) v *= 0.5; }
        return v;
    }

    static double W10OracleE4M3ToF64(byte c, bool isFnuz, out bool isNaN)
    {
        int s = (c >> 7) & 1;
        int e = (c >> 3) & 0x0F;
        int m = c & 0x07;
        int bias = isFnuz ? 8 : 7;
        if ((!isFnuz && e == 15 && m == 7) || (isFnuz && c == 0x80)) {
            isNaN = true;
            return 0.0;
        }
        isNaN = false;
        double val = e == 0
            ? m * W10Pow2Exact(1 - bias - 3)
            : (1.0 + m / 8.0) * W10Pow2Exact(e - bias);
        return s != 0 ? -val : val;
    }

    static byte W10OracleF64ToE4M3Rne(double x, bool isFnuz, bool isNegZero)
    {
        if (double.IsNaN(x)) return isFnuz ? (byte)0x80 : (byte)0x7F;
        if (x == 0.0) {
            if (isFnuz) return 0x00;
            return isNegZero ? (byte)0x80 : (byte)0x00;
        }
        bool neg = x < 0.0;
        double ax = neg ? -x : x;
        int maxCode = isFnuz ? 0x7F : 0x7E;
        int bestC = 0;
        double bestD = double.MaxValue;
        for (int c = 0; c <= maxCode; c++) {
            bool nanFlag;
            double v = W10OracleE4M3ToF64((byte)c, isFnuz, out nanFlag);
            double d = ax >= v ? ax - v : v - ax;
            if (d < bestD || (d == bestD && (c & 1) == 0)) {
                bestD = d;
                bestC = c;
            }
        }
        if (bestC == 0 && isFnuz) return 0x00;
        return (byte)(bestC | (neg ? 0x80 : 0));
    }

    static double W10OracleE2M1ToF64(byte nibble)
    {
        double[] lut = { 0.0, 0.5, 1.0, 1.5, 2.0, 3.0, 4.0, 6.0 };
        double v = lut[nibble & 0x07];
        return (nibble & 0x08) != 0 ? -v : v;
    }

    static string W10ValidCanaryJson(string arch = "bmg_g31", int xeCores = 32, string extraDpasFields = "")
    {
        return "{" +
               "\"arch_target\":\"" + arch + "\"," +
               "\"xe_core_count\":" + xeCores + "," +
               "\"gpu_bdf\":\"0000:02:00.0\"," +
               "\"xmx_probe\":{" +
                   "\"status\":\"pass\"," +
                   "\"warmup_iters\":2," +
                   "\"timed_iters\":8," +
                   "\"selected_path\":\"xmx\"," +
                   "\"matrix_dim\":512," +
                   "\"t_xmx_ms\":0.001653," +
                   "\"cold_t_ms\":0.0042," +
                   "\"warm_t_ms\":0.001653," +
                   "\"xmx_tflops_est\":162.4," +
                   "\"dp4a_tflops_est\":18.2," +
                   "\"clock_mhz_after_warmup\":2850" +
               "}," +
               "\"dpas_determinism\":{" +
                   "\"status\":\"pass\"," +
                   "\"iterations\":8," +
                   "\"reg_src0_mismatches\":0," +
                   "\"null_src0_mismatches\":0," +
                   "\"unique_output_hashes\":1," +
                   "\"first_divergent_iter\":null," +
                   "\"first_divergent_eu_wg\":null," +
                   "\"attribution\":\"ok\"," +
                   "\"max_abs_drift\":0.0" +
                   extraDpasFields +
               "}" +
               "}";
    }

    static string W10ValidDoctorV2Json(string hostname = "DELL-T2", string aspmAc = "0x2", int capExit = 2)
    {
        string aspmVal = aspmAc == null ? "null" : "\"" + aspmAc + "\"";
        return "{" +
               "\"schema_version\":\"arcane.doctor.v2\"," +
               "\"generated_at_utc\":\"2027-01-02T04:16:00Z\"," +
               "\"redacted\":false," +
               "\"overall_status\":\"ok\"," +
               "\"arcane_version\":\"2.12.0\"," +
               "\"host\":{\"os\":\"windows\",\"hostname\":\"" + hostname + "\",\"win11_aspm_ac_setting\":" + aspmVal + ",\"win11_aspm_ac_whea_risk\":false}," +
               "\"runtime\":{\"backend\":\"level_zero\",\"ze_loader_check\":{\"openvino_conflict_194267\":false},\"win11_driver\":{\"version\":\"32.0.101.8976\",\"whql_9261_verified\":false,\"beta_9261_collision_risk\":false}}," +
               "\"cache\":{\"status\":\"ok\",\"neo_cache_dir_writable\":true}," +
               "\"gpus\":[{\"bdf\":\"0000:02:00.0\"}]," +
               "\"recommended_gpu_bdf\":\"0000:02:00.0\"," +
               "\"cpu_fallback\":{\"active\":false}," +
               "\"canaries\":{\"xmx_probe\":{\"status\":\"pass\"},\"dpas_determinism\":{\"status\":\"pass\"}}," +
               "\"config_audit\":{\"cap_refusal_exit_code\":" + capExit + "}," +
               "\"hang_isolation\":{\"enabled\":true,\"state\":\"healthy\"}," +
               "\"findings\":[]" +
               "}";
    }

    // =========================================================================
    // Part 1A — K7 WHEA 17 XML UTC & ASPM AC=0x2 + PS 5.1 BOM/Semicolon
    // =========================================================================

    static void CheckTrackW10K7WheaXmlAndAspm()
    {
        // Concatenated wevtutil /f:xml, dedup, provider filter, numeric BDF synthesis
        string ev1 = W10WheaEventXml(recordId: 10, systemTime: "2027-01-02T04:15:00.1234567Z", ecrcCount: 100);
        string ev2 = W10WheaEventXml(recordId: 10, systemTime: "2027-01-02T04:15:00.1234567Z", ecrcCount: 100);
        string ev3 = W10WheaEventXml(
            recordId: 11,
            systemTime: "2027-01-02T04:15:00.900+00:00",
            primaryDevice: "",
            ecrcCount: 60,
            extraData: new Dictionary<string, string> { ["Segment"] = "0", ["Bus"] = "0x02", ["Device"] = "0", ["Function"] = "0" });
        string otherProv = W10WheaEventXml(recordId: 12, provider: "Microsoft-Windows-Kernel-General");
        string otherId = W10WheaEventXml(eventId: 42, recordId: 13);
        string raw = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + ev1 + "\n" + ev2 + "\n" + ev3 + "\n" + otherProv + "\n" + otherId;
        K7WheaParseResult parsed = K7DoctorAspmAndCanaryService.ParseWheaXml(raw);
        Check(parsed.Events.Length == 2, "W10 K7: concatenated wevtutil XML yields 2 unique WHEA events");
        Check(parsed.DuplicateRecordIds == 1, "W10 K7: duplicate EventRecordID deduplicated");
        Check(parsed.IgnoredNonWhea == 1, "W10 K7: non-WHEA provider ignored");
        Check(parsed.IgnoredOtherEventIds == 1, "W10 K7: unrelated WHEA EventID ignored");
        Check(parsed.Events[0].Bdfs.Length == 1 && parsed.Events[0].Bdfs[0] == "0000:02:00.0", "W10 K7: extracts BDF from PrimaryDeviceName");
        Check(parsed.Events[1].Bdfs.Length == 1 && parsed.Events[1].Bdfs[0] == "0000:02:00.0", "W10 K7: synthesizes BDF from Segment/Bus/Device/Function");
        Check(parsed.Events.Sum(e => e.EcrcCount) == 160, "W10 K7: sums ECRC counts across events");
        Check(parsed.Events[0].TimestampUtc == "2027-01-02T04:15:00.123456Z", "W10 K7: normalizes 7-digit FILETIME fractional seconds to UTC microseconds");

        // target_bdf filtering
        string otherBdf = W10WheaEventXml(recordId: 14, primaryDevice: "0000:05:00.0");
        K7WheaParseResult filtered = K7DoctorAspmAndCanaryService.ParseWheaXml("<Events>" + ev1 + otherBdf + "</Events>", true, "0000:02:00.0");
        Check(filtered.Events.Length == 1 && filtered.IgnoredOtherBdf == 1, "W10 K7: filters out unrelated PCI BDF");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("<Events/>", true, "bad-bdf"))?.Code == "WHEA_BAD_BDF",
            "W10 K7: rejects invalid target_bdf");

        // UTF-16LE BOM, UTF-16BE BOM, UTF-8 BOM XML payloads
        string wrappedEv = "<Events>" + W10WheaEventXml(recordId: 50, systemTime: "2027-01-02T04:15:00.5Z") + "</Events>";
        byte[] xmlUtf16Le = W10WithBom(new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(false, false, true), wrappedEv);
        byte[] xmlUtf16Be = W10WithBom(new byte[] { 0xFE, 0xFF }, new UnicodeEncoding(true, false, true), wrappedEv);
        byte[] xmlUtf8Bom = W10WithBom(new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false, true), wrappedEv);
        Check(K7DoctorAspmAndCanaryService.ParseWheaXml(xmlUtf16Le).Events[0].EventRecordId == 50, "W10 K7: parses UTF-16LE BOM XML");
        Check(K7DoctorAspmAndCanaryService.ParseWheaXml(xmlUtf16Be).Events[0].EventRecordId == 50, "W10 K7: parses UTF-16BE BOM XML");
        Check(K7DoctorAspmAndCanaryService.ParseWheaXml(xmlUtf8Bom).Events[0].EventRecordId == 50, "W10 K7: parses UTF-8 BOM XML");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x3C }))?.Code == "XML_UNSUPPORTED_ENCODING",
            "W10 K7: rejects UTF-32 XML BOM");

        // PowerShell 5.1 BOM-encoded powercfg payloads!
        string pwrTxt = W10SamplePowercfg("0x00000002", "0x00000001");
        byte[] pwrUtf16Le = W10WithBom(new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(false, false, false), pwrTxt);
        byte[] pwrUtf16Be = W10WithBom(new byte[] { 0xFE, 0xFF }, new UnicodeEncoding(true, false, false), pwrTxt);
        byte[] pwrUtf8Bom = W10WithBom(new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false, false), pwrTxt);
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(pwrUtf16Le).AcPolicyHex == "0x2" &&
              K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(pwrUtf16Le).PcieAspmState == "l0s_l1",
            "W10 K7: parses UTF-16LE BOM (FF FE) powercfg ASPM 0x2");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(pwrUtf16Be).AcPolicyHex == "0x2" &&
              K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(pwrUtf16Be).DcPolicyHex == "0x1",
            "W10 K7: parses UTF-16BE BOM (FE FF) powercfg ASPM 0x2");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(pwrUtf8Bom).AcPolicyHex == "0x2",
            "W10 K7: parses UTF-8 BOM (EF BB BF) powercfg ASPM 0x2");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAc(W10SamplePowercfg("0x00000000")).PcieAspmState == "disabled",
            "W10 K7: parses powercfg ASPM 0x0 disabled");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAc(W10SamplePowercfg("0x00000001")).PcieAspmState == "l1",
            "W10 K7: parses powercfg ASPM 0x1 l1");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAc("garbage").AcPolicyHex == "unknown",
            "W10 K7: parses garbage powercfg as unknown");
        Check(K7DoctorAspmAndCanaryService.ParsePowercfgAspmAc(null).PcieAspmState == "unknown",
            "W10 K7: parses null powercfg as unknown");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParsePowercfgAspmAcBytes(new byte[] { 0xFF, 0xFE, 0x00, 0x00 }))?.Code == "POWERCFG_UNSUPPORTED_ENCODING",
            "W10 K7: rejects UTF-32 powercfg BOM");

        // Reject wevtutil /f:text bogus-Z formats & non-XML
        string bogusText = "Event[0]:\n  Log Name: System\n  Source: Microsoft-Windows-WHEA-Logger\n  Date: 2027-01-02T01:15:00.1234567Z\n  Event ID: 17\n";
        var exText = W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(bogusText));
        Check(exText != null && exText.Code == "WEVTUTIL_TEXT_FORMAT_REJECTED" && exText.Message.Contains("/f:xml"),
            "W10 K7: rejects wevtutil /f:text bogus-Z format with /f:xml guidance");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("Date: 2027-01-02T04:15:00Z\nEvent ID: 17"))?.Code == "WEVTUTIL_TEXT_FORMAT_REJECTED",
            "W10 K7: rejects embedded Date: ...Z text line");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("2027-01-02T04:15:00Z random log line"))?.Code == "WEVTUTIL_NOT_XML",
            "W10 K7: rejects non-XML log text");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("   "))?.Code == "WEVTUTIL_EMPTY_INPUT",
            "W10 K7: rejects empty WHEA input");

        // Timestamp validation
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(W10WheaEventXml(systemTime: "2027-01-02T04:15:00")))?.Code == "WHEA_NON_UTC_OR_BAD_TIMESTAMP",
            "W10 K7: rejects naive SystemTime without Z");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(W10WheaEventXml(systemTime: "2027-01-02T04:15:00-05:00")))?.Code == "WHEA_NON_UTC_OFFSET",
            "W10 K7: rejects non-UTC offset SystemTime");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(W10WheaEventXml(systemTime: "2027-02-30T04:15:00Z")))?.Code == "WHEA_INVALID_CALENDAR_TIME",
            "W10 K7: rejects invalid calendar date Feb 30");

        // XML security bombs (DTD / XXE / entity expansion / stylesheet / ATTLIST / depth / NUL / encoding)
        string billionLaughs = "<?xml version=\"1.0\"?><!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol1 \"&lol;&lol;\">]><Events><Event>&lol1;</Event></Events>";
        string xxe = "<!DOCTYPE Events [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><Events>" + W10WheaEventXml(primaryDevice: "&xxe;") + "</Events>";
        string customEnt = "<Events>" + W10WheaEventXml(primaryDevice: "&evil;") + "</Events>";
        string stylesheet = "<?xml-stylesheet type=\"text/xsl\" href=\"http://evil.invalid/x.xsl\"?><Events/>";
        string attlist = "<!ATTLIST Event foo CDATA #IMPLIED><Events/>";
        string deepXml = "<Events>" + string.Concat(Enumerable.Repeat("<A>", 70)) + string.Concat(Enumerable.Repeat("</A>", 70)) + "</Events>";
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(billionLaughs))?.Code == "XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
            "W10 K7: blocks billion-laughs DTD bomb");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(xxe))?.Code == "XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
            "W10 K7: blocks XXE external entity");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(customEnt))?.Code == "XML_SECURITY_CUSTOM_ENTITY_FORBIDDEN",
            "W10 K7: blocks custom XML entity reference");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(stylesheet))?.Code == "XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
            "W10 K7: blocks xml-stylesheet processing instruction");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(attlist))?.Code == "XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
            "W10 K7: blocks ATTLIST declaration");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(deepXml))?.Code == "XML_DEPTH_LIMIT_EXCEEDED",
            "W10 K7: blocks XML nesting deeper than 64");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml(Encoding.ASCII.GetBytes("<Events>\0</Events>")))?.Code == "XML_EMBEDDED_NUL",
            "W10 K7: rejects embedded NUL byte without UTF-16 BOM");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><Events/>"))?.Code == "XML_UNSUPPORTED_ENCODING",
            "W10 K7: rejects ISO-8859-1 XML encoding");
        Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.ParseWheaXml("<NotEvents/>"))?.Code == "WEVTUTIL_UNEXPECTED_ROOT",
            "W10 K7: rejects unexpected XML root element");

        // Correlation modes + PowerShell 5.1 remediation hygiene (NO '&&'!)
        var burstSb = new StringBuilder();
        for (int i = 0; i < 97; i++)
            burstSb.Append(W10WheaEventXml(recordId: 200 + i, systemTime: string.Format("2027-01-02T04:15:00.{0:D3}Z", i), ecrcCount: i == 0 ? 1 : 0));
        K7AspmWheaCorrelationResult resCold = K7DoctorAspmAndCanaryService.CorrelateAspmAndWheaBytes(
            Encoding.UTF8.GetBytes(burstSb.ToString()),
            powercfgOutputBytes: pwrUtf16Le,
            gpuBdf: "0000:02:00.0",
            sessionStartUtc: "2027-01-02T04:15:00Z",
            baselineHistoricalCorrected: 4868,
            measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(resCold.Measured && resCold.AerWhea.Classification == "cold_ramp_benign", "W10 K7: Dell T2 burst classifies as cold_ramp_benign");
        Check(resCold.AerWhea.CorrectedTotal == 4965 && resCold.AerWhea.PeakBurstPerSec == 97.0 && resCold.AerWhea.SteadyRatePerSec == 0.0,
            "W10 K7: cold-ramp burst totals, peak, and steady decay match reference");
        Check(resCold.Win11AspmAcWheaRisk && resCold.AerWhea.ColdRampAttributedToAspm && !resCold.MutatedSystem,
            "W10 K7: attributes cold-ramp burst to ASPM AC=0x2 read-only");
        Check(resCold.Findings[0].Code == "WIN11_ASPM_AC_0X2_WHEA17_COLD_RAMP", "W10 K7: emits WIN11_ASPM_AC_0X2_WHEA17_COLD_RAMP");
        Check(!resCold.OptionalUserRemediationCommand.Contains("&&") && resCold.OptionalUserRemediationCommand.Contains(";"),
            "W10 K7: OptionalUserRemediationCommand uses PS 5.1 semicolon, zero &&");
        Check(resCold.Findings.All(f => !f.Remediation.Contains("&&")),
            "W10 K7: cold-ramp finding remediation contains zero &&");

        var susSb = new StringBuilder();
        for (int i = 0; i < 120; i++)
            susSb.Append(W10WheaEventXml(recordId: 500 + i, systemTime: string.Format("2027-01-02T04:15:{0:D2}.{1:D3}Z", 50 + (i / 12), (i % 12) * 50 + 50)));
        K7AspmWheaCorrelationResult resSus = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            susSb.ToString(), powercfgOutput: W10SamplePowercfg("0x00000002"), measurementEndUtc: "2027-01-02T04:16:00Z");
        Check(resSus.AerWhea.Classification == "sustained_corrected" && resSus.AerWhea.SteadyRatePerSec == 12.0 &&
              resSus.Findings[0].Severity == "warn" && !resSus.Findings[0].Remediation.Contains("&&"),
            "W10 K7: sustained corrected 12/s emits warn without &&");

        K7AspmWheaCorrelationResult resFatal = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            W10WheaEventXml(eventId: 18, recordId: 900), powercfgOutput: W10SamplePowercfg("0x00000000"));
        Check(resFatal.AerWhea.Classification == "uncorrected_fatal" && resFatal.AerWhea.UncorrectedTotal == 1 &&
              resFatal.Findings[0].Severity == "critical",
            "W10 K7: EventID=18 classifies uncorrected_fatal critical");

        K7AspmWheaCorrelationResult resFatal17 = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            W10WheaEventXml(eventId: 17, recordId: 901, severity: "Fatal"), aspmAcOverride: "0x0");
        Check(resFatal17.AerWhea.Classification == "uncorrected_fatal", "W10 K7: EventID=17 marked Fatal classifies uncorrected_fatal");

        K7AspmWheaCorrelationResult resClean = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", powercfgOutput: W10SamplePowercfg("0x00000000"));
        Check(resClean.AerWhea.Classification == "clean" && !resClean.Win11AspmAcWheaRisk && resClean.Findings.Length == 0,
            "W10 K7: clean ASPM 0x0 produces zero findings");

        K7AspmWheaCorrelationResult resAdv = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", powercfgOutput: W10SamplePowercfg("0x00000002"));
        Check(resAdv.AerWhea.Classification == "clean" && resAdv.Findings[0].Code == "WIN11_ASPM_AC_0X2_ADVISORY",
            "W10 K7: clean ASPM 0x2 emits advisory");

        // NOT_MEASURED & Idle vs Active delta
        K7AspmWheaCorrelationResult resUnmeasured = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(null, powercfgOutput: W10SamplePowercfg("0x00000002"));
        Check(!resUnmeasured.Measured && resUnmeasured.AerWhea.Classification == "NOT_MEASURED" && resUnmeasured.DeltaStatus == "NOT_MEASURED",
            "W10 K7: missing WHEA XML reports NOT_MEASURED");

        string idleXml = "<Events>" + W10WheaEventXml(eventId: 17, recordId: 1) + "</Events>";
        string activeXml = "<Events>" + W10WheaEventXml(eventId: 17, recordId: 1) +
                           W10WheaEventXml(eventId: 17, recordId: 2) +
                           W10WheaEventXml(eventId: 17, recordId: 3) +
                           W10WheaEventXml(eventId: 17, recordId: 4) + "</Events>";
        K7AspmWheaCorrelationResult resDelta = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(
            null, powercfgOutput: W10SamplePowercfg("0x00000002"), idleWheaXml: idleXml, activeWheaXml: activeXml);
        Check(resDelta.DeltaStatus == "MEASURED" && resDelta.IdleCorrectedCount == 1 &&
              resDelta.ActiveCorrectedCount == 4 && resDelta.ActiveMinusIdleDelta == 3,
            "W10 K7: idle vs active WHEA Event 17 delta computes exact delta=3");
    }

    // =========================================================================
    // Part 1B — K7 cmd.exe Trailing-Space Env Guard, NEO Cache & Reparse Guards
    // =========================================================================

    static void CheckTrackW10K7CacheTrailingSpaceAndJunctions()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "arcane_w10_k7_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try {
            string cacheDir = Path.Combine(tmp, "neo_cache");
            var okRes = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                cacheDir: cacheDir,
                env: new Dictionary<string, string> { ["NEO_CACHE_PERSISTENT"] = "1" },
                allowedRoots: new[] { tmp },
                isContainer: false,
                isNtMode: true,
                winAttrsFn: _ => null);
            Check(okRes.SafePath && okRes.Status == "ok" && okRes.NeoCacheDirWritable && !okRes.ColdLoadRisk,
                "W10 K7: valid writable NEO_CACHE_DIR passes with status ok");
            Check(Directory.GetFileSystemEntries(cacheDir).Length == 0,
                "W10 K7: cache write probe leaves zero temporary files");

            // cmd.exe trailing-space env footgun detection + SYCL_CACHE_PERSISTENT=1 in L0-V2
            var trailEnv = new Dictionary<string, string> {
                ["NEO_CACHE_DIR"] = cacheDir + "  ",
                ["SYCL_CACHE_PERSISTENT"] = "1 ",
                ["NEO_CACHE_PERSISTENT"] = "1 ",
                ["UR_LOADER_USE_LEVEL_ZERO_V2"] = "1\t",
                ["NEO_API_TOKEN"] = "sk-supersecret12345 "
            };
            var trailIssues = K7DoctorAspmAndCanaryService.DetectTrailingWhitespaceEnvIssues(trailEnv);
            Check(trailIssues.Length == 5, "W10 K7: detects trailing whitespace in NEO_CACHE_DIR, SYCL_CACHE_PERSISTENT, and UR/NEO vars");
            Check(trailIssues.Any(t => t.VariableName == "NEO_CACHE_DIR" && t.TrailingWhitespaceLength == 2),
                "W10 K7: reports exact trailing space count for NEO_CACHE_DIR");
            Check(trailIssues.Any(t => t.VariableName == "SYCL_CACHE_PERSISTENT" && t.TrailingWhitespaceLength == 1),
                "W10 K7: reports exact trailing space count for SYCL_CACHE_PERSISTENT");
            Check(trailIssues.Any(t => t.VariableName == "NEO_API_TOKEN" && t.RawValueRedacted == "[REDACTED]"),
                "W10 K7: redacts secret env variable values in trailing-space issues");

            var l0v2Res = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                cacheDir: cacheDir,
                env: trailEnv,
                allowedRoots: new[] { tmp },
                isContainer: false,
                autoFix: false,
                isNtMode: true,
                winAttrsFn: _ => null);
            Check(l0v2Res.Status == "fail" && l0v2Res.SyclL0V2CrashRisk,
                "W10 K7: flags SYCL_CACHE_PERSISTENT='1 ' under L0-V2='1\\t' as crash risk");
            Check(l0v2Res.Findings.Any(f => f.Message.Contains("22853")),
                "W10 K7: references intel/llvm#22853");
            Check(l0v2Res.Findings.Any(f => f.Code == "CMD_TRAILING_SPACE_ENV") &&
                  l0v2Res.Findings.All(f => !f.Remediation.Contains("&&")),
                "W10 K7: trailing-space remediation emits no && for PS 5.1");

            var containerRes = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                cacheDir: cacheDir,
                env: new Dictionary<string, string> { ["SYCL_CACHE_PERSISTENT"] = "1" },
                allowedRoots: new[] { tmp },
                isContainer: true,
                autoFix: true,
                isNtMode: true,
                winAttrsFn: _ => null);
            Check(containerRes.Status == "warn" && containerRes.SyclReadonlyContainerCrashRisk &&
                  containerRes.UnsetEnvVars.Contains("SYCL_CACHE_PERSISTENT") &&
                  containerRes.SetEnvVars["NEO_CACHE_PERSISTENT"] == "1",
                "W10 K7: autoFix recommends unsetting SYCL_CACHE_PERSISTENT and enabling NEO_CACHE_PERSISTENT=1");

            // Junction / FILE_ATTRIBUTE_REPARSE_POINT detection
            var juncRes = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                cacheDir: @"C:\Users\alice\AppData\Local\junction\neo_cache",
                env: new Dictionary<string, string> { ["LOCALAPPDATA"] = @"C:\Users\alice\AppData\Local", ["NEO_CACHE_PERSISTENT"] = "1" },
                allowedRoots: new[] { @"C:\Users\alice\AppData\Local" },
                isNtMode: true,
                winAttrsFn: p => p.Replace('\\', '/').ToLowerInvariant().EndsWith("/junction")
                    ? (int?)(K7DoctorConstants.FileAttributeReparsePoint | 0x10)
                    : 0x10);
            Check(!juncRes.SafePath && juncRes.Status == "fail" && (juncRes.Error ?? "").Contains("REPARSE"),
                "W10 K7: rejects Windows NTFS junction via FILE_ATTRIBUTE_REPARSE_POINT");

            // NTFS reserved names, ADS, traversal, UNC, URL, device paths, bare roots
            string[] badPaths = {
                Path.Combine(tmp, "CON"),
                Path.Combine(tmp, "prn.cache"),
                Path.Combine(tmp, "AUX"),
                Path.Combine(tmp, "nul"),
                Path.Combine(tmp, "COM1"),
                Path.Combine(tmp, "COM\u00B9"),
                Path.Combine(tmp, "lpt9.foo"),
                Path.Combine(tmp, "CONIN$"),
                Path.Combine(tmp, "neo:stream"),
                Path.Combine(tmp, "trailing."),
                Path.Combine(tmp, "trailing "),
                Path.Combine(tmp, "sub", "..", "escape"),
                tmp + Path.DirectorySeparatorChar + "bad\0dir",
                @"\\server\share\neo_cache",
                @"\\?\C:\tmp\neo_cache",
                "file:///tmp/neo_cache",
                "/etc/arcane/neo_cache",
                "/var",
                "/",
                tmp
            };
            foreach (string bp in badPaths) {
                var br = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                    cacheDir: bp,
                    env: new Dictionary<string, string> { ["NEO_CACHE_PERSISTENT"] = "1" },
                    allowedRoots: new[] { tmp },
                    probeWrite: false,
                    isNtMode: true,
                    winAttrsFn: _ => null);
                Check(!br.SafePath && br.Status == "fail", "W10 K7: rejects unsafe cache path " + bp.Replace("\0", "\\0"));
            }

            // NTFS reserved helper edge cases & DefaultNeoCacheDir
            foreach (string rsv in new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$", "COM1", "COM9", "LPT1", "LPT9", "COM\u00B2", "LPT\u00B3", "con.txt", "nul . " }) {
                Check(K7DoctorAspmAndCanaryService.IsNtfsReservedName(rsv), "W10 K7: identifies NTFS reserved name " + rsv.Replace('\u00B2', '2').Replace('\u00B3', '3'));
            }
            Check(!K7DoctorAspmAndCanaryService.IsNtfsReservedName("CONSOLE") && !K7DoctorAspmAndCanaryService.IsNtfsReservedName("COM10") && !K7DoctorAspmAndCanaryService.IsNtfsReservedName("neo_cache"),
                "W10 K7: allows non-reserved directory names");
            Check(K7DoctorAspmAndCanaryService.DefaultNeoCacheDir(new Dictionary<string, string> { ["LOCALAPPDATA"] = @"C:\Users\alice\AppData\Local" }, true).EndsWith(@"Arcane\neo_cache", StringComparison.Ordinal),
                "W10 K7: DefaultNeoCacheDir resolves Windows LOCALAPPDATA path");
            Check(K7DoctorAspmAndCanaryService.DefaultNeoCacheDir(new Dictionary<string, string> { ["XDG_CACHE_HOME"] = "/home/alice/.cache" }, false).EndsWith("arcane/neo_cache", StringComparison.Ordinal),
                "W10 K7: DefaultNeoCacheDir resolves POSIX XDG_CACHE_HOME path");
            Check(K7DoctorAspmAndCanaryService.NormalizeBdf("PCI 02:00.0") == "0000:02:00.0" &&
                  K7DoctorAspmAndCanaryService.NormalizeBdf("0001:AF:1F.7") == "0001:af:1f.7" &&
                  K7DoctorAspmAndCanaryService.NormalizeBdf("invalid") == null,
                "W10 K7: NormalizeBdf normalizes short/full BDF and rejects invalid");
            Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", aspmAcOverride: "0x9"))?.Code == "ASPM_BAD_POLICY",
                "W10 K7: rejects invalid ASPM override 0x9");
            Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", steadyWindowS: 0.0))?.Code == "WHEA_BAD_WINDOW",
                "W10 K7: rejects zero steadyWindowS");
            Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", steadyWindowS: double.NaN))?.Code == "WHEA_BAD_WINDOW",
                "W10 K7: rejects NaN steadyWindowS");
            Check(W10Catch<K7WheaParseException>(() => K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea("<Events/>", baselineHistoricalCorrected: -1))?.Code == "WHEA_BAD_BASELINE",
                "W10 K7: rejects negative baseline historical count");
            string recDeltaXml = "<Events>" + W10WheaEventXml(recordId: 100) + W10WheaEventXml(recordId: 101) + W10WheaEventXml(recordId: 105) + "</Events>";
            var recDelta = K7DoctorAspmAndCanaryService.CorrelateAspmAndWhea(recDeltaXml, aspmAcOverride: "0x0", baselineMaxRecordId: 100);
            Check(recDelta.AerWhea.FaultDeltaSession == 2 && recDelta.AerWhea.CorrectedTotal == 3,
                "W10 K7: baselineMaxRecordId computes session delta=2 while retaining total=3");

            var winSysRes = K7DoctorAspmAndCanaryService.ValidateNeoCacheGuard(
                cacheDir: @"C:\Windows\Temp\neo_cache",
                allowedRoots: new[] { @"C:\Windows" },
                probeWrite: false,
                isNtMode: true,
                winAttrsFn: _ => null);
            Check(!winSysRes.SafePath && winSysRes.Status == "fail", "W10 K7: rejects C:\\Windows system root");
        } finally {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // =========================================================================
    // Part 1C — K7 8x DPAS Canary (#31828) & arcane.doctor.v2 Schema Gate
    // =========================================================================

    static void CheckTrackW10K7CanaryDigestsAndDoctorV2Schema()
    {
        // 8x identical canary digests
        string goodDigest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        string[] eightGood = Enumerable.Repeat(goodDigest, 8).ToArray();
        eightGood[3] = goodDigest.ToUpperInvariant().Replace("SHA256:", "sha256:");
        var dOk = K7DoctorAspmAndCanaryService.VerifyDpasCanaryDigests(eightGood);
        Check(dOk.Valid && dOk.DigestCount == 8 && dOk.UniqueDigestCount == 1, "W10 K7: 8x identical DPAS canary digests pass");

        var dSeven = K7DoctorAspmAndCanaryService.VerifyDpasCanaryDigests(Enumerable.Repeat(goodDigest, 7).ToArray());
        Check(!dSeven.Valid && dSeven.ErrorCode == "DPAS_CANARY_COUNT_MISMATCH", "W10 K7: 7x canary digests rejected");

        string[] eightMismatch = Enumerable.Repeat(goodDigest, 8).ToArray();
        eightMismatch[5] = "sha256:ff23456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var dBad = K7DoctorAspmAndCanaryService.VerifyDpasCanaryDigests(eightMismatch);
        Check(!dBad.Valid && dBad.ErrorCode == "DPAS_CANARY_DIGEST_MISMATCH" && dBad.UniqueDigestCount == 2,
            "W10 K7: mutated 8x DPAS canary digest flags mismatch (#31828)");

        string[] eightBadFmt = Enumerable.Repeat(goodDigest + " ", 8).ToArray();
        Check(K7DoctorAspmAndCanaryService.VerifyDpasCanaryDigests(eightBadFmt).ErrorCode == "DPAS_CANARY_DIGEST_INVALID",
            "W10 K7: trailing whitespace in canary digest rejected");

        // Valid Battlemage receipts + "N/A" -> null projection
        foreach (var pair in new[] { Tuple.Create("bmg_g31", 32), Tuple.Create("bmg_g31", 20), Tuple.Create("bmg_g21", 20), Tuple.Create("bmg_g21", 16) }) {
            string rcpt = W10ValidCanaryJson(pair.Item1, pair.Item2).Replace("2850", "\"N/A\"");
            var res = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(
                rcpt, new K7CanaryOptions { RequireBattlemage = true }, eightGood);
            var xmxProj = (Dictionary<string, object>)res.DoctorV2Canaries["xmx_probe"];
            Check(res.ReceiptValid && res.GatePassed && res.CanaryDigestsVerified && xmxProj["clock_mhz_after_warmup"] == null,
                "W10 K7: valid " + pair.Item1 + "/" + pair.Item2 + " canary passes and maps N/A -> null");
        }

        // Skipped canary requires strict "N/A"
        string skippedOk = "{\"arch_target\":\"bmg_g21\",\"xe_core_count\":20," +
            "\"xmx_probe\":{\"status\":\"skipped\",\"warmup_iters\":0,\"selected_path\":\"unknown\",\"xmx_tflops_est\":\"N/A\",\"dp4a_tflops_est\":\"N/A\",\"clock_mhz_after_warmup\":\"N/A\"}," +
            "\"dpas_determinism\":{\"status\":\"skipped\",\"iterations\":0,\"reg_src0_mismatches\":0,\"null_src0_mismatches\":0,\"unique_output_hashes\":0,\"attribution\":\"skipped\",\"max_abs_drift\":\"N/A\"}}";
        var skRes = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(skippedOk);
        Check(skRes.ReceiptValid && !skRes.GatePassed && ((Dictionary<string, object>)skRes.DoctorV2Canaries["xmx_probe"])["xmx_tflops_est"] == null,
            "W10 K7: skipped canary with strict N/A validates cleanly");
        var skBad = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(skippedOk.Replace("\"xmx_tflops_est\":\"N/A\"", "\"xmx_tflops_est\":0.0"));
        Check(!skBad.ReceiptValid, "W10 K7: skipped canary fabricating 0.0 fails closed");

        // Strict JSON rejects NaN / Infinity / -Infinity / duplicate keys
        Check(W10Throws<K7JsonValidationException>(() => K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson("{\"xmx_probe\":{\"xmx_tflops_est\":NaN}}")),
            "W10 K7: rejects JSON NaN");
        Check(W10Throws<K7JsonValidationException>(() => K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson("{\"xmx_probe\":{\"xmx_tflops_est\":Infinity}}")),
            "W10 K7: rejects JSON Infinity");
        Check(W10Throws<K7JsonValidationException>(() => K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson("{\"xmx_probe\":{\"xmx_tflops_est\":-Infinity}}")),
            "W10 K7: rejects JSON -Infinity");
        Check(W10Throws<K7JsonValidationException>(() => K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson("{\"arch_target\":\"bmg_g31\",\"arch_target\":\"bmg_g21\"}")),
            "W10 K7: rejects duplicate JSON keys");
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("18.2", "\"NaN\"")).ReceiptValid,
            "W10 K7: rejects string 'NaN' metric");

        // Cold vs warm, XMX speedup, TFLOPS formula, warmup count
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("\"cold_t_ms\":0.0042", "\"cold_t_ms\":0.002").Replace("\"warm_t_ms\":0.001653", "\"warm_t_ms\":0.003")).ReceiptValid,
            "W10 K7: rejects warm > 1.25 * cold");
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("\"dp4a_tflops_est\":18.2", "\"dp4a_tflops_est\":100.0")).ReceiptValid,
            "W10 K7: rejects XMX <= 2x DP4a");
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("\"xmx_tflops_est\":162.4", "\"xmx_tflops_est\":300.0")).ReceiptValid,
            "W10 K7: rejects XMX TFLOPS disagreeing with t_xmx_ms");
        var wuRes = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("\"warmup_iters\":2", "\"warmup_iters\":1").Replace("\"iterations\":8", "\"iterations\":4"));
        Check(!wuRes.ReceiptValid && wuRes.Errors.Length >= 2, "W10 K7: rejects insufficient warmup and DPAS iterations");

        // #31828 EU defect attribution + tamper + drift + odd core count
        string defectJson = W10ValidCanaryJson("bmg_g31", 20)
            .Replace("\"status\":\"pass\",\"iterations\":8,\"reg_src0_mismatches\":0,\"null_src0_mismatches\":0,\"unique_output_hashes\":1,\"first_divergent_iter\":null,\"first_divergent_eu_wg\":null,\"attribution\":\"ok\",\"max_abs_drift\":0.0",
                     "\"status\":\"fail\",\"iterations\":8,\"reg_src0_mismatches\":4,\"null_src0_mismatches\":0,\"unique_output_hashes\":2,\"first_divergent_iter\":3,\"first_divergent_eu_wg\":\"wg=412,eu=77\",\"attribution\":\"suspected_eu_reg_acc_defect\",\"max_abs_drift\":0.25");
        var defRes = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(defectJson);
        Check(defRes.ReceiptValid && !defRes.GatePassed && defRes.EuDefect31828Detected &&
              defRes.Findings.Any(f => f.Code == "DPAS_EU_REG_ACC_DEFECT_31828" && f.Remediation.Contains("ARC_DPAS_ZERO_ACC=1")),
            "W10 K7: detects #31828 EU defect with ARC_DPAS_ZERO_ACC=1 remediation");
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(defectJson.Replace("\"status\":\"fail\",\"iterations\":8", "\"status\":\"pass\",\"iterations\":8").Replace("suspected_eu_reg_acc_defect", "ok")).ReceiptValid,
            "W10 K7: catches tampered pass receipt hiding mismatches");
        Check(!K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson().Replace("\"max_abs_drift\":0.0", "\"max_abs_drift\":0.0001")).ReceiptValid,
            "W10 K7: rejects non-zero max_abs_drift on pass");
        Check(K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(W10ValidCanaryJson("bmg_g21", 32)).Findings.Any(f => f.Code == "CANARY_UNEXPECTED_XE_CORE_COUNT"),
            "W10 K7: warns on unexpected Xe core count for bmg_g21");

        // Embedded 8x mismatch inside canary receipt fails closed
        string embeddedMismatch = W10ValidCanaryJson(extraDpasFields: ",\"canary_digests\":[\"" + string.Join("\",\"", eightMismatch) + "\"]");
        var embRes = K7DoctorAspmAndCanaryService.ValidateCanaryReceiptJson(embeddedMismatch);
        Check(!embRes.GatePassed && embRes.EuDefect31828Detected && embRes.CanaryDigestsChecked && !embRes.CanaryDigestsVerified,
            "W10 K7: embedded mismatched 8x canary_digests fails gate and flags #31828");

        // arcane.doctor.v2 schema gate + ASCII serialization + secret/email redaction
        var valOk = K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json("Arc-B70-Z\u00FCrich-\u6D4B\u8BD5"));
        Check(valOk.Valid && valOk.SchemaVersion == "arcane.doctor.v2", "W10 K7: valid arcane.doctor.v2 report passes built-in gate");
        string asciiOut = K7DoctorAspmAndCanaryService.SerializeAsciiJson(new Dictionary<string, object> { ["host"] = valOk.EchoHostname });
        Check(asciiOut.All(c => c <= 0x7F) && asciiOut.Contains("\\u00fc"), "W10 K7: SerializeAsciiJson emits pure ASCII with \\uXXXX escapes");

        // Negative doctor v2 cases
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json(capExit: 0)).Valid, "W10 K7: rejects cap_refusal_exit_code=0");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json(aspmAc: "0x9")).Valid, "W10 K7: rejects invalid ASPM 0x9");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("\"bdf\":\"0000:02:00.0\"", "\"bdf\":\"02:00.0\"")).Valid,
            "W10 K7: rejects short PCI BDF without domain");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("\"openvino_conflict_194267\":false", "\"other\":false")).Valid,
            "W10 K7: rejects missing openvino_conflict_194267");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("\"findings\":[]", "\"findings\":[],\"extra\":true")).Valid,
            "W10 K7: rejects unexpected additionalProperty");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("32.0.101.8976", "32.0.101.9261").Replace("\"whql_9261_verified\":false,\"beta_9261_collision_risk\":false", "\"whql_9261_verified\":true,\"beta_9261_collision_risk\":true")).Valid,
            "W10 K7: rejects contradictory 9261 WHQL + beta collision risk");

        // Explicit Draft 2020-12 schema validation
        string miniSchema = "{\"type\":\"object\",\"required\":[\"schema_version\",\"host\"],\"properties\":{\"schema_version\":{\"const\":\"arcane.doctor.v2\"},\"host\":{\"$ref\":\"#/$defs/host\"}},\"$defs\":{\"host\":{\"type\":\"object\",\"required\":[\"hostname\"],\"additionalProperties\":false,\"properties\":{\"hostname\":{\"type\":\"string\",\"minLength\":1},\"win11_aspm_ac_setting\":{\"enum\":[null,\"0x0\",\"0x1\",\"0x2\"]}}}}}";
        Check(K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson("{\"schema_version\":\"arcane.doctor.v2\",\"host\":{\"hostname\":\"T2\",\"win11_aspm_ac_setting\":\"0x2\"}}", miniSchema).Valid,
            "W10 K7: explicit Draft 2020-12 $ref schema accepts valid payload");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson("{\"schema_version\":\"arcane.doctor.v2\",\"host\":{\"hostname\":\"T2\",\"win11_aspm_ac_setting\":\"0x9\"}}", miniSchema).Valid,
            "W10 K7: explicit Draft 2020-12 schema rejects invalid enum");

        // Email PII & secret key redaction
        string piiJson = W10ValidDoctorV2Json().Replace("\"findings\":[]", "\"findings\":[{\"message\":\"contact alice@example.com with sk-1234567890abcdef1234567890\",\"api_key\":\"secretvalue123\"}]");
        var piiRes = K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(piiJson);
        var fList = (List<object>)piiRes.RedactedReport["findings"];
        var f0 = (Dictionary<string, object>)fList[0];
        Check(((string)f0["message"]).Contains("[REDACTED_EMAIL]") && !((string)f0["message"]).Contains("alice@example.com") &&
              !((string)f0["message"]).Contains("sk-1234567890abcdef1234567890") && (string)f0["api_key"] == "[REDACTED]",
            "W10 K7: redacts email PII, inline bearer/sk tokens, and secret keys");

        // Strict JSON bytes (UTF-8 BOM & invalid UTF-8) + advanced Draft 2020-12 keywords
        byte[] bomJson = W10WithBom(new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false, true), "{\"ok\":true}");
        Check((bool)((Dictionary<string, object>)K7DoctorAspmAndCanaryService.ParseStrictJsonBytes(bomJson))["ok"],
            "W10 K7: ParseStrictJsonBytes accepts UTF-8 BOM JSON");
        Check(W10Catch<K7JsonValidationException>(() => K7DoctorAspmAndCanaryService.ParseStrictJsonBytes(new byte[] { 0xFF, 0xFE, 0xFD }))?.Code == "JSON_BAD_UTF8",
            "W10 K7: ParseStrictJsonBytes rejects invalid UTF-8 bytes");

        var advSchema = (Dictionary<string, object>)K7DoctorAspmAndCanaryService.ParseStrictJson(
            "{\"type\":\"object\",\"minProperties\":2,\"properties\":{" +
                "\"id\":{\"type\":\"string\",\"format\":\"uuid\"}," +
                "\"day\":{\"type\":\"string\",\"format\":\"date\"}," +
                "\"score\":{\"type\":\"number\",\"exclusiveMinimum\":0,\"exclusiveMaximum\":10}," +
                "\"tags\":{\"type\":\"array\",\"uniqueItems\":true,\"items\":{\"type\":\"string\"}}," +
                "\"kind\":{\"type\":\"string\"}," +
                "\"val\":{\"type\":\"integer\"}" +
            "},\"patternProperties\":{\"^x_\":{\"type\":\"boolean\"}}," +
            "\"allOf\":[{\"not\":{\"required\":[\"forbidden\"]}}]," +
            "\"anyOf\":[{\"required\":[\"id\"]},{\"required\":[\"day\"]}]," +
            "\"oneOf\":[{\"properties\":{\"kind\":{\"const\":\"a\"}}},{\"properties\":{\"kind\":{\"const\":\"b\"}}}]," +
            "\"if\":{\"properties\":{\"kind\":{\"const\":\"a\"}}},\"then\":{\"properties\":{\"val\":{\"minimum\":5}}},\"else\":{\"properties\":{\"val\":{\"maximum\":4}}}}");
        var advGood = (Dictionary<string, object>)K7DoctorAspmAndCanaryService.ParseStrictJson(
            "{\"id\":\"8680e2b1-0000-0000-0200-000000000000\",\"day\":\"2027-01-02\",\"score\":5.5,\"tags\":[\"a\",\"b\"],\"kind\":\"a\",\"val\":7,\"x_flag\":true}");
        Check(K7DoctorAspmAndCanaryService.ValidateAgainstSchema(advGood, advSchema).Length == 0,
            "W10 K7: Draft 2020-12 validator accepts payload satisfying allOf/anyOf/oneOf/not/if-then-else/uuid/date/uniqueItems");
        var advBadUuid = (Dictionary<string, object>)K7DoctorAspmAndCanaryService.ParseStrictJson(
            "{\"id\":\"not-a-uuid\",\"day\":\"2027-02-30\",\"score\":10,\"tags\":[\"a\",\"a\"],\"kind\":\"a\",\"val\":2,\"x_flag\":123,\"forbidden\":1}");
        Check(K7DoctorAspmAndCanaryService.ValidateAgainstSchema(advBadUuid, advSchema).Length >= 6,
            "W10 K7: Draft 2020-12 validator catches uuid/date/exclusiveMax/uniqueItems/if-then/patternProperties/not violations");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("1234", "9999").Replace("\"arcane_version\":\"2.12.0\"", "\"arcane_version\":\"2.12.0\",\"extra\":1")).Valid,
            "W10 K7: rejects unexpected top-level extra property");
        var badSha512Json = W10ValidDoctorV2Json().Replace("\"beta_9261_collision_risk\":false", "\"beta_9261_collision_risk\":false,\"installer_sha512\":\"002106c0\"");
        Check(!K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(badSha512Json).Valid,
            "W10 K7: rejects malformed installer_sha512");
        Check(K7DoctorAspmAndCanaryService.ValidateDoctorV2ReportJson(W10ValidDoctorV2Json().Replace("\"beta_9261_collision_risk\":false", "\"beta_9261_collision_risk\":false,\"installer_sha512\":\"" + new string('a', 128) + "\"")).Valid,
            "W10 K7: accepts valid 128-hex installer_sha512");
    }

    // =========================================================================
    // Part 2A — Seam (arXiv:2612.38215v1) SHA-256, FP32 Modes & Merkle Oracle
    // =========================================================================

    static void CheckTrackW10SeamSha256Fp32AndMerkle()
    {
        byte[] d = new byte[32];
        Check(SeamTensorBridgeOracleService.Sha256Oneshot(Array.Empty<byte>(), 0, d) == SeamStatus.Ok &&
              W10Hex(d) == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            "W10 Seam: NIST SHA-256 empty vector exact");
        Check(SeamTensorBridgeOracleService.Sha256Oneshot(null, 0, d) == SeamStatus.Ok &&
              W10Hex(d) == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            "W10 Seam: NIST SHA-256 null len=0 exact");
        byte[] abc = Encoding.ASCII.GetBytes("abc");
        Check(SeamTensorBridgeOracleService.Sha256Oneshot(abc, abc.Length, d) == SeamStatus.Ok &&
              W10Hex(d) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            "W10 Seam: NIST SHA-256 'abc' vector exact");
        byte[] m56 = Encoding.ASCII.GetBytes("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq");
        Check(SeamTensorBridgeOracleService.Sha256Oneshot(m56, m56.Length, d) == SeamStatus.Ok &&
              W10Hex(d) == "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1",
            "W10 Seam: NIST SHA-256 56-byte vector exact");
        byte[] m112 = Encoding.ASCII.GetBytes("abcdefghbcdefghicdefghijdefghijkefghijklfghijklmghijklmnhijklmnoijklmnopjklmnopqklmnopqrlmnopqrsmnopqrstnopqrstu");
        Check(SeamTensorBridgeOracleService.Sha256Oneshot(m112, m112.Length, d) == SeamStatus.Ok &&
              W10Hex(d) == "cf5b16a778af8380036ce59e7b0492370b249b11e8f07a51afac45037afee9d1",
            "W10 Seam: NIST SHA-256 112-byte vector exact");

        // 1,000,000 'a' bytes
        byte[] bufA = Enumerable.Repeat((byte)'a', 1000).ToArray();
        var ctx = new SeamTensorBridgeOracleService.SeamSha256Context();
        Check(SeamTensorBridgeOracleService.Sha256Init(ctx) == SeamStatus.Ok, "W10 Seam: SHA-256 init ok");
        for (int i = 0; i < 1000; i++) SeamTensorBridgeOracleService.Sha256Update(ctx, bufA, 0, bufA.Length);
        Check(SeamTensorBridgeOracleService.Sha256Final(ctx, d) == SeamStatus.Ok &&
              W10Hex(d) == "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0",
            "W10 Seam: NIST SHA-256 1M 'a' vector exact");

        // Streaming chunk invariance across 12 sizes + cross-check with BCL SHA256
        byte[] pattern = new byte[137];
        for (int i = 0; i < pattern.Length; i++) pattern[i] = (byte)((i * 37 + 11) & 0xFF);
        byte[] refHash = new byte[32];
        SeamTensorBridgeOracleService.Sha256Oneshot(pattern, pattern.Length, refHash);
        using (var bcl = SHA256.Create()) {
            Check(SeamTensorBridgeOracleService.HashEqual(refHash, bcl.ComputeHash(pattern)),
                "W10 Seam: pure C# SHA-256 matches BCL SHA256");
        }
        foreach (int step in new[] { 1, 2, 3, 7, 55, 56, 63, 64, 65, 119, 120, 128 }) {
            var sctx = new SeamTensorBridgeOracleService.SeamSha256Context();
            SeamTensorBridgeOracleService.Sha256Init(sctx);
            for (int pos = 0; pos < pattern.Length; pos += step)
                SeamTensorBridgeOracleService.Sha256Update(sctx, pattern, pos, Math.Min(step, pattern.Length - pos));
            byte[] sd = new byte[32];
            SeamTensorBridgeOracleService.Sha256Final(sctx, sd);
            Check(SeamTensorBridgeOracleService.HashEqual(refHash, sd), "W10 Seam: SHA-256 streaming invariant step=" + step);
        }

        // Bitlen overflow guard
        ctx = new SeamTensorBridgeOracleService.SeamSha256Context();
        SeamTensorBridgeOracleService.Sha256Init(ctx);
        ctx.BitLen = ulong.MaxValue - 8ul;
        ctx.BlockUsed = 2;
        Check(SeamTensorBridgeOracleService.Sha256Final(ctx, d) == SeamStatus.ErrOverflow, "W10 Seam: SHA-256 catches uint64 bitlen overflow");

        // FP32 normalization modes
        uint[] a = { 0x3F800000u, 0x80000000u, 0x7F800001u, 0x7FC01234u, 0xFFFFFFFFu, 0x00000001u };
        uint[] b = { 0x3F800000u, 0x00000000u, 0x7FC00000u, 0x7FC00000u, 0x7FC00000u, 0x00000001u };
        uint[] outArr = new uint[6];
        SeamFp32Stats st;
        Check(SeamTensorBridgeOracleService.SeamNormalizeArrayBits(a, SeamFp32Mode.Canonical, 0u, outArr, out st) == SeamStatus.Ok &&
              outArr[1] == 0x00000000u && outArr[2] == 0x7FC00000u && outArr[3] == 0x7FC00000u &&
              outArr[4] == 0x7FC00000u && outArr[5] == 0x00000001u &&
              st.NanCount == 3 && st.NegZeroCount == 1 && st.SubnormalCount == 1 && !st.HasBad,
            "W10 Seam: CANONICAL collapses -0.0 and NaNs while preserving subnormals");

        byte[] rA, rB, rRawA, rRawB;
        SeamTensorBridgeOracleService.CommitFp32Bits(a, 2, SeamFp32Mode.Canonical, 0u, out rA, out st);
        SeamTensorBridgeOracleService.CommitFp32Bits(b, 2, SeamFp32Mode.Canonical, 0u, out rB, out st);
        Check(SeamTensorBridgeOracleService.HashEqual(rA, rB), "W10 Seam: CANONICAL Merkle roots match");
        SeamTensorBridgeOracleService.CommitFp32Bits(a, 2, SeamFp32Mode.RawPreserve, 0u, out rRawA, out st);
        SeamTensorBridgeOracleService.CommitFp32Bits(b, 2, SeamFp32Mode.RawPreserve, 0u, out rRawB, out st);
        Check(!SeamTensorBridgeOracleService.HashEqual(rRawA, rRawB) && !SeamTensorBridgeOracleService.HashEqual(rB, rRawB),
            "W10 Seam: RAW_PRESERVE distinguishes -0.0/NaN payloads and mode tags");

        // Strict rejections + atomic buffer non-mutation
        uint nOut;
        Check(SeamTensorBridgeOracleService.SeamNormalizeBits(0x7F800001u, SeamFp32Mode.Strict, 0u, out nOut) == SeamStatus.ErrNonFiniteNaN, "W10 Seam: STRICT rejects sNaN");
        Check(SeamTensorBridgeOracleService.SeamNormalizeBits(0x7F800000u, SeamFp32Mode.Strict, 0u, out nOut) == SeamStatus.ErrNonFiniteInf, "W10 Seam: STRICT rejects +Inf");
        Check(SeamTensorBridgeOracleService.SeamNormalizeBits(0x80000000u, SeamFp32Mode.Strict, 0u, out nOut) == SeamStatus.ErrSignedZero, "W10 Seam: STRICT rejects -0.0");
        Check(SeamTensorBridgeOracleService.SeamNormalizeBits(0x00000001u, SeamFp32Mode.Strict, SeamTensorBridgeOracleService.SeamFlagRejectSubnormal, out nOut) == SeamStatus.ErrSubnormalFtzRisk,
            "W10 Seam: STRICT+REJECT_SUBNORMAL rejects FP32 subnormal");
        for (int i = 0; i < outArr.Length; i++) outArr[i] = 0xA5A5A5A5u;
        Check(SeamTensorBridgeOracleService.SeamNormalizeArrayBits(a, SeamFp32Mode.Strict, 0u, outArr, out st) == SeamStatus.ErrSignedZero &&
              st.HasBad && st.FirstBadIndex == 1 && outArr[0] == 0xA5A5A5A5u,
            "W10 Seam: STRICT array failure leaves out buffer untouched");

        // ULP & L2 summary & audit plan
        Check(SeamTensorBridgeOracleService.SeamUlpDiffBits(0x00000000u, 0x80000000u) == 0u &&
              SeamTensorBridgeOracleService.SeamUlpDiffBits(0x3F800000u, 0x3F800001u) == 1u &&
              SeamTensorBridgeOracleService.SeamUlpDiffBits(0x00000001u, 0x80000001u) == 2u &&
              SeamTensorBridgeOracleService.SeamUlpDiffBits(0x7FC00000u, 0x7FC00000u) == uint.MaxValue,
            "W10 Seam: ordered-magnitude ULP distance exact");
        SeamL2Summary sum;
        Check(SeamTensorBridgeOracleService.SeamCompareL2Bits(new[] { 0x3F800000u, 0x40000000u }, new[] { 0x3F800001u, 0x40000000u }, 2, 1e-6, out sum) == SeamStatus.Ok &&
              sum.WithinRelTol && sum.MaxUlpDiff == 1u && !sum.HasNonFinite,
            "W10 Seam: squared L2 comparison passes within tol");
        Check(SeamTensorBridgeOracleService.SeamCompareL2Bits(new[] { 0x3F800000u }, new[] { 0x3F800001u }, 1, -1.0, out sum) == SeamStatus.ErrInvalidArg,
            "W10 Seam: negative L2 tolerance rejected");
        var plan = new SeamAuditPlan {
            ExecPrecision = SeamTensorBridgeOracleService.SeamPrecFp32,
            ReplayPrecision = SeamTensorBridgeOracleService.SeamPrecFp32,
            CheckKind = SeamTensorBridgeOracleService.SeamCheckFullActivation,
            NumSegments = 3,
            CommittedBeforeSelect = true,
            ReplayFromRecordedIn = true,
            RelL2Tolerance = 1e-5
        };
        Check(SeamTensorBridgeOracleService.ValidateAuditPlan(plan) == SeamStatus.Ok, "W10 Seam: valid FP32 full-activation audit plan passes");
        plan.ExecPrecision = SeamTensorBridgeOracleService.SeamPrecBf16;
        Check(SeamTensorBridgeOracleService.ValidateAuditPlan(plan) == SeamStatus.ErrLowPrecisionRejected, "W10 Seam: rejects BF16 audit plan");
        plan.ExecPrecision = SeamTensorBridgeOracleService.SeamPrecFp32;
        plan.CheckKind = SeamTensorBridgeOracleService.SeamCheckSketchCoords;
        Check(SeamTensorBridgeOracleService.ValidateAuditPlan(plan) == SeamStatus.ErrSketchCheckRejected, "W10 Seam: rejects sketch audit plan");

        // Merkle proofs across 14 leaf counts + odd-node promotion + manifest binding
        byte[][] leaves = new byte[33][];
        for (int i = 0; i < 33; i++) {
            SeamTensorBridgeOracleService.HashFp32LeafBits(new[] { 0x3F800000u + (uint)i }, 0, 1, (ulong)i, SeamFp32Mode.Canonical, 0u, out leaves[i]);
        }
        foreach (int n in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 15, 16, 17, 31, 32, 33 }) {
            byte[] root;
            Check(SeamTensorBridgeOracleService.RootFromLeaves(leaves, n, out root) == SeamStatus.Ok, "W10 Seam: root ok n=" + n);
            bool allOk = true;
            for (int i = 0; i < n; i++) {
                SeamMerkleProof proof;
                byte[] root2;
                SeamTensorBridgeOracleService.ProveFromLeaves(leaves, n, i, out proof, out root2);
                if (!SeamTensorBridgeOracleService.HashEqual(root, root2)) allOk = false;
                if (SeamTensorBridgeOracleService.VerifyProof(leaves[i], i, n, proof, root) != SeamStatus.Ok) allOk = false;
                byte[] badLeaf = (byte[])leaves[i].Clone();
                badLeaf[0] ^= 0x01;
                if (SeamTensorBridgeOracleService.VerifyProof(badLeaf, i, n, proof, root) != SeamStatus.ErrRootMismatch) allOk = false;
                byte[] boundN, boundN1;
                SeamTensorBridgeOracleService.BindTreeRoot(root, (ulong)n, (ulong)n, (uint)SeamFp32Mode.Canonical, out boundN);
                SeamTensorBridgeOracleService.BindTreeRoot(root, (ulong)(n + 1), (ulong)(n + 1), (uint)SeamFp32Mode.Canonical, out boundN1);
                if (SeamTensorBridgeOracleService.HashEqual(boundN, boundN1)) allOk = false;
                if (n == 5 && i == 0 && SeamTensorBridgeOracleService.VerifyProof(leaves[i], i, n + 1, proof, root) != SeamStatus.Ok) allOk = false;
                if (n == 5 && i == 4 && SeamTensorBridgeOracleService.VerifyProof(leaves[i], i, n + 1, proof, root) == SeamStatus.Ok) allOk = false;
            }
            Check(allOk, "W10 Seam: Merkle proofs, tamper checks, and manifest bind pass for all leaves n=" + n);
        }

        // Odd-node promotion (no CVE-2012-2459 duplication)
        byte[][] four = { leaves[0], leaves[1], leaves[2], leaves[2] };
        byte[] r3, r4;
        SeamTensorBridgeOracleService.RootFromLeaves(leaves, 3, out r3);
        SeamTensorBridgeOracleService.RootFromLeaves(four, 4, out r4);
        Check(!SeamTensorBridgeOracleService.HashEqual(r3, r4), "W10 Seam: [L0,L1,L2] != [L0,L1,L2,L2] (no odd duplication)");

        // Layer-by-layer + element-level divergence localization
        byte[][] refL = leaves.Take(12).ToArray();
        byte[][] candL = leaves.Take(12).Select(x => (byte[])x.Clone()).ToArray();
        candL[5][0] ^= 0x04;
        candL[9][3] ^= 0x80;
        byte[] refRoot, candRoot, badRoot;
        SeamTensorBridgeOracleService.RootFromLeaves(refL, 12, out refRoot);
        SeamTensorBridgeOracleService.RootFromLeaves(candL, 12, out candRoot);
        SeamDiffResult diff;
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiff(refL, candL, 12, refRoot, candRoot, out diff) == SeamStatus.Ok &&
              diff.Found && diff.FirstLayer == 5,
            "W10 Seam: LocalizeFirstDiff finds earliest diverging layer 5");
        badRoot = (byte[])candRoot.Clone();
        badRoot[0] ^= 0xFF;
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiff(refL, candL, 12, refRoot, badRoot, out diff) == SeamStatus.ErrRootMismatch,
            "W10 Seam: LocalizeFirstDiff fails closed on tampered root");

        uint[] rv = new uint[37], cv = new uint[37];
        for (int i = 0; i < 37; i++) { rv[i] = 0x3F800000u + (uint)(i * 17); cv[i] = rv[i]; }
        cv[23] += 1u;
        byte[] rr, cr;
        SeamTensorBridgeOracleService.CommitFp32Bits(rv, 8, SeamFp32Mode.Canonical, 0u, out rr, out st);
        SeamTensorBridgeOracleService.CommitFp32Bits(cv, 8, SeamFp32Mode.Canonical, 0u, out cr, out st);
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiffFp32Bits(7u, rv, cv, 37, 8, SeamFp32Mode.Canonical, 0u, rr, cr, out diff) == SeamStatus.Ok &&
              diff.Found && diff.FirstLayer == 7u && diff.FirstLeaf == 2 && diff.FirstElem == 23 && diff.UlpDiff == 1u,
            "W10 Seam: element-level 1-ULP localization exact");
        cv[23] = rv[23]; rv[12] = 0x7F800001u; cv[12] = 0x7F800000u;
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiffFp32Bits(3u, rv, cv, 37, 8, SeamFp32Mode.Canonical, 0u, null, null, out diff) == SeamStatus.Ok &&
              diff.Found && diff.FirstElem == 12 && diff.RefBits == 0x7FC00000u && diff.CandBits == 0x7F800000u && diff.UlpDiff == uint.MaxValue,
            "W10 Seam: TF32-RZ sNaN->+Inf mutation detected");

        // Float wrappers, SeamStatusStr, predicates, proof tamper & bind error guards
        float[] rf = { 1.0f, -0.0f, 2.0f, 3.0f, 4.0f };
        float[] cf = { 1.0f, 0.0f, 2.0f, 3.5f, 4.0f };
        byte[] fRoot;
        SeamFp32Stats fStats;
        Check(SeamTensorBridgeOracleService.CommitFp32(rf, 2, SeamFp32Mode.Canonical, 0u, out fRoot, out fStats) == SeamStatus.Ok &&
              SeamTensorBridgeOracleService.VerifyFp32Bits(rf.Select(SeamTensorBridgeOracleService.F32ToBits).ToArray(), 2, SeamFp32Mode.Canonical, 0u, fRoot, out fStats) == SeamStatus.Ok,
            "W10 Seam: CommitFp32 matches VerifyFp32Bits");
        SeamDiffResult fDiff;
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiffFp32(2u, rf, cf, 5, 2, SeamFp32Mode.Canonical, 0u, fRoot, null, out fDiff) == SeamStatus.Ok &&
              fDiff.Found && fDiff.FirstLayer == 2u && fDiff.FirstLeaf == 1 && fDiff.FirstElem == 3,
            "W10 Seam: LocalizeFirstDiffFp32 ignores -0.0 in CANONICAL and catches elem 3");
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiffFp32(2u, rf, cf, 5, 2, SeamFp32Mode.RawPreserve, 0u, null, null, out fDiff) == SeamStatus.Ok &&
              fDiff.Found && fDiff.FirstElem == 1 && fDiff.RefBits == 0x80000000u && fDiff.CandBits == 0x00000000u,
            "W10 Seam: LocalizeFirstDiffFp32 catches -0.0 vs +0.0 in RAW_PRESERVE");
        Check(SeamTensorBridgeOracleService.LocalizeFirstDiff(refL, refL, 12, refRoot, refRoot, out diff) == SeamStatus.Ok && !diff.Found,
            "W10 Seam: LocalizeFirstDiff reports Found=false on identical layers");
        int lc;
        Check(SeamTensorBridgeOracleService.SeamLeafCount(0, 16, out lc) == SeamStatus.ErrInvalidArg &&
              SeamTensorBridgeOracleService.SeamLeafCount(16, 0, out lc) == SeamStatus.ErrInvalidArg &&
              SeamTensorBridgeOracleService.SeamLeafCount(17, 16, out lc) == SeamStatus.Ok && lc == 2,
            "W10 Seam: SeamLeafCount validates arguments and rounds up");
        byte[] dummyBound;
        Check(SeamTensorBridgeOracleService.BindTreeRoot(r3, 0ul, 3ul, 0u, out dummyBound) == SeamStatus.ErrInvalidArg &&
              SeamTensorBridgeOracleService.BindTreeRoot(r3, 3ul, 0ul, 0u, out dummyBound) == SeamStatus.ErrInvalidArg,
            "W10 Seam: BindTreeRoot rejects zero leafCount or totalElems");
        Check(SeamTensorBridgeOracleService.SeamStatusStr(SeamStatus.Ok) == "SEAM_OK" &&
              SeamTensorBridgeOracleService.SeamStatusStr(SeamStatus.ErrLowPrecisionRejected) == "SEAM_ERR_LOW_PRECISION_REJECTED" &&
              SeamTensorBridgeOracleService.SeamStatusStr(SeamStatus.ErrSketchCheckRejected) == "SEAM_ERR_SKETCH_CHECK_REJECTED",
            "W10 Seam: SeamStatusStr returns canonical names");
        Check(SeamTensorBridgeOracleService.SeamIsNanBits(0x7F800001u) && !SeamTensorBridgeOracleService.SeamIsNanBits(0x7F800000u) &&
              SeamTensorBridgeOracleService.SeamIsInfBits(0xFF800000u) && !SeamTensorBridgeOracleService.SeamIsInfBits(0x7FC00000u) &&
              SeamTensorBridgeOracleService.SeamIsNegZeroBits(0x80000000u) && !SeamTensorBridgeOracleService.SeamIsNegZeroBits(0u) &&
              SeamTensorBridgeOracleService.SeamIsSubnormalBits(0x00000001u) && !SeamTensorBridgeOracleService.SeamIsSubnormalBits(0x00800000u),
            "W10 Seam: FP32 bit predicates classify NaN/Inf/-0.0/subnormal accurately");
        SeamMerkleProof pBad;
        byte[] pRoot;
        SeamTensorBridgeOracleService.ProveFromLeaves(leaves, 5, 2, out pBad, out pRoot);
        var pFlipDir = pBad.Clone();
        pFlipDir.SiblingIsRight[0] ^= 1;
        Check(SeamTensorBridgeOracleService.VerifyProof(leaves[2], 2, 5, pFlipDir, pRoot) == SeamStatus.ErrProofInvalid,
            "W10 Seam: VerifyProof rejects flipped sibling direction");
        var pShort = pBad.Clone();
        pShort.Depth--;
        Check(SeamTensorBridgeOracleService.VerifyProof(leaves[2], 2, 5, pShort, pRoot) == SeamStatus.ErrProofInvalid,
            "W10 Seam: VerifyProof rejects truncated proof depth");
        Check(SeamTensorBridgeOracleService.VerifyProof(leaves[2], 5, 5, pBad, pRoot) == SeamStatus.ErrOutOfRange,
            "W10 Seam: VerifyProof rejects out-of-range leafIndex");
        Check(SeamTensorBridgeOracleService.Sha256Update(ctx, pattern, 130, 10) == SeamStatus.ErrOutOfRange &&
              SeamTensorBridgeOracleService.Sha256Update(ctx, null, 0, 1) == SeamStatus.ErrNullPtr,
            "W10 Seam: Sha256Update guards out-of-range and null buffers");
    }

    // =========================================================================
    // Part 2B — TensorBridge FP8 (256/256 sweep), FPMA (1092/484/8) & K6 UE8M0
    // =========================================================================

    static void CheckTrackW10TensorBridgeFp8AndK6Ue8m0()
    {
        // Tag parsing & ambiguous fail-closed
        TbDtype dt;
        Check(SeamTensorBridgeOracleService.ParseDtypeTag("fp8_e4m3fn", out dt) == TbStatus.Ok && dt == TbDtype.Fp8E4M3Fn, "W10 TB: tag fp8_e4m3fn");
        Check(SeamTensorBridgeOracleService.ParseDtypeTag("fp8_e4m3fnuz", out dt) == TbStatus.Ok && dt == TbDtype.Fp8E4M3Fnuz, "W10 TB: tag fp8_e4m3fnuz");
        Check(SeamTensorBridgeOracleService.ParseDtypeTag("mxfp4", out dt) == TbStatus.Ok && dt == TbDtype.Mxfp4, "W10 TB: tag mxfp4");
        Check(SeamTensorBridgeOracleService.ParseDtypeTag("nvfp4", out dt) == TbStatus.Ok && dt == TbDtype.Nvfp4, "W10 TB: tag nvfp4");
        foreach (string amb in new[] { "fp8", "e4m3", "FP8", "E4M3", "hf8", "HF8", "fp4", "e2m1", "FP4", "E2M1" }) {
            Check(SeamTensorBridgeOracleService.ParseDtypeTag(amb, out dt) == TbStatus.ErrAmbiguousDtype, "W10 TB: rejects ambiguous tag " + amb);
        }

        // Cross-vendor matrix (individual checks)
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.RocmRdna4Gfx1200, TbDtype.Fp8E4M3Fn, false) == TbStatus.Ok, "W10 TB: RDNA4 accepts E4M3FN");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.RocmRdna4Gfx1200, TbDtype.Fp8E4M3Fnuz, true) == TbStatus.ErrVendorMismatch, "W10 TB: RDNA4 rejects FNUZ");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.RocmCdna3Gfx942, TbDtype.Fp8E4M3Fnuz, false) == TbStatus.Ok, "W10 TB: CDNA3 accepts FNUZ");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.RocmCdna3Gfx942, TbDtype.Fp8E4M3Fn, true) == TbStatus.ErrVendorMismatch, "W10 TB: CDNA3 rejects E4M3FN");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.CudaSm120, TbDtype.Nvfp4, false) == TbStatus.Ok, "W10 TB: SM120 accepts native NVFP4");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.CudaSm90, TbDtype.Nvfp4, false) == TbStatus.ErrVendorMismatch, "W10 TB: SM90 requires bridge/SWAR for NVFP4");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.CudaSm90, TbDtype.Nvfp4, true) == TbStatus.Ok, "W10 TB: SM90 accepts NVFP4 with SWAR");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Xe3p, TbDtype.Fp8E4M3Fn, false) == TbStatus.Ok, "W10 TB: Xe3p accepts OCP E4M3FN");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Xe3p, TbDtype.Fp8E4M3Fnuz, true) == TbStatus.ErrVendorMismatch, "W10 TB: Xe3p rejects FNUZ");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Xe2BmgG31, TbDtype.Fp8E4M3Fn, false) == TbStatus.ErrVendorMismatch, "W10 TB: BMG-G31 requires SWAR for E4M3FN");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Xe2BmgG31, TbDtype.Fp8E4M3Fn, true) == TbStatus.Ok, "W10 TB: BMG-G31 accepts E4M3FN with SWAR");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Xe2BmgG21, TbDtype.Fp8E4M3Fnuz, true) == TbStatus.ErrVendorMismatch, "W10 TB: BMG-G21 rejects FNUZ");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.CudaSm75, TbDtype.Bf16, false) == TbStatus.ErrVendorMismatch, "W10 TB: SM75 rejects native BF16");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Metal, TbDtype.Fp8E4M3Fn, false) == TbStatus.ErrVendorMismatch, "W10 TB: Metal requires SWAR for E4M3FN");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.Metal, TbDtype.Fp8E4M3Fnuz, true) == TbStatus.ErrVendorMismatch, "W10 TB: Metal rejects FNUZ");
        Check(SeamTensorBridgeOracleService.ValidateVendorDtype(TbVendor.CpuRef, TbDtype.Ue8m0, false) == TbStatus.Ok, "W10 TB: CpuRef accepts UE8M0");

        // Divergence traps 0x38, 0x7F, 0x80
        uint fn38, uz38, fn7f, uz7f, fn80, uz80;
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x38, TbDtype.Fp8E4M3Fn, out fn38);
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x38, TbDtype.Fp8E4M3Fnuz, out uz38);
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x7F, TbDtype.Fp8E4M3Fn, out fn7f);
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x7F, TbDtype.Fp8E4M3Fnuz, out uz7f);
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x80, TbDtype.Fp8E4M3Fn, out fn80);
        SeamTensorBridgeOracleService.Fp8ToFp32Bits(0x80, TbDtype.Fp8E4M3Fnuz, out uz80);
        Check(fn38 == 0x3F800000u && uz38 == 0x3F000000u && W10U32IsNaN(fn7f) && uz7f == 0x43700000u &&
              fn80 == 0x80000000u && W10U32IsNaN(uz80),
            "W10 TB: 0x38/0x7F/0x80 divergence traps exact");

        // Exhaustive 256/256 byte sweep for BOTH E4M3FN and E4M3FNUZ round-trips
        int rtPass = 0;
        for (int code = 0; code < 256; code++) {
            for (int d = 0; d < 2; d++) {
                TbDtype fmt = d == 0 ? TbDtype.Fp8E4M3Fn : TbDtype.Fp8E4M3Fnuz;
                bool isFnuz = d == 1;
                bool oNaN;
                double refVal = W10OracleE4M3ToF64((byte)code, isFnuz, out oNaN);
                uint f32;
                ushort f16;
                byte rt32, rt16;
                SeamTensorBridgeOracleService.Fp8ToFp32Bits((byte)code, fmt, out f32);
                SeamTensorBridgeOracleService.Fp8ToFp16Bits((byte)code, fmt, out f16);
                if (oNaN) {
                    if (SeamTensorBridgeOracleService.Fp8IsNan((byte)code, fmt) && W10U32IsNaN(f32) &&
                        f16 == SeamTensorBridgeOracleService.TbFp16QNaN &&
                        SeamTensorBridgeOracleService.Fp32BitsToFp8(f32, fmt, TbConvMode.Strict, 0u, out rt32) == TbStatus.ErrNanCode &&
                        SeamTensorBridgeOracleService.Fp32BitsToFp8(f32, fmt, TbConvMode.Saturate, 0u, out rt32) == TbStatus.Ok &&
                        rt32 == (isFnuz ? (byte)0x80 : (byte)0x7F)) {
                        rtPass++;
                    }
                } else {
                    uint refF32 = SeamTensorBridgeOracleService.F32ToBits((float)refVal);
                    if (refVal == 0.0 && !isFnuz && code == 0x80) refF32 = 0x80000000u;
                    if (f32 == refF32 && SeamTensorBridgeOracleService.Fp16BitsToFp32Bits(f16) == refF32 &&
                        SeamTensorBridgeOracleService.Fp32BitsToFp8(f32, fmt, TbConvMode.Strict, 0u, out rt32) == TbStatus.Ok &&
                        rt32 == (byte)code &&
                        SeamTensorBridgeOracleService.Fp16BitsToFp8(f16, fmt, TbConvMode.Strict, 0u, out rt16) == TbStatus.Ok &&
                        rt16 == (byte)code) {
                        rtPass++;
                    }
                }
            }
        }
        Check(rtPass == 512, "W10 TB: exhaustive 256/256 E4M3FN + 256/256 E4M3FNUZ round-trips exact (512/512)");

        // Exhaustive 256/256 cross-dialect E4M3FN <-> E4M3FNUZ
        var fnToUz = new TbConvStats();
        var uzToFn = new TbConvStats();
        int crossOk = 0;
        for (int code = 0; code < 256; code++) {
            byte got = 0xA5;
            if (SeamTensorBridgeOracleService.ConvertFp8Element((byte)code, TbDtype.Fp8E4M3Fn, TbDtype.Fp8E4M3Fnuz, TbConvMode.Saturate, 0u, out got) != TbStatus.ErrDialectMismatch)
                continue;
            bool isNaN;
            double vFn = W10OracleE4M3ToF64((byte)code, false, out isNaN);
            byte gUz;
            if (SeamTensorBridgeOracleService.ConvertFp8Element((byte)code, TbDtype.Fp8E4M3Fn, TbDtype.Fp8E4M3Fnuz, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect, out gUz, fnToUz) != TbStatus.Ok)
                continue;
            byte expUz = isNaN ? (byte)0x80 : W10OracleF64ToE4M3Rne(vFn, true, code == 0x80);
            if (gUz != expUz || (!isNaN && gUz == 0x80)) continue;

            double vUz = W10OracleE4M3ToF64((byte)code, true, out isNaN);
            byte gFn;
            if (SeamTensorBridgeOracleService.ConvertFp8Element((byte)code, TbDtype.Fp8E4M3Fnuz, TbDtype.Fp8E4M3Fn, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect, out gFn, uzToFn) != TbStatus.Ok)
                continue;
            byte expFn = isNaN ? (byte)0x7F : (code == 0x81 ? (byte)0x80 : W10OracleF64ToE4M3Rne(vUz, false, vUz == 0.0 && code >= 0x80));
            if (gFn == expFn) crossOk++;
        }
        Check(crossOk == 256 && fnToUz.NanCount == 2 && fnToUz.NegZeroFoldedCount == 1 && fnToUz.OverflowSatCount == 14 &&
              uzToFn.NanCount == 1 && uzToFn.OverflowSatCount == 0 && uzToFn.UnderflowZeroCount == 2,
            "W10 TB: exhaustive 256/256 cross-dialect E4M3FN <-> E4M3FNUZ exact with stats");

        // Buffer atomicity + FTZ canaries
        var dFn = new TbFormatDesc { Dtype = TbDtype.Fp8E4M3Fn, Vendor = TbVendor.CudaSm90, Layout = TbLayout.RowMajor };
        var dUz = new TbFormatDesc { Dtype = TbDtype.Fp8E4M3Fnuz, Vendor = TbVendor.RocmCdna3Gfx942, Layout = TbLayout.RowMajor };
        byte[] srcBuf = { 0x38, 0x40, 0x7E, 0x80 };
        byte[] dstBuf = { 0xA5, 0xA5, 0xA5, 0xA5 };
        TbConvStats bStats;
        Check(SeamTensorBridgeOracleService.ConvertFp8Buffer(srcBuf, dFn, dstBuf, dUz, 4, TbConvMode.Strict, TbConvFlags.AllowCrossDialect, out bStats) == TbStatus.ErrOverflow &&
              dstBuf.All(x => x == 0xA5),
            "W10 TB: strict buffer overflow leaves destination buffer untouched");
        Check(SeamTensorBridgeOracleService.ConvertFp8Buffer(srcBuf, dFn, dstBuf, dUz, 4, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect, out bStats) == TbStatus.Ok &&
              dstBuf[0] == 0x40 && dstBuf[1] == 0x48 && dstBuf[2] == 0x7F && dstBuf[3] == 0x00,
            "W10 TB: saturate cross-dialect buffer converts [1,2,448,-0] -> [1,2,240,+0]");
        bool ftz;
        Check(SeamTensorBridgeOracleService.CheckFtzCanaryF32(SeamTensorBridgeOracleService.TbFp32MinSubnorm, out ftz) == TbStatus.Ok && !ftz &&
              SeamTensorBridgeOracleService.CheckFtzCanaryF32(0u, out ftz) == TbStatus.ErrFtzDetected && ftz &&
              SeamTensorBridgeOracleService.DetectHostFtzF32(out ftz) == TbStatus.Ok && !ftz,
            "W10 TB: FTZ canaries pass on non-FTZ host");

        // Exhaustive UE8M0 split-scale check across {0, 14, 120, 126}
        byte[] folds = { 0, 14, 120, 126 };
        int[] splitMins = { 255, 241, 135, 129 };
        int ueOk = 0;
        for (int fi = 0; fi < folds.Length; fi++) {
            for (int e8 = 0; e8 < 256; e8++) {
                TbFoldedScale fs;
                SeamTensorBridgeOracleService.CheckUe8m0SplitScale((byte)e8, folds[fi], out fs);
                if (e8 == 255) {
                    if (fs.IsNaN && !fs.DirectValid && !fs.RequiresSplitScale && fs.ScaleDirectBits == SeamTensorBridgeOracleService.TbFp32QNaN) ueOk++;
                } else {
                    bool expSplit = (folds[fi] == 0 && e8 == 0) || e8 >= splitMins[fi];
                    uint e1 = (fs.ScaleS1Bits >> 23) & 0xFFu;
                    uint e2 = (fs.ScaleS2Bits >> 23) & 0xFFu;
                    if (!fs.IsNaN && fs.RequiresSplitScale == expSplit && fs.DirectValid == !expSplit &&
                        e1 >= 1u && e1 <= 254u && e2 >= 1u && e2 <= 254u &&
                        ((int)e1 - 127) + ((int)e2 - 127) == fs.UnbiasedExp) {
                        ueOk++;
                    }
                }
            }
        }
        Check(ueOk == 1024, "W10 K6: exhaustive 256x4 UE8M0 split-scale thresholds exact (1024/1024)");

        // Live FP32 verification of ALL 4,080 (E2M1, UE8M0) pairs + naive 0*Inf=NaN proof for e8m0 >= 129
        int pairOk = 0;
        int naiveNanHits = 0;
        for (int e8 = 0; e8 < 255; e8++) {
            TbFoldedScale fs;
            SeamTensorBridgeOracleService.CheckUe8m0SplitScale((byte)e8, SeamTensorBridgeOracleService.Ue8m0E2m1Fp32BiasFold, out fs);
            float s1 = SeamTensorBridgeOracleService.BitsToF32(fs.ScaleS1Bits);
            float s2 = SeamTensorBridgeOracleService.BitsToF32(fs.ScaleS2Bits);
            for (int qw = 0; qw < 16; qw++) {
                uint mag = (uint)(qw & 7);
                uint sgn = (uint)(qw & 8);
                float swar = SeamTensorBridgeOracleService.BitsToF32((sgn << 28) | (mag << 22));
                float got = (swar * s1) * s2;
                uint expBits = SeamTensorBridgeOracleService.F32ToBits((float)(W10OracleE2M1ToF64((byte)qw) * W10Pow2Exact(e8 - 127)));
                if (mag == 0u && sgn != 0u) expBits = 0x80000000u;
                if (SeamTensorBridgeOracleService.F32ToBits(got) == expBits) pairOk++;
                if (e8 >= 129 && mag == 0u && W10U32IsNaN(SeamTensorBridgeOracleService.F32ToBits(swar * SeamTensorBridgeOracleService.BitsToF32(fs.ScaleDirectBits))))
                    naiveNanHits++;
            }
        }
        Check(pairOk == 4080 && naiveNanHits == (255 - 129) * 2,
            "W10 K6: all 4,080 (E2M1, UE8M0) split-scale pairs exact & naive e8m0>=129 produces 0*Inf=NaN");

        // MXFP4 / MXFP8 / NVFP4 block decodes
        var dMx4 = new TbFormatDesc { Dtype = TbDtype.Mxfp4, ScaleDtype = TbDtype.Ue8m0, Vendor = TbVendor.Xe2BmgG31, Layout = TbLayout.RowMajor, BlockSize = 32, AllowSwarEmul = true };
        byte[] mx4 = new byte[17]; mx4[0] = 129; for (int i = 0; i < 16; i++) mx4[1 + i] = (byte)(((i * 2 + 1) & 0x0F) << 4 | ((i * 2) & 0x0F));
        uint[] out32 = new uint[32]; TbFoldedScale mfs;
        Check(SeamTensorBridgeOracleService.DecodeMxfp4BlockFp32Bits(dMx4, mx4, true, out32, out mfs) == TbStatus.Ok &&
              mfs.RequiresSplitScale && out32[7] == SeamTensorBridgeOracleService.F32ToBits(24.0f) && out32[8] == 0x80000000u,
            "W10 K6: MXFP4 e8m0=129 block decode flags split-scale and matches exact values");
        mx4[0] = 0xFF;
        Check(SeamTensorBridgeOracleService.DecodeMxfp4BlockFp32Bits(dMx4, mx4, true, out32, out mfs) == TbStatus.ErrNanScale,
            "W10 K6: MXFP4 rejects NaN UE8M0 scale");
        mx4[0] = 0x00; mx4[1] = 0x02;
        Check(SeamTensorBridgeOracleService.DecodeMxfp4BlockFp32Bits(dMx4, mx4, true, out32, out mfs) == TbStatus.Ok && out32[0] == 0x00400000u,
            "W10 K6: MXFP4 e8m0=0x00 decodes to 2^-127 subnormal (not 0.0)");

        // MXFP8, NVFP4, descriptors, FTZ FP16, Fp32BitsMulPow2, E5M2/Inf/FTZ edge cases
        var dMx8 = new TbFormatDesc { Dtype = TbDtype.Mxfp8, ScaleDtype = TbDtype.Ue8m0, Vendor = TbVendor.RocmRdna4Gfx1200, Layout = TbLayout.RowMajor, BlockSize = 32 };
        byte[] mx8 = new byte[33]; mx8[0] = 127; for (int i = 0; i < 32; i++) mx8[1 + i] = 0x38; mx8[1] = 0x01; mx8[2] = 0x7F;
        TbConvStats m8s;
        Check(SeamTensorBridgeOracleService.DecodeMxfp8BlockFp32Bits(dMx8, mx8, true, out32, out m8s) == TbStatus.Ok &&
              out32[0] == 0x3B000000u && W10U32IsNaN(out32[1]) && out32[2] == 0x3F800000u && m8s.SubnormalInCount == 1 && m8s.NanCount == 1,
            "W10 K6: MXFP8 block decode tracks subnormal and NaN lanes");
        Check(SeamTensorBridgeOracleService.DecodeMxfp8BlockFp32Bits(dMx4, mx8, true, out32, out m8s) == TbStatus.ErrDialectMismatch,
            "W10 K6: MXFP8 rejects MXFP4 descriptor");
        mx8[0] = 0xFF;
        Check(SeamTensorBridgeOracleService.DecodeMxfp8BlockFp32Bits(dMx8, mx8, true, out32, out m8s) == TbStatus.ErrNanScale,
            "W10 K6: MXFP8 rejects NaN UE8M0 scale");

        var dNv4 = new TbFormatDesc { Dtype = TbDtype.Nvfp4, ScaleDtype = TbDtype.Fp8E4M3Fn, Vendor = TbVendor.CudaSm90, Layout = TbLayout.RowMajor, BlockSize = 16, HasGlobalScale = true, AllowSwarEmul = true };
        byte[] nv4 = new byte[9]; nv4[0] = 0x40; for (int i = 0; i < 8; i++) nv4[1 + i] = (byte)(((i * 2 + 1) << 4) | (i * 2));
        uint[] out16 = new uint[16];
        Check(SeamTensorBridgeOracleService.DecodeNvfp4BlockFp32Bits(dNv4, nv4, 0x3F000000u, true, out16) == TbStatus.Ok &&
              out16[7] == SeamTensorBridgeOracleService.F32ToBits(6.0f) && out16[8] == 0x80000000u,
            "W10 TB: NVFP4 block decode applies block and global scales");
        Check(SeamTensorBridgeOracleService.DecodeNvfp4BlockFp32Bits(dNv4, nv4, 0x7FC00000u, true, out16) == TbStatus.ErrNanScale,
            "W10 TB: NVFP4 rejects NaN global scale");
        nv4[0] = 0x7F;
        Check(SeamTensorBridgeOracleService.DecodeNvfp4BlockFp32Bits(dNv4, nv4, 0x3F800000u, true, out16) == TbStatus.ErrNanScale,
            "W10 TB: NVFP4 rejects NaN block scale");

        Check(SeamTensorBridgeOracleService.ValidatePairNoSilentCast(dFn, dUz) == TbStatus.ErrDialectMismatch,
            "W10 TB: ValidatePairNoSilentCast rejects E4M3FN vs E4M3FNUZ");
        Check(SeamTensorBridgeOracleService.ValidatePairNoSilentCast(dFn, dFn) == TbStatus.Ok,
            "W10 TB: ValidatePairNoSilentCast accepts matching E4M3FN descriptors");
        Check(SeamTensorBridgeOracleService.ValidateFormatDesc(new TbFormatDesc { Dtype = TbDtype.Mxfp4, ScaleDtype = TbDtype.Fp8E4M3Fn, Vendor = TbVendor.Xe2BmgG31, BlockSize = 32, AllowSwarEmul = true }) == TbStatus.ErrScaleDtypeMismatch,
            "W10 TB: MXFP4 rejects non-UE8M0 scale dtype");
        Check(SeamTensorBridgeOracleService.ValidateFormatDesc(new TbFormatDesc { Dtype = TbDtype.Mxfp4, ScaleDtype = TbDtype.Ue8m0, Vendor = TbVendor.Xe2BmgG31, BlockSize = 16, AllowSwarEmul = true }) == TbStatus.ErrBlockSizeMismatch,
            "W10 TB: MXFP4 rejects block_size != 32");
        Check(SeamTensorBridgeOracleService.ValidateFormatDesc(new TbFormatDesc { Dtype = TbDtype.Mxfp4, ScaleDtype = TbDtype.Ue8m0, Vendor = TbVendor.Xe2BmgG31, BlockSize = 32, HasGlobalScale = true, AllowSwarEmul = true }) == TbStatus.ErrGlobalScaleRule,
            "W10 TB: MXFP4 rejects global scale flag");
        Check(SeamTensorBridgeOracleService.ValidateFormatDesc(new TbFormatDesc { Dtype = TbDtype.Nvfp4, ScaleDtype = TbDtype.Fp8E4M3Fn, Vendor = TbVendor.CudaSm120, BlockSize = 16, HasGlobalScale = false }) == TbStatus.ErrGlobalScaleRule,
            "W10 TB: NVFP4 requires global scale flag");
        Check(SeamTensorBridgeOracleService.ValidateFormatDesc(new TbFormatDesc { Dtype = TbDtype.Fp8E4M3Fn, Vendor = TbVendor.CudaSm90, Layout = TbLayout.Unknown }) == TbStatus.ErrLayoutUnsupported,
            "W10 TB: rejects Unknown layout descriptor");

        TbFp8FormatInfo fiFn, fiUz;
        Check(SeamTensorBridgeOracleService.GetFp8FormatInfo(TbDtype.Fp8E4M3Fn, out fiFn) == TbStatus.Ok && fiFn.Bias == 7 && fiFn.HasNegZero && fiFn.NumNanCodes == 2,
            "W10 TB: GetFp8FormatInfo E4M3FN metadata exact");
        Check(SeamTensorBridgeOracleService.GetFp8FormatInfo(TbDtype.Fp8E4M3Fnuz, out fiUz) == TbStatus.Ok && fiUz.Bias == 8 && !fiUz.HasNegZero && fiUz.NumNanCodes == 1,
            "W10 TB: GetFp8FormatInfo E4M3FNUZ metadata exact");
        Check(SeamTensorBridgeOracleService.GetFp8FormatInfo(TbDtype.Fp8E5M2, out fiUz) == TbStatus.ErrUnsupportedDtype,
            "W10 TB: GetFp8FormatInfo rejects E5M2 fail-closed");
        Check(SeamTensorBridgeOracleService.GetFp8FormatInfo(TbDtype.Fp8Ambiguous, out fiUz) == TbStatus.ErrAmbiguousDtype,
            "W10 TB: GetFp8FormatInfo rejects ambiguous tag");

        Check(SeamTensorBridgeOracleService.Fp8IsNegZero(0x80, TbDtype.Fp8E4M3Fn) && !SeamTensorBridgeOracleService.Fp8IsNegZero(0x80, TbDtype.Fp8E4M3Fnuz),
            "W10 TB: Fp8IsNegZero distinguishes E4M3FN 0x80 (-0) vs FNUZ 0x80 (NaN)");
        Check(SeamTensorBridgeOracleService.Fp8IsSubnormal(0x01, TbDtype.Fp8E4M3Fn) && !SeamTensorBridgeOracleService.Fp8IsSubnormal(0x08, TbDtype.Fp8E4M3Fn),
            "W10 TB: Fp8IsSubnormal classifies subnormal vs min normal");
        Check(SeamTensorBridgeOracleService.CheckFtzCanaryFp16Subnorm(SeamTensorBridgeOracleService.TbFp16SubnormHalf, out ftz) == TbStatus.Ok && !ftz &&
              SeamTensorBridgeOracleService.CheckFtzCanaryFp16Subnorm(0, out ftz) == TbStatus.ErrFtzDetected && ftz,
            "W10 TB: FP16 subnormal FTZ canary detects flush-to-zero");
        Check(SeamTensorBridgeOracleService.Fp32BitsMulPow2(0x3F800000u, 3) == 0x41000000u &&
              SeamTensorBridgeOracleService.Fp32BitsMulPow2(0x3F800000u, 600) == 0x7F800000u &&
              SeamTensorBridgeOracleService.Fp32BitsMulPow2(0x3F800000u, -600) == 0x00000000u &&
              SeamTensorBridgeOracleService.Fp32BitsMulPow2(0x00400000u, -1) == 0x00200000u,
            "W10 TB: Fp32BitsMulPow2 handles normal/overflow/underflow/subnormal scaling");

        byte edgeOut = 0xA5;
        var edgeSt = new TbConvStats();
        Check(SeamTensorBridgeOracleService.Fp32BitsToFp8(SeamTensorBridgeOracleService.TbFp32PosInf, TbDtype.Fp8E4M3Fn, TbConvMode.Saturate, 0u, out edgeOut, edgeSt) == TbStatus.Ok && edgeOut == 0x7E && edgeSt.InfCount == 1,
            "W10 TB: saturate +Inf maps to max finite 0x7E");
        Check(SeamTensorBridgeOracleService.Fp32BitsToFp8(SeamTensorBridgeOracleService.TbFp32NegInf, TbDtype.Fp8E4M3Fn, TbConvMode.Strict, 0u, out edgeOut) == TbStatus.ErrInfUnsupported,
            "W10 TB: strict rejects -Inf");
        Check(SeamTensorBridgeOracleService.Fp32BitsToFp8(0x43E00001u, TbDtype.Fp8E4M3Fn, TbConvMode.Strict, 0u, out edgeOut) == TbStatus.ErrOverflow,
            "W10 TB: strict rejects 448.0 + 1 ULP");
        Check(SeamTensorBridgeOracleService.Fp32BitsToFp8(0x3B000000u, TbDtype.Fp8E4M3Fn, TbConvMode.Saturate, TbConvFlags.EmulateFtz | TbConvFlags.RejectSubnorm, out edgeOut) == TbStatus.ErrFtzDetected,
            "W10 TB: EmulateFtz + RejectSubnorm returns ErrFtzDetected");
        Check(SeamTensorBridgeOracleService.Fp32BitsToFp8(0x80000000u, TbDtype.Fp8E4M3Fnuz, TbConvMode.Strict, TbConvFlags.RejectNegZero, out edgeOut) == TbStatus.ErrSignedZero,
            "W10 TB: RejectNegZero rejects -0.0");
        Check(SeamTensorBridgeOracleService.ConvertFp8Element(0x3C, TbDtype.Fp8E5M2, TbDtype.Fp8E4M3Fn, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect, out edgeOut) == TbStatus.ErrUnsupportedDtype,
            "W10 TB: rejects E5M2 element conversion");
        Check(SeamTensorBridgeOracleService.ConvertFp8Element(0x3C, TbDtype.Fp8Ambiguous, TbDtype.Fp8E4M3Fn, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect, out edgeOut) == TbStatus.ErrAmbiguousDtype,
            "W10 TB: rejects ambiguous element conversion");
        Check(SeamTensorBridgeOracleService.TbStatusStr(TbStatus.ErrAmbiguousDtype) == "TB_ERR_AMBIGUOUS_DTYPE" &&
              SeamTensorBridgeOracleService.TbDtypeStr(TbDtype.Fp8E4M3Fnuz) == "fp8_e4m3fnuz" &&
              SeamTensorBridgeOracleService.TbVendorStr(TbVendor.Xe2BmgG31) == "xe2_bmg_g31",
            "W10 TB: status/dtype/vendor string helpers exact");
        Check(SeamTensorBridgeOracleService.Nvfp4FpmaE2m1ToE4m3Fn(2, 0x63, false, out edgeOut) == TbStatus.ErrInvalidScale,
            "W10 TB FPMA: rejects prefolded scale > 0x62");
        Check(SeamTensorBridgeOracleService.Nvfp4FpmaE2m1ToE4m3Fn(7, 0x20, true, out edgeOut) == TbStatus.Ok && edgeOut == 0x00,
            "W10 TB FPMA: groupIsZero forces structural zero 0x00");

        // Exhaustive 4,096-pair TensorBridge FPMA check (exact 1,092 / 484 / 8 & 72 / 118 / 8!)
        int underflow = 0, nanScales = 0, negScales = 0, active = 0, exact = 0, ulp1 = 0, gt1 = 0;
        int subPairs = 0, subExact = 0, subUlp1 = 0, subGt1 = 0, badGt1 = 0;
        for (int sRaw = 0; sRaw < 256; sRaw++) {
            byte pre; bool uz;
            TbStatus st = SeamTensorBridgeOracleService.Nvfp4PrefoldScaleE4m3Fn((byte)sRaw, out pre, out uz);
            if (sRaw == 0x7F || sRaw == 0xFF) { if (st == TbStatus.ErrNanCode) nanScales++; continue; }
            if (sRaw >= 0x80) { if (st == TbStatus.ErrInvalidScale) negScales++; continue; }
            if (sRaw < SeamTensorBridgeOracleService.TbFpmaScaleMinRaw) {
                if (uz && pre == 0) underflow++;
                continue;
            }
            bool sNaN;
            double sVal = W10OracleE4M3ToF64((byte)sRaw, false, out sNaN);
            for (int qw = 0; qw < 16; qw++) {
                byte got;
                SeamTensorBridgeOracleService.Nvfp4FpmaE2m1ToE4m3Fn((byte)qw, pre, false, out got);
                byte r = W10OracleF64ToE4M3Rne(sVal * W10OracleE2M1ToF64((byte)qw) / 6.0, false, false);
                int diff = Math.Abs((r & 0x7F) - (got & 0x7F));
                active++;
                if (diff == 0) exact++;
                else if (diff == 1) ulp1++;
                else { gt1++; if (sRaw > 0x1F || (qw & 7) != 1) badGt1++; }
                if ((qw & 7) == 1) {
                    subPairs++;
                    if (diff == 0) subExact++;
                    else if (diff == 1) subUlp1++;
                    else subGt1++;
                }
            }
        }
        Check(underflow == 28 && nanScales == 2 && negScales == 127, "W10 TB FPMA: scale partitions exact (28/2/127)");
        Check(active == 1584 && exact == 1092 && ulp1 == 484 && gt1 == 8 && badGt1 == 0,
            "W10 TB FPMA: active pairs match arXiv:2612.39491 exact counts (1092/484/8)");
        Check(subPairs == 198 && subExact == 72 && subUlp1 == 118 && subGt1 == 8,
            "W10 TB FPMA: subnormal pairs match exact counts (72/118/8)");
    }

    // =========================================================================
    // Part 3 — Unified ArcaneWorkbenchServices Facade & Dispose() Guards
    // =========================================================================

    static void CheckTrackW10WorkbenchFacadeAndDispose()
    {
        string ws = Path.Combine(Path.GetTempPath(), "arcane_w10_ws_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        try {
            byte[] pwrUtf16Le = W10WithBom(new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(false, false, false), W10SamplePowercfg("0x00000002"));
            string goodDigest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            string[] eightGood = Enumerable.Repeat(goodDigest, 8).ToArray();
            string cacheDir = Path.Combine(ws, "neo_cache");

            ArcaneWorkbenchServices svc;
            using (svc = ArcaneWorkbenchServices.CreateDefault(ws)) {
                // ParseWhea17XmlUtc (string & byte[])
                string xml = "<Events>" + W10WheaEventXml(recordId: 77) + "</Events>";
                Check(svc.ParseWhea17XmlUtc(xml).Events[0].EventRecordId == 77, "W10 Facade: ParseWhea17XmlUtc(string) works");
                Check(svc.ParseWhea17XmlUtc(W10WithBom(new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(false, false, true), xml)).Events[0].EventRecordId == 77,
                    "W10 Facade: ParseWhea17XmlUtc(byte[]) handles UTF-16LE BOM");

                // EvaluateK7DoctorGuard end-to-end with PS 5.1 BOM powercfg + secret redaction
                var guardReport = svc.EvaluateK7DoctorGuard(new K7DoctorGuardRequest {
                    WheaXml = xml,
                    PowercfgOutputBytes = pwrUtf16Le,
                    RunCacheGuard = true,
                    CacheDir = cacheDir,
                    AllowedRoots = new[] { ws },
                    Environ = new Dictionary<string, string> {
                        ["NEO_CACHE_PERSISTENT"] = "1",
                        ["NEO_CACHE_DIR"] = cacheDir + " "
                    },
                    IsNtMode = true,
                    WinAttrsFn = _ => null,
                    CanaryReceiptJson = W10ValidCanaryJson(),
                    CanaryDigests = eightGood,
                    CanaryOptions = new K7CanaryOptions { RequireBattlemage = true },
                    DoctorV2ReportJson = W10ValidDoctorV2Json()
                });
                Check(guardReport.OverallStatus == "warn" &&
                      guardReport.AspmWhea.Win11AspmAcWheaRisk &&
                      guardReport.CacheGuard.SafePath &&
                      guardReport.TrailingSpaceEnvIssues.Length == 1 &&
                      guardReport.CanaryValidation.GatePassed &&
                      guardReport.DigestCheck.Valid &&
                      guardReport.DoctorV2Validation.Valid &&
                      guardReport.Findings.All(f => !f.Remediation.Contains("&&")),
                    "W10 Facade: EvaluateK7DoctorGuard combines K7 checks cleanly without &&");

                // VerifySeamMerkleProof
                byte[] l0, l1, root;
                SeamTensorBridgeOracleService.HashFp32LeafBits(new[] { 0x3F800000u }, 0, 1, 0ul, SeamFp32Mode.Canonical, 0u, out l0);
                SeamTensorBridgeOracleService.HashFp32LeafBits(new[] { 0x40000000u }, 0, 1, 1ul, SeamFp32Mode.Canonical, 0u, out l1);
                SeamMerkleProof proof;
                SeamTensorBridgeOracleService.ProveFromLeaves(new[] { l0, l1 }, 2, 1, out proof, out root);
                Check(svc.VerifySeamMerkleProof(l1, 1, 2, proof, root) == SeamStatus.Ok,
                    "W10 Facade: VerifySeamMerkleProof accepts valid proof");

                // ConvertTensorBridgeFp8
                var convRefused = svc.ConvertTensorBridgeFp8(0x7E, TbDtype.Fp8E4M3Fn, TbDtype.Fp8E4M3Fnuz);
                Check(convRefused.Status == TbStatus.ErrDialectMismatch, "W10 Facade: ConvertTensorBridgeFp8 refuses silent cross-dialect");
                var convOk = svc.ConvertTensorBridgeFp8(0x7E, TbDtype.Fp8E4M3Fn, TbDtype.Fp8E4M3Fnuz, TbConvMode.Saturate, TbConvFlags.AllowCrossDialect);
                Check(convOk.Status == TbStatus.Ok && convOk.OutputCode == 0x7F && convOk.Stats.OverflowSatCount == 1,
                    "W10 Facade: ConvertTensorBridgeFp8 saturates 448.0 -> 240.0 explicitly");

                // SplitK6Ue8m0Scale
                var scDirect = svc.SplitK6Ue8m0Scale(128);
                var scSplit = svc.SplitK6Ue8m0Scale(129);
                Check(scDirect.Status == TbStatus.Ok && scDirect.Scale.DirectValid && !scDirect.Scale.RequiresSplitScale &&
                      scSplit.Status == TbStatus.Ok && !scSplit.Scale.DirectValid && scSplit.Scale.RequiresSplitScale,
                    "W10 Facade: SplitK6Ue8m0Scale enforces exact 128 direct / 129 split boundary");
            }

            // Dispose guards
            Check(W10Throws<ObjectDisposedException>(() => svc.EvaluateK7DoctorGuard(new K7DoctorGuardRequest())),
                "W10 Facade: EvaluateK7DoctorGuard throws after Dispose");
            Check(W10Throws<ObjectDisposedException>(() => svc.ParseWhea17XmlUtc("<Events/>")),
                "W10 Facade: ParseWhea17XmlUtc(string) throws after Dispose");
            Check(W10Throws<ObjectDisposedException>(() => svc.ParseWhea17XmlUtc(Encoding.UTF8.GetBytes("<Events/>"))),
                "W10 Facade: ParseWhea17XmlUtc(byte[]) throws after Dispose");
            Check(W10Throws<ObjectDisposedException>(() => svc.VerifySeamMerkleProof(new byte[32], 0, 1, new SeamMerkleProof(), new byte[32])),
                "W10 Facade: VerifySeamMerkleProof throws after Dispose");
            Check(W10Throws<ObjectDisposedException>(() => svc.ConvertTensorBridgeFp8(0x38, TbDtype.Fp8E4M3Fn, TbDtype.Fp8E4M3Fn)),
                "W10 Facade: ConvertTensorBridgeFp8 throws after Dispose");
            Check(W10Throws<ObjectDisposedException>(() => svc.SplitK6Ue8m0Scale(129)),
                "W10 Facade: SplitK6Ue8m0Scale throws after Dispose");
        } finally {
            try { Directory.Delete(ws, true); } catch { }
        }
    }
}
