using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    // On some PCs WPF's hardware renderer presents nothing and the window stays one flat
    // colour, for example with no monitor attached and a remote desktop client connected.
    // Compare what the window should draw with what is on screen for it, and move this
    // process to software rendering when the content never arrives.
    internal static class RenderFallback
    {
        internal enum Verdict { Unknown, Drawn, Blank }

        internal const int Cells = 6; // The window is judged in a 6 x 6 grid so covered parts can be skipped.
        const int Edge = 16;          // Rounded corners and the resize border show the desktop behind.
        const int MinContent = 200;   // Pixels that should clearly differ from the flat colour.
        static bool automatic;

        internal static string Mode => automatic ? "software (automatic fallback)" :
            RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly ? "software (requested)" :
            RenderCapability.Tier >> 16 == 0 ? "software" : "hardware";

        // What the last look counted, for the live test.
        internal static string Detail { get; private set; } = "";

        // Three blank looks in a row, about 1.2 seconds, so a slow first frame is not taken for a failure.
        // A window that stays covered is left alone after a minute and checked again when it is next used.
        internal sealed class Tracker
        {
            internal const int MaxLooks = 150;
            int blank, looks;
            internal bool Done { get; private set; }
            internal bool Resting => looks >= MaxLooks;
            internal void Renew() { looks = 0; }

            // True when it is time to switch to software rendering.
            internal bool Next(Verdict verdict)
            {
                if (Done || Resting) return false;
                if (verdict == Verdict.Drawn) { Done = true; return false; }
                blank = verdict == Verdict.Blank ? blank + 1 : 0;
                if (blank >= 3) { Done = true; return true; }
                ++looks;
                return false;
            }
        }

        internal static void Watch(Window window)
        {
            if (RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) return;
            var tracker = new Tracker();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            bool Looking() => !tracker.Done && !tracker.Resting && window.IsVisible && window.WindowState != WindowState.Minimized;
            timer.Tick += (_, e) => {
                if (!Looking()) { timer.Stop(); return; }
                Verdict verdict;
                try { verdict = Look(window); }
                catch (Exception) { verdict = Verdict.Unknown; }
                bool change = tracker.Next(verdict);
                if (tracker.Done || tracker.Resting) timer.Stop();
                if (!change) return;
                // Applies to every open window and to the dialogs opened later.
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                automatic = true;
            };
            void Start() { if (Looking()) timer.Start(); }
            window.IsVisibleChanged += (_, e) => Start();
            window.StateChanged += (_, e) => Start();
            window.Activated += (_, e) => { tracker.Renew(); Start(); };
            window.Closed += (_, e) => timer.Stop();
            Start();
        }

        // Compare the screen where the window sits with a software rendering of its content.
        internal static Verdict Look(Window window)
        {
            Detail = "";
            var source = PresentationSource.FromVisual(window) as HwndSource;
            // No foreground window usually means a locked screen, where a capture shows nothing real.
            if (source == null || source.CompositionTarget == null || GetForegroundWindow() == IntPtr.Zero ||
                !GetClientRect(source.Handle, out RECT client)) return Verdict.Unknown;
            int width = client.Right - 2 * Edge, height = client.Bottom - 2 * Edge;
            if (width < 64 || height < 64) return Verdict.Unknown;
            var origin = new POINT { X = Edge, Y = Edge };
            if (!ClientToScreen(source.Handle, ref origin)) return Verdict.Unknown;
            // A part under another window shows that window, which says nothing about this one.
            var ours = new bool[Cells * Cells];
            int visible = 0;
            for (int i = 0; i < ours.Length; i++) {
                var middle = new POINT { X = origin.X + (i % Cells * 2 + 1) * width / (Cells * 2),
                    Y = origin.Y + (i / Cells * 2 + 1) * height / (Cells * 2) };
                ours[i] = GetAncestor(WindowFromPoint(middle), 2) == source.Handle;
                if (ours[i]) visible++;
            }
            if (visible * 2 < ours.Length) { Detail = visible + " of " + ours.Length + " parts on top"; return Verdict.Unknown; }
            var screen = Capture(origin.X, origin.Y, width, height);
            if (screen == null) return Verdict.Unknown;
            var scale = source.CompositionTarget.TransformToDevice;
            var bitmap = new RenderTargetBitmap(client.Right, client.Bottom, 96 * scale.M11, 96 * scale.M22, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var wanted = new int[width * height];
            bitmap.CopyPixels(new Int32Rect(Edge, Edge, width, height), wanted, width * 4, 0);
            return Judge(screen, wanted, width, ours);
        }

        // Pixels are 0xAARRGGBB, row by row. The screen capture carries no alpha. A blank window shows one
        // flat colour where its content should be. Only the parts marked as ours are counted.
        internal static Verdict Judge(int[] screen, int[] wanted, int width, bool[] ours)
        {
            Detail = "";
            if (screen == null || wanted == null || ours == null || ours.Length != Cells * Cells || width <= 0 ||
                screen.Length == 0 || screen.Length != wanted.Length || screen.Length % width != 0) return Verdict.Unknown;
            int height = screen.Length / width, visible = 0;
            foreach (bool part in ours) if (part) visible++;
            if (visible * 2 < ours.Length) return Verdict.Unknown;
            bool Ours(int x, int y) => ours[y * Cells / height * Cells + x * Cells / width];
            // The flat colour is the most common one on screen. Every third pixel is enough to find it.
            var counts = new Dictionary<int, int>();
            int flat = 0, most = 0;
            for (int y = 0; y < height; y += 3)
                for (int x = y % 2; x < width; x += 3) {
                    if (!Ours(x, y)) continue;
                    int colour = screen[y * width + x] & 0xFFFFFF;
                    counts.TryGetValue(colour, out int count);
                    counts[colour] = ++count;
                    if (count > most) { most = count; flat = colour; }
                }
            int content = 0, missing = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) {
                    int pixel = wanted[y * width + x];
                    if ((pixel >> 24 & 255) != 255 || Distance(pixel, flat) < 96 || !Ours(x, y)) continue;
                    content++;
                    if ((screen[y * width + x] & 0xFFFFFF) == flat) missing++;
                }
            Detail = missing + " of " + content + " content pixels missing, " + visible + " of " + ours.Length + " parts on top";
            if (content < MinContent) return Verdict.Unknown;
            return missing >= content - content / 4 ? Verdict.Blank : missing <= content / 4 ? Verdict.Drawn : Verdict.Unknown;
        }

        static int Distance(int a, int b) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) +
            Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a & 255) - (b & 255));

        static int[] Capture(int x, int y, int width, int height)
        {
            using (var bitmap = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
                using (var canvas = System.Drawing.Graphics.FromImage(bitmap)) {
                    IntPtr from = GetDC(IntPtr.Zero);
                    if (from == IntPtr.Zero) return null;
                    try {
                        IntPtr to = canvas.GetHdc();
                        try { if (!BitBlt(to, 0, 0, width, height, from, x, y, 0x00CC0020)) return null; }
                        finally { canvas.ReleaseHdc(to); }
                    } finally { ReleaseDC(IntPtr.Zero, from); }
                }
                var bits = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, width, height),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                try {
                    var pixels = new int[width * height];
                    Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
                    return pixels;
                } finally { bitmap.UnlockBits(bits); }
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out RECT area);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref POINT point);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr context);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint operation);
    }
}
