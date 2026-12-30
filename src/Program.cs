using System;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

[assembly: AssemblyTitle("Arcane Desktop")]
[assembly: AssemblyProduct("Arcane Desktop")]
[assembly: AssemblyVersion("0.13.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace ArcaneDesktop
{
    internal static class Program
    {
        internal static string ApplyLaunchOptions(Preferences settings, string[] args)
        {
            string model = null;
            for (int i = 0; i < args.Length; i += 2) {
                if (i + 1 >= args.Length || (args[i] != "--engine" && args[i] != "--model" && args[i] != "--context"))
                    throw new ArgumentException("Usage: ArcaneDesktop.exe [--software-rendering] [--engine arcane.exe] [--model model.gguf] [--context tokens] or ArcaneDesktop.exe [--software-rendering] --tray");
                if (args[i] == "--context") {
                    if (!int.TryParse(args[i + 1], out var size) || Array.IndexOf(Preferences.Contexts, size) < 0)
                        throw new ArgumentException("Choose a context size from " + string.Join(", ", Preferences.Contexts) + ".");
                    settings.Context = size;
                } else if (args[i] == "--engine") settings.Engine = Path.GetFullPath(args[i + 1]);
                else model = Path.GetFullPath(args[i + 1]);
            }
            return model;
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length>0 && args[0].StartsWith("chrome-extension://",StringComparison.Ordinal))
                return TabInspector.Run(args);
            if (args.Length==1 && args[0]=="--arcane-mcp") return McpAdapter.MainLoop(McpPipe.Name);
            try {
                bool software = Array.IndexOf(args, "--software-rendering") >= 0;
                RenderFallback.Configure(software);
                if (software) args = Array.FindAll(args, arg => arg != "--software-rendering");
                var app = new Application();
                var settings = new Preferences(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Arcane Desktop", "settings.txt"));
                bool tray = args.Length == 1 && args[0] == "--tray";
                var model = tray ? null : ApplyLaunchOptions(settings, args);
                var chat = new ChatWindow(settings);
                bool initialized = false;
                chat.Window.Loaded += async (_, e) => {
                    if (initialized) return;
                    initialized = true;
                    chat.StartServices(tray);
                    if (model != null) await chat.OpenModel(model);
                };
                return app.Run(chat.Window);
            } catch (Exception ex) {
                MessageBox.Show(ex.GetBaseException().Message, "Arcane Desktop", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }

    // Build hints only. The live worker still has to advertise image support.
    internal readonly struct EngineProfile
    {
        internal readonly string Edition;
        internal readonly bool GemmaVision, Muse, MuseVision;
        internal EngineProfile(string edition, object metadata = null)
        {
            Edition = edition;
            GemmaVision = Json.Flag(metadata, "gemma4uv");
            Muse = Json.Flag(metadata, "muse_glimmer");
            MuseVision = edition == "xe-lpg" && Muse && Json.Flag(metadata, "muse_vision");
        }

        internal bool AllowsProjector(string family) => Edition != Preferences.LegacyLpg &&
            (Edition != "xe-lpg" || family == "lfm2" || (family == "gemma4" && GemmaVision) ||
             (family == "muse-glimmer" && MuseVision));
    }

    // Keep model names and all conversation data out of the preferences file.
    internal sealed class Preferences
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ArcaneEngine";
        internal static readonly int[] Contexts = { 1024, 2048, 4096, 8192, 16384, 32768 };
        internal static readonly int[] Limits = { 128, 256, 512, 1024, 2048, 4096, 8192 };
        internal const int DefaultLimit = 512;
        internal const int DefaultContext = 32768;
        internal int Card, Context = DefaultContext, Limit = DefaultLimit;
        internal bool AutoCompact = true;
        internal string Engine = "";
        internal string Installed, Description, Target;
        string installedVersion;
        internal string Edition => string.Equals(Engine, Installed, StringComparison.OrdinalIgnoreCase) ? Target : null;
        internal const string LegacyLpg = "xe-lpg-0.1.0";
        internal bool TextOnly(string exe) => string.Equals(exe,Installed,StringComparison.OrdinalIgnoreCase)
            && Target=="xe-lpg" && installedVersion=="0.1.0";
        internal EngineProfile ModelTarget {
            get {
                if (TextOnly(Engine)) return new EngineProfile(LegacyLpg);
                if (!IsEngine(Engine)) return new EngineProfile(Edition);
                var path=Path.Combine(Path.GetDirectoryName(Engine),"arcane-build-provenance.json");
                try {
                    if (File.Exists(path) && new FileInfo(path).Length<=4096) {
                        var metadata = Json.Read(File.ReadAllText(path));
                        return new EngineProfile(Edition ?? (Json.Flag(metadata,"xe_lpg") ? "xe-lpg" : null), metadata);
                    }
                } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                return new EngineProfile(Edition);
            }
        }
        readonly string file, uninstallKey;
        internal bool RealProfile => uninstallKey == UninstallKey;
        internal string HistoryPath => Path.ChangeExtension(file, ".chats");
        internal string CreationsRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Arcane Creations");
        internal string ServicePath => Path.ChangeExtension(file, ".services");
        internal string CompactPath => Path.ChangeExtension(file, ".compact");

        internal void RefreshInstallation()
        {
            bool useInstalled = !IsEngine(Engine) || Engine == Installed;
            Installed = Description = Target = installedVersion = null;
            using (var key = Registry.CurrentUser.OpenSubKey(uninstallKey)) {
                var dir = key?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrEmpty(dir)) {
                    var exe = Path.Combine(dir, "arcane.exe");
                    if (File.Exists(exe)) {
                        Installed = exe;
                        Target = key.GetValue("Target") as string;
                        installedVersion = key.GetValue("DisplayVersion") as string;
                        Description = "Arcane " + installedVersion + " · " + Target;
                    }
                }
            }
            if (useInstalled) Engine = Installed ?? "";
        }

        internal Preferences(string path, string uninstallKey = UninstallKey)
        {
            this.uninstallKey = uninstallKey;
            file = path;
            RefreshInstallation();
            try {
                if (File.Exists(CompactPath) && bool.TryParse(File.ReadAllText(CompactPath),out var enabled))
                    AutoCompact = enabled;
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try {
                if (!File.Exists(file)) return;
                var lines = File.ReadAllLines(file);
                if (lines.Length != 4) return;
                if (IsEngine(lines[0])) Engine = lines[0];
                if (int.TryParse(lines[1], out var card) && card >= 0) Card = card;
                if (int.TryParse(lines[2], out var ctx) && Array.IndexOf(Contexts, ctx) >= 0) Context = ctx;
                if (int.TryParse(lines[3], out var limit) && Array.IndexOf(Limits, limit) >= 0) Limit = limit;
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static bool IsEngine(string path)
        {
            if (!File.Exists(path)) return false;
            var name = Path.GetFileName(path);
            return name.Equals("arcane.exe", StringComparison.OrdinalIgnoreCase)
                || name.Equals("b70_engine.exe", StringComparison.OrdinalIgnoreCase);
        }

        internal void Save(string engine, int card, int context, int limit)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, new[] {engine, card.ToString(), context.ToString(), limit.ToString()});
            Engine = engine;
            Card = card;
            Context = context;
            Limit = limit;
        }

        // Applying chat options must never persist a temporary --engine path or session settings.
        internal void SaveAutoCompact(bool enabled)
        {
            if (enabled == AutoCompact) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(CompactPath,enabled.ToString());
            AutoCompact = enabled;
        }
    }
}
