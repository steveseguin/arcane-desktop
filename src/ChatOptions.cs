using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal Generation Options = new Generation();
        internal ArcaneServer server;
        readonly List<List<Turn>> localChats = new List<List<Turn>>();
        List<Turn> localHistory;
        Generation localOptions;
        TextBox invalidOption;
        int sessionLimit, localLimit;
        internal int ServerContext; // Zero means Auto. Only used when the server reports no context size.
        int DefaultServerContext => server?.OpenAI == true ? 32768 : 8192;
        bool CanSetServerContext => server != null && !server.UsesKeeper && Caps.Context == 0;
        Features Caps => server?.Caps ?? Engine?.Caps ?? new Features();
        bool PanelOpen(string id) => Get<Grid>(id).Visibility == Visibility.Visible;

        void InitializeOptions()
        {
            sessionLimit = settings.Limit;
            Get<Grid>("OptionsOverlay").AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,e)=>{
                if (e.OriginalSource==invalidOption) ClearOptionError();
            }));
            Get<ComboBox>("Thinking").ItemsSource = new[] {"Auto","Off","On"};
            Get<ComboBox>("InputMode").SelectionChanged += (_,e) => UpdateOptionInputs();
            Get<ComboBox>("Budget").ItemsSource = Preferences.Limits;
            Get<ComboBox>("Format").ItemsSource = new[] {"Text","JSON object","JSON schema"};
            Get<ComboBox>("Format").SelectionChanged += (_,e) => {
                string format = Get<ComboBox>("Format").SelectedItem as string;
                Get<StackPanel>("SchemaArea").Visibility = format == "JSON schema" ? Visibility.Visible : Visibility.Collapsed;
                UpdateOptionInputs();
            };
            Button("Options").Click += (_,e) => EditOptions(Options,sessionLimit);
            Button("ResetOptions").Click += (_,e) => {
                EditOptions(new Generation(),server == null && Engine == null ? settings.Limit : Caps.SuggestedLimit);
                Field("ServerContext").Text = "Auto";
            };
            Button("CloseOptions").Click += (_,e) => CloseOptions();
            Button("ApplyOptions").Click += (_,e) => ApplyOptions();
            Button("Server").Click += (_,e) => {
                if (server != null) {
                    if (LeaveServer()) SwitchServer(null);
                    return;
                }
                OpenServerDialog();
            };
            Button("CancelServer").Click += (_,e) => CloseOptions();
            Field("Address").TextChanged += (_,e) => { Get<PasswordBox>("ServerKey").Clear(); ResetServerModels(); };
            Check("Compatible").Click+=(_,e)=>{
                bool use=Check("Compatible").IsChecked==true;
                Check("CompatibleVision").Visibility=use ? Visibility.Visible : Visibility.Collapsed;
                Check("CompatibleVision").IsChecked=false;
                Get<PasswordBox>("ServerKey").Clear();
                if (use) Check("Keeper").IsChecked=false;
                ResetServerModels();
            };
            Get<ComboBox>("ServerModel").SelectionChanged += (_,e) =>
                Label("KeeperHint").Visibility=Check("Compatible").IsChecked!=true && (Get<ComboBox>("ServerModel").SelectedItem as string)?.EndsWith("+ctx",StringComparison.Ordinal)==true ?
                    Visibility.Visible : Visibility.Collapsed;
            string direct=Field("Address").Text, proxy="http://127.0.0.1:18200";
            Check("Keeper").Click += (_,e) => {
                ResetServerModels();
                var box = Field("Address");
                bool useProxy=Check("Keeper").IsChecked==true;
                if (box.Text.Trim()==(useProxy ? direct : proxy)) box.Text=useProxy ? proxy : direct;
                Label("ConnectError").Text="";
            };
            Button("Connect").Click += async (_,e) => {
                await Connect();
                if (!PanelOpen("ServerOverlay")) {
                    if (server?.Keeper==true) proxy=Field("Address").Text.Trim();
                    else if (server!=null) direct=Field("Address").Text.Trim();
                }
            };
        }

        bool LeaveServer() => server==null || (chats.Count==0 && (workspace!=null ||
            (pending.Count==0 && Prompt.Text.Length==0))) ||
            MessageBox.Show(Window,"Changing connections clears ordinary server chats and drafts. Use Projects to keep a text chat first. Named projects stay on this PC. Continue?",
                "Arcane",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;

        internal void OpenServerDialog()
        {
            if (Busy || !LeaveServer()) return;
            FullWindow();
            Get<Grid>("Workspace").IsEnabled=false;
            Get<Grid>("ServerOverlay").Visibility=Visibility.Visible;
            ResetServerModels();
            ShowProfiles();
            Get<Expander>("ConnectionDetails").IsExpanded=Check("Compatible").IsChecked==true || Check("Keeper").IsChecked==true;
            Label("ConnectError").Text="";
            Field("Address").Focus();
            Field("Address").SelectAll();
        }

        void ResetServerModels()
        {
            var picker=Get<ComboBox>("ServerModel");
            picker.ItemsSource=null;
            Button("Connect").Content="Connect";
            Get<StackPanel>("ModelChoice").Visibility=Visibility.Collapsed;
            Get<StackPanel>("ProxyChoice").Visibility=Check("Compatible").IsChecked==true ? Visibility.Collapsed : Visibility.Visible;
            Label("ConnectError").Text="";
        }

        void UpdateOptionInputs()
        {
            bool chat = Get<ComboBox>("InputMode").SelectedIndex == 0;
            var thinking = Get<ComboBox>("Thinking");
            thinking.IsEnabled = chat && Caps.Thinking && Get<ComboBox>("Format").SelectedIndex == 0;
            if (!thinking.IsEnabled) thinking.SelectedItem = "Auto";
            Get<TextBox>("SystemPrompt").IsEnabled = chat;
            Check("AutoCompact").IsEnabled = chat && server?.UsesKeeper != true;
            Get<Expander>("ToolArea").IsEnabled = chat;
            Check("Resume").IsEnabled=chat && Get<ComboBox>("Format").SelectedIndex==0;
        }

        void CloseOptions()
        {
            if (Busy) { Stop(); return; }
            Get<PasswordBox>("ServerKey").Clear();
            Get<Grid>("Workspace").IsEnabled = true;
            Get<Grid>("OptionsOverlay").Visibility = Get<Grid>("ServerOverlay").Visibility = Visibility.Collapsed;
            if (!InLibrary) Prompt.Focus();
        }

        async Task Connect()
        {
            if (Busy) return;
            var address = Get<TextBox>("Address");
            var picker=Get<ComboBox>("ServerModel");
            if (picker.Items.Count>0 && picker.SelectedItem==null) {
                Label("ConnectError").Text="Choose a model from the list.";
                picker.Focus();
                return;
            }
            Get<Expander>("ConnectionDetails").IsEnabled=address.IsEnabled = Button("Connect").IsEnabled = Check("Keeper").IsEnabled = picker.IsEnabled = false;
            Label("ConnectError").Text = "Checking server capabilities…";
            cancel = new CancellationTokenSource();
            ArcaneServer next = null;
            bool connected=false;
            try {
                next = new ArcaneServer(address.Text,compatible:Check("Compatible").IsChecked==true,
                    images:Check("CompatibleVision").IsChecked==true,key:Get<PasswordBox>("ServerKey").Password)
                    { Keeper=Check("Keeper").IsChecked == true };
                string selected=picker.SelectedItem as string;
                // A replacement offered as the only model may be a direct
                // worker without selection support. Rediscover and compare.
                await next.Connect(cancel.Token,picker.Items.Count==1 ? null : selected);
                cancel.Token.ThrowIfCancellationRequested();
                if (selected!=null && next.Model!=null && next.Model!=selected) throw ServerAdvice.Changed();
                if ((next.Model==null && next.Models.Length>1) ||
                    (selected==null && next.Model!=null && ReviewReplacement(next.Model))) {
                    string[] choices=next.Model==null ? next.Models : new[]{next.Model};
                    picker.ItemsSource=choices;
                    picker.SelectedItem=PreferredModel(choices);
                    Get<StackPanel>("ModelChoice").Visibility=Visibility.Visible;
                    Button("Connect").Content="Use model";
                    picker.Focus();
                    picker.BringIntoView();
                    Get<StackPanel>("ProxyChoice").Visibility=Visibility.Collapsed;
                    Label("ConnectError").Text="";
                    return;
                }
                RememberConnection(next);
                SwitchServer(next);
                connected=true;
                next = null;
            } catch (Exception ex) {
                if (ex is ServerAdvice problem && problem.RefreshModels) ResetServerModels();
                Label("ConnectError").Text = ex is OperationCanceledException ? "Connection cancelled or timed out." : ex.Message;
            } finally {
                next?.Dispose();
                Get<Expander>("ConnectionDetails").IsEnabled=address.IsEnabled = Button("Connect").IsEnabled = Check("Keeper").IsEnabled = picker.IsEnabled = true;
                bool close = cancel.IsCancellationRequested || connected;
                EndOperation();
                if (close && !closing) CloseOptions();
            }
        }

        internal void SwitchServer(ArcaneServer next)
        {
            var active=workspace==null ? null : History;
            if (server==null && next==null) return;
            if (server!=null) {
                foreach (var chat in chats) drafts.Remove(chat);
                server.Dispose();
            }
            if (next != null) {
                StopQuestions();
                if (server==null) {
                    if (active==null) ParkDraft();
                    localHistory = active==null ? History : new List<Turn>();
                    localOptions = Options;
                    localLimit = sessionLimit;
                }
                Options = new Generation();
                sessionLimit = settings.Limit;
                chats = new List<List<Turn>>();
                Unload();
            } else {
                Options = localOptions;
                sessionLimit = localLimit;
                chats = localChats;
            }
            server = next;
            ServerContext = 0;
            // Only a named project follows the model. Server sends from a
            // project always require a separate review of the visible inputs.
            if (active!=null) {
                if (server==null) localHistory=null;
                ShowLibrary(false);
                Redraw();
                Recents();
                Label("Usage").Text="";
                Notice(server==null ? "Project switched to local chat." : "Project ready. Nothing has been sent.",true);
                return;
            }
            if (server != null) RestoreChat(new List<Turn>());
            else {
                RestoreChat(localHistory);
                localHistory = null;
                if (model == null && History.Count == 0 && Prompt.Text.Length == 0) ShowLibrary(true);
            }
        }

        void ClearOptionError()
        {
            invalidOption?.ClearValue(Control.BorderBrushProperty);
            invalidOption=null;
            Label("OptionError").Text="";
        }

        internal void EditOptions(Generation opt,int budget)
        {
            var caps = Caps;
            Get<Grid>("Workspace").IsEnabled = false;
            Get<Grid>("OptionsOverlay").Visibility = Visibility.Visible;
            ClearOptionError();
            Label("Capabilities").Text = (server?.Model ?? Engine?.Architecture ?? "Load a model to see its controls")
                + "  ·  " + caps.Inputs + (caps.Thinking ? " · Thinking" : "") + (caps.Tools ? " · Tools" : "");
            Button("ResetOptions").ToolTip = "Reset this form to greedy chat with Auto thinking and " +
                (server == null && Engine == null ? settings.Limit : caps.SuggestedLimit) + " reply tokens.";
            Get<TextBox>("SystemPrompt").Text = opt.SystemPrompt;
            var input = Get<ComboBox>("InputMode");
            input.ItemsSource = server == null ? new[] {"Chat","Raw prompt","Token IDs"} : new[] {"Chat","Raw prompt"};
            input.SelectedItem = opt.Input;
            Get<ComboBox>("Budget").SelectedItem = budget;
            var format = Get<ComboBox>("Format");
            format.IsEnabled = caps.Json;
            format.SelectedItem = caps.Json ? opt.Format : "Text";
            var think = Get<ComboBox>("Thinking");
            think.IsEnabled = caps.Thinking && !opt.Structured;
            think.SelectedItem = caps.Thinking ? opt.Thinking : "Auto";
            Get<TextBox>("Schema").Text = opt.SchemaText.Length > 0 ? opt.SchemaText :
                "{\"type\":\"object\",\"properties\":{\"answer\":{\"type\":\"string\"}},\"required\":[\"answer\"],\"additionalProperties\":false}";
            Get<Expander>("Sampling").Visibility=caps.Sampling ? Visibility.Visible : Visibility.Collapsed;
            Get<Expander>("Sampling").IsExpanded=caps.Sampling && opt.Sampling;
            var sample = caps.Sampling ? opt : new Generation();
            void Number(string id, object n) => Get<TextBox>(id).Text = Convert.ToString(n, CultureInfo.InvariantCulture);
            Number("Temperature", sample.Temperature);
            Number("TopP", sample.TopP);
            Number("TopK", sample.TopK);
            Number("MinP", sample.MinP);
            Number("Penalty", sample.Penalty);
            Number("Seed", sample.Seed);
            Get<Expander>("ToolArea").Visibility = caps.Tools ? Visibility.Visible : Visibility.Collapsed;
            Get<Expander>("ToolArea").IsExpanded=caps.Tools && opt.ToolText.Length>0;
            Check("Resume").Visibility=server?.CanResume==true ? Visibility.Visible : Visibility.Collapsed;
            Check("Resume").IsChecked=opt.Resume;
            Check("AutoCompact").IsChecked = settings.AutoCompact;
            Label("CompactHelp").Text = server?.UsesKeeper == true ?
                "This connection uses ctxkeeper, which manages long chats separately." :
                "Desktop may shorten older messages for the model without a separate summary request. Your full chat stays visible. " +
                "This choice is saved on this PC. It doesn’t affect ctxkeeper." +
                (server == null ? "" : " If the server says the chat is too long, Desktop may retry once.");
            Get<StackPanel>("ServerContextArea").Visibility = CanSetServerContext ? Visibility.Visible : Visibility.Collapsed;
            Field("ServerContext").Text = ServerContext > 0 ? ServerContext.ToString(CultureInfo.InvariantCulture) : "Auto";
            Label("ServerContextHint").Text = "Auto estimates " + DefaultServerContext +
                " tokens. Enter a positive token count for this session only. The server’s limit stays unchanged.";
            Get<TextBox>("Tools").Text = caps.Tools ? opt.ToolText : "";
            UpdateOptionInputs();
            Get<ScrollViewer>("OptionsScroll").ScrollToTop();
            input.Focus();
        }

        internal void ApplyOptions()
        {
            ClearOptionError();
            string Value(string id) => Get<TextBox>(id).Text.Trim();
            double Number(string id) {
                if (!double.TryParse(Value(id), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ||
                    double.IsNaN(n) || double.IsInfinity(n))
                    throw new Generation.InvalidSampling(id,"Enter a number for " +
                        System.Windows.Automation.AutomationProperties.GetName(Field(id)) + ". Use a decimal point.");
                return n;
            }
            long Whole(string id,string label,long max) {
                if (!long.TryParse(Value(id),NumberStyles.Integer,CultureInfo.InvariantCulture,out var n) || n>max)
                    throw new Generation.InvalidSampling(id,"Enter a whole number for "+label+".");
                return n;
            }
            Generation opt=null;
            try {
                string input = (string)Get<ComboBox>("InputMode").SelectedItem;
                if (History.Count > 0 && History[History.Count-1].Calls.Count > 0 && input != "Chat")
                    throw new ArgumentException("Finish the pending tool requests or start a new chat first.");
                int context = 0;
                if (CanSetServerContext && !Value("ServerContext").Equals("Auto",StringComparison.OrdinalIgnoreCase) &&
                    (!int.TryParse(Value("ServerContext"),NumberStyles.None,CultureInfo.InvariantCulture,out context) || context <= 0)) {
                    invalidOption = Field("ServerContext");
                    invalidOption.SelectAll();
                    throw new ArgumentException("For the server context estimate, enter Auto or a positive whole number of tokens.");
                }
                opt = new Generation {
                    Resume = server?.CanResume==true && Check("Resume").IsEnabled && Check("Resume").IsChecked==true,
                    Input = input, SystemPrompt = input == "Chat" ? Value("SystemPrompt") : "",
                    Thinking = (string)Get<ComboBox>("Thinking").SelectedItem,
                    Format = (string)Get<ComboBox>("Format").SelectedItem, SchemaText = Value("Schema"),
                    Temperature = Number("Temperature"), TopP = Number("TopP"), MinP = Number("MinP"),
                    Penalty = Number("Penalty"), TopK = (int)Whole("TopK","Top K",int.MaxValue),
                    Seed = Value("Seed") == "" ? (long?)null : Whole("Seed","the seed",long.MaxValue),
                    ToolText = input == "Chat" ? Value("Tools") : ""
                };
                opt.Validate(Caps);
                try { settings.SaveAutoCompact(Check("AutoCompact").IsChecked == true); }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException) {
                    Label("OptionError").Text = "Couldn’t save the long chat setting. Check access to the Desktop settings folder.";
                    return;
                }
                ServerContext = context;
                Options = opt;
                sessionLimit = (int)Get<ComboBox>("Budget").SelectedItem;
                CloseOptions();
                Refresh();
            } catch (Exception ex) {
                Label("OptionError").Text = ex.Message;
                if (ex is Generation.InvalidSampling sampling) {
                    Get<Expander>("Sampling").IsExpanded=true;
                    invalidOption=Field(sampling.Field);
                    invalidOption.SelectAll();
                } else if (opt?.Format=="JSON schema" && Json.Str(opt.Schema,"type")!="object") invalidOption=Field("Schema");
                else if (opt!=null && opt.ToolText.Length>0) {
                    Get<Expander>("ToolArea").IsExpanded=true;
                    invalidOption=Field("Tools");
                }
                if (invalidOption!=null) {
                    invalidOption.BorderBrush=Label("OptionError").Foreground;
                    invalidOption.Focus();
                    invalidOption.BringIntoView();
                }
            }
        }

        void EndOperation()
        {
            lastActive = DateTime.UtcNow;
            cancel.Dispose();
            cancel = null;
            Refresh();
            if (closing) Window.Close();
            else if (!InLibrary && !Editing && standaloneInspector?.IsActive!=true) Prompt.Focus();
        }
    }
}
