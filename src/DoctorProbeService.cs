using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal interface IDoctorProbeService
    {
        DoctorReportV2 ParseDoctorJsonV2(string json);
        DoctorCheckV2[] EvaluateLocalChecks(DoctorProbeInputs inputs);
        Task<DoctorReportV2> RunDoctorProbeAsync(string b70Executable = "b70", TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    }

    internal sealed class DoctorCheckV2
    {
        internal string Id { get; set; }
        internal string Status { get; set; } // "pass" | "warn" | "fail" | "skip"
        internal string Summary { get; set; } = "";
        internal string Remediation { get; set; } = "";
        internal Dictionary<string, object> Details { get; set; } = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    internal sealed class DoctorGpuSummary
    {
        internal int Index { get; set; }
        internal string PciSlot { get; set; } = "";
        internal string Vendor { get; set; } = "";
        internal string Device { get; set; } = "";
        internal string Name { get; set; } = "";
        internal bool IsB70 { get; set; }
        internal bool IsSupportedArc { get; set; }
        internal double VramGiB { get; set; }
        internal string GpuProfile { get; set; } = "";
        internal string XeArch { get; set; } = "";
        internal string Chip { get; set; } = "";
        internal bool SharedMemory { get; set; }
        internal bool? Busy { get; set; }
        internal string BusyStatus => !Busy.HasValue ? "unknown" : (Busy.Value ? "busy" : "free");
        internal int? XeCoreCount { get; set; }
        internal string SubsystemId { get; set; }
        internal int? MaxBoostMhz { get; set; }
        internal int? PowerLimitDefaultW { get; set; }
        internal int? SustainedClockMhz { get; set; }
    }

    internal sealed class DoctorDllInfo
    {
        internal string Path { get; set; } = "";
        internal bool Exists { get; set; }
        internal string Version { get; set; }
        internal string Sha256 { get; set; }
        internal string[] Exports { get; set; }
    }

    internal sealed class DoctorDriverInfo
    {
        internal string Subkey { get; set; } = "";
        internal string MatchingDeviceId { get; set; } = "";
        internal string Desc { get; set; } = "";
        internal string Version { get; set; }
        internal string Date { get; set; }
        internal bool Broken { get; set; }
    }

    internal sealed class DoctorOpenClPalEntry
    {
        internal string Platform { get; set; } = "";
        internal string Vendor { get; set; } = "";
        internal string DriverVersion { get; set; } = "";
        internal string Device { get; set; } = "";
        internal string Os { get; set; } = "";
        internal bool Pal { get; set; }
        internal int? SubgroupSize { get; set; }
        internal double? ObservedSum { get; set; }
        internal double? ExpectedSum { get; set; }
    }

    internal sealed class BattlemageSkuIdentity
    {
        internal string SkuKey { get; set; } = "unknown";
        internal string Name { get; set; } = "Unknown GPU";
        internal string VendorId { get; set; }
        internal string DeviceId { get; set; }
        internal string SubsystemId { get; set; }
        internal int? XeCoreCount { get; set; }
        internal bool PciIdVerified { get; set; }
        internal string[] DisambiguatedBy { get; set; } = Array.Empty<string>();
        internal string EstimateSource { get; set; } = "heuristic"; // "measured" | "heuristic"
        internal string[] FindingCodes { get; set; } = Array.Empty<string>();

        internal Dictionary<string, object> ToDetailsDictionary()
        {
            return new Dictionary<string, object>(StringComparer.Ordinal) {
                ["sku_key"] = SkuKey,
                ["name"] = Name,
                ["vendor_id"] = VendorId,
                ["device_id"] = DeviceId,
                ["subsystem_id"] = SubsystemId,
                ["xe_core_count"] = XeCoreCount,
                ["pci_id_verified"] = PciIdVerified,
                ["disambiguated_by"] = DisambiguatedBy ?? Array.Empty<string>(),
                ["estimate_source"] = EstimateSource,
                ["finding_codes"] = FindingCodes ?? Array.Empty<string>()
            };
        }
    }

    internal sealed class DoctorProbeInputs
    {
        internal IDictionary<string, string> Environ { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal bool IsWindows { get; set; } = true;
        internal bool HasNeoProbe { get; set; }
        internal string NeoVersion { get; set; }
        internal bool HasDriverProbe { get; set; }
        internal DoctorDriverInfo[] Drivers { get; set; } = Array.Empty<DoctorDriverInfo>();
        internal Dictionary<string, DoctorDllInfo> DriverBinaries { get; set; } = new Dictionary<string, DoctorDllInfo>(StringComparer.OrdinalIgnoreCase);
        internal bool HasZeLoaderProbe { get; set; }
        internal DoctorDllInfo ZeLoaderSystem32 { get; set; }
        internal DoctorDllInfo ZeLoaderBundled { get; set; }
        internal string[] OpenVinoZeLoaderPaths { get; set; }
        internal DoctorGpuSummary[] Gpus { get; set; } = Array.Empty<DoctorGpuSummary>();
        internal bool HasWheaProbe { get; set; }
        internal bool WheaSkipped { get; set; }
        internal string WheaReason { get; set; }
        internal int? Whea17Count { get; set; }
        internal int? Whea17Recent1hCount { get; set; }
        internal int? Whea17CappedAt { get; set; }
        internal bool HasAspmProbe { get; set; }
        internal bool AspmSkipped { get; set; }
        internal string AspmReason { get; set; }
        internal int? AspmAcIndex { get; set; }
        internal bool NeoCacheDirExists { get; set; }
        internal bool NeoCacheDirIsDirectory { get; set; }
        internal bool NeoCacheDirWritable { get; set; }
        internal double? NeoCacheDirFreeGiB { get; set; }
        internal bool NeoCacheDirParentExists { get; set; }
        internal bool NeoCacheDirParentWritable { get; set; }
        internal bool HasCommitProbe { get; set; }
        internal int? CommitLimitMb { get; set; }
        internal int? CommitAvailMb { get; set; }
        internal int? PhysTotalMb { get; set; }
        internal bool HasPagefileProbe { get; set; }
        internal long? PagefileBytes { get; set; }
        internal bool? PagefileSystemManaged { get; set; }
        internal double? VramMb { get; set; }
        internal double VmmReservedVaMb { get; set; }
        internal double HpcBudgetMb { get; set; } = DoctorProbeService.DefaultHpcBudgetMb;
        internal bool HasOpenClPalProbe { get; set; }
        internal bool OpenClPalSkipped { get; set; }
        internal string OpenClPalReason { get; set; }
        internal DoctorOpenClPalEntry[] OpenClPalEntries { get; set; } = Array.Empty<DoctorOpenClPalEntry>();
    }

    internal sealed class DoctorFindingsSummary
    {
        internal DoctorCheckV2 NeoRuntime { get; set; }
        internal DoctorCheckV2 Win11B70Driver { get; set; }
        internal DoctorCheckV2 ZeLoaderConflict { get; set; }
        internal DoctorCheckV2 L0V2Env { get; set; }
        internal DoctorCheckV2 Issue138123 { get; set; }
        internal DoctorCheckV2 Whea17 { get; set; }
        internal DoctorCheckV2 Win11PcieAspmAc { get; set; }
        internal DoctorCheckV2 NeoCacheDir { get; set; }
        internal DoctorCheckV2 Win11WddmCommitBudget { get; set; }
        internal DoctorCheckV2 AmdOpenClPalSubgroupCanary { get; set; }
        internal DoctorCheckV2 B65SuperDisambiguation { get; set; }

        internal int PassCount { get; set; }
        internal int WarnCount { get; set; }
        internal int FailCount { get; set; }
        internal int SkipCount { get; set; }
        internal bool HasFailures => FailCount > 0;
        internal bool HasWarnings => WarnCount > 0;
    }

    internal sealed class DoctorReportV2
    {
        internal int SchemaVersion { get; set; }
        internal string Os { get; set; } = "";
        internal string GlibcVersion { get; set; } = "";
        internal bool GlibcOk { get; set; }
        internal DoctorGpuSummary[] Gpus { get; set; } = Array.Empty<DoctorGpuSummary>();
        internal int B70Count { get; set; }
        internal int[] FreeB70Cards { get; set; } = Array.Empty<int>();
        internal int SupportedArcCount { get; set; }
        internal int[] FreeSupportedArcCards { get; set; } = Array.Empty<int>();
        internal string NeoVersion { get; set; }
        internal string ZeLoaderPath { get; set; }
        internal string ZeIntelGpuPath { get; set; }
        internal double RamTotalGiB { get; set; }
        internal double RamAvailGiB { get; set; }
        internal double SwapTotalGiB { get; set; }
        internal double SwapFreeGiB { get; set; }
        internal double DiskFreeGiB { get; set; }
        internal string[] Warnings { get; set; } = Array.Empty<string>();
        internal string[] Fixes { get; set; } = Array.Empty<string>();
        internal DoctorCheckV2[] ChecksV2 { get; set; } = Array.Empty<DoctorCheckV2>();

        internal DoctorCheckV2 GetCheck(string id) =>
            ChecksV2 == null ? null : ChecksV2.FirstOrDefault(c => c != null && string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

        internal DoctorFindingsSummary ClassifyKeyFindings()
        {
            var checks = ChecksV2 ?? Array.Empty<DoctorCheckV2>();
            return new DoctorFindingsSummary {
                NeoRuntime = GetCheck("neo_runtime_version"),
                Win11B70Driver = GetCheck("win11_b70_driver"),
                ZeLoaderConflict = GetCheck("ze_loader_conflict"),
                L0V2Env = GetCheck("l0_v2_env"),
                Issue138123 = GetCheck("issue_138123_2xbmg_igpu"),
                Whea17 = GetCheck("whea_17_cold_ramp"),
                Win11PcieAspmAc = GetCheck("win11_pcie_aspm_ac"),
                NeoCacheDir = GetCheck("neo_cache_dir"),
                Win11WddmCommitBudget = GetCheck("win11_wddm_commit_budget"),
                AmdOpenClPalSubgroupCanary = GetCheck("amd_opencl_pal_subgroup_canary"),
                B65SuperDisambiguation = GetCheck("b65_super_disambiguation"),
                PassCount = checks.Count(c => string.Equals(c.Status, "pass", StringComparison.OrdinalIgnoreCase)),
                WarnCount = checks.Count(c => string.Equals(c.Status, "warn", StringComparison.OrdinalIgnoreCase)),
                FailCount = checks.Count(c => string.Equals(c.Status, "fail", StringComparison.OrdinalIgnoreCase)),
                SkipCount = checks.Count(c => string.Equals(c.Status, "skip", StringComparison.OrdinalIgnoreCase))
            };
        }
    }

    internal sealed class DoctorProcessResult
    {
        internal int ExitCode { get; set; }
        internal string StdOut { get; set; } = "";
        internal string StdErr { get; set; } = "";
        internal bool TimedOut { get; set; }
        internal string Error { get; set; }
    }

    // Parser, pure-C# evaluator, passive PE export inspector, and optional bounded process runner
    // for `b70 doctor --json` schema version 2 (mirrors b70-optimization-lab/cli/b70_cli/doctor.py).
    internal sealed class DoctorProbeService : IDoctorProbeService
    {
        internal const int SchemaVersion = 2;
        internal const double DefaultHpcBudgetMb = 1024.0;
        internal const string DellT2CommitFormula = "ceil(1.011*(vram+vmm_reserved_va)+hpc_budget+1000)";
        internal const string AmdOpenClPalBugDriver = "3661.0";
        internal const int AmdOpenClPalCanarySubgroupSize = 32;
        internal const int AmdOpenClPalCanaryExpectedSum = 528;
        internal const int AmdOpenClPalCanaryBrokenSum = 136;

        internal static readonly int[] MinLinuxNeoVersion = { 26, 44 };
        internal static readonly string[] Win11B70KnownGoodDrivers = {
            "32.0.101.8629",
            "32.0.101.8976",
            "32.0.101.9261"
        };
        internal static readonly int[] Win11B70MinDriverTuple = { 32, 0, 101, 8629 };
        internal static readonly int[] Win11ZeLoaderExpectedMin = { 1, 2, 3 };
        internal static readonly int[] ZeLoaderStaleMaxMajorMinor = { 1, 32 };
        internal static readonly int[] ZeLoaderRecommendedMajorMinor = { 1, 37 }; // #481 Timing Checker & #544 DllMain fix
        internal static readonly HashSet<string> B65SuperCandidateDeviceIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0xe222", "0xe220", "0xe221" };
        internal const int B65SuperMinBoostMhz = 2650;
        internal const int B65SuperMinPowerLimitW = 230;
        internal const int B65SuperRackPowerWarnW = 250;
        internal const int B65SuperThrottleWarnMhz = 2450;
        // Intentionally empty until verified retail AIB subsystem dumps land.
        internal static readonly HashSet<string> B65SuperKnownSsids =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal static readonly string[] RequiredL0Exports = {
            "zeInit",
            "zeDriverGet",
            "zeDeviceGet",
            "zeContextCreate",
            "zeCommandQueueCreate",
            "zeMemAllocDevice"
        };

        internal const string AspmRemediation =
            "Run PowerShell as Administrator (right-click Start -> Terminal (Admin) / PowerShell (Admin)), then run: " +
            "powercfg /setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0; powercfg /setactive SCHEME_CURRENT";
        const string AmdPalRemediation =
            "(a) Avoid cl_khr_subgroups (sub_group_reduce_add(1..32) returns 136 instead of 528) " +
            "and use pure OpenCL 1.2 wave32 LDS reduction; " +
            "(b) reuse/loan a single cl_command_queue per context to avoid the 10.5x 2-queue PAL cliff; " +
            "(c) use lazy-grow scratch to avoid the ~64.8 MiB PAL fast-pool cliff under high VRAM pressure.";

        static readonly HashSet<string> ValidStatuses =
            new HashSet<string>(StringComparer.Ordinal) { "pass", "warn", "fail", "skip" };

        static readonly HashSet<string> BmgKeys =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "b70", "b60", "b50", "b580", "b570" };

        static readonly Regex VerPrefixRegex = new Regex(
            @"^(?:[0-9]+:)?v?([0-9]+(?:\.[0-9]+){0,5})",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex VerSearchRegex = new Regex(
            @"([0-9]+\.[0-9]+(?:\.[0-9]+){0,4})",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex AspmAcRegex = new Regex(
            @"Current\s+AC\s+Power\s+Setting\s+Index\s*:\s*(0x[0-9a-fA-F]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex IgpuNameRegex = new Regex(
            @"\b(?:uhd|iris|integrated|lunar *lake|arrow *lake|meteor *lake|raptor *lake|alder *lake|xe-lpg)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex AmdWordRegex = new Regex(
            @"\bamd\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly HashSet<string> TruthyEnvValues =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1", "true", "yes", "on" };

        static readonly Regex Hex16Regex = new Regex(
            @"^[0-9a-f]{1,4}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly HashSet<string> B65SuperWarnCodes = new HashSet<string>(StringComparer.Ordinal) {
            "UNKNOWN_G31_SKU",
            "XE_CORE_COUNT_UNAVAILABLE",
            "UNKNOWN_G31_CANDIDATE_ID",
            "B65_SUPER_TBP_THERMAL_CHECK",
            "B65_SUPER_CLOCK_THROTTLE"
        };

        readonly Func<string, string, TimeSpan, CancellationToken, Task<DoctorProcessResult>> processRunner;

        internal DoctorProbeService(Func<string, string, TimeSpan, CancellationToken, Task<DoctorProcessResult>> processRunner = null)
        {
            this.processRunner = processRunner ?? DefaultRunProcessAsync;
        }

        internal static int[] ParseVersionTuple(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            Match m = VerPrefixRegex.Match(s);
            if (!m.Success) {
                m = VerSearchRegex.Match(s);
                if (!m.Success) return null;
            }
            string[] parts = m.Groups[1].Value.Split('.');
            var result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out result[i]))
                    return null;
            }
            return result;
        }

        static int CompareVersionPrefix(int[] left, int[] right, int count)
        {
            for (int i = 0; i < count; i++) {
                int lv = i < left.Length ? left[i] : 0;
                int rv = i < right.Length ? right[i] : 0;
                if (lv != rv) return lv.CompareTo(rv);
            }
            return 0;
        }

        internal static int? ParseAspmAcPowerCfgOutput(string stdout)
        {
            if (string.IsNullOrEmpty(stdout)) return null;
            Match m = AspmAcRegex.Match(stdout);
            if (!m.Success) return null;
            string hex = m.Groups[1].Value;
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                hex = hex.Substring(2);
            if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int idx))
                return idx;
            return null;
        }

        // Pure managed passive PE32/PE32+ export-name table parser (never calls LoadLibrary).
        internal static string[] ParsePeExports(byte[] data)
        {
            if (data == null || data.Length < 0x40 || data[0] != (byte)'M' || data[1] != (byte)'Z')
                return null;
            uint peOff = BitConverter.ToUInt32(data, 0x3C);
            if (peOff > (uint)data.Length - 24 ||
                data[peOff] != (byte)'P' || data[peOff + 1] != (byte)'E' ||
                data[peOff + 2] != 0 || data[peOff + 3] != 0) {
                return null;
            }
            int numSections = BitConverter.ToUInt16(data, (int)peOff + 6);
            int optSize = BitConverter.ToUInt16(data, (int)peOff + 20);
            int optOff = (int)peOff + 24;
            if (optSize < 96 || optOff + optSize > data.Length)
                return null;
            ushort magic = BitConverter.ToUInt16(data, optOff);
            int ddOff;
            if (magic == 0x10B) ddOff = optOff + 96;       // PE32
            else if (magic == 0x20B) ddOff = optOff + 112; // PE32+
            else return null;
            if (ddOff + 8 > optOff + optSize) return null;

            uint expRva = BitConverter.ToUInt32(data, ddOff);
            uint expSize = BitConverter.ToUInt32(data, ddOff + 4);
            if (expRva == 0 || expSize == 0) return Array.Empty<string>();

            int secOff = optOff + optSize;
            var vaddrs = new uint[numSections];
            var spans = new uint[numSections];
            var rptrs = new uint[numSections];
            var rsizes = new uint[numSections];
            for (int i = 0; i < numSections; i++) {
                int off = secOff + i * 40;
                if (off + 40 > data.Length) return null;
                uint vsize = BitConverter.ToUInt32(data, off + 8);
                uint vaddr = BitConverter.ToUInt32(data, off + 12);
                uint rsize = BitConverter.ToUInt32(data, off + 16);
                uint rptr = BitConverter.ToUInt32(data, off + 20);
                vaddrs[i] = vaddr;
                spans[i] = Math.Max(vsize, rsize);
                rptrs[i] = rptr;
                rsizes[i] = rsize;
            }

            int RvaToOff(uint rva)
            {
                for (int i = 0; i < numSections; i++) {
                    if (rva >= vaddrs[i] && rva - vaddrs[i] < spans[i]) {
                        uint delta = rva - vaddrs[i];
                        if (delta < rsizes[i] && rptrs[i] + delta < (uint)data.Length)
                            return (int)(rptrs[i] + delta);
                    }
                }
                return -1;
            }

            int expOff = RvaToOff(expRva);
            if (expOff < 0 || expOff + 40 > data.Length) return null;
            uint numNames = BitConverter.ToUInt32(data, expOff + 24);
            uint namesRva = BitConverter.ToUInt32(data, expOff + 32);
            int namesOff = RvaToOff(namesRva);
            if (namesOff < 0 || numNames > 65536 || namesOff + (long)numNames * 4 > data.Length)
                return null;

            var exports = new List<string>((int)numNames);
            for (uint i = 0; i < numNames; i++) {
                uint nameRva = BitConverter.ToUInt32(data, namesOff + (int)(i * 4));
                int noff = RvaToOff(nameRva);
                if (noff < 0 || noff >= data.Length) continue;
                int limit = Math.Min(data.Length, noff + 256);
                int end = Array.IndexOf(data, (byte)0, noff, limit - noff);
                if (end > noff)
                    exports.Add(Encoding.ASCII.GetString(data, noff, end - noff));
            }
            return exports.ToArray();
        }

        public DoctorReportV2 ParseDoctorJsonV2(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("Empty b70 doctor JSON output.");
            if (FitCheckerService.HasInvalidBareJsonToken(json))
                throw new InvalidDataException("Invalid JSON token (NaN/Infinity/unquoted identifier) in b70 doctor output.");

            var root = Json.Map(Json.Read(json));
            object rawSchema = Json.Get(root, "schema_version");
            int schemaVer;
            if (rawSchema is int si) schemaVer = si;
            else if (rawSchema is long sl && sl >= int.MinValue && sl <= int.MaxValue) schemaVer = (int)sl;
            else throw new InvalidDataException("b70 doctor JSON missing integer 'schema_version'.");

            if (schemaVer != SchemaVersion)
                throw new InvalidDataException("Unsupported b70 doctor schema_version " + schemaVer + " (expected 2).");

            var rawChecks = Json.Get(root, "checks_v2") as object[];
            if (rawChecks == null)
                throw new InvalidDataException("b70 doctor v2 JSON missing 'checks_v2' array.");

            var checks = new List<DoctorCheckV2>(rawChecks.Length);
            foreach (object item in rawChecks) {
                var map = Json.Map(item);
                string id = Json.Str(map, "id");
                string status = Json.Str(map, "status");
                if (string.IsNullOrWhiteSpace(id))
                    throw new InvalidDataException("Doctor v2 check entry missing non-empty 'id'.");
                if (string.IsNullOrWhiteSpace(status) || !ValidStatuses.Contains(status))
                    throw new InvalidDataException("Doctor v2 check '" + id + "' has invalid status '" + (status ?? "") + "'.");
                var detailsObj = Json.Get(map, "details") as IDictionary<string, object>;
                var details = detailsObj != null
                    ? new Dictionary<string, object>(detailsObj, StringComparer.Ordinal)
                    : new Dictionary<string, object>(StringComparer.Ordinal);
                checks.Add(new DoctorCheckV2 {
                    Id = id,
                    Status = status,
                    Summary = Json.Str(map, "summary") ?? "",
                    Remediation = Json.Str(map, "remediation") ?? "",
                    Details = details
                });
            }

            var rawGpus = Json.Get(root, "gpus") as object[];
            var gpus = new List<DoctorGpuSummary>();
            if (rawGpus != null) {
                foreach (object gObj in rawGpus) {
                    var gm = gObj as IDictionary<string, object>;
                    if (gm == null) continue;
                    gpus.Add(new DoctorGpuSummary {
                        Index = ReadIntOrDefault(gm, "index", 0),
                        PciSlot = Json.Str(gm, "pci_slot") ?? "",
                        Vendor = Json.Str(gm, "vendor") ?? "",
                        Device = Json.Str(gm, "device") ?? "",
                        Name = Json.Str(gm, "name") ?? "",
                        IsB70 = Equals(Json.Get(gm, "is_b70"), true),
                        IsSupportedArc = Equals(Json.Get(gm, "is_supported_arc"), true),
                        VramGiB = ReadDoubleOrDefault(gm, "vram_gib", 0.0),
                        GpuProfile = Json.Str(gm, "gpu_profile") ?? "",
                        XeArch = Json.Str(gm, "xe_arch") ?? "",
                        Chip = Json.Str(gm, "chip") ?? "",
                        SharedMemory = Equals(Json.Get(gm, "shared_memory"), true),
                        Busy = Json.Get(gm, "busy") is bool gpuBusy ? (bool?)gpuBusy : null,
                        XeCoreCount = ReadNullableInt(gm, "xe_core_count") ?? ReadNullableInt(gm, "xe_cores"),
                        SubsystemId = Json.Str(gm, "subsystem_id"),
                        MaxBoostMhz = ReadNullableInt(gm, "max_boost_mhz"),
                        PowerLimitDefaultW = ReadNullableInt(gm, "power_limit_default_w"),
                        SustainedClockMhz = ReadNullableInt(gm, "sustained_clock_mhz")
                    });
                }
            }

            var glibc = Json.Get(root, "glibc");
            var l0 = Json.Get(root, "level_zero");
            var ram = Json.Get(root, "ram_gib");
            var swap = Json.Get(root, "swap_gib");

            return new DoctorReportV2 {
                SchemaVersion = schemaVer,
                Os = Json.Str(root, "os") ?? "",
                GlibcVersion = Json.Str(glibc, "version") ?? "",
                GlibcOk = Equals(Json.Get(glibc, "ok"), true),
                Gpus = gpus.ToArray(),
                B70Count = ReadIntOrDefault(root, "b70_count", 0),
                FreeB70Cards = ReadIntArray(root, "free_b70_cards"),
                SupportedArcCount = ReadIntOrDefault(root, "supported_arc_count", 0),
                FreeSupportedArcCards = ReadIntArray(root, "free_supported_arc_cards"),
                NeoVersion = Json.Str(l0, "neo_version"),
                ZeLoaderPath = Json.Str(l0, "loader"),
                ZeIntelGpuPath = Json.Str(l0, "intel_gpu"),
                RamTotalGiB = ReadDoubleOrDefault(ram, "total", 0.0),
                RamAvailGiB = ReadDoubleOrDefault(ram, "available", 0.0),
                SwapTotalGiB = ReadDoubleOrDefault(swap, "total", 0.0),
                SwapFreeGiB = ReadDoubleOrDefault(swap, "free", 0.0),
                DiskFreeGiB = ReadDoubleOrDefault(root, "disk_free_gib", 0.0),
                Warnings = ReadStringArray(root, "warnings"),
                Fixes = ReadStringArray(root, "fixes"),
                ChecksV2 = checks.ToArray()
            };
        }

        static int ReadIntOrDefault(object obj, string key, int fallback)
        {
            object v = Json.Get(obj, key);
            if (v is int i) return i;
            if (v is long l && l >= int.MinValue && l <= int.MaxValue) return (int)l;
            return fallback;
        }

        static int? ReadNullableInt(object obj, string key)
        {
            object v = Json.Get(obj, key);
            if (v is int i) return i;
            if (v is long l && l >= int.MinValue && l <= int.MaxValue) return (int)l;
            return null;
        }

        static double ReadDoubleOrDefault(object obj, string key, double fallback)
        {
            object v = Json.Get(obj, key);
            if (v is int i) return i;
            if (v is long l) return l;
            if (v is double d && !double.IsNaN(d) && !double.IsInfinity(d)) return d;
            if (v is decimal dec) return (double)dec;
            return fallback;
        }

        static int[] ReadIntArray(object obj, string key)
        {
            var raw = Json.Get(obj, key) as object[];
            if (raw == null) return Array.Empty<int>();
            var list = new List<int>(raw.Length);
            foreach (object x in raw) {
                if (x is int i) list.Add(i);
                else if (x is long l && l >= int.MinValue && l <= int.MaxValue) list.Add((int)l);
            }
            return list.ToArray();
        }

        static string[] ReadStringArray(object obj, string key)
        {
            var raw = Json.Get(obj, key) as object[];
            if (raw == null) return Array.Empty<string>();
            return raw.OfType<string>().ToArray();
        }

        static DoctorCheckV2 MakeCheck(string id, string status, string summary, string remediation = "", Dictionary<string, object> details = null)
        {
            return new DoctorCheckV2 {
                Id = id,
                Status = status,
                Summary = summary ?? "",
                Remediation = remediation ?? "",
                Details = details ?? new Dictionary<string, object>(StringComparer.Ordinal)
            };
        }

        static string GetEnv(IDictionary<string, string> env, string key)
        {
            if (env == null) return null;
            return env.TryGetValue(key, out string v) ? v : null;
        }

        public DoctorCheckV2[] EvaluateLocalChecks(DoctorProbeInputs inputs)
        {
            if (inputs == null) throw new ArgumentNullException(nameof(inputs));
            var env = inputs.Environ ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool win = inputs.IsWindows;
            return new[] {
                CheckNeoRuntime(inputs, win),
                CheckWin11B70Driver(inputs, win),
                CheckZeLoaderConflict(inputs, env, win),
                CheckL0V2Env(env, win),
                CheckIssue138123(inputs, env, win),
                CheckWhea17(inputs, win),
                CheckWin11PcieAspmAc(inputs, win),
                CheckNeoCacheDir(inputs, env),
                CheckWin11WddmCommitBudget(inputs, win),
                CheckOpenClPalCanary(inputs, win),
                CheckB65SuperDisambiguation(inputs)
            };
        }

        static DoctorCheckV2 CheckNeoRuntime(DoctorProbeInputs inputs, bool isWindows)
        {
            string reqStr = MinLinuxNeoVersion[0] + "." + MinLinuxNeoVersion[1];
            if (isWindows && !inputs.HasNeoProbe) {
                return MakeCheck("neo_runtime_version", "skip",
                    "Linux NEO compute runtime check skipped on Windows.", "",
                    new Dictionary<string, object> { ["platform"] = "windows", ["required_min"] = reqStr, ["detected"] = null });
            }
            string raw = inputs.NeoVersion;
            int[] parsed = ParseVersionTuple(raw);
            if (string.IsNullOrWhiteSpace(raw) || parsed == null || parsed.Length < 2) {
                return MakeCheck("neo_runtime_version", "warn",
                    "Intel NEO compute runtime version unknown (requires >= " + reqStr + ").",
                    "Install or upgrade libze-intel-gpu1 / intel-level-zero-gpu / intel-opencl-icd to >= " + reqStr + ".",
                    new Dictionary<string, object> { ["required_min"] = reqStr, ["detected"] = raw, ["parsed"] = parsed });
            }
            bool ok = CompareVersionPrefix(parsed, MinLinuxNeoVersion, 2) >= 0;
            if (ok) {
                return MakeCheck("neo_runtime_version", "pass",
                    "Intel NEO compute runtime " + raw + " meets >= " + reqStr + ".", "",
                    new Dictionary<string, object> { ["required_min"] = reqStr, ["detected"] = raw, ["parsed"] = parsed });
            }
            return MakeCheck("neo_runtime_version", "fail",
                "Intel NEO compute runtime " + raw + " is below required >= " + reqStr + ".",
                "Upgrade Intel NEO compute runtime (libze-intel-gpu1 / intel-opencl-icd) to >= " + reqStr + ".",
                new Dictionary<string, object> { ["required_min"] = reqStr, ["detected"] = raw, ["parsed"] = parsed });
        }

        static DoctorCheckV2 CheckWin11B70Driver(DoctorProbeInputs inputs, bool isWindows)
        {
            if (!isWindows && !inputs.HasDriverProbe) {
                return MakeCheck("win11_b70_driver", "skip",
                    "Windows 11 Arc Pro B70 driver allowlist check skipped on non-Windows OS.", "",
                    new Dictionary<string, object> { ["allowlist"] = Win11B70KnownGoodDrivers });
            }
            var drivers = inputs.Drivers ?? Array.Empty<DoctorDriverInfo>();
            var b70Drivers = drivers
                .Where(d => d != null && (
                    (d.MatchingDeviceId ?? "").IndexOf("e223", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (d.Desc ?? "").IndexOf("b70", StringComparison.OrdinalIgnoreCase) >= 0))
                .ToArray();
            var target = b70Drivers.Length > 0 ? b70Drivers : drivers.Where(d => d != null).ToArray();
            var versions = target.Select(d => (d.Version ?? "").Trim()).Where(v => v.Length > 0).ToArray();
            var details = new Dictionary<string, object> {
                ["allowlist"] = Win11B70KnownGoodDrivers,
                ["versions"] = versions,
                ["binaries"] = inputs.DriverBinaries ?? new Dictionary<string, DoctorDllInfo>()
            };
            if (versions.Length == 0) {
                string status = inputs.HasDriverProbe ? "warn" : "skip";
                return MakeCheck("win11_b70_driver", status,
                    "No Windows Intel Arc Pro B70 driver version could be read.",
                    status == "warn" ? "Install WHQL driver 32.0.101.9261 (or 32.0.101.8976 / 32.0.101.8629) for Intel Arc Pro B70." : "",
                    details);
            }

            var flagged = new SortedSet<string>(StringComparer.Ordinal);
            var unlisted = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var d in target) {
                string ver = (d.Version ?? "").Trim();
                if (d.Broken) {
                    flagged.Add(ver.Length > 0 ? ver : "unknown");
                    continue;
                }
                if (ver.Length == 0) continue;
                if (Win11B70KnownGoodDrivers.Contains(ver, StringComparer.Ordinal)) continue;
                int[] parsed = ParseVersionTuple(ver);
                if (parsed != null && parsed.Length >= 4 && CompareVersionPrefix(parsed, Win11B70MinDriverTuple, 4) < 0)
                    flagged.Add(ver);
                else
                    unlisted.Add(ver);
            }
            if (flagged.Count > 0) {
                return MakeCheck("win11_b70_driver", "fail",
                    "Unsupported/stale Win11 B70 driver version(s): " + string.Join(", ", flagged) + ".",
                    "Install known-good WHQL Intel Arc Pro B70 driver 32.0.101.9261 (also validated: 32.0.101.8976, 32.0.101.8629).",
                    details);
            }
            if (unlisted.Count > 0) {
                return MakeCheck("win11_b70_driver", "warn",
                    "Win11 B70 driver version(s) " + string.Join(", ", unlisted) + " not in known-good allowlist.",
                    "For validated stability, use WHQL driver 32.0.101.9261, 32.0.101.8976, or 32.0.101.8629.",
                    details);
            }
            return MakeCheck("win11_b70_driver", "pass",
                "Win11 B70 driver " + string.Join(", ", versions.Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal)) +
                " matches known-good WHQL allowlist.", "", details);
        }

        static string[] MissingExports(DoctorDllInfo info)
        {
            if (info == null || info.Exports == null) return Array.Empty<string>();
            var set = new HashSet<string>(info.Exports, StringComparer.Ordinal);
            return RequiredL0Exports.Where(req => !set.Contains(req)).ToArray();
        }

        static string NormalizePciHex16(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string cleaned = raw.Trim().ToLowerInvariant();
            if (cleaned.StartsWith("0x", StringComparison.Ordinal))
                cleaned = cleaned.Substring(2);
            if (cleaned.Length == 0 || !Hex16Regex.IsMatch(cleaned))
                return null;
            int val = int.Parse(cleaned, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return "0x" + val.ToString("x4", CultureInfo.InvariantCulture);
        }

        static string NormalizeSsid(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string[] parts = raw.Trim().ToLowerInvariant().Replace('-', ':').Split(':');
            if (parts.Length != 2) return null;
            string sv = NormalizePciHex16(parts[0]);
            string sd = NormalizePciHex16(parts[1]);
            if (sv == null || sd == null) return null;
            return sv.Substring(2) + ":" + sd.Substring(2);
        }

        // Disambiguate Intel Arc Pro B65 vs B65 Super without matching colliding IDs alone.
        // Mirrors b70-optimization-lab/cli/b70_cli/doctor.py:identify_battlemage_sku.
        internal static BattlemageSkuIdentity IdentifyBattlemageSku(
            string vendorId,
            string deviceId,
            int? xeCoreCount = null,
            string subsystemId = null,
            int? maxBoostMhz = null,
            int? powerLimitDefaultW = null,
            int? sustainedClockMhz = null,
            int cardCount = 1,
            IEnumerable<string> knownB65SuperSsids = null)
        {
            string normV = NormalizePciHex16(vendorId);
            string normD = NormalizePciHex16(deviceId);
            string normSsid = NormalizeSsid(subsystemId);
            var codes = new List<string>();
            if (!string.Equals(normV, "0x8086", StringComparison.Ordinal) || normD == null) {
                return new BattlemageSkuIdentity {
                    SkuKey = "unknown",
                    Name = "Unknown GPU",
                    VendorId = normV,
                    DeviceId = normD,
                    SubsystemId = normSsid,
                    PciIdVerified = false,
                    EstimateSource = "heuristic",
                    FindingCodes = new[] { "UNKNOWN_VENDOR_OR_DEVICE" }
                };
            }

            if (normD == "0xe223" || normD == "0xe211" || normD == "0xe212" || normD == "0xe20b" || normD == "0xe20c") {
                string skuKey, name, src;
                int expXe;
                switch (normD) {
                    case "0xe223": skuKey = "bmg_g31_b70"; name = "Intel Arc Pro B70"; expXe = 32; src = "measured"; break;
                    case "0xe211": skuKey = "bmg_g21_b60"; name = "Intel Arc Pro B60"; expXe = 20; src = "heuristic"; break;
                    case "0xe212": skuKey = "bmg_g21_b50"; name = "Intel Arc Pro B50"; expXe = 16; src = "heuristic"; break;
                    case "0xe20b": skuKey = "bmg_g21_b580"; name = "Intel Arc B580"; expXe = 20; src = "heuristic"; break;
                    default: skuKey = "bmg_g21_b570"; name = "Intel Arc B570"; expXe = 18; src = "heuristic"; break;
                }
                if (xeCoreCount.HasValue && xeCoreCount.Value != expXe)
                    codes.Add("XE_CORE_COUNT_MISMATCH");
                if (src == "heuristic")
                    codes.Add("SKU_NO_SILICON_RECEIPT");
                return new BattlemageSkuIdentity {
                    SkuKey = skuKey,
                    Name = name,
                    VendorId = normV,
                    DeviceId = normD,
                    SubsystemId = normSsid,
                    XeCoreCount = xeCoreCount ?? expXe,
                    PciIdVerified = true,
                    DisambiguatedBy = new[] { "device_id:" + normD },
                    EstimateSource = src,
                    FindingCodes = codes.ToArray()
                };
            }

            if (B65SuperCandidateDeviceIds.Contains(normD)) {
                HashSet<string> allowlist;
                if (knownB65SuperSsids == null) {
                    allowlist = B65SuperKnownSsids;
                } else {
                    allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string raw in knownB65SuperSsids) {
                        string ns = NormalizeSsid(raw);
                        if (ns != null) allowlist.Add(ns);
                    }
                }

                if (xeCoreCount.HasValue && xeCoreCount.Value != 20) {
                    return new BattlemageSkuIdentity {
                        SkuKey = "unknown_g31",
                        Name = "Unknown Intel BMG-G31 (" + normD + ", " + xeCoreCount.Value.ToString(CultureInfo.InvariantCulture) + " Xe)",
                        VendorId = normV,
                        DeviceId = normD,
                        SubsystemId = normSsid,
                        XeCoreCount = xeCoreCount.Value,
                        PciIdVerified = false,
                        EstimateSource = "heuristic",
                        FindingCodes = new[] { "UNKNOWN_G31_SKU" }
                    };
                }
                if (!xeCoreCount.HasValue) {
                    return new BattlemageSkuIdentity {
                        SkuKey = "bmg_g31_b65_unverified",
                        Name = "Intel Arc Pro B65 (unverified bin)",
                        VendorId = normV,
                        DeviceId = normD,
                        SubsystemId = normSsid,
                        XeCoreCount = null,
                        PciIdVerified = false,
                        EstimateSource = "heuristic",
                        FindingCodes = new[] { "XE_CORE_COUNT_UNAVAILABLE" }
                    };
                }

                var signals = new List<string>();
                bool ssidMatch = normSsid != null && allowlist.Contains(normSsid);
                if (ssidMatch) signals.Add("subsystem_id_allowlist");
                if (maxBoostMhz.HasValue && maxBoostMhz.Value >= B65SuperMinBoostMhz)
                    signals.Add("max_boost_mhz>=" + B65SuperMinBoostMhz.ToString(CultureInfo.InvariantCulture));
                if (powerLimitDefaultW.HasValue && powerLimitDefaultW.Value >= B65SuperMinPowerLimitW)
                    signals.Add("power_limit_default_w>=" + B65SuperMinPowerLimitW.ToString(CultureInfo.InvariantCulture));

                if (signals.Count > 0) {
                    codes.Add("B65_SUPER_PCI_ID_UNVERIFIED");
                    if (!ssidMatch) codes.Add("SKU_DISAMBIGUATED_BY_POWER_CLOCK");
                    if (normD == "0xe220" || normD == "0xe221") codes.Add("B65_SUPER_CANDIDATE_G31_ID");
                    if (cardCount >= 2 && powerLimitDefaultW.HasValue && powerLimitDefaultW.Value >= B65SuperRackPowerWarnW)
                        codes.Add("B65_SUPER_TBP_THERMAL_CHECK");
                    if (sustainedClockMhz.HasValue && sustainedClockMhz.Value < B65SuperThrottleWarnMhz)
                        codes.Add("B65_SUPER_CLOCK_THROTTLE");
                    codes.Add("SKU_NO_SILICON_RECEIPT");
                    return new BattlemageSkuIdentity {
                        SkuKey = "bmg_g31_b65_super",
                        Name = "Intel Arc Pro B65 Super",
                        VendorId = normV,
                        DeviceId = normD,
                        SubsystemId = normSsid,
                        XeCoreCount = 20,
                        PciIdVerified = false,
                        DisambiguatedBy = signals.ToArray(),
                        EstimateSource = "heuristic",
                        FindingCodes = codes.ToArray()
                    };
                }

                if (normD == "0xe222") {
                    return new BattlemageSkuIdentity {
                        SkuKey = "bmg_g31_b65",
                        Name = "Intel Arc Pro B65",
                        VendorId = normV,
                        DeviceId = normD,
                        SubsystemId = normSsid,
                        XeCoreCount = 20,
                        PciIdVerified = true,
                        DisambiguatedBy = new[] { "device_id:0xe222" },
                        EstimateSource = "heuristic",
                        FindingCodes = new[] { "SKU_NO_SILICON_RECEIPT" }
                    };
                }

                return new BattlemageSkuIdentity {
                    SkuKey = "bmg_g31_b65_unverified",
                    Name = "Intel Arc Pro B65 (unverified bin)",
                    VendorId = normV,
                    DeviceId = normD,
                    SubsystemId = normSsid,
                    XeCoreCount = 20,
                    PciIdVerified = false,
                    EstimateSource = "heuristic",
                    FindingCodes = new[] { "UNKNOWN_G31_CANDIDATE_ID", "SKU_NO_SILICON_RECEIPT" }
                };
            }

            return new BattlemageSkuIdentity {
                SkuKey = "unknown_intel",
                Name = "Unknown Intel GPU (" + normD + ")",
                VendorId = normV,
                DeviceId = normD,
                SubsystemId = normSsid,
                XeCoreCount = xeCoreCount,
                PciIdVerified = false,
                EstimateSource = "heuristic",
                FindingCodes = new[] { "UNKNOWN_INTEL_DEVICE_ID" }
            };
        }

        static bool IsOpenVinoPath(string pathStr)
        {
            return !string.IsNullOrEmpty(pathStr) &&
                   pathStr.IndexOf("openvino", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Read-only scan of PATH (Windows) or LD_LIBRARY_PATH (POSIX) for OpenVINO-bundled Level Zero loaders (#194267).
        internal static string[] DiscoverOpenVinoZeLoaders(IDictionary<string, string> env, bool isWindows)
        {
            if (env == null) return Array.Empty<string>();
            string rawVar = GetEnv(env, isWindows ? "PATH" : "LD_LIBRARY_PATH");
            if (string.IsNullOrWhiteSpace(rawVar)) return Array.Empty<string>();
            char sep = isWindows ? ';' : ':';
            var hits = new List<string>();
            var seen = new HashSet<string>(isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (string entry in rawVar.Split(sep)) {
                string cleaned = entry.Trim().Trim('"');
                if (cleaned.Length == 0 || !IsOpenVinoPath(cleaned)) continue;
                try {
                    if (!Directory.Exists(cleaned)) continue;
                    if (isWindows) {
                        string cand = Path.Combine(cleaned, "ze_loader.dll");
                        if (File.Exists(cand) && seen.Add(cand))
                            hits.Add(cand);
                    } else {
                        foreach (string p in Directory.GetFiles(cleaned).OrderBy(x => x, StringComparer.Ordinal)) {
                            string name = Path.GetFileName(p);
                            if ((name == "libze_loader.so" || name.StartsWith("libze_loader.so.", StringComparison.Ordinal)) && seen.Add(p))
                                hits.Add(p);
                        }
                    }
                } catch {
                    // Best-effort read-only PATH probe; ignore inaccessible entries.
                }
            }
            return hits.ToArray();
        }

        static DoctorCheckV2 CheckB65SuperDisambiguation(DoctorProbeInputs inputs)
        {
            var gpus = inputs.Gpus ?? Array.Empty<DoctorGpuSummary>();
            var candidates = new List<Tuple<DoctorGpuSummary, string>>();
            int b70Count = 0;
            foreach (var g in gpus) {
                if (g == null) continue;
                string vendor = NormalizePciHex16(g.Vendor);
                string device = NormalizePciHex16(g.Device);
                if (g.IsB70 || (vendor == "0x8086" && device == "0xe223"))
                    b70Count++;
                if (vendor == "0x8086" && device != null && B65SuperCandidateDeviceIds.Contains(device))
                    candidates.Add(Tuple.Create(g, device));
            }
            if (candidates.Count == 0) {
                return MakeCheck("b65_super_disambiguation", "pass",
                    "No colliding 0xE220/0xE221/0xE222 GPU detected (B65 Super PCI ID remains unverified).", "",
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["colliding_candidates"] = 0,
                        ["b70_count"] = b70Count,
                        ["b65_super_unverified"] = true
                    });
            }

            var results = new List<BattlemageSkuIdentity>(candidates.Count);
            bool hasWarn = false;
            foreach (var pair in candidates) {
                var g = pair.Item1;
                var ident = IdentifyBattlemageSku(
                    "0x8086",
                    pair.Item2,
                    xeCoreCount: g.XeCoreCount,
                    subsystemId: g.SubsystemId,
                    maxBoostMhz: g.MaxBoostMhz,
                    powerLimitDefaultW: g.PowerLimitDefaultW,
                    sustainedClockMhz: g.SustainedClockMhz,
                    cardCount: candidates.Count);
                results.Add(ident);
                if (ident.FindingCodes != null && ident.FindingCodes.Any(code => B65SuperWarnCodes.Contains(code)))
                    hasWarn = true;
            }
            string names = string.Join(", ", results.Select(r => r.Name + " (" + r.DeviceId + ")"));
            return MakeCheck("b65_super_disambiguation",
                hasWarn ? "warn" : "pass",
                "Disambiguated " + results.Count.ToString(CultureInfo.InvariantCulture) + " colliding BMG-G31 candidate(s): " + names + ".",
                hasWarn ? "Confirm exact retail PCI/subsystem ID and xe_core_count via lspci -d 8086: -nnvv / xpu-smi." : "",
                new Dictionary<string, object>(StringComparer.Ordinal) {
                    ["colliding_candidates"] = results.Count,
                    ["b70_count"] = b70Count,
                    ["b65_super_unverified"] = true,
                    ["candidates"] = results.Select(r => r.ToDetailsDictionary()).ToArray()
                });
        }

        static string[] CollectOpenVinoZeLoaderPaths(DoctorProbeInputs inputs, IDictionary<string, string> env, bool isWindows)
        {
            var merged = new List<string>();
            var seen = new HashSet<string>(isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            if (inputs.OpenVinoZeLoaderPaths != null) {
                foreach (string raw in inputs.OpenVinoZeLoaderPaths) {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string s = raw.Trim();
                    if (seen.Add(s)) merged.Add(s);
                }
            }
            foreach (string hit in DiscoverOpenVinoZeLoaders(env, isWindows)) {
                if (seen.Add(hit)) merged.Add(hit);
            }
            return merged.ToArray();
        }

        static DoctorCheckV2 CheckZeLoaderConflict(DoctorProbeInputs inputs, IDictionary<string, string> env, bool isWindows)
        {
            string minStr = string.Join(".", Win11ZeLoaderExpectedMin);
            string tracingRaw = GetEnv(env, "ZE_ENABLE_TRACING_LAYER");
            bool tracingEnabled = !string.IsNullOrWhiteSpace(tracingRaw) && TruthyEnvValues.Contains(tracingRaw.Trim());
            string[] openVinoPaths = CollectOpenVinoZeLoaderPaths(inputs, env, isWindows);

            if (!isWindows && !inputs.HasZeLoaderProbe) {
                if (openVinoPaths.Length > 0) {
                    return MakeCheck("ze_loader_conflict",
                        tracingEnabled ? "fail" : "warn",
                        "OpenVINO 2026.5 Level Zero loader collision detected (" + string.Join(", ", openVinoPaths) + "; bug #194267 with ze_tracing_layer).",
                        "Remove OpenVINO's libze_loader.so from LD_LIBRARY_PATH and pin Intel's bundled loader (>= 1.37.0).",
                        new Dictionary<string, object>(StringComparer.Ordinal) {
                            ["expected_system32_min"] = minStr,
                            ["openvino_conflict_194267"] = true,
                            ["tracing_layer_enabled"] = tracingEnabled,
                            ["openvino_paths"] = openVinoPaths
                        });
                }
                return MakeCheck("ze_loader_conflict", "skip",
                    "Win11 ze_loader.dll shadowing check skipped on non-Windows OS.", "",
                    new Dictionary<string, object>(StringComparer.Ordinal) {
                        ["expected_system32_min"] = minStr,
                        ["openvino_conflict_194267"] = false,
                        ["stale_lte_1_32"] = false,
                        ["below_recommended_1_37_0"] = false
                    });
            }

            var sys = inputs.ZeLoaderSystem32;
            var bundled = inputs.ZeLoaderBundled;
            var activeEntry = bundled ?? sys;
            int[] activeTup = activeEntry != null ? ParseVersionTuple(activeEntry.Version) : null;
            bool staleLte132 = activeTup != null && activeTup.Length >= 2 && CompareVersionPrefix(activeTup, ZeLoaderStaleMaxMajorMinor, 2) <= 0;
            bool belowRec137 = activeTup != null && activeTup.Length >= 2 && CompareVersionPrefix(activeTup, ZeLoaderRecommendedMajorMinor, 2) < 0;
            bool activeIsOpenVino = activeEntry != null && IsOpenVinoPath(activeEntry.Path);
            bool openVinoConflict = openVinoPaths.Length > 0 || activeIsOpenVino;

            var details = new Dictionary<string, object>(StringComparer.Ordinal) {
                ["expected_system32_min"] = minStr,
                ["required_exports"] = RequiredL0Exports,
                ["openvino_conflict_194267"] = openVinoConflict,
                ["tracing_layer_enabled"] = tracingEnabled,
                ["stale_lte_1_32"] = staleLte132,
                ["below_recommended_1_37_0"] = belowRec137
            };
            if (openVinoPaths.Length > 0)
                details["openvino_paths"] = openVinoPaths;

            if (sys == null && bundled == null) {
                if (openVinoConflict) {
                    return MakeCheck("ze_loader_conflict", "fail",
                        "Only OpenVINO-bundled ze_loader found (" + string.Join(", ", openVinoPaths) + "); #194267 crash risk with ze_tracing_layer.",
                        "Isolate OpenVINO's ze_loader from PATH/LD_LIBRARY_PATH and install Intel's loader (>= 1.37.0).",
                        details);
                }
                return MakeCheck("ze_loader_conflict", "warn",
                    "No ze_loader.dll found in System32 or engine bundle.",
                    "Install the Intel Arc Pro Windows driver package providing System32\\ze_loader.dll (>= v1.2.3).",
                    details);
            }

            if (openVinoConflict && (activeIsOpenVino || tracingEnabled)) {
                string ovDesc = openVinoPaths.Length > 0 ? string.Join(", ", openVinoPaths) : activeEntry.Path;
                return MakeCheck("ze_loader_conflict", "fail",
                    "OpenVINO 2026.5 Level Zero loader collision (" + ovDesc + "); #194267 crash with ze_tracing_layer.",
                    "Remove OpenVINO's bundled ze_loader from PATH/LD_LIBRARY_PATH and pin Intel's loader (>= 1.37.0).",
                    details);
            }

            string[] bundledMissing = MissingExports(bundled);
            string[] sysMissing = MissingExports(sys);
            int[] bTup = bundled != null ? ParseVersionTuple(bundled.Version) : null;
            int[] sTup = sys != null ? ParseVersionTuple(sys.Version) : null;

            if (bundled != null) {
                if (bundledMissing.Length > 0) {
                    details["missing_exports"] = bundledMissing;
                    return MakeCheck("ze_loader_conflict", "fail",
                        "Bundled ze_loader.dll shadows System32 and lacks L0 exports: " + string.Join(", ", bundledMissing) + ".",
                        "Remove or rename the bundled ze_loader.dll so the process loads System32\\ze_loader.dll (>= v1.2.3).",
                        details);
                }
                if (bTup != null && CompareVersionPrefix(bTup, Win11ZeLoaderExpectedMin, 3) < 0) {
                    return MakeCheck("ze_loader_conflict", "fail",
                        "Bundled ze_loader.dll (" + bundled.Version + ") shadows System32 (" + (sys?.Version ?? "unknown") + ") and is older than v" + minStr + ".",
                        "Remove the stale bundled ze_loader.dll so System32\\ze_loader.dll (>= v1.2.3) is loaded.",
                        details);
                }
                bool verMismatch = sys != null && !string.IsNullOrEmpty(bundled.Version) && !string.IsNullOrEmpty(sys.Version) &&
                                   bTup != null && sTup != null && !bTup.SequenceEqual(sTup);
                bool shaMismatch = sys != null && (string.IsNullOrEmpty(bundled.Version) || string.IsNullOrEmpty(sys.Version)) &&
                                   !string.IsNullOrEmpty(bundled.Sha256) && !string.IsNullOrEmpty(sys.Sha256) &&
                                   !string.Equals(bundled.Sha256, sys.Sha256, StringComparison.OrdinalIgnoreCase);
                if (verMismatch || shaMismatch) {
                    return MakeCheck("ze_loader_conflict", "warn",
                        "Bundled ze_loader.dll (" + (bundled.Version ?? "unknown") + ") mismatches System32\\ze_loader.dll (" + (sys.Version ?? "unknown") + ").",
                        "Prefer System32\\ze_loader.dll (v1.2.3+) or align the bundled loader version to prevent ABI shadowing.",
                        details);
                }
                if (openVinoConflict) {
                    return MakeCheck("ze_loader_conflict", "warn",
                        "OpenVINO Level Zero loader present alongside bundled loader (" + string.Join(", ", openVinoPaths) + "; bug #194267).",
                        "Remove OpenVINO's bundled ze_loader from PATH/LD_LIBRARY_PATH to prevent #194267 tracing collisions.",
                        details);
                }
                return MakeCheck("ze_loader_conflict", "pass",
                    "Bundled ze_loader.dll (" + (bundled.Version ?? "verified") + ") matches System32 with required L0 exports.", "", details);
            }

            if (sysMissing.Length > 0) {
                details["missing_exports"] = sysMissing;
                return MakeCheck("ze_loader_conflict", "fail",
                    "System32\\ze_loader.dll is missing required L0 exports: " + string.Join(", ", sysMissing) + ".",
                    "Reinstall Intel Arc Pro Windows driver package providing ze_loader.dll v1.2.3+.",
                    details);
            }
            if (sTup != null && CompareVersionPrefix(sTup, Win11ZeLoaderExpectedMin, 3) < 0) {
                return MakeCheck("ze_loader_conflict", "fail",
                    "System32\\ze_loader.dll (" + sys.Version + ") is older than expected v" + minStr + ".",
                    "Update the Intel Arc Pro Windows driver to obtain ze_loader.dll >= v1.2.3.",
                    details);
            }
            if (openVinoConflict) {
                return MakeCheck("ze_loader_conflict", "warn",
                    "OpenVINO Level Zero loader present alongside System32 (" + string.Join(", ", openVinoPaths) + "; bug #194267).",
                    "Remove OpenVINO's bundled ze_loader from PATH/LD_LIBRARY_PATH to prevent #194267 tracing collisions.",
                    details);
            }
            return MakeCheck("ze_loader_conflict", "pass",
                "System32\\ze_loader.dll (" + (sys.Version ?? "present") + ") active with no bundled shadowing.", "", details);
        }

        static DoctorCheckV2 CheckL0V2Env(IDictionary<string, string> env, bool isWindows)
        {
            string syclV2 = GetEnv(env, "SYCL_UR_USE_LEVEL_ZERO_V2");
            string l0V2 = GetEnv(env, "L0_V2");
            bool v2On = (syclV2 != null && TruthyEnvValues.Contains(syclV2.Trim())) ||
                        (l0V2 != null && TruthyEnvValues.Contains(l0V2.Trim()));
            var details = new Dictionary<string, object> {
                ["SYCL_UR_USE_LEVEL_ZERO_V2"] = syclV2,
                ["L0_V2"] = l0V2,
                ["platform"] = isWindows ? "windows" : "posix"
            };
            if (!isWindows) {
                if (syclV2 == null && l0V2 == null)
                    return MakeCheck("l0_v2_env", "skip", "SYCL_UR_USE_LEVEL_ZERO_V2 check applies primarily on Windows 11.", "", details);
                return MakeCheck("l0_v2_env", "pass",
                    "Level Zero v2 env set (SYCL_UR_USE_LEVEL_ZERO_V2='" + syclV2 + "', L0_V2='" + l0V2 + "').", "", details);
            }
            if (v2On) {
                return MakeCheck("l0_v2_env", "warn",
                    "Level Zero v2 adapter is enabled on Windows 11 (can cause instability).",
                    "Set SYCL_UR_USE_LEVEL_ZERO_V2=0 (PowerShell: $env:SYCL_UR_USE_LEVEL_ZERO_V2 = \"0\").",
                    details);
            }
            if (syclV2 != null && syclV2.Trim() == "0") {
                return MakeCheck("l0_v2_env", "pass",
                    "SYCL_UR_USE_LEVEL_ZERO_V2=0 is set (recommended stable Win11 setting).", "", details);
            }
            details["recommended"] = "SYCL_UR_USE_LEVEL_ZERO_V2=0";
            return MakeCheck("l0_v2_env", "pass",
                "Level Zero v2 adapter is not enabled (recommend explicitly setting SYCL_UR_USE_LEVEL_ZERO_V2=0 on Win11).", "", details);
        }

        static DoctorCheckV2 CheckIssue138123(DoctorProbeInputs inputs, IDictionary<string, string> env, bool isWindows)
        {
            var gpus = inputs.Gpus ?? Array.Empty<DoctorGpuSummary>();
            var bmg = new List<DoctorGpuSummary>();
            var igpus = new List<DoctorGpuSummary>();
            foreach (var g in gpus) {
                if (g == null) continue;
                string key = g.GpuProfile ?? "";
                string chip = (g.Chip ?? "").ToUpperInvariant();
                if (BmgKeys.Contains(key) || chip.StartsWith("BMG", StringComparison.Ordinal) || g.IsB70)
                    bmg.Add(g);
                else if (string.Equals(g.Vendor, "0x8086", StringComparison.OrdinalIgnoreCase) &&
                         (g.SharedMemory || IgpuNameRegex.IsMatch(g.Name ?? "")))
                    igpus.Add(g);
            }

            var activeVars = new List<string>();
            string sel = (GetEnv(env, "ONEAPI_DEVICE_SELECTOR") ?? "").Trim().ToLowerInvariant();
            if (sel.Length > 0 && sel != "*" && sel != "level_zero:*" && sel != "level_zero:gpu" && sel != "level_zero:gpu:*")
                activeVars.Add("ONEAPI_DEVICE_SELECTOR");
            string mask = (GetEnv(env, "ZE_AFFINITY_MASK") ?? "").Trim();
            if (mask.Length > 0 && mask != "*")
                activeVars.Add("ZE_AFFINITY_MASK");
            bool isolated = activeVars.Count > 0;

            var details = new Dictionary<string, object> {
                ["bmg_count"] = bmg.Count,
                ["bmg_indices"] = bmg.Select(g => g.Index).ToArray(),
                ["igpu_count"] = igpus.Count,
                ["igpu_indices"] = igpus.Select(g => g.Index).ToArray(),
                ["isolated"] = isolated,
                ["isolation_vars"] = activeVars.ToArray()
            };

            if (bmg.Count >= 2 && igpus.Count >= 1) {
                string bmgSel = string.Join(";", bmg.Select(g => "level_zero:" + g.Index));
                string bmgMask = string.Join(",", bmg.Select(g => g.Index.ToString(CultureInfo.InvariantCulture)));
                if (!isolated) {
                    string remediation = isWindows
                        ? "Isolate discrete Battlemage GPUs from the iGPU (Intel #138123): set ONEAPI_DEVICE_SELECTOR=\"" + bmgSel +
                          "\" or ZE_AFFINITY_MASK=\"" + bmgMask + "\" (verify ordinals with sycl-ls), or disable the iGPU in BIOS."
                        : "Isolate discrete Battlemage GPUs from the iGPU (Intel #138123): export ONEAPI_DEVICE_SELECTOR='" + bmgSel +
                          "' or export ZE_AFFINITY_MASK='" + bmgMask + "', or disable the iGPU in BIOS.";
                    return MakeCheck("issue_138123_2xbmg_igpu", "warn",
                        "Intel #138123 hazard: " + bmg.Count + "x BMG + " + igpus.Count + " active Intel iGPU without device isolation.",
                        remediation, details);
                }
                return MakeCheck("issue_138123_2xbmg_igpu", "pass",
                    "Intel #138123 topology (" + bmg.Count + "x BMG + " + igpus.Count + " iGPU) is isolated via " + string.Join(", ", activeVars) + ".",
                    "", details);
            }
            return MakeCheck("issue_138123_2xbmg_igpu", "pass",
                "No Intel #138123 2x BMG + iGPU topology hazard detected.", "", details);
        }

        static DoctorCheckV2 CheckWhea17(DoctorProbeInputs inputs, bool isWindows)
        {
            const string calmExplanation =
                "Windows logged correctable graphics-card bus retries -- your PC is safe, and turning off PCIe Link State Power Management usually fixes it.";
            if (!inputs.HasWheaProbe && !isWindows) {
                return MakeCheck("whea_17_cold_ramp", "skip",
                    "Graphics-card bus retry check skipped on non-Windows OS.", "",
                    new Dictionary<string, object> {
                        ["event_id"] = 17,
                        ["provider"] = "WHEA-Logger",
                        ["display_status"] = "Not Checked",
                        ["non_fatal"] = true
                    });
            }
            if (!inputs.HasWheaProbe || inputs.WheaSkipped) {
                return MakeCheck("whea_17_cold_ramp", "skip",
                    "Graphics-card bus retry check skipped (" + (string.IsNullOrWhiteSpace(inputs.WheaReason) ? "unavailable" : inputs.WheaReason) + ").", "",
                    new Dictionary<string, object> {
                        ["event_id"] = 17,
                        ["provider"] = "WHEA-Logger",
                        ["skipped"] = true,
                        ["display_status"] = "Not Checked",
                        ["non_fatal"] = true
                    });
            }
            int count = inputs.Whea17Count ?? 0;
            int? recent1h = inputs.Whea17Recent1hCount;
            bool activeBurst = recent1h.HasValue
                ? K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(recent1h.Value)
                : K7DoctorAspmAndCanaryService.IsWhea17ActiveBurst(count);
            string countLabel = count.ToString("N0", CultureInfo.InvariantCulture);
            var details = new Dictionary<string, object> {
                ["event_id"] = 17,
                ["provider"] = "WHEA-Logger",
                ["count"] = count,
                ["capped_at"] = inputs.Whea17CappedAt,
                ["active_burst"] = activeBurst,
                ["non_fatal"] = true
            };
            if (recent1h.HasValue)
                details["recent_1h_count"] = recent1h.Value;
            if (count == 0 && !activeBurst) {
                details["display_status"] = "All Clear";
                details["plain_english_summary"] = "Your graphics card connection looks healthy with no retry notices.";
                return MakeCheck("whea_17_cold_ramp", "pass",
                    "No recent graphics-card bus retry notices detected (WHEA Event ID 17: 0). Your PC looks healthy.", "", details);
            }
            if (count <= 3 && !activeBurst) {
                details["display_status"] = "Needs Attention (non-fatal)";
                details["plain_english_summary"] = calmExplanation;
                return MakeCheck("whea_17_cold_ramp", "warn",
                    "Needs Attention (non-fatal): Windows logged " + countLabel + " correctable graphics-card bus retry notice(s) (WHEA Event ID 17). Your PC is safe, and turning off PCIe Link State Power Management usually fixes it.",
                    "Turning off PCIe Link State Power Management usually fixes this. " + AspmRemediation,
                    details);
            }
            if (activeBurst) {
                details["display_status"] = "Action Recommended (non-fatal)";
                details["plain_english_summary"] = K7DoctorAspmAndCanaryService.Whea17ActiveBurstCalmExplanation;
                string burstClause = recent1h.HasValue
                    ? recent1h.Value.ToString("N0", CultureInfo.InvariantCulture) + " in the last hour; active burst of correctable graphics-card bus retries"
                    : "active burst of correctable graphics-card bus retries";
                return MakeCheck("whea_17_cold_ramp", "fail",
                    "Action Recommended (non-fatal): Windows logged " + countLabel + " auto-corrected graphics-card bus retries (" + burstClause + ", WHEA Event ID 17). Your PC is safe and did not crash, though heavy sustained GPU runs should be paused until fixed. Unlike uncorrectable/fatal hardware errors (Event ID 18/19/47), these were auto-corrected.",
                    "Turning off PCIe Link State Power Management usually fixes this. " + AspmRemediation + ". Check GPU seating and power cables before resuming heavy sustained GPU runs.",
                    details);
            }
            details["display_status"] = "Action Recommended (non-fatal)";
            details["plain_english_summary"] = calmExplanation;
            return MakeCheck("whea_17_cold_ramp", "fail",
                "Action Recommended (non-fatal): Windows logged " + countLabel + " correctable graphics-card bus retries (WHEA Event ID 17). Your PC is safe, and turning off PCIe Link State Power Management usually fixes it.",
                "Turning off PCIe Link State Power Management usually fixes this. " + AspmRemediation + ". If retries continue under steady load, check card seating and power cables.",
                details);
        }

        static string AspmModeName(int idx)
        {
            switch (idx) {
                case 0: return "Off";
                case 1: return "Moderate power savings";
                case 2: return "Maximum power savings";
                default: return "unknown (0x" + idx.ToString("x", CultureInfo.InvariantCulture) + ")";
            }
        }

        static DoctorCheckV2 CheckWin11PcieAspmAc(DoctorProbeInputs inputs, bool isWindows)
        {
            if (!inputs.HasAspmProbe && !isWindows) {
                return MakeCheck("win11_pcie_aspm_ac", "skip",
                    "Windows PCIe power-saving check skipped on non-Windows OS.", "",
                    new Dictionary<string, object> {
                        ["setting"] = "SUB_PCIEXPRESS ASPM",
                        ["display_status"] = "Not Checked",
                        ["non_fatal"] = true
                    });
            }
            if (!inputs.HasAspmProbe || inputs.AspmSkipped || !inputs.AspmAcIndex.HasValue) {
                return MakeCheck("win11_pcie_aspm_ac", "skip",
                    "Windows PCIe power-saving check skipped (" + (string.IsNullOrWhiteSpace(inputs.AspmReason) ? "unavailable" : inputs.AspmReason) + ").", "",
                    new Dictionary<string, object> {
                        ["setting"] = "SUB_PCIEXPRESS ASPM",
                        ["skipped"] = true,
                        ["display_status"] = "Not Checked",
                        ["non_fatal"] = true
                    });
            }
            int acIdx = inputs.AspmAcIndex.Value;
            string hex = "0x" + acIdx.ToString("x", CultureInfo.InvariantCulture);
            string mode = AspmModeName(acIdx);
            var details = new Dictionary<string, object> {
                ["setting"] = "SUB_PCIEXPRESS ASPM",
                ["ac_index"] = acIdx,
                ["ac_hex"] = hex,
                ["mode"] = mode,
                ["non_fatal"] = true
            };
            if (acIdx == 0) {
                details["display_status"] = "All Clear";
                details["plain_english_summary"] = "Windows PCIe Link State Power Management is Off for steady AI performance.";
                return MakeCheck("win11_pcie_aspm_ac", "pass",
                    "Windows PCIe power saving is Off (0x0) -- recommended for steady AI workloads.", "", details);
            }
            if (acIdx == 1 || acIdx == 2) {
                details["display_status"] = "Action Recommended (non-fatal)";
                details["plain_english_summary"] = "Turning off PCIe Link State Power Management usually prevents harmless graphics-card bus retry notices.";
                return MakeCheck("win11_pcie_aspm_ac", "warn",
                    "Action Recommended (non-fatal): Windows PCIe power saving is set to " + hex + " (" + mode + "). This power-saving setting can cause harmless correctable graphics-card bus retries when waking up; turning it Off usually fixes it.",
                    AspmRemediation, details);
            }
            details["display_status"] = "Action Recommended (non-fatal)";
            details["plain_english_summary"] = "Setting PCIe Link State Power Management to Off (0x0) is recommended to avoid correctable bus retry notices.";
            return MakeCheck("win11_pcie_aspm_ac", "warn",
                "Action Recommended (non-fatal): Windows PCIe power saving is set to " + hex + " (" + mode + "). Setting it to Off (0x0) usually avoids correctable graphics-card bus retries.",
                AspmRemediation, details);
        }

        static DoctorCheckV2 CheckNeoCacheDir(DoctorProbeInputs inputs, IDictionary<string, string> env)
        {
            string raw = GetEnv(env, "NEO_CACHE_DIR");
            if (string.IsNullOrWhiteSpace(raw)) {
                return MakeCheck("neo_cache_dir", "skip",
                    "NEO_CACHE_DIR is not set (Intel runtime uses default user cache directory).", "",
                    new Dictionary<string, object> { ["configured"] = false, ["path"] = null });
            }
            string path = raw.Trim();
            var details = new Dictionary<string, object> {
                ["configured"] = true,
                ["path"] = path,
                ["exists"] = inputs.NeoCacheDirExists,
                ["writable"] = inputs.NeoCacheDirWritable,
                ["free_gib"] = inputs.NeoCacheDirFreeGiB
            };
            if (inputs.NeoCacheDirExists) {
                if (!inputs.NeoCacheDirIsDirectory) {
                    return MakeCheck("neo_cache_dir", "fail",
                        "NEO_CACHE_DIR (" + path + ") exists but is not a directory.",
                        "Point NEO_CACHE_DIR to a writable directory on an NVMe volume.", details);
                }
                if (!inputs.NeoCacheDirWritable) {
                    return MakeCheck("neo_cache_dir", "fail",
                        "NEO_CACHE_DIR (" + path + ") is not writable.",
                        "Grant write permission to " + path + " or point NEO_CACHE_DIR to a writable directory.", details);
                }
                if (!inputs.NeoCacheDirFreeGiB.HasValue) {
                    return MakeCheck("neo_cache_dir", "warn",
                        "NEO_CACHE_DIR (" + path + ") is writable, but free space could not be queried.",
                        "Verify sufficient NVMe free space (>= 1 GiB) for compiled GPU kernel caches.", details);
                }
                double freeGiB = inputs.NeoCacheDirFreeGiB.Value;
                if (freeGiB < 0.25) {
                    return MakeCheck("neo_cache_dir", "fail",
                        "NEO_CACHE_DIR (" + path + ") is nearly full (" + freeGiB.ToString("0.00", CultureInfo.InvariantCulture) + " GiB free).",
                        "Free disk space or relocate NEO_CACHE_DIR to an NVMe drive with >= 2 GiB free.", details);
                }
                if (freeGiB < 1.0) {
                    return MakeCheck("neo_cache_dir", "warn",
                        "NEO_CACHE_DIR (" + path + ") has low free space (" + freeGiB.ToString("0.00", CultureInfo.InvariantCulture) + " GiB free).",
                        "Free disk space or relocate NEO_CACHE_DIR to keep >= 1 GiB free for kernel caches.", details);
                }
                return MakeCheck("neo_cache_dir", "pass",
                    "NEO_CACHE_DIR (" + path + ") exists, is writable, and has " + freeGiB.ToString("0.00", CultureInfo.InvariantCulture) + " GiB free.",
                    "", details);
            }
            if (!inputs.NeoCacheDirParentExists) {
                return MakeCheck("neo_cache_dir", "fail",
                    "NEO_CACHE_DIR (" + path + ") and its parent directory do not exist.",
                    "Create " + path + " on a writable NVMe volume.", details);
            }
            if (!inputs.NeoCacheDirParentWritable) {
                return MakeCheck("neo_cache_dir", "fail",
                    "NEO_CACHE_DIR (" + path + ") does not exist and parent directory is not writable.",
                    "Create " + path + " with write permissions or choose a writable NEO_CACHE_DIR.", details);
            }
            return MakeCheck("neo_cache_dir", "warn",
                "NEO_CACHE_DIR (" + path + ") does not exist yet (parent is writable).",
                "Create the directory ahead of launch so kernel cache writes succeed (" + path + ").", details);
        }

        internal static string ClassifyPagefileProbeState(bool hasPagefileProbe, long? pagefileBytes, bool? systemManaged)
        {
            if (!hasPagefileProbe) return "not_probed";
            if (systemManaged == true) return "system_managed";
            if (pagefileBytes.HasValue) {
                if (pagefileBytes.Value < 0L) return "unavailable";
                return pagefileBytes.Value == 0L ? "disabled_zero" : "measured";
            }
            return "unavailable";
        }

        static bool IsFiniteNonNegInRange(double value, double maxVal)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0.0 && value <= maxVal;
        }

        static int CeilClampNonNegToInt(double value)
        {
            if (value <= 0.0) return 0;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Ceiling(value);
        }

        static int RoundClampNonNegToInt(double value)
        {
            if (value <= 0.0) return 0;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value);
        }

        static DoctorCheckV2 CheckWin11WddmCommitBudget(DoctorProbeInputs inputs, bool isWindows)
        {
            const string calmTightMessage =
                "Windows memory is tight for big AI models -- close heavy browser tabs or pick a smaller model.";
            const string pagefileUnavailableMessage =
                "Windows pagefile size could not be read right now (probe unavailable), so no out-of-memory alarm was raised.";
            string pfProbeState = ClassifyPagefileProbeState(inputs.HasPagefileProbe, inputs.PagefileBytes, inputs.PagefileSystemManaged);
            bool pfExplicitNone = inputs.HasPagefileProbe && !inputs.PagefileBytes.HasValue && !inputs.PagefileSystemManaged.HasValue;
            bool pfDisabledZero = inputs.PagefileBytes.HasValue && inputs.PagefileBytes.Value == 0L;

            bool invalidNumericInput =
                (inputs.VramMb.HasValue && !IsFiniteNonNegInRange(inputs.VramMb.Value, FitCheckerService.MaxSafeMb)) ||
                !IsFiniteNonNegInRange(inputs.VmmReservedVaMb, FitCheckerService.MaxSafeMb) ||
                !IsFiniteNonNegInRange(inputs.HpcBudgetMb, FitCheckerService.MaxSafeMb);
            if (invalidNumericInput) {
                return MakeCheck("win11_wddm_commit_budget", "skip",
                    "Windows memory limit check skipped because an invalid memory value was supplied.", "",
                    new Dictionary<string, object> {
                        ["formula"] = DellT2CommitFormula,
                        ["severity_note"] = "invalid_memory_input",
                        ["display_status"] = "Not Checked",
                        ["plain_english_summary"] = "Windows memory check could not run with the provided numbers.",
                        ["non_fatal"] = true
                    });
            }

            double totalVramGiB = 0.0;
            foreach (var g in inputs.Gpus ?? Array.Empty<DoctorGpuSummary>()) {
                if (g == null || g.SharedMemory || !IsFiniteNonNegInRange(g.VramGiB, FitCheckerService.MaxSafeMb) || g.VramGiB <= 0.0) continue;
                totalVramGiB += g.VramGiB;
            }
            int effVramMb = inputs.VramMb.HasValue
                ? CeilClampNonNegToInt(inputs.VramMb.Value)
                : RoundClampNonNegToInt(totalVramGiB * 1024.0);

            if (!isWindows && !inputs.HasCommitProbe && !inputs.VramMb.HasValue) {
                int? reqPreview = effVramMb > 0
                    ? (int?)CeilClampNonNegToInt(ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(effVramMb, inputs.VmmReservedVaMb, inputs.HpcBudgetMb))
                    : null;
                return MakeCheck("win11_wddm_commit_budget", "skip",
                    "Windows memory commit check skipped on non-Windows OS.", "",
                    new Dictionary<string, object> {
                        ["formula"] = DellT2CommitFormula,
                        ["vram_mb"] = effVramMb,
                        ["required_commit_mb"] = reqPreview,
                        ["pagefile_bytes"] = inputs.PagefileBytes,
                        ["pagefile_system_managed"] = inputs.PagefileSystemManaged,
                        ["pagefile_probe_status"] = pfProbeState,
                        ["pagefile_probe_unavailable"] = pfExplicitNone,
                        ["pagefile_disabled"] = pfDisabledZero,
                        ["display_status"] = "Not Checked",
                        ["non_fatal"] = true
                    });
            }
            if (effVramMb <= 0) effVramMb = 32768;
            int requiredMb = CeilClampNonNegToInt(ArcaneOnboardingService.ComputeDellT2RequiredCommitMiB(effVramMb, inputs.VmmReservedVaMb, inputs.HpcBudgetMb));
            string reqGiB = (requiredMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
            var details = new Dictionary<string, object> {
                ["formula"] = DellT2CommitFormula,
                ["vram_mb"] = effVramMb,
                ["vmm_reserved_va_mb"] = CeilClampNonNegToInt(inputs.VmmReservedVaMb),
                ["hpc_budget_mb"] = CeilClampNonNegToInt(inputs.HpcBudgetMb),
                ["required_commit_mb"] = requiredMb,
                ["commit_limit_mb"] = inputs.CommitLimitMb,
                ["commit_avail_mb"] = inputs.CommitAvailMb,
                ["phys_total_mb"] = inputs.PhysTotalMb,
                ["pagefile_bytes"] = inputs.PagefileBytes,
                ["pagefile_system_managed"] = inputs.PagefileSystemManaged,
                ["pagefile_probe_status"] = pfProbeState,
                ["pagefile_probe_unavailable"] = pfExplicitNone,
                ["pagefile_disabled"] = pfDisabledZero,
                ["non_fatal"] = true
            };
            if (!inputs.HasCommitProbe || !inputs.CommitLimitMb.HasValue) {
                details["display_status"] = "Not Checked";
                if (pfExplicitNone) {
                    details["severity_note"] = "pagefile_probe_unavailable";
                    details["plain_english_summary"] = pagefileUnavailableMessage;
                    return MakeCheck("win11_wddm_commit_budget", "skip", pagefileUnavailableMessage, "", details);
                }
                return MakeCheck("win11_wddm_commit_budget", "skip",
                    "Windows memory limit could not be checked right now (estimated need: " + reqGiB + " GiB / " + requiredMb + " MiB for " + effVramMb + " MiB video memory).", "", details);
            }
            int limitMb = inputs.CommitLimitMb.Value;
            int? availMb = inputs.CommitAvailMb;
            string limitGiB = (limitMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
            if (limitMb < requiredMb) {
                long deficitL = Math.Max(0L, (long)requiredMb - limitMb);
                int deficit = deficitL > int.MaxValue ? int.MaxValue : (int)deficitL;
                string deficitGiB = (deficit / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
                details["deficit_mb"] = deficit;
                if (inputs.PagefileSystemManaged == true) {
                    details["severity_note"] = "auto_grow_expected";
                    details["display_status"] = "Needs Attention (non-fatal)";
                    details["plain_english_summary"] =
                        "Windows system-managed backup memory can grow automatically for big AI models if your main drive has free space.";
                    return MakeCheck("win11_wddm_commit_budget", "warn",
                        "Windows can grow its backup memory automatically (currently " + limitGiB + " GiB; large models may want about " + reqGiB + " GiB, " + deficitGiB + " GiB above current starting size).",
                        FitCheckerService.BuildPagefileRemediation(requiredMb, inputs.PhysTotalMb, deficit, true), details);
                }
                if (pfExplicitNone) {
                    // Explicit-null pagefile probe (r14b v1.1 parity): never treat null as 0 bytes / disabled pagefile.
                    details["severity_note"] = "pagefile_probe_unavailable";
                    details["display_status"] = "Not Checked";
                    details["plain_english_summary"] = pagefileUnavailableMessage;
                    return MakeCheck("win11_wddm_commit_budget", "skip", pagefileUnavailableMessage, "", details);
                }
                details["severity_note"] = pfDisabledZero || inputs.PagefileSystemManaged == false
                    ? "fixed_or_disabled_pagefile_oom_risk"
                    : "pagefile_mode_unknown";
                details["display_status"] = "Action Recommended (non-fatal)";
                details["plain_english_summary"] = calmTightMessage;
                string disabledNote = pfDisabledZero ? " (pagefile reports 0 bytes / disabled)" : "";
                return MakeCheck("win11_wddm_commit_budget", "fail",
                    "Action Recommended: Windows memory is tight for big AI models" + disabledNote + " (wants about " + reqGiB + " GiB, current limit " + limitGiB + " GiB, short by " + deficitGiB + " GiB). Close heavy browser tabs or pick a smaller model.",
                    "Close heavy browser tabs or pick a smaller model right away. To add headroom for larger models: " +
                    FitCheckerService.BuildPagefileRemediation(requiredMb, inputs.PhysTotalMb, deficit, inputs.PagefileSystemManaged ?? (pfDisabledZero ? (bool?)false : null)), details);
            }
            if (availMb.HasValue && availMb.Value < requiredMb) {
                long deficitL = Math.Max(0L, (long)requiredMb - availMb.Value);
                int deficit = deficitL > int.MaxValue ? int.MaxValue : (int)deficitL;
                string availGiB = (availMb.Value / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
                details["avail_deficit_mb"] = deficit;
                details["display_status"] = "Needs Attention (non-fatal)";
                details["plain_english_summary"] = calmTightMessage;
                return MakeCheck("win11_wddm_commit_budget", "warn",
                    "Needs Attention (non-fatal): Windows memory is tight right now for big AI models (" + availGiB + " GiB free, wants about " + reqGiB + " GiB; total limit " + limitGiB + " GiB is enough). Close heavy browser tabs or pick a smaller model.",
                    "Close heavy browser tabs or pick a smaller model before loading. " +
                    FitCheckerService.BuildPagefileRemediation(requiredMb, inputs.PhysTotalMb, deficit, inputs.PagefileSystemManaged),
                    details);
            }
            string availSummary = availMb.HasValue
                ? (availMb.Value / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GiB free"
                : "free amount unavailable";
            details["display_status"] = "All Clear";
            details["plain_english_summary"] = "Windows memory has plenty of room for AI models.";
            return MakeCheck("win11_wddm_commit_budget", "pass",
                "Windows memory has enough room for this setup (" + limitGiB + " GiB limit, " + availSummary + "; wants about " + reqGiB + " GiB).",
                "", details);
        }

        static bool IsAmdOpenClEntry(DoctorOpenClPalEntry e)
        {
            string text = ((e.Platform ?? "") + " " + (e.Vendor ?? "") + " " + (e.Device ?? "") + " " + (e.DriverVersion ?? "")).ToLowerInvariant();
            return e.Pal ||
                   text.Contains("1002") ||
                   text.Contains("radeon") ||
                   text.Contains("amdocl") ||
                   text.Contains("amd-app") ||
                   text.Contains("amd accelerated") ||
                   text.Contains("gfx1") ||
                   AmdWordRegex.IsMatch(text);
        }

        static bool MatchesPal3661(DoctorOpenClPalEntry e)
        {
            string ver = (e.DriverVersion ?? "") + " " + (e.Platform ?? "");
            if (ver.IndexOf(AmdOpenClPalBugDriver, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            string osHint = (e.Os ?? "").Trim().ToLowerInvariant();
            if (osHint.Length > 0 && !osHint.Contains("win") && ver.IndexOf("pal", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return IsAmdOpenClEntry(e) || ver.IndexOf("pal", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static DoctorCheckV2 CheckOpenClPalCanary(DoctorProbeInputs inputs, bool isWindows)
        {
            var details = new Dictionary<string, object> {
                ["driver_match"] = AmdOpenClPalBugDriver,
                ["canary_subgroup_size"] = AmdOpenClPalCanarySubgroupSize,
                ["expected_canary_sum"] = AmdOpenClPalCanaryExpectedSum,
                ["broken_half_wave_sum"] = AmdOpenClPalCanaryBrokenSum
            };
            if (!inputs.HasOpenClPalProbe && !isWindows)
                return MakeCheck("amd_opencl_pal_subgroup_canary", "skip", "Windows AMD OpenCL PAL 3661.0 canary check skipped on non-Windows OS.", "", details);
            if (!inputs.HasOpenClPalProbe || inputs.OpenClPalSkipped) {
                return MakeCheck("amd_opencl_pal_subgroup_canary", "skip",
                    "AMD OpenCL PAL canary check skipped (" + (string.IsNullOrWhiteSpace(inputs.OpenClPalReason) ? "unavailable" : inputs.OpenClPalReason) + ").",
                    "", details);
            }
            var entries = (inputs.OpenClPalEntries ?? Array.Empty<DoctorOpenClPalEntry>()).Where(e => e != null).ToArray();
            if (entries.Length == 0)
                return MakeCheck("amd_opencl_pal_subgroup_canary", "skip", "No Windows AMD OpenCL PAL platform detected.", "", details);

            var matched3661 = entries.Where(MatchesPal3661).ToArray();
            var failures = new List<Dictionary<string, object>>();
            var passes = new List<Dictionary<string, object>>();
            foreach (var e in entries) {
                if (!e.ObservedSum.HasValue) continue;
                int sg = e.SubgroupSize ?? AmdOpenClPalCanarySubgroupSize;
                double expected = e.ExpectedSum ?? (sg * (sg + 1) / 2.0);
                double obs = e.ObservedSum.Value;
                var rec = new Dictionary<string, object> {
                    ["subgroup_size"] = sg,
                    ["observed_sum"] = obs,
                    ["expected_sum"] = expected
                };
                if (double.IsNaN(obs) || double.IsInfinity(obs) || obs != expected)
                    failures.Add(rec);
                else
                    passes.Add(rec);
            }
            details["matched_3661_pal"] = matched3661.Length > 0;
            details["canary_failures"] = failures.ToArray();
            details["canary_passes"] = passes.ToArray();

            if (matched3661.Length > 0 || failures.Count > 0) {
                var reasons = new List<string>();
                if (matched3661.Length > 0) {
                    var vers = matched3661
                        .Select(e => string.IsNullOrWhiteSpace(e.DriverVersion) ? AmdOpenClPalBugDriver : e.DriverVersion.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(v => v, StringComparer.Ordinal);
                    reasons.Add("detected Windows AMD OpenCL PAL driver " + string.Join(", ", vers));
                }
                if (failures.Count > 0) {
                    var first = failures[0];
                    reasons.Add("sub_group_reduce_add(1.." + first["subgroup_size"] + ") canary returned " +
                                FormatWhole(first["observed_sum"]) + " (expected " + FormatWhole(first["expected_sum"]) + ")");
                }
                return MakeCheck("amd_opencl_pal_subgroup_canary", "warn",
                    "AMD OpenCL PAL canary warning (" + string.Join("; ", reasons) + "): " +
                    "half-wave sub_group_reduce_add(1..32)==136 vs 528 bug -> avoid cl_khr_subgroups and use pure OpenCL 1.2 wave32 LDS reduction; " +
                    "10.5x 2-queue PAL cliff -> reuse/loan a single cl_command_queue per context; " +
                    "~64.8 MiB PAL fast-pool cliff under high VRAM pressure -> use lazy-grow scratch.",
                    AmdPalRemediation, details);
            }
            if (entries.Any(IsAmdOpenClEntry) || passes.Count > 0) {
                return MakeCheck("amd_opencl_pal_subgroup_canary", "pass",
                    "AMD OpenCL platform(s) present with no PAL 3661.0 driver match and no subgroup canary failure.", "", details);
            }
            return MakeCheck("amd_opencl_pal_subgroup_canary", "skip", "No Windows AMD OpenCL PAL platform detected.", "", details);
        }

        static string FormatWhole(object val)
        {
            if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d) && Math.Abs(d - Math.Round(d)) < 1e-12)
                return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
            return Convert.ToString(val, CultureInfo.InvariantCulture);
        }

        public async Task<DoctorReportV2> RunDoctorProbeAsync(
            string b70Executable = "b70",
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(b70Executable))
                throw new ArgumentException("Executable path/name is required.", nameof(b70Executable));
            TimeSpan bounded = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? (timeout.Value > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : timeout.Value)
                : TimeSpan.FromSeconds(8);
            var procResult = await processRunner(b70Executable.Trim(), "doctor --json", bounded, cancellationToken).ConfigureAwait(false);
            if (procResult == null)
                throw new InvalidOperationException("Doctor probe runner returned null result.");
            if (procResult.TimedOut)
                throw new TimeoutException("b70 doctor --json timed out after " + bounded.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s.");
            if (!string.IsNullOrEmpty(procResult.Error))
                throw new InvalidOperationException("b70 doctor --json failed: " + procResult.Error);
            if (procResult.ExitCode != 0 && string.IsNullOrWhiteSpace(procResult.StdOut))
                throw new InvalidOperationException("b70 doctor --json exited with code " + procResult.ExitCode + ": " + procResult.StdErr);
            return ParseDoctorJsonV2(procResult.StdOut);
        }

        static Task<DoctorProcessResult> DefaultRunProcessAsync(
            string fileName,
            string arguments,
            TimeSpan timeout,
            CancellationToken ct)
        {
            return Task.Run(() => {
                var result = new DoctorProcessResult();
                var psi = new ProcessStartInfo {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                try {
                    using (var proc = Process.Start(psi)) {
                        if (proc == null) {
                            result.Error = "Could not start process '" + fileName + "'.";
                            return result;
                        }
                        var outTask = proc.StandardOutput.ReadToEndAsync();
                        var errTask = proc.StandardError.ReadToEndAsync();
                        int waitMs = (int)Math.Max(100, Math.Min(int.MaxValue, timeout.TotalMilliseconds));
                        using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } })) {
                            if (!proc.WaitForExit(waitMs)) {
                                result.TimedOut = true;
                                try { proc.Kill(); } catch { }
                                return result;
                            }
                        }
                        ct.ThrowIfCancellationRequested();
                        Task.WaitAll(new Task[] { outTask, errTask }, 1000);
                        result.ExitCode = proc.ExitCode;
                        result.StdOut = outTask.IsCompleted ? outTask.Result : "";
                        result.StdErr = errTask.IsCompleted ? errTask.Result : "";
                        return result;
                    }
                } catch (OperationCanceledException) {
                    throw;
                } catch (Exception ex) {
                    result.Error = ex.Message;
                    return result;
                }
            }, ct);
        }
    }
}
