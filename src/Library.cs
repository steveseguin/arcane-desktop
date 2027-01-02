using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        bool InLibrary => Get<DockPanel>("LibraryPage").Visibility == Visibility.Visible;
        int scan;

        void InitializeLibrary()
        {
            Button("LibraryButton").Click += (_, e) => ShowLibrary(true);
            Button("Back").Click += (_, e) => ShowLibrary(false);
            Button("CancelFetch").Click += (_, e) => Stop();
            Button("ToDownloads").Click += (_, e) => Get<ScrollViewer>("Library").ScrollToBottom();
            Button("Rescan").Click += async (_, e) => await Scan();
            Button("Configure").Click += (_, e) => Settings(true);
            Button("UsePortable").Click += (_, e) => {
                Settings(true);
                Button("Browse").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            Button("Releases").Click += (_, e) => {
                try { Process.Start(new ProcessStartInfo("https://neural.download/windows/") { UseShellExecute = true }); }
                catch (Exception ex) { Notice(ex.Message); }
            };
            Button("TestGpu").Click += async (_, e) => { ShowLibrary(false); await Run(null, true); };
            Label("ModelFolder").Text = "Saved to " + Catalog.Folder;
            Label("ModelFolder").ToolTip = Catalog.Folder;
        }

        internal void ShowLibrary(bool show)
        {
            if (show) FullWindow();
            Get<DockPanel>("GalleryPage").Visibility = Visibility.Collapsed;
            Button("CreationsButton").Foreground = Brush("Ink");
            Get<DockPanel>("LibraryPage").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("Composer").Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Get<ScrollViewer>("Scroll").Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Button("LibraryButton").Foreground = Brush(show ? "Violet" : "Ink");
            Refresh();
            if (show) {
                Get<ScrollViewer>("Library").ScrollToTop();
                _ = Scan();
            } else {
                scan++;
                Prompt.Focus();
            }
        }

        sealed class Local
        {
            internal string Path, Detail;
            internal long Length;
            internal bool Warning;
            internal readonly Catalog Match;
            internal Local(string path, EngineProfile edition)
            {
                Path = path;
                Detail = Gguf.Inspect(path, edition, out Warning);
                try { Length = new FileInfo(path).Length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                var name=System.IO.Path.GetFileName(path);
                Match=Catalog.Choices.FirstOrDefault(c=>c.Size==Length && c.FileName.Equals(name,StringComparison.OrdinalIgnoreCase));
            }
        }

        internal async Task Scan()
        {
            int current = ++scan;
            var rows = Get<StackPanel>("LocalRows");
            var choices = Get<StackPanel>("CatalogRows");
            rows.Children.Clear();
            choices.Children.Clear();
            Label("LocalCount").Text = "Looking for local models\u2026";
            Button("Rescan").IsEnabled = false;
            try {
                settings.RefreshInstallation();
                var edition = settings.Edition;
                var target=settings.ModelTarget;
                var selected=model!=null && (browserModel!=null || Engine?.Alive==true) ? model : null;
                bool Selected(Local item) => string.Equals(item.Path,selected,StringComparison.OrdinalIgnoreCase);
                var graphics=Task.Run(Hardware.Discover);
                var files=Task.Run(() => {
                    var paths=Gguf.Find(Gguf.Roots());
                    if (selected!=null && File.Exists(selected))
                        paths=paths.Concat(new[]{selected}).Distinct(StringComparer.OrdinalIgnoreCase);
                    return paths.TakeWhile(_=>Volatile.Read(ref scan)==current).Select(p=>new Local(p,target))
                        .OrderByDescending(Selected).ThenBy(m=>m.Warning).ThenBy(m=>m.Length).ToArray();
                });
                await Task.WhenAll(graphics,files);
                if (closing || current != scan) return;
                var adapters=await graphics;
                var local=await files;
                bool installed = Preferences.IsEngine(settings.Engine);
                Label("EngineSummary").Text = !installed ? "Install the engine to chat on this PC" :
                    selected!=null ? "Choose a model" : "Choose a model to start chatting";
                Label("EngineSummary").ToolTip = settings.Engine;
                var details=Get<Expander>("GpuDetails");
                details.Visibility=adapters.Count>0 || installed ? Visibility.Visible : Visibility.Collapsed;
                details.IsExpanded=adapters.Count>1;
                Label("Adapters").Text = (installed ? (settings.Engine == settings.Installed ? settings.Description : "Portable engine") +
                    "  \u00b7  GPU index "+settings.Card+"\n" : "")+string.Join("\n", adapters.Select(d => d.Details +
                    (adapters.Count > 1 ? "\n" + d.Advice : "")));
                Label("Advice").Text = installed && edition=="xe-lpg" && adapters.Count==1 && adapters[0].Tested &&
                    File.Exists(Path.Combine(Environment.SystemDirectory,"ze_loader.dll")) ?
                    "Start with a small chat model. You can switch later without losing your draft." :
                    Hardware.Guide(adapters, edition)+(installed ? "" : " After installing, choose Refresh.");
                Get<WrapPanel>("GetEngine").Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
                Label("LocalCount").Text = local.Length == 0 ? "No local models found" : "On this PC  \u00b7  " + local.Length;
                if (local.Length == 0)
                    rows.Children.Add(new TextBlock { Text = "Choose a GGUF file above or download a small model below.",
                        TextWrapping = TextWrapping.Wrap, Foreground = Brush("Muted") });
                var suggestion=Hardware.Recommendation(adapters);
                bool starting=selected==null && (suggestion==1 || suggestion==2);
                var starter=Catalog.FindCompactStarter(Catalog.Choices);
                var pick=starting ? Catalog.Choices.FirstOrDefault(c=>local.Any(m=>!m.Warning && m.Match==c)) : null;
                bool First(Local m)=>pick!=null && !m.Warning && m.Match==pick;
                foreach (var item in local.OrderByDescending(First)) {
                    bool recommended=installed && First(item);
                    bool active=installed && Selected(item);
                    var action = Row(rows, item.Match?.Name ?? Path.GetFileNameWithoutExtension(item.Path),
                        (active ? "Selected  \u00b7  " : "") + Size(item.Length) + "  \u00b7  " + item.Detail,
                        active ? "Chat" : item.Warning ? "Review" : "Load", item.Path, item.Warning,recommended);
                    if (!installed) action.Visibility=Visibility.Collapsed;
                    else if (active) action.Click += (_,e) => ShowLibrary(false);
                    else action.Click += async (_, e) => await OpenModel(item.Path);
                }
                foreach (var option in Catalog.Choices) {
                    var match = local.FirstOrDefault(m => m.Match==option);
                    bool start=installed && starting && match==null && pick==null && starter!=null && option==starter;
                    string label = Catalog.DescribeLibraryAction(option, match!=null, start, out bool downloadEnabled, out string suffix);
                    var action = Row(choices, option.Name, Size(option.Size) + "  \u00b7  " + option.Source.Split('/')[0] + suffix,
                        label, option.FileName + suffix, false, start);
                    AutomationProperties.SetAutomationId(action, "Fetch-" + option.FileName);
                    if (!downloadEnabled) action.IsEnabled = false;
                    else action.Click += async (_, e) => await Download(option, action, start);
                }
            } catch (Exception ex) {
                if (!closing && current == scan) Notice("Library scan failed. You can choose a GGUF directly. " + ex.Message);
            } finally {
                if (!closing && current == scan) Refresh();
            }
        }

        static string Size(long bytes) => bytes >= 1073741824 ? (bytes / 1073741824.0).ToString("0.0") + " GiB"
            : Math.Round(bytes / 1048576.0) + " MiB";

        Button Row(StackPanel panel, string name, string subtitle, string action, string tip, bool warn,bool first=false)
        {
            var row = new DockPanel();
            var button = new Button { Content = action, Padding = new Thickness(14,6,14,6),
                FontSize = 13, Margin = new Thickness(12,0,0,0), VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("Violet"), Background = new SolidColorBrush(Color.FromRgb(242,239,255)) };
            AutomationProperties.SetName(button, action + " " + name);
            if (first) {
                button.Style=(Style)Window.FindResource("Primary");
                button.ClearValue(Control.ForegroundProperty);
                button.ClearValue(Control.BackgroundProperty);
            }
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            var details = new StackPanel();
            details.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
            details.Children.Add(new TextBlock { Text = (first ? "Try first  \u00b7  " : "")+subtitle, FontSize = 12, Margin = new Thickness(0,3,0,0),
                TextWrapping = TextWrapping.Wrap, Foreground = warn ? Brushes.SaddleBrown : Brush(first ? "Violet" : "Muted") });
            row.Children.Add(details);
            panel.Children.Add(new Border { Child = row, Background = Brushes.White, BorderBrush = Brush("Line"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(15,10,13,10),
                Margin = new Thickness(0,0,0,6), ToolTip = tip });
            return button;
        }

        async Task Download(Catalog option, Button action,bool start)
        {
            if (Busy) return;
            if (File.Exists(Path.Combine(Catalog.Folder, option.FileName))) {
                Notice("That filename already exists in the download folder. Move it before downloading another copy.");
                return;
            }
            cancel = new CancellationTokenSource();
            var active = cancel;
            action.Content = "Downloading";
            Notice("");
            Get<StackPanel>("LocalRows").IsEnabled = false;
            Get<StackPanel>("CatalogRows").IsEnabled = false;
            Button("CancelFetch").Visibility = Visibility.Visible;
            Refresh("Downloading\u2026");
            var progress = new Progress<int>(n => {
                if (cancel == active) Label("Status").Text = n == 100 ? "Verifying\u2026" : "Downloading " + n + "%";
            });
            string verified=null;
            try {
                verified=await Task.Run(() => option.Fetch(Catalog.Folder, progress, active.Token));
                Notice("Verified " + option.Name + ". Choose Load to start.", true);
            } catch (Exception ex) {
                bool wasCancelled = false;
                try { wasCancelled = active.IsCancellationRequested; } catch (ObjectDisposedException) { wasCancelled = true; }
                Notice(wasCancelled ? "Download cancelled." : "Download failed. " + ex.Message);
            } finally {
                bool wasCancelled = false;
                try { wasCancelled = active.IsCancellationRequested; } catch (ObjectDisposedException) { wasCancelled = true; }
                active.Dispose();
                cancel = null;
                Button("CancelFetch").Visibility = Visibility.Collapsed;
                Get<StackPanel>("LocalRows").IsEnabled = true;
                Get<StackPanel>("CatalogRows").IsEnabled = true;
                Refresh();
                if (closing) Window.Close();
                else if (start && verified!=null && InLibrary && !wasCancelled) await OpenModel(verified);
                else {
                    Get<ScrollViewer>("Library").ScrollToTop();
                    await Scan();
                }
            }
        }
    }
}
