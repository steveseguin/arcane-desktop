using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal readonly Speech speech = new Speech();
        internal LocalApi api;
        BrowserModel browserModel;
        TaskCompletionSource<bool> activeBrowserTurn;
        ServiceOptions services;
        Forms.NotifyIcon trayIcon;
        readonly DispatcherTimer idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        DateTime lastActive = DateTime.UtcNow;
        bool exiting, installing;
        CancellationTokenSource playback;
        Button speaking;
        const string ReleaseUrl = "https://github.com/steveseguin/arcane-desktop/releases";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string Startup = "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray";
        static readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version;
        CheckBox Check(string name) => Get<CheckBox>(name);
        TextBox Field(string name) => Get<TextBox>(name);
        void Feedback(string text) => Label("ServiceStatus").Text = text;

        void InitializeServices()
        {
            try { services = ServiceOptions.Read(settings.ServicePath); }
            catch { services = new ServiceOptions(); Notice("Could not read Local services settings. Using defaults."); }
            Button("Services").Click += (_,e) => ServicesPanel(true);
            Button("CopyMcp").Click+=(_,e)=>{
                Feedback(TryCopyText(McpSetup) ? "MCP setup copied. Paste it into your other app." : CopyFailed);
            };
            Button("ServicesClose").Click += (_,e) => ServicesPanel(false);
            Button("SaveServices").Click += (_,e) => {
                try {
                    ApplyServices(api != null);
                    Feedback(services.LaunchServer && api == null ? "Saved. Server will start next time Desktop opens." : "Settings saved.");
                }
                catch (Exception ex) { Feedback(ex.Message); }
            };
            Button("ServerToggle").Click += (_,e) => {
                try {
                    if (api != null) { StopApi(); RefreshServices(); Feedback("Server stopped."); }
                    else { ApplyServices(true); Feedback("Server started. Open the browser demo to try it."); }
                } catch (Exception ex) { Feedback(ex.Message); }
            };
            Button("OpenDemo").Click += (_,e) => { if (api != null) Browse(api.Address + "/"); };
            Button("CopyAddress").Click += (_,e) => {
                if (api==null) return;
                Feedback(TryCopyText(() => api.Address) ? "Server address copied." : CopyFailed);
            };
            Get<TabControl>("ServiceTabs").SelectionChanged += (sender,e) => {
                if (e.OriginalSource==sender && Get<TabItem>("DiagnosticsTab").IsSelected) ReadDiagnostics();
            };
            Button("InstallPiper").Click += async (_,e) => await InstallPack(speech.Piper,"Piper","64 MB");
            Button("InstallJoe").Click += async (_,e) => await InstallPack(speech.PiperJoe,"Piper Joe","63 MB");
            Button("InstallKokoro").Click += async (_,e) => await InstallPack(speech.Kokoro,"Kokoro","121 MB");
            Button("InstallWhisper").Click += async (_,e) => await InstallPack(speech.Whisper,"Whisper Small","486 MB");
            Button("InstallTiny").Click += async (_,e) => await InstallPack(speech.Tiny,"Whisper Tiny English","78 MB");
            Button("TinyAsrGuide").Click += (_,e) => Browse("https://github.com/steveseguin/arcane-desktop/tree/main/speech/tinyasr");
            Button("InstallLive").Click += async (_,e) => {
                var item=(ComboBoxItem)Get<ComboBox>("Recognition").SelectedItem;
                var key=(string)item.Tag;
                await InstallPack(OptionalRecognizer(key),(string)item.Content,LiveSize(key));
            };
            Get<ComboBox>("CohereLanguage").ItemsSource=Speech.Languages;
            Get<ComboBox>("Recognition").SelectionChanged += (_,e) => RecognitionHint();
            Button("VoiceSetup").Click+=async (_,e)=>await SetupVoice();
            Button("PreviewVoice").Click += async (_,e) => {
                try {
                    var opt = FormOptions();
                    await PlaySpeech("Hello from Arcane. This is a preview of your selected voice.",
                        Button("PreviewVoice"),opt.Voice,opt.Native);
                } catch (Exception ex) { Feedback(ex.Message); }
            };
            Button("CopyReport").Click += (_,e) => {
                Feedback(TryCopyText(() => Field("DiagnosticReport").Text) ? "Report copied." : CopyFailed);
            };
            Button("ReportIssue").Click += (_,e) => Browse("https://github.com/steveseguin/arcane-desktop/issues/new?template=windows-compatibility.yml");
            Button("DesktopReleases").Click += (_,e) => Browse(ReleaseUrl);
            Button("CheckNow").Click += async (_,e) => await CheckUpdates(true);
            idleTimer.Tick += (_,e) => ExpireIdle(DateTime.UtcNow);
        }

        internal void StartServices(bool tray)
        {
            try { ConfigureMcp(services.Mcp); }
            catch (Exception ex) { Notice("MCP could not start. "+ex.Message); }
            RefreshServices();
            idleTimer.Start();
            try {
                if (tray || services.Tray) ShowTray();
                if (services.LaunchServer) StartApi(services);
                if (tray && trayIcon != null) Window.Hide();
            } catch (Exception ex) { Notice("Local services could not start. " + ex.Message); }
            if (services.Updates) _ = CheckUpdates(false);
        }

        const string IdleNotice="Model unloaded after inactivity. Send a message to reload it.";

        internal void ExpireIdle(DateTime now)
        {
            if (services.Idle == 0 || closing) return;
            var cutoff = now.AddMinutes(-services.Idle);
            if (!Busy && !PanelOpen("CameraOverlay") && !PanelOpen("VoiceOverlay") && Engine != null && lastActive < cutoff) {
                Unload();
                Refresh("Idle");
                Notice(IdleNotice,true);
            }
            speech.Piper.Expire(cutoff);
            speech.PiperJoe.Expire(cutoff);
            speech.Kokoro.Expire(cutoff);
            speech.Whisper.Expire(cutoff);
            speech.Base.Expire(cutoff);
            speech.BaseEn.Expire(cutoff);
            speech.Tiny.Expire(cutoff);
            speech.TinyAsr.Expire(cutoff);
            foreach (var pack in speech.Streaming.Values) pack.Expire(cutoff);
            foreach (var pack in speech.Cohere.Values) pack.Expire(cutoff);
        }

        internal IDesktopReadinessService ReadinessService { get; set; } = new DesktopReadinessService();
        internal IZeroDupImportPlanService ZeroDupImportPlanService { get; set; } = new ZeroDupImportPlanService();
        internal IConnectExporterService ConnectExporterService { get; set; } = new ConnectExporterService();
        internal IMiniCpmOmniSessionService MiniCpmOmniSessionService { get; set; } = new MiniCpmOmniSessionService();

        internal ZeroDupImportPlan BuildCurrentZeroDupImportPlan(
            LocalModelCacheScanOptions scanOptions = null,
            CatalogV2Document catalogV2Document = null,
            ZeroDupImportPlanOptions planOptions = null)
        {
            var svc = ZeroDupImportPlanService ?? new ZeroDupImportPlanService();
            return svc.BuildImportPlan(scanOptions, catalogV2Document, planOptions);
        }

        internal SystemReadinessSnapshot BuildCurrentReadinessSnapshot()
        {
            var upstream = server;
            string selectedLocalModel = upstream == null ? model : null;
            string activeModelId = upstream?.Model ?? (selectedLocalModel != null ? Path.GetFileNameWithoutExtension(selectedLocalModel) : null);
            var readiness = ReadinessService ?? new DesktopReadinessService();
            return readiness.BuildProductionReadinessSnapshot(
                configuredEngineExe: settings?.Engine,
                installedEngineExe: settings?.Installed,
                selectedLocalModelPath: selectedLocalModel,
                libraryRoots: Gguf.Roots(),
                localPort: services?.Port ?? 8001,
                activeModelId: activeModelId);
        }

        internal void StartApi(ServiceOptions opt)
        {
            api = new LocalApi(opt,speech,(request,token) =>
                Window.Dispatcher.InvokeAsync(() => ServeChat(request,token)).Task.Unwrap().GetAwaiter().GetResult());
            api.ReadinessProvider = BuildCurrentReadinessSnapshot;
            RefreshServices();
        }

        internal void StopApi()
        {
            var live = api;
            api = null;
            live?.Dispose();
        }

        void RememberBrowserModel()
        {
            browserModel = Engine.SupportsChat ? new BrowserModel(Path.GetFileNameWithoutExtension(model),
                Engine.Architecture, Engine.Caps) : null;
            SelectedModelChanged?.Invoke();
        }

        void RefreshServices()
        {
            Label("McpState").Text=mcp==null ? "Off · Enable and save to accept requests." : "On · For this Windows account";
            bool running = api != null;
            if (running) {
                api.Selected = server == null && model != null ? browserModel : null;
                api.Upstream = server;
            }
            Label("ServicesLabel").Text = running || mcp!=null ? "Local services  ·  On" : "Local services";
            Button("ServerToggle").Content = running ? "Stop server" : "Start server";
            Button("OpenDemo").IsEnabled = running;
            Button("CopyAddress").Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            Label("ListenerStatus").Text = running ? "Browser API · " + api.Address : "Browser API off";
            if (trayIcon != null) trayIcon.Text = running ? "Arcane Desktop · " + api.Address : "Arcane Desktop";
        }

        Task ServeChat(ChatRequest job,CancellationToken token) => ServeChat(job,token,"API request…");

        async Task ServeChat(ChatRequest job, CancellationToken token,string status)
        {
            token.ThrowIfCancellationRequested();
            // A follow-up can beat the previous stream's disconnect notification.
            // Give that request time to unwind without interrupting an active user.
            if (activeBrowserTurn != null) {
                await Task.WhenAny(activeBrowserTurn.Task, Task.Delay(450,token));
                token.ThrowIfCancellationRequested();
            }
            if (closing || Busy || PanelOpen("Overlay") || PanelOpen("CameraOverlay") || PanelOpen("VoiceOverlay") ||
                PanelOpen("ProjectOverlay")) throw new ServiceError(409,"Desktop is busy.","worker_busy");
            if (server != null || model == null || browserModel != job.Model)
                throw new ServiceError(409,"Local model changed. Try again.","slot_changed");
            activeBrowserTurn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            var ct = cancel.Token;
            try {
                Refresh(status);
                if (Engine == null || !Engine.Alive) {
                    Unload();
                    Engine = new Worker(settings.Engine,model,settings.Card,settings.Context,projector);
                    using (ct.Register(Engine.Abort)) await Task.Run(Engine.Load,ct);
                    ct.ThrowIfCancellationRequested();
                    if (!Engine.SupportsChat || Engine.Architecture != job.Model.Arch || Engine.Caps.Context != job.Model.Context ||
                        Engine.Caps.Sampling != job.Model.Sampling || Engine.Caps.Json != job.Model.JsonSchema ||
                        Engine.Caps.Thinking != job.Model.Thinking) {
                        RememberBrowserModel();
                        throw new ServiceError(409,"Local model changed. Try again.","slot_changed");
                    }
                    if (Label("Notice").Text==IdleNotice) Notice("");
                }
                var worker = Engine;
                using (ct.Register(worker.Abort)) await Task.Run(() => {
                    var turn = new Turn("assistant","");
                    int sent = 0;
                    var stream = new ReplyStream(turn,() => {
                        if (turn.Text.Length > sent) {
                            job.Delta?.Invoke(turn.Text.Substring(sent));
                            sent = turn.Text.Length;
                        }
                    });
                    job.CompletionTokens = worker.Generate(job.Turns,job.Limit,x => stream.Push(x),
                        job.Options,() => stream.Push("<think>"),job.BeforePrefill);
                    stream.Finish();
                    job.Answer = turn.Text;
                    job.PromptTokens = worker.Caps.PromptTokens;
                    job.Reason = worker.LimitReason == null ? "stop" : "length";
                },ct);
            } catch (ContextFullException) {
                throw new ServiceError(400,"Shorten the conversation or increase the context.","context_length_exceeded");
            } catch (ArgumentException ex) {
                throw new ServiceError(400,ex.Message);
            } catch (InvalidDataException) when (job.Options.Structured) {
                Unload();
                throw new ServiceError(400,"The worker could not use this JSON constraint.","unsupported_input");
            } catch {
                Unload();
                throw;
            } finally {
                var finished = activeBrowserTurn;
                activeBrowserTurn = null;
                EndOperation();
                finished.TrySetResult(true);
            }
        }

        internal void ServicesPanel(bool show)
        {
            if (show) FullWindow();
            Get<Grid>("ServicesPanel").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled = !show;
            if (!show) {
                if (speaking == Button("PreviewVoice")) playback?.Cancel();
                return;
            }
            Feedback(installing ? "Installing a speech pack…" : "");
            Field("ApiPort").Text = services.Port.ToString();
            Field("IdleMinutes").Text = services.Idle.ToString();
            Field("NativeSpeech").Text = services.Native;
            Field("Origins").Text = services.Origins;
            Check("LoopbackApps").IsChecked = services.LoopbackApps;
            Check("ReadReplies").IsChecked = services.ReadReplies;
            Get<ComboBox>("CohereLanguage").SelectedValue=Speech.Language(services.CohereLanguage);
            Get<ComboBox>("Recognition").SelectedItem = Get<ComboBoxItem>(
                services.CohereModel==Speech.Transcribe2 ? "CohereFull" :
                services.CohereModel==Speech.TranscribeNano ? "CohereNano" :
                speech.Streaming.ContainsKey(services.StreamingAsr ?? "") ? "Live_"+services.StreamingAsr :
                services.TinyAsr ? "TinyAsrChoice" : services.EnglishVoice ? "WhisperEnglish" : "WhisperAuto");
            Check("KeepTray").IsChecked = services.Tray;
            Check("GlobalCompanion").IsChecked = services.GlobalCompanion;
            Check("GlobalAssist").IsChecked = services.GlobalAssist;
            Check("GlobalNavigate").IsChecked = services.GlobalNavigate;
            Check("Mcp").IsChecked=services.Mcp;
            Check("McpControl").IsChecked=services.McpControl;
            Check("McpWorkspace").IsChecked=services.McpWorkspace;
            Check("McpServer").IsChecked=services.McpServer;
            Check("McpAgents").IsChecked=services.McpAgents;
            Check("LaunchServer").IsChecked = services.LaunchServer;
            Check("UpdateChecks").IsChecked = services.Updates;
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    Check("Login").IsChecked = key?.GetValue("ArcaneDesktop") as string == Startup;
            } catch (Exception) { Check("Login").IsEnabled = false; }
            RefreshServices();
            PopulateVoices(services.Voice);
            if (Get<TabItem>("DiagnosticsTab").IsSelected) ReadDiagnostics();
        }

        async void ReadDiagnostics()
        {
            if (closing || !Button("CopyReport").IsEnabled) return;
            Button("CopyReport").IsEnabled=false;
            Field("DiagnosticReport").Text = "Reading hardware…";
            try {
                var devices = await Task.Run(Hardware.Discover);
                Field("DiagnosticReport").Text = "Desktop " + Version.ToString(3) + " · " + Environment.OSVersion.VersionString +
                    "\nEngine " + (settings.Edition ?? "portable or unselected") + " · GPU index " + settings.Card +
                    "\nWindow rendering " + RenderFallback.Mode +
                    "\nLevel Zero loader " + (File.Exists(Path.Combine(Environment.SystemDirectory,"ze_loader.dll")) ? "present" : "missing") +
                    "\n" + string.Join("\n",devices.Select(g => g.Details)) + "\n" + Hardware.Guide(devices,settings.Edition) +
                    "\nWorker " + (Engine?.Device ?? "idle") + " " + Engine?.Architecture + " " + Engine?.Memory +
                    "\nPiper " + PackState(speech.Piper) + " · Whisper " + PackState(speech.Whisper) +
                    " · TinyASR " + PackState(speech.TinyAsr) +
                    "\nPiper Joe " + PackState(speech.PiperJoe) + " · Kokoro " + PackState(speech.Kokoro) +
                    "\nCohere Transcribe 2 " + PackState(speech.Cohere[Speech.Transcribe2]) +
                    " · Nano " + PackState(speech.Cohere[Speech.TranscribeNano]) +
                    "\nLive speech " + string.Join(" · ",speech.Streaming.Select(p=>p.Key+" "+PackState(p.Value))) +
                    "\n" + Label("ListenerStatus").Text;
            } catch (Exception) { Field("DiagnosticReport").Text = "Hardware details unavailable."; }
            finally { Button("CopyReport").IsEnabled=true; }
        }

        static string PackState(SpeechPack pack) => pack.Loaded ? "loaded" : pack.Ready ? "installed" : "optional";
        SpeechPack OptionalRecognizer(string key) => speech.Cohere.TryGetValue(key,out var pack) ? pack : speech.Streaming[key];
        static string LiveSize(string key) => key==Speech.Transcribe2 ? "2.15 GB" : key==Speech.TranscribeNano ? "512 MB" :
            key=="xasr" ? "134 MB" : key=="nemotron" ? "464 MB" : "475 MB";
        string LiveSelection => (Get<ComboBox>("Recognition").SelectedItem as ComboBoxItem)?.Tag as string;

        void RecognitionHint()
        {
            bool available=speech.TinyAsr.Ready;
            var tiny=Get<ComboBoxItem>("TinyAsrChoice");
            tiny.IsEnabled=available;
            var key=LiveSelection;
            bool cohere=key!=null && speech.Cohere.ContainsKey(key);
            Get<DockPanel>("CohereOptions").Visibility=cohere ? Visibility.Visible : Visibility.Collapsed;
            Button("TinyAsrGuide").Visibility=available || key!=null ? Visibility.Collapsed : Visibility.Visible;
            var install=Button("InstallLive");
            install.Visibility=Visibility.Collapsed;
            if (key!=null) {
                bool installed=OptionalRecognizer(key).Ready;
                install.Visibility=installed ? Visibility.Collapsed : Visibility.Visible;
                install.IsEnabled=!installing;
                install.Content="Install · "+LiveSize(key);
                Label("RecognitionHint").Text=(installed ? "Installed. " : "Install, then save settings. ")+
                    (cohere ? "Local CPU · chat, dictation and recordings. Choose the spoken language. Text appears after a pause. Speak to interrupt is available." :
                    "Live text for chat and dictation on this CPU. Enable Speak to interrupt in Voice.");
                return;
            }
            Label("RecognitionHint").Text=tiny.IsSelected ?
                (available ? "Runs locally on the CPU. Recordings still use Whisper Small." :
                    "TinyASR is missing. Restore the pack or choose Whisper.") :
                Get<ComboBoxItem>("WhisperEnglish").IsSelected ?
                    "Uses Whisper Tiny when installed. Dictation stays on Whisper Small." :
                    "Whisper detects the spoken language for chat and dictation.";
        }

        void PopulateVoices(string choice)
        {
            RecognitionHint();
            var list = Get<ComboBox>("Voice");
            list.ItemsSource = speech.Voices(services.Native).ToArray();
            list.SelectedItem = choice;
            if (list.SelectedIndex < 0) list.SelectedIndex = 0;
            void Pack(string id,SpeechPack pack) {
                Button(id).Content = pack.Ready ? "Installed" : "Install";
                Button(id).IsEnabled = !pack.Ready && !installing;
            }
            Pack("InstallPiper",speech.Piper);
            Pack("InstallJoe",speech.PiperJoe);
            Pack("InstallKokoro",speech.Kokoro);
            Pack("InstallWhisper",speech.Whisper);
            Pack("InstallTiny",speech.Tiny);
            Button("InstallTiny").IsEnabled &= speech.Whisper.Ready;
            var setup=Button("VoiceSetup");
            setup.Visibility=speech.Whisper.Ready && speech.Piper.Ready && speech.Tiny.Ready ? Visibility.Collapsed : Visibility.Visible;
            setup.IsEnabled=!installing;
            setup.Content="Set up Whisper and Piper";
            Label("VoiceSetupHint").Text=setup.Visibility==Visibility.Visible ?
                "Optional voice packs require Python 3.11+. TinyASR runs separately." :
                "Whisper and Piper installed." + (!Microphone.HasInput ? " Connect a microphone to talk." :
                    !Microphone.HasOutput ? " Connect speakers to hear replies." : " Choose Voice in chat to start.");
        }

        ServiceOptions FormOptions()
        {
            if (!int.TryParse(Field("ApiPort").Text,out int port) || !int.TryParse(Field("IdleMinutes").Text,out int idle))
                throw new ArgumentException("Enter a port and idle time in minutes.");
            var opt = new ServiceOptions {
                Port=port, Idle=idle, Voice=(string)Get<ComboBox>("Voice").SelectedItem,
                ReadReplies=Check("ReadReplies").IsChecked==true,
                EnglishVoice=Get<ComboBoxItem>("WhisperEnglish").IsSelected,
                TinyAsr=Get<ComboBoxItem>("TinyAsrChoice").IsSelected,
                StreamingAsr=speech.Streaming.ContainsKey(LiveSelection ?? "") ? LiveSelection : null,
                CohereModel=speech.Cohere.ContainsKey(LiveSelection ?? "") ? LiveSelection : null,
                CohereLanguage=(string)Get<ComboBox>("CohereLanguage").SelectedValue ?? "en",
                Native=Field("NativeSpeech").Text.Trim(), Origins=Field("Origins").Text.Trim(),
                LoopbackApps=Check("LoopbackApps").IsChecked==true, Tray=Check("KeepTray").IsChecked==true,
                GlobalCompanion=Check("GlobalCompanion").IsChecked==true,
                GlobalAssist=Check("GlobalAssist").IsChecked==true,
                GlobalNavigate=Check("GlobalNavigate").IsChecked==true,
                Mcp=Check("Mcp").IsChecked==true, McpControl=Check("McpControl").IsChecked==true,
                McpWorkspace=Check("McpWorkspace").IsChecked==true, McpServer=Check("McpServer").IsChecked==true,
                McpAgents=Check("McpAgents").IsChecked==true,
                LaunchServer=Check("LaunchServer").IsChecked==true, Updates=Check("UpdateChecks").IsChecked==true
            };
            opt.Validate();
            return opt;
        }

        void ApplyServices(bool run)
        {
            var next = FormOptions();
            if (next.CohereModel!=null && next.CohereModel!=services.CohereModel && !speech.Cohere[next.CohereModel].Ready)
                throw new ArgumentException("Install the selected Cohere model in Speech first.");
            if (next.StreamingAsr!=null && next.StreamingAsr!=services.StreamingAsr && !speech.Streaming[next.StreamingAsr].Ready)
                throw new ArgumentException("Install the selected live microphone model in Speech first.");
            // Saving unrelated preferences must leave active speech and chat requests alone.
            bool restart = api != null && !api.Uses(next);
            if (restart && Busy) throw new ArgumentException("Finish the active request before restarting the server.");
            bool start = run && (api == null || restart);
            bool hadMcp=mcp!=null;
            if (restart) StopApi();
            try {
                ConfigureMcp(next.Mcp);
                if (start) StartApi(next);
                next.Save(settings.ServicePath);
            } catch {
                ConfigureMcp(hadMcp);
                if (start) StopApi();
                if (restart) StartApi(services);
                RefreshServices();
                throw;
            }
            if ((!next.Mcp || (!next.McpControl && services.McpControl) || (!next.McpWorkspace && services.McpWorkspace) ||
                (!next.McpServer && services.McpServer) || (!next.McpAgents && services.McpAgents))) mcpWork?.Cancel();
            services = next;
            UpdateShortcutKeys();
            if (next.Tray) ShowTray(); else RemoveTray();
            PopulateVoices(next.Voice);
            RefreshServices();
            if (Check("Login").IsEnabled) {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if (Check("Login").IsChecked == true) key.SetValue("ArcaneDesktop",Startup);
                    else if (key.GetValue("ArcaneDesktop") as string == Startup) key.DeleteValue("ArcaneDesktop",false);
                }
            }
        }

        void Browse(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute=true }); }
            catch (Exception ex) { Feedback(ex.Message); }
        }

        void ShowTray()
        {
            if (trayIcon != null) return;
            var menu = new Forms.ContextMenuStrip();
            void Open() {
                Window.Show();
                Window.WindowState = WindowState.Normal;
                Window.Activate();
            }
            menu.Items.Add("Open Desktop",null,(_,e) => Open());
            menu.Items.Add("Work with text…",null,(_,e) => OpenQuickAssist());
            menu.Items.Add("Local services",null,(_,e) => { Open(); if (!Editing) ServicesPanel(true); });
            menu.Items.Add("Stop local server",null,(_,e) => { StopApi(); RefreshServices(); });
            menu.Items.Add("Exit",null,(_,e) => {
                if (installing) { Open(); ServicesPanel(true); return; }
                exiting = true;
                Window.Close();
            });
            trayIcon = new Forms.NotifyIcon {
                Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                ContextMenuStrip=menu, Text="Arcane Desktop", Visible=true
            };
            trayIcon.DoubleClick += (_,e) => Open();
        }

        void RemoveTray()
        {
            if (trayIcon == null) return;
            trayIcon.Visible = false;
            trayIcon.ContextMenuStrip.Dispose();
            trayIcon.Icon.Dispose();
            trayIcon.Dispose();
            trayIcon = null;
        }

        void CloseServices()
        {
            idleTimer.Stop();
            ConfigureMcp(false);
            StopApi();
            MiniCpmOmniSessionService?.Dispose();
            playback?.Cancel();
            RemoveTray();
            _ = Task.Run(speech.Dispose);
        }
    }
}
