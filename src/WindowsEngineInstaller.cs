using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class ArcGpuClassification
    {
        internal string RawInput { get; set; }
        internal string AdapterName { get; set; }
        internal string DriverVersion { get; set; }
        internal string VendorId { get; set; }
        internal string DeviceId { get; set; }
        internal string Arch { get; set; }       // "bmg_g31" | "bmg_g21" | "xe1" | "xe_lpg" | "fallback" | "unsupported"
        internal string SyclTarget { get; set; } // "intel_gpu_bmg_g31" | "intel_gpu_bmg_g21" | "spir64" | null
        internal string SkuLabel { get; set; }
        internal bool Supported { get; set; }
        internal bool IsExperimental { get; set; }
        internal string PnpStatus { get; set; }
        internal int ConfigManagerErrorCode { get; set; }
        internal bool IsBasicDisplayAdapter { get; set; }
        internal bool DriverNeedsInstall =>
            Supported && (IsBasicDisplayAdapter ||
                          ConfigManagerErrorCode != 0 ||
                          string.Equals(PnpStatus, "Error", StringComparison.OrdinalIgnoreCase));
        internal string DriverRemediation { get; set; }
        internal string Reason { get; set; }
    }

    internal sealed class ArcGpuProbeResult
    {
        internal ArcGpuClassification[] Adapters { get; set; } = Array.Empty<ArcGpuClassification>();
        internal ArcGpuClassification Recommended { get; set; }
        internal string Diagnostic { get; set; }
    }

    // Pure testable Intel Arc PCI ID classifier + safe WMI Win32_VideoController probe.
    // Never throws on non-Intel, headless, or WMI-restricted hosts.
    internal static class IntelArcGpuClassifier
    {
        static readonly Regex PnpPciPattern = new Regex(
            @"PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex VendorDevicePairPattern = new Regex(
            @"^(?:0x)?([0-9A-F]{4}):(?:0x)?([0-9A-F]{4})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex BareDeviceHexPattern = new Regex(
            @"^(?:0x)?([0-9A-F]{4})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        sealed class DeviceSpec
        {
            internal readonly string Arch;
            internal readonly string SyclTarget;
            internal readonly string SkuLabel;
            internal readonly bool Supported;
            internal readonly bool IsExperimental;

            internal DeviceSpec(string arch, string syclTarget, string skuLabel, bool supported, bool experimental)
            {
                Arch = arch;
                SyclTarget = syclTarget;
                SkuLabel = skuLabel;
                Supported = supported;
                IsExperimental = experimental;
            }
        }

        // Authoritative Intel PCI device IDs synchronized with cli/b70_cli/gpu_profiles.py
        // and Intel Battlemage (BMG-G31 / BMG-G21), Alchemist (ACM / Xe1), and Xe-LPG tables.
        static readonly Dictionary<string, DeviceSpec> IntelDevices =
            new Dictionary<string, DeviceSpec>(StringComparer.OrdinalIgnoreCase) {
                // Battlemage BMG-G31 (Intel Arc Pro B70)
                ["E223"] = new DeviceSpec("bmg_g31", "intel_gpu_bmg_g31", "Intel Arc Pro B70 (BMG-G31)", true, false),
                ["E220"] = new DeviceSpec("bmg_g31", "intel_gpu_bmg_g31", "Intel Arc BMG-G31", true, false),
                ["E221"] = new DeviceSpec("bmg_g31", "intel_gpu_bmg_g31", "Intel Arc BMG-G31", true, false),
                ["E222"] = new DeviceSpec("bmg_g31", "intel_gpu_bmg_g31", "Intel Arc BMG-G31", true, false),

                // Battlemage BMG-G21 (Arc B580 / B570 / Pro B50 / Pro B60 / Pro B65)
                ["E211"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc Pro B60 (BMG-G21)", true, false),
                ["E212"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc Pro B50 (BMG-G21)", true, false),
                ["E210"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc Pro B65 / BMG-G21", true, false),
                ["E209"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc B580 (BMG-G21)", true, false),
                ["E20B"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc B580 (BMG-G21)", true, false),
                ["E20C"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc B570 (BMG-G21)", true, false),
                ["E202"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc BMG-G21", true, false),
                ["E20A"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc BMG-G21", true, false),
                ["E20D"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc BMG-G21", true, false),
                ["E215"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc BMG-G21", true, false),
                ["E216"] = new DeviceSpec("bmg_g21", "intel_gpu_bmg_g21", "Intel Arc BMG-G21", true, false),

                // Alchemist A-series (Xe1 / ACM discrete & Pro)
                ["56A0"] = new DeviceSpec("xe1", "spir64", "Intel Arc A770 (Alchemist Xe1)", true, false),
                ["56A1"] = new DeviceSpec("xe1", "spir64", "Intel Arc A750 (Alchemist Xe1)", true, false),
                ["56A2"] = new DeviceSpec("xe1", "spir64", "Intel Arc A580 (Alchemist Xe1)", true, false),
                ["56A5"] = new DeviceSpec("xe1", "spir64", "Intel Arc A380 (Alchemist Xe1)", true, false),
                ["56A6"] = new DeviceSpec("xe1", "spir64", "Intel Arc A310 (Alchemist Xe1)", true, false),
                ["5690"] = new DeviceSpec("xe1", "spir64", "Intel Arc A770M (Alchemist Xe1)", true, false),
                ["5691"] = new DeviceSpec("xe1", "spir64", "Intel Arc A730M (Alchemist Xe1)", true, false),
                ["5692"] = new DeviceSpec("xe1", "spir64", "Intel Arc A550M (Alchemist Xe1)", true, false),
                ["5693"] = new DeviceSpec("xe1", "spir64", "Intel Arc A370M (Alchemist Xe1)", true, false),
                ["5694"] = new DeviceSpec("xe1", "spir64", "Intel Arc A350M (Alchemist Xe1)", true, false),
                ["5695"] = new DeviceSpec("xe1", "spir64", "Intel Arc A570M (Alchemist Xe1)", true, false),
                ["5696"] = new DeviceSpec("xe1", "spir64", "Intel Arc A530M (Alchemist Xe1)", true, false),
                ["5697"] = new DeviceSpec("xe1", "spir64", "Intel Arc A550M (Alchemist Xe1)", true, false),
                ["56B0"] = new DeviceSpec("xe1", "spir64", "Intel Arc Pro A30M (Alchemist Xe1)", true, false),
                ["56B1"] = new DeviceSpec("xe1", "spir64", "Intel Arc Pro A40/A50 (Alchemist Xe1)", true, false),
                ["56B2"] = new DeviceSpec("xe1", "spir64", "Intel Arc Pro A60M (Alchemist Xe1)", true, false),
                ["56B3"] = new DeviceSpec("xe1", "spir64", "Intel Arc Pro A60 (Alchemist Xe1)", true, false),
                ["56C0"] = new DeviceSpec("xe1", "spir64", "Intel Data Center GPU Flex 170 (Xe1)", true, false),
                ["56C1"] = new DeviceSpec("xe1", "spir64", "Intel Data Center GPU Flex 140 (Xe1)", true, false),
                ["56C2"] = new DeviceSpec("xe1", "spir64", "Intel Data Center GPU Flex (Xe1)", true, false),

                // Integrated Xe-LPG / Xe2-LPG (experimental iGPU targets)
                ["7D67"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra Arrow Lake iGPU (Xe-LPG)", true, true),
                ["7D41"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra Arrow Lake iGPU (Xe-LPG)", true, true),
                ["B640"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra Arrow Lake iGPU (Xe-LPG)", true, true),
                ["7D51"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra 200H Arrow Lake-H iGPU (Xe-LPG+)", true, true),
                ["7DD1"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra 200H Arrow Lake-H iGPU (Xe-LPG+)", true, true),
                ["7D55"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra Meteor Lake iGPU (Xe-LPG)", true, true),
                ["7DD5"] = new DeviceSpec("xe_lpg", "spir64", "Intel Core Ultra Meteor Lake iGPU (Xe-LPG)", true, true),
                ["6420"] = new DeviceSpec("xe_lpg", "intel_gpu_lnl_m", "Intel Core Ultra 200V Lunar Lake iGPU (Xe2-LPG)", true, true),
                ["64A0"] = new DeviceSpec("xe_lpg", "intel_gpu_lnl_m", "Intel Core Ultra 200V Lunar Lake iGPU (Xe2-LPG)", true, true),
                ["64B0"] = new DeviceSpec("xe_lpg", "intel_gpu_lnl_m", "Intel Core Ultra 200V Lunar Lake iGPU (Xe2-LPG)", true, true),
            };

        internal static bool TryParsePciIds(string input, out string vendorHex, out string deviceHex)
        {
            vendorHex = null;
            deviceHex = null;
            if (string.IsNullOrWhiteSpace(input)) return false;
            string trimmed = input.Trim();

            var pnp = PnpPciPattern.Match(trimmed);
            if (pnp.Success) {
                vendorHex = pnp.Groups[1].Value.ToUpperInvariant();
                deviceHex = pnp.Groups[2].Value.ToUpperInvariant();
                return true;
            }

            var pair = VendorDevicePairPattern.Match(trimmed);
            if (pair.Success) {
                vendorHex = pair.Groups[1].Value.ToUpperInvariant();
                deviceHex = pair.Groups[2].Value.ToUpperInvariant();
                return true;
            }

            var bare = BareDeviceHexPattern.Match(trimmed);
            if (bare.Success) {
                vendorHex = "8086";
                deviceHex = bare.Groups[1].Value.ToUpperInvariant();
                return true;
            }

            return false;
        }

        internal static ArcGpuClassification Classify(
            string pnpOrPciId,
            string adapterName = null,
            string driverVersion = null,
            string pnpStatus = null,
            int configManagerErrorCode = 0)
        {
            string cleanName = string.IsNullOrWhiteSpace(adapterName) ? "" : adapterName.Trim();
            bool isBasic = cleanName.IndexOf("Microsoft Basic Display", StringComparison.OrdinalIgnoreCase) >= 0;
            var res = new ArcGpuClassification {
                RawInput = pnpOrPciId ?? "",
                AdapterName = cleanName,
                DriverVersion = string.IsNullOrWhiteSpace(driverVersion) ? "unknown" : driverVersion.Trim(),
                Arch = "unsupported",
                SyclTarget = null,
                SkuLabel = "Unsupported / Unknown GPU",
                Supported = false,
                IsExperimental = false,
                PnpStatus = string.IsNullOrWhiteSpace(pnpStatus) ? "OK" : pnpStatus.Trim(),
                ConfigManagerErrorCode = configManagerErrorCode,
                IsBasicDisplayAdapter = isBasic
            };

            if (!TryParsePciIds(pnpOrPciId, out string vendor, out string device)) {
                res.Reason = "Could not parse PCI vendor/device ID from '" + (pnpOrPciId ?? "") + "'.";
                return res;
            }

            res.VendorId = vendor;
            res.DeviceId = device;

            if (!string.Equals(vendor, "8086", StringComparison.OrdinalIgnoreCase)) {
                res.Arch = "unsupported";
                res.SyclTarget = null;
                res.SkuLabel = string.IsNullOrEmpty(res.AdapterName)
                    ? "Non-Intel GPU (" + vendor + ":" + device + ")"
                    : res.AdapterName + " (" + vendor + ":" + device + ")";
                res.Reason = "Non-Intel GPU vendor VEN_" + vendor + "; native Arcane Windows engine requires Intel Arc / Xe Level Zero hardware.";
                return res;
            }

            if (IntelDevices.TryGetValue(device, out var spec)) {
                res.Arch = spec.Arch;
                res.SyclTarget = spec.SyclTarget;
                res.SkuLabel = spec.SkuLabel;
                res.Supported = spec.Supported;
                res.IsExperimental = spec.IsExperimental;
                if (res.DriverNeedsInstall) {
                    string binding = isBasic
                        ? "bound to Microsoft Basic Display Adapter"
                        : "in PnP error state (" + res.PnpStatus + ")";
                    string codeSuffix = configManagerErrorCode != 0
                        ? " (ConfigManagerErrorCode=" + configManagerErrorCode.ToString(CultureInfo.InvariantCulture) + ")"
                        : "";
                    string driverHint = (spec.Arch == "bmg_g31" || spec.Arch == "bmg_g21" || spec.Arch == "xe1")
                        ? "Install the discrete Intel Arc Pro Graphics Driver for Windows (iigd_dch_d.inf) so Level Zero / SYCL exposes this GPU."
                        : "Install the Intel Graphics Driver for Windows so Level Zero / SYCL exposes this GPU.";
                    res.DriverRemediation = spec.SkuLabel + " (PCI " + vendor + ":" + device + ") is physically detected but currently " +
                        binding + codeSuffix + ". " + driverHint;
                    res.Reason = res.DriverRemediation;
                } else {
                    res.Reason = spec.IsExperimental
                        ? "Matched experimental integrated Intel Xe target (" + spec.Arch + " -> " + spec.SyclTarget + ")."
                        : "Matched supported Intel Arc target (" + spec.Arch + " -> " + spec.SyclTarget + ").";
                }
                return res;
            }

            res.Arch = "fallback";
            res.SyclTarget = "spir64";
            res.SkuLabel = string.IsNullOrEmpty(res.AdapterName)
                ? "Unrecognized Intel GPU (8086:" + device + ")"
                : res.AdapterName + " (8086:" + device + ")";
            res.Supported = false;
            res.IsExperimental = true;
            res.Reason = "Unrecognized Intel PCI device 8086:" + device + "; no AOT bundle matched (generic spir64 fallback only).";
            return res;
        }

        static int ArchPriority(string arch)
        {
            switch (arch) {
                case "bmg_g31": return 100;
                case "bmg_g21": return 80;
                case "xe1": return 60;
                case "xe_lpg": return 40;
                case "fallback": return 20;
                default: return 0;
            }
        }

        internal static ArcGpuClassification SelectBestTarget(IEnumerable<ArcGpuClassification> adapters)
        {
            if (adapters == null) return null;
            return adapters
                .Where(a => a != null)
                .OrderByDescending(a => ArchPriority(a.Arch))
                .ThenBy(a => a.DriverNeedsInstall)
                .ThenBy(a => a.DeviceId ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.RawInput ?? "", StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        internal static ArcGpuProbeResult ProbeLocalGpus()
        {
            var list = new List<ArcGpuClassification>();
            string diagnostic = null;
            try {
                using (var query = new ManagementObjectSearcher(
                    "SELECT Name, DriverVersion, PNPDeviceID, Status, ConfigManagerErrorCode FROM Win32_VideoController"))
                using (var results = query.Get()) {
                    foreach (ManagementObject row in results) using (row) {
                        string pnp = row["PNPDeviceID"] as string ?? "";
                        string name = row["Name"] as string ?? "";
                        string driver = row["DriverVersion"] as string ?? "";
                        string status = row["Status"] as string ?? "";
                        int errCode = 0;
                        object rawCode = row["ConfigManagerErrorCode"];
                        if (rawCode != null && rawCode != DBNull.Value) {
                            try { errCode = Convert.ToInt32(rawCode, CultureInfo.InvariantCulture); }
                            catch { errCode = 0; }
                        }
                        if (!string.IsNullOrWhiteSpace(pnp))
                            list.Add(Classify(pnp, name, driver, status, errCode));
                    }
                }
            } catch (Exception ex) {
                diagnostic = "WMI Win32_VideoController query unavailable: " + ex.GetType().Name + ": " + ex.Message;
            }

            var recommended = SelectBestTarget(list);
            if (diagnostic == null && list.Count == 0)
                diagnostic = "No PCI video controllers reported by Win32_VideoController.";
            else if (diagnostic == null && recommended != null && recommended.DriverNeedsInstall)
                diagnostic = recommended.DriverRemediation;
            else if (diagnostic == null && (recommended == null || !recommended.Supported))
                diagnostic = "No supported Intel Arc GPU detected on this host.";

            return new ArcGpuProbeResult {
                Adapters = list.ToArray(),
                Recommended = recommended,
                Diagnostic = diagnostic
            };
        }
    }

    internal sealed class WindowsEngineInstallResult
    {
        internal bool Success { get; set; }
        internal string InstallDirectory { get; set; }
        internal string BinDirectory { get; set; }
        internal string EngineExecutable { get; set; }
        internal string TokenizerExecutable { get; set; }
        internal string UniversalServerScript { get; set; }
        internal string ReleaseTag { get; set; }
        internal string TargetArch { get; set; }
        internal string OneApiLayout { get; set; }
        internal int VerifiedFileCount { get; set; }
        internal string Source { get; set; }
        internal string Error { get; set; }
    }

    // Fail-closed, atomic Windows 11 portable release ZIP installer for Arcane Engine.
    // Stages into a sibling directory, rejects zip-slip/tamper/bad-SHA/mixed-UR DLLs,
    // leaves any existing working install untouched on failure, and atomically promotes to <installRoot>\<tag>-<arch>.
    internal static class WindowsEngineInstaller
    {
        internal const string V212ReleaseTag = ArcaneReleaseVersion.V212EngineRelease;
        internal const string V212Win64BmgG31ZipName = "arcane-v2.12-universal-bmg_g31-win64-x86_64.zip";
        internal const string V212Win64BmgG21ZipName = "arcane-v2.12-universal-bmg_g21-win64-x86_64.zip";

        // Canonical 9/9 serve/*.py module contract synchronized with arcane/scripts/make_windows_release.ps1.
        internal static readonly KeyValuePair<string, string>[] RequiredServerModuleEntries = {
            new KeyValuePair<string, string>("entrypoint", "serve/universal_server.py"),
            new KeyValuePair<string, string>("audio_helper", "serve/audio_helper_server.py"),
            new KeyValuePair<string, string>("tts_helper", "serve/tts_helper_server.py"),
            new KeyValuePair<string, string>("host_ram", "serve/host_ram.py"),
            new KeyValuePair<string, string>("residency", "serve/residency.py"),
            new KeyValuePair<string, string>("ws_stdlib", "serve/ws_stdlib.py"),
            new KeyValuePair<string, string>("realtime_bridge", "serve/realtime_bridge.py"),
            new KeyValuePair<string, string>("vision_shm_ring", "serve/vision_shm_ring.py"),
            new KeyValuePair<string, string>("omni_vision_policy", "serve/omni_vision_policy.py")
        };

        internal static readonly string[] RequiredServerModules =
            RequiredServerModuleEntries.Select(kv => kv.Value).ToArray();

        internal static string[] FindMissingOrEmptyServerModules(string bundleRoot)
        {
            if (string.IsNullOrWhiteSpace(bundleRoot) || !Directory.Exists(bundleRoot))
                return RequiredServerModules.ToArray();
            var missing = new List<string>();
            foreach (string rel in RequiredServerModules) {
                string full = Path.Combine(bundleRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full)) {
                    missing.Add(rel);
                    continue;
                }
                try {
                    if (new FileInfo(full).Length <= 0)
                        missing.Add(rel);
                } catch (IOException) {
                    missing.Add(rel);
                } catch (UnauthorizedAccessException) {
                    missing.Add(rel);
                }
            }
            return missing.ToArray();
        }

        static bool VerifyRequiredServerModules(string pkgRoot, object manifestObj, out string error)
        {
            error = null;
            string[] missing = FindMissingOrEmptyServerModules(pkgRoot);
            if (missing.Length > 0) {
                error = "Release bundle is missing or has empty required serve module(s) (" +
                    (RequiredServerModules.Length - missing.Length) + "/" + RequiredServerModules.Length +
                    " present): " + string.Join(", ", missing) + ".";
                return false;
            }

            var serverMap = Json.Get(manifestObj, "server") as IDictionary<string, object>;
            if (serverMap == null || serverMap.Count == 0) {
                error = "Release manifest is missing required 'server' module map for full v2.11+ Windows release profile.";
                return false;
            }

            foreach (var entry in RequiredServerModuleEntries) {
                if (!serverMap.TryGetValue(entry.Key, out object modObj) || modObj == null) {
                    error = "Release manifest 'server' map is missing required module key '" + entry.Key + "' (" + entry.Value + ").";
                    return false;
                }
                string relPath = (Json.Str(modObj, "path") ?? "").Trim().Replace('\\', '/');
                if (!string.Equals(relPath, entry.Value, StringComparison.OrdinalIgnoreCase)) {
                    error = "Release manifest 'server." + entry.Key + "' path '" + relPath + "' does not match required '" + entry.Value + "'.";
                    return false;
                }
                string expectedSha = (Json.Str(modObj, "sha256") ?? "").Trim().ToLowerInvariant();
                if (!Hex64Pattern.IsMatch(expectedSha)) {
                    error = "Release manifest 'server." + entry.Key + "' is missing a valid 64-hex SHA-256 digest.";
                    return false;
                }
                string diskPath = Path.Combine(pkgRoot, entry.Value.Replace('/', Path.DirectorySeparatorChar));
                string actualSha = ComputeFileSha256(diskPath);
                if (!string.Equals(actualSha, expectedSha, StringComparison.Ordinal)) {
                    error = "Release manifest SHA-256 mismatch for required serve module '" + entry.Value + "'.";
                    return false;
                }
            }
            return true;
        }

        static readonly Regex Sha256LinePattern = new Regex(
            @"^([0-9a-fA-F]{64})\s+\*?(.+)$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex SafeTokenPattern = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9._-]{0,95}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex Hex64Pattern = new Regex(
            @"^[0-9a-fA-F]{64}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static readonly Regex PortableZipNamePattern = new Regex(
            @"^(arcane-v\d+\.\d+(?:\.\d+)?(?:-[A-Za-z0-9._-]+)?)-(bmg_g31|bmg_g21|xelpg|xe_lpg|spir64)-win64-x86_64\.zip$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        static string NormalizeZipTargetName(string targetArch)
        {
            if (string.IsNullOrWhiteSpace(targetArch)) return null;
            string t = targetArch.Trim().ToLowerInvariant();
            if (t.StartsWith("intel_gpu_", StringComparison.Ordinal))
                t = t.Substring("intel_gpu_".Length);
            switch (t) {
                case "bmg_g31": return "bmg_g31";
                case "bmg_g21": return "bmg_g21";
                case "xe_lpg":
                case "xelpg": return "xelpg";
                case "spir64":
                case "xe1": return "spir64";
                default: return null;
            }
        }

        internal static string GetPortableZipFileName(string targetArch, string releaseTag = V212ReleaseTag)
        {
            string normTarget = NormalizeZipTargetName(targetArch);
            if (normTarget == null)
                throw new ArgumentException("Unsupported Windows portable ZIP target arch: '" + (targetArch ?? "") + "'.", nameof(targetArch));

            string tag = string.IsNullOrWhiteSpace(releaseTag) ? V212ReleaseTag : releaseTag.Trim();
            if (!tag.StartsWith("arcane-", StringComparison.OrdinalIgnoreCase))
                tag = tag.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? "arcane-" + tag : "arcane-v" + tag;
            if (!SafeTokenPattern.IsMatch(tag))
                throw new ArgumentException("Release tag contains unsafe characters: '" + releaseTag + "'.", nameof(releaseTag));

            return tag + "-" + normTarget + "-win64-x86_64.zip";
        }

        internal static string SelectPortableZipAssetName(ArcGpuClassification gpu, string releaseTag = V212ReleaseTag)
        {
            if (gpu == null || !gpu.Supported) return null;
            string target = (gpu.Arch == "bmg_g31" || gpu.Arch == "bmg_g21" || gpu.Arch == "xe_lpg")
                ? gpu.Arch
                : gpu.SyclTarget;
            if (NormalizeZipTargetName(target) == null) return null;
            return GetPortableZipFileName(target, releaseTag);
        }

        internal static string SelectBestPortableZipForHost(IEnumerable<ArcGpuClassification> adapters, string releaseTag = V212ReleaseTag)
        {
            var best = IntelArcGpuClassifier.SelectBestTarget(adapters);
            return SelectPortableZipAssetName(best, releaseTag);
        }

        const int MaxArchiveEntries = 10000;
        const long MaxSingleEntryBytes = 2L * 1024 * 1024 * 1024;
        const long MaxTotalExtractedBytes = 8L * 1024 * 1024 * 1024;
        const long MaxDownloadBytes = 4L * 1024 * 1024 * 1024;
        const long MaxManifestBytes = 4L * 1024 * 1024;
        const long MaxSha256SumsBytes = 16L * 1024 * 1024;
        const int MaxRedirects = 5;

        static readonly HashSet<char> InvalidSegmentChars = new HashSet<char>(Path.GetInvalidFileNameChars());
        static readonly Regex ReservedDeviceNamePattern = new Regex(
            @"^(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static bool IsSupportedPortableZipName(string fileName, out string releaseTag, out string targetArch)
        {
            releaseTag = null;
            targetArch = null;
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            string baseName;
            try { baseName = Path.GetFileName(fileName.Trim()); }
            catch (ArgumentException) { return false; }
            var m = PortableZipNamePattern.Match(baseName);
            if (!m.Success) return false;
            releaseTag = m.Groups[1].Value;
            targetArch = NormalizeZipTargetName(m.Groups[2].Value);
            return targetArch != null;
        }

        internal static bool IsAllowedDownloadUrl(string url, out Uri parsed, out string error)
        {
            parsed = null;
            error = null;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out parsed)) {
                error = "Release download URL must be a valid absolute URI.";
                return false;
            }
            if (string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && parsed.IsLoopback)
                return true;
            error = "Refusing insecure non-HTTPS release download URL (only https:// or loopback http:// is allowed).";
            return false;
        }

        internal static string ComputeFileSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path)) {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
        }

        internal static async Task<WindowsEngineInstallResult> InstallFromUrlAsync(
            string zipUrl,
            string installRoot,
            string expectedZipSha256 = null,
            string minimumRelease = null,
            HttpMessageHandler handler = null,
            IProgress<double> progress = null,
            CancellationToken cancellationToken = default)
        {
            var fail = new WindowsEngineInstallResult { Source = zipUrl ?? "" };
            if (!IsAllowedDownloadUrl(zipUrl, out Uri uri, out string urlErr)) {
                fail.Error = urlErr;
                return fail;
            }
            if (string.IsNullOrWhiteSpace(installRoot)) {
                fail.Error = "Install root directory is required.";
                return fail;
            }

            string fullRoot = Path.GetFullPath(installRoot);
            Directory.CreateDirectory(fullRoot);
            string tempZip = Path.Combine(fullRoot, ".download-" + Guid.NewGuid().ToString("N") + ".zip");
            HttpMessageHandler ownHandler = handler == null
                ? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
                : null;
            using (ownHandler)
            using (var client = new HttpClient(handler ?? ownHandler, disposeHandler: false)) {
                try {
                    client.Timeout = TimeSpan.FromMinutes(20);
                    Uri currentUri = uri;
                    HttpResponseMessage resp = null;
                    try {
                        for (int hop = 0; ; hop++) {
                            resp = await client.GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                            int code = (int)resp.StatusCode;
                            if (handler == null && (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)) {
                                if (hop >= MaxRedirects || resp.Headers.Location == null) {
                                    fail.Error = "Release download exceeded redirect limit or omitted Location header.";
                                    return fail;
                                }
                                Uri nextUri = resp.Headers.Location.IsAbsoluteUri
                                    ? resp.Headers.Location
                                    : new Uri(currentUri, resp.Headers.Location);
                                if (!IsAllowedDownloadUrl(nextUri.AbsoluteUri, out Uri validatedNext, out string redirErr)) {
                                    fail.Error = "Release download redirect rejected: " + redirErr;
                                    return fail;
                                }
                                resp.Dispose();
                                resp = null;
                                currentUri = validatedNext;
                                continue;
                            }
                            break;
                        }
                        if (!resp.IsSuccessStatusCode) {
                            fail.Error = "Release download failed with HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase + ".";
                            return fail;
                        }
                        long? totalBytes = resp.Content.Headers.ContentLength;
                        if (totalBytes.HasValue && totalBytes.Value > MaxDownloadBytes) {
                            fail.Error = "Release download exceeds maximum allowed size.";
                            return fail;
                        }
                        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var dst = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true)) {
                            var buffer = new byte[81920];
                            long readTotal = 0;
                            int n;
                            while ((n = await src.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0) {
                                readTotal += n;
                                if (readTotal > MaxDownloadBytes) {
                                    fail.Error = "Release download exceeds maximum allowed size.";
                                    return fail;
                                }
                                await dst.WriteAsync(buffer, 0, n, cancellationToken).ConfigureAwait(false);
                                if (progress != null && totalBytes.HasValue && totalBytes.Value > 0)
                                    progress.Report(Math.Min(1.0, (double)readTotal / totalBytes.Value));
                            }
                        }
                    } finally {
                        resp?.Dispose();
                    }
                    var res = await InstallFromZipAsync(tempZip, fullRoot, expectedZipSha256, minimumRelease, cancellationToken).ConfigureAwait(false);
                    res.Source = zipUrl;
                    return res;
                } catch (OperationCanceledException) {
                    throw;
                } catch (Exception ex) {
                    fail.Error = "Release download/install failed: " + ex.Message;
                    return fail;
                } finally {
                    TryDeleteFile(tempZip);
                }
            }
        }

        internal static Task<WindowsEngineInstallResult> InstallFromZipAsync(
            string zipPath,
            string installRoot,
            string expectedZipSha256 = null,
            string minimumRelease = null,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() => InstallFromZipCore(zipPath, installRoot, expectedZipSha256, minimumRelease, cancellationToken), cancellationToken);
        }

        static WindowsEngineInstallResult InstallFromZipCore(
            string zipPath,
            string installRoot,
            string expectedZipSha256,
            string minimumRelease,
            CancellationToken ct)
        {
            var res = new WindowsEngineInstallResult { Source = zipPath ?? "" };
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) {
                res.Error = "Release ZIP file does not exist.";
                return res;
            }
            if (string.IsNullOrWhiteSpace(installRoot)) {
                res.Error = "Install root directory is required.";
                return res;
            }

            string wantSha = null;
            if (!string.IsNullOrWhiteSpace(expectedZipSha256)) {
                wantSha = expectedZipSha256.Trim().ToLowerInvariant();
                if (!Hex64Pattern.IsMatch(wantSha)) {
                    res.Error = "Expected ZIP SHA-256 must be a 64-character hexadecimal string.";
                    return res;
                }
            }

            string fullRoot = Path.GetFullPath(installRoot);
            Directory.CreateDirectory(fullRoot);
            string stagingDir = Path.Combine(fullRoot, ".staging-" + Guid.NewGuid().ToString("N"));
            string backupDir = null;

            try {
                Directory.CreateDirectory(stagingDir);

                // 1. Open ZIP once across SHA-256 verification and extraction (prevents TOCTOU swap).
                using (var zipStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (wantSha != null) {
                        string got;
                        using (var sha = SHA256.Create())
                            got = BitConverter.ToString(sha.ComputeHash(zipStream)).Replace("-", "").ToLowerInvariant();
                        if (!string.Equals(got, wantSha, StringComparison.Ordinal)) {
                            res.Error = "ZIP archive SHA-256 mismatch (expected " + wantSha + ", got " + got + ").";
                            return res;
                        }
                        zipStream.Position = 0;
                    }
                    if (!ExtractZipSafely(zipStream, stagingDir, ct, out string extractErr)) {
                        res.Error = extractErr;
                        return res;
                    }
                }

                // 2. Locate single package root containing manifest.json.
                if (!LocatePackageRoot(stagingDir, out string pkgRoot, out string rootErr)) {
                    res.Error = rootErr;
                    return res;
                }

                // 3. Verify manifest.json version, minimum release, and binaries hashes.
                string manifestPath = Path.Combine(pkgRoot, "manifest.json");
                if (new FileInfo(manifestPath).Length > MaxManifestBytes) {
                    res.Error = "Release manifest.json exceeds maximum allowed size.";
                    return res;
                }
                string minRel = string.IsNullOrWhiteSpace(minimumRelease)
                    ? ArcaneReleaseVersion.RecommendedEngineRelease
                    : minimumRelease.Trim();
                if (!ArcaneReleaseVersion.VerifyReleaseManifestFile(pkgRoot, manifestPath, out string releaseTag, out string manifestErr, minRel)) {
                    res.Error = "Manifest verification failed: " + manifestErr;
                    return res;
                }

                object manifestObj = Json.Read(File.ReadAllText(manifestPath, Encoding.UTF8));
                string targetArch = NormalizeTargetArch(manifestObj);
                if (!SafeTokenPattern.IsMatch(releaseTag) || !SafeTokenPattern.IsMatch(targetArch)) {
                    res.Error = "Manifest release tag or target arch contains unsafe path characters.";
                    return res;
                }

                // 4. Verify EVERY entry in SHA256SUMS.txt AND ensure zero unlisted rogue files exist.
                if (!VerifySha256SumsStrict(pkgRoot, ct, out int verifiedCount, out string sumsErr)) {
                    res.Error = sumsErr;
                    return res;
                }

                // 5. Validate bin/ runtime DLLs (fail-closed on missing, 0-byte, missing tokenizer, or mixed UR DLLs).
                string stagedBin = Path.Combine(pkgRoot, "bin");
                var validation = WindowsEngineRuntime.ValidateEngineDirectory(stagedBin, requireTokenizer: true);
                if (!validation.Valid) {
                    res.Error = "Engine runtime validation failed: " + validation.Error;
                    return res;
                }
                if (validation.Warnings != null && validation.Warnings.Length > 0) {
                    res.Error = "Engine runtime validation failed (mixed or stale runtime DLLs): " + string.Join("; ", validation.Warnings);
                    return res;
                }

                if (!VerifyRequiredServerModules(pkgRoot, manifestObj, out string serveErr)) {
                    res.Error = serveErr;
                    return res;
                }
                string stagedServer = Path.Combine(pkgRoot, "serve", "universal_server.py");

                ct.ThrowIfCancellationRequested();

                // 6. Atomic promotion to <installRoot>\<tag>-<arch> without clobbering existing install on failure.
                string folderName = releaseTag.EndsWith("-" + targetArch, StringComparison.OrdinalIgnoreCase)
                    ? releaseTag
                    : releaseTag + "-" + targetArch;
                string finalDir = Path.GetFullPath(Path.Combine(fullRoot, folderName));
                string rootPrefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (!finalDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) {
                    res.Error = "Resolved install directory escapes install root.";
                    return res;
                }

                if (Directory.Exists(finalDir)) {
                    if ((File.GetAttributes(finalDir) & FileAttributes.ReparsePoint) != 0) {
                        res.Error = "Refusing to replace reparse point / linked install directory.";
                        return res;
                    }
                    backupDir = Path.Combine(fullRoot, ".backup-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(finalDir, backupDir);
                }

                try {
                    Directory.Move(pkgRoot, finalDir);
                } catch (Exception moveEx) {
                    if (backupDir != null && Directory.Exists(backupDir) && !Directory.Exists(finalDir)) {
                        try { Directory.Move(backupDir, finalDir); } catch { }
                    }
                    res.Error = "Atomic promotion to '" + finalDir + "' failed: " + moveEx.Message;
                    return res;
                }

                if (backupDir != null)
                    TryDeleteDirectory(backupDir);

                string finalBin = Path.Combine(finalDir, "bin");
                var finalVal = WindowsEngineRuntime.ValidateEngineDirectory(finalBin, requireTokenizer: true);
                if (!finalVal.Valid) {
                    res.Error = "Post-install engine runtime validation failed: " + finalVal.Error;
                    return res;
                }
                res.Success = true;
                res.InstallDirectory = finalDir;
                res.BinDirectory = finalBin;
                res.EngineExecutable = finalVal.EngineExecutable;
                res.TokenizerExecutable = finalVal.TokenizerExecutable;
                res.UniversalServerScript = Path.Combine(finalDir, "serve", "universal_server.py");
                res.ReleaseTag = releaseTag;
                res.TargetArch = targetArch;
                res.OneApiLayout = finalVal.OneApiLayout;
                res.VerifiedFileCount = verifiedCount;
                return res;
            } catch (OperationCanceledException) {
                throw;
            } catch (InvalidDataException ex) {
                res.Error = "Corrupt or invalid ZIP archive: " + ex.Message;
                return res;
            } catch (Exception ex) {
                res.Error = "Windows engine install failed: " + ex.Message;
                return res;
            } finally {
                TryDeleteDirectory(stagingDir);
            }
        }

        static bool ExtractZipSafely(Stream zipStream, string stagingDir, CancellationToken ct, out string error)
        {
            error = null;
            string stagingFull = Path.GetFullPath(stagingDir);
            string stagingPrefix = stagingFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalWritten = 0;

            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true)) {
                if (archive.Entries.Count == 0) {
                    error = "ZIP archive is empty.";
                    return false;
                }
                if (archive.Entries.Count > MaxArchiveEntries) {
                    error = "ZIP archive contains too many entries.";
                    return false;
                }
                foreach (var entry in archive.Entries) {
                    ct.ThrowIfCancellationRequested();
                    string rawName = entry.FullName;
                    if (string.IsNullOrWhiteSpace(rawName)) {
                        error = "ZIP archive contains an empty entry path.";
                        return false;
                    }
                    if (!TryValidateSafeRelativePath(rawName, allowTrailingSlash: true, out string normalizedRel, out bool isDir, out string pathErr)) {
                        error = "Rejected unsafe ZIP entry '" + rawName + "': " + pathErr;
                        return false;
                    }
                    if (isDir) {
                        if (!string.IsNullOrEmpty(normalizedRel)) {
                            string dirPath = Path.GetFullPath(Path.Combine(stagingFull, normalizedRel));
                            if (!dirPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase)) {
                                error = "Zip-slip directory traversal blocked: '" + rawName + "'.";
                                return false;
                            }
                            Directory.CreateDirectory(dirPath);
                        }
                        continue;
                    }

                    if (entry.Length < 0 || entry.Length > MaxSingleEntryBytes ||
                        entry.Length > MaxTotalExtractedBytes - totalWritten) {
                        error = "ZIP archive entry exceeds extraction size limit: '" + rawName + "'.";
                        return false;
                    }

                    string destPath = Path.GetFullPath(Path.Combine(stagingFull, normalizedRel));
                    if (!destPath.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase)) {
                        error = "Zip-slip path traversal blocked: '" + rawName + "'.";
                        return false;
                    }
                    if (!seenFiles.Add(destPath)) {
                        error = "Duplicate file entry in ZIP archive: '" + rawName + "'.";
                        return false;
                    }

                    string parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    long entryWritten = 0;
                    using (var src = entry.Open())
                    using (var dst = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920)) {
                        var buffer = new byte[81920];
                        int n;
                        while ((n = src.Read(buffer, 0, buffer.Length)) > 0) {
                            ct.ThrowIfCancellationRequested();
                            entryWritten += n;
                            totalWritten += n;
                            if (entryWritten > MaxSingleEntryBytes || totalWritten > MaxTotalExtractedBytes) {
                                error = "ZIP archive exceeded extraction size limit while reading '" + rawName + "'.";
                                return false;
                            }
                            dst.Write(buffer, 0, n);
                        }
                    }
                }
            }

            if (seenFiles.Count == 0) {
                error = "ZIP archive contains no files.";
                return false;
            }
            return true;
        }

        static bool TryValidateSafeRelativePath(
            string rawPath,
            bool allowTrailingSlash,
            out string normalizedWindowsRel,
            out bool isDirectory,
            out string error)
        {
            normalizedWindowsRel = null;
            isDirectory = false;
            error = null;

            if (string.IsNullOrWhiteSpace(rawPath)) {
                error = "path is empty";
                return false;
            }
            foreach (char ch in rawPath) {
                if (ch < 0x20 || ch == '\0') {
                    error = "control character in path";
                    return false;
                }
            }

            if (rawPath.StartsWith("/") || rawPath.StartsWith("\\")) {
                error = "rooted path is forbidden";
                return false;
            }
            if (rawPath.Length >= 2 && rawPath[1] == ':') {
                error = "drive-qualified path is forbidden";
                return false;
            }
            if (rawPath.IndexOf(':') >= 0) {
                error = "alternate data stream / colon in path is forbidden";
                return false;
            }

            isDirectory = allowTrailingSlash && (rawPath.EndsWith("/") || rawPath.EndsWith("\\"));
            string[] rawParts = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            var cleanParts = new List<string>();
            for (int i = 0; i < rawParts.Length; i++) {
                string seg = rawParts[i];
                if (seg.Length == 0) {
                    if (isDirectory && i == rawParts.Length - 1) continue;
                    error = "empty path segment";
                    return false;
                }
                if (seg == "." || seg == "..") {
                    error = "dot-segment traversal ('" + seg + "') is forbidden";
                    return false;
                }
                if (seg.EndsWith(".") || seg.EndsWith(" ")) {
                    error = "trailing dot or space in segment ('" + seg + "') is forbidden";
                    return false;
                }
                if (ReservedDeviceNamePattern.IsMatch(seg)) {
                    error = "reserved Windows device name ('" + seg + "') is forbidden";
                    return false;
                }
                foreach (char c in seg) {
                    if (InvalidSegmentChars.Contains(c)) {
                        error = "invalid Windows filename character in segment ('" + seg + "')";
                        return false;
                    }
                }
                cleanParts.Add(seg);
            }

            if (!isDirectory && cleanParts.Count == 0) {
                error = "path is empty";
                return false;
            }
            normalizedWindowsRel = string.Join(Path.DirectorySeparatorChar.ToString(), cleanParts);
            return true;
        }

        static bool LocatePackageRoot(string stagingDir, out string pkgRoot, out string error)
        {
            pkgRoot = null;
            error = null;
            string topManifest = Path.Combine(stagingDir, "manifest.json");
            if (File.Exists(topManifest)) {
                pkgRoot = stagingDir;
                return true;
            }

            string[] topFiles = Directory.GetFiles(stagingDir);
            string[] topDirs = Directory.GetDirectories(stagingDir);
            if (topFiles.Length == 0 && topDirs.Length == 1) {
                string nestedManifest = Path.Combine(topDirs[0], "manifest.json");
                if (File.Exists(nestedManifest)) {
                    pkgRoot = topDirs[0];
                    return true;
                }
            }

            error = "Release ZIP must contain manifest.json at the archive root or inside a single top-level directory.";
            return false;
        }

        static string NormalizeTargetArch(object manifestObj)
        {
            string raw = Json.Str(manifestObj, "gpu_target_name");
            if (string.IsNullOrWhiteSpace(raw)) {
                raw = Json.Str(manifestObj, "gpu_target");
                if (!string.IsNullOrWhiteSpace(raw) && raw.StartsWith("intel_gpu_", StringComparison.OrdinalIgnoreCase))
                    raw = raw.Substring("intel_gpu_".Length);
            }
            if (string.IsNullOrWhiteSpace(raw))
                raw = "universal";
            return raw.Trim().ToLowerInvariant();
        }

        static bool VerifySha256SumsStrict(string pkgRoot, CancellationToken ct, out int verifiedCount, out string error)
        {
            verifiedCount = 0;
            error = null;
            string sumsPath = Path.Combine(pkgRoot, "SHA256SUMS.txt");
            if (!File.Exists(sumsPath)) {
                error = "Release bundle is missing SHA256SUMS.txt.";
                return false;
            }
            if (new FileInfo(sumsPath).Length > MaxSha256SumsBytes) {
                error = "SHA256SUMS.txt exceeds maximum allowed size.";
                return false;
            }

            string rootFull = Path.GetFullPath(pkgRoot);
            string rootPrefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            string[] lines = File.ReadAllLines(sumsPath, Encoding.UTF8);
            var verifiedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rawLine in lines) {
                ct.ThrowIfCancellationRequested();
                string line = rawLine.Trim();
                if (line.Length == 0) continue;

                var match = Sha256LinePattern.Match(line);
                if (!match.Success) {
                    error = "Malformed line in SHA256SUMS.txt: '" + line + "'.";
                    return false;
                }

                string expected = match.Groups[1].Value.ToLowerInvariant();
                string relRaw = match.Groups[2].Value.Trim();
                if (!TryValidateSafeRelativePath(relRaw, allowTrailingSlash: false, out string relWin, out _, out string pathErr)) {
                    error = "Unsafe path in SHA256SUMS.txt ('" + relRaw + "'): " + pathErr;
                    return false;
                }

                string candidate = Path.GetFullPath(Path.Combine(rootFull, relWin));
                if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) {
                    error = "SHA256SUMS.txt entry escapes package root: '" + relRaw + "'.";
                    return false;
                }
                if (!verifiedPaths.Add(candidate)) {
                    error = "Duplicate entry in SHA256SUMS.txt: '" + relRaw + "'.";
                    return false;
                }
                if (!File.Exists(candidate)) {
                    error = "File listed in SHA256SUMS.txt is missing: '" + relRaw + "'.";
                    return false;
                }

                string actual = ComputeFileSha256(candidate);
                if (!string.Equals(actual, expected, StringComparison.Ordinal)) {
                    error = "SHA-256 mismatch for '" + relRaw + "' (expected " + expected + ", got " + actual + ").";
                    return false;
                }
                verifiedCount++;
            }

            if (verifiedCount == 0) {
                error = "SHA256SUMS.txt contains no file checksums.";
                return false;
            }

            // Reject any extracted file not covered by SHA256SUMS.txt (other than SHA256SUMS.txt itself).
            string sumsFull = Path.GetFullPath(sumsPath);
            foreach (string file in Directory.GetFiles(rootFull, "*", SearchOption.AllDirectories)) {
                string full = Path.GetFullPath(file);
                if (string.Equals(full, sumsFull, StringComparison.OrdinalIgnoreCase)) continue;
                if (!verifiedPaths.Contains(full)) {
                    string relUnlisted = full.Substring(rootPrefix.Length).Replace('\\', '/');
                    error = "Unverified file found in release bundle (missing from SHA256SUMS.txt): '" + relUnlisted + "'.";
                    return false;
                }
            }

            return true;
        }

        static void TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static void TryDeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }
    }
}
