using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace ArcaneDesktop
{
    internal static class RenderFallback
    {
        static bool automatic;

        internal static string Mode => automatic ? "software (automatic fallback)" :
            RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly ? "software (requested)" :
            RenderCapability.Tier >> 16 == 0 ? "software" : "hardware";

        // A headless PC can have an active desktop adapter but no monitor. WPF can
        // present a blank hardware window in that session. Decide before creating
        // the first window, without reading any screen pixels.
        internal static void Configure(bool requested)
        {
            automatic = !requested && !HasMonitor(ActiveDevices);
            if (requested || automatic)
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        internal static bool HasMonitor(Func<string, IEnumerable<string>> activeDevices)
        {
            foreach (string adapter in activeDevices(null))
                foreach (string monitor in activeDevices(adapter)) return true;
            return false;
        }

        // With a null parent Windows lists display adapters. With an adapter name
        // it lists that adapter's monitors. Bit 0 indicates an active device in both.
        static IEnumerable<string> ActiveDevices(string parent)
        {
            const int active = 1, mirror = 8;
            var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
            for (int index = 0; EnumDisplayDevices(parent, index, ref device, 0); index++)
                if ((device.Flags & (active | mirror)) == active)
                    yield return device.Name;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
            internal int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Key;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string parent, int index, ref DisplayDevice device, int flags);
    }
}
