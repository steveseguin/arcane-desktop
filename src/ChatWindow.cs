using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal readonly Window Window;
        internal readonly TextBox Prompt;
        readonly Preferences settings;
        List<List<Turn>> chats;
        sealed class ChatDraft
        {
            internal string Text, Format;
            internal Turn RepairBase;
            internal int Start, Length;
            internal Attachment[] Files;
        }
        readonly Dictionary<List<Turn>,ChatDraft> drafts = new Dictionary<List<Turn>,ChatDraft>();
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<Turn>,string> sessionIds =
            new System.Runtime.CompilerServices.ConditionalWeakTable<List<Turn>,string>();
        internal List<Turn> History { get; private set; } = new List<Turn>();
        internal Worker Engine { get; private set; }
        string model, pendingModel, projector = "", projectorModel;
        bool overrideProjector;
        CancellationTokenSource cancel;
        bool closing;
        bool Busy => cancel != null;
        T Get<T>(string name) => (T)Window.FindName(name);
        TextBlock Label(string name) => Get<TextBlock>(name);
        Button Button(string name) => Get<Button>(name);
        bool advanced;
        Brush Brush(string key) => (Brush)Window.Resources[key];
        bool Editing => PanelOpen("Overlay") || PanelOpen("OptionsOverlay") || PanelOpen("ServerOverlay") ||
            PanelOpen("ServicesPanel") || PanelOpen("DeleteOverlay") || PanelOpen("ProjectOverlay") ||
            PanelOpen("CameraOverlay") || PanelOpen("VoiceOverlay");

        internal ChatWindow(Preferences preferences)
        {
            settings = preferences;
            chats = localChats;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            Window.Icon = (ImageSource)Window.Resources["Mark"];
            Prompt = Get<TextBox>("Prompt");
            Get<ComboBox>("Context").ItemsSource = Preferences.Contexts;
            Get<ComboBox>("Limit").ItemsSource = Preferences.Limits;
            Get<ComboBox>("Context").SelectionChanged += (_, e) => LocalContextHint();
            Get<ComboBox>("Limit").SelectionChanged += (_, e) => LocalContextHint();
            Button("Browse").Click += (_, e) => {
                var dialog = new OpenFileDialog { Title = "Choose a trusted Arcane engine",
                    Filter = "Arcane engine|arcane.exe;b70_engine.exe" };
                if (dialog.ShowDialog(Window) == true) Get<TextBox>("EnginePath").Text = dialog.FileName;
            };
            Button("Settings").Click += (_, e) => Settings(true);
            Button("PickProjector").Click += (_, e) => {
                var picker = new OpenFileDialog { Title = "Select the matching vision projector", Filter = "GGUF projector|*.gguf" };
                if (picker.ShowDialog(Window) == true) Get<TextBox>("Projector").Text = picker.FileName;
            };
            Button("ClearProjector").Click += (_,e) => Get<TextBox>("Projector").Clear();
            Get<TextBox>("EnginePath").TextChanged += (_,e) => {
                bool textOnly = settings.TextOnly(Get<TextBox>("EnginePath").Text);
                Button("PickProjector").IsEnabled = !textOnly;
                if (textOnly) Get<TextBox>("Projector").Clear();
                Get<TextBox>("Projector").ToolTip = textOnly ? "Xe-LPG 0.1.0 is text only." : "Choose the matching mmproj GGUF before loading your model.";
            };
            Button("Cancel").Click += (_, e) => Settings(false);
            Button("Apply").Click += async (_, e) => await SaveSettings();
            Button("Model").Click += async (_, e) => { if (server!=null) OpenServerDialog(); else await PickModel(); };
            Button("Unload").Click += (_, e) => { Unload(); model = null; Refresh(); ShowLibrary(true); };
            InitializeLibrary();
            InitializeOptions();
            InitializeProfiles();
            InitializeAttachments();
            InitializeCreations();
            InitializeHistory();
            InitializeWorkspaces();
            InitializeServices();
            InitializeCapture();
            Button("CheckInButton").Click+=(_,e)=>OpenCheckIn();
            InitializeApps();
            InitializeMemory();
            MemoryLabel();
            InitializeCompanion();
            InitializeHome();
            Button("Advanced").Click += (_,e) => {
                advanced = !advanced;
                if (!Busy) Redraw();
                Refresh();
            };
            Button("NewChat").Click += (_, e) => SelectChat(new List<Turn>());
            Button("ClearChats").Click += (_, e) => {
                bool persist = server == null && saved.Enabled;
                if (MessageBox.Show(Window, (persist ? "Delete all open and saved local chats?" : "Remove all chats from this session?") +
                    "\n\nYour creations and saved memory stay on this PC.", "Clear chats",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) {
                    if (persist && !StoreHistory(new List<List<Turn>>())) return;
                    foreach (var chat in chats) drafts.Remove(chat);
                    chats.Clear();
                    if (workspace==null) {
                        drafts.Remove(History);
                        RestoreChat(new List<Turn>());
                    } else { Recents(); Refresh(); }
                }
            };
            Button("Dismiss").Click += (_, e) => Notice("");
            Button("Send").Click += async (_, e) => { if (Busy) Stop(); else await Send(); };
            Prompt.TextChanged += (_, e) => UpdateSend();
            // Let an open picker consume Escape before dismissing its whole page.
            Window.KeyDown += (_, e) => {
                if (e.Key == Key.Escape) {
                    e.Handled = true;
                    if (e.IsRepeat) return;
                    if (PanelOpen("CameraOverlay") || PanelOpen("VoiceOverlay")) CloseCapture();
                    else if (PanelOpen("ProjectOverlay")) CloseProject();
                    else if (PanelOpen("DeleteOverlay")) CloseDelete();
                    else if (PanelOpen("ServicesPanel")) ServicesPanel(false);
                    else if (PanelOpen("Overlay")) Settings(false);
                    else if (Editing) CloseOptions();
                    else if (playback!=null) playback.Cancel();
                    else if ((InLibrary || InGallery) && !Busy) ShowLibrary(false);
                    else Stop();
                }
            };
            Window.PreviewKeyDown += async (_, e) => {
                if (!e.IsRepeat && e.Key==Key.B && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && !Editing) {
                    e.Handled=true;
                    OpenCheckIn();
                    return;
                }
                if (!Busy && !Editing && !e.IsRepeat) {
                    if (server == null && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) {
                        e.Handled = true;
                        await PickModel();
                    } else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) {
                        e.Handled = true;
                        SelectChat(new List<Turn>());
                    } else if (Prompt.IsKeyboardFocusWithin && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) {
                        e.Handled = true;
                        await Send();
                    }
                }
            };
            Window.Closed+=(_,e)=>{ Sharing?.Dispose(); Connections?.Dispose(); };
            Window.Closing += (_, e) => {
                StopQuestions();
                CloseCapture();
                standaloneInspector?.Close();
                if (installing && !exiting) {
                    e.Cancel = true;
                    ServicesPanel(true);
                    Feedback("Please wait for the speech pack installation to finish.");
                    return;
                }
                if (!exiting && services.Tray && trayIcon != null) {
                    e.Cancel = true;
                    Window.Hide();
                    return;
                }
                closing = true;
                if (Busy) { e.Cancel = true; Stop(); }
                else {
                    if (workspace!=null && projectDirty && !SaveWorkspace() &&
                        MessageBox.Show(Window,"Project changes could not be saved. Close and lose the unsaved changes?",
                            "Arcane",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) {
                        e.Cancel=true; closing=false; return;
                    }
                    draftSave.Stop();
                    CloseServices(); Unload(); server?.Dispose();
                }
            };
            Refresh();
        }

        void Draft(string text)
        {
            Prompt.Text = text;
            Prompt.CaretIndex = text.Length;
            Prompt.Focus();
        }

        void LocalContextHint()
        {
            if (!(Get<ComboBox>("Context").SelectedItem is int context) ||
                !(Get<ComboBox>("Limit").SelectedItem is int limit)) return;
            string available = context > limit
                ? (context - limit).ToString("N0") + " tokens for instructions, sources and chat if the reply uses its full limit."
                : "The reply limit fills this context. Reduce it or choose a larger context.";
            Label("LocalContextHint").Text = available + (context == Preferences.DefaultContext
                ? " 32K uses more memory. Choose a smaller context if loading fails." : "");
        }

        internal void Settings(bool open)
        {
            if (open) FullWindow();
            Get<Grid>("Overlay").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled = !open;
            if (!open) { pendingModel = null; if (!InLibrary) Prompt.Focus(); return; }
            Get<TextBox>("EnginePath").Text = settings.Engine;
            Get<TextBox>("Projector").Text = settings.TextOnly(settings.Engine) ? "" : projector;
            Get<TextBox>("Card").Text = settings.Card.ToString();
            Get<ComboBox>("Context").SelectedItem = settings.Context;
            Get<ComboBox>("Limit").SelectedItem = sessionLimit;
            Label("EngineDetails").Text = settings.Installed == null
                ? "Select arcane.exe from a trusted Windows build of Arcane."
                : settings.Description + " installed at " + settings.Installed;
            Label("SettingsError").Text = "";
            Get<TextBox>("EnginePath").Focus();
        }

        internal async Task SaveSettings()
        {
            string selected = Get<TextBox>("EnginePath").Text.Trim().Trim('"');
            var error = Label("SettingsError");
            if (!Preferences.IsEngine(selected)) { error.Text = "Choose arcane.exe or b70_engine.exe."; return; }
            if (!int.TryParse(Get<TextBox>("Card").Text, out int card) || card < 0) {
                error.Text = "Enter a GPU index starting at zero.";
                return;
            }
            int context = (int)Get<ComboBox>("Context").SelectedItem;
            string vision = settings.TextOnly(selected) ? "" : Get<TextBox>("Projector").Text;
            bool engineChanged = selected != settings.Engine;
            bool changed = engineChanged || card != settings.Card || context != settings.Context || projector != vision;
            try {
                settings.Save(Path.GetFullPath(selected), card, context, (int)Get<ComboBox>("Limit").SelectedItem);
            } catch (Exception ex) { error.Text = ex.Message; return; }
            if (settings.TextOnly(selected)) {
                overrideProjector = false;
                projector = "";
            } else if (projector != vision) {
                overrideProjector = true;
                projectorModel = model;
                projector = vision;
            }
            if (engineChanged && model != null) {
                var target = settings.ModelTarget;
                var family = Gguf.Inspect(model, target, out _, out var autoProjector);
                SelectProjector(model, target, family, autoProjector);
            }
            sessionLimit = settings.Limit;
            string resume = pendingModel;
            Settings(false);
            if (changed) { Unload(); browserModel = null; }
            Notice("");
            Refresh();
            if (InLibrary) await Scan();
            if (resume != null) await OpenModel(resume);
        }

        void Notice(string message, bool success = false)
        {
            Get<Border>("Banner").Background = new SolidColorBrush(success ? Color.FromRgb(223,247,237) : Color.FromRgb(255,241,229));
            Label("Notice").Foreground = success ? Brushes.DarkGreen : Brushes.SaddleBrown;
            Label("Notice").Text = message;
            Get<Border>("Banner").Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        void UpdateSend()
        {
            Label("Hint").Visibility = Prompt.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Button("Send").IsEnabled = Busy || pending.Count > 0 || !string.IsNullOrWhiteSpace(Prompt.Text);
            Button("Send").ToolTip = Busy ? "Stop (Esc)" : "Send (Enter)";
            Button("Talk").ToolTip=CanTalk ? "Talk to Arcane or dictate a draft" : "Dictate into this draft";
            System.Windows.Automation.AutomationProperties.SetName(Button("Send"), Busy ? "Stop" : "Send");
            Label("SendGlyph").Text = Busy ? "\uE71A" : "\uE74A";
            UpdateDestination();
        }

        void ShowFeatures(bool ready)
        {
            var row = Get<WrapPanel>("Features");
            row.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            row.Children.Clear();
            if (!ready) return;
            void Chip(string name, string help = null)
            {
                row.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(242,240,252)),
                    CornerRadius = new CornerRadius(6), Margin = new Thickness(0,0,6,3), Padding = new Thickness(7,2,7,2),
                    Child = new TextBlock { Text = name, FontSize = 12, Foreground = Brush("Violet") }, ToolTip = help });
            }
            var caps = Caps;
            if (Options.Raw) Chip(Options.Input);
            else {
                Chip("Text");
                if (caps.Images) Chip("Vision");
                if (caps.Video) Chip("Video");
                if (caps.Audio) Chip("Audio");
                if (caps.Thinking) Chip("Thinking");
                if (caps.Tools) Chip("Tools", "Review calls and enter tool results manually.");
            }
            if (caps.Json) Chip("JSON");
            if (caps.Context > 0) Chip(caps.Context.ToString("N0") + " context",
                server == null && caps.Context != settings.Context
                    ? "The worker reports " + caps.Context.ToString("N0") + " tokens. Settings requested " + settings.Context.ToString("N0") + "."
                    : "Maximum prompt and output tokens combined.");
            if (Engine?.Memory != null) Chip("≈ " + Engine.Memory, "Worker memory estimate at load. Integrated GPUs use shared memory.");
        }

        void Refresh(string status = null)
        {
            if (Sharing!=null && (server!=null || Sharing.Model!=browserModel || model==null || !AppsAllowed))
                Sharing.Dispose();
            bool connected = server != null;
            bool ready = connected || (Engine != null && Engine.Alive);
            foreach (string name in new[] {"NewChat", "Model", "Unload", "Settings", "TestGpu", "LibraryButton",
                "Configure", "Rescan", "Back", "UsePortable", "Releases", "Options", "Server", "CreationsButton", "Explore","Advanced"})
                Button(name).IsEnabled = !Busy;
            Get<StackPanel>("AdvancedPanel").Visibility = Get<StackPanel>("Details").Visibility =
                Label("Usage").Visibility = Label("Inputs").Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
            Label("AdvancedLabel").Text = advanced ? "Hide advanced" : "Advanced";
            Button("Attach").Visibility = CanAttach || PlainChat ? Visibility.Visible : Visibility.Collapsed;
            Button("Attach").ToolTip=CanAttach ? "Attach media or review project documents" : "Add documents to a project";
            System.Windows.Automation.AutomationProperties.SetName(Button("Attach"),(string)Button("Attach").ToolTip);
            Button("Attach").IsEnabled = Get<WrapPanel>("Attachments").IsEnabled = !Busy;
            Label("Inputs").Text = Options.Raw ? Options.Input + " · Single turn" : CanAttach ? Caps.Inputs : "Text only";
            Label("Hint").Text = !Options.Raw ? "Message Arcane…" : Options.Input == "Token IDs" ?
                "Enter token IDs separated by commas or spaces…" : "Complete a single prompt without chat history…";
            Label("Inputs").ToolTip = CanAttach ? Caps.Inputs : "Choose a compatible model and projector or connect to an Arcane server with media support.";
            Prompt.ToolTip = "Shift+Enter for a new line";
            Button("Quick").Visibility = LocalChat ? Visibility.Visible : Visibility.Collapsed;
            Button("Quick").IsEnabled = !Busy;
            RefreshApps();
            Button("Camera").IsEnabled = Button("Talk").IsEnabled = !Busy;
            Button("ShowWindow").Visibility=workspace==null && !Options.Raw && Caps.Images ? Visibility.Visible : Visibility.Collapsed;
            Button("ShowWindow").IsEnabled=!Busy;
            Button("Camera").Visibility = workspace==null && !Options.Raw && (!connected || Caps.Images) ? Visibility.Visible : Visibility.Collapsed;
            Button("Camera").ToolTip = Caps.Images ? "Take a photo or start a camera guide" : "Save a photo to Creations";
            Button("Talk").Visibility = Options.Raw ? Visibility.Collapsed : Visibility.Visible;
            Button("Model").IsEnabled = !Busy;
            Button("Settings").Visibility = Button("LibraryButton").Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            Label("ServerLabel").Text = connected ? "Disconnect" : "Connect to server";
            var toggle = Get<CheckBox>("SaveChats");
            toggle.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
            toggle.IsEnabled = !Busy && !historyError;
            Button("Memory").Visibility=toggle.Visibility;
            Button("Memory").IsEnabled=!Busy;
            if (older!=null) older.IsEnabled=!Busy;
            Button("CreationsButton").Visibility = Visibility.Visible;
            ShowFeatures(ready);
            Label("Privacy").MaxWidth = 412;
            Label("Privacy").TextTrimming = TextTrimming.CharacterEllipsis;
            Label("Privacy").ToolTip = Label("Privacy").Text;
            Button("TestGpu").Visibility = !connected && ready && !Busy ? Visibility.Visible : Visibility.Collapsed;
            Button("ClearChats").IsEnabled = !Busy && chats.Count > 0;
            Button("Unload").Visibility = advanced && !connected && ready && !Busy ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("Recent").IsEnabled = !Busy;
            Get<StackPanel>("Loading").Visibility = History.Count == 0 && Busy ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("WelcomeScroll").Visibility = Get<StackPanel>("Welcome").Visibility =
                !InLibrary && !InGallery && History.Count == 0 && !Busy ? Visibility.Visible : Visibility.Collapsed;
            bool selected = connected || model!=null && browserModel!=null;
            RefreshHome(selected);
            Label("ModelName").Text = connected ? server.Model : model == null ? "Choose model" : Path.GetFileNameWithoutExtension(model);
            if (!advanced && (connected || model != null))
                Label("ModelName").Text = System.Text.RegularExpressions.Regex.Replace(Label("ModelName").Text,
                    @"(?i)(?:[-_.](?:instruct|it|chat))?(?:[-_.](?:i?q\d[\w]*|f16|bf16))?(?:\.gguf)?$", "").Replace('-',' ');
            Button("Model").ToolTip = connected ? "Switch model or server · "+server.Model : model ?? "Open a GGUF model (Ctrl+O)";
            Label("Status").Text = status ?? (Sharing?.Stopped==false ? "Sharing AI" : ready ? "Ready" : selected ? "Standby" : "Idle");
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill = Busy ? Brush("Violet")
                : ready ? Brushes.SeaGreen : Brushes.SlateGray;
            Label("Runtime").Text = connected ? server.Address : ready ? Engine.Device
                : !Preferences.IsEngine(settings.Engine) ? "No engine selected"
                : settings.Engine == settings.Installed ? settings.Description : "Portable · GPU " + settings.Card;
            Label("Runtime").ToolTip = connected ? server.RuntimeDetails : (ready ? Engine.Device + "\n" : "") + settings.Engine;
            Prompt.IsReadOnly = Busy;
            RefreshServices();
            CompanionLayout();
            UpdateSend();
            RefreshWorkspace();
        }

        void Recents()
        {
            var items = Get<StackPanel>("Recent").Children;
            items.Clear();
            var names = new Dictionary<string,int>();
            foreach (var chat in chats) {
                string title = ChatName(chat);
                if (drafts.ContainsKey(chat)) title = "Draft · " + title;
                names.TryGetValue(title,out int same);
                names[title]=same+1;
                var item = new Button {
                    Content = new TextBlock { Text = same == 0 ? title : "(" + (same+1) + ") " + title,
                        TextTrimming = TextTrimming.CharacterEllipsis },
                    ToolTip = title,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = chat == History ? new SolidColorBrush(Color.FromRgb(226,222,250)) : Brushes.Transparent,
                    Foreground = chat == History ? Brush("Violet") : Brush("Ink"),
                    Margin = new Thickness(0,1,0,1)
                };
                item.Click += (_, e) => OpenChat(chat);
                items.Add(RecentRow(chat,item));
            }
        }

        ChatDraft CaptureDraft() => new ChatDraft {
            Text=Prompt.Text,Start=Prompt.SelectionStart,Length=Prompt.SelectionLength,Files=pending.ToArray(),Format=makeFormat,
            RepairBase=repairBase
        };

        void RestoreDraft(ChatDraft draft)
        {
            makeFormat=draft?.Format;
            repairBase=draft?.RepairBase;
            pending.Clear();
            if (draft!=null) pending.AddRange(draft.Files);
            Prompt.Text=draft?.Text ?? "";
            Prompt.Select(draft?.Start ?? 0,draft?.Length ?? 0);
            ShowFiles();
        }

        void ParkDraft()
        {
            if (workspace!=null) { SaveWorkspace(); return; }
            if (Prompt.Text.Length > 0 || pending.Count > 0) {
                drafts[History] = CaptureDraft();
                if (!chats.Contains(History)) chats.Insert(0,History);
            } else if (History.Count == 0) chats.Remove(History);
        }

        void OpenChat(List<Turn> chat)
        {
            if (chat == History) { ShowLibrary(false); Prompt.Focus(); return; }
            SelectChat(chat);
        }

        internal void SelectChat(List<Turn> chat)
        {
            if (workspace!=null && chat==History) { ShowLibrary(false); return; }
            if (workspace!=null && chat!=History) {
                if (projectDirty && !SaveWorkspace()) return;
                workspace=null;
                RestoreChat(chat);
                return;
            }
            if (chat != History) ParkDraft();
            RestoreChat(chat);
        }

        void RestoreChat(List<Turn> chat)
        {
            ShowLibrary(false);
            History = chat;
            drafts.TryGetValue(chat,out var draft);
            drafts.Remove(chat);
            RestoreDraft(draft);
            Redraw();
            Label("Usage").Text = "";
            Notice("");
            Recents();
            Refresh();
            Get<ScrollViewer>("Scroll").ScrollToEnd();
            Prompt.Focus();
        }

        async Task PickModel()
        {
            var dialog = new OpenFileDialog { Title = "Choose a local model", Filter = "GGUF model|*.gguf" };
            if (dialog.ShowDialog(Window) == true) await OpenModel(dialog.FileName);
        }

        internal async Task OpenModel(string path,CancellationToken external=default(CancellationToken))
        {
            if (Busy || closing) return;
            if (!Preferences.IsEngine(settings.Engine)) {
                pendingModel = path;
                Settings(true);
                return;
            }
            if (!File.Exists(path) || !path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) {
                Notice("Choose an existing .gguf file.");
                return;
            }
            var target=settings.ModelTarget;
            var summary = Gguf.Inspect(path, target, out var warning, out var autoProjector);
            if (warning && external.CanBeCanceled) throw new ArgumentException("Review this model in the Desktop library first.");
            if (warning && MessageBox.Show(Window, summary + "\n\nTry loading this model anyway?",
                "Check model compatibility", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            ShowLibrary(false);
            Unload();
            SelectProjector(path, target, summary, autoProjector);
            browserModel = null;
            model = path;
            await Run(null,external:external);
        }

        void SelectProjector(string path, EngineProfile target, string summary, bool autoProjector)
        {
            if (!target.AllowsProjector(summary) || !overrideProjector ||
                (projectorModel != null && !string.Equals(projectorModel, path, StringComparison.OrdinalIgnoreCase))) {
                overrideProjector = false;
                projector = autoProjector ? Gguf.ProjectorFor(path, target, summary) : "";
            }
            projectorModel = path;
        }

        internal Task Send() => SendMessage(null);

        async Task SendMessage(Turn retry,int retryLimit=0)
        {
            // Read-only /btw checks work even while a generation is actively running,
            // leaving the in-flight task and history untouched.
            if (retry==null && CheckIn.Command(Prompt.Text)) {
                var question=Prompt.Text;
                Prompt.Clear();
                OpenCheckIn(question);
                return;
            }
            if (Busy || (retry==null && string.IsNullOrWhiteSpace(Prompt.Text) && pending.Count == 0)) return;
            if (retry==null && Repair(makeFormat) && (History.Count==0 || repairBase!=History[History.Count-1] ||
                repairBase.Raw || Creations.Source(repairBase.Text,".html")==null)) {
                Notice("The page changed. Choose Auto under Make or start a fix from the latest page.");
                return;
            }
            if (retry?.RepairMode!=null && (!CanMake || History.Count<3 || History[History.Count-3].Raw ||
                Creations.Source(History[History.Count-3].Text,".html")==null)) {
                Notice("Use a plain chat without attachments to retry this repair.");
                return;
            }
            if (retry==null && History.Count > 0 && History[History.Count-1].Calls.Count > 0) {
                Notice("Submit the requested tool results first or start a new chat.");
                return;
            }
            if (retry==null && !string.IsNullOrEmpty(makeFormat) && !CanMake) {
                Notice("Use a plain chat without attachments or choose Auto under Make.");
                return;
            }
            if (retry==null && makeFormat==null && LocalChat && pending.Count == 0 &&
                (ReviewMemory(Prompt.Text.Trim()) || QuestionRequest(Prompt.Text.Trim()) || HandleLocal(Prompt.Text.Trim()))) return;
            if (server == null) {
                if (model == null) {
                    ShowLibrary(true);
                    Notice(retry==null ? "Choose a model, then send your message. Your draft is waiting." :
                        "Choose a model, then retry the answer in chat.",true);
                    return;
                }
                if (!Preferences.IsEngine(settings.Engine)) { Settings(true); return; }
            }
            if (retry!=null) {
                if (Options.Raw && retry.Files.Count!=0) { Notice("Choose Chat mode to retry a message with attachments."); return; }
                await Run(retry.Text,spoken:retry.Spoken,allowApps:false,retry:retry,retryLimit:retryLimit);
                return;
            }
            if (Options.Raw && pending.Count != 0) { Notice("Remove attachments or choose Chat mode."); return; }
            string text=Options.Raw ? Prompt.Text : string.IsNullOrWhiteSpace(Prompt.Text) ? "Describe the attached media." : Prompt.Text.Trim();
            if (workspace==null && makeFormat==null && AppsAllowed && pending.Count==0) {
                foreach (string name in new List<string>(profiles.Keys)) {
                    if (!AppGuide.Requests(text,name) || enabledApps.Exists(a=>a.Name==name)) continue;
                    ShowApps(name);
                    if (Busy || !enabledApps.Exists(a=>a.Name==name)) return;
                }
            }
            await Run(text,allowApps:makeFormat==null,fromComposer:true);
        }

        internal void Stop() { cancel?.Cancel(); }

        internal void Unload()
        {
            Engine?.Dispose();
            Engine = null;
        }

        Button older;
        void Redraw(int visible=12)
        {
            playback?.Cancel();
            Get<StackPanel>("Messages").Children.Clear();
            older=null;
            int first=Math.Max(0,History.Count-visible);
            while (first>0 && History[first].Role!="user") first--;
            if (first>0) {
                int next=History.Count-first+24;
                older=ActionButton("Show earlier messages ("+first+")",()=>{
                    if (Busy) return;
                    var scroll=Get<ScrollViewer>("Scroll");
                    double distance=scroll.ExtentHeight-scroll.VerticalOffset;
                    Redraw(next);
                    scroll.UpdateLayout();
                    scroll.ScrollToVerticalOffset(Math.Max(0,scroll.ExtentHeight-distance));
                });
                older.HorizontalAlignment=HorizontalAlignment.Center;
                older.IsEnabled=!Busy;
                Get<StackPanel>("Messages").Children.Add(older);
            }
            for (int i=first;i<History.Count;i++) AddMessage(History[i]);
        }

        async Task Run(string prompt, bool test = false, bool continuation = false, bool spoken = false, bool allowApps = true,
            System.Windows.Media.Imaging.BitmapSource view=null,CancellationToken external=default(CancellationToken),Turn retry=null,
            int retryLimit=0,bool fromComposer=false)
        {
            ProjectRequestReview projectInput=null;
            string repairMode=retry!=null ? retry.RepairMode :
                fromComposer && !spoken && Repair(makeFormat) ? makeFormat : null;
            if (workspace!=null && (prompt!=null || continuation)) {
                if (external.CanBeCanceled || !PlainChat || continuation || pending.Count>0 || view!=null) {
                    Notice("Projects use text chat. Remove attachments and turn off tools or raw and structured output, or start a new chat.");
                    return;
                }
                try {
                    var format=retry!=null ? retry.CreationFormat : makeFormat ?? Creations.Intent(prompt,CurrentFile(History));
                    projectInput=PrepareProject(prompt,retry,repairMode,!spoken && (fromComposer || retry!=null) &&
                        (repairMode!=null || format==".html"),server==null && !spoken && format==null && repairMode==null);
                    if (projectInput==null) return;
                } catch (Exception ex) { Notice(ex.Message); return; }
                allowApps=false;
            }
            cancel = external.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(external) : new CancellationTokenSource();
            var token = cancel.Token;
            Notice("");
            Label("Usage").Text = "";
            Turn reply = null, question = null, previousAnswer = null;
            ChatDraft submitted=null;
            ReplyStream stream = null;
            Action<bool> update = null;
            var scroll = Get<ScrollViewer>("Scroll");
            try {
                if (server == null && (Engine == null || !Engine.Alive)) {
                    Unload();
                    Refresh("Loading…");
                    Engine = new Worker(settings.Engine, model, settings.Card, settings.Context, projector, Options.Raw);
                    using (token.Register(Engine.Abort)) await Task.Run(Engine.Load, token);
                    token.ThrowIfCancellationRequested();
                    RememberBrowserModel();
                }
                if (test) {
                    Refresh("Testing…");
                    var turnsForTest = new[] { new Turn("user", "Reply with the digit 4.") };
                    int generated;
                    using (token.Register(Engine.Abort))
                        generated = await Task.Run(() => Engine.Generate(turnsForTest, 1, _ => { },
                            Options.Raw ? new Generation { Input = "Raw prompt" } : null), token);
                    token.ThrowIfCancellationRequested();
                    if (generated != 1) throw new InvalidDataException("The engine returned no test token. Try a different model.");
                    Notice("GPU test passed on " + Engine.Device + ". The engine generated one token with this model.", true);
                    return;
                }
                if (prompt == null && !continuation) return;
                Options.Validate(Caps);
                Turn guide=null;
                if (view!=null) {
                    var features=Caps;
                    guide=await Task.Run(()=>GuideQuestion(prompt,view,features),token);
                    token.ThrowIfCancellationRequested();
                } else if (!continuation && !test && workspace==null && pending.Count==0 && !Options.Raw && !string.IsNullOrWhiteSpace(prompt)) {
                    var screenTarget=ScreenVision.DetectIntent(prompt);
                    if (screenTarget!=ScreenCaptureTarget.None) {
                        if (!Caps.Images) {
                            string msg="Connect a vision model (such as local Studio Vision) to look at your screen.";
                            Notice(msg);
                            if (spoken) throw new IOException(msg);
                            return;
                        }
                        var features=Caps;
                        var captureFn=ScreenCaptureProvider ?? ScreenVision.Capture;
                        var frame=await Task.Run(()=>captureFn(screenTarget),token);
                        token.ThrowIfCancellationRequested();
                        if (spoken && PanelOpen("VoiceOverlay")) {
                            Get<Image>("VoicePhoto").Source=frame;
                            Label("VoiceIcon").Visibility=Visibility.Collapsed;
                        }
                        guide=await Task.Run(()=>ScreenVision.ScreenQuestion(prompt,frame,features,screenTarget==ScreenCaptureTarget.ActiveWindow),token);
                        token.ThrowIfCancellationRequested();
                    }
                }
                string appData=null;
                if (!continuation && allowApps && AppsAllowed && pending.Count==0 && enabledApps.Count>0) {
                    var steps=AppStep.Parse(prompt,enabledApps);
                    if (steps.Count>0) {
                        appData=await UseApps(steps,token);
                        if (appData==null) return;
                    }
                }
                if (!continuation) {
                    question = new Turn("user", prompt) { Raw = Options.Raw, Spoken = spoken };
                    if (retry!=null) {
                        // Keep both originals available until the replacement stream succeeds.
                        question.Files.AddRange(retry.Files);
                        previousAnswer=History[History.Count-1];
                        History.RemoveRange(History.Count-2,2);
                    } else {
                        if (!spoken && !external.CanBeCanceled) submitted=CaptureDraft();
                        question.Files.AddRange(pending);
                        RestoreDraft(null);
                    }
                    History.Add(question);
                    if (workspace==null) {
                        chats.Remove(History);
                        chats.Insert(0, History);
                    }
                    Recents();
                }
                var turns = Options.Raw || projectInput?.IncludePrevious==false ? new[] {question} : History.FindAll(t => !t.Raw).ToArray();
                if (guide!=null) turns[turns.Length-1]=guide;
                if (appData!=null) {
                    // The picker sees only the person's words. Only the answer model gets a view.
                    var request=guide ?? new Turn("user",prompt);
                    request.Text+=appData;
                    turns[turns.Length-1]=request;
                }
                string create = null;
                if ((fromComposer || retry!=null) && !external.CanBeCanceled && guide==null && appData==null &&
                    !spoken && PlainChat && question!=null && question.Files.Count==0) {
                    question.RepairMode=repairMode;
                    question.CreationFormat=question.RepairMode!=null ? ".html" : retry!=null ? retry.CreationFormat :
                        submitted.Format ?? Creations.Intent(question.Text,CurrentFile(History));
                    if (!string.IsNullOrEmpty(question.CreationFormat)) create=question.CreationFormat;
                }
                bool editLines=question?.RepairMode==EditLines;
                int requestLimit=create==null ? sessionLimit : retryLimit>0 ? retryLimit : FileLimit(question?.RepairMode);
                string source=null;
                WebEdits.Scope scope=null;
                if (editLines) {
                    source=Creations.Source(turns[turns.Length-2].Text,".html");
                    // Keep line numbers and JSON instructions out of the transcript.
                    // This request is self-contained even on a small context.
                    scope=WebEdits.ScriptScope(source,question.Text);
                    string brief=scope==null ? "Here is the current web page with numbered lines." :
                        "Edit only the JavaScript on lines "+scope.First+" through "+scope.Last+" of this web page. Use the page line numbers.";
                    turns=new[] { new Turn("user",brief),
                        new Turn("assistant",WebEdits.Numbered(source,scope)),new Turn("user",question.Text+WebEdits.Guide) };
                } else if (create != null) {
                    bool revisingPage=create==".html" && (LastWebPage(turns)!=null ||
                        (turns.Length>=2 && UnsavedPage(turns[turns.Length-2])!=null));
                    bool fresh=create==".html" && projectInput?.FreshBrowserData==true;
                    turns[turns.Length-1] = new Turn("user",question.Text + Creations.Guide(create,revisingPage && !fresh) +
                        (fresh ? " Start from the current reference data. Earlier versions may contain outdated values." : ""));
                }
                if (server == null && !external.CanBeCanceled && question != null && Options.Structured && !Options.Raw)
                    turns[turns.Length-1] = Options.ForLocalChat(turns[turns.Length-1]);
                if (!string.IsNullOrEmpty(projectInput?.Material))
                    turns[turns.Length-1]=new Turn("user",projectInput.Material+"\nRequest\n"+turns[turns.Length-1].Text);
                Redraw();
                reply = new Turn("assistant", "") { Raw = Options.Raw, Spoken=spoken, CreationFormat=create, RepairMode=question?.RepairMode,
                    Building=create==".html" || create==".scad", Sources=projectInput?.Summary,
                    WebSources=projectInput?.WebSources,FreshBrowserData=projectInput?.FreshBrowserData==true };
                reply.ReadOnce=appData!=null && !spoken && AppStep.ReadAloud(prompt);
                History.Add(reply);
                update = AddMessage(reply, true);
                Refresh("Generating…");
                scroll.ScrollToEnd();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                double? firstVisibleMs=null;
                stream = new ReplyStream(reply, () => {
                    if (!firstVisibleMs.HasValue && !string.IsNullOrWhiteSpace(reply.Text))
                        firstVisibleMs=timer.Elapsed.TotalMilliseconds;
                    if (spoken && replyAudio?.IsCancellationRequested!=true && PanelOpen("VoiceOverlay") && reply.Text.Length>0) {
                        ShowVoiceText(reply.Text);
                        liveSpeech?.Push(reply.Text,false);
                    }
                    bool follow = scroll.ScrollableHeight - scroll.VerticalOffset < 30;
                    update(false);
                    if (follow) scroll.ScrollToEnd();
                });
                var generation=spoken ? Options.ForVoice(Caps,!Guiding && Check("ShortVoice").IsChecked==true) : Options;
                generation=ForPersonalChat(generation,!external.CanBeCanceled && appData==null && !continuation && (allowApps || !spoken));
                if (!string.IsNullOrWhiteSpace(projectInput?.Instructions)) {
                    generation=generation.Copy();
                    generation.SystemPrompt=(generation.SystemPrompt+"\nProject instructions\n"+projectInput.Instructions).TrimStart();
                }
                if (editLines) generation=WebEdits.Options(generation,Caps.Json || server?.Compatible==true);
                // External API callers own their history. A keeper needs the original
                // prefix to recognize its archived conversations and provide recall.
                ChatContext compact=null;
                if (!editLines && settings.AutoCompact && !generation.Raw && !external.CanBeCanceled && server?.UsesKeeper!=true &&
                    turns.Length>=3) {
                    int capacity=Caps.Context>0 ? Caps.Context : ServerContext>0 ? ServerContext : DefaultServerContext;
                    compact=new ChatContext(capacity,create,question?.Text);
                }
                int count;
                if (server != null) {
                    if (!server.Compatible || server.UsesKeeper || Options.Resume) server.Session = editLines || projectInput!=null ? "edit-"+Guid.NewGuid().ToString("N") :
                        sessionIds.GetValue(History,_=>"desktop-"+Guid.NewGuid().ToString("N"));
                    count = await server.Generate(turns,requestLimit,generation,reply,stream.Push,token,compact);
                } else {
                    bool reading=false;
                    void Reading() => Window.Dispatcher.Invoke(() => {
                        if (token.IsCancellationRequested) return;
                        reading=true;
                        Label("Status").Text="Reading "+Caps.PromptTokens.ToString("N0")+" tokens…";
                    });
                    void Push(string text) => Window.Dispatcher.Invoke(() => {
                        if (token.IsCancellationRequested) return;
                        if (reading) {
                            Label("Status").Text="Generating…";
                            reading=false;
                        }
                        stream.Push(text);
                    });
                    using (token.Register(Engine.Abort))
                        count = await Task.Run(() => Engine.Generate(turns, requestLimit, Push, generation, () => Push("<think>"),
                            beforePrefill:Reading,compact:compact), token);
                }
                token.ThrowIfCancellationRequested();
                reply.ShortenedExchanges = compact?.Shortened ?? 0;
                reply.ReplyBudget = requestLimit;
                reply.OutputTokens = count;
                reply.Metrics = Caps.Metrics(count, timer.Elapsed.TotalSeconds,
                    server==null ? Engine.DecodeRate : null,server==null ? Engine.PromptMs : null);
                if (server == null && Engine.Restored.HasValue)
                    reply.Metrics += "   ·   " + Engine.Restored.Value.ToString("N0") + " prompt tokens reused";
                if (server?.Restored!=null && server.Restored.Value<=Caps.PromptTokens)
                    reply.Metrics += "   ·   " + server.Restored.Value.ToString("N0") + " prompt tokens reused";
                stream.Finish();
                if (server==null && !external.CanBeCanceled && count>0 && Caps.PromptTokens>0) {
                    double elapsedMs=timer.Elapsed.TotalMilliseconds;
                    if (!firstVisibleMs.HasValue && !string.IsNullOrWhiteSpace(reply.Text)) firstVisibleMs=elapsedMs;
                    reply.Measurement=BenchmarkExport.Create(Engine.ModelFile,Engine.ModelBytes,Engine.Architecture,
                        Engine.Device,Engine.Baseline,Caps.Context,Caps.PromptTokens,Engine.Restored,Engine.PromptMs,
                        count,Engine.DecodeRate,firstVisibleMs,elapsedMs,Array.Exists(turns,t=>t.Files.Count!=0));
                }
                var reason = server == null ? Engine.LimitReason : server.Status;
                if (server == null && create == null && reply.Text.Length == 0 &&
                    reply.Reasoning.Length == 0 && reply.Calls.Count == 0) {
                    if (reason == "Reply limit reached")
                        throw new ArgumentException("Reply limit reached before an answer. Increase the reply limit and try again.");
                    if (reason == "Context full")
                        throw new ArgumentException("Context full before an answer. Start a new chat or use a larger context.");
                }
                if (server == null && generation.Structured && reply.Text.Length == 0 && reply.Reasoning.Length == 0)
                    throw new ArgumentException("The model returned no JSON. Ask for a JSON object and name the fields you need.");
                if (retry!=null && string.IsNullOrWhiteSpace(reply.Text) && reply.Calls.Count==0)
                    throw new InvalidDataException(reply.Notice ?? "The model returned no answer.");
                if (reply.Text.Length == 0 && reply.Reasoning.Length == 0 && reply.Calls.Count == 0 &&
                    (create==null || reason==null))
                    throw new InvalidDataException("The model returned no text. Try another prompt.");
                if (reason=="Reply limit reached") {
                    reply.HitReplyLimit=requestLimit;
                    if (create!=null) {
                        reply.FileRetryLimit=LargerFileLimit(requestLimit,FileContext,Caps.PromptTokens);
                        reply.Notice="The model ran out of room in this reply (up to "+requestLimit.ToString("N0")+
                            " tokens). "+(reply.FileRetryLimit>0 ? "Try a larger reply limit or a smaller file." : "Try a smaller file.");
                    }
                    else if (reply.Notice==null) reply.Notice="Reply limit reached ("+requestLimit+" tokens). The answer may be incomplete.";
                }
                if (reason=="Context full") reply.Notice="The conversation and reply filled the model’s context. "+
                    "Start a new chat or use a larger context.";
                if (reason != null && reply.Notice == null) reply.Notice = reason + ". The answer may be incomplete.";
                if (editLines && reply.Notice==null && reply.Calls.Count==0) {
                    var revised=WebEdits.Apply(source,reply.Text,out string error,scope);
                    if (revised==null) reply.Notice=error;
                    else reply.Text=revised;
                }
                if (create!=null && reply.Notice==null && reply.Calls.Count==0) FinishFile(reply);
                if (previousAnswer?.RepairMode!=null && previousAnswer.Notice==null && reply.Notice!=null)
                    throw new ArgumentException(reply.Notice);
                Label("Usage").Text = reason ?? (count > 0 ? count + (count == 1 ? " token" : " tokens") : "Done");
            } catch (Exception ex) {
                if (token.IsCancellationRequested || !(ex is ArgumentException)) Unload();
                if (previousAnswer!=null) {
                    if (reply!=null) History.Remove(reply);
                    History.Remove(question);
                    History.Add(retry);
                    History.Add(previousAnswer);
                    reply=null;
                    Recents();
                } else if (reply != null) {
                    reply.Calls.Clear();
                    if (reply.Text.Length == 0 && reply.Reasoning.Length == 0) {
                        History.Remove(reply);
                        reply = null;
                        if (question != null) {
                            History.Remove(question);
                            if (History.Count == 0) chats.Remove(History);
                            Recents();
                            if (submitted!=null) RestoreDraft(submitted);
                            else if (!(spoken && replyAudio?.IsCancellationRequested==true && PanelOpen("VoiceOverlay"))) {
                                Draft(prompt);
                                AddFiles(question.Files);
                            }
                        }
                    } else reply.Notice = token.IsCancellationRequested ? "Stopped before completion." : "Response interrupted.";
                }
                if (continuation && reply == null) {
                    while (History.Count > 0 && History[History.Count-1].Role == "tool") History.RemoveAt(History.Count-1);
                }
                if (reply == null) Redraw();
                if (token.IsCancellationRequested) Label("Usage").Text = "Stopped";
                if (retry!=null) Notice((token.IsCancellationRequested ? "Retry stopped." : "Retry failed.") +
                    " Kept the previous answer." + (token.IsCancellationRequested ? "" : " " + ex.Message));
                else if (!token.IsCancellationRequested) Notice(ex.Message+(submitted?.Format==EditLines && reply==null ?
                    " You can switch to a complete page under Make." : ""));
            } finally {
                if (reply != null) {
                    if (reply.CreationFormat!=null && reply.Notice!=null)
                        reply.Notice="No file was saved. "+reply.Notice;
                    bool follow = scroll.ScrollableHeight - scroll.VerticalOffset < 30;
                    update(true);
                    SaveCurrentChat();
                    if (follow) scroll.ScrollToEnd();
                }
                EndOperation();
            }
        }
    }
}
