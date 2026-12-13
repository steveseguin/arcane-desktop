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
        readonly List<List<Turn>> chats = new List<List<Turn>>();
        internal List<Turn> History { get; private set; } = new List<Turn>();
        internal Worker Engine { get; private set; }
        string model, pendingModel;
        CancellationTokenSource cancel;
        bool closing;
        bool Busy => cancel != null;
        T Get<T>(string name) => (T)Window.FindName(name);
        TextBlock Label(string name) => Get<TextBlock>(name);
        Button Button(string name) => Get<Button>(name);
        Brush Brush(string key) => (Brush)Window.Resources[key];
        bool Editing => Get<Grid>("Overlay").Visibility == Visibility.Visible;

        internal ChatWindow(Preferences preferences)
        {
            settings = preferences;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            Window.Icon = (ImageSource)Window.Resources["Mark"];
            Prompt = Get<TextBox>("Prompt");
            Get<ComboBox>("Context").ItemsSource = Preferences.Contexts;
            Get<ComboBox>("Limit").ItemsSource = Preferences.Limits;
            Button("Browse").Click += (_, e) => {
                var dialog = new OpenFileDialog { Title = "Choose a trusted Arcane engine",
                    Filter = "Arcane engine|arcane.exe;b70_engine.exe" };
                if (dialog.ShowDialog(Window) == true) Get<TextBox>("EnginePath").Text = dialog.FileName;
            };
            Button("Settings").Click += (_, e) => Settings(true);
            Button("Cancel").Click += (_, e) => Settings(false);
            Button("Apply").Click += async (_, e) => await SaveSettings();
            Button("Model").Click += async (_, e) => await PickModel();
            Button("Unload").Click += (_, e) => { Unload(); model = null; Refresh(); ShowLibrary(true); };
            InitializeLibrary();
            Button("NewChat").Click += (_, e) => SelectChat(new List<Turn>());
            Button("ClearChats").Click += (_, e) => {
                if (MessageBox.Show(Window, "Remove all chats from this session?", "Clear chats",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) {
                    chats.Clear();
                    SelectChat(new List<Turn>());
                }
            };
            Button("Explain").Click += (_, e) => Draft("Explain how GPS works in simple terms.");
            Button("Write").Click += (_, e) => Draft("Draft a short thank-you note for ");
            Button("Code").Click += (_, e) => Draft("Show me how to sort a list in Python.");
            Button("Dismiss").Click += (_, e) => Notice("");
            Button("Send").Click += async (_, e) => { if (Busy) Stop(); else await Send(); };
            Prompt.TextChanged += (_, e) => UpdateSend();
            Window.PreviewKeyDown += async (_, e) => {
                if (e.Key == Key.Escape) {
                    if (Editing) Settings(false);
                    else if (InLibrary && !Busy) ShowLibrary(false);
                    else Stop();
                    e.Handled = true;
                } else if (!Busy && !Editing && !e.IsRepeat) {
                    if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) {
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
            Window.Closing += (_, e) => {
                closing = true;
                if (Busy) { e.Cancel = true; Stop(); }
                else Unload();
            };
            Refresh();
        }

        void Draft(string text)
        {
            Prompt.Text = text;
            Prompt.CaretIndex = text.Length;
            Prompt.Focus();
        }

        internal void Settings(bool open)
        {
            Get<Grid>("Overlay").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Workspace").IsEnabled = !open;
            if (!open) { pendingModel = null; if (!InLibrary) Prompt.Focus(); return; }
            Get<TextBox>("EnginePath").Text = settings.Engine;
            Get<TextBox>("Card").Text = settings.Card.ToString();
            Get<ComboBox>("Context").SelectedItem = settings.Context;
            Get<ComboBox>("Limit").SelectedItem = settings.Limit;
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
            bool changed = selected != settings.Engine || card != settings.Card || context != settings.Context;
            try {
                settings.Save(Path.GetFullPath(selected), card, context, (int)Get<ComboBox>("Limit").SelectedItem);
            } catch (Exception ex) { error.Text = ex.Message; return; }
            string resume = pendingModel;
            Settings(false);
            if (changed) Unload();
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
            Button("Send").IsEnabled = Busy || !string.IsNullOrWhiteSpace(Prompt.Text);
            Button("Send").ToolTip = Busy ? "Stop (Esc)" : "Send (Enter)";
            System.Windows.Automation.AutomationProperties.SetName(Button("Send"), Busy ? "Stop" : "Send");
            Label("SendGlyph").Text = Busy ? "\uE71A" : "\uE74A";
        }

        void Refresh(string status = null)
        {
            bool ready = Engine != null && Engine.Alive;
            foreach (string name in new[] {"NewChat", "Model", "Unload", "Settings", "TestGpu", "LibraryButton",
                "Configure", "Rescan", "Back", "UsePortable", "Releases"})
                Button(name).IsEnabled = !Busy;
            Button("TestGpu").Visibility = ready && !Busy ? Visibility.Visible : Visibility.Collapsed;
            Button("ClearChats").IsEnabled = !Busy && chats.Count > 0;
            Button("Unload").Visibility = ready && !Busy ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("Recent").IsEnabled = !Busy;
            Get<StackPanel>("Loading").Visibility = History.Count == 0 && Busy ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("Welcome").Visibility = !InLibrary && History.Count == 0 && !Busy ? Visibility.Visible : Visibility.Collapsed;
            Label("Intro").Text = ready ? "Your model is ready. Ask a question or try a prompt."
                : !Preferences.IsEngine(settings.Engine) ? "Select arcane.exe in Engine settings to get started."
                : "Choose a GGUF model to start chatting on this PC.";
            Label("ModelName").Text = model == null ? "Choose model" : Path.GetFileNameWithoutExtension(model);
            Button("Model").ToolTip = model ?? "Open a GGUF model (Ctrl+O)";
            Label("Status").Text = status ?? (ready ? "Ready" : "Idle");
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill = Busy ? Brush("Violet")
                : ready ? Brushes.SeaGreen : Brushes.SlateGray;
            Label("Runtime").Text = ready ? Engine.Device
                : !Preferences.IsEngine(settings.Engine) ? "No engine selected"
                : settings.Engine == settings.Installed ? settings.Description : "Portable · GPU " + settings.Card;
            Label("Runtime").ToolTip = (ready ? Engine.Device + "\n" : "") + settings.Engine;
            Prompt.IsReadOnly = Busy;
            UpdateSend();
        }

        void Recents()
        {
            var items = Get<StackPanel>("Recent").Children;
            items.Clear();
            foreach (var chat in chats) {
                var item = new Button {
                    Content = new TextBlock { Text = chat[0].Text.Replace('\n',' ').Replace('\r',' '),
                        TextTrimming = TextTrimming.CharacterEllipsis },
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = chat == History ? new SolidColorBrush(Color.FromRgb(226,222,250)) : Brushes.Transparent,
                    Foreground = chat == History ? Brush("Violet") : Brush("Ink"),
                    Margin = new Thickness(0,1,0,1)
                };
                item.Click += (_, e) => SelectChat(chat);
                items.Add(item);
            }
        }

        internal void SelectChat(List<Turn> chat)
        {
            ShowLibrary(false);
            History = chat;
            Get<StackPanel>("Messages").Children.Clear();
            foreach (var turn in chat) AddMessage(turn);
            Prompt.Clear();
            Label("Usage").Text = "";
            Notice("");
            Recents();
            Refresh();
            Get<ScrollViewer>("Scroll").ScrollToEnd();
            Prompt.Focus();
        }

        TextBox AddMessage(Turn turn)
        {
            bool user = turn.Role == "user";
            var body = new TextBox {
                Text = turn.Text, IsReadOnly = true, IsUndoEnabled = false, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Brush("Ink"), FontSize = 16,
                TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0)
            };
            var panel = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(2,0,0,6) };
            if (!user) {
                var copy = new Button { Content = "Copy", Padding = new Thickness(7,2,7,2),
                    FontSize = 12, Foreground = Brush("Muted") };
                copy.Click += (_, e) => {
                    try { if (body.Text.Length > 0) Clipboard.SetText(body.Text); }
                    catch (System.Runtime.InteropServices.ExternalException) { Notice("Clipboard unavailable. Try again."); }
                };
                DockPanel.SetDock(copy, Dock.Right);
                header.Children.Add(copy);
                header.Children.Add(new Image { Source = Window.Icon, Width = 18, Height = 18, Margin = new Thickness(0,0,8,0) });
            }
            header.Children.Add(new TextBlock { Text = user ? "You" : "Arcane", FontWeight = FontWeights.SemiBold,
                Foreground = user ? Brush("Muted") : Brush("Violet"), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(header);
            panel.Children.Add(body);
            Get<StackPanel>("Messages").Children.Add(new Border {
                Background = user ? new SolidColorBrush(Color.FromRgb(241,240,251)) : Brushes.Transparent,
                CornerRadius = new CornerRadius(15), Padding = new Thickness(15,13,15,15),
                Margin = new Thickness(0,0,0,12), Child = panel
            });
            return body;
        }

        async Task PickModel()
        {
            var dialog = new OpenFileDialog { Title = "Choose a local model", Filter = "GGUF model|*.gguf" };
            if (dialog.ShowDialog(Window) == true) await OpenModel(dialog.FileName);
        }

        internal async Task OpenModel(string path)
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
            var summary = Gguf.Inspect(path, settings.Edition, out var warning);
            if (warning && MessageBox.Show(Window, summary + "\n\nTry loading this model anyway?",
                "Check model compatibility", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            ShowLibrary(false);
            Unload();
            model = path;
            await Run(null);
        }

        internal async Task Send()
        {
            if (Busy || string.IsNullOrWhiteSpace(Prompt.Text)) return;
            if (model == null) {
                await PickModel();
                if (Engine == null) return;
            }
            if (!Preferences.IsEngine(settings.Engine)) { Settings(true); return; }
            await Run(Prompt.Text.Trim());
        }

        internal void Stop()
        {
            cancel?.Cancel();
        }

        internal void Unload()
        {
            Engine?.Dispose();
            Engine = null;
        }

        async Task Run(string prompt, bool test = false)
        {
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            Notice("");
            Label("Usage").Text = "";
            Turn reply = null;
            try {
                if (Engine == null || !Engine.Alive) {
                    Unload();
                    Refresh("Loading…");
                    Engine = new Worker(settings.Engine, model, settings.Card, settings.Context);
                    using (token.Register(Engine.Abort)) await Task.Run(Engine.Load, token);
                    token.ThrowIfCancellationRequested();
                }
                if (test) {
                    Refresh("Testing…");
                    var turnsForTest = new[] { new Turn("user", "Reply with the digit 4.") };
                    int generated;
                    using (token.Register(Engine.Abort))
                        generated = await Task.Run(() => Engine.Generate(turnsForTest, 1, _ => { }), token);
                    token.ThrowIfCancellationRequested();
                    if (generated != 1) throw new InvalidDataException("The engine returned no test token. Try a different model.");
                    Notice("GPU test passed on " + Engine.Device + ". The engine generated one token with this model.", true);
                    return;
                }
                if (prompt == null) return;
                Prompt.Clear();
                var question = new Turn("user", prompt);
                History.Add(question);
                AddMessage(question);
                chats.Remove(History);
                chats.Insert(0, History);
                Recents();
                var turns = History.ToArray();
                reply = new Turn("assistant", "");
                History.Add(reply);
                var body = AddMessage(reply);
                Refresh("Generating…");
                var scroll = Get<ScrollViewer>("Scroll");
                scroll.ScrollToEnd();
                Action<string> append = text => Window.Dispatcher.Invoke(() => {
                    if (token.IsCancellationRequested) return;
                    bool follow = scroll.ScrollableHeight - scroll.VerticalOffset < 30;
                    reply.Text += text;
                    body.AppendText(text);
                    if (follow) scroll.ScrollToEnd();
                });
                int count;
                using (token.Register(Engine.Abort))
                    count = await Task.Run(() => Engine.Generate(turns, settings.Limit, append), token);
                token.ThrowIfCancellationRequested();
                if (reply.Text.Length == 0) throw new InvalidDataException("The model returned no text. Try another prompt.");
                Label("Usage").Text = Engine.LimitReason ?? (count + (count == 1 ? " token" : " tokens"));
            } catch (Exception ex) {
                if (token.IsCancellationRequested || !(ex is ArgumentException)) Unload();
                if (reply != null && reply.Text.Length == 0) {
                    History.RemoveRange(History.Count - 2, 2);
                    if (History.Count == 0) chats.Remove(History);
                    SelectChat(History);
                    Draft(prompt);
                }
                if (token.IsCancellationRequested)
                    Label("Usage").Text = "Stopped";
                else Notice(ex.Message);
            } finally {
                cancel.Dispose();
                cancel = null;
                Refresh();
                if (closing) Window.Close();
                else Prompt.Focus();
            }
        }
    }
}
