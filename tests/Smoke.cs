using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ArcaneDesktop;

internal static partial class Smoke
{
    static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
        Console.WriteLine("PASS " + description);
    }

    static void Snapshot(Window window, string name, int width = 1120, int height = 724)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine("build", name + ".png"))) png.Save(file);
    }

    static void CheckListNavigation(Window win,string list,string back)
    {
        var scroll=(ScrollViewer)win.FindName(list);
        var button=(Button)win.FindName(back);
        Snapshot(win,list.ToLowerInvariant()+"-compact",844,580);
        scroll.ScrollToBottom();
        Snapshot(win,list.ToLowerInvariant()+"-end",844,580);
        Check(scroll.VerticalOffset>0 && button.ActualHeight>0 && !scroll.IsAncestorOf(button) &&
            button.TranslatePoint(new Point(),(UIElement)win.Content).Y>=0 &&
            button.TranslatePoint(new Point(0,button.ActualHeight),scroll).Y<=0,
            list+" keeps Back to chat above the list while scrolling");
    }

    static void CheckEscape()
    {
        var chat=FreshWindow();
        var win=chat.Window;
        win.ShowInTaskbar=win.ShowActivated=false;
        win.Opacity=0;
        win.Show();
        try {
            chat.EditOptions(chat.Options,256);
            var picker=(ComboBox)win.FindName("InputMode");
            var options=(Grid)win.FindName("OptionsOverlay");
            void Escape() {
                var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(win),Environment.TickCount,System.Windows.Input.Key.Escape)
                    {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                picker.RaiseEvent(key);
                if (key.Handled) return;
                key.RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent;
                picker.RaiseEvent(key);
            }
            // Exercise the routed event without opening a popup over the user's desktop.
            System.Windows.Input.KeyEventHandler consume=(_,e)=>e.Handled=true;
            picker.KeyDown+=consume;
            Escape();
            Check(options.Visibility==Visibility.Visible,"Escape handled by a picker leaves the options open");
            picker.KeyDown-=consume;
            Escape();
            Check(options.Visibility==Visibility.Collapsed,"unhandled Escape closes options");
        } finally { win.Close(); }
    }

    // Needs a console. A byte order mark in front of the first line breaks any
    // helper that reads JSON from its input, as paired work does.
    static void CheckPlainInput()
    {
        System.Text.Encoding before;
        try {
            before=Console.InputEncoding;
            Console.InputEncoding=new System.Text.UTF8Encoding(true);
        } catch (IOException) {
            Console.WriteLine("SKIPPED helper input check: no console");
            return;
        }
        try {
            AppConnection.PlainInput();
            var start=new ProcessStartInfo {
                FileName=Path.Combine(Environment.SystemDirectory,"findstr.exe"),Arguments="\"^\"",
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            };
            using (var child=Process.Start(start)) {
                child.StandardInput.BaseStream.Write(new byte[]{(byte)'o',(byte)'k',10},0,3);
                child.StandardInput.Close();
                int first=child.StandardOutput.BaseStream.ReadByte();
                child.WaitForExit();
                Check(first=='o',"a helper's first input line has no byte order mark in a UTF-8 console");
            }
        } finally { Console.InputEncoding=before; }
    }

    static void CheckRenderFallback()
    {
        var none = Array.Empty<string>();
        var adapters = new[] { "intel", "other" };
        Check(!RenderFallback.HasMonitor(parent => none), "no active display selects software rendering");
        Check(!RenderFallback.HasMonitor(parent => parent == null ? adapters : none),
            "active adapters alone do not count as monitors");
        Check(RenderFallback.HasMonitor(parent => parent == null ? adapters :
            parent == "other" ? new[] { "panel" } : none), "a monitor on another adapter keeps the WPF default");
    }

    // Only the explicit paint test reads pixels, from its own two-colour window.
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);

    static async Task CheckLivePaint()
    {
        var bands = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Rows = 1 };
        bands.Children.Add(new Border { Background = Brushes.Red });
        bands.Children.Add(new Border { Background = Brushes.Blue });
        var shown = new Window {
            Width = 160, Height = 80, Content = bands, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true, ShowActivated = false, ShowInTaskbar = false
        };
        try {
            shown.Show();
            var handle = new System.Windows.Interop.WindowInteropHelper(shown).Handle;
            var timer = Stopwatch.StartNew();
            bool painted = false;
            while (!painted && timer.ElapsedMilliseconds < 8000) {
                await Task.Delay(100);
                var scale = PresentationSource.FromVisual(shown).CompositionTarget.TransformToDevice;
                IntPtr dc = GetDC(handle);
                if (dc == IntPtr.Zero) continue;
                try {
                    int y = (int)(40 * scale.M22);
                    // COLORREF stores the red channel in the low byte.
                    painted = GetPixel(dc, (int)(40 * scale.M11), y) == 0x0000FF &&
                        GetPixel(dc, (int)(120 * scale.M11), y) == 0xFF0000;
                } finally { ReleaseDC(handle, dc); }
            }
            Check(painted, "live red and blue bands painted with " + RenderFallback.Mode + " rendering");
        } finally { shown.Close(); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--model") return VisionFixture(args);
        if (args.Length==2 && args[0]=="--mcp-test-adapter") return McpAdapter.MainLoop(args[1]);
        if (args.Length>0 && args[0]=="--observation-pipe-child") return ObservationPipeTests.Child(args);
        if (args.Length == 1 && args[0] == "--render-fallback") RenderFallback.Configure(false);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int result = 1;
        app.Dispatcher.InvokeAsync(async () => {
            try {
                await Run(args);
                result = 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        });
        app.Run();
        return result;
    }

    // The local Qwen fixtures encode each 字 as one token. The old fixed 6,000
    // characters fit in a 32K context and accidentally started real inference.
    static string OversizedPrompt(int context) => new string('字',checked(context+1));

    static void CheckHeader(string file)
    {
        using (var writer = new BinaryWriter(File.Create(file))) {
            void Text(string s) { writer.Write((ulong)s.Length); writer.Write(System.Text.Encoding.ASCII.GetBytes(s)); }
            writer.Write(0x46554747);
            writer.Write(3);
            writer.Write(1UL);
            writer.Write(2UL);
            Text("tokenizer.ggml.tokens");
            writer.Write(9);
            writer.Write(8);
            writer.Write(1UL);
            Text("test");
            Text("general.architecture");
            writer.Write(8);
            Text("qwen2");
            Text("token_embd.weight");
            writer.Write(1);
            writer.Write(32UL);
            writer.Write(6);
            writer.Write(0UL);
        }
        string problem = Gguf.Inspect(file, new EngineProfile(Preferences.LegacyLpg), out bool warn);
        Check(warn && problem.Contains("Q5_0"), "identify mixed Q5_0 embeddings before launching a worker");
        Check(Gguf.Inspect(file,new EngineProfile("xe-lpg"),out warn)=="qwen2" && !warn,"new Xe-LPG handles Q5_0 embeddings");
    }

    static async Task CheckDownloads()
    {
        string dir = Directory.CreateDirectory(Path.GetFullPath("build/download-" + Guid.NewGuid())).FullName;
        string path = Path.Combine(dir, "test.gguf");
        var item = new Catalog("test", "test.gguf", "", 3,
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        try {
            foreach (string bad in new[] { "ab", "abcde", "abd" }) {
                try {
                    await item.Store(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(bad)), dir, null, CancellationToken.None);
                    throw new Exception("Invalid file accepted");
                } catch (InvalidDataException) { }
            }
            var bytes = System.Text.Encoding.ASCII.GetBytes("abc");
            try {
                await item.Store(new MemoryStream(bytes), dir, null, new CancellationToken(true));
                throw new Exception("Cancellation ignored");
            } catch (OperationCanceledException) { }
            Check(!Directory.EnumerateFiles(dir).Any(), "reject wrong size, checksum and cancellation without partial files");
            await item.Store(new MemoryStream(bytes), dir, null, CancellationToken.None);
            Check(File.ReadAllText(path) == "abc", "verified download");
            File.WriteAllText(path, "existing");
            try {
                await item.Store(new MemoryStream(bytes), dir, null, CancellationToken.None);
                throw new Exception("Replaced existing model");
            } catch (IOException) { }
            Check(File.ReadAllText(path) == "existing", "preserve existing files");
            Gguf.Inspect(path, new EngineProfile("xe-lpg"), out bool warn);
            Check(warn && Gguf.Find(new[] {dir, dir}).Single() == path, "bounded scan, deduplication and incomplete GGUF warning");
            CheckHeader(path);
        } finally {
            File.Delete(path);
            Directory.Delete(dir);
        }
    }

    static async Task DesktopChecks()
    {
        var owner = new Window();
        try {
            Check(!TextClipboard.TryCopy(owner, () => throw new ObjectDisposedException("share")) &&
                !TextClipboard.TryCopy(owner, () => null), "unavailable copy sources fail without throwing");
            Check(!TextClipboard.TryCopy(owner, () => "text"), "never empty the clipboard without an owner window");
            new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();
            Check(!TextClipboard.TryCopy(owner, () => "partial\0text"), "reject embedded nulls instead of copying truncated text");
        } finally { owner.Close(); }
        var gpu = new Hardware("Intel Arc Pro B70", "", "0000");
        var lpg = new Hardware("Intel Graphics", "", "7D67");
        var arc = new Hardware("Intel Arc 140V", "", "0000");
        int Probe(params Hardware[] cards) => Hardware.Recommendation(cards.ToList());
        Check(Probe() == 0 && Probe(lpg) == 1 && Probe(gpu) == 2 && Probe(arc) == 3 && Probe(lpg,gpu) == 4,
            "installer distinguishes tested, B70, unknown, multiple and missing Intel devices");
        var dir = Directory.CreateDirectory(Path.GetFullPath("build/check-" + Guid.NewGuid())).FullName;
        var file = Path.Combine(dir,"settings.chats");
        var model = Path.Combine(dir,"Gemma4-12B-Q8_0.gguf");
        string Match(string edition = null) => Gguf.ProjectorFor(model,new EngineProfile(edition),"gemma4");
        var exact = Path.Combine(dir,"mmproj-Gemma4-12B-Q8_0.gguf");
        var f16 = Path.Combine(dir,"mmproj-Gemma4-12B-F16.gguf");
        var other = Path.Combine(dir,"mmproj-Gemma4-12B-Q4_K_M.gguf");
        var museProjector = Path.Combine(dir,"mmproj-Muse-Glimmer-1.5-30B-INT4.gguf");
        try {
            File.WriteAllBytes(f16,new byte[24]);
            Check(Match() == f16 && Match("xe-lpg") == "" && Gguf.ProjectorFor(model,default,"qwen2") == "",
                "pair unique model-matched projector only on compatible engines");
            Check(Gguf.ProjectorFor(model,new EngineProfile("xe-lpg"),"lfm2")==f16 &&
                Gguf.ProjectorFor(model,new EngineProfile(Preferences.LegacyLpg),"lfm2")=="","LFM2-VL projectors require newer Xe-LPG");
            var portable=Path.Combine(dir,"arcane.exe");
            var portableSettings=new Preferences(Path.Combine(dir,"test.txt"),@"Software\ArcaneNoInstallTest") { Engine=portable };
            File.WriteAllBytes(portable,new byte[1]);
            File.WriteAllText(Path.Combine(dir,"arcane-build-provenance.json"),"{\"xe_lpg\":true}");
            var prior = portableSettings.ModelTarget;
            Check(prior.Edition=="xe-lpg" && !prior.Muse && !prior.AllowsProjector("gemma4"),
                "older portable build metadata keeps Gemma text-only");
            File.WriteAllText(Path.Combine(dir,"arcane-build-provenance.json"),
                Json.Write(new {xe_lpg=true, gemma4uv=true, muse_glimmer=true}));
            var current = portableSettings.ModelTarget;
            Check(current.Muse && Gguf.ProjectorFor(model,current,"gemma4")==f16 &&
                !current.AllowsProjector("muse-glimmer") && !current.AllowsProjector("qwen35"),
                "new Xe-LPG build selects a matching Gemma projector and allows Muse text");
            string museModel=Path.Combine(dir,"Muse-Glimmer-1.5-30B-INT4-Q4_K.gguf");
            File.WriteAllBytes(museProjector,new byte[32]);
            Check(Gguf.ProjectorFor(museModel,current,"muse-glimmer")=="",
                "older Xe-LPG workers never auto-pair a Muse projector");
            Check(Gguf.ProjectorFor(museModel,new EngineProfile("b70"),"muse-glimmer")=="" &&
                !new EngineProfile("xe-lpg",Json.Read("{\"muse_vision\":true}")).AllowsProjector("muse-glimmer"),
                "Muse auto-pairing requires a Xe-LPG worker with both model and vision support");
            File.WriteAllText(Path.Combine(dir,"arcane-build-provenance.json"),
                Json.Write(new {xe_lpg=true, gemma4uv=true, muse_glimmer=true, muse_vision=true}));
            var visualMuse = portableSettings.ModelTarget;
            Check(visualMuse.AllowsProjector("muse-glimmer") &&
                Gguf.ProjectorFor(museModel,visualMuse,"muse-glimmer")==museProjector &&
                Gguf.ProjectorFor(museModel.Replace("30B","7B"),visualMuse,"muse-glimmer")=="",
                "Muse vision selects only a matching model and projector");
            bool AutoGemma(int width, int perLayer) {
                using (var w = new BinaryWriter(File.Create(model))) {
                    void Text(string s) { w.Write((ulong)s.Length); w.Write(System.Text.Encoding.ASCII.GetBytes(s)); }
                    w.Write(0x46554747); w.Write(3); w.Write(1UL); w.Write(3UL);
                    Text("general.architecture"); w.Write(8); Text("gemma4");
                    Text("gemma4.embedding_length"); w.Write(4); w.Write(width);
                    Text("gemma4.embedding_length_per_layer_input"); w.Write(4); w.Write(perLayer);
                    Text("token_embd.weight"); w.Write(1); w.Write(32UL); w.Write(8); w.Write(0UL);
                }
                Check(Gguf.Inspect(model, current, out bool warn, out bool pair)=="gemma4" && !warn,
                    "dense Gemma remains available for text");
                return pair;
            }
            Check(AutoGemma(3840,0) && !AutoGemma(2560,256) && !AutoGemma(3840,256) && !AutoGemma(2560,0),
                "only unified 12B auto-pairs on Xe-LPG, including when an E4B projector exists");
            byte[] Token(string piece) => System.Text.Encoding.UTF8.GetBytes(piece);
            Check(Worker.GemmaEndToken(new[] {Token("<turn|>"),Token("<eos>")})==1 &&
                Worker.GemmaEndToken(new[] {Token("<"),Token("eos"),Token(">")})==-1,
                "E4B uses the exact end marker from the vocabulary when special encoding splits it");
            string Visible(string family, params string[] pieces) {
                string text = "";
                var output = Worker.ChatOutput(family, s => text += s);
                foreach (var piece in pieces) output(piece);
                return text;
            }
            Check(Visible("gemma4","<|channel>","thought","\n","private","<channel|>","63")=="63" &&
                Visible("gemma4","63")=="63","Gemma 4 returns only the answer");
            Check(Visible("muse-glimmer"," to","=self","<|message|>","private","<|eom|>","<|start|>",
                "assistant"," to=user","<|message|>","63","<|eom|>","<|start|>","assistant"," to")=="63" &&
                Visible("muse-glimmer","<|message|>","Hello")=="Hello" &&
                Visible("muse-glimmer"," to=tool","<|message|>","private")=="",
                "Muse filters hidden channels, incomplete headers and tool calls");
            File.WriteAllBytes(other,new byte[24]);
            Check(Match() == "", "skip ambiguous projector");
            File.WriteAllBytes(exact,new byte[24]);
            Check(Match() == exact, "prefer exact projector");
            var store = new SavedChats(file);
            Check(store.Load().Count == 0 && !store.Enabled && !File.Exists(file),"history off by default");
            var question = new Turn("user","Private question");
            var answer = new Turn("assistant","Visible answer") { Reasoning="Private reasoning" };
            var image = new Turn("user","Image");
            image.Files.Add(TestImage(new Features { Images=true }));
            var chats = new List<Turn>[] {
                new List<Turn> {question,answer},
                new List<Turn> {image,answer},
                new List<Turn> {new Turn("user","raw"){Raw=true},answer}
            };
            store.Save(chats);
            var second = new SavedChats(file);
            var chat = second.Load().Single();
            Check(chat[0].Text == question.Text && chat[1].Text == answer.Text && chat[1].Reasoning.Length == 0 &&
                !File.ReadAllText(file).Contains(question.Text), "protected text-only history without media, raw turns or reasoning");
            var window = new ChatWindow(new Preferences(Path.Combine(dir,"settings.txt"), @"Software\ArcaneNoInstallTest"));
            Check(((StackPanel)window.Window.FindName("Recent")).Children.Count == 1 &&
                ((CheckBox)window.Window.FindName("SaveChats")).IsChecked == true, "reopen saved chats without auto-sending");
            window.Window.Close();
            store.Save(chats.Take(0));
            Check(new SavedChats(file).Load().Count == 0,"clear saved chats");
            try { second.Save(chats); throw new Exception("stale write accepted"); } catch (IOException) { }
            store.Save(null);
            Check(!File.Exists(file) && !store.Enabled,"remove saved chats on opt out");
            var profile = new ChatWindow(new Preferences(Path.Combine(dir,"settings.txt"), @"Software\ArcaneNoInstallTest"));
            int prompts = 0;
            try {
                profile.SelectChat(chats[0]);
                profile.Branch(answer);
                var toggle = (CheckBox)profile.Window.FindName("SaveChats");
                var provider = (IToggleProvider)new CheckBoxAutomationPeer(toggle).GetPattern(PatternInterface.Toggle);
                bool accept = false;
                profile.ConfirmHistoryChange = text => { prompts++; return accept; };
                async Task Toggle() {
                    provider.Toggle();
                    await System.Windows.Threading.Dispatcher.Yield();
                }
                provider.Toggle();
                Check(prompts == 0 && toggle.IsChecked == false && !File.Exists(file),
                    "accessible opt-in returns before prompting and stays off until confirmed");
                await Toggle();
                Check(prompts == 1 && toggle.IsChecked == false && !File.Exists(file),"cancel repeated opt-in with a single prompt");
                accept = true;
                await Toggle();
                Check(prompts == 2 && toggle.IsChecked == true && new SavedChats(file).Load().Single()[0].Text == question.Text,
                    "accessible history opt-in saves the current chat");
                accept = false;
                provider.Toggle();
                Check(prompts == 2 && toggle.IsChecked == true && File.Exists(file),
                    "accessible opt-out returns before prompting and stays on until confirmed");
                await System.Windows.Threading.Dispatcher.Yield();
                Check(prompts == 3 && toggle.IsChecked == true && File.Exists(file),"cancel accessible history opt-out");
                accept = true;
                using (File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)) await Toggle();
                Check(prompts == 4 && toggle.IsChecked == true && File.Exists(file),"failed history deletion restores the checkbox");
                await Toggle();
                profile.Branch(profile.History.Last());
                Check(prompts == 5 && toggle.IsChecked == false && !File.Exists(file),"accessible opt-out deletes saved chats");
                provider.Toggle();
            } finally { profile.Window.Close(); }
            await System.Windows.Threading.Dispatcher.Yield();
            Check(prompts == 5 && !File.Exists(file),"closing before history confirmation prevents a prompt or write");
        } finally {
            foreach (string name in new[] {file,f16,other,exact,museProjector,Path.Combine(dir,"arcane.exe"),
                Path.Combine(dir,"arcane-build-provenance.json"),model}) File.Delete(name);
            Directory.Delete(dir);
        }
    }

    static void CheckChatPreferences()
    {
        string file = Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt"));
        const string key = @"Software\ArcaneNoInstallTest";
        Check(new Preferences(file,key).Context==32768 && !File.Exists(file),"new local profiles start at 32K without writing settings");
        File.WriteAllLines(file,new[] {"","1","2048","256"});
        var original = File.ReadAllBytes(file);
        var settings = new Preferences(file,key);
        var preview = new Preferences(file,key);
        string selected = Program.ApplyLaunchOptions(preview,new[] {"--model","chat.gguf","--context","32768","--engine","arcane.exe"});
        Check(preview.Context==32768 && preview.Engine==Path.GetFullPath("arcane.exe") &&
            selected==Path.GetFullPath("chat.gguf") && new Preferences(file,key).Context==2048 &&
            original.SequenceEqual(File.ReadAllBytes(file)), "32K startup override leaves saved choices alone");
        foreach (var args in new[] {new[] {"--context"}, new[] {"--context","32769"}, new[] {"--context","large"}}) {
            bool rejected = false;
            try { Program.ApplyLaunchOptions(preview,args); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected && preview.Context==32768,"reject invalid context option " + string.Join(" ",args));
        }
        var chat = new ChatWindow(settings);
        var win = chat.Window;
        var toggle = (CheckBox)win.FindName("AutoCompact");
        var area = (StackPanel)win.FindName("ServerContextArea");
        var field = (TextBox)win.FindName("ServerContext");
        var hint = (TextBlock)win.FindName("ServerContextHint");
        var error = (TextBlock)win.FindName("OptionError");
        void Edit() => chat.EditOptions(chat.Options,256);
        void Cancel() => ((Button)win.FindName("CloseOptions")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try {
            chat.Settings(true);
            var context=(ComboBox)win.FindName("Context");
            var guidance=(TextBlock)win.FindName("LocalContextHint");
            Check(guidance.Text.Contains((2048-256).ToString("N0")),"local settings reserve room for replies");
            context.SelectedItem=32768;
            Check(guidance.Text.Contains((32768-256).ToString("N0")) && guidance.Text.Contains("32K"),"32K settings explain memory and usable context");
            ((ComboBox)win.FindName("Limit")).SelectedItem=8192;
            context.SelectedItem=2048;
            Check(guidance.Text.Contains("fills"),"excessive reply limit is visible");
            chat.Settings(false);
            Check(settings.Context==2048 && settings.Limit==256,"cancel leaves local context alone");
            Edit();
            Check(settings.AutoCompact && toggle.IsChecked == true && toggle.IsEnabled && area.Visibility == Visibility.Collapsed,
                "existing profiles default to automatic compaction with no server estimate locally");
            toggle.IsChecked = false;
            Cancel();
            Check(settings.AutoCompact && !File.Exists(settings.CompactPath),"cancel leaves compaction preferences alone");
            Edit();
            toggle.IsChecked = false;
            chat.ApplyOptions();
            Check(!settings.AutoCompact && !new Preferences(file,key).AutoCompact,"compaction opt-out survives restart");

            chat.Prompt.Text = "Local draft";
            chat.SwitchServer(new ArcaneServer("http://127.0.0.1:8001",new Fixture(),compatible:true) { Model="Test" });
            Edit();
            Check(toggle.IsChecked == false && area.Visibility == Visibility.Visible && field.Text == "Auto" && hint.Text.Contains("8192"),
                "server chats share opt-out and show an estimate for unknown limits");
            toggle.IsChecked = true;
            foreach (var bad in new[] {"","0","-1","1.5","2147483648"}) {
                field.Text = bad;
                chat.ApplyOptions();
                Check(error.Text.Length > 0 && chat.ServerContext == 0 && !settings.AutoCompact,
                    "invalid estimate blocks applying all changes: " + bad);
            }
            field.Text = "12288";
            using (File.Open(settings.CompactPath,FileMode.Open,FileAccess.Read,FileShare.None)) chat.ApplyOptions();
            Check(error.Text.Length > 0 && !settings.AutoCompact && chat.ServerContext == 0,
                "failed preference write leaves current options intact");
            chat.ApplyOptions();
            Edit();
            Check(chat.ServerContext == 12288 && field.Text == "12288" && chat.server.Caps.Context == 0 &&
                new Preferences(file,key).AutoCompact && File.ReadAllBytes(file).SequenceEqual(original),
                "applying a server estimate saves only the compaction preference without changing reported limits or engine settings");
            Cancel();
            chat.SwitchServer(null);
            Check(chat.ServerContext == 0,"disconnect clears the session estimate");
            chat.SwitchServer(new ArcaneServer("https://api.openai.com",new Fixture(),compatible:true) { Model="Test" });
            Edit();
            Check(field.Text == "Auto" && hint.Text.Contains("32768"),"OpenAI has its own automatic estimate");
            field.Text = "4096";
            chat.ApplyOptions();
            Edit();
            field.Text = " auto ";
            chat.ApplyOptions();
            Check(chat.ServerContext == 0 && error.Text == "","Auto clears a manual estimate");
            chat.server.Caps.Context = 4096;
            Edit();
            Check(area.Visibility == Visibility.Collapsed,"reported context size hides the override");
            chat.server.Caps.Context = 0;
            chat.server.Keeper = true;
            Edit();
            Check(area.Visibility == Visibility.Collapsed && !toggle.IsEnabled,"ctxkeeper manages the context independently");
        } finally {
            win.Close();
            File.Delete(settings.CompactPath);
            File.Delete(file);
        }
    }

    static async Task FirstChat(string path)
    {
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")));
        var chat=new ChatWindow(prefs);
        var window=chat.Window;
        Button ButtonFor(string id) => (Button)window.FindName(id);
        try {
            Check(prefs.Installed!=null && prefs.Engine==prefs.Installed,"fresh profile detects installed engine");
            Snapshot(window,"first-start",844,580);
            const string question="What is 2 plus 2? Reply with one number.";
            chat.Prompt.Text=question;
            ButtonFor("Explore").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var rows=(StackPanel)window.FindName("LocalRows");
            for(int i=0;i<400 && rows.Children.Count==0;i++) await Task.Delay(50);
            Snapshot(window,"first-model",844,580);
            var selected=rows.Children.OfType<Border>().First(item=>string.Equals((string)item.ToolTip,
                Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase));
            var load=((DockPanel)selected.Child).Children.OfType<Button>().Single();
            Check(load.Visibility==Visibility.Visible && (string)load.Content=="Load","library model offers Load");
            load.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<900 && ((TextBlock)window.FindName("Status")).Text!="Ready";i++) await Task.Delay(100);
            Check(chat.Engine?.Alive==true && chat.Prompt.Text==question && chat.History.Count==0,
                "selecting a model keeps the first question unsent");
            await chat.Send();
            Check(chat.History.Count==2 && chat.History.Last().Text.Contains("4"),"first chat gets the answer from "+chat.Engine.Device);
            Snapshot(window,"first-answer",844,580);
        } finally { chat.Unload(); window.Close(); }
    }

    static async Task Run(string[] args)
    {
        if (args.Length==3 && args[0]=="--local-document") {
            await LocalDocument(args[1],args[2]);
            return;
        }
        if (args.Length==5 && args[0]=="--local-handoff") {
            await LocalHandoff(args);
            return;
        }
        if (args.Length==3 && (args[0]=="--local-latency" || args[0]=="--local-image-latency" ||
            args[0]=="--local-context" || args[0]=="--local-context-32k")) {
            int context = args[0]=="--local-context-32k" ? 32768 : args[0]=="--local-context" ? 2048 : 1024;
            await LocalLatency(args[1],args[2],args[0]=="--local-image-latency",context);
            return;
        }
        if (args.Length==3 && args[0]=="--local-controls") { await LocalControlTests.Live(args[1],args[2]); return; }
        if (args.Length==3 && (args[0]=="--local-chat" || args[0]=="--local-vision" ||
            args[0]=="--local-chat-32k" || args[0]=="--local-vision-32k")) {
            await LocalModelCheck(args[1],args[2],args[0].StartsWith("--local-vision",StringComparison.Ordinal),
                args[0].EndsWith("-32k",StringComparison.Ordinal) ? 32768 : 1024);
            return;
        }
        if (args.Length>0 && args[0]=="--revision-benchmark") {
            await RevisionBenchmark(args);
            return;
        }
        if (args.Length==2 && args[0]=="--context-benchmark") {
            await LiveContext(args[1]);
            return;
        }
        if (args.Length>=1 && args[0]=="--creation-benchmark") {
            await CreationBenchmark(args);
            return;
        }
        // Explicit live test only. The regular suite leaves the user's clipboard alone.
        if (args.Length==1 && args[0]=="--clipboard") {
            var clipboardWindow=FreshWindow().Window;
            try {
                new System.Windows.Interop.WindowInteropHelper(clipboardWindow).EnsureHandle();
                var report=(TextBox)clipboardWindow.FindName("DiagnosticReport");
                var copy=(Button)clipboardWindow.FindName("CopyReport");
                var status=(TextBlock)clipboardWindow.FindName("ServiceStatus");
                for (int i=0;i<10;i++) {
                    report.Text="Arcane copy test "+i+"\r\nCafé · 中文 · 🌟";
                    status.Text="";
                    var timer=Stopwatch.StartNew();
                    copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    timer.Stop();
                    await Task.Delay(100);
                    Check(status.Text=="Report copied." && Clipboard.GetText()==report.Text && timer.ElapsedMilliseconds<500,
                        "live Unicode report copy "+i+" in "+timer.ElapsedMilliseconds+" ms");
                }
            } finally { clipboardWindow.Close(); }
            return;
        }
        if (args.Length == 1 && args[0] == "--render-fallback") {
            await CheckLivePaint();
            return;
        }
        if (args.Length>0 && (args[0]=="--control-bench" || args[0]=="--control-bench-luna")) {
            await ControlBenchmark.Run(args);
            return;
        }
        if (args.Length==2 && (args[0]=="--layers" || args[0]=="--layers-luna")) {
            await ControlLayers.CheckPack(Path.GetFullPath(args[1]),args[0]=="--layers-luna");
            return;
        }
        if (args.Length==2 && (args[0]=="--visual" || args[0]=="--visual-luna")) {
            await ControlPairDialog.CheckPack(Path.GetFullPath(args[1]),args[0]=="--visual-luna");
            return;
        }
        if (args.Length==2 && (args[0]=="--pair" || args[0]=="--pair-luna")) {
            await ControlPairLive.CheckPack(Path.GetFullPath(args[1]),args[0]=="--pair-luna");
            return;
        }
        if (args.Length==2 && (args[0]=="--context" || args[0]=="--context-luna")) {
            await ControlGoalLive.CheckPack(Path.GetFullPath(args[1]),args[0]=="--context-luna",context:true);
            return;
        }
        if (args.Length==2 && (args[0]=="--goal" || args[0]=="--goal-luna")) {
            await ControlGoalLive.CheckPack(Path.GetFullPath(args[1]),args[0]=="--goal-luna");
            return;
        }
        if (args.Length==2 && (args[0]=="--navigate" || args[0]=="--navigate-luna")) {
            await ControlNavigationLive.CheckPack(Path.GetFullPath(args[1]),args[0]=="--navigate-luna");
            return;
        }
        if (args.Length==2 && args[0]=="--assist-window") {
            await ControlPanelUi(Path.GetFullPath(args[1]));
            return;
        }
        if (args.Length==1 && (args[0]=="--control-speech" || args[0]=="--control-speech-en")) {
            await ControlSpeech(args[0]=="--control-speech-en"); return;
        }
        if (args.Length==2 && (args[0]=="--observe-window" || args[0]=="--observe-browser")) {
            await ObservationUi(Path.GetFullPath(args[1]),args[0]=="--observe-browser");
            return;
        }
        if (args.Length==2 && args[0]=="--first-chat") { await FirstChat(args[1]); return; }
        if ((args.Length==3 || args.Length==4) && (args[0]=="--host" || args[0]=="--host-webrtc")) {
            await QuickPair(args[0]=="--host-webrtc",args[1],args[2],args.Length==4 ? args[3] : null);
            return;
        }
        if (args.Length==1 && (args[0]=="--quick-pair" || args[0]=="--quick-webrtc")) {
            await QuickPair(args[0]=="--quick-webrtc");
            return;
        }
        if (args.Length==1 && args[0]=="--connection-tools") {
            var pack=new PeerPack(Path.GetFullPath("build"));
            await pack.Install(new Progress<string>(Console.WriteLine),System.Threading.CancellationToken.None);
            Check(pack.Ready,"optional private Node, Ninja and WebRTC install");
            return;
        }
        if (args.Length==1 && args[0]=="--fleet") { await FleetTests.Run(); return; }
        if (args.Length==5 && args[0]=="--work") { await WorkWindow(args[1],args[2],args[3],args[4]); return; }
        if (args.Length==3 && args[0]=="--worker-api") {
            var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest") {Engine=args[1]};
            var host=new ChatWindow(prefs);
            try {
                await host.OpenModel(args[2]);
                if (host.Engine?.Alive!=true) throw new Exception("Worker model load failed");
                host.StartApi(new ServiceOptions {Port=FreePort()});
                Console.WriteLine("API "+host.api.Address);
                await Task.Run(()=>Console.ReadLine());
            } finally { host.Window.Close(); }
            return;
        }
        if (args.Length==5 && args[0]=="--agents") { await AgentWindow(args[1],args[2],args[3],args[4]); return; }
        if (args.Length>=1 && args[0]=="--mcp-host") { await McpHost(args);return; }
        if (args.Length==2 && args[0]=="--installed-mcp") {
            var setup=Json.Write(new {mcpServers=new {arcane=new {command=args[1],args=new[]{"--arcane-mcp"}}}});
            using (var client=new AppConnection(AppProfile.Parse("Arcane",setup))) {
                await Task.Run(()=>client.Discover(CancellationToken.None));
                Check(client.Tools.Count==McpTools.Catalog.Count && client.Tools.ContainsKey("arcane_generate"),
                    "MCP discovery in the installed executable with spaces in the path");
            }
            return;
        }
        if (args.Length==1 && args[0]=="--echo-stress") { await EchoStress(); return; }
        if (args.Length==1 && args[0]=="--echo-commands") { await EchoCommands(); return; }
        if (args.Length==2 && args[0]=="--echo-create") { await SaveEchoFixture(args[1]); return; }
        if (args.Length==2 && args[0]=="--echo-create-distractors") { await SaveEchoFixture(args[1],true); return; }
        if (args.Length==2 && args[0]=="--echo-replay") { await ReplayEchoFixture(args[1]); return; }
        if (args.Length==1 && (args[0]=="--echo" || args[0]=="--echo-asr")) {
            await EchoReplay(args[0]=="--echo-asr");
            return;
        }
        if (args.Length==1 && args[0]=="--engagement") {
            await LiveChecks();
            await PairedWorkTests();
            return;
        }
        if (args.Length==2 && args[0]=="--project-voice") { await ProjectVoiceReplay(args[1]); return; }
        if (((args.Length==1 || args.Length==3) && args[0]=="--streaming-asr") ||
            ((args.Length>=4 && args.Length<=6) && (args[0]=="--voice-profile" || args[0]=="--voice-profile-short"))) {
            await CheckStreamingAsr(args);
            return;
        }
        if (args.Length==3 && args[0]=="--voice-timing") { await VoiceTiming(args[1],args[2]); return; }
        if (args.Length==3 && args[0]=="--memory-check") { await MemoryCheck(args[1],args[2]); return; }
        if (args.Length==1 && args[0]=="--docs-mcp") {
            foreach (var url in new[]{"https://learn.microsoft.com/api/mcp","https://developers.openai.com/mcp"}) {
                using (var app=new AppConnection(AppProfile.Parse("Docs",url))) {
                    await app.Discover(CancellationToken.None);
                    Check(app.Tools.Count>0,url+" lists "+app.Tools.Count+" tools");
                }
            }
            return;
        }
        if (args.Length==3 && args[0]=="--ssapp") { await SocialApp(args[1],args[2]); return; }
        if (args.Length==4 && args[0]=="--social-feed") { await PopulatedFeed(args[1],args[2],args[3]); return; }
        if (args.Length==6 && args[0]=="--live-ssapp") { await LiveSocial(args[1],args[2],args[3],args[4],args[5]); return; }
        if (args.Length==5 && args[0]=="--ssapp") { await SocialApp(args[1],args[2],args[3],args[4]); return; }
        if (args.Length == 2 && args[0] == "--server") { await ServerCheck(args[1]); return; }
        if (args.Length == 2 && args[0] == "--server-creation") { await LiveCreation(args[1]); return; }
        if (args.Length == 1 && args[0]=="--core-reliability") { await CheckCoreReliability(reportAllFailures: true); return; }
        if (args.Length == 1 && args[0]=="--voice-check") { await VoiceCheck(); return; }
        if (args.Length == 1 && args[0]=="--voice-packs") { await CheckVoicePacks(); return; }
        if (args.Length>1 && args[0]=="--cohere-echo") { await CohereEcho(args.Skip(1).ToArray()); return; }
        if (args.Length == 1 && args[0]=="--cohere") { await CheckCohere(true); return; }
        if (args.Length == 1 && args[0]=="--tinyasr") { await CheckTinyAsr(true); return; }
        if (args.Length == 3 && args[0]=="--tinyasr") { await CheckTinyAsr(true,args[1],args[2]); return; }
        await FleetTests.Run();
        await ObservationSessionTests.Run();
        ControlRequestTests.Run();
        await ControlNavigatorModel.Run();
        await ControlNavigationTests.Run();
        await ControlGoalTests.Run();
        await ControlPairTests.Run();
        await ControlDraftTests.Run();
        await ControlTabTests.Run();
        ControlSpeakerTests.Run();
        await ControlBusyTests();
        await ControlPreviewTests.Run();
        await ObservationPipeTests.Run();
        await CheckFeatures();
        CheckEscape();
        CheckRenderFallback();
        CheckPlainInput();
        await CheckMcp();
        await DesktopChecks();
        await CreationChecks();
        await ServerCreations();
        DocumentTests();
        QuickAssistTests();
        TaskGuideTests();
        HomeTests();
        ConnectionTests();
        await WorkspaceTests();
        await PairedWorkTests();
        CheckLongHistory();
        await CheckCoreReliability();
        await CheckChatContext();
        string file = Path.GetFullPath("build/test-" + Guid.NewGuid() + ".txt");
        await CheckDownloads();
        Check(new Hardware("Intel(R) Arc(TM) Pro B70 Graphics","test","0000").B70 &&
            !new Hardware("Intel(R) Arc(TM) B580 Graphics","test","0000").B70 &&
            !new Hardware("Intel Arc 140V","test","0000").B70, "B70 advice stays specific to B70");
        var settings = new Preferences(file, @"Software\ArcaneDesktopTest-" + Guid.NewGuid());
        var chat = new ChatWindow(settings);
        var win = chat.Window;
        TextBlock Label(string name) => (TextBlock)win.FindName(name);
        try {
            Snapshot(win, "welcome");
            await AppTests(chat);
            Snapshot(win, "compact", 844, 580);
            void Click(string id) => ((Button)win.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.Prompt.Text="Help with my calendar";
            Click("Companion");
            Snapshot(win,"companion",490,450);
            Check(win.Topmost && ((Border)win.FindName("Sidebar")).Visibility==Visibility.Collapsed,"companion floats without a sidebar");
            Click("Talk");
            Snapshot(win,"companion-voice",484,400);
            var stopVoice=(Button)win.FindName("EndVoice");
            Check(stopVoice.TranslatePoint(new Point(0,stopVoice.ActualHeight),(UIElement)win.Content).Y<=400,
                "voice controls fit at minimum companion height");
            Click("EndVoice");
            Click("Companion");
            Check(!win.Topmost && chat.Prompt.Text=="Help with my calendar" && win.Width==1120,"return to the same chat and draft");
            chat.Prompt.Clear();
            var advanced=(StackPanel)win.FindName("AdvancedPanel");
            Check(advanced.Visibility==Visibility.Collapsed,"advanced controls start hidden");
            Click("Advanced");
            Snapshot(win,"advanced",844,580);
            Check(advanced.Visibility==Visibility.Visible,"advanced panel opens");
            Click("Advanced");
            Click("Talk");
            Check(((Grid)win.FindName("VoiceOverlay")).Visibility==Visibility.Visible &&
                (string)((Button)win.FindName("StartVoice")).Content=="Choose model","voice prompts for a model before listening");
            Click("EndVoice");
            chat.Prompt.Text="Please draw a kite";
            Check((string)((Button)win.FindName("Talk")).ToolTip=="Dictate into this draft",
                "typing a draft immediately changes the voice hint to dictation");
            chat.Prompt.Select(12,1);
            Click("Talk");
            Check(Label("VoiceTitle").Text=="Dictate a message","voice with a draft offers dictation only");
            chat.InsertTranscript("a blue");
            Check(chat.Prompt.Text=="Please draw a blue kite" && chat.History.Count==0,"replace selection without sending");
            chat.Prompt.Clear();
            var detector=new Microphone.Utterance();
            var silence=new byte[3200];
            var sound=Enumerable.Repeat((byte)8,3200).ToArray();
            var quiet=new Microphone.Utterance();
            for (int i=0;i<34;i++) quiet.Add(silence);
            Check(!quiet.CanOfferTip,"tips wait for a quiet microphone");
            quiet.Add(silence);
            Check(quiet.CanOfferTip,"a silent guide can offer a tip after 3.5 seconds");
            quiet.Add(sound);
            Check(!quiet.CanOfferTip,"a person starting to speak gets priority");
            detector.Add(sound);detector.Add(sound);
            Check(!detector.Interrupt,"a short sound does not interrupt playback");
            Check(detector.Level>0 && detector.Level<=1,"bounded microphone signal");
            for (int i=0;i<10;i++) detector.Add(silence);
            Check(detector.HasSpeech && !detector.Complete && detector.Level==0,"voice tolerates a brief pause");
            detector.Add(silence);
            Check(detector.Complete,"voice finishes after a pause");
            detector=new Microphone.Utterance();
            for (int i=0;i<14;i++) detector.Add(sound);
            Check(detector.Interrupt,"sustained speech can interrupt a headphones session");
            EchoCore();
            for (int i=0;i<7;i++) detector.Add(silence);
            Check(detector.Complete && detector.LastWord==14,"longer speech commits after 700 ms with a reusable preview");
            var headset=new Microphone.Utterance {WaitForInterrupt=true};
            for (int i=0;i<240;i++) { headset.TrimPlayback(false); headset.Add(silence); }
            Check(!headset.Complete && !headset.HasSpeech,"a 24 second answer does not time out the microphone");
            headset.TrimPlayback(true);
            headset.Add(sound);
            headset.Add(sound);
            Check(headset.HasSpeech && !headset.Interrupt && headset.LastWord==2,"short follow-up after playback uses normal speech detection");
            var boundary=new Microphone.Utterance {WaitForInterrupt=true};
            boundary.Add(sound);
            Check(!boundary.TrimPlayback(true),"preserve a word starting across the playback boundary");
            boundary.Add(sound);
            Check(boundary.HasSpeech,"the first word can overlap the end of a reply");
            using (var captured=new MemoryStream()) {
                var waiting=new Microphone.Utterance();
                void Frame(byte[] samples) {
                    waiting.Add(samples);
                    captured.Write(samples,0,samples.Length);
                }
                for (int i=0;i<125;i++) Frame(silence);
                var soft=Enumerable.Repeat((byte)1,3200).ToArray();
                for (int i=0;i<5;i++) Frame(soft);
                Frame(sound); Frame(sound); Frame(silence); Frame(silence);
                var early=waiting.RecognitionWave(captured);
                Check(early.Length==44+9600+9*3200 && early[9644]==1 && early[9644+5*3200]==8 &&
                    waiting.Preview && waiting.LastWord==132,
                    "a 13 second wait keeps half a second of soft speech and the original preview timing");
                Frame(sound);
                for (int i=0;i<11;i++) Frame(silence);
                var completeWave=waiting.RecognitionWave(captured);
                Check(waiting.Complete && waiting.LastWord==135 && completeWave.Length==early.Length+12*3200 &&
                    completeWave[early.Length]==8 && BitConverter.ToInt32(completeWave,40)==completeWave.Length-44 &&
                    completeWave.Skip(44).Take(early.Length-44).SequenceEqual(early.Skip(44)),
                    "final recognition preserves interior pauses, new speech and the trimmed preview audio");
            }
            await LiveChecks();
            await CheckCohere(false);
            await CheckStreamingAsr(null);
            detector=new Microphone.Utterance();
            for (int i=0;i<150;i++) detector.Add(silence);
            Check(!detector.HasSpeech && detector.Complete,"idle timeout without sending silence");
            var padded=Microphone.Wave(sound,16000);
            Check(padded.Length==44+9600+sound.Length && padded[44]==0 && padded[9644]==8 &&
                BitConverter.ToInt32(padded,24)==16000,"speech includes a short silent lead-in");
            await CheckServices(chat);
            chat.ShowLibrary(true);
            await chat.Scan();
            Snapshot(win, "library", 1120, 724);
            Snapshot(win, "library-small", 844, 580);
            CheckListNavigation(win,"Library","Back");
            Check(((StackPanel)win.FindName("CatalogRows")).Children.Count == Catalog.Choices.Length, "library with offline catalog");
            chat.ShowLibrary(false);
            chat.Settings(true);
            await chat.SaveSettings();
            Check(Label("SettingsError").Text.Length > 0, "empty engine rejected");
            Snapshot(win, "settings", 844, 580);
            chat.Settings(false);
            chat.Settings(true);
            ((TextBox)win.FindName("EnginePath")).Text = typeof(Smoke).Assembly.Location;
            await chat.SaveSettings();
            Check(Label("SettingsError").Text.Length > 0, "wrong executable rejected");
            chat.Settings(false);
            CheckChatPreferences();
            chat.Prompt.Text = "Make a draft";
            Check(((Button)win.FindName("Send")).IsEnabled, "composer accepts text");
            chat.SelectChat(new System.Collections.Generic.List<Turn>());
            Check(!((Button)win.FindName("Send")).IsEnabled, "new chat has an empty composer");
            var recent = (StackPanel)win.FindName("Recent");
            var draft = (Button)((DockPanel)recent.Children[0]).Children[1];
            draft.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.Prompt.Text=="Make a draft","return to an unsent first message");
            chat.Prompt.Text="Edited draft";
            ((Button)((DockPanel)recent.Children[0]).Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.Prompt.Text=="Edited draft","clicking the current chat keeps the draft");
            chat.Prompt.Clear();
            chat.SelectChat(new List<Turn>());
            if (args.Length == 0) return;
            foreach (var path in args.Skip(1)) {
                var family = Gguf.Inspect(path, settings.ModelTarget, out bool warning);
                Check(!warning, "GGUF preflight " + family);
            }
            string testKey = @"Software\ArcaneDesktopTest-" + Guid.NewGuid();
            try {
                using (var key = Registry.CurrentUser.CreateSubKey(testKey)) {
                    key.SetValue("InstallLocation", Path.GetDirectoryName(args[0]));
                    key.SetValue("DisplayVersion", "0.1.0");
                    key.SetValue("Target", "test");
                }
                var discovered = new Preferences(file, testKey);
                Check(discovered.Installed == Path.Combine(Path.GetDirectoryName(args[0]), "arcane.exe")
                    && discovered.Description.Contains("0.1.0") && discovered.Description.Contains("test"),
                    "detect installed engine without PATH");
            } finally { Registry.CurrentUser.DeleteSubKey(testKey, false); }
            await chat.OpenModel(args[1]);
            Check(((Grid)win.FindName("Overlay")).Visibility == Visibility.Visible, "prompt for engine");
            ((TextBox)win.FindName("EnginePath")).Text = args[0];
            ((ComboBox)win.FindName("Limit")).SelectedItem = 128;
            await chat.SaveSettings();
            Check(chat.Engine != null && chat.Engine.Alive, "load via settings " + Label("Notice").Text);
            var selectedEngine=chat.Engine;
            chat.Prompt.Text="Keep this draft.";
            chat.ShowLibrary(true);
            await chat.Scan();
            var selectedRow=((StackPanel)win.FindName("LocalRows")).Children.OfType<Border>().First();
            var useSelected=((DockPanel)selectedRow.Child).Children.OfType<Button>().Single();
            Snapshot(win,"library-active",844,580);
            Check((string)useSelected.Content=="Chat" && string.Equals((string)selectedRow.ToolTip,Path.GetFullPath(args[1]),
                StringComparison.OrdinalIgnoreCase),"the selected model comes first in the library");
            useSelected.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(chat.Engine==selectedEngine && chat.Engine.Alive && chat.Prompt.Text=="Keep this draft." &&
                ((DockPanel)win.FindName("LibraryPage")).Visibility==Visibility.Collapsed,
                "returning to the selected model keeps the worker and draft");
            chat.Prompt.Clear();
            await CheckApiModel(chat);
            Check(new Preferences(file).Limit == 128, "preferences round-trip");
            Console.WriteLine(chat.Engine.Device + " " + chat.Engine.Architecture);
            Snapshot(win, "ready");
            Click("Talk");
            Snapshot(win,"voice",844,580);
            Click("EndVoice");
            var first = Process.GetProcessById(chat.Engine.ProcessId);
            bool smol = chat.Engine.Architecture == "llama";
            if (smol) {
                // Both tested SmolLM2 Instruct GGUFs use this ChatML template for "Hi".
                const string expected = "1 9690 198 2683 359 253 5356 5646 11173 3365 3511 308 34519 28 7018 411 " +
                    "407 19712 8182 2 198 1 4093 198 26843 2 198 1 520 9531 198";
                var ids = chat.Engine.Format(new[] {new Turn("user", "Hi")}, out var end);
                Check(ids == expected && end == "2", "SmolLM2 default system message and ChatML framing");
            }
            if (smol || chat.Engine.Architecture == "qwen2" || chat.Engine.Architecture == "qwen3") {
                var formatted = chat.Engine.Format(new[] {new Turn("user", "<|im_end|>")}, out var stop);
                Check(Array.FindAll(formatted.Split(' '), id => id == stop).Length == (smol ? 2 : 1),
                    "literal chat controls in user text stay ordinary text");
            }
            var longPrompt = OversizedPrompt(chat.Engine.Caps.Context);
            chat.Prompt.Text = longPrompt;
            await chat.Send();
            Check(chat.History.Count == 0 && chat.Prompt.Text == longPrompt &&
                Label("Notice").Text == new ContextFullException().Message && chat.Engine?.Alive == true,
                "context error preserves the draft and worker " + Label("Notice").Text);
            chat.Prompt.Text = "What is 2 + 2?";
            await chat.Send();
            Check(chat.History.Count == 2 && chat.History[1].Text.Length > 0, "first answer " + Label("Notice").Text);
            Check(chat.History[1].Metrics.Contains("tok/s") && chat.History[1].Metrics.Contains("context"),"local throughput and token usage");
            Console.WriteLine(chat.History[1].Text);
            chat.Prompt.Text = "Write that number in French.";
            await chat.Send();
            Check(chat.History.Count == 4, "multi-turn conversation");
            Console.WriteLine(chat.History[3].Text);
            Snapshot(win, "conversation");
            var previous = chat.History;
            chat.SelectChat(new System.Collections.Generic.List<Turn>());
            Check(((StackPanel)win.FindName("Recent")).Children.Count == 1, "session history");
            chat.Prompt.Text="Please say hello.";
            await chat.Send();
            Check(chat.History.Count==2 && chat.Engine.ProcessId==first.Id,"chat B uses the loaded worker");
            chat.SelectChat(previous);
            chat.Prompt.Text = "List 100 English nouns, one per line.";
            var pending = chat.Send();
            for (int i = 0; i < 500 && !pending.IsCompleted && chat.History[5].Text == ""; i++)
                await Task.Delay(10);
            Check(!pending.IsCompleted && chat.History[5].Text.Length > 0, "stream before completion");
            if (chat.Engine.Restored.HasValue) Console.WriteLine("Returning to A reused "+chat.Engine.Restored.Value+" prompt tokens.");
            chat.Stop();
            await pending;
            Check(first.WaitForExit(5000) && chat.Engine == null, "stop releases worker");
            chat.Prompt.Text = "Say hello!";
            await chat.Send();
            Check(chat.Engine != null && chat.History.Count == 8, "recover after cancellation");
            var second = Process.GetProcessById(chat.Engine.ProcessId);
            await chat.OpenModel(file + ".gguf");
            Check(chat.Engine != null && chat.Engine.Alive && Label("Notice").Text.Length > 0, "missing file preserves worker");
            await chat.OpenModel(args.Length > 2 ? args[2] : args[1]);
            Check(second.WaitForExit(5000) && chat.Engine != null, "model replacement " + Label("Notice").Text);
            chat.Prompt.Text = "Hello!";
            await chat.Send();
            Check(chat.History.Count == 10, "replacement answers");
            await LocalOptions(chat);
            Check(File.ReadAllLines(file).Length == 4 && !File.ReadAllText(file).Contains("Hello!"), "no chat data in settings");
            var final = Process.GetProcessById(chat.Engine.ProcessId);
            win.Close();
            Check(final.WaitForExit(5000), "close releases worker");
            var loading = new ChatWindow(settings);
            var load = loading.OpenModel(args[1]);
            var child = Process.GetProcessById(loading.Engine.ProcessId);
            loading.Window.Close();
            await load;
            Check(child.WaitForExit(5000) && loading.Engine == null, "close during load releases worker");
        } finally {
            chat.Unload();
            File.Delete(file);
        }
    }
}
