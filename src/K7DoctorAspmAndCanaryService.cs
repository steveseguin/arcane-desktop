using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ArcaneDesktop
{
    internal static class K7DoctorConstants
    {
        internal const string SchemaVersion = "arcane.doctor.v2";
        internal const int FileAttributeReparsePoint = 0x0400;
        internal const uint InvalidFileAttributes = 0xFFFFFFFFu;

        internal const int MaxWheaXmlBytes = 16 * 1024 * 1024;
        internal const int MaxXmlDepth = 64;
        internal const int MaxXmlElements = 200000;
        internal const int MaxXmlAttrsPerElem = 64;

        internal const string WheaProviderName = "Microsoft-Windows-WHEA-Logger";

        internal static readonly HashSet<int> WheaCorrectedEventIds = new HashSet<int> { 17 };
        internal static readonly HashSet<int> WheaFatalEventIds = new HashSet<int> { 18, 47 };
        internal static readonly HashSet<int> WheaConditionalEventIds = new HashSet<int> { 19 };
        internal static readonly HashSet<int> WheaTargetEventIds = new HashSet<int> { 17, 18, 19, 47 };

        internal static readonly HashSet<string> NtfsReservedStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        internal static readonly string[] PosixForbiddenTreeRoots = {
            "/bin", "/sbin", "/usr", "/etc", "/lib", "/lib64", "/boot", "/dev", "/proc", "/sys", "/root"
        };

        internal static readonly HashSet<string> PosixForbiddenExactRoots = new HashSet<string>(StringComparer.Ordinal) {
            "/", "/var", "/opt", "/home", "/Users"
        };

        internal static readonly string[] WinForbiddenTreeSubdirs = {
            "windows", "program files", "program files (x86)", "recovery",
            "system volume information", "$recycle.bin", "perflogs"
        };

        internal static readonly Dictionary<string, HashSet<int>> SupportedBattlemageCores =
            new Dictionary<string, HashSet<int>>(StringComparer.Ordinal) {
                ["bmg_g31"] = new HashSet<int> { 20, 32 },
                ["bmg_g21"] = new HashSet<int> { 16, 20 }
            };

        internal static readonly HashSet<string> AllKnownArchTargets = new HashSet<string>(StringComparer.Ordinal) {
            "bmg_g31", "bmg_g21", "xe1", "xe2_igpu", "xe3_igpu"
        };

        internal static readonly HashSet<string> XmlPredefinedEntities = new HashSet<string>(StringComparer.Ordinal) {
            "lt", "gt", "amp", "quot", "apos"
        };

        internal static readonly HashSet<string> XmlAllowedEncodings = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "utf-8", "utf8", "utf-16", "utf16", "utf-16le", "utf-16be"
        };

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    internal class K7GuardException : Exception
    {
        internal string Code { get; }

        internal K7GuardException(string code, string message)
            : base(code + ": " + message)
        {
            Code = code ?? "K7_GUARD_ERROR";
        }
    }

    internal sealed class K7WheaParseException : K7GuardException
    {
        internal K7WheaParseException(string code, string message) : base(code, message) { }
    }

    internal sealed class K7JsonValidationException : K7GuardException
    {
        internal K7JsonValidationException(string code, string message) : base(code, message) { }
    }

    internal sealed class K7Finding
    {
        internal string Code { get; set; } = "";
        internal string Severity { get; set; } = "info";
        internal string Component { get; set; } = "";
        internal string GpuBdf { get; set; }
        internal string Message { get; set; } = "";
        internal string Remediation { get; set; } = "";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["code"] = Code,
                ["severity"] = Severity,
                ["component"] = Component,
                ["gpu_bdf"] = GpuBdf,
                ["message"] = Message,
                ["remediation"] = Remediation
            };
        }
    }

    internal sealed class K7WheaEventRecord
    {
        internal long? EventRecordId { get; set; }
        internal int EventId { get; set; }
        internal string Provider { get; set; } = "";
        internal string TimestampUtc { get; set; } = "";
        internal DateTimeOffset Timestamp { get; set; }
        internal double EpochSeconds { get; set; }
        internal string Severity { get; set; } = "corrected";
        internal string[] Bdfs { get; set; } = Array.Empty<string>();
        internal int EcrcCount { get; set; }
    }

    internal sealed class K7WheaParseResult
    {
        internal K7WheaEventRecord[] Events { get; set; } = Array.Empty<K7WheaEventRecord>();
        internal int IgnoredNonWhea { get; set; }
        internal int IgnoredOtherEventIds { get; set; }
        internal int IgnoredOtherBdf { get; set; }
        internal int DuplicateRecordIds { get; set; }
    }

    internal sealed class K7PowercfgAspmInfo
    {
        internal string AcPolicyHex { get; set; } = "unknown";
        internal string DcPolicyHex { get; set; }
        internal string PcieAspmState { get; set; } = "unknown";
        internal string Label { get; set; } = "Unknown";
    }

    internal sealed class K7AerWheaSummary
    {
        internal string Classification { get; set; } = "NOT_MEASURED";
        internal int CorrectedTotal { get; set; }
        internal int UncorrectedTotal { get; set; }
        internal int EcrcCount { get; set; }
        internal double PeakBurstPerSec { get; set; }
        internal double SteadyRatePerSec { get; set; }
        internal int FaultDeltaSession { get; set; }
        internal int Recent1hCount { get; set; }
        internal bool ActiveBurst { get; set; }
        internal string[] SourceBdfs { get; set; } = Array.Empty<string>();
        internal string AspmAcPolicyHex { get; set; }
        internal bool ColdRampAttributedToAspm { get; set; }

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["classification"] = Classification,
                ["corrected_total"] = CorrectedTotal,
                ["uncorrected_total"] = UncorrectedTotal,
                ["ecrc_count"] = EcrcCount,
                ["peak_burst_per_sec"] = PeakBurstPerSec,
                ["steady_rate_per_sec"] = SteadyRatePerSec,
                ["fault_delta_session"] = FaultDeltaSession,
                ["recent_1h_count"] = Recent1hCount,
                ["active_burst"] = ActiveBurst,
                ["source_bdfs"] = SourceBdfs ?? Array.Empty<string>(),
                ["aspm_ac_policy_hex"] = AspmAcPolicyHex,
                ["cold_ramp_attributed_to_aspm"] = ColdRampAttributedToAspm
            };
        }
    }

    internal sealed class K7AspmWheaParseStats
    {
        internal int MatchedEvents { get; set; }
        internal int IgnoredNonWhea { get; set; }
        internal int IgnoredOtherEventIds { get; set; }
        internal int IgnoredOtherBdf { get; set; }
        internal int DuplicateRecordIds { get; set; }
    }

    internal sealed class K7AspmWheaCorrelationResult
    {
        internal bool Measured { get; set; }
        internal K7PowercfgAspmInfo Aspm { get; set; } = new K7PowercfgAspmInfo();
        internal string Win11AspmAcSetting { get; set; } = "unknown";
        internal bool Win11AspmAcWheaRisk { get; set; }
        internal K7AerWheaSummary AerWhea { get; set; } = new K7AerWheaSummary();
        internal int? IdleCorrectedCount { get; set; }
        internal int? ActiveCorrectedCount { get; set; }
        internal int? ActiveMinusIdleDelta { get; set; }
        internal string DeltaStatus { get; set; } = "NOT_MEASURED";
        internal string BeginnerHint { get; set; } = "";
        internal string DisplayStatusLabel { get; set; } = "Not Checked";
        internal string PlainEnglishSummary { get; set; } = "";
        internal string ReadonlyCheckCommand { get; set; } = K7DoctorAspmAndCanaryService.ReadonlyAspmCheckCommand;
        /// <summary>
        /// Raw powercfg remediation command. UI callers must NEVER render this field
        /// without pairing it with <see cref="K7DoctorAspmAndCanaryService.PowerShellAdminPrefix"/>
        /// (prefer <see cref="OptionalUserRemediationInstructions"/>).
        /// </summary>
        internal string OptionalUserRemediationCommand { get; set; } = K7DoctorAspmAndCanaryService.OptionalAspmOffCommand;
        internal string OptionalUserRemediationInstructions { get; set; } =
            K7DoctorAspmAndCanaryService.PowerShellAdminPrefix + ", then run: `" +
            K7DoctorAspmAndCanaryService.OptionalAspmOffCommand + "`.";
        internal bool MutatedSystem { get; set; }
        internal K7AspmWheaParseStats ParseStats { get; set; } = new K7AspmWheaParseStats();
        internal K7Finding[] Findings { get; set; } = Array.Empty<K7Finding>();
    }

    internal sealed class K7TrailingSpaceEnvIssue
    {
        internal string VariableName { get; set; } = "";
        internal string RawValueRedacted { get; set; } = "";
        internal string TrimmedValueRedacted { get; set; } = "";
        internal int TrailingWhitespaceLength { get; set; }
        internal string Code { get; set; } = "CMD_TRAILING_SPACE_ENV";
        internal string Message { get; set; } = "";
    }

    internal sealed class K7CacheGuardResult
    {
        internal string NeoCachePersistent { get; set; }
        internal string NeoCacheDir { get; set; }
        internal bool NeoCacheDirWritable { get; set; }
        internal long? NeoCacheFreeMiB { get; set; }
        internal string SyclCachePersistentEnv { get; set; }
        internal bool SyclReadonlyContainerCrashRisk { get; set; }
        internal bool ColdLoadRisk { get; set; }
        internal string Status { get; set; } = "fail"; // "ok" | "warn" | "fail"
        internal string Error { get; set; }
        internal bool SafePath { get; set; }
        internal bool PosixWorldWritable { get; set; }
        internal bool SyclL0V2CrashRisk { get; set; }
        internal string[] UnsetEnvVars { get; set; } = Array.Empty<string>();
        internal Dictionary<string, string> SetEnvVars { get; set; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
        internal K7TrailingSpaceEnvIssue[] TrailingSpaceIssues { get; set; } =
            Array.Empty<K7TrailingSpaceEnvIssue>();
        internal K7Finding[] Findings { get; set; } = Array.Empty<K7Finding>();

        internal Dictionary<string, object> ToDoctorV2CacheObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["neo_cache_persistent"] = NeoCachePersistent,
                ["neo_cache_dir"] = NeoCacheDir,
                ["neo_cache_dir_writable"] = NeoCacheDirWritable,
                ["neo_cache_free_mib"] = NeoCacheFreeMiB,
                ["sycl_cache_persistent_env"] = SyclCachePersistentEnv,
                ["sycl_readonly_container_crash_risk"] = SyclReadonlyContainerCrashRisk,
                ["cold_load_risk"] = ColdLoadRisk,
                ["status"] = Status,
                ["error"] = Error
            };
        }
    }

    internal sealed class K7CanaryOptions
    {
        internal int MaxRegSrc0Mismatches { get; set; }
        internal int MaxNullSrc0Mismatches { get; set; }
        internal double MaxAbsDriftTol { get; set; }
        internal int MinWarmupIters { get; set; } = 2;
        internal int MinTimedIters { get; set; } = 8;
        internal int MinDpasIters { get; set; } = 8;
        internal bool RequireBattlemage { get; set; }
        internal int ExpectedDigestCount { get; set; } = 8;
    }

    internal sealed class K7DpasDigestCheckResult
    {
        internal bool Valid { get; set; }
        internal int DigestCount { get; set; }
        internal int ExpectedCount { get; set; } = 8;
        internal int UniqueDigestCount { get; set; }
        internal string CanonicalDigest { get; set; }
        internal string ErrorCode { get; set; }
        internal string ErrorMessage { get; set; }
    }

    internal sealed class K7CanaryValidationResult
    {
        internal bool ReceiptValid { get; set; }
        internal bool GatePassed { get; set; }
        internal string ArchTarget { get; set; }
        internal bool EuDefect31828Detected { get; set; }
        internal bool NondeterminismDetected { get; set; }
        internal bool CanaryDigestsChecked { get; set; }
        internal bool CanaryDigestsVerified { get; set; }
        internal int UniqueCanaryDigestCount { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal K7Finding[] Findings { get; set; } = Array.Empty<K7Finding>();
        internal Dictionary<string, object> DoctorV2Canaries { get; set; } =
            new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class K7DoctorV2ValidationResult
    {
        internal bool Valid { get; set; }
        internal string SchemaVersion { get; set; }
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal string EchoHostname { get; set; }
        internal string EchoArcaneVersion { get; set; }
        internal Dictionary<string, object> RedactedReport { get; set; }
    }

    internal sealed class K7DoctorGuardRequest
    {
        internal string WheaXml { get; set; }
        internal byte[] WheaXmlBytes { get; set; }
        internal string IdleWheaXml { get; set; }
        internal string ActiveWheaXml { get; set; }
        internal string PowercfgOutput { get; set; }
        internal byte[] PowercfgOutputBytes { get; set; }
        internal string AspmAcOverride { get; set; }
        internal string GpuBdf { get; set; }
        internal string SessionStartUtc { get; set; }
        internal long? BaselineMaxRecordId { get; set; }
        internal int BaselineHistoricalCorrected { get; set; }
        internal string MeasurementEndUtc { get; set; }
        internal double SteadyWindowS { get; set; } = 10.0;

        internal bool RunCacheGuard { get; set; }
        internal string CacheDir { get; set; }
        internal IDictionary<string, string> Environ { get; set; }
        internal bool IsContainer { get; set; }
        internal bool? UrL0V2Enabled { get; set; }
        internal string[] AllowedRoots { get; set; }
        internal long MinFreeMiB { get; set; } = 512;
        internal bool ProbeWrite { get; set; } = true;
        internal bool AutoFix { get; set; }
        internal bool? IsNtMode { get; set; }
        internal Func<string, int?> WinAttrsFn { get; set; }

        internal string CanaryReceiptJson { get; set; }
        internal IList<string> CanaryDigests { get; set; }
        internal K7CanaryOptions CanaryOptions { get; set; }

        internal string DoctorV2ReportJson { get; set; }
        internal string DoctorV2SchemaJson { get; set; }
    }

    internal sealed class K7TextHygieneViolation
    {
        internal string Code { get; set; } = "";
        internal string MatchedToken { get; set; } = "";
        internal string Message { get; set; } = "";

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["code"] = Code ?? "",
                ["matched_token"] = MatchedToken ?? "",
                ["message"] = Message ?? ""
            };
        }
    }

    internal sealed class K7UserFacingTextHygieneResult
    {
        internal bool Clean { get; set; } = true;
        internal K7TextHygieneViolation[] Violations { get; set; } = Array.Empty<K7TextHygieneViolation>();

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["clean"] = Clean,
                ["violations"] = (Violations ?? Array.Empty<K7TextHygieneViolation>())
                    .Select(v => v.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class K7Age10To80CheckItem
    {
        internal string Id { get; set; } = "";
        internal string MachineStatus { get; set; } = "skip";
        internal string DisplayStatus { get; set; } = "Not Checked";
        internal string PlainEnglishSummary { get; set; } = "";
        internal string ActionStep { get; set; } = "";
        internal bool NonFatal { get; set; } = true;

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["id"] = Id ?? "",
                ["machine_status"] = MachineStatus ?? "",
                ["display_status"] = DisplayStatus ?? "",
                ["plain_english_summary"] = PlainEnglishSummary ?? "",
                ["action_step"] = ActionStep ?? "",
                ["non_fatal"] = NonFatal
            };
        }
    }

    internal sealed class K7Age10To80DoctorSummary
    {
        internal string DisplayStatus { get; set; } = "All Clear";
        internal string Headline { get; set; } = "";
        internal string Summary { get; set; } = "";
        internal string AdminHint { get; set; } = "";
        internal K7Age10To80CheckItem[] Checks { get; set; } = Array.Empty<K7Age10To80CheckItem>();
        internal bool HygienePassed { get; set; } = true;

        internal Dictionary<string, object> ToPublicJsonObject()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["display_status"] = DisplayStatus ?? "",
                ["headline"] = Headline ?? "",
                ["summary"] = Summary ?? "",
                ["admin_hint"] = AdminHint ?? "",
                ["hygiene_passed"] = HygienePassed,
                ["checks"] = (Checks ?? Array.Empty<K7Age10To80CheckItem>())
                    .Select(c => c.ToPublicJsonObject()).ToArray()
            };
        }
    }

    internal sealed class K7DoctorGuardReport
    {
        internal string OverallStatus { get; set; } = "ok"; // "ok" | "warn" | "fail"
        internal K7AspmWheaCorrelationResult AspmWhea { get; set; }
        internal K7CacheGuardResult CacheGuard { get; set; }
        internal K7CanaryValidationResult CanaryValidation { get; set; }
        internal K7DpasDigestCheckResult DigestCheck { get; set; }
        internal K7DoctorV2ValidationResult DoctorV2Validation { get; set; }
        internal K7TrailingSpaceEnvIssue[] TrailingSpaceEnvIssues { get; set; } =
            Array.Empty<K7TrailingSpaceEnvIssue>();
        internal K7Finding[] Findings { get; set; } = Array.Empty<K7Finding>();
        internal string[] Errors { get; set; } = Array.Empty<string>();
        internal K7Age10To80DoctorSummary UserFriendlySummary { get; set; }
    }

    internal static class K7DoctorAspmAndCanaryService
    {
        internal const string PowerShellAdminPrefix =
            "Run PowerShell as Administrator (right-click Start -> Terminal (Admin) / PowerShell (Admin))";
        internal const string ReadonlyAspmCheckCommand =
            "powercfg /query SCHEME_CURRENT SUB_PCIEXPRESS ASPM";
        internal const string OptionalAspmOffCommand =
            "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0; powercfg /setactive SCHEME_CURRENT";
        internal const int Whea17ActiveBurstThreshold = 5;
        internal const string Whea17CalmExplanation =
            "Windows logged correctable graphics-card bus retries -- your PC is safe, and turning off PCIe Link State Power Management usually fixes it.";
        internal const string Whea17ActiveBurstCalmExplanation =
            "Windows logged an active burst of auto-corrected graphics-card bus retries (WHEA Event ID 17). " +
            "Your PC is safe and did not crash, though heavy sustained GPU runs should be paused until fixed. " +
            "Unlike uncorrectable/fatal hardware errors (Event ID 18/19/47), these are correctable graphics-card bus retries. " +
            "Turning off PCIe Link State Power Management usually fixes it.";

        internal static bool IsWhea17ActiveBurst(int recent1hCount)
        {
            return recent1hCount >= Whea17ActiveBurstThreshold;
        }
        internal const string WddmCommitCalmExplanation =
            "Windows memory is tight for big AI models -- close heavy browser tabs or pick a smaller model.";
        internal const string WddmPagefileProbeUnavailableExplanation =
            "Windows pagefile size could not be read right now (probe unavailable), so no out-of-memory alarm was raised.";

        static readonly Regex MachineDebugLeakRegex = new Regex(
            @"\b(?:dell\s*t2|desktop-esdvgjs|ai-5090|turind8|steve-b70s)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex InternalDebugJargonRegex = new Regex(
            @"\b(?:t2\s+r\d[a-z0-9-]*|r6b|r8c-?2|r9d|round-6|(?:wave|track)\s+w\d{1,2})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex HarshRawFailBadgeRegex = new Regex(
            @"(?<![A-Za-z0-9_])\[?\s*FAIL\s*\]?(?![A-Za-z0-9_])",
            RegexOptions.CultureInvariant);

        static readonly Regex PowerShellChainRegex = new Regex(
            @"\s*&&\s*",
            RegexOptions.CultureInvariant);
        static readonly Regex BdfExactRegex = new Regex(
            @"^[0-9a-f]{4}:[0-9a-f]{2}:[0-9a-f]{2}\.[0-7]$",
            RegexOptions.CultureInvariant);

        static readonly Regex BdfFindRegex = new Regex(
            @"\b(?:([0-9a-fA-F]{4}):)?([0-9a-fA-F]{2}):([0-9a-fA-F]{2})\.([0-7])\b",
            RegexOptions.CultureInvariant);

        static readonly Regex DrivePrefixRegex = new Regex(
            @"^[A-Za-z]:$",
            RegexOptions.CultureInvariant);

        static readonly Regex UrlSchemeRegex = new Regex(
            @"^[A-Za-z][A-Za-z0-9+.-]*://",
            RegexOptions.CultureInvariant);

        static readonly Regex ControlCharRegex = new Regex(
            @"[\x00-\x1f\x7f]",
            RegexOptions.CultureInvariant);

        static readonly Regex XmlDeclRegex = new Regex(
            @"<\?xml\s+version=[""']1\.0[""'](?:\s+encoding=[""']([^""']+)[""'])?(?:\s+standalone=[""'](?:yes|no)[""'])?\s*\?>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex XmlForbiddenDeclRegex = new Regex(
            @"<!\s*(DOCTYPE|ENTITY|ELEMENT|ATTLIST|NOTATION)\b|<\?xml-stylesheet\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex XmlEntityRefRegex = new Regex(
            @"&([A-Za-z_][A-Za-z0-9._:-]*);",
            RegexOptions.CultureInvariant);

        static readonly Regex WevtutilTextMarkerRegex = new Regex(
            @"^\s*(?:Event\[\d+\]\s*:|Log Name\s*:|Event ID\s*:|Source\s*:|Date\s*:|Task\s*:|Level\s*:|Opcode\s*:|Keyword\s*:|Computer\s*:)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        static readonly Regex WevtutilEmbeddedDateRegex = new Regex(
            @"^\s*Date:\s*\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        static readonly Regex EventRootStartRegex = new Regex(
            @"^<(?:[A-Za-z_][A-Za-z0-9._-]*:)?Event(?:\s|>|/)",
            RegexOptions.CultureInvariant);

        static readonly Regex IsoUtcRegex = new Regex(
            @"^(\d{4})-(\d{2})-(\d{2})[Tt](\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,9}))?([Zz]|[+-]\d{2}:\d{2})$",
            RegexOptions.CultureInvariant);

        static readonly Regex IsoDateTimeSchemaRegex = new Regex(
            @"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:[Zz]|[+-]\d{2}:\d{2})$",
            RegexOptions.CultureInvariant);

        static readonly Regex DateSchemaRegex = new Regex(
            @"^\d{4}-\d{2}-\d{2}$",
            RegexOptions.CultureInvariant);

        static readonly Regex UuidSchemaRegex = new Regex(
            @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
            RegexOptions.CultureInvariant);

        static readonly Regex PowercfgAcRegex = new Regex(
            @"Current\s+AC\s+Power\s+Setting\s+Index\s*:\s*0x([0-9a-fA-F]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex PowercfgDcRegex = new Regex(
            @"Current\s+DC\s+Power\s+Setting\s+Index\s*:\s*0x([0-9a-fA-F]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex DigestTokenRegex = new Regex(
            @"^(?:sha256:)?[0-9a-fA-F]{16,128}$",
            RegexOptions.CultureInvariant);

        static readonly Regex EmailPiiRegex = new Regex(
            @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
            RegexOptions.CultureInvariant);

        static readonly Regex MultiSlashRegex = new Regex(
            @"/+",
            RegexOptions.CultureInvariant);

        static readonly string[] TrailingSpaceWatchedKeys = {
            "NEO_CACHE_DIR",
            "SYCL_CACHE_PERSISTENT",
            "NEO_CACHE_PERSISTENT",
            "UR_LOADER_USE_LEVEL_ZERO_V2",
            "SYCL_UR_USE_LEVEL_ZERO_V2"
        };

        static readonly string[] SecretKeyMarkers = {
            "API_KEY", "APIKEY", "SECRET", "TOKEN", "PASSWORD", "PASSWD",
            "CREDENTIAL", "AUTH", "PRIVATE_KEY", "COOKIE"
        };

        static readonly DateTimeOffset UnixEpoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string lpFileName);

        // =====================================================================
        // Redaction & Pure-ASCII Strict JSON Helpers
        // =====================================================================

        internal static string RedactSafe(string text)
        {
            if (text == null) return null;
            string scrubbed = SwanSpeculativeToolGuard.RedactSecrets(text);
            scrubbed = EmailPiiRegex.Replace(scrubbed, "[REDACTED_EMAIL]");
            return scrubbed;
        }

        internal static object RedactJsonValue(object val, string keyName = null)
        {
            if (val == null) return null;
            if (!string.IsNullOrEmpty(keyName) && IsSecretKey(keyName)) {
                string s = val as string;
                if (s != null && s.Length == 0) return "";
                return "[REDACTED]";
            }
            if (val is string str) return RedactSafe(str);
            if (val is Dictionary<string, object> dict) {
                var copy = new Dictionary<string, object>(dict.Count, StringComparer.Ordinal);
                foreach (var kv in dict)
                    copy[kv.Key] = RedactJsonValue(kv.Value, kv.Key);
                return copy;
            }
            if (val is List<object> list) {
                var copy = new List<object>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    copy.Add(RedactJsonValue(list[i], null));
                return copy;
            }
            return val;
        }

        static bool IsSecretKey(string key)
        {
            string upper = key.ToUpperInvariant();
            for (int i = 0; i < SecretKeyMarkers.Length; i++) {
                if (upper.IndexOf(SecretKeyMarkers[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        internal static object ParseStrictJson(string raw)
        {
            if (raw == null)
                throw new K7JsonValidationException("JSON_BAD_TYPE", "JSON input is null.");
            string trimmed = raw.Length > 0 && raw[0] == '\uFEFF' ? raw.Substring(1) : raw;
            try {
                return K13StrictJsonParser.Parse(trimmed, 64);
            } catch (K13StrictJsonParser.StrictJsonException ex) {
                string msg = ex.Message ?? "";
                if (msg.IndexOf("Non-finite", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new K7JsonValidationException("JSON_NON_FINITE_CONSTANT", msg);
                if (msg.IndexOf("Duplicate", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new K7JsonValidationException("JSON_DUPLICATE_KEY", msg);
                throw new K7JsonValidationException("JSON_SYNTAX_ERROR", msg);
            }
        }

        internal static object ParseStrictJsonBytes(byte[] raw)
        {
            if (raw == null)
                throw new K7JsonValidationException("JSON_BAD_TYPE", "JSON byte input is null.");
            try {
                var utf8Strict = new UTF8Encoding(false, true);
                string text = utf8Strict.GetString(raw);
                return ParseStrictJson(text);
            } catch (DecoderFallbackException ex) {
                throw new K7JsonValidationException("JSON_BAD_UTF8", "Invalid UTF-8 JSON: " + ex.Message);
            }
        }

        internal static string SerializeAsciiJson(object value)
        {
            var sb = new StringBuilder(256);
            WriteAsciiJsonValue(sb, value);
            return sb.ToString();
        }

        static void WriteAsciiJsonValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is string s) { WriteAsciiJsonString(sb, s); return; }
            if (value is int i) { sb.Append(i.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is double d) {
                if (!K7DoctorConstants.IsFinite(d))
                    throw new K7JsonValidationException("JSON_NON_FINITE_CONSTANT", "Cannot serialize non-finite float.");
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is float f) {
                double df = f;
                if (!K7DoctorConstants.IsFinite(df))
                    throw new K7JsonValidationException("JSON_NON_FINITE_CONSTANT", "Cannot serialize non-finite float.");
                sb.Append(df.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (value is IDictionary<string, object> dict) {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict) {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteAsciiJsonString(sb, kv.Key);
                    sb.Append(':');
                    WriteAsciiJsonValue(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            if (value is IEnumerable<object> seq) {
                sb.Append('[');
                bool first = true;
                foreach (object item in seq) {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteAsciiJsonValue(sb, item);
                }
                sb.Append(']');
                return;
            }
            if (value is string[] arr) {
                sb.Append('[');
                for (int idx = 0; idx < arr.Length; idx++) {
                    if (idx > 0) sb.Append(',');
                    if (arr[idx] == null) sb.Append("null");
                    else WriteAsciiJsonString(sb, arr[idx]);
                }
                sb.Append(']');
                return;
            }
            WriteAsciiJsonString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        static void WriteAsciiJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c > 0x7E)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        internal static List<string> FindNonFiniteNumbers(object obj, string path = "$")
        {
            var errs = new List<string>();
            FindNonFiniteWalk(obj, path, errs);
            return errs;
        }

        static void FindNonFiniteWalk(object obj, string path, List<string> errs)
        {
            if (obj == null || obj is bool || obj is string || obj is int || obj is long) return;
            if (obj is double d) {
                if (!K7DoctorConstants.IsFinite(d))
                    errs.Add(path + ": non-finite float " + d.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (obj is float f) {
                if (float.IsNaN(f) || float.IsInfinity(f))
                    errs.Add(path + ": non-finite float " + f.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (obj is IDictionary<string, object> dict) {
                foreach (var kv in dict)
                    FindNonFiniteWalk(kv.Value, path + "." + kv.Key, errs);
                return;
            }
            if (obj is IList<object> list) {
                for (int i = 0; i < list.Count; i++)
                    FindNonFiniteWalk(list[i], path + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", errs);
            }
        }

        // =====================================================================
        // Path & Reparse Helpers
        // =====================================================================

        internal static string NormalizeSlashes(string value)
        {
            return (value ?? "").Replace('\\', '/');
        }

        internal static bool IsNtfsReservedName(string component)
        {
            if (string.IsNullOrEmpty(component)) return false;
            string stripped = component.TrimEnd(' ', '.');
            if (stripped.Length == 0) return false;
            int dot = stripped.IndexOf('.');
            string stem = dot >= 0 ? stripped.Substring(0, dot) : stripped;
            stem = stem.Replace('\u00B9', '1').Replace('\u00B2', '2').Replace('\u00B3', '3');
            return K7DoctorConstants.NtfsReservedStems.Contains(stem);
        }

        static bool IsWinAbsolute(string norm)
        {
            return norm.Length >= 2 &&
                   DrivePrefixRegex.IsMatch(norm.Substring(0, 2)) &&
                   (norm.Length == 2 || norm[2] == '/');
        }

        static bool ValidatePathSyntax(string rawPath, out string normalized, out string errorReason)
        {
            normalized = null;
            errorReason = null;
            if (string.IsNullOrEmpty(rawPath) || string.IsNullOrWhiteSpace(rawPath)) {
                errorReason = "empty path";
                return false;
            }
            if (ControlCharRegex.IsMatch(rawPath)) {
                errorReason = "control character in path";
                return false;
            }
            string norm = NormalizeSlashes(rawPath);
            if (UrlSchemeRegex.IsMatch(norm)) {
                errorReason = "URL scheme rejected in filesystem path";
                return false;
            }
            if (norm.StartsWith("//?/", StringComparison.Ordinal) ||
                norm.StartsWith("//./", StringComparison.Ordinal)) {
                errorReason = "Win32 device namespace path rejected";
                return false;
            }
            if (norm.StartsWith("//", StringComparison.Ordinal)) {
                errorReason = "UNC / network path rejected";
                return false;
            }

            string[] parts = norm.Split('/');
            for (int i = 0; i < parts.Length; i++) {
                string part = parts[i];
                if (part.Length == 0) continue;
                if (i == 0 && DrivePrefixRegex.IsMatch(part)) continue;
                if (part == "..") {
                    errorReason = "path traversal ('..') rejected";
                    return false;
                }
                if (part.IndexOf(':') >= 0) {
                    errorReason = "NTFS alternate data stream or unexpected colon in segment '" + part + "'";
                    return false;
                }
                if (part != "." && (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal))) {
                    errorReason = "trailing dot or space in path segment '" + part + "'";
                    return false;
                }
                if (IsNtfsReservedName(part)) {
                    errorReason = "NTFS reserved device name rejected: '" + part + "'";
                    return false;
                }
            }

            if (!(IsWinAbsolute(norm) || norm.StartsWith("/", StringComparison.Ordinal))) {
                errorReason = "path must be absolute";
                return false;
            }
            normalized = norm;
            return true;
        }

        static string CheckForbiddenSystemRoot(string normPath, bool isNtMode)
        {
            string collapsed = MultiSlashRegex.Replace(normPath, "/").TrimEnd('/');
            if (collapsed.Length == 0) collapsed = "/";
            string low = collapsed.ToLowerInvariant();
            if (isNtMode || IsWinAbsolute(collapsed)) {
                if (DrivePrefixRegex.IsMatch(low))
                    return "bare drive root rejected: '" + collapsed + "'";
                if (IsWinAbsolute(low)) {
                    string tail = low.Length > 3 ? low.Substring(3) : "";
                    for (int i = 0; i < K7DoctorConstants.WinForbiddenTreeSubdirs.Length; i++) {
                        string forb = K7DoctorConstants.WinForbiddenTreeSubdirs[i];
                        if (tail == forb || tail.StartsWith(forb + "/", StringComparison.Ordinal))
                            return "Windows system directory rejected: '" + collapsed + "'";
                    }
                    if (tail == "programdata")
                        return "bare ProgramData root rejected: '" + collapsed + "'";
                }
            }
            if (K7DoctorConstants.PosixForbiddenExactRoots.Contains(collapsed))
                return "system or shared top-level root rejected: '" + collapsed + "'";
            for (int i = 0; i < K7DoctorConstants.PosixForbiddenTreeRoots.Length; i++) {
                string prefix = K7DoctorConstants.PosixForbiddenTreeRoots[i];
                if (low == prefix || low.StartsWith(prefix + "/", StringComparison.Ordinal))
                    return "POSIX system directory rejected: '" + collapsed + "'";
            }
            return null;
        }

        static int? Win32GetFileAttributes(string pathStr)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            uint attrs = GetFileAttributesW(pathStr);
            if (attrs == K7DoctorConstants.InvalidFileAttributes) {
                int err = Marshal.GetLastWin32Error();
                if (err == 2 || err == 3) return null;
                throw new IOException("GetFileAttributesW failed for '" + pathStr + "' (WinError " + err + ")");
            }
            return unchecked((int)attrs);
        }

        static bool CheckReparseOrSymlink(
            string pathStr,
            bool isNtMode,
            Func<string, int?> winAttrsFn,
            out string reason)
        {
            reason = null;
            Func<string, int?> attrsFn = winAttrsFn ?? (isNtMode ? (Func<string, int?>)Win32GetFileAttributes : null);

            if (attrsFn != null) {
                try {
                    int? attrs = attrsFn(pathStr);
                    if (attrs.HasValue && (attrs.Value & K7DoctorConstants.FileAttributeReparsePoint) != 0) {
                        reason = "FILE_ATTRIBUTE_REPARSE_POINT (0x" + attrs.Value.ToString("x", CultureInfo.InvariantCulture) + ")";
                        return true;
                    }
                } catch (Exception ex) {
                    reason = "reparse check failed closed: " + ex.Message;
                    return true;
                }
            }

            try {
                if (Directory.Exists(pathStr) || File.Exists(pathStr)) {
                    FileAttributes fa = File.GetAttributes(pathStr);
                    if ((fa & FileAttributes.ReparsePoint) != 0) {
                        reason = "FileAttributes.ReparsePoint rejected";
                        return true;
                    }
                }
            } catch (Exception ex) {
                reason = "attribute query failed closed: " + ex.Message;
                return true;
            }
            return false;
        }

        static string NormCompareKey(string normPath, bool isNtMode)
        {
            string s = MultiSlashRegex.Replace(normPath, "/").TrimEnd('/');
            if (s.Length == 0) s = "/";
            return isNtMode ? s.ToLowerInvariant() : s;
        }

        // =====================================================================
        // Subsystem 1: XML WHEA 17 UTC Correlator & ASPM AC=0x2 Guard
        // =====================================================================

        internal static string DecodeXmlBytes(byte[] raw)
        {
            if (raw == null)
                throw new K7WheaParseException("WEVTUTIL_EMPTY_INPUT", "Empty WHEA event log input");
            if (raw.Length > K7DoctorConstants.MaxWheaXmlBytes)
                throw new K7WheaParseException("XML_SIZE_LIMIT_EXCEEDED",
                    "XML input " + raw.Length + " bytes exceeds max " + K7DoctorConstants.MaxWheaXmlBytes + " bytes");

            string text;
            if (raw.Length >= 4 &&
                ((raw[0] == 0x00 && raw[1] == 0x00 && raw[2] == 0xFE && raw[3] == 0xFF) ||
                 (raw[0] == 0xFF && raw[1] == 0xFE && raw[2] == 0x00 && raw[3] == 0x00))) {
                throw new K7WheaParseException("XML_UNSUPPORTED_ENCODING", "UTF-32 XML encoding is rejected");
            }
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE) {
                try {
                    text = new UnicodeEncoding(false, false, true).GetString(raw, 2, raw.Length - 2);
                } catch (DecoderFallbackException ex) {
                    throw new K7WheaParseException("XML_BAD_UTF16", "Invalid UTF-16LE XML: " + ex.Message);
                }
            } else if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF) {
                try {
                    text = new UnicodeEncoding(true, false, true).GetString(raw, 2, raw.Length - 2);
                } catch (DecoderFallbackException ex) {
                    throw new K7WheaParseException("XML_BAD_UTF16", "Invalid UTF-16BE XML: " + ex.Message);
                }
            } else if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) {
                try {
                    text = new UTF8Encoding(false, true).GetString(raw, 3, raw.Length - 3);
                } catch (DecoderFallbackException ex) {
                    throw new K7WheaParseException("XML_BAD_UTF8", "Invalid UTF-8 XML: " + ex.Message);
                }
            } else {
                for (int i = 0; i < raw.Length; i++) {
                    if (raw[i] == 0x00)
                        throw new K7WheaParseException("XML_EMBEDDED_NUL",
                            "Embedded NUL bytes without UTF-16 BOM rejected (fail-closed)");
                }
                try {
                    text = new UTF8Encoding(false, true).GetString(raw);
                } catch (DecoderFallbackException ex) {
                    throw new K7WheaParseException("XML_BAD_UTF8", "Invalid UTF-8 XML: " + ex.Message);
                }
            }

            if (text.IndexOf('\0') >= 0)
                throw new K7WheaParseException("XML_EMBEDDED_NUL", "Decoded XML contains NUL character");
            return text;
        }

        static void PrecheckXmlSafety(string text)
        {
            if (text == null)
                throw new K7WheaParseException("WEVTUTIL_EMPTY_INPUT", "Empty WHEA event log input");
            if (Encoding.UTF8.GetByteCount(text) > K7DoctorConstants.MaxWheaXmlBytes)
                throw new K7WheaParseException("XML_SIZE_LIMIT_EXCEEDED",
                    "XML text exceeds max " + K7DoctorConstants.MaxWheaXmlBytes + " bytes");
            if (text.IndexOf('\0') >= 0)
                throw new K7WheaParseException("XML_EMBEDDED_NUL", "XML payload contains NUL character");

            string strippedWs = text.Replace("\t", "").Replace("\r", "").Replace("\n", "");
            if (ControlCharRegex.IsMatch(strippedWs))
                throw new K7WheaParseException("XML_CONTROL_CHAR", "Illegal control character in XML payload");

            foreach (Match m in XmlDeclRegex.Matches(text)) {
                string enc = m.Groups[1].Value;
                if (!string.IsNullOrEmpty(enc) && !K7DoctorConstants.XmlAllowedEncodings.Contains(enc)) {
                    throw new K7WheaParseException("XML_UNSUPPORTED_ENCODING",
                        "Unsupported XML declaration encoding '" + enc + "'");
                }
            }

            if (XmlForbiddenDeclRegex.IsMatch(text)) {
                throw new K7WheaParseException("XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
                    "DTD/ENTITY/ELEMENT/ATTLIST/NOTATION/xml-stylesheet declarations are forbidden");
            }

            foreach (Match m in XmlEntityRefRegex.Matches(text)) {
                string name = m.Groups[1].Value;
                if (!K7DoctorConstants.XmlPredefinedEntities.Contains(name)) {
                    throw new K7WheaParseException("XML_SECURITY_CUSTOM_ENTITY_FORBIDDEN",
                        "Non-predefined XML entity reference '&" + name + ";' rejected");
                }
            }
        }

        static void RejectWevtutilTextFormat(string text)
        {
            string stripped = text.TrimStart();
            if (stripped.Length == 0)
                throw new K7WheaParseException("WEVTUTIL_EMPTY_INPUT", "Empty WHEA event log input");

            if (!stripped.StartsWith("<", StringComparison.Ordinal)) {
                if (WevtutilTextMarkerRegex.IsMatch(stripped)) {
                    throw new K7WheaParseException(
                        "WEVTUTIL_TEXT_FORMAT_REJECTED",
                        "Detected `wevtutil /f:text` output (local time with bogus trailing 'Z'!). Re-run with `/f:xml`: " +
                        "wevtutil qe System /q:\"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (EventID=17 or EventID=18 or EventID=19 or EventID=47)]]\" /rd:true /f:xml /c:500");
                }
                throw new K7WheaParseException(
                    "WEVTUTIL_NOT_XML",
                    "Expected Windows Event XML (`/f:xml`), got non-XML text (refusing to guess timezone)");
            }

            if (WevtutilEmbeddedDateRegex.IsMatch(stripped)) {
                throw new K7WheaParseException(
                    "WEVTUTIL_TEXT_FORMAT_REJECTED",
                    "Detected `wevtutil /f:text` 'Date: ...Z' line (local time mislabeled as UTC); use `/f:xml`");
            }
        }

        sealed class SimpleXmlNode
        {
            internal string LocalName;
            internal Dictionary<string, string> Attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            internal List<SimpleXmlNode> Children = new List<SimpleXmlNode>();
            internal StringBuilder Text = new StringBuilder();
        }

        static SimpleXmlNode ParseSafeXmlTree(string text)
        {
            PrecheckXmlSafety(text);
            string stripped = text.TrimStart();
            RejectWevtutilTextFormat(stripped);

            string cleaned = XmlDeclRegex.Replace(stripped, "").TrimStart();
            if (!cleaned.StartsWith("<", StringComparison.Ordinal))
                throw new K7WheaParseException("WEVTUTIL_NOT_XML", "No XML root element after XML declaration");

            string payload = EventRootStartRegex.IsMatch(cleaned)
                ? "<Events>" + cleaned + "</Events>"
                : cleaned;

            var settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 1,
                MaxCharactersInDocument = K7DoctorConstants.MaxWheaXmlBytes,
                IgnoreProcessingInstructions = true,
                IgnoreComments = true,
                CheckCharacters = true,
                ConformanceLevel = ConformanceLevel.Document
            };

            var stack = new Stack<SimpleXmlNode>();
            SimpleXmlNode root = null;
            int elemCount = 0;

            try {
                using (var sr = new StringReader(payload))
                using (var reader = XmlReader.Create(sr, settings)) {
                    while (reader.Read()) {
                        switch (reader.NodeType) {
                            case XmlNodeType.DocumentType:
                            case XmlNodeType.EntityReference:
                            case XmlNodeType.Entity:
                            case XmlNodeType.Notation:
                                throw new K7WheaParseException(
                                    "XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN",
                                    "Forbidden DTD/entity/external reference construct");
                            case XmlNodeType.Element: {
                                int depth = stack.Count + 1;
                                elemCount++;
                                if (depth > K7DoctorConstants.MaxXmlDepth)
                                    throw new K7WheaParseException("XML_DEPTH_LIMIT_EXCEEDED",
                                        "XML nesting depth exceeded " + K7DoctorConstants.MaxXmlDepth);
                                if (elemCount > K7DoctorConstants.MaxXmlElements)
                                    throw new K7WheaParseException("XML_ELEMENT_LIMIT_EXCEEDED",
                                        "XML element count exceeded " + K7DoctorConstants.MaxXmlElements);
                                if (reader.AttributeCount > K7DoctorConstants.MaxXmlAttrsPerElem)
                                    throw new K7WheaParseException("XML_ATTR_LIMIT_EXCEEDED",
                                        "XML element attribute count exceeded " + K7DoctorConstants.MaxXmlAttrsPerElem);

                                var node = new SimpleXmlNode { LocalName = reader.LocalName };
                                bool isEmpty = reader.IsEmptyElement;
                                if (reader.HasAttributes) {
                                    while (reader.MoveToNextAttribute()) {
                                        if (reader.Prefix == "xmlns" || reader.Name == "xmlns") continue;
                                        node.Attrs[reader.Name] = reader.Value;
                                    }
                                    reader.MoveToElement();
                                }

                                if (stack.Count == 0) root = node;
                                else stack.Peek().Children.Add(node);

                                if (!isEmpty) stack.Push(node);
                                break;
                            }
                            case XmlNodeType.EndElement:
                                if (stack.Count > 0) stack.Pop();
                                break;
                            case XmlNodeType.Text:
                            case XmlNodeType.CDATA:
                            case XmlNodeType.Whitespace:
                            case XmlNodeType.SignificantWhitespace:
                                if (stack.Count > 0) stack.Peek().Text.Append(reader.Value);
                                break;
                        }
                    }
                }
            } catch (K7WheaParseException) {
                throw;
            } catch (XmlException ex) {
                string msg = ex.Message ?? "";
                if (msg.IndexOf("DTD", StringComparison.OrdinalIgnoreCase) >= 0) {
                    throw new K7WheaParseException("XML_SECURITY_DTD_OR_ENTITY_FORBIDDEN", msg);
                }
                if (msg.IndexOf("entity", StringComparison.OrdinalIgnoreCase) >= 0) {
                    throw new K7WheaParseException("XML_SECURITY_CUSTOM_ENTITY_FORBIDDEN", msg);
                }
                throw new K7WheaParseException("XML_MALFORMED", "Invalid WHEA XML: " + msg);
            }

            if (root == null)
                throw new K7WheaParseException("WEVTUTIL_NOT_XML", "No XML root element parsed");
            if (root.LocalName != "Events")
                throw new K7WheaParseException("WEVTUTIL_UNEXPECTED_ROOT",
                    "Expected <Events> or <Event> root element, got <" + root.LocalName + ">");
            return root;
        }

        internal static DateTimeOffset ParseSystemTimeUtc(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                throw new K7WheaParseException("WHEA_MISSING_SYSTEMTIME", "Missing Event/System/TimeCreated/@SystemTime");
            string s = raw.Trim();
            Match m = IsoUtcRegex.Match(s);
            if (!m.Success)
                throw new K7WheaParseException("WHEA_NON_UTC_OR_BAD_TIMESTAMP",
                    "Timestamp '" + raw + "' must be ISO-8601 with explicit UTC suffix ('Z' or '+00:00')");

            string tz = m.Groups[8].Value;
            if (tz != "Z" && tz != "z" && tz != "+00:00" && tz != "-00:00") {
                throw new K7WheaParseException("WHEA_NON_UTC_OFFSET",
                    "Event/System/TimeCreated/@SystemTime must be UTC, got offset '" + tz + "' in '" + raw + "'");
            }

            int year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int day = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            int hour = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            int minute = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
            int second = int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
            string frac = m.Groups[7].Value;
            long ticks = 0;
            if (!string.IsNullOrEmpty(frac)) {
                string frac7 = frac.Length >= 7 ? frac.Substring(0, 7) : frac.PadRight(7, '0');
                ticks = long.Parse(frac7, CultureInfo.InvariantCulture);
                // Match Python microsecond truncation parity cleanly.
                ticks = (ticks / 10L) * 10L;
            }

            try {
                var dtUtc = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc).AddTicks(ticks);
                return new DateTimeOffset(dtUtc, TimeSpan.Zero);
            } catch (ArgumentOutOfRangeException ex) {
                throw new K7WheaParseException("WHEA_INVALID_CALENDAR_TIME",
                    "Invalid UTC timestamp '" + raw + "': " + ex.Message);
            }
        }

        internal static string NormalizeBdf(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            Match m = BdfFindRegex.Match(raw);
            if (!m.Success) return null;
            string dom = m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value.ToLowerInvariant() : "0000";
            string cand = dom + ":" + m.Groups[2].Value.ToLowerInvariant() + ":" + m.Groups[3].Value.ToLowerInvariant() + "." + m.Groups[4].Value;
            return BdfExactRegex.IsMatch(cand) ? cand : null;
        }

        static Dictionary<string, string> ExtractEventDataFields(SimpleXmlNode eventElem)
        {
            var data = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < eventElem.Children.Count; i++) {
                SimpleXmlNode child = eventElem.Children[i];
                if (child.LocalName != "EventData") continue;
                for (int j = 0; j < child.Children.Count; j++) {
                    SimpleXmlNode item = child.Children[j];
                    if (item.LocalName != "Data") continue;
                    string name;
                    item.Attrs.TryGetValue("Name", out name);
                    string val = item.Text.ToString().Trim();
                    if (!string.IsNullOrEmpty(name))
                        data[name] = val;
                    else if (!string.IsNullOrEmpty(val) && !data.ContainsKey("_unnamed"))
                        data["_unnamed"] = val;
                }
            }
            return data;
        }

        static bool TryParseIntAutoBase(string raw, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        static string[] ExtractBdfsFromEventData(Dictionary<string, string> ed)
        {
            var bdfs = new List<string>();
            string[] keys = { "BDF", "PrimaryDeviceName", "SecondaryDeviceName", "DevicePath", "ErrorSource" };
            for (int i = 0; i < keys.Length; i++) {
                string val;
                if (ed.TryGetValue(keys[i], out val) && !string.IsNullOrEmpty(val)) {
                    string found = NormalizeBdf(val);
                    if (found != null && !bdfs.Contains(found)) bdfs.Add(found);
                }
            }

            string busS, devS, fnS;
            if (ed.TryGetValue("Bus", out busS) && ed.TryGetValue("Device", out devS) && ed.TryGetValue("Function", out fnS)) {
                int bus, dev, fn, dom = 0;
                string segS;
                if (!ed.TryGetValue("Segment", out segS)) ed.TryGetValue("Domain", out segS);
                bool domOk = string.IsNullOrEmpty(segS) || TryParseIntAutoBase(segS, out dom);
                if (domOk && TryParseIntAutoBase(busS, out bus) && TryParseIntAutoBase(devS, out dev) && TryParseIntAutoBase(fnS, out fn)) {
                    if (dom >= 0 && dom <= 0xFFFF && bus >= 0 && bus <= 0xFF && dev >= 0 && dev <= 0x1F && fn >= 0 && fn <= 7) {
                        string cand = string.Format(CultureInfo.InvariantCulture, "{0:x4}:{1:x2}:{2:x2}.{3}", dom, bus, dev, fn);
                        if (!bdfs.Contains(cand)) bdfs.Add(cand);
                    }
                }
            }
            return bdfs.ToArray();
        }

        static string ClassifyWheaEventSeverity(int eventId, Dictionary<string, string> ed)
        {
            string[] sevKeys = { "ErrorSeverity", "Severity", "ErrorType", "Fatal" };
            var sb = new StringBuilder();
            for (int i = 0; i < sevKeys.Length; i++) {
                string v;
                if (ed.TryGetValue(sevKeys[i], out v)) {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(v);
                }
            }
            string sevText = sb.ToString().ToLowerInvariant();
            if (sevText.Contains("uncorrected") || sevText.Contains("fatal") ||
                sevText.Contains("non-correctable") || sevText.Contains("true"))
                return "uncorrected";
            if (K7DoctorConstants.WheaFatalEventIds.Contains(eventId))
                return "uncorrected";
            if (K7DoctorConstants.WheaConditionalEventIds.Contains(eventId)) {
                if (sevText.Contains("corrected") || sevText.Contains("correctable"))
                    return "corrected";
                return "corrected";
            }
            return "corrected";
        }

        static int ExtractEcrcCount(Dictionary<string, string> ed)
        {
            string[] keys = { "ECRCCount", "EcrcCount", "ECRC", "ecrc_count" };
            for (int i = 0; i < keys.Length; i++) {
                string raw;
                if (ed.TryGetValue(keys[i], out raw) && TryParseIntAutoBase(raw, out int val) && val >= 0)
                    return val;
            }
            return 0;
        }

        internal static K7WheaParseResult ParseWheaXml(
            byte[] xmlBytes,
            bool requireWheaProvider = true,
            string targetBdf = null)
        {
            string text = DecodeXmlBytes(xmlBytes);
            return ParseWheaXml(text, requireWheaProvider, targetBdf);
        }

        internal static K7WheaParseResult ParseWheaXml(
            string xmlText,
            bool requireWheaProvider = true,
            string targetBdf = null)
        {
            if (xmlText == null)
                throw new K7WheaParseException("WEVTUTIL_EMPTY_INPUT", "Empty WHEA event log input");
            SimpleXmlNode root = ParseSafeXmlTree(xmlText);

            string normTargetBdf = null;
            if (targetBdf != null) {
                normTargetBdf = NormalizeBdf(targetBdf);
                if (normTargetBdf == null)
                    throw new K7WheaParseException("WHEA_BAD_BDF", "Invalid target PCI BDF: '" + targetBdf + "'");
            }

            var records = new List<K7WheaEventRecord>();
            var seenRecordIds = new HashSet<long>();
            int dupCount = 0;
            int ignoredNonWhea = 0;
            int ignoredOtherIds = 0;
            int ignoredOtherBdf = 0;

            for (int i = 0; i < root.Children.Count; i++) {
                SimpleXmlNode node = root.Children[i];
                if (node.LocalName != "Event") continue;

                SimpleXmlNode sysElem = null;
                for (int j = 0; j < node.Children.Count; j++) {
                    if (node.Children[j].LocalName == "System") {
                        sysElem = node.Children[j];
                        break;
                    }
                }
                if (sysElem == null)
                    throw new K7WheaParseException("WHEA_MISSING_SYSTEM", "<Event> missing <System> child");

                string providerName = "";
                int? eventId = null;
                long? recordId = null;
                string systemTimeRaw = null;

                for (int j = 0; j < sysElem.Children.Count; j++) {
                    SimpleXmlNode ch = sysElem.Children[j];
                    switch (ch.LocalName) {
                        case "Provider":
                            if (!ch.Attrs.TryGetValue("Name", out providerName)) providerName = "";
                            break;
                        case "EventID": {
                            string rawId = ch.Text.ToString().Trim();
                            if (!IsAllAsciiDigits(rawId) || !int.TryParse(rawId, NumberStyles.None, CultureInfo.InvariantCulture, out int eid))
                                throw new K7WheaParseException("WHEA_BAD_EVENT_ID", "Invalid EventID '" + rawId + "'");
                            eventId = eid;
                            break;
                        }
                        case "EventRecordID": {
                            string rawRec = ch.Text.ToString().Trim();
                            if (!IsAllAsciiDigits(rawRec) || !long.TryParse(rawRec, NumberStyles.None, CultureInfo.InvariantCulture, out long rid))
                                throw new K7WheaParseException("WHEA_BAD_RECORD_ID", "Invalid EventRecordID '" + rawRec + "'");
                            recordId = rid;
                            break;
                        }
                        case "TimeCreated":
                            ch.Attrs.TryGetValue("SystemTime", out systemTimeRaw);
                            break;
                    }
                }

                if (requireWheaProvider && !string.Equals(providerName, K7DoctorConstants.WheaProviderName, StringComparison.Ordinal)) {
                    ignoredNonWhea++;
                    continue;
                }
                if (!eventId.HasValue)
                    throw new K7WheaParseException("WHEA_MISSING_EVENT_ID", "<System> missing <EventID>");
                if (!K7DoctorConstants.WheaTargetEventIds.Contains(eventId.Value)) {
                    ignoredOtherIds++;
                    continue;
                }

                DateTimeOffset tsUtc = ParseSystemTimeUtc(systemTimeRaw);

                if (recordId.HasValue) {
                    if (!seenRecordIds.Add(recordId.Value)) {
                        dupCount++;
                        continue;
                    }
                }

                Dictionary<string, string> ed = ExtractEventDataFields(node);
                string[] bdfs = ExtractBdfsFromEventData(ed);
                if (normTargetBdf != null && bdfs.Length > 0 && !bdfs.Contains(normTargetBdf, StringComparer.Ordinal)) {
                    ignoredOtherBdf++;
                    continue;
                }

                double epochS = (tsUtc - UnixEpoch).TotalSeconds;
                records.Add(new K7WheaEventRecord {
                    EventRecordId = recordId,
                    EventId = eventId.Value,
                    Provider = providerName,
                    TimestampUtc = tsUtc.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture),
                    Timestamp = tsUtc,
                    EpochSeconds = epochS,
                    Severity = ClassifyWheaEventSeverity(eventId.Value, ed),
                    Bdfs = bdfs,
                    EcrcCount = ExtractEcrcCount(ed)
                });
            }

            records.Sort((a, b) => {
                int c = a.EpochSeconds.CompareTo(b.EpochSeconds);
                if (c != 0) return c;
                return (a.EventRecordId ?? 0L).CompareTo(b.EventRecordId ?? 0L);
            });

            return new K7WheaParseResult {
                Events = records.ToArray(),
                IgnoredNonWhea = ignoredNonWhea,
                IgnoredOtherEventIds = ignoredOtherIds,
                IgnoredOtherBdf = ignoredOtherBdf,
                DuplicateRecordIds = dupCount
            };
        }

        static bool IsAllAsciiDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++) {
                if (s[i] < '0' || s[i] > '9') return false;
            }
            return true;
        }

        internal static string DecodePowercfgBytes(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return "";
            if (raw.Length >= 4 &&
                ((raw[0] == 0x00 && raw[1] == 0x00 && raw[2] == 0xFE && raw[3] == 0xFF) ||
                 (raw[0] == 0xFF && raw[1] == 0xFE && raw[2] == 0x00 && raw[3] == 0x00))) {
                throw new K7WheaParseException("POWERCFG_UNSUPPORTED_ENCODING", "UTF-32 powercfg encoding is rejected");
            }
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return new UnicodeEncoding(false, false, false).GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                return new UnicodeEncoding(true, false, false).GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return new UTF8Encoding(false, false).GetString(raw, 3, raw.Length - 3);
            return new UTF8Encoding(false, false).GetString(raw);
        }

        internal static K7PowercfgAspmInfo ParsePowercfgAspmAcBytes(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return ParsePowercfgAspmAc(null);
            return ParsePowercfgAspmAc(DecodePowercfgBytes(raw));
        }

        internal static K7PowercfgAspmInfo ParsePowercfgAspmAc(string output)
        {
            if (string.IsNullOrEmpty(output)) {
                return new K7PowercfgAspmInfo {
                    AcPolicyHex = "unknown",
                    DcPolicyHex = null,
                    PcieAspmState = "unknown",
                    Label = "Unknown (powercfg output unavailable)"
                };
            }

            Match mAc = PowercfgAcRegex.Match(output);
            Match mDc = PowercfgDcRegex.Match(output);
            string acHex = mAc.Success ? NormalizeAspmHex(mAc.Groups[1].Value) : "unknown";
            string dcHex = mDc.Success ? NormalizeAspmHex(mDc.Groups[1].Value) : null;
            return BuildAspmInfo(acHex, dcHex);
        }

        static string NormalizeAspmHex(string rawHex)
        {
            int val;
            if (!int.TryParse(rawHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val))
                return "unknown";
            if (val == 0 || val == 1 || val == 2) return "0x" + val.ToString(CultureInfo.InvariantCulture);
            return "unknown";
        }

        static K7PowercfgAspmInfo BuildAspmInfo(string acHex, string dcHex)
        {
            switch (acHex) {
                case "0x0":
                    return new K7PowercfgAspmInfo { AcPolicyHex = "0x0", DcPolicyHex = dcHex, PcieAspmState = "disabled", Label = "Off" };
                case "0x1":
                    return new K7PowercfgAspmInfo { AcPolicyHex = "0x1", DcPolicyHex = dcHex, PcieAspmState = "l1", Label = "Moderate Power Savings (typically L1)" };
                case "0x2":
                    return new K7PowercfgAspmInfo { AcPolicyHex = "0x2", DcPolicyHex = dcHex, PcieAspmState = "l0s_l1", Label = "Maximum Power Savings (L0s+L1)" };
                default:
                    return new K7PowercfgAspmInfo { AcPolicyHex = "unknown", DcPolicyHex = dcHex, PcieAspmState = "unknown", Label = "Unknown" };
            }
        }

        internal static string ClassifyAerWhea(int correctedTotal, int uncorrectedTotal, double steadyRatePerSec)
        {
            if (uncorrectedTotal > 0) return "uncorrected_fatal";
            if (correctedTotal == 0) return "clean";
            if (steadyRatePerSec > 5.0) return "sustained_corrected";
            if (steadyRatePerSec <= 0.5) return "cold_ramp_benign";
            return "sustained_corrected";
        }

        internal static K7AspmWheaCorrelationResult CorrelateAspmAndWhea(
            string wheaXml,
            string powercfgOutput = null,
            string aspmAcOverride = null,
            string gpuBdf = null,
            string sessionStartUtc = null,
            long? baselineMaxRecordId = null,
            int baselineHistoricalCorrected = 0,
            string measurementEndUtc = null,
            double steadyWindowS = 10.0,
            string idleWheaXml = null,
            string activeWheaXml = null)
        {
            if (wheaXml == null && idleWheaXml == null && activeWheaXml == null) {
                K7PowercfgAspmInfo aspmOnly = aspmAcOverride != null
                    ? BuildAspmInfo(ValidateAspmOverride(aspmAcOverride), null)
                    : ParsePowercfgAspmAc(powercfgOutput);
                return new K7AspmWheaCorrelationResult {
                    Measured = false,
                    Aspm = aspmOnly,
                    Win11AspmAcSetting = aspmOnly.AcPolicyHex,
                    Win11AspmAcWheaRisk = false,
                    DeltaStatus = "NOT_MEASURED",
                    AerWhea = new K7AerWheaSummary {
                        Classification = "NOT_MEASURED",
                        AspmAcPolicyHex = (aspmOnly.AcPolicyHex == "0x0" || aspmOnly.AcPolicyHex == "0x1" || aspmOnly.AcPolicyHex == "0x2")
                            ? aspmOnly.AcPolicyHex : null
                    },
                    BeginnerHint = "Graphics-card bus retry history is not available yet (not checked).",
                    DisplayStatusLabel = "Not Checked",
                    PlainEnglishSummary = "Graphics-card bus retry history has not been checked yet.",
                    ReadonlyCheckCommand = ReadonlyAspmCheckCommand,
                    OptionalUserRemediationCommand = OptionalAspmOffCommand,
                    OptionalUserRemediationInstructions =
                        PowerShellAdminPrefix + ", then run: `" + OptionalAspmOffCommand + "`.",
                    MutatedSystem = false
                };
            }

            string effectiveXml = wheaXml ?? activeWheaXml ?? idleWheaXml;
            K7WheaParseResult parsed = ParseWheaXml(effectiveXml, true, gpuBdf);
            K7AspmWheaCorrelationResult result = CorrelateParsedWhea(
                parsed, powercfgOutput, aspmAcOverride, gpuBdf, sessionStartUtc,
                baselineMaxRecordId, baselineHistoricalCorrected, measurementEndUtc, steadyWindowS);

            if (idleWheaXml != null && activeWheaXml != null) {
                K7WheaParseResult idleParsed = ParseWheaXml(idleWheaXml, true, gpuBdf);
                K7WheaParseResult activeParsed = ParseWheaXml(activeWheaXml, true, gpuBdf);
                int idleCorr = idleParsed.Events.Count(e => e.Severity == "corrected" && e.EventId == 17);
                int activeCorr = activeParsed.Events.Count(e => e.Severity == "corrected" && e.EventId == 17);
                result.IdleCorrectedCount = idleCorr;
                result.ActiveCorrectedCount = activeCorr;
                result.ActiveMinusIdleDelta = activeCorr - idleCorr;
                result.DeltaStatus = "MEASURED";
            } else {
                result.DeltaStatus = "NOT_MEASURED";
            }

            return result;
        }

        internal static K7AspmWheaCorrelationResult CorrelateAspmAndWheaBytes(
            byte[] wheaXmlBytes,
            string powercfgOutput = null,
            string aspmAcOverride = null,
            string gpuBdf = null,
            string sessionStartUtc = null,
            long? baselineMaxRecordId = null,
            int baselineHistoricalCorrected = 0,
            string measurementEndUtc = null,
            double steadyWindowS = 10.0,
            byte[] powercfgOutputBytes = null)
        {
            string effPowercfg = powercfgOutput ?? (powercfgOutputBytes != null ? DecodePowercfgBytes(powercfgOutputBytes) : null);
            if (wheaXmlBytes == null)
                return CorrelateAspmAndWhea(null, effPowercfg, aspmAcOverride, gpuBdf, sessionStartUtc,
                    baselineMaxRecordId, baselineHistoricalCorrected, measurementEndUtc, steadyWindowS);
            string text = DecodeXmlBytes(wheaXmlBytes);
            return CorrelateAspmAndWhea(text, effPowercfg, aspmAcOverride, gpuBdf, sessionStartUtc,
                baselineMaxRecordId, baselineHistoricalCorrected, measurementEndUtc, steadyWindowS);
        }

        static string ValidateAspmOverride(string aspmAcOverride)
        {
            if (aspmAcOverride != "0x0" && aspmAcOverride != "0x1" && aspmAcOverride != "0x2" && aspmAcOverride != "unknown") {
                throw new K7WheaParseException("ASPM_BAD_POLICY",
                    "Invalid ASPM AC policy '" + aspmAcOverride + "'; expected 0x0, 0x1, 0x2, or unknown");
            }
            return aspmAcOverride;
        }

        static K7AspmWheaCorrelationResult CorrelateParsedWhea(
            K7WheaParseResult parsed,
            string powercfgOutput,
            string aspmAcOverride,
            string gpuBdf,
            string sessionStartUtc,
            long? baselineMaxRecordId,
            int baselineHistoricalCorrected,
            string measurementEndUtc,
            double steadyWindowS)
        {
            if (steadyWindowS <= 0.0 || !K7DoctorConstants.IsFinite(steadyWindowS))
                throw new K7WheaParseException("WHEA_BAD_WINDOW", "steady_window_s must be finite and > 0");
            if (baselineHistoricalCorrected < 0)
                throw new K7WheaParseException("WHEA_BAD_BASELINE", "baseline_historical_corrected must be >= 0");

            K7WheaEventRecord[] events = parsed.Events;
            K7PowercfgAspmInfo aspmInfo = aspmAcOverride != null
                ? BuildAspmInfo(ValidateAspmOverride(aspmAcOverride), null)
                : ParsePowercfgAspmAc(powercfgOutput);

            string acHex = aspmInfo.AcPolicyHex;
            string aspmSchemaHex = (acHex == "0x0" || acHex == "0x1" || acHex == "0x2") ? acHex : null;

            var correctedEvents = events.Where(e => e.Severity == "corrected").ToArray();
            var uncorrectedEvents = events.Where(e => e.Severity == "uncorrected").ToArray();
            int correctedTotal = baselineHistoricalCorrected + correctedEvents.Length;
            int uncorrectedTotal = uncorrectedEvents.Length;
            int ecrcTotal = events.Sum(e => e.EcrcCount);

            var buckets = new Dictionary<long, int>();
            for (int i = 0; i < correctedEvents.Length; i++) {
                long sec = (long)Math.Floor(correctedEvents[i].EpochSeconds);
                int prev;
                buckets.TryGetValue(sec, out prev);
                buckets[sec] = prev + 1;
            }
            double peakBurst = buckets.Count > 0 ? buckets.Values.Max() : 0.0;

            double steadyRate;
            int recent1hCount;
            if (correctedEvents.Length == 0) {
                steadyRate = 0.0;
                recent1hCount = 0;
            } else {
                double endEpoch = measurementEndUtc != null
                    ? (ParseSystemTimeUtc(measurementEndUtc) - UnixEpoch).TotalSeconds
                    : correctedEvents.Max(e => e.EpochSeconds);
                double windowStart = endEpoch - steadyWindowS;
                int inWindow = correctedEvents.Count(e => e.EpochSeconds > windowStart && e.EpochSeconds <= endEpoch);
                steadyRate = Math.Round(inWindow / steadyWindowS, 3, MidpointRounding.ToEven);
                double recent1hStart = endEpoch - 3600.0;
                recent1hCount = correctedEvents.Count(e => e.EpochSeconds > recent1hStart && e.EpochSeconds <= endEpoch);
            }

            double? startEpoch = sessionStartUtc != null
                ? (double?)(ParseSystemTimeUtc(sessionStartUtc) - UnixEpoch).TotalSeconds
                : null;

            int faultDeltaSession = 0;
            for (int i = 0; i < events.Length; i++) {
                K7WheaEventRecord ev = events[i];
                if (baselineMaxRecordId.HasValue && ev.EventRecordId.HasValue) {
                    if (ev.EventRecordId.Value > baselineMaxRecordId.Value) faultDeltaSession++;
                } else if (startEpoch.HasValue) {
                    if (ev.EpochSeconds >= startEpoch.Value) faultDeltaSession++;
                } else if (!baselineMaxRecordId.HasValue && !startEpoch.HasValue) {
                    faultDeltaSession++;
                }
            }

            var sourceBdfs = new List<string>();
            for (int i = 0; i < events.Length; i++) {
                for (int j = 0; j < events[i].Bdfs.Length; j++) {
                    string b = events[i].Bdfs[j];
                    if (!sourceBdfs.Contains(b)) sourceBdfs.Add(b);
                }
            }

            string classification = ClassifyAerWhea(correctedTotal, uncorrectedTotal, steadyRate);
            bool activeBurst = uncorrectedTotal == 0 && IsWhea17ActiveBurst(recent1hCount);
            bool win11Risk = acHex == "0x2" && correctedTotal > 0;
            bool coldRampAttrAspm = classification == "cold_ramp_benign" && acHex == "0x2";

            const string readonlyCheckCmd = ReadonlyAspmCheckCommand;
            const string optionalUserCmd = OptionalAspmOffCommand;
            const string optionalUserInstructions =
                PowerShellAdminPrefix + ", then run: `" + optionalUserCmd + "`.";
            string validFindingBdf = !string.IsNullOrEmpty(gpuBdf)
                ? NormalizeBdf(gpuBdf)
                : (sourceBdfs.Count > 0 ? sourceBdfs[0] : null);

            var findings = new List<K7Finding>();
            string beginnerHint = "No PCIe power-saving or graphics-card bus retry issues detected.";
            string displayStatus = "All Clear";
            string plainSummary = "Your graphics card connection and power settings look healthy.";

            if (classification == "uncorrected_fatal") {
                displayStatus = "Action Needed";
                beginnerHint = "Your computer logged serious uncorrectable/fatal hardware errors (Event ID 18/19/47), which are different from auto-corrected graphics-card bus retries (Event ID 17). " +
                    "Check that the card and power cables are seated firmly, update BIOS/drivers, and pause heavy workloads until this stops.";
                plainSummary = beginnerHint;
                findings.Add(new K7Finding {
                    Code = "WHEA_UNCORRECTED_FATAL",
                    Severity = "critical",
                    Component = "pcie_aer",
                    GpuBdf = validFindingBdf,
                    Message = string.Format(CultureInfo.InvariantCulture,
                        "{0} uncorrected/fatal WHEA hardware error(s) detected (Event ID 18/19/47; corrected_event17={1}, session_delta={2}, ASPM AC={3}).",
                        uncorrectedTotal, correctedTotal, faultDeltaSession, acHex),
                    Remediation = "Inspect PCIe seating/riser/PSU and check BIOS PCIe Gen/ASPM settings. " +
                        PowerShellAdminPrefix + " to run read-only check: `" + readonlyCheckCmd +
                        "`. Do not ignore uncorrected hardware errors."
                });
            } else if (classification == "sustained_corrected") {
                displayStatus = "Needs Attention (non-fatal)";
                beginnerHint = activeBurst ? Whea17ActiveBurstCalmExplanation : Whea17CalmExplanation;
                plainSummary = beginnerHint;
                findings.Add(new K7Finding {
                    Code = acHex == "0x2" ? "WIN11_ASPM_AC_0X2_WHEA17_SUSTAINED" : "WHEA17_SUSTAINED_CORRECTED",
                    Severity = "warn",
                    Component = "pcie_aer",
                    GpuBdf = validFindingBdf,
                    Message = activeBurst
                        ? string.Format(CultureInfo.InvariantCulture,
                            "Needs Attention (non-fatal): active burst of auto-corrected graphics-card bus retries at {0}/s (WHEA Event ID 17; recent_1h={1}, total={2}, peak={3}/s, session_delta={4}, ASPM AC={5}). Your PC is safe and did not crash; pause heavy sustained GPU runs until fixed. Distinct from uncorrectable/fatal hardware errors (Event ID 18/19/47).",
                            steadyRate, recent1hCount, correctedTotal, peakBurst, faultDeltaSession, acHex)
                        : string.Format(CultureInfo.InvariantCulture,
                            "Needs Attention (non-fatal): sustained correctable graphics-card bus retries at {0}/s (WHEA Event ID 17; total={1}, peak={2}/s, session_delta={3}, ASPM AC={4}). Your PC is safe.",
                            steadyRate, correctedTotal, peakBurst, faultDeltaSession, acHex),
                    Remediation = PowerShellAdminPrefix + ". Read-only check: `" + readonlyCheckCmd +
                        "`. Turning off PCIe Link State Power Management usually fixes it (optional user action, doctor is read-only): `" +
                        optionalUserCmd + "`. Also check GPU seating and power cables before resuming heavy sustained GPU runs."
                });
            } else if (classification == "cold_ramp_benign") {
                if (acHex == "0x2") {
                    displayStatus = "Action Recommended (non-fatal)";
                    beginnerHint = activeBurst ? Whea17ActiveBurstCalmExplanation : Whea17CalmExplanation;
                    plainSummary = "Windows is using Maximum Power Savings on the graphics card slot (AC=0x2). " + beginnerHint;
                    findings.Add(new K7Finding {
                        Code = "WIN11_ASPM_AC_0X2_WHEA17_COLD_RAMP",
                        Severity = "info",
                        Component = "pcie_aer",
                        GpuBdf = validFindingBdf,
                        Message = activeBurst
                            ? string.Format(CultureInfo.InvariantCulture,
                                "Action Recommended (non-fatal): active burst of auto-corrected graphics-card bus retries with Win11 AC ASPM=0x2 (WHEA Event ID 17; recent_1h={0}, total={1}, peak={2}/s -> {3}/s steady, ECRC={4}, 0 uncorr vs Event ID 18/19/47, session_delta={5}). Your PC is safe and did not crash; pause heavy sustained GPU runs until fixed.",
                                recent1hCount, correctedTotal, peakBurst, steadyRate, ecrcTotal, faultDeltaSession)
                            : string.Format(CultureInfo.InvariantCulture,
                                "Action Recommended (non-fatal): Win11 AC ASPM=0x2 correlates with brief wake-up WHEA 17 retries (total={0}, peak={1}/s -> {2}/s steady, ECRC={3}, 0 uncorr, session_delta={4}). Your PC is safe.",
                                correctedTotal, peakBurst, steadyRate, ecrcTotal, faultDeltaSession),
                        Remediation = activeBurst
                            ? PowerShellAdminPrefix + ". Read-only check: `" + readonlyCheckCmd +
                              "`. Turning off PCIe Link State Power Management usually fixes it (AC=Off / 0x0): `" +
                              optionalUserCmd + "`. Check GPU seating and power cables before resuming heavy sustained GPU runs."
                            : PowerShellAdminPrefix + ". Read-only check: `" + readonlyCheckCmd +
                              "`. Usually harmless; if you want to turn off PCIe Link State Power Management (AC=Off / 0x0): `" +
                              optionalUserCmd + "`."
                    });
                } else if (activeBurst) {
                    displayStatus = "Action Recommended (non-fatal)";
                    beginnerHint = Whea17ActiveBurstCalmExplanation;
                    plainSummary = Whea17ActiveBurstCalmExplanation;
                    findings.Add(new K7Finding {
                        Code = "WHEA17_COLD_RAMP_BENIGN",
                        Severity = "info",
                        Component = "pcie_aer",
                        GpuBdf = validFindingBdf,
                        Message = string.Format(CultureInfo.InvariantCulture,
                            "Action Recommended (non-fatal): active burst of auto-corrected graphics-card bus retries (WHEA Event ID 17; recent_1h={0}, total={1}, ECRC={2}, 0 uncorr vs Event ID 18/19/47, peak={3}/s -> {4}/s steady, ASPM AC={5}). Your PC is safe and did not crash; pause heavy sustained GPU runs until fixed.",
                            recent1hCount, correctedTotal, ecrcTotal, peakBurst, steadyRate, acHex),
                        Remediation = PowerShellAdminPrefix + ". Read-only check: `" + readonlyCheckCmd +
                            "`. Turning off PCIe Link State Power Management usually fixes it: `" +
                            optionalUserCmd + "`. Check GPU seating and power cables before resuming heavy sustained GPU runs."
                    });
                } else {
                    displayStatus = "All Clear";
                    beginnerHint = "A small burst of harmless correctable graphics-card bus retries occurred earlier and settled to 0/s -- your PC is safe.";
                    plainSummary = beginnerHint;
                    findings.Add(new K7Finding {
                        Code = "WHEA17_COLD_RAMP_BENIGN",
                        Severity = "info",
                        Component = "pcie_aer",
                        GpuBdf = validFindingBdf,
                        Message = string.Format(CultureInfo.InvariantCulture,
                            "{0} historical/cold-ramp correctable WHEA 17 retry notice(s) (ECRC={1}, 0 uncorr, peak={2}/s -> {3}/s steady, ASPM AC={4}). Your PC is safe.",
                            correctedTotal, ecrcTotal, peakBurst, steadyRate, acHex),
                        Remediation = "Harmless wake-up signature; turn off PCIe Link State Power Management in BIOS or Windows Power Options only if steady rate exceeds 5/s."
                    });
                }
            } else if (acHex == "0x2") {
                displayStatus = "Action Recommended (non-fatal)";
                beginnerHint = "Your graphics card slot has no retry notices right now, though Windows PCIe power saving is set to Maximum Power Savings (AC=0x2).";
                plainSummary = beginnerHint;
                findings.Add(new K7Finding {
                    Code = "WIN11_ASPM_AC_0X2_ADVISORY",
                    Severity = "info",
                    Component = "pcie_aer",
                    GpuBdf = validFindingBdf,
                    Message = "Win11 AC ASPM=0x2 (Maximum Power Savings) active; 0 WHEA 17 retry notices observed.",
                    Remediation = PowerShellAdminPrefix + ". No action needed unless bus retry notices appear. Read-only check: `" +
                        readonlyCheckCmd + "`."
                });
            }

            return new K7AspmWheaCorrelationResult {
                Measured = true,
                Aspm = aspmInfo,
                Win11AspmAcSetting = acHex,
                Win11AspmAcWheaRisk = win11Risk,
                AerWhea = new K7AerWheaSummary {
                    Classification = classification,
                    CorrectedTotal = correctedTotal,
                    UncorrectedTotal = uncorrectedTotal,
                    EcrcCount = ecrcTotal,
                    PeakBurstPerSec = peakBurst,
                    SteadyRatePerSec = steadyRate,
                    FaultDeltaSession = faultDeltaSession,
                    Recent1hCount = recent1hCount,
                    ActiveBurst = activeBurst,
                    SourceBdfs = sourceBdfs.ToArray(),
                    AspmAcPolicyHex = aspmSchemaHex,
                    ColdRampAttributedToAspm = coldRampAttrAspm
                },
                BeginnerHint = beginnerHint,
                DisplayStatusLabel = displayStatus,
                PlainEnglishSummary = plainSummary,
                ReadonlyCheckCommand = readonlyCheckCmd,
                OptionalUserRemediationCommand = optionalUserCmd,
                OptionalUserRemediationInstructions = optionalUserInstructions,
                MutatedSystem = false,
                ParseStats = new K7AspmWheaParseStats {
                    MatchedEvents = events.Length,
                    IgnoredNonWhea = parsed.IgnoredNonWhea,
                    IgnoredOtherEventIds = parsed.IgnoredOtherEventIds,
                    IgnoredOtherBdf = parsed.IgnoredOtherBdf,
                    DuplicateRecordIds = parsed.DuplicateRecordIds
                },
                Findings = findings.ToArray()
            };
        }

        // =====================================================================
        // Subsystem 2: cmd.exe Trailing-Space Env Guard + NEO_CACHE_DIR Guard
        // =====================================================================

        internal static K7TrailingSpaceEnvIssue[] DetectTrailingWhitespaceEnvIssues(IDictionary<string, string> env)
        {
            if (env == null) return Array.Empty<K7TrailingSpaceEnvIssue>();
            var issues = new List<K7TrailingSpaceEnvIssue>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < TrailingSpaceWatchedKeys.Length; i++) {
                string key = TrailingSpaceWatchedKeys[i];
                string val;
                if (TryGetEnvIgnoreCase(env, key, out val) && val != null && seen.Add(key)) {
                    AddTrailingSpaceIssueIfPresent(issues, key, val);
                }
            }
            foreach (var kv in env) {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                if (!seen.Add(kv.Key)) continue;
                string upper = kv.Key.ToUpperInvariant();
                if (upper.StartsWith("NEO_", StringComparison.Ordinal) ||
                    upper.StartsWith("SYCL_", StringComparison.Ordinal) ||
                    upper.StartsWith("UR_", StringComparison.Ordinal)) {
                    AddTrailingSpaceIssueIfPresent(issues, kv.Key, kv.Value);
                }
            }
            return issues.ToArray();
        }

        static void AddTrailingSpaceIssueIfPresent(List<K7TrailingSpaceEnvIssue> issues, string key, string val)
        {
            string trimmedEnd = val.TrimEnd(' ', '\t', '\r', '\n');
            int trailingLen = val.Length - trimmedEnd.Length;
            if (trailingLen <= 0) return;

            bool isSecret = IsSecretKey(key);
            string rawRedacted = isSecret ? "[REDACTED]" : RedactSafe(val);
            string trimmedRedacted = isSecret ? "[REDACTED]" : RedactSafe(trimmedEnd);

            issues.Add(new K7TrailingSpaceEnvIssue {
                VariableName = key,
                RawValueRedacted = rawRedacted,
                TrimmedValueRedacted = trimmedRedacted,
                TrailingWhitespaceLength = trailingLen,
                Code = "CMD_TRAILING_SPACE_ENV",
                Message = string.Format(CultureInfo.InvariantCulture,
                    "Environment variable '{0}' has {1} trailing whitespace char(s) (classic cmd.exe unquoted `set {0}=value` before a command separator footgun).",
                    key, trailingLen)
            });
        }

        static bool TryGetEnvIgnoreCase(IDictionary<string, string> env, string key, out string value)
        {
            value = null;
            if (env == null) return false;
            if (env.TryGetValue(key, out value)) return true;
            foreach (var kv in env) {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) {
                    value = kv.Value;
                    return true;
                }
            }
            return false;
        }

        internal static string DefaultNeoCacheDir(IDictionary<string, string> env = null, bool? isNtMode = null)
        {
            bool nt = isNtMode ?? (Environment.OSVersion.Platform == PlatformID.Win32NT);
            if (nt) {
                string baseDir;
                if (!TryGetEnvIgnoreCase(env, "LOCALAPPDATA", out baseDir) || string.IsNullOrEmpty(baseDir))
                    baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
                return baseDir.TrimEnd('\\', '/') + "\\Arcane\\neo_cache";
            }
            string xdg;
            if (!TryGetEnvIgnoreCase(env, "XDG_CACHE_HOME", out xdg) || string.IsNullOrEmpty(xdg))
                xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            return NormalizeSlashes(xdg).TrimEnd('/') + "/arcane/neo_cache";
        }

        static string[] DefaultSafeRoots(IDictionary<string, string> env, bool isNtMode)
        {
            string[] keys = isNtMode
                ? new[] { "LOCALAPPDATA", "APPDATA", "TEMP", "TMP", "USERPROFILE" }
                : new[] { "XDG_CACHE_HOME", "HOME", "TMPDIR", "TEMP", "TMP" };

            var seen = new HashSet<string>(isNtMode ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var list = new List<string>();
            for (int i = 0; i < keys.Length; i++) {
                string val;
                if (TryGetEnvIgnoreCase(env, keys[i], out val) && !string.IsNullOrEmpty(val)) {
                    string norm, err;
                    if (ValidatePathSyntax(val, out norm, out err)) {
                        string clean = MultiSlashRegex.Replace(norm, "/").TrimEnd('/');
                        if (clean.Length == 0) clean = "/";
                        if (seen.Add(NormCompareKey(clean, isNtMode))) list.Add(clean);
                    }
                }
            }
            string tmpNorm, tmpErr;
            if (ValidatePathSyntax(Path.GetTempPath(), out tmpNorm, out tmpErr)) {
                string clean = MultiSlashRegex.Replace(tmpNorm, "/").TrimEnd('/');
                if (clean.Length == 0) clean = "/";
                if (seen.Add(NormCompareKey(clean, isNtMode))) list.Add(clean);
            }
            if (!isNtMode) {
                if (seen.Add("/tmp")) list.Add("/tmp");
                if (seen.Add("/var/tmp")) list.Add("/var/tmp");
            }
            return list.ToArray();
        }

        static bool CheckSafeRootAndReparse(
            string rawDir,
            IDictionary<string, string> env,
            string[] allowedRoots,
            bool isNtMode,
            Func<string, int?> winAttrsFn,
            out string normDir,
            out string errorMsg)
        {
            errorMsg = null;
            string syntaxErr;
            if (!ValidatePathSyntax(rawDir, out normDir, out syntaxErr)) {
                errorMsg = "UNSAFE_CACHE_PATH: " + syntaxErr;
                return false;
            }

            string sysErr = CheckForbiddenSystemRoot(normDir, isNtMode);
            if (sysErr != null) {
                errorMsg = "UNSAFE_CACHE_SYSTEM_ROOT: " + sysErr;
                return false;
            }

            string[] safeRoots;
            if (allowedRoots != null) {
                var validRoots = new List<string>();
                for (int i = 0; i < allowedRoots.Length; i++) {
                    string rn, rerr;
                    if (ValidatePathSyntax(allowedRoots[i], out rn, out rerr)) {
                        string rc = MultiSlashRegex.Replace(rn, "/").TrimEnd('/');
                        if (rc.Length == 0) rc = "/";
                        validRoots.Add(rc);
                    }
                }
                safeRoots = validRoots.ToArray();
            } else {
                safeRoots = DefaultSafeRoots(env, isNtMode);
            }

            string normCmp = NormCompareKey(normDir, isNtMode);
            string matchedRoot = null;
            for (int i = 0; i < safeRoots.Length; i++) {
                string root = safeRoots[i];
                string rootCmp = NormCompareKey(root, isNtMode);
                if (normCmp == rootCmp) {
                    errorMsg = "UNSAFE_CACHE_BARE_ROOT: NEO_CACHE_DIR must be a subdirectory inside '" + root + "'";
                    return false;
                }
                string prefix = rootCmp == "/" ? "/" : rootCmp + "/";
                if (normCmp.StartsWith(prefix, isNtMode ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) {
                    matchedRoot = root;
                    break;
                }
            }

            if (matchedRoot == null) {
                errorMsg = "UNSAFE_CACHE_OUTSIDE_SAFE_ROOT: '" + normDir + "' is not inside a safe user/temp directory";
                return false;
            }

            string rootClean = MultiSlashRegex.Replace(matchedRoot, "/").TrimEnd('/');
            if (rootClean.Length == 0) rootClean = "/";
            string targetClean = MultiSlashRegex.Replace(normDir, "/").TrimEnd('/');
            if (targetClean.Length == 0) targetClean = "/";
            string rel = targetClean.Substring(rootClean.Length).TrimStart('/');
            string cur = isNtMode ? rootClean.Replace('/', '\\') : rootClean;

            string[] segments = rel.Split('/');
            for (int i = 0; i < segments.Length; i++) {
                if (segments[i].Length == 0) continue;
                cur = isNtMode ? (cur.TrimEnd('\\') + "\\" + segments[i]) : (cur.TrimEnd('/') + "/" + segments[i]);
                string repReason;
                if (CheckReparseOrSymlink(cur, isNtMode, winAttrsFn, out repReason)) {
                    errorMsg = "UNSAFE_CACHE_REPARSE_OR_SYMLINK: " + cur + ": " + repReason;
                    return false;
                }
            }

            normDir = targetClean;
            return true;
        }

        internal static K7CacheGuardResult ValidateNeoCacheGuard(
            string cacheDir = null,
            IDictionary<string, string> env = null,
            bool isContainer = false,
            bool? urL0V2Enabled = null,
            string[] allowedRoots = null,
            long minFreeMiB = 512,
            bool probeWrite = true,
            bool autoFix = false,
            bool? isNtMode = null,
            Func<string, int?> winAttrsFn = null)
        {
            IDictionary<string, string> e = env ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool nt = isNtMode ?? (Environment.OSVersion.Platform == PlatformID.Win32NT);

            K7TrailingSpaceEnvIssue[] trailingIssues = DetectTrailingWhitespaceEnvIssues(e);

            string syclEnv, neoPers, urV2A, urV2B, envNeoDir;
            TryGetEnvIgnoreCase(e, "SYCL_CACHE_PERSISTENT", out syclEnv);
            TryGetEnvIgnoreCase(e, "NEO_CACHE_PERSISTENT", out neoPers);
            TryGetEnvIgnoreCase(e, "SYCL_UR_USE_LEVEL_ZERO_V2", out urV2A);
            TryGetEnvIgnoreCase(e, "UR_LOADER_USE_LEVEL_ZERO_V2", out urV2B);
            TryGetEnvIgnoreCase(e, "NEO_CACHE_DIR", out envNeoDir);

            bool syclIsOn = (syclEnv ?? "").Trim() == "1";
            bool l0V2Env = (urV2A ?? "").Trim() == "1" || (urV2B ?? "").Trim() == "1" || urL0V2Enabled == true;
            string rawDir = cacheDir ?? (!string.IsNullOrEmpty(envNeoDir) ? envNeoDir : DefaultNeoCacheDir(e, nt));

            string normDir, safetyErr;
            bool safeOk = CheckSafeRootAndReparse(rawDir, e, allowedRoots, nt, winAttrsFn, out normDir, out safetyErr);

            bool writable = false;
            long? freeMiB = null;
            string probeErr = safetyErr;

            if (safeOk && normDir != null) {
                string fsPath = nt ? normDir.Replace('/', '\\') : normDir;
                if (probeWrite) {
                    string tmpPath = null;
                    string renamedPath = null;
                    try {
                        if (File.Exists(fsPath))
                            throw new IOException("NEO_CACHE_DIR exists and is not a directory");
                        if (!Directory.Exists(fsPath)) {
                            Directory.CreateDirectory(fsPath);
                            string afterReason;
                            if (CheckReparseOrSymlink(fsPath, nt, winAttrsFn, out afterReason))
                                throw new IOException("reparse/symlink after mkdir: " + afterReason);
                        }

                        tmpPath = Path.Combine(fsPath, ".arcane_k7_probe_" + Guid.NewGuid().ToString("N"));
                        byte[] probeData = Encoding.ASCII.GetBytes("arcane-k7-ok");
                        using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                            fs.Write(probeData, 0, probeData.Length);
                            fs.Flush(true);
                        }

                        renamedPath = tmpPath + ".renamed";
                        File.Move(tmpPath, renamedPath);
                        tmpPath = null;
                        File.Delete(renamedPath);
                        renamedPath = null;

                        try {
                            string rootDrive = Path.GetPathRoot(fsPath);
                            if (!string.IsNullOrEmpty(rootDrive)) {
                                var di = new DriveInfo(rootDrive);
                                if (di.IsReady) freeMiB = di.AvailableFreeSpace / (1024L * 1024L);
                            }
                        } catch {
                            freeMiB = null;
                        }
                        writable = true;
                        probeErr = null;
                    } catch (Exception ex) {
                        writable = false;
                        probeErr = ex.GetType().Name + ": " + ex.Message;
                    } finally {
                        if (tmpPath != null) { try { File.Delete(tmpPath); } catch { } }
                        if (renamedPath != null) { try { File.Delete(renamedPath); } catch { } }
                    }
                } else {
                    if (Directory.Exists(fsPath)) {
                        try {
                            string rootDrive = Path.GetPathRoot(fsPath);
                            if (!string.IsNullOrEmpty(rootDrive)) {
                                var di = new DriveInfo(rootDrive);
                                if (di.IsReady) freeMiB = di.AvailableFreeSpace / (1024L * 1024L);
                            }
                        } catch {
                            freeMiB = null;
                        }
                        try {
                            FileAttributes fa = File.GetAttributes(fsPath);
                            writable = (fa & FileAttributes.ReadOnly) == 0;
                        } catch {
                            writable = false;
                        }
                    } else {
                        writable = false;
                        probeErr = "probe_write=False and directory does not exist";
                    }
                }
            }

            bool syclReadonlyContainerRisk = syclIsOn && (isContainer || !writable);
            bool syclL0V2Risk = syclIsOn && l0V2Env;
            bool syclCrashRisk = syclReadonlyContainerRisk || syclL0V2Risk;

            string effectiveNeoPers = neoPers;
            if (autoFix && safeOk && writable && normDir != null) effectiveNeoPers = "1";
            bool neoIsOn = (effectiveNeoPers ?? "").Trim() == "1";
            bool lowDisk = freeMiB.HasValue && freeMiB.Value < minFreeMiB;
            bool coldLoadRisk = !neoIsOn || !writable || lowDisk;

            var findings = new List<K7Finding>();
            for (int i = 0; i < trailingIssues.Length; i++) {
                findings.Add(new K7Finding {
                    Code = trailingIssues[i].Code,
                    Severity = "warn",
                    Component = "env",
                    GpuBdf = null,
                    Message = trailingIssues[i].Message,
                    Remediation = "In cmd.exe use quoted assignment `set \"" + trailingIssues[i].VariableName + "=value\"` on its own line; in PowerShell 5.1 use `$env:" +
                        trailingIssues[i].VariableName + " = 'value'` so trailing whitespace is never captured."
                });
            }

            if (!safeOk) {
                findings.Add(new K7Finding {
                    Code = "NEO_CACHE_DIR_UNSAFE",
                    Severity = "critical",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "Rejected unsafe NEO_CACHE_DIR '" + RedactSafe(rawDir) + "': " + RedactSafe(safetyErr),
                    Remediation = "Point NEO_CACHE_DIR to a dedicated non-symlink, non-reserved directory under your user cache or temp path (e.g. %LOCALAPPDATA%\\Arcane\\neo_cache)."
                });
            }
            if (syclCrashRisk) {
                var reasons = new List<string>();
                if (syclReadonlyContainerRisk) reasons.Add("read-only/container environment");
                if (syclL0V2Risk) reasons.Add("Level Zero V2 UR environment");
                findings.Add(new K7Finding {
                    Code = "SYCL_CACHE_PERSISTENT_CRASH_RISK",
                    Severity = autoFix ? "warn" : "critical",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "SYCL_CACHE_PERSISTENT=1 detected in " + string.Join(" + ", reasons) +
                        " (intel/llvm#22853 segfault risk; 4/4 crashes in read-only containers).",
                    Remediation = "Unset SYCL_CACHE_PERSISTENT and use NEO_CACHE_PERSISTENT=1 with a writable NEO_CACHE_DIR instead (cuts repeat cold loads ~61 s -> 6 s)."
                });
            } else if (syclIsOn) {
                findings.Add(new K7Finding {
                    Code = "SYCL_CACHE_PERSISTENT_ADVISORY",
                    Severity = "warn",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "SYCL_CACHE_PERSISTENT=1 is set; prefer NEO_CACHE_PERSISTENT=1 to avoid intel/llvm#22853.",
                    Remediation = "Unset SYCL_CACHE_PERSISTENT and pin NEO_CACHE_PERSISTENT=1 + writable NEO_CACHE_DIR."
                });
            }
            if (safeOk && !writable) {
                findings.Add(new K7Finding {
                    Code = "NEO_CACHE_DIR_NOT_WRITABLE",
                    Severity = "warn",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "NEO_CACHE_DIR '" + RedactSafe(normDir) + "' is not writable: " + RedactSafe(probeErr),
                    Remediation = "Mount a writable volume or set NEO_CACHE_DIR to a writable user/temp folder."
                });
            }
            if (lowDisk) {
                findings.Add(new K7Finding {
                    Code = "NEO_CACHE_DIR_LOW_DISK",
                    Severity = "warn",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "NEO_CACHE_DIR free space (" + freeMiB.Value + " MiB) is below " + minFreeMiB + " MiB.",
                    Remediation = "Free disk space or relocate NEO_CACHE_DIR to a volume with >= 512 MiB free."
                });
            }
            if (safeOk && writable && !neoIsOn) {
                findings.Add(new K7Finding {
                    Code = "NEO_CACHE_PERSISTENT_DISABLED",
                    Severity = "warn",
                    Component = "cache",
                    GpuBdf = null,
                    Message = "NEO_CACHE_PERSISTENT is not set to '1'; cold kernel JIT loads may stall ~61 s.",
                    Remediation = "Export NEO_CACHE_PERSISTENT=1 alongside your writable NEO_CACHE_DIR."
                });
            }

            string status;
            if (!safeOk) status = "fail";
            else if (syclCrashRisk && !autoFix) status = "fail";
            else if (coldLoadRisk || syclIsOn || trailingIssues.Length > 0) status = "warn";
            else status = "ok";

            var setEnv = new Dictionary<string, string>(StringComparer.Ordinal);
            if (safeOk && writable && normDir != null) {
                setEnv["NEO_CACHE_PERSISTENT"] = "1";
                setEnv["NEO_CACHE_DIR"] = normDir;
            }

            return new K7CacheGuardResult {
                NeoCachePersistent = effectiveNeoPers,
                NeoCacheDir = safeOk ? normDir : rawDir,
                NeoCacheDirWritable = writable,
                NeoCacheFreeMiB = freeMiB,
                SyclCachePersistentEnv = syclEnv,
                SyclReadonlyContainerCrashRisk = syclReadonlyContainerRisk,
                ColdLoadRisk = coldLoadRisk,
                Status = status,
                Error = probeErr,
                SafePath = safeOk,
                PosixWorldWritable = false,
                SyclL0V2CrashRisk = syclL0V2Risk,
                UnsetEnvVars = syclIsOn ? new[] { "SYCL_CACHE_PERSISTENT" } : Array.Empty<string>(),
                SetEnvVars = setEnv,
                TrailingSpaceIssues = trailingIssues,
                Findings = findings.ToArray()
            };
        }

        // =====================================================================
        // Subsystem 3: 8x DPAS Canary (#31828) Verifier & Receipt Validator
        // =====================================================================

        internal static K7DpasDigestCheckResult VerifyDpasCanaryDigests(
            IList<string> digests,
            int expectedCount = 8)
        {
            if (expectedCount <= 0) {
                return new K7DpasDigestCheckResult {
                    Valid = false,
                    ExpectedCount = expectedCount,
                    ErrorCode = "DPAS_CANARY_BAD_EXPECTED_COUNT",
                    ErrorMessage = "expectedCount must be positive."
                };
            }
            if (digests == null || digests.Count != expectedCount) {
                return new K7DpasDigestCheckResult {
                    Valid = false,
                    DigestCount = digests == null ? 0 : digests.Count,
                    ExpectedCount = expectedCount,
                    ErrorCode = "DPAS_CANARY_COUNT_MISMATCH",
                    ErrorMessage = string.Format(CultureInfo.InvariantCulture,
                        "Expected exactly {0} DPAS canary digests, got {1}.",
                        expectedCount, digests == null ? 0 : digests.Count)
                };
            }

            var uniq = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string first = null;
            for (int i = 0; i < digests.Count; i++) {
                string d = digests[i];
                if (string.IsNullOrEmpty(d) || !DigestTokenRegex.IsMatch(d)) {
                    return new K7DpasDigestCheckResult {
                        Valid = false,
                        DigestCount = digests.Count,
                        ExpectedCount = expectedCount,
                        UniqueDigestCount = uniq.Count,
                        ErrorCode = "DPAS_CANARY_DIGEST_INVALID",
                        ErrorMessage = "Canary digest at index " + i + " is missing, contains whitespace, or is not valid hex."
                    };
                }
                string norm = d.ToLowerInvariant();
                if (first == null) first = norm;
                uniq.Add(norm);
            }

            if (uniq.Count != 1) {
                return new K7DpasDigestCheckResult {
                    Valid = false,
                    DigestCount = digests.Count,
                    ExpectedCount = expectedCount,
                    UniqueDigestCount = uniq.Count,
                    CanonicalDigest = first,
                    ErrorCode = "DPAS_CANARY_DIGEST_MISMATCH",
                    ErrorMessage = string.Format(CultureInfo.InvariantCulture,
                        "8x DPAS canary digests diverged ({0} unique digests across {1} runs) -- suspected #31828 EU register-accumulator corruption.",
                        uniq.Count, digests.Count)
                };
            }

            return new K7DpasDigestCheckResult {
                Valid = true,
                DigestCount = digests.Count,
                ExpectedCount = expectedCount,
                UniqueDigestCount = 1,
                CanonicalDigest = first
            };
        }

        static bool TryAsDouble(object val, out double d)
        {
            d = 0.0;
            if (val == null || val is bool) return false;
            if (val is long l) { d = l; return true; }
            if (val is int i) { d = i; return true; }
            if (val is double dv) { d = dv; return true; }
            return false;
        }

        static bool TryAsExactInt64(object val, out long l)
        {
            l = 0;
            if (val == null || val is bool) return false;
            if (val is long lv) { l = lv; return true; }
            if (val is int iv) { l = iv; return true; }
            return false;
        }

        static bool ValidateMetricOrNa(
            object val,
            string field,
            bool requirePositiveIfMeasured,
            out object normalized,
            out string error)
        {
            normalized = null;
            error = null;
            if (val is string s && s == "N/A") {
                normalized = "N/A";
                return true;
            }
            if (val is bool) {
                error = field + ": boolean value rejected (expected finite number or 'N/A')";
                return false;
            }
            double num;
            if (TryAsDouble(val, out num)) {
                if (!K7DoctorConstants.IsFinite(num)) {
                    error = field + ": non-finite number rejected (NaN/Inf fail-closed)";
                    return false;
                }
                if (num < 0.0) {
                    error = field + ": negative value rejected";
                    return false;
                }
                if (requirePositiveIfMeasured && num == 0.0) {
                    error = field + ": zero value rejected for active measurement (use 'N/A' if unmeasured)";
                    return false;
                }
                normalized = val;
                return true;
            }
            error = field + ": invalid value '" + RedactSafe(Convert.ToString(val, CultureInfo.InvariantCulture)) + "' (expected finite number or exact 'N/A')";
            return false;
        }

        static object ToSchemaNullableNumber(object val)
        {
            if (val == null) return null;
            if (val is string s && s == "N/A") return null;
            return val;
        }

        internal static K7CanaryValidationResult ValidateCanaryReceiptJson(
            string receiptJson,
            K7CanaryOptions options = null,
            IList<string> externalDigests = null)
        {
            object parsed = ParseStrictJson(receiptJson);
            var dict = parsed as Dictionary<string, object>;
            if (dict == null)
                throw new K7GuardException("CANARY_BAD_ROOT", "Canary receipt root must be a JSON object");
            return ValidateCanaryReceipt(dict, options, externalDigests);
        }

        internal static K7CanaryValidationResult ValidateCanaryReceipt(
            Dictionary<string, object> data,
            K7CanaryOptions options = null,
            IList<string> externalDigests = null)
        {
            if (data == null)
                throw new K7GuardException("CANARY_BAD_INPUT", "Canary receipt dictionary is null.");

            List<string> nf = FindNonFiniteNumbers(data);
            if (nf.Count > 0)
                throw new K7JsonValidationException("CANARY_NON_FINITE", string.Join("; ", nf));

            K7CanaryOptions opts = options ?? new K7CanaryOptions();
            if (opts.MaxRegSrc0Mismatches < 0 || opts.MaxNullSrc0Mismatches < 0)
                throw new K7GuardException("CANARY_BAD_TOLERANCE", "Mismatch tolerances must be >= 0");
            if (!K7DoctorConstants.IsFinite(opts.MaxAbsDriftTol) || opts.MaxAbsDriftTol < 0.0)
                throw new K7GuardException("CANARY_BAD_TOLERANCE", "max_abs_drift_tol must be finite and >= 0");

            var errors = new List<string>();
            var findings = new List<K7Finding>();

            object archObj;
            data.TryGetValue("arch_target", out archObj);
            string arch = archObj as string;

            object bdfObj;
            data.TryGetValue("gpu_bdf", out bdfObj);
            string gpuBdf = bdfObj is string bs ? NormalizeBdf(bs) : null;
            if (bdfObj != null && gpuBdf == null)
                errors.Add("gpu_bdf: invalid PCI BDF '" + RedactSafe(Convert.ToString(bdfObj, CultureInfo.InvariantCulture)) + "'");

            if (opts.RequireBattlemage) {
                if (arch == null || !K7DoctorConstants.SupportedBattlemageCores.ContainsKey(arch))
                    errors.Add("arch_target: '" + RedactSafe(Convert.ToString(archObj, CultureInfo.InvariantCulture)) + "' not in [bmg_g21, bmg_g31]");
            } else if (archObj != null && (arch == null || !K7DoctorConstants.AllKnownArchTargets.Contains(arch))) {
                errors.Add("arch_target: unrecognized architecture '" + RedactSafe(Convert.ToString(archObj, CultureInfo.InvariantCulture)) + "'");
            }

            object xeCoresObj;
            if (data.TryGetValue("xe_core_count", out xeCoresObj) && xeCoresObj != null) {
                long xeCores;
                if (!TryAsExactInt64(xeCoresObj, out xeCores) || xeCores <= 0) {
                    errors.Add("xe_core_count: expected positive integer");
                } else if (arch != null && K7DoctorConstants.SupportedBattlemageCores.ContainsKey(arch) &&
                           !K7DoctorConstants.SupportedBattlemageCores[arch].Contains((int)xeCores)) {
                    findings.Add(new K7Finding {
                        Code = "CANARY_UNEXPECTED_XE_CORE_COUNT",
                        Severity = "warn",
                        Component = "canary",
                        GpuBdf = gpuBdf,
                        Message = "arch_target=" + arch + " reported xe_core_count=" + xeCores + " outside expected set.",
                        Remediation = "Verify SKU detection matches runtime ze_core_count / hardware."
                    });
                }
            }

            // --- XMX warmed probe ---
            object xmxObj;
            data.TryGetValue("xmx_probe", out xmxObj);
            Dictionary<string, object> xmx = xmxObj as Dictionary<string, object>;
            if (xmx == null) {
                errors.Add("xmx_probe: missing or non-object");
                xmx = new Dictionary<string, object>(StringComparer.Ordinal);
            }

            object xmxStatusObj;
            xmx.TryGetValue("status", out xmxStatusObj);
            string xmxStatus = xmxStatusObj as string;
            if (xmxStatus != "pass" && xmxStatus != "warn" && xmxStatus != "skipped" && xmxStatus != "fail")
                errors.Add("xmx_probe.status: invalid status");

            object wuObj;
            xmx.TryGetValue("warmup_iters", out wuObj);
            long warmupIters = 0;
            bool wuOk = TryAsExactInt64(wuObj, out warmupIters) && warmupIters >= 0;
            if (!wuOk) {
                errors.Add("xmx_probe.warmup_iters: expected non-negative int");
            } else if (xmxStatus == "pass" && warmupIters < opts.MinWarmupIters) {
                errors.Add("xmx_probe.warmup_iters: " + warmupIters + " < " + opts.MinWarmupIters + " (cold-clock DP4a lock-in risk)");
                findings.Add(new K7Finding {
                    Code = "XMX_INSUFFICIENT_WARMUP",
                    Severity = "warn",
                    Component = "canary_xmx",
                    GpuBdf = gpuBdf,
                    Message = "XMX probe passed with only " + warmupIters + " warmup iter(s); require >= " + opts.MinWarmupIters + ".",
                    Remediation = "Run at least 2 untimed warmup dispatches before timing XMX vs DP4a."
                });
            }

            object timedObj;
            if (xmx.TryGetValue("timed_iters", out timedObj) && timedObj != null) {
                long timedIters;
                if (!TryAsExactInt64(timedObj, out timedIters) || timedIters < 0)
                    errors.Add("xmx_probe.timed_iters: expected non-negative int");
                else if (xmxStatus == "pass" && timedIters < opts.MinTimedIters)
                    errors.Add("xmx_probe.timed_iters: " + timedIters + " < " + opts.MinTimedIters);
            }

            object selPathObj;
            xmx.TryGetValue("selected_path", out selPathObj);
            string selectedPath = selPathObj as string;
            if (selectedPath != "xmx" && selectedPath != "dp4a" && selectedPath != "cpu" && selectedPath != "unknown")
                errors.Add("xmx_probe.selected_path: invalid value");

            object xmxTfObj, dp4aTfObj, rawXmxTf, rawDp4aTf;
            xmx.TryGetValue("xmx_tflops_est", out rawXmxTf);
            xmx.TryGetValue("dp4a_tflops_est", out rawDp4aTf);
            string err;
            if (!ValidateMetricOrNa(rawXmxTf, "xmx_probe.xmx_tflops_est", xmxStatus == "pass", out xmxTfObj, out err))
                errors.Add(err);
            if (!ValidateMetricOrNa(rawDp4aTf, "xmx_probe.dp4a_tflops_est", false, out dp4aTfObj, out err))
                errors.Add(err);

            object clockVal = "N/A";
            object clockRaw;
            if (xmx.TryGetValue("clock_mhz_after_warmup", out clockRaw) && clockRaw != null) {
                if (clockRaw is string cs && cs == "N/A") {
                    clockVal = "N/A";
                } else {
                    long cl;
                    if (!TryAsExactInt64(clockRaw, out cl) || cl < 0) {
                        errors.Add("xmx_probe.clock_mhz_after_warmup: expected non-negative int or 'N/A'");
                        clockVal = null;
                    } else {
                        clockVal = cl;
                    }
                }
            }

            object coldTMs = null, warmTMs = null, tXmxMs = null;
            object tmpRaw;
            if (xmx.TryGetValue("cold_t_ms", out tmpRaw)) {
                if (!ValidateMetricOrNa(tmpRaw, "xmx_probe.cold_t_ms", true, out coldTMs, out err)) errors.Add(err);
            }
            if (xmx.TryGetValue("warm_t_ms", out tmpRaw)) {
                if (!ValidateMetricOrNa(tmpRaw, "xmx_probe.warm_t_ms", true, out warmTMs, out err)) errors.Add(err);
            }
            if (xmx.TryGetValue("t_xmx_ms", out tmpRaw)) {
                if (!ValidateMetricOrNa(tmpRaw, "xmx_probe.t_xmx_ms", true, out tXmxMs, out err)) errors.Add(err);
            }

            if (xmxStatus == "skipped") {
                CheckSkippedNa(errors, "xmx_probe.xmx_tflops_est", xmxTfObj);
                CheckSkippedNa(errors, "xmx_probe.dp4a_tflops_est", dp4aTfObj);
                CheckSkippedNa(errors, "xmx_probe.clock_mhz_after_warmup", clockVal);
                CheckSkippedNa(errors, "xmx_probe.cold_t_ms", coldTMs);
                CheckSkippedNa(errors, "xmx_probe.warm_t_ms", warmTMs);
                CheckSkippedNa(errors, "xmx_probe.t_xmx_ms", tXmxMs);
            } else if (xmxStatus == "pass") {
                double xmxTfD, dp4aTfD;
                if (xmxTfObj == null || (xmxTfObj is string xs && xs == "N/A"))
                    errors.Add("xmx_probe.xmx_tflops_est: status='pass' requires measured finite TFLOPS (>0), not 'N/A'");
                if (TryAsDouble(xmxTfObj, out xmxTfD) && TryAsDouble(dp4aTfObj, out dp4aTfD) &&
                    selectedPath == "xmx" && dp4aTfD > 0.0 && xmxTfD <= 2.0 * dp4aTfD) {
                    errors.Add("xmx_probe: selected_path='xmx' requires xmx_tflops_est > 2 * dp4a_tflops_est");
                    findings.Add(new K7Finding {
                        Code = "XMX_PATH_NOT_FASTER",
                        Severity = "warn",
                        Component = "canary_xmx",
                        GpuBdf = gpuBdf,
                        Message = string.Format(CultureInfo.InvariantCulture,
                            "XMX ({0} TFLOPS) is not >2x faster than DP4a ({1} TFLOPS).", xmxTfD, dp4aTfD),
                        Remediation = "Re-check GPU clocks, power cap, driver version, and warmup iterations."
                    });
                }
                if (selectedPath != "xmx")
                    errors.Add("xmx_probe.selected_path: status='pass' expects 'xmx'");
            }

            double coldD, warmD;
            if (TryAsDouble(coldTMs, out coldD) && TryAsDouble(warmTMs, out warmD) && warmD > coldD * 1.25) {
                errors.Add("xmx_probe: warm_t_ms > 1.25 * cold_t_ms -- suspected throttle or swapped timings");
                findings.Add(new K7Finding {
                    Code = "XMX_WARM_SLOWER_THAN_COLD",
                    Severity = "warn",
                    Component = "canary_xmx",
                    GpuBdf = gpuBdf,
                    Message = string.Format(CultureInfo.InvariantCulture,
                        "Warmed timing ({0} ms) was >25% slower than cold ({1} ms).", warmD, coldD),
                    Remediation = "Check for thermal throttling, clock drops, or swapped cold/warm fields."
                });
            }

            long matrixDim = 512;
            object dimObj;
            if (xmx.TryGetValue("matrix_dim", out dimObj) && dimObj != null) {
                if (!TryAsExactInt64(dimObj, out matrixDim)) matrixDim = 0;
            }
            double tXmxD, xmxTfCheck;
            if (TryAsDouble(tXmxMs, out tXmxD) && TryAsDouble(xmxTfObj, out xmxTfCheck) && matrixDim > 0) {
                double expectedTf = (2.0 * matrixDim * matrixDim * matrixDim) / (tXmxD * 1e9);
                double relErr = Math.Abs(xmxTfCheck - expectedTf) / Math.Max(expectedTf, 1e-12);
                if (relErr > 0.05) {
                    errors.Add(string.Format(CultureInfo.InvariantCulture,
                        "xmx_probe: xmx_tflops_est ({0}) disagrees with t_xmx_ms ({1} ms) for N={2} (expected ~{3:F2} TFLOPS, rel_err={4:P2})",
                        xmxTfCheck, tXmxD, matrixDim, expectedTf, relErr));
                }
            }

            // --- 8x DPAS determinism & #31828 EU-defect validator ---
            object dpasObj;
            data.TryGetValue("dpas_determinism", out dpasObj);
            Dictionary<string, object> dpas = dpasObj as Dictionary<string, object>;
            if (dpas == null) {
                errors.Add("dpas_determinism: missing or non-object");
                dpas = new Dictionary<string, object>(StringComparer.Ordinal);
            }

            object dpasStatusObj;
            dpas.TryGetValue("status", out dpasStatusObj);
            string dpasStatus = dpasStatusObj as string;
            if (dpasStatus != "pass" && dpasStatus != "fail" && dpasStatus != "skipped")
                errors.Add("dpas_determinism.status: invalid status");

            long iters = 0, regMm = 0, nullMm = 0, uniqHashes = 0;
            bool dpasIntsOk =
                TryReadNonNegInt(dpas, "iterations", out iters, errors, "dpas_determinism.iterations") &
                TryReadNonNegInt(dpas, "reg_src0_mismatches", out regMm, errors, "dpas_determinism.reg_src0_mismatches") &
                TryReadNonNegInt(dpas, "null_src0_mismatches", out nullMm, errors, "dpas_determinism.null_src0_mismatches") &
                TryReadNonNegInt(dpas, "unique_output_hashes", out uniqHashes, errors, "dpas_determinism.unique_output_hashes");

            object attrObj;
            dpas.TryGetValue("attribution", out attrObj);
            string attribution = attrObj as string;
            if (attribution != "ok" && attribution != "suspected_eu_reg_acc_defect" &&
                attribution != "nondeterminism_or_driver" && attribution != "skipped")
                errors.Add("dpas_determinism.attribution: invalid value");

            long? firstIter = null;
            object fiObj;
            if (dpas.TryGetValue("first_divergent_iter", out fiObj) && fiObj != null) {
                long fiv;
                if (!TryAsExactInt64(fiObj, out fiv) || fiv < 0)
                    errors.Add("dpas_determinism.first_divergent_iter: expected non-negative int or null");
                else
                    firstIter = fiv;
            }

            string firstEuWg = null;
            object euObj;
            if (dpas.TryGetValue("first_divergent_eu_wg", out euObj) && euObj != null) {
                if (!(euObj is string es))
                    errors.Add("dpas_determinism.first_divergent_eu_wg: expected str or null");
                else
                    firstEuWg = es;
            }

            object maxAbsDrift = null;
            object driftRaw;
            if (dpas.TryGetValue("max_abs_drift", out driftRaw)) {
                if (!ValidateMetricOrNa(driftRaw, "dpas_determinism.max_abs_drift", false, out maxAbsDrift, out err))
                    errors.Add(err);
            }

            bool euDefect = false;
            bool nondet = false;
            double driftD = 0.0;
            bool driftMeasured = TryAsDouble(maxAbsDrift, out driftD);
            bool driftFailed = driftMeasured && driftD > opts.MaxAbsDriftTol;

            if (dpasIntsOk) {
                if (dpasStatus == "skipped") {
                    if (attribution != "skipped")
                        errors.Add("dpas_determinism: status='skipped' requires attribution='skipped'");
                    CheckSkippedNa(errors, "dpas_determinism.max_abs_drift", maxAbsDrift);
                } else {
                    if (iters < opts.MinDpasIters)
                        errors.Add("dpas_determinism.iterations: " + iters + " < " + opts.MinDpasIters);

                    string expectedAttr;
                    if (regMm > 0 && nullMm == 0) {
                        euDefect = true;
                        expectedAttr = "suspected_eu_reg_acc_defect";
                    } else if (nullMm > 0 || uniqHashes > 1 || regMm > 0) {
                        nondet = true;
                        expectedAttr = "nondeterminism_or_driver";
                    } else {
                        expectedAttr = "ok";
                    }

                    if (attribution != expectedAttr) {
                        errors.Add("dpas_determinism.attribution: got '" + attribution + "', expected '" + expectedAttr + "'");
                    }

                    if (dpasStatus == "pass") {
                        if (regMm > opts.MaxRegSrc0Mismatches || nullMm > opts.MaxNullSrc0Mismatches || uniqHashes != 1)
                            errors.Add("dpas_determinism: status='pass' contradicts mismatch counts or unique_output_hashes");
                        if (driftFailed)
                            errors.Add("dpas_determinism.max_abs_drift: exceeded tolerance on status='pass'");
                    } else if (dpasStatus == "fail") {
                        if (regMm == 0 && nullMm == 0 && uniqHashes <= 1 && !driftFailed)
                            errors.Add("dpas_determinism: status='fail' reported with zero mismatches, 1 hash, and no drift");
                    }

                    if (euDefect) {
                        findings.Add(new K7Finding {
                            Code = "DPAS_EU_REG_ACC_DEFECT_31828",
                            Severity = "critical",
                            Component = "canary_dpas",
                            GpuBdf = gpuBdf,
                            Message = string.Format(CultureInfo.InvariantCulture,
                                "#31828-class EU register-accumulator defect detected on {0}: reg_src0_mismatches={1}, null_src0_mismatches={2}, first_divergent_iter={3}, first_divergent_eu_wg={4}.",
                                arch ?? "unknown", regMm, nullMm,
                                firstIter.HasValue ? firstIter.Value.ToString(CultureInfo.InvariantCulture) : "null",
                                firstEuWg ?? "null"),
                            Remediation = "Apply safe fallback ARC_DPAS_ZERO_ACC=1 immediately and check driver update / hardware RMA (llama.cpp#31828 / intel/compute-runtime#1074)."
                        });
                    } else if (nondet) {
                        findings.Add(new K7Finding {
                            Code = "DPAS_NONDETERMINISM_OR_DRIVER",
                            Severity = "critical",
                            Component = "canary_dpas",
                            GpuBdf = gpuBdf,
                            Message = string.Format(CultureInfo.InvariantCulture,
                                "DPAS determinism failure: reg={0}, null={1}, unique_output_hashes={2}.",
                                regMm, nullMm, uniqHashes),
                            Remediation = "Update Intel NEO / Win11 DCH driver, re-run 8x canary, and check for thermal/power instability or driver bugs."
                        });
                    }
                    if (driftFailed) {
                        findings.Add(new K7Finding {
                            Code = "DPAS_DRIFT_EXCEEDED",
                            Severity = "critical",
                            Component = "canary_dpas",
                            GpuBdf = gpuBdf,
                            Message = string.Format(CultureInfo.InvariantCulture,
                                "DPAS max_abs_drift={0} exceeded tolerance {1}.", driftD, opts.MaxAbsDriftTol),
                            Remediation = "Verify dyadic rational canary inputs and inspect EU/driver numerics."
                        });
                    }
                }
            }

            // Optional 8x canary digest verification (either external or embedded `canary_digests`).
            IList<string> digestsToVerify = externalDigests;
            object embeddedDigestsObj;
            if (digestsToVerify == null && dpas.TryGetValue("canary_digests", out embeddedDigestsObj) && embeddedDigestsObj is List<object> dl) {
                var listStr = new List<string>(dl.Count);
                for (int i = 0; i < dl.Count; i++) listStr.Add(dl[i] as string);
                digestsToVerify = listStr;
            }

            bool digestsChecked = false;
            bool digestsVerified = false;
            int uniqueDigestCount = 0;
            if (digestsToVerify != null) {
                digestsChecked = true;
                K7DpasDigestCheckResult dcr = VerifyDpasCanaryDigests(digestsToVerify, opts.ExpectedDigestCount);
                digestsVerified = dcr.Valid;
                uniqueDigestCount = dcr.UniqueDigestCount;
                if (!dcr.Valid) {
                    errors.Add(dcr.ErrorCode + ": " + dcr.ErrorMessage);
                    if (dcr.ErrorCode == "DPAS_CANARY_DIGEST_MISMATCH") {
                        euDefect = true;
                        findings.Add(new K7Finding {
                            Code = "DPAS_CANARY_DIGEST_MISMATCH",
                            Severity = "critical",
                            Component = "canary_dpas",
                            GpuBdf = gpuBdf,
                            Message = dcr.ErrorMessage,
                            Remediation = "Apply ARC_DPAS_ZERO_ACC=1 and re-run 8x DPAS canary (#31828)."
                        });
                    }
                }
            }

            bool receiptValid = errors.Count == 0;
            bool gatePassed = receiptValid &&
                              (xmxStatus == "pass" || xmxStatus == "warn") &&
                              dpasStatus == "pass" &&
                              !euDefect &&
                              !nondet &&
                              !driftFailed &&
                              (!digestsChecked || digestsVerified);

            var doctorCanaries = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["xmx_probe"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["status"] = (xmxStatus == "pass" || xmxStatus == "warn" || xmxStatus == "skipped" || xmxStatus == "fail") ? xmxStatus : "fail",
                    ["warmup_iters"] = wuOk ? warmupIters : 0L,
                    ["selected_path"] = (selectedPath == "xmx" || selectedPath == "dp4a" || selectedPath == "cpu" || selectedPath == "unknown") ? selectedPath : "unknown",
                    ["xmx_tflops_est"] = ToSchemaNullableNumber(xmxTfObj),
                    ["dp4a_tflops_est"] = ToSchemaNullableNumber(dp4aTfObj),
                    ["clock_mhz_after_warmup"] = (clockVal == null || (clockVal is string cs2 && cs2 == "N/A")) ? null : clockVal
                },
                ["dpas_determinism"] = new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["status"] = (dpasStatus == "pass" || dpasStatus == "fail" || dpasStatus == "skipped") ? dpasStatus : "fail",
                    ["iterations"] = iters,
                    ["reg_src0_mismatches"] = regMm,
                    ["null_src0_mismatches"] = nullMm,
                    ["unique_output_hashes"] = uniqHashes,
                    ["first_divergent_iter"] = firstIter.HasValue ? (object)firstIter.Value : null,
                    ["first_divergent_eu_wg"] = firstEuWg,
                    ["attribution"] = (attribution == "ok" || attribution == "suspected_eu_reg_acc_defect" ||
                                       attribution == "nondeterminism_or_driver" || attribution == "skipped")
                        ? attribution : "nondeterminism_or_driver"
                }
            };

            return new K7CanaryValidationResult {
                ReceiptValid = receiptValid,
                GatePassed = gatePassed,
                ArchTarget = arch,
                EuDefect31828Detected = euDefect,
                NondeterminismDetected = nondet,
                CanaryDigestsChecked = digestsChecked,
                CanaryDigestsVerified = digestsVerified,
                UniqueCanaryDigestCount = uniqueDigestCount,
                Errors = errors.ToArray(),
                Findings = findings.ToArray(),
                DoctorV2Canaries = doctorCanaries
            };
        }

        static void CheckSkippedNa(List<string> errors, string field, object val)
        {
            if (val != null && !(val is string s && s == "N/A")) {
                errors.Add(field + ": skipped probe must use 'N/A' (never fabricate value)");
            }
        }

        static bool TryReadNonNegInt(
            Dictionary<string, object> dict,
            string key,
            out long value,
            List<string> errors,
            string field)
        {
            value = 0;
            object raw;
            if (!dict.TryGetValue(key, out raw) || !TryAsExactInt64(raw, out value) || value < 0) {
                errors.Add(field + ": expected non-negative int");
                value = 0;
                return false;
            }
            return true;
        }

        // =====================================================================
        // Subsystem 4: Self-Contained arcane.doctor.v2 Draft 2020-12 Schema Gate
        // =====================================================================

        static object ResolveJsonRef(Dictionary<string, object> root, string refPtr)
        {
            if (string.IsNullOrEmpty(refPtr) || !refPtr.StartsWith("#/", StringComparison.Ordinal))
                throw new K7GuardException("SCHEMA_BAD_REF", "Unsupported non-local $ref: " + refPtr);
            object cur = root;
            string[] parts = refPtr.Substring(2).Split('/');
            for (int i = 0; i < parts.Length; i++) {
                string part = parts[i].Replace("~1", "/").Replace("~0", "~");
                var curDict = cur as Dictionary<string, object>;
                if (curDict == null || !curDict.TryGetValue(part, out cur))
                    throw new K7GuardException("SCHEMA_BAD_REF", "Unresolvable $ref pointer '" + refPtr + "' at '" + part + "'");
            }
            return cur;
        }

        static bool MatchesJsonType(object val, string expected)
        {
            switch (expected) {
                case "null": return val == null;
                case "boolean": return val is bool;
                case "integer": return val is long || val is int;
                case "number":
                    if (val is bool) return false;
                    if (val is double d) return K7DoctorConstants.IsFinite(d);
                    if (val is float f) return !float.IsNaN(f) && !float.IsInfinity(f);
                    return val is long || val is int;
                case "string": return val is string;
                case "array": return val is List<object>;
                case "object": return val is Dictionary<string, object>;
                default:
                    throw new K7GuardException("SCHEMA_INVALID", "Unknown JSON Schema type: " + expected);
            }
        }

        static bool JsonEqual(object a, object b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            if ((a is bool) != (b is bool)) return false;
            double da, db;
            if (TryAsDouble(a, out da) && TryAsDouble(b, out db)) {
                if (!K7DoctorConstants.IsFinite(da) || !K7DoctorConstants.IsFinite(db)) return false;
                return da == db;
            }
            if (a.GetType() != b.GetType()) return false;
            if (a is List<object> la && b is List<object> lb) {
                if (la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) {
                    if (!JsonEqual(la[i], lb[i])) return false;
                }
                return true;
            }
            if (a is Dictionary<string, object> daDict && b is Dictionary<string, object> dbDict) {
                if (daDict.Count != dbDict.Count) return false;
                foreach (var kv in daDict) {
                    object bv;
                    if (!dbDict.TryGetValue(kv.Key, out bv) || !JsonEqual(kv.Value, bv)) return false;
                }
                return true;
            }
            return Equals(a, b);
        }

        static bool CheckSchemaFormat(string val, string fmt)
        {
            if (fmt == "date-time") {
                if (!IsoDateTimeSchemaRegex.IsMatch(val)) return false;
                DateTimeOffset dto;
                return DateTimeOffset.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dto);
            }
            if (fmt == "date") {
                if (!DateSchemaRegex.IsMatch(val)) return false;
                DateTime dt;
                return DateTime.TryParseExact(val, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
            }
            if (fmt == "uuid") return UuidSchemaRegex.IsMatch(val);
            return true;
        }

        static void ValidateNode(object inst, object schemaObj, Dictionary<string, object> root, string path, List<string> errors)
        {
            if (schemaObj is bool sb) {
                if (!sb) errors.Add(path + ": rejected by boolean schema false");
                return;
            }
            var schema = schemaObj as Dictionary<string, object>;
            if (schema == null) {
                errors.Add(path + ": invalid schema object");
                return;
            }

            object refVal;
            if (schema.TryGetValue("$ref", out refVal) && refVal is string refStr)
                ValidateNode(inst, ResolveJsonRef(root, refStr), root, path, errors);

            object typeVal;
            if (schema.TryGetValue("type", out typeVal)) {
                var types = new List<string>();
                if (typeVal is string ts) types.Add(ts);
                else if (typeVal is List<object> tl) {
                    for (int i = 0; i < tl.Count; i++) {
                        if (tl[i] is string tsi) types.Add(tsi);
                    }
                }
                bool matched = false;
                for (int i = 0; i < types.Count; i++) {
                    if (MatchesJsonType(inst, types[i])) { matched = true; break; }
                }
                if (!matched) {
                    errors.Add(path + ": expected type [" + string.Join(",", types) + "]");
                    return;
                }
            }

            object constVal;
            if (schema.TryGetValue("const", out constVal) && !JsonEqual(inst, constVal))
                errors.Add(path + ": value does not match const");

            object enumVal;
            if (schema.TryGetValue("enum", out enumVal) && enumVal is List<object> enumList) {
                bool found = false;
                for (int i = 0; i < enumList.Count; i++) {
                    if (JsonEqual(inst, enumList[i])) { found = true; break; }
                }
                if (!found) errors.Add(path + ": value not in enum");
            }

            double numVal;
            if (TryAsDouble(inst, out numVal)) {
                if (!K7DoctorConstants.IsFinite(numVal)) {
                    errors.Add(path + ": non-finite number");
                } else {
                    double bound;
                    object bv;
                    if (schema.TryGetValue("minimum", out bv) && TryAsDouble(bv, out bound) && numVal < bound)
                        errors.Add(path + ": < minimum");
                    if (schema.TryGetValue("maximum", out bv) && TryAsDouble(bv, out bound) && numVal > bound)
                        errors.Add(path + ": > maximum");
                    if (schema.TryGetValue("exclusiveMinimum", out bv) && TryAsDouble(bv, out bound) && numVal <= bound)
                        errors.Add(path + ": <= exclusiveMinimum");
                    if (schema.TryGetValue("exclusiveMaximum", out bv) && TryAsDouble(bv, out bound) && numVal >= bound)
                        errors.Add(path + ": >= exclusiveMaximum");
                }
            }

            if (inst is string strVal) {
                long lim;
                object lv;
                if (schema.TryGetValue("minLength", out lv) && TryAsExactInt64(lv, out lim) && strVal.Length < lim)
                    errors.Add(path + ": len < minLength");
                if (schema.TryGetValue("maxLength", out lv) && TryAsExactInt64(lv, out lim) && strVal.Length > lim)
                    errors.Add(path + ": len > maxLength");
                object patObj;
                if (schema.TryGetValue("pattern", out patObj) && patObj is string patStr) {
                    if (!Regex.IsMatch(strVal, patStr, RegexOptions.CultureInvariant))
                        errors.Add(path + ": does not match pattern");
                }
                object fmtObj;
                if (schema.TryGetValue("format", out fmtObj) && fmtObj is string fmtStr) {
                    if (!CheckSchemaFormat(strVal, fmtStr))
                        errors.Add(path + ": fails format '" + fmtStr + "'");
                }
            }

            if (inst is List<object> arrVal) {
                long lim;
                object lv;
                if (schema.TryGetValue("minItems", out lv) && TryAsExactInt64(lv, out lim) && arrVal.Count < lim)
                    errors.Add(path + ": array len < minItems");
                if (schema.TryGetValue("maxItems", out lv) && TryAsExactInt64(lv, out lim) && arrVal.Count > lim)
                    errors.Add(path + ": array len > maxItems");
                object uiObj;
                if (schema.TryGetValue("uniqueItems", out uiObj) && uiObj is bool uib && uib) {
                    for (int i = 0; i < arrVal.Count; i++) {
                        for (int j = i + 1; j < arrVal.Count; j++) {
                            if (JsonEqual(arrVal[i], arrVal[j])) {
                                errors.Add(path + ": duplicate items at [" + i + "] and [" + j + "]");
                                break;
                            }
                        }
                    }
                }
                object itemsSchema;
                if (schema.TryGetValue("items", out itemsSchema)) {
                    for (int i = 0; i < arrVal.Count; i++)
                        ValidateNode(arrVal[i], itemsSchema, root, path + "[" + i + "]", errors);
                }
            }

            if (inst is Dictionary<string, object> objVal) {
                object reqObj;
                if (schema.TryGetValue("required", out reqObj) && reqObj is List<object> reqList) {
                    for (int i = 0; i < reqList.Count; i++) {
                        string rk = reqList[i] as string;
                        if (rk != null && !objVal.ContainsKey(rk))
                            errors.Add(path + ": missing required key '" + rk + "'");
                    }
                }
                long minProps;
                object mpObj;
                if (schema.TryGetValue("minProperties", out mpObj) && TryAsExactInt64(mpObj, out minProps) && objVal.Count < minProps)
                    errors.Add(path + ": object has fewer keys than minProperties");

                object propsObj, patPropsObj, addPropObj;
                var props = schema.TryGetValue("properties", out propsObj) ? propsObj as Dictionary<string, object> : null;
                var patProps = schema.TryGetValue("patternProperties", out patPropsObj) ? patPropsObj as Dictionary<string, object> : null;
                bool hasAddProp = schema.TryGetValue("additionalProperties", out addPropObj);

                foreach (var kv in objVal) {
                    bool matched = false;
                    object sub;
                    if (props != null && props.TryGetValue(kv.Key, out sub)) {
                        matched = true;
                        ValidateNode(kv.Value, sub, root, path + "." + kv.Key, errors);
                    }
                    if (patProps != null) {
                        foreach (var pk in patProps) {
                            if (Regex.IsMatch(kv.Key, pk.Key, RegexOptions.CultureInvariant)) {
                                matched = true;
                                ValidateNode(kv.Value, pk.Value, root, path + "." + kv.Key, errors);
                            }
                        }
                    }
                    if (!matched && hasAddProp) {
                        if (addPropObj is bool apb && !apb)
                            errors.Add(path + ": unexpected additionalProperty '" + kv.Key + "'");
                        else if (addPropObj is Dictionary<string, object>)
                            ValidateNode(kv.Value, addPropObj, root, path + "." + kv.Key, errors);
                    }
                }
            }

            object allOfObj;
            if (schema.TryGetValue("allOf", out allOfObj) && allOfObj is List<object> allOfList) {
                for (int i = 0; i < allOfList.Count; i++)
                    ValidateNode(inst, allOfList[i], root, path, errors);
            }
            object anyOfObj;
            if (schema.TryGetValue("anyOf", out anyOfObj) && anyOfObj is List<object> anyOfList) {
                bool ok = false;
                for (int i = 0; i < anyOfList.Count; i++) {
                    var subErr = new List<string>();
                    ValidateNode(inst, anyOfList[i], root, path, subErr);
                    if (subErr.Count == 0) { ok = true; break; }
                }
                if (!ok) errors.Add(path + ": failed all anyOf branches");
            }
            object oneOfObj;
            if (schema.TryGetValue("oneOf", out oneOfObj) && oneOfObj is List<object> oneOfList) {
                int hits = 0;
                for (int i = 0; i < oneOfList.Count; i++) {
                    var subErr = new List<string>();
                    ValidateNode(inst, oneOfList[i], root, path, subErr);
                    if (subErr.Count == 0) hits++;
                }
                if (hits != 1) errors.Add(path + ": matched " + hits + " oneOf branches (expected 1)");
            }
            object notObj;
            if (schema.TryGetValue("not", out notObj)) {
                var subErr = new List<string>();
                ValidateNode(inst, notObj, root, path, subErr);
                if (subErr.Count == 0) errors.Add(path + ": matched disallowed 'not' schema");
            }
            object ifObj;
            if (schema.TryGetValue("if", out ifObj)) {
                var condErr = new List<string>();
                ValidateNode(inst, ifObj, root, path, condErr);
                object branchObj;
                if (condErr.Count == 0 && schema.TryGetValue("then", out branchObj))
                    ValidateNode(inst, branchObj, root, path, errors);
                else if (condErr.Count > 0 && schema.TryGetValue("else", out branchObj))
                    ValidateNode(inst, branchObj, root, path, errors);
            }
        }

        internal static string[] ValidateAgainstSchema(object instance, Dictionary<string, object> schema)
        {
            List<string> nf = FindNonFiniteNumbers(instance);
            if (nf.Count > 0) return nf.ToArray();
            var errors = new List<string>();
            ValidateNode(instance, schema, schema, "$", errors);
            return errors.ToArray();
        }

        static readonly HashSet<string> BuiltInDoctorV2RequiredKeys = new HashSet<string>(StringComparer.Ordinal) {
            "schema_version", "generated_at_utc", "redacted", "overall_status", "arcane_version",
            "host", "runtime", "cache", "gpus", "recommended_gpu_bdf",
            "cpu_fallback", "canaries", "config_audit", "hang_isolation", "findings"
        };

        internal static K7DoctorV2ValidationResult ValidateDoctorV2ReportJson(
            string reportJson,
            string schemaJson = null)
        {
            object parsed = ParseStrictJson(reportJson);
            var report = parsed as Dictionary<string, object>;
            if (report == null) {
                return new K7DoctorV2ValidationResult {
                    Valid = false,
                    Errors = new[] { "$: report root must be a JSON object" }
                };
            }

            Dictionary<string, object> schema = null;
            if (schemaJson != null) {
                schema = ParseStrictJson(schemaJson) as Dictionary<string, object>;
                if (schema == null)
                    throw new K7GuardException("SCHEMA_INVALID", "Schema JSON must be an object");
                string schemaConst = null;
                object propsObj, svObj, constObj;
                if (schema.TryGetValue("properties", out propsObj) && propsObj is Dictionary<string, object> sp &&
                    sp.TryGetValue("schema_version", out svObj) && svObj is Dictionary<string, object> svd &&
                    svd.TryGetValue("const", out constObj)) {
                    schemaConst = constObj as string;
                }
                if (schemaConst != K7DoctorConstants.SchemaVersion)
                    throw new K7GuardException("SCHEMA_INVALID", "Provided schema is not arcane.doctor.v2");
            }

            return ValidateDoctorV2Report(report, schema);
        }

        internal static K7DoctorV2ValidationResult ValidateDoctorV2Report(
            Dictionary<string, object> report,
            Dictionary<string, object> schema = null)
        {
            if (report == null) {
                return new K7DoctorV2ValidationResult {
                    Valid = false,
                    Errors = new[] { "$: report is null" }
                };
            }

            List<string> errs = FindNonFiniteNumbers(report);
            if (errs.Count == 0 && schema != null) {
                errs.AddRange(ValidateAgainstSchema(report, schema));
            } else if (errs.Count == 0) {
                ValidateDoctorV2BuiltIn(report, errs);
            }

            object svObj, avObj, hostObj, hnObj;
            string sv = report.TryGetValue("schema_version", out svObj) ? svObj as string : null;
            string av = report.TryGetValue("arcane_version", out avObj) ? avObj as string : null;
            string hn = report.TryGetValue("host", out hostObj) && hostObj is Dictionary<string, object> hd &&
                        hd.TryGetValue("hostname", out hnObj) ? hnObj as string : null;

            return new K7DoctorV2ValidationResult {
                Valid = errs.Count == 0,
                SchemaVersion = sv,
                Errors = errs.Select(RedactSafe).ToArray(),
                EchoArcaneVersion = av == null ? null : RedactSafe(av),
                EchoHostname = hn == null ? null : RedactSafe(hn),
                RedactedReport = (Dictionary<string, object>)RedactJsonValue(report)
            };
        }

        static void ValidateDoctorV2BuiltIn(Dictionary<string, object> report, List<string> errs)
        {
            foreach (string req in BuiltInDoctorV2RequiredKeys) {
                if (!report.ContainsKey(req))
                    errs.Add("$: missing required key '" + req + "'");
            }
            foreach (string k in report.Keys) {
                if (!BuiltInDoctorV2RequiredKeys.Contains(k))
                    errs.Add("$: unexpected additionalProperty '" + k + "'");
            }

            object svObj;
            if (!report.TryGetValue("schema_version", out svObj) || !(svObj is string sv) || sv != K7DoctorConstants.SchemaVersion)
                errs.Add("$.schema_version: expected const '" + K7DoctorConstants.SchemaVersion + "'");

            object tsObj;
            if (report.TryGetValue("generated_at_utc", out tsObj) && (!(tsObj is string ts) || !CheckSchemaFormat(ts, "date-time")))
                errs.Add("$.generated_at_utc: invalid ISO-8601 date-time");

            object ovObj;
            if (report.TryGetValue("overall_status", out ovObj) && (!(ovObj is string ov) || (ov != "ok" && ov != "warn" && ov != "fail")))
                errs.Add("$.overall_status: must be ok, warn, or fail");

            object redObj;
            if (report.TryGetValue("redacted", out redObj) && !(redObj is bool))
                errs.Add("$.redacted: must be boolean");

            object hostObj;
            if (report.TryGetValue("host", out hostObj) && hostObj is Dictionary<string, object> host) {
                object aspmObj;
                if (host.TryGetValue("win11_aspm_ac_setting", out aspmObj) && aspmObj != null) {
                    string aspmS = aspmObj as string;
                    if (aspmS != "0x0" && aspmS != "0x1" && aspmS != "0x2")
                        errs.Add("$.host.win11_aspm_ac_setting: expected null, '0x0', '0x1', or '0x2'");
                }
            } else {
                errs.Add("$.host: expected object");
            }

            object cfgObj;
            if (report.TryGetValue("config_audit", out cfgObj) && cfgObj is Dictionary<string, object> cfg) {
                object exitObj;
                if (cfg.TryGetValue("cap_refusal_exit_code", out exitObj)) {
                    long code;
                    if (!TryAsExactInt64(exitObj, out code) || code != 2)
                        errs.Add("$.config_audit.cap_refusal_exit_code: must be 2 (VRAM cap refusal exit code)");
                }
            } else {
                errs.Add("$.config_audit: expected object");
            }

            object gpusObj;
            if (report.TryGetValue("gpus", out gpusObj) && gpusObj is List<object> gpus) {
                for (int i = 0; i < gpus.Count; i++) {
                    var gpu = gpus[i] as Dictionary<string, object>;
                    if (gpu == null) { errs.Add("$.gpus[" + i + "]: expected object"); continue; }
                    object bdfObj;
                    if (gpu.TryGetValue("bdf", out bdfObj) && (!(bdfObj is string bdf) || !BdfExactRegex.IsMatch(bdf)))
                        errs.Add("$.gpus[" + i + "].bdf: invalid PCI BDF");
                }
            } else {
                errs.Add("$.gpus: expected array");
            }

            object recBdfObj;
            if (report.TryGetValue("recommended_gpu_bdf", out recBdfObj) && recBdfObj != null &&
                (!(recBdfObj is string rb) || !BdfExactRegex.IsMatch(rb))) {
                errs.Add("$.recommended_gpu_bdf: invalid PCI BDF");
            }

            object rtObj;
            if (report.TryGetValue("runtime", out rtObj) && rtObj is Dictionary<string, object> rt) {
                object zelObj;
                if (rt.TryGetValue("ze_loader_check", out zelObj) && zelObj is Dictionary<string, object> zel) {
                    if (!zel.ContainsKey("openvino_conflict_194267"))
                        errs.Add("$.runtime.ze_loader_check: missing required key 'openvino_conflict_194267'");
                }
                object drvObj;
                if (rt.TryGetValue("win11_driver", out drvObj) && drvObj is Dictionary<string, object> drv) {
                    object verObj, whqlObj, betaObj;
                    if (drv.TryGetValue("version", out verObj) && verObj is string ver && ver == "32.0.101.9261" &&
                        drv.TryGetValue("whql_9261_verified", out whqlObj) && whqlObj is bool wb && wb &&
                        drv.TryGetValue("beta_9261_collision_risk", out betaObj) && betaObj is bool bb && bb) {
                        errs.Add("$.runtime.win11_driver: contradictory WHQL 9261 verified + beta collision risk");
                    }
                    object sha512Obj;
                    if (drv.TryGetValue("installer_sha512", out sha512Obj) && sha512Obj != null) {
                        if (!(sha512Obj is string sh) || !Regex.IsMatch(sh, "^[0-9a-fA-F]{128}$", RegexOptions.CultureInvariant))
                            errs.Add("$.runtime.win11_driver.installer_sha512: must be 128 hex chars");
                    }
                }
            }
        }

        // =====================================================================
        // Unified Guard Evaluator
        // =====================================================================

        internal static K7DoctorGuardReport EvaluateGuard(K7DoctorGuardRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var findings = new List<K7Finding>();
            var errors = new List<string>();
            K7TrailingSpaceEnvIssue[] trailing = DetectTrailingWhitespaceEnvIssues(request.Environ);

            K7AspmWheaCorrelationResult aspmWhea = null;
            if (request.WheaXmlBytes != null || request.WheaXml != null ||
                request.IdleWheaXml != null || request.ActiveWheaXml != null ||
                request.PowercfgOutput != null || request.PowercfgOutputBytes != null ||
                request.AspmAcOverride != null) {
                try {
                    string effPowercfg = request.PowercfgOutput ??
                        (request.PowercfgOutputBytes != null ? DecodePowercfgBytes(request.PowercfgOutputBytes) : null);
                    if (request.WheaXmlBytes != null) {
                        aspmWhea = CorrelateAspmAndWheaBytes(
                            request.WheaXmlBytes, effPowercfg, request.AspmAcOverride,
                            request.GpuBdf, request.SessionStartUtc, request.BaselineMaxRecordId,
                            request.BaselineHistoricalCorrected, request.MeasurementEndUtc, request.SteadyWindowS);
                    } else {
                        aspmWhea = CorrelateAspmAndWhea(
                            request.WheaXml, effPowercfg, request.AspmAcOverride,
                            request.GpuBdf, request.SessionStartUtc, request.BaselineMaxRecordId,
                            request.BaselineHistoricalCorrected, request.MeasurementEndUtc, request.SteadyWindowS,
                            request.IdleWheaXml, request.ActiveWheaXml);
                    }
                    findings.AddRange(aspmWhea.Findings);
                } catch (K7GuardException ex) {
                    errors.Add(ex.Code + ": " + RedactSafe(ex.Message));
                }
            }

            K7CacheGuardResult cacheGuard = null;
            if (request.RunCacheGuard || request.CacheDir != null || request.Environ != null) {
                cacheGuard = ValidateNeoCacheGuard(
                    request.CacheDir, request.Environ, request.IsContainer, request.UrL0V2Enabled,
                    request.AllowedRoots, request.MinFreeMiB, request.ProbeWrite, request.AutoFix,
                    request.IsNtMode, request.WinAttrsFn);
                findings.AddRange(cacheGuard.Findings);
            }

            K7DpasDigestCheckResult digestCheck = null;
            if (request.CanaryDigests != null) {
                int expCount = request.CanaryOptions != null ? request.CanaryOptions.ExpectedDigestCount : 8;
                digestCheck = VerifyDpasCanaryDigests(request.CanaryDigests, expCount);
                if (!digestCheck.Valid) {
                    errors.Add(digestCheck.ErrorCode + ": " + RedactSafe(digestCheck.ErrorMessage));
                    if (request.CanaryReceiptJson == null) {
                        findings.Add(new K7Finding {
                            Code = digestCheck.ErrorCode,
                            Severity = "critical",
                            Component = "canary_dpas",
                            GpuBdf = NormalizeBdf(request.GpuBdf),
                            Message = RedactSafe(digestCheck.ErrorMessage),
                            Remediation = "Apply ARC_DPAS_ZERO_ACC=1 and re-run 8x DPAS canary (#31828)."
                        });
                    }
                }
            }

            K7CanaryValidationResult canaryVal = null;
            if (request.CanaryReceiptJson != null) {
                try {
                    canaryVal = ValidateCanaryReceiptJson(
                        request.CanaryReceiptJson, request.CanaryOptions, request.CanaryDigests);
                    findings.AddRange(canaryVal.Findings);
                    for (int i = 0; i < canaryVal.Errors.Length; i++)
                        errors.Add(RedactSafe(canaryVal.Errors[i]));
                } catch (K7GuardException ex) {
                    errors.Add(ex.Code + ": " + RedactSafe(ex.Message));
                }
            }

            K7DoctorV2ValidationResult schemaVal = null;
            if (request.DoctorV2ReportJson != null) {
                try {
                    schemaVal = ValidateDoctorV2ReportJson(request.DoctorV2ReportJson, request.DoctorV2SchemaJson);
                    if (!schemaVal.Valid) {
                        for (int i = 0; i < schemaVal.Errors.Length; i++)
                            errors.Add(RedactSafe(schemaVal.Errors[i]));
                    }
                } catch (K7GuardException ex) {
                    errors.Add(ex.Code + ": " + RedactSafe(ex.Message));
                }
            }

            // Redact all findings fail-closed and enforce PowerShell Admin guidance.
            for (int i = 0; i < findings.Count; i++) {
                findings[i].Message = RedactSafe(findings[i].Message);
                findings[i].Remediation = EnsurePowercfgAdminPrompt(RedactSafe(findings[i].Remediation));
            }

            bool hasCritical = findings.Any(f => f.Severity == "critical");
            bool hasWarn = findings.Any(f => f.Severity == "warn");
            string overall = "ok";
            if (hasCritical || errors.Count > 0 ||
                (cacheGuard != null && cacheGuard.Status == "fail") ||
                (canaryVal != null && !canaryVal.GatePassed) ||
                (digestCheck != null && !digestCheck.Valid) ||
                (schemaVal != null && !schemaVal.Valid)) {
                overall = "fail";
            } else if (hasWarn || (cacheGuard != null && cacheGuard.Status == "warn") || trailing.Length > 0) {
                overall = "warn";
            }

            var report = new K7DoctorGuardReport {
                OverallStatus = overall,
                AspmWhea = aspmWhea,
                CacheGuard = cacheGuard,
                CanaryValidation = canaryVal,
                DigestCheck = digestCheck,
                DoctorV2Validation = schemaVal,
                TrailingSpaceEnvIssues = trailing,
                Findings = findings.ToArray(),
                Errors = errors.ToArray()
            };
            report.UserFriendlySummary = FormatAge10To80DoctorSummary(report);
            return report;
        }

        // =====================================================================
        // Age 10-80 Plain-English Doctor Formatter & Text Hygiene Validator
        // =====================================================================

        internal static string EnsurePowercfgAdminPrompt(string remediation)
        {
            if (string.IsNullOrEmpty(remediation)) return "";
            if (remediation.IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) < 0)
                return remediation;

            string cleaned = PowerShellChainRegex.Replace(remediation, "; ");
            bool hasAdmin = cleaned.IndexOf("Administrator", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            cleaned.IndexOf("(Admin)", StringComparison.OrdinalIgnoreCase) >= 0;
            if (hasAdmin) return cleaned;
            return PowerShellAdminPrefix + ". " + cleaned;
        }

        internal static string FormatAge10To80StatusLabel(string machineStatus, bool nonFatal)
        {
            string s = (machineStatus ?? "").Trim().ToLowerInvariant();
            switch (s) {
                case "pass":
                case "ok":
                    return "All Clear";
                case "skip":
                case "not_measured":
                    return "Not Checked";
                case "info":
                    return "Good to Know";
                case "warn":
                    return nonFatal ? "Needs Attention (non-fatal)" : "Needs Attention";
                case "fail":
                    return nonFatal ? "Action Recommended (non-fatal)" : "Action Needed";
                case "critical":
                    return nonFatal ? "Action Recommended (non-fatal)" : "Action Needed";
                default:
                    return "Not Checked";
            }
        }

        internal static K7UserFacingTextHygieneResult ValidateUserFacingTextHygiene(string text)
        {
            if (string.IsNullOrEmpty(text))
                return new K7UserFacingTextHygieneResult { Clean = true };
            var violations = new List<K7TextHygieneViolation>();
            CollectHygieneViolations(text, violations);
            return new K7UserFacingTextHygieneResult {
                Clean = violations.Count == 0,
                Violations = violations.ToArray()
            };
        }

        internal static K7UserFacingTextHygieneResult ValidateUserFacingTextHygiene(IEnumerable<string> texts)
        {
            var violations = new List<K7TextHygieneViolation>();
            if (texts != null) {
                foreach (string t in texts) {
                    if (!string.IsNullOrEmpty(t))
                        CollectHygieneViolations(t, violations);
                }
            }
            return new K7UserFacingTextHygieneResult {
                Clean = violations.Count == 0,
                Violations = violations.ToArray()
            };
        }

        static void CollectHygieneViolations(string text, List<K7TextHygieneViolation> violations)
        {
            Match mMachine = MachineDebugLeakRegex.Match(text);
            if (mMachine.Success) {
                violations.Add(new K7TextHygieneViolation {
                    Code = "MACHINE_DEBUG_LEAK",
                    MatchedToken = mMachine.Value,
                    Message = "User-facing text contains hardcoded machine or lab label '" + mMachine.Value + "'."
                });
            }

            Match mInternal = InternalDebugJargonRegex.Match(text);
            if (mInternal.Success) {
                violations.Add(new K7TextHygieneViolation {
                    Code = "INTERNAL_DEBUG_JARGON",
                    MatchedToken = mInternal.Value,
                    Message = "User-facing text contains internal debug/wave tag '" + mInternal.Value + "'."
                });
            }

            if (text.IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) >= 0) {
                bool hasAdmin = text.IndexOf("Administrator", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("(Admin)", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!hasAdmin) {
                    violations.Add(new K7TextHygieneViolation {
                        Code = "POWERCFG_MISSING_ADMIN_PROMPT",
                        MatchedToken = "powercfg",
                        Message = "powercfg instruction must tell the user to run PowerShell as Administrator."
                    });
                }
                if (text.IndexOf("&&", StringComparison.Ordinal) >= 0) {
                    violations.Add(new K7TextHygieneViolation {
                        Code = "POWERCFG_UNSAFE_PS51_CHAIN",
                        MatchedToken = "&&",
                        Message = "powercfg instruction must use PowerShell 5.1 semicolon ';' instead of '&&'."
                    });
                }
            }

            Match mFail = HarshRawFailBadgeRegex.Match(text);
            if (mFail.Success) {
                violations.Add(new K7TextHygieneViolation {
                    Code = "HARSH_RAW_FAIL_LABEL",
                    MatchedToken = mFail.Value.Trim(),
                    Message = "User-facing text uses harsh raw FAIL label; prefer calm plain-English status wording."
                });
            }
        }

        internal static K7Age10To80CheckItem FormatAge10To80DoctorCheck(DoctorCheckV2 check)
        {
            if (check == null) return new K7Age10To80CheckItem();
            string id = check.Id ?? "";
            string machineStatus = (check.Status ?? "skip").Trim().ToLowerInvariant();
            bool nonFatal = id == "whea_17_cold_ramp" ||
                            id == "win11_pcie_aspm_ac" ||
                            id == "win11_wddm_commit_budget" ||
                            machineStatus == "warn" ||
                            machineStatus == "skip" ||
                            machineStatus == "pass";
            if (check.Details != null && check.Details.ContainsKey("non_fatal") && check.Details["non_fatal"] is bool nf)
                nonFatal = nf;

            string displayStatus = null;
            if (check.Details != null && check.Details.ContainsKey("display_status"))
                displayStatus = check.Details["display_status"] as string;
            if (string.IsNullOrWhiteSpace(displayStatus))
                displayStatus = FormatAge10To80StatusLabel(machineStatus, nonFatal);

            string summary = null;
            if (check.Details != null && check.Details.ContainsKey("plain_english_summary"))
                summary = check.Details["plain_english_summary"] as string;

            if (string.IsNullOrWhiteSpace(summary)) {
                bool pfProbeUnavailable = check.Details != null &&
                                          check.Details.ContainsKey("pagefile_probe_unavailable") &&
                                          check.Details["pagefile_probe_unavailable"] is bool pfu && pfu;
                bool activeBurst = check.Details != null &&
                                   check.Details.ContainsKey("active_burst") &&
                                   check.Details["active_burst"] is bool ab && ab;
                if (id == "whea_17_cold_ramp" && (machineStatus == "warn" || machineStatus == "fail")) {
                    summary = activeBurst ? Whea17ActiveBurstCalmExplanation : Whea17CalmExplanation;
                } else if (id == "win11_wddm_commit_budget" && pfProbeUnavailable) {
                    summary = WddmPagefileProbeUnavailableExplanation;
                } else if (id == "win11_wddm_commit_budget" && (machineStatus == "warn" || machineStatus == "fail")) {
                    summary = WddmCommitCalmExplanation;
                } else if (id == "win11_pcie_aspm_ac" && (machineStatus == "warn" || machineStatus == "fail")) {
                    summary = "Turning off PCIe Link State Power Management usually prevents harmless graphics-card bus retry notices.";
                } else {
                    summary = ScrubPlainEnglishFallback(check.Summary ?? "");
                }
            } else {
                summary = ScrubPlainEnglishFallback(summary);
            }

            string action = EnsurePowercfgAdminPrompt(ScrubPlainEnglishFallback(check.Remediation ?? ""));
            return new K7Age10To80CheckItem {
                Id = id,
                MachineStatus = machineStatus,
                DisplayStatus = ScrubPlainEnglishFallback(displayStatus),
                PlainEnglishSummary = RedactSafe(summary),
                ActionStep = RedactSafe(action),
                NonFatal = nonFatal
            };
        }

        static string ScrubPlainEnglishFallback(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = MachineDebugLeakRegex.Replace(raw, "this PC");
            s = InternalDebugJargonRegex.Replace(s, "");
            s = HarshRawFailBadgeRegex.Replace(s, "Action Recommended");
            s = Regex.Replace(s, @"\s{2,}", " ").Trim();
            return s;
        }

        internal static K7Age10To80DoctorSummary FormatAge10To80DoctorSummary(IEnumerable<DoctorCheckV2> checks)
        {
            var items = new List<K7Age10To80CheckItem>();
            if (checks != null) {
                foreach (var c in checks) {
                    if (c != null) items.Add(FormatAge10To80DoctorCheck(c));
                }
            }
            return BuildAge10To80SummaryFromItems(items);
        }

        internal static K7Age10To80DoctorSummary FormatAge10To80DoctorSummary(K7DoctorGuardReport report)
        {
            if (report == null)
                return BuildAge10To80SummaryFromItems(new List<K7Age10To80CheckItem>());

            var items = new List<K7Age10To80CheckItem>();
            if (report.AspmWhea != null) {
                bool isFatal = report.AspmWhea.AerWhea != null &&
                               report.AspmWhea.AerWhea.Classification == "uncorrected_fatal";
                string status = isFatal ? "critical"
                    : report.AspmWhea.AerWhea != null && report.AspmWhea.AerWhea.Classification == "sustained_corrected" ? "warn"
                    : report.AspmWhea.Measured ? (report.AspmWhea.Win11AspmAcSetting == "0x2" ? "warn" : "pass")
                    : "skip";
                bool activeBurst = report.AspmWhea.AerWhea != null && report.AspmWhea.AerWhea.ActiveBurst;
                string action = report.AspmWhea.Win11AspmAcSetting == "0x2" || isFatal || status == "warn" || activeBurst
                    ? EnsurePowercfgAdminPrompt(report.AspmWhea.OptionalUserRemediationInstructions)
                    : "";
                string summary = !string.IsNullOrWhiteSpace(report.AspmWhea.PlainEnglishSummary)
                    ? report.AspmWhea.PlainEnglishSummary
                    : report.AspmWhea.BeginnerHint;
                items.Add(new K7Age10To80CheckItem {
                    Id = "whea_17_cold_ramp",
                    MachineStatus = status,
                    DisplayStatus = ScrubPlainEnglishFallback(report.AspmWhea.DisplayStatusLabel),
                    PlainEnglishSummary = RedactSafe(ScrubPlainEnglishFallback(summary)),
                    ActionStep = RedactSafe(ScrubPlainEnglishFallback(action)),
                    NonFatal = !isFatal
                });
            }

            if (report.Findings != null) {
                for (int i = 0; i < report.Findings.Length; i++) {
                    K7Finding f = report.Findings[i];
                    if (f == null) continue;
                    if (report.AspmWhea != null && f.Component == "pcie_aer") continue;
                    bool nonFatal = f.Severity != "critical";
                    items.Add(new K7Age10To80CheckItem {
                        Id = f.Code ?? f.Component ?? "finding",
                        MachineStatus = f.Severity ?? "info",
                        DisplayStatus = FormatAge10To80StatusLabel(f.Severity, nonFatal),
                        PlainEnglishSummary = RedactSafe(ScrubPlainEnglishFallback(f.Message)),
                        ActionStep = RedactSafe(EnsurePowercfgAdminPrompt(ScrubPlainEnglishFallback(f.Remediation))),
                        NonFatal = nonFatal
                    });
                }
            }

            return BuildAge10To80SummaryFromItems(items);
        }

        static K7Age10To80DoctorSummary BuildAge10To80SummaryFromItems(List<K7Age10To80CheckItem> items)
        {
            bool anyActionNeeded = items.Any(i => !i.NonFatal && (i.MachineStatus == "fail" || i.MachineStatus == "critical"));
            bool anyActionRec = items.Any(i => i.NonFatal && (
                i.MachineStatus == "fail" ||
                i.MachineStatus == "critical" ||
                string.Equals(i.DisplayStatus, "Action Recommended (non-fatal)", StringComparison.Ordinal)));
            bool anyWarn = items.Any(i => i.MachineStatus == "warn");
            bool anyChecked = items.Any(i => i.MachineStatus != "skip" && i.MachineStatus != "not_measured");
            bool usesPowercfg = items.Any(i =>
                (i.ActionStep ?? "").IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (i.PlainEnglishSummary ?? "").IndexOf("powercfg", StringComparison.OrdinalIgnoreCase) >= 0);

            string displayStatus;
            string headline;
            if (anyActionNeeded) {
                displayStatus = "Action Needed";
                headline = "A quick check found something that needs your attention.";
            } else if (anyActionRec) {
                displayStatus = "Action Recommended (non-fatal)";
                headline = "Your PC is safe -- a quick optional setting change is recommended.";
            } else if (anyWarn) {
                displayStatus = "Needs Attention (non-fatal)";
                headline = "Everything is running safely, with one or two easy tips to improve it.";
            } else if (anyChecked) {
                displayStatus = "All Clear";
                headline = "Everything looks healthy and ready to use.";
            } else {
                displayStatus = "Not Checked";
                headline = "Health checks have not run yet.";
            }

            var textPool = new List<string> { displayStatus, headline };
            for (int i = 0; i < items.Count; i++) {
                textPool.Add(items[i].DisplayStatus);
                textPool.Add(items[i].PlainEnglishSummary);
                textPool.Add(items[i].ActionStep);
            }
            string adminHint = usesPowercfg ? PowerShellAdminPrefix + "." : "";
            if (adminHint.Length > 0) textPool.Add(adminHint);

            K7UserFacingTextHygieneResult hygiene = ValidateUserFacingTextHygiene(textPool);
            var tipParts = items
                .Where(i => i.MachineStatus == "warn" || i.MachineStatus == "fail" || i.MachineStatus == "critical")
                .Select(i => i.PlainEnglishSummary)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            string summary = tipParts.Length > 0 ? string.Join(" ", tipParts) : headline;

            return new K7Age10To80DoctorSummary {
                DisplayStatus = displayStatus,
                Headline = headline,
                Summary = summary,
                AdminHint = adminHint,
                Checks = items.ToArray(),
                HygienePassed = hygiene.Clean
            };
        }
    }
}
