using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task QuickPair(bool webRtc,string engine=null,string model=null,string other=null)
    {
        var pack=new PeerPack(Path.GetFullPath("build"));
        var root=Path.Combine(Path.GetTempPath(),"Arcane pair "+Guid.NewGuid().ToString("N"));
        int port=webRtc ? 0 : int.Parse(Environment.GetEnvironmentVariable("ARCANE_LOCAL_PORT"));
        var dialogs=new System.Collections.Generic.List<Window>();
        var users=new System.Collections.Generic.List<ChatWindow>();
        ChatWindow User(string id) {
            var prefs=new Preferences(Path.Combine(root,id,"prefs.txt"),@"Software\ArcaneNoInstallTest");
            if (engine!=null && id=="a") prefs.Engine=engine;
            var chat=new ChatWindow(prefs);
            users.Add(chat);
            chat.Connections=new PeerLink(prefs.ServicePath,pack);
            chat.Connections.ConfigureTransport=start=>{
                if (start.EnvironmentVariables.ContainsKey("NINJA_SHARE") || start.EnvironmentVariables.ContainsKey("NINJA_ON_MESSAGE") ||
                    start.Arguments.Contains(start.EnvironmentVariables["NINJA_PASSWORD"])) throw new Exception("Unexpected settings");
                if (webRtc) return;
                start.EnvironmentVariables["NINJA_TRANSPORT"]="http";
                start.EnvironmentVariables["NINJA_RELAY_URL"]="http://127.0.0.1:"+port;
                start.EnvironmentVariables["NINJA_RELAY_KEY"]=Environment.GetEnvironmentVariable("ARCANE_LOCAL_KEY");
                start.EnvironmentVariables["NINJA_RELAY_TOKEN"]=Environment.GetEnvironmentVariable("ARCANE_LOCAL_TOKEN");
            };
            return chat;
        }
        T Find<T>(Window w,string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(w,name);
        async Task Click(Window w,string name) {
            var button=Find<Button>(w,name);
            if (button==null || !button.IsEnabled) throw new Exception("Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<1100 && !((DockPanel)w.Content).IsEnabled;i++) await Task.Delay(30);
            if (!((DockPanel)w.Content).IsEnabled) throw new Exception("Timeout "+name);
            foreach(var field in new[]{"ConnectionError","QuickStatus"}) {
                var problem=Find<TextBlock>(w,field);
                if (problem?.IsVisible==true && problem.Text.Length>0) throw new Exception(name+": "+problem.Text);
            }
        }
        async Task<Window> Open(ChatWindow chat) {
            var w=chat.AppLibrary();
            dialogs.Add(w);
            w.ShowActivated=false;
            w.Opacity=0;
            w.Show();
            await Click(w,"OpenAgents");
            return w;
        }
        async Task Until(Window w,string name,bool refresh=false) {
            for (int i=0;i<200;i++) {
                if (((DockPanel)w.Content).IsEnabled) {
                    if (Find<FrameworkElement>(w,name)!=null) return;
                    if (refresh && i%8==0) await Click(w,"WorkRefresh");
                }
                await Task.Delay(100);
            }
            Snapshot(w,"quick-timeout",490,600);
            throw new Exception("Did not reach "+name+" "+Find<TextBlock>(w,"ShareStatus")?.Text);
        }
        try {
            var interrupted=User("cancel");
            var dialog=await Open(interrupted);
            Find<Button>(dialog,"QuickCreate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.Close();
            for (int i=0;i<100 && !((DockPanel)dialog.Content).IsEnabled;i++) await Task.Delay(30);
            Check(((DockPanel)dialog.Content).IsEnabled && !interrupted.Connections.Saved && !interrupted.Connections.Running,
                "closing during setup cancels without leaving a connection");
            interrupted.Window.Close();
            var first=User("a");
            var second=User("b");
            var a=await Open(first);
            var b=await Open(second);
            if (model!=null) {
                await Click(a,"OpenShare");
                Check(!Find<Button>(a,"ShareStart").IsEnabled,"sharing requires a local model");
                await Click(a,"AppsBack");
                await first.OpenModel(model);
                Check(first.Engine?.Alive==true,"host loads a local model");
                first.Prompt.Text="Private local draft";
                await Click(a,"OpenShare");
                Snapshot(a,"share-start",490,370);
                await Click(a,"ShareStart");
                if (Find<Button>(a,"ShareCopy")==null) throw new Exception("Start failed "+Find<TextBlock>(a,"ShareStatus")?.Text);
                Check(first.Sharing.Link.Running && first.api==null && first.Sharing.Link.Id!=first.Connections.Id,
                    "dedicated AI inbox without the browser API");
                var invite=first.Sharing.Link.Invite;
                Snapshot(a,"share-ready",490,390);
                a.Close();
                a=await Open(first);
                await Click(a,"OpenShare");
                Find<Expander>(b,"QuickEnter").IsExpanded=true;
                Find<PasswordBox>(b,"QuickInvite").Password=invite;
                await Click(b,"QuickJoin");
                await Until(a,"ShareCompare");
                await Click(a,"ShareCompare");
                await Until(b,"WorkConfirm");
                await Until(a,"ShareConfirm");
                Snapshot(a,"share-confirm",490,540);
                Check(Find<TextBlock>(a,"ShareCode").Text==Find<TextBlock>(b,"WorkCode").Text,"shared model comparison matches");
                await Click(b,"WorkConfirm");
                Check(Find<Button>(b,"WorkSend")==null,"requester cannot grant itself model access");
                await Click(a,"ShareConfirm");
                await Until(a,"ShareRemove");
                await Until(b,"WorkSend",true);
                Snapshot(a,"share-paired",490,410);
                Find<ComboBox>(b,"WorkMode").SelectedIndex=1;
                await Click(b,"WorkSend");
                Find<TextBox>(b,"WorkChatInput").Text="What is 2 plus 2? Reply with just the number.";
                await Click(b,"WorkChatSend");
                for(int i=0;i<900 && (string)Find<Button>(b,"WorkChatSend").Content=="Stop";i++) await Task.Delay(40);
                Check(Find<TextBlock>(b,"WorkLiveStatus").Text=="" && Find<TextBox>(b,"WorkLiveText").Text.Length>0,
                    "live model reply "+Find<TextBlock>(b,"WorkLiveStatus").Text);
                await Click(b,"AppsBack");
                Find<ComboBox>(b,"WorkMode").SelectedIndex=0;
                first.Unload(); // Same selected model after idle unload.
                bool disconnected=false;
                void Offline() {
                    if (disconnected || Convert.ToInt32(Json.Get(first.Sharing.State,"pending"))<1) return;
                    disconnected=true;
                    second.Connections.Dispose();
                }
                first.Sharing.Changed+=Offline;
                Find<TextBox>(b,"WorkText").Text="What is the capital of France? Reply in one word.";
                await Click(b,"WorkSend");
                for (int i=0;i<600 && (!disconnected || Convert.ToInt32(Json.Get(first.Sharing.State,"pending"))>0);i++)
                    await Task.Delay(60);
                first.Sharing.Changed-=Offline;
                Check(disconnected && !second.Connections.Running && first.Engine?.Alive==true,
                    "shared model reloads and works with the requester offline");
                b.Close();
                b=await Open(second);
                var clock=System.Diagnostics.Stopwatch.StartNew();
                await Click(b,"QuickReconnect");
                await Until(b,"WorkSave");
                Console.WriteLine("Saved reply visible "+clock.ElapsedMilliseconds+" ms after Reconnect");
                Check(Find<StackPanel>(b,"WorkContent").Children.OfType<TextBox>().Any(box=>box.Text.IndexOf("Paris",StringComparison.OrdinalIgnoreCase)>=0),
                    "requester receives the saved model answer on return");
                Check(first.Prompt.Text=="Private local draft" && first.History.Count==0 && first.api==null,
                    "saved job finishes without accessing the local conversation or enabling HTTP");
                await Click(a,"ShareStop");
                Check(first.Sharing.Stopped && !first.Sharing.Link.Running && first.Connections.Running,
                    "stop sharing leaves the personal connection open");
                await Click(a,"ShareStart");
                await Until(a,"ShareRemove");
                Check(first.Sharing.Link.Invite==invite,"explicit restart resumes approved access");
                var pair=Json.Str(((object[])Json.Get(first.Sharing.State,"pairs")).Single(),"id");
                first.Sharing.Send(new {type="remove",pair});
                for (int i=0;i<200 && Find<Button>(a,"ShareRemove")!=null;i++) await Task.Delay(30);
                for (int i=0;i<18 && Find<Button>(b,"WorkSend")!=null;i++) {
                    await Task.Delay(220);
                    await Click(b,"WorkRefresh");
                }
                Check(Find<Button>(a,"ShareRemove")==null && Find<Button>(b,"WorkSend")==null,"removing access revokes both ends");
                if (other!=null) {
                    await first.OpenModel(other);
                    Check(first.Sharing.Stopped && first.Engine?.Alive==true,"changing models stops sharing");
                    await Click(a,"ShareStart");
                    Check(first.Sharing.Stopped && Find<TextBlock>(a,"ShareStatus").Text.Contains("tied to"),
                        "a new model cannot inherit existing permission");
                    await first.OpenModel(model);
                    await Click(a,"ShareStart");
                    await Until(a,"ShareCopy");
                }
                var child=first.Sharing.Link;
                var savedHome=child.Home;
                await Click(a,"ShareStop");
                child.Forget();
                Check(!child.Saved && !Directory.Exists(savedHome) && first.Connections.Saved &&
                    first.Connections.Running,"resetting AI access only clears the worker profile");
                await Click(a,"ShareStart");
                await Until(a,"ShareCopy");
                Check(first.Sharing.Link.Invite!=invite,"new AI access gets a different identity");
                await Click(a,"AppsBack");
                await Click(a,"QuickDisconnect");
                Check(first.Sharing.Stopped && !first.Connections.Running,"disconnect closes the AI worker too");
                first.Window.Close();
                second.Window.Close();
                return;
            }
            await Click(a,"QuickCreate");
            await Until(a,"QuickCopy");
            Snapshot(a,"quick-share",490,325);
            bool locked=false;
            try { new PeerLink(Path.Combine(root,"a","prefs.txt"),pack).Forget(); }
            catch (IOException) { locked=true; }
            Check(locked && first.Connections.Saved,"another window cannot forget an active room");
            var input=Find<PasswordBox>(b,"QuickInvite");
            Find<Expander>(b,"QuickEnter").IsExpanded=true;
            input.Password="arcane:pair/abcdef123456/vision";
            Check(!Find<Button>(b,"QuickJoin").IsEnabled && !second.Connections.Running,
                "worker shortcut cannot start a computer session");
            input.Password=first.Connections.Invite;
            Snapshot(b,"quick-join",490,422);
            await Click(b,"QuickJoin");
            await Until(a,"WorkCompare");
            await Click(a,"WorkCompare");
            await Until(b,"WorkConfirm");
            Snapshot(a,"quick-confirm",490,440);
            Check(Find<TextBlock>(a,"WorkCode").Text==Find<TextBlock>(b,"WorkCode").Text &&
                Find<Button>(a,"WorkSend")==null && Find<Button>(b,"WorkSend")==null,"matching codes before any access");
            await Click(a,"WorkConfirm");
            Check(Find<Button>(a,"WorkSend")==null,"one confirmation never grants access");
            await Click(b,"WorkConfirm");
            await Until(a,"WorkSend",true);
            await Until(b,"WorkSend",true);
            Find<TextBox>(a,"WorkText").Text="Which day?";
            await Click(a,"WorkSend");
            await Until(b,"WorkAccept",true);
            await Click(b,"WorkAccept");
            Find<TextBox>(b,"WorkReply").Text="Tuesday";
            await Click(b,"WorkFinish");
            b.Close();
            Check(second.Connections.Running,"connection stays available when leaving Agents");
            a.Close();
            a=await Open(first);
            Snapshot(a,"quick-active",490,315);
            await Click(a,"QuickDisconnect");
            Snapshot(a,"quick-offline",490,315);
            Check(!first.Connections.Running,"Disconnect stops the managed sidecar");
            await Click(a,"QuickReconnect");
            await Until(a,"WorkSave",true);
            Check(Find<StackPanel>(a,"WorkContent").Children.OfType<TextBox>().Any(box=>box.Text=="Tuesday"),
                "terminal-free pairing and reply survive reconnect");
            first.Window.Close();
            second.Window.Close();
            Check(!first.Connections.Running && !second.Connections.Running,"closing Desktop stops both connection helpers");
            first.Connections.Forget();
            Check(!first.Connections.Saved && !Directory.Exists(first.Connections.Folder) && pack.Ready &&
                second.Connections.Saved && Directory.Exists(second.Connections.Folder),"forget removes only the selected managed room and its inbox");
        } finally {
            foreach(var c in users) { c.Sharing?.Dispose(); c.Connections.Dispose(); c.Unload(); }
            foreach(var w in dialogs) if(w.IsLoaded) w.Close();
            if(Directory.Exists(root)) Directory.Delete(root,true);
        }
    }

    static async Task WorkWindow(string mode,string node,string adapter,string folder)
    {
        const string prompt="Which day works for the school fair?";
        const string reply="Saturday works for us. 🎈";
        var prefs=new Preferences(Path.Combine(folder,"work.txt"),@"Software\ArcaneNoInstallTest");
        prefs.CreationsRoot=Path.Combine(folder,"test-creations");
        if (mode.StartsWith("mcp-"))
            new ServiceOptions {Mcp=true,McpControl=true,McpWorkspace=true,McpAgents=true}.Save(prefs.ServicePath);
        var chat=new ChatWindow(prefs);
        async Task<object> Tool(string name,object args=null) {
            var response=Json.Read(Json.Write(await chat.McpCall("arcane_agent_"+name,Json.Read(Json.Write(args ?? new {})),
                System.Threading.CancellationToken.None)));
            if (Json.Flag(response,"isError")) throw new Exception(name+" "+Json.Write(response));
            return Json.Get(response,"structuredContent");
        }
        var dialog=chat.AppLibrary();
        var stack=(DockPanel)dialog.Content;
        T Control<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        async Task Press(string name) {
            Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;!stack.IsEnabled && i<800;i++) await Task.Delay(25);
            if (!stack.IsEnabled) throw new Exception("Timeout "+name);
        }
        await Press("OpenAgents");
        Control<TextBox>("AgentFolder").Text=folder;
        Control<TextBox>("AgentNode").Text=node;
        Control<TextBox>("AgentAdapter").Text=adapter;
        if (mode.StartsWith("worker-") || mode.StartsWith("invite")) await Press("AgentPair");
        else {
            await Press("AgentConnect");
            Control<TextBox>("AgentMessage").Text="Unsent ordinary message";
            await Press("AgentWork");
        }
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,"Work"+name);
        bool Heading(string text) => Find<StackPanel>("Content").Children.OfType<TextBlock>().Any(t=>t.Text.Contains(text));
        bool Message(string text) => Find<StackPanel>("Content").Children.OfType<TextBox>().Any(t=>t.IsReadOnly && t.Text==text);
        async Task Click(string name) {
            var button=Find<Button>(name);
            if (button==null || !button.IsEnabled) throw new Exception("Missing work action "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;!stack.IsEnabled && i<800;i++) await Task.Delay(25);
            var notice=Find<TextBlock>("Notice").Text;
            if (!stack.IsEnabled || !(notice.StartsWith("Refresh to check") || notice.StartsWith("Checking for updates")))
                throw new Exception(name+" failed. "+notice);
        }
        Check(Find<StackPanel>("Content")?.IsEnabled==true,"open paired work from the same window");
        void SelectMode(string choice,string peer="studio") {
            var to=Find<ComboBox>("To");
            to.SelectedItem=to.Items.OfType<ComboBoxItem>().First(i=>i.Content.ToString().StartsWith(peer));
            var options=Find<ComboBox>("Mode");
            options.SelectedItem=options.Items.OfType<ComboBoxItem>().First(i=>(string)i.Tag==choice);
        }
        switch (mode) {
            case "mcp-assign":
                var listed=(object[])Json.Get(await Tool("list"),"pairs");
                var pair=Json.Str(listed.Single(),"pair");
                var assignment=await Tool("assign",new {pair,text="Suggest a picnic snack."});
                Check(!Json.Write(assignment).Contains("Unsent ordinary") && Json.Write(assignment).Contains("picnic snack"),
                    "MCP sends only the directed task");
                break;
            case "mcp-reply":
                for(int i=0;i<15 && !Heading("Needs your review");i++) {await Task.Delay(200);await Click("Refresh");}
                Check(!Json.Write(await Tool("jobs")).Contains("picnic snack"),"MCP cannot read unapproved requests");
                await Click("Accept");
                var accepted=((object[])Json.Get(await Tool("jobs"),"jobs")).Single(j=>Json.Str(j,"text")=="Suggest a picnic snack.");
                await Tool("reply",new {job=Json.Str(accepted,"job"),text="Fruit salad."});
                break;
            case "mcp-result":
                bool found=false;
                for(int i=0;i<8 && !found;i++) {
                    found=Json.Write(await Tool("jobs")).Contains("Fruit salad.");
                    if (!found) await Task.Delay(200);
                }
                Check(found,"MCP collected a reply after restart");
                break;
            case "worker-editor":
                Find<ComboBox>("Peer").SelectedItem="editor";
                await Click("Invite");
                break;
            case "worker-team":
                SelectMode("team");
                Find<TextBox>("Text").Text="Write a friendly one-sentence invitation to a Saturday picnic.";
                Check(!Find<Button>("Send").IsEnabled,"require an explicit second worker");
                Find<ComboBox>("Reviewer").SelectedIndex=1;
                await Click("Refresh");
                Check(Find<Button>("Send").IsEnabled && (string)Find<Button>("Send").Content=="Send to both",
                    "refresh keeps both workers and task mode");
                Snapshot(dialog,"team-send",490,545);
                await Click("Send");
                break;
            case "worker-team-ready":
                for (int i=0;i<10 && !Heading("Both accepted");i++) { await Task.Delay(200); await Click("Refresh"); }
                Check(Heading("Both accepted"),"both assignments accepted");
                Snapshot(dialog,"team-ready",490,480);
                break;
            case "worker-team-result":
                for (int i=0;i<15 && (!Heading("Revised answer") || !Feedback());i++) {
                    await Task.Delay(300); await Click("Refresh");
                }
                bool Feedback() => Find<StackPanel>("Content").Children.OfType<Expander>()
                    .Any(e=>e.Header.ToString().Contains("Feedback from editor"));
                Check(Heading("Revised answer") && Feedback() &&
                    Find<StackPanel>("Content").Children.OfType<TextBox>().Count(t=>t.IsReadOnly && t.Text.Length>0)==2,
                    "one revised answer with separate feedback");
                Snapshot(dialog,"team-result",490,535);
                break;
            case "worker-live":
            case "worker-speed":
            case "worker-drop":
            case "worker-parallel":
            case "worker-cancel":
                SelectMode("live");
                Find<TextBox>("Text").Text="private saved request";
                await Press("WorkSend");
                Check(Find<Button>("Camera").Visibility==Visibility.Collapsed,"live text grant cannot share photos");
                Check(Find<TextBlock>("Identity").Text.StartsWith("studio") &&
                    Find<TextBox>("ChatInput").Text=="" && Find<CheckBox>("Context").Visibility==Visibility.Collapsed,
                    "live chat starts empty with correct destination");
                const string question="Write a short paragraph about a picnic with friends.";
                Find<TextBox>("ChatInput").Text=question;
                bool BusyChat() => (string)Find<Button>("ChatSend").Content=="Stop";
                async Task CompleteChat() {
                    for (int i=0;i<650 && BusyChat();i++) await Task.Delay(25);
                    Check(!BusyChat(),"live turn ended");
                }
                var clock=System.Diagnostics.Stopwatch.StartNew();
                await Press("WorkChatSend");
                Check(BusyChat(),"live stop visible");
                for (int i=0;i<680 && Find<TextBox>("LiveText").Text.Length==0 && BusyChat();i++)
                    await Task.Delay(25);
                long first=clock.ElapsedMilliseconds;
                Check(Find<TextBox>("LiveText").Text.Length>0,"first live text "+Find<TextBlock>("LiveStatus").Text);
                if (mode=="worker-drop") File.WriteAllText(Path.Combine(folder,"started.txt"),"stream");
                if (mode=="worker-cancel") {
                    Snapshot(dialog,"worker-live",490,460);
                    clock.Restart();
                    await Press("WorkChatSend");
                }
                if (mode=="worker-parallel") {
                    await Press("AppsBack");
                    Check(Find<TextBox>("Text").Text=="private saved request","preserved separate saved task draft");
                    SelectMode("live","editor");
                    await Press("WorkSend");
                    Check(Find<TextBlock>("Identity").Text.StartsWith("editor") &&
                        Find<TextBox>("ChatInput").Text=="" && Find<TextBox>("LiveText")==null,"editor has independent chat");
                    Find<TextBox>("ChatInput").Text="Say hello in two words.";
                    await Press("WorkChatSend");
                    await CompleteChat();
                    Check(Find<TextBlock>("LiveStatus").Text=="" && Find<TextBox>("LiveText").Text.Length>0,
                        "editor answered · "+Find<TextBlock>("LiveStatus").Text);
                    Find<TextBox>("ChatInput").Text="draft for editor";
                    await Press("AppsBack");
                    Snapshot(dialog,"worker-switch",490,565);
                    await Press("WorkResume");
                    Check(Find<TextBlock>("Identity").Text.StartsWith("studio") && BusyChat(),
                        "studio still answering while editor finished");
                    await Press("WorkChatSend");
                    await CompleteChat();
                    Check(Find<TextBox>("ChatInput").Text==question,"only studio draft restored");
                    break;
                }
                await CompleteChat();
                Console.WriteLine("TIMING "+mode+" first="+first+"ms "+(mode=="worker-cancel" ? "stop=" : "total=")+clock.ElapsedMilliseconds+"ms");
                string expected=mode=="worker-cancel" ? "Stopped" : mode=="worker-drop" ? "Connection lost" : "";
                var liveStatus=Find<TextBlock>("LiveStatus").Text;
                Check((expected=="" ? liveStatus=="" : liveStatus.StartsWith(expected)) &&
                    Find<TextBox>("ChatInput").Text==(expected=="" ? "" : question),
                    "live result and draft after "+mode+" · "+liveStatus);
                Snapshot(dialog,mode=="worker-live" ? "worker-done" : mode,490,610);
                if (mode=="worker-live") {
                    var context=Find<CheckBox>("Context");
                    Check(context.Visibility==Visibility.Visible && context.IsChecked!=true,"previous exchange is opt-in");
                    context.IsChecked=true;
                    Find<TextBox>("ChatInput").Text=new string('a',2000);
                    Check(!Find<Button>("ChatSend").IsEnabled,"never silently truncate follow-up");
                    Find<TextBox>("ChatInput").Text="Give that a short title.";
                    await Press("AppsBack");
                    await Press("WorkResume");
                    Check(Find<TextBox>("ChatInput").Text=="Give that a short title." &&
                        Find<CheckBox>("Context").IsChecked==true,"follow-up draft survives switching");
                    await Press("WorkChatSend");
                    await CompleteChat();
                    Check(Find<TextBlock>("LiveStatus").Text=="" && chat.Engine==null,"follow-up stayed on worker");
                    Check(context.IsChecked!=true,"sharing a previous exchange requires a new choice each time");
                    Snapshot(dialog,"worker-followup",490,605);
                }
                break;
            case "invite-wait":
            case "invite":
                var choices=Find<ComboBox>("Peer");
                Check(choices?.Items.Contains("studio")==true,"studio is visible before inviting");
                choices.SelectedItem="studio";
                Snapshot(dialog,"work-invite",490,360);
                await Click("Invite");
                Find<Expander>("PairHelp").IsExpanded=true;
                Check(Find<TextBox>("PairCommand").Text=="pair desk","worker starts with saved requests only");
                Find<ComboBox>("Access").SelectedIndex=3;
                Check(Find<TextBox>("PairCommand").Text=="pair desk both","local routing ID only in worker command");
                Check(System.Text.RegularExpressions.Regex.IsMatch(Find<TextBox>("InviteLink").Text,"^arcane:pair/[0-9a-f]{12}/both$"),
                    "short invite contains no room name or credentials");
                var invitation=Find<TextBox>("InviteLink").Text;
                await Click("Refresh");
                Check(Find<Expander>("PairHelp").IsExpanded && Find<TextBox>("InviteLink").Text==invitation,
                    "refresh keeps the invitation and permissions for the same computer");
                Snapshot(dialog,"worker-invite",490,510);
                if (mode=="invite-wait") {
                    dialog.ShowActivated=false;
                    dialog.Opacity=0;
                    dialog.Show();
                    dialog.UpdateLayout();
                    var cancel=Find<StackPanel>("Content").Children.OfType<StackPanel>()
                        .SelectMany(row=>row.Children.OfType<Button>()).First(b=>Equals(b.Content,"Cancel"));
                    var bottom=cancel.TranslatePoint(new Point(0,cancel.ActualHeight),stack).Y;
                    Check(bottom<=stack.ActualHeight || stack.Children.OfType<ScrollViewer>().Single().ScrollableHeight>0,
                        "invitation controls fit the window or scroll into view");
                    Snapshot(dialog,"worker-invite-window",(int)stack.ActualWidth,(int)stack.ActualHeight);
                    for (int i=0;i<150 && Find<TextBlock>("Code")==null;i++) await Task.Delay(80);
                    Check(Find<TextBlock>("Code")!=null,"incoming code appeared without a manual refresh");
                    goto case "code";
                }
                break;
            case "compare":
                await Click("Compare");
                Snapshot(dialog,"work-compare",490,474);
                goto case "code";
            case "code":
                Console.WriteLine("MATCH "+Find<TextBlock>("Code").Text);
                break;
            case "worker-code":
                Snapshot(dialog,"worker-code",490,476);
                goto case "code";
            case "worker-photo":
                var cameras=await Task.Run(Camera.List);
                Check(cameras.Count==1 && cameras[0].Name=="OBS Virtual Camera","only use the virtual fixture camera");
                dialog.ShowActivated=false;
                dialog.Opacity=0;
                dialog.Show();
                SelectMode("live");
                await Press("WorkSend");
                Check(Find<Button>("Camera").Visibility==Visibility.Visible,"photo permission enables camera");
                async Task TakeFrame() {
                    for (int i=0;i<120;i++) {
                        await Task.Delay(100);
                        var child=dialog.OwnedWindows.Cast<Window>().FirstOrDefault();
                        if (child==null) continue;
                        child.Opacity=0;
                        var button=LogicalTreeHelper.FindLogicalNode(child,"PeerTake") as Button;
                        if (button?.IsEnabled!=true) continue;
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        return;
                    }
                    foreach (Window window in dialog.OwnedWindows.Cast<Window>().ToArray()) window.Close();
                    throw new Exception("Timed out waiting for the virtual camera");
                }
                for (int i=0;i<2;i++) {
                    var captured=TakeFrame();
                    await Press("WorkCamera");
                    await captured;
                    Check(Find<Image>("Photo").Source!=null,"photo available to review");
                    if (i==0) {
                        await Press("WorkRemovePhoto");
                        Check(Find<Image>("Photo").Source==null,"remove unsent photo");
                    }
                }
                Find<TextBox>("ChatInput").Text="Describe my photo.";
                await Press("WorkChatSend");
                await CompleteChat();
                Check(Find<Image>("Photo").Source==null && Find<TextBox>("LiveText").Text=="Photo received.",
                    "private photo arrived once at the local vision fixture");
                break;
            case "worker-send":
                Check(Find<TextBlock>("Destination").Text.Contains("Automatic reply") &&
                    (string)Find<Button>("Send").Content=="Ask worker","model and action disclosed before sending");
                Snapshot(dialog,"worker-send",490,475);
                SelectMode("project");
                Find<TextBox>("Text").Text="Write a one-line party invitation.";
                Find<ComboBox>("Format").SelectedIndex=1;
                await Click("Refresh");
                Check(Find<ComboBox>("Format").SelectedIndex==1 && Find<TextBox>("Text").Text=="Write a one-line party invitation.",
                    "refresh keeps the selected file type and request");
                Find<ComboBox>("Format").SelectedIndex=0;
                Check((string)Find<Button>("Send").Content=="Request file","project is explicit");
                Snapshot(dialog,"worker-project",490,575);
                await Click("Send");
                break;
            case "worker-result":
                for (int i=0;i<8 && !Heading("Finished");i++) { await Task.Delay(200); await Click("Refresh"); }
                Check(Heading("Finished") && Heading("Reply from ") && Find<StackPanel>("Content").Children.OfType<TextBox>()
                    .Count(b=>b.IsReadOnly && b.Text.Length>0)==2,"one worker result after offline inference");
                Snapshot(dialog,"worker-result",490,548);
                if (!Directory.Exists(prefs.CreationsRoot)) {
                    await Press("WorkSave");
                    Check(Directory.GetFiles(prefs.CreationsRoot,"*.txt",SearchOption.AllDirectories).Length==1,
                        "returned work saves a text creation on explicit request");
                }
                break;
            case "confirm":
                await Click("Confirm");
                break;
            case "request":
                Find<TextBox>("Text").Text=prompt;
                await Click("Refresh");
                Check(Find<TextBox>("Text").Text==prompt && Find<Button>("Send").IsEnabled,
                    "request draft and intended computer survive refresh");
                Snapshot(dialog,"work-request",490,470);
                await Click("Send");
                Check(Heading("Awaiting review") && Message(prompt),"sent request is awaiting review");
                break;
            case "review":
                Check(Heading("Needs your review") && Message(prompt),"paired request needs local acceptance");
                Snapshot(dialog,"work-review",490,415);
                await Click("Accept");
                Check(Heading("Accepted"),"explicit user action accepts exactly one request");
                break;
            case "finish":
                Check(Heading("Accepted") && Message(prompt),"request and acceptance survived offline restart");
                Find<TextBox>("Reply").Text=reply;
                await Press("AgentMessages");
                Check(Control<TextBox>("AgentMessage").Text=="Unsent ordinary message","ordinary message preserved separately");
                await Press("AgentWork");
                Check(Find<TextBox>("Reply").Text==reply,"paired work draft survives changing tabs");
                Snapshot(dialog,"work-reply",490,531);
                await Click("Start");
                Check(Heading("In progress") && Find<TextBox>("Reply").Text==reply,"Start preserves the pending reply");
                await Click("Finish");
                Check(Heading("Finished") && Message(reply),"reply committed with both sidecars offline");
                break;
            case "result":
                Check(Heading("Finished") && Message(prompt) && Message(reply),"fresh controller recovered result");
                Snapshot(dialog,"work-result",490,431);
                break;
            case "followup":
                var sections=Find<StackPanel>("Content").Children.OfType<Expander>().ToArray();
                sections.First().IsExpanded=true;
                Find<TextBox>("Text").Text="Is the morning better?";
                await Click("Send");
                var past=Find<StackPanel>("Content").Children.OfType<Expander>().Last();
                Check(past.Header.ToString().StartsWith("Past requests") && !past.IsExpanded && Heading("Awaiting review"),
                    "active request takes priority over past work");
                past.IsExpanded=true;
                await Click("Refresh");
                past=Find<StackPanel>("Content").Children.OfType<Expander>().Last();
                Check(past.IsExpanded && ((StackPanel)past.Content).Children.OfType<TextBox>().Any(b=>b.Text==reply),
                    "past replies remain available and stay expanded on refresh");
                break;
            case "stop":
                await Click("Stop");
                Check(Heading("Stop requested"),"requester has asked the other PC to stop");
                break;
            case "writing":
                Check(Heading("Needs your review") && Message("Is the morning better?"),"second request reached the other PC");
                await Click("Accept");
                const string unsent="I can get there by nine.";
                Find<TextBox>("Reply").Text=unsent;
                await WorkWindow("stop",node,adapter,Path.Combine(Path.GetDirectoryName(folder),"desk"));
                for (int i=0;i<8 && !Heading("Stopped");i++) {
                    await Task.Delay(150);
                    await Click("Refresh");
                }
                Check(Heading("Stopped") && Find<Button>("Finish")==null && Find<TextBox>("Unsent")?.Text==unsent,
                    "a remote stop leaves the local reply available without a send action");
                await Press("AgentMessages");
                await Press("AgentWork");
                Check(Find<TextBox>("Unsent")?.Text==unsent,"unsent text stays local across tab changes");
                Snapshot(dialog,"work-stopped",490,548);
                break;
            default: throw new Exception("Invalid work scenario");
        }
        string path=Path.ChangeExtension(prefs.ServicePath,".jobs");
        Check(File.Exists(path) && !File.ReadAllText(path).Contains(prompt) && chat.Engine==null,
            "work journal protected, no local engine");
        dialog.Close();
        chat.Window.Close();
    }
}
