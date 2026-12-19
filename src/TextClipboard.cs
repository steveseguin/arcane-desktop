using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ArcaneDesktop
{
    // Publish the Unicode bytes immediately. OLE delayed rendering can block the
    // UI thread when a remote clipboard viewer asks that same thread for data.
    internal static class TextClipboard
    {
        const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2, GMEM_ZEROINIT = 0x40;
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr memory);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);

        internal static bool TryCopy(Window owner, Func<string> source)
        {
            // Resolve the source here too. A share or connection may have closed since the button appeared.
            try {
                string text = source();
                if (string.IsNullOrEmpty(text) || text.IndexOf('\0') >= 0) return false;
                var handle = new WindowInteropHelper(owner).Handle;
                return handle != IntPtr.Zero && Write(handle,text);
            } catch (Exception) { return false; }
        }

        static bool Write(IntPtr owner, string text)
        {
            var size = checked((uint)(text.Length + 1) * sizeof(char));
            var memory = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)size);
            if (memory == IntPtr.Zero) return false;
            try {
                var buffer = GlobalLock(memory);
                if (buffer == IntPtr.Zero) return false;
                try { Marshal.Copy(text.ToCharArray(),0,buffer,text.Length); }
                finally { GlobalUnlock(memory); }

                if (!OpenClipboard(owner)) return false;
                try {
                    if (!EmptyClipboard() || SetClipboardData(CF_UNICODETEXT,memory) == IntPtr.Zero) return false;
                    memory = IntPtr.Zero; // Windows owns it after SetClipboardData succeeds.
                    return true;
                } finally { CloseClipboard(); }
            } finally { if (memory != IntPtr.Zero) GlobalFree(memory); }
        }
    }
}
