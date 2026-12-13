using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // WMI order is not the order of SYCL devices. Use the worker-reported name after load.
    internal sealed class Hardware
    {
        internal readonly string Name, Driver, Pci;
        internal bool B70 => Regex.IsMatch(Name, @"\bB70\b", RegexOptions.IgnoreCase);
        internal bool Tested => Pci == "7D67";
        // Installer probe exit codes. Avoid choosing a target automatically
        // when Windows lists multiple Intel adapters or reports an unknown GPU.
        internal static int Recommendation(List<Hardware> devices)
        {
            if (devices.Count == 0) return 0;
            if (devices.Count > 1) return 4;
            if (devices[0].B70) return 2;
            return devices[0].Tested ? 1 : 3;
        }

        internal Hardware(string name, string driver, string pci)
        {
            Name = name;
            Driver = string.IsNullOrEmpty(driver) ? "unknown" : driver;
            Pci = pci;
        }

        internal static List<Hardware> Discover()
        {
            var list = new List<Hardware>();
            try {
                using (var query = new ManagementObjectSearcher("SELECT Name, DriverVersion, PNPDeviceID FROM Win32_VideoController"))
                using (var results = query.Get()) {
                    foreach (ManagementObject row in results) using (row) {
                        var match = Regex.Match(row["PNPDeviceID"] as string ?? "",
                            @"^PCI\\VEN_8086&DEV_([A-F0-9]{4})", RegexOptions.IgnoreCase);
                        if (match.Success) list.Add(new Hardware(row["Name"] as string ?? "Intel graphics",
                            row["DriverVersion"] as string, match.Groups[1].Value.ToUpperInvariant()));
                    }
                }
            } catch (ManagementException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            return list;
        }

        internal string Details => Name + "  ·  8086:" + Pci + "  ·  Driver " + Driver;
        internal string Advice => B70 ? "Use the B70 (G31) engine. Windows inference needs hardware validation."
            : Tested ? "Use the experimental Xe-LPG engine for small, dense chat models."
            : "Try the Xe-LPG SIMD engine experimentally. This GPU is unverified. The B70 build targets G31.";

        internal static string Guide(List<Hardware> devices, string edition)
        {
            if (devices.Count == 0)
                return "No Intel adapter detected. Check the Intel graphics driver and Device Manager. You can still browse models.";
            if (devices.Count > 1)
                return "Multiple Intel GPUs detected. Set the Level Zero index in Engine settings. Windows lists adapters in a different order.";
            var gpu = devices[0];
            if (!gpu.B70 && edition == "b70")
                return "The installed B70 engine targets a different GPU. " + gpu.Advice;
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, "ze_loader.dll")))
                return "Level Zero loader missing from System32. Check your Intel driver. " + gpu.Advice;
            return gpu.Advice;
        }
    }
}
