using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    sealed class RemoteApp : HttpMessageHandler
    {
        public int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var input=Json.Read(await request.Content.ReadAsStringAsync());
            var method=Json.Str(input,"method");
            Count++;
            if (Count>1 && (request.Headers.GetValues("Mcp-Session-Id").Single()!="test" ||
                request.Headers.GetValues("MCP-Protocol-Version").Single()!="2025-06-18")) throw new Exception("Missing session");
            object result;
            if (method=="initialize") result=new {protocolVersion="2025-06-18",capabilities=new {tools=new {}}};
            else if (method=="notifications/initialized") return new HttpResponseMessage(HttpStatusCode.Accepted);
            else if (method=="tools/list") result=new {tools=new[]{new {name="lookup",description="Find a topic",inputSchema=new {type="object"}}}};
            else if (method=="tools/call") result=new {content=new[]{new {type="text",text="Arcane"}}};
            else throw new Exception("Unexpected RPC");
            string json=Json.Write(new {jsonrpc="2.0",id=Json.Get(input,"id"),result});
            var response=new HttpResponseMessage(HttpStatusCode.OK);
            if (Count==1) response.Headers.Add("Mcp-Session-Id","test");
            response.Content=method=="tools/list" ? new StringContent(": hello\n\ndata: "+json+"\n\n",Encoding.UTF8,"text/event-stream") :
                new StringContent(json,Encoding.UTF8,"application/json");
            return response;
        }
    }

    static void AgentTests(ChatWindow chat)
    {
        var sample="arcane:join/pc-1234abcd/"+new string('a',32);
        Check(PeerLink.Valid(" "+sample+"\n") && !PeerLink.Valid(sample+"x") &&
            !PeerLink.Valid(sample.Replace("1234abcd","../path")) && !PeerLink.Valid("arcane:pair/pc-1234abcd/live"),
            "only a complete computer invite can join a room");
        bool rejected=false;
        try { PeerPack.Verify(new byte[]{0},"incorrect",false); }
        catch (InvalidDataException) { rejected=true; }
        Check(rejected,"reject a connection download before extracting unverified bytes");
        object Decode(object value) => Json.Read(Json.Write(value));
        object Status(bool stale) => Decode(new {connected=true,streamId="desk",stale});
        object Peer(string streamId,bool connected=true,string skill="handoff-v1") => new {streamId,connected,skills=new[]{skill}};
        var directory=Decode(new {peers=new[]{Peer("desk"),Peer("studio"),Peer("studio"),Peer("unavailable",false),
            Peer("other",true,"chat"),Peer("untrusted\nlabel"),Peer("two words")}});
        Check(AgentInbox.Available(Status(false),directory).SequenceEqual(new[]{"studio"}) &&
            !AgentInbox.Available(Status(true),directory).Any(),"agent selection rejects stale, invalid, offline and unsupported peers");
        var ticket=new AgentInbox.Ticket {Peer="studio",Id="a"};
        object Reply(string result,string from="studio",string to="desk",string id="a") =>
            new {type="command_response",from=new {streamId=from},to,payload=new {ok=true,requestId=id,result}};
        void Inspect(string status,params object[] receipts) =>
            AgentInbox.Receipt(ticket,Decode(new {status,requestId="a",peer="studio",receipts}),"desk");
        Inspect("stored");
        Check(ticket.Status.Contains("inbox") && ticket.Reply==null,"a stored agent message is still awaiting a reply");
        Inspect("responded",Reply("wrong","office"),Reply("wrong",to:"elsewhere"),Reply("wrong",id:"b"));
        Check(ticket.Status=="Unconfirmed" && ticket.Reply==null,"agent replies must match both participants and the request");
        Inspect("responded",Reply("one"),Reply("one"));
        Check(ticket.Reply=="one","duplicate identical agent replies collapse");
        Inspect("responded",Reply("one"),Reply("two"));
        Check(ticket.Status.Contains("Conflicting") && ticket.Reply==null,"contradictory agent replies require review");
        Inspect("expired");
        Check(ticket.Status.Contains("expired"),"expired handoffs do not imply delivery");
        var setup=chat.AppLibrary();
        Control Find(string name) => (Control)LogicalTreeHelper.FindLogicalNode(setup,name);
        void Click(string name) => Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("AddApp");
        Check(!Find("EnableApp").IsEnabled,"empty custom app cannot be enabled");
        var appName=(TextBox)Find("AppName");
        var appSetup=(TextBox)Find("AppSetup");
        var appStatus=(TextBlock)LogicalTreeHelper.FindLogicalNode(setup,"AppStatus");
        string normalStatus=appStatus.Text;
        var normalColor=appStatus.Foreground;
        appName.Text="Local notes";
        appSetup.Text="invalid address";
        Click("EnableApp");
        Check(appStatus.Text!=normalStatus && appStatus.Foreground!=normalColor,"show invalid app setup");
        appSetup.Text="https://example.test/mcp";
        Check(appStatus.Text==normalStatus && appStatus.Foreground==normalColor,"editing setup clears the app error");
        appName.Text="!";
        Click("EnableApp");
        Check(appStatus.Text!=normalStatus,"show invalid app name");
        appName.Text="Local notes";
        Check(appStatus.Text==normalStatus && appStatus.Foreground==normalColor,"editing name clears the app error");
        Check(Find("EnableApp").IsEnabled,"configured custom app ready for review");
        Snapshot(setup,"apps-add",490,385);
        Click("AppsBack");
        var home=(StackPanel)LogicalTreeHelper.FindLogicalNode(setup,"AppsHome");
        home.Children.OfType<Button>().First(b=>b.Tag as string==AppGuide.Social).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Snapshot(setup,"apps-social",490,346);
        Click("AppsBack");
        // Show the genuine first-use disclosure even when the developer
        // has installed the optional test runtime under build.
        chat.Connections=new PeerLink(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"prefs.txt"));
        Click("OpenAgents");
        Check(Find("QuickCreate").IsEnabled && !Find("QuickJoin").IsEnabled &&
            !((Expander)Find("AgentManual")).IsExpanded && !((Expander)Find("AgentPaths")).IsExpanded,
            "first visit offers private pairing and keeps optional connection paths folded");
        Snapshot(setup,"agents-setup",490,415);
        Click("AppsBack");
        chat.Connections=null;
        Check(Find("OpenAgents")!=null && chat.EnabledApp("Local notes")==null,"Apps navigation leaves unapproved setup disabled");
        setup.Close();
    }

    static async Task AgentWindow(string mode,string node,string adapter,string folder)
    {
        var prefs=new Preferences(Path.Combine(folder,"test.txt"),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        chat.Prompt.Text="Private draft";
        var dialog=chat.AppLibrary();
        ((Button)LogicalTreeHelper.FindLogicalNode(dialog,"OpenAgents")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var stack=(DockPanel)dialog.Content;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,"Agent"+name);
        async Task Click(string name) {
            var button=Find<Button>(name);
            if (!button.IsEnabled) throw new Exception("Disabled "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0;!stack.IsEnabled && i<800;i++) await Task.Delay(25);
            if (!stack.IsEnabled) throw new Exception("Timed out "+name);
        }
        var file=Path.ChangeExtension(prefs.ServicePath,".agents");
        bool sending=mode=="send" || mode=="partial";
        if (sending) {
            Find<TextBox>("Folder").Text=folder;
            Find<TextBox>("Node").Text=node;
            Find<TextBox>("Adapter").Text=adapter;
            Check(!File.Exists(file) && chat.Engine==null,"no model or Ninja profile created when opening Agents");
        } else Check(Find<TextBox>("Folder").Text==folder,"reopened Agents restores the saved connection");
        await Click("Connect");
        var recent=Find<StackPanel>("Recent");
        string[] Headings() => recent.Children.OfType<DockPanel>().Select(r=>((TextBlock)r.Children[1]).Text).ToArray();
        var choices=Find<StackPanel>("Peers").Children.OfType<CheckBox>().ToArray();
        int expected=mode=="new-room" ? 1 : (mode=="partial" || mode=="uncertain") ? 3 : 2;
        Check(choices.Length==expected && choices.All(c=>c.IsChecked!=true) &&
            !Find<Button>("Send").IsEnabled,"connected with no preselected agents · "+Find<TextBlock>("Notice").Text);
        if (sending) {
            Find<TextBox>("Message").Text="Check Friday’s game night invitation 🎲";
            foreach (var choice in choices) {
                choice.IsChecked=true;
                choice.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            if (mode=="send") {
                await Click("Refresh");
                Check(Find<TextBox>("Message").Text.StartsWith("Check") && Find<Button>("Send").IsEnabled,
                    "refresh preserves agent selection and unsent text");
                Snapshot(dialog,"agents-send",490,407);
            }
            await Click("Send");
            if (mode=="partial") Check(Headings().Contains("office  ·  Queued") &&
                Headings().Any(t=>t.StartsWith("studio  ·  Send uncertain")) && !Find<Button>("Send").IsEnabled &&
                Find<TextBox>("Message").Text.Length>0,"lost queue reply stops the batch, preserves text and flags the recipient");
            else Check(Headings().Count(t=>t.EndsWith("Queued"))==2 &&
                Find<TextBox>("Message").Text=="" && !Find<Button>("Send").IsEnabled,"two recipients queued by one explicit send");
        } else if (mode=="uncertain") {
            await Click("Refresh");
            Check(Headings().Length==2 && Headings().Any(t=>t.StartsWith("studio  ·  Send uncertain")),
                "uncertain queue acknowledgement survives restart");
        } else if (mode=="read") {
            await Click("Refresh");
            await Click("Refresh");
            var headings=Headings();
            Check(headings.Contains("studio  ·  Replied") && headings.Contains("office  ·  Reported an error") &&
                recent.Children.OfType<TextBox>().Select(t=>t.Text).SequenceEqual(new[]{"Friday works. 🎲","Calendar unavailable"}),
                "reopened Desktop matches both success and error after repeated refresh");
            Snapshot(dialog,"agents",490,575);
        } else Check(recent.Children.Count==0,"same sender and folder in a different room have no inherited requests");
        var data=Json.Write(PrivateFile.Read(file));
        Check(!File.ReadAllText(file).Contains("studio") && !data.Contains("Friday") && !data.Contains("Calendar") &&
            !data.Contains("Private draft") && !data.Contains("\"room\"") && !data.Contains("Reply") && !data.Contains("Status") &&
            chat.Prompt.Text=="Private draft" && chat.Engine==null && chat.EnabledApp("Ninja")==null,
            "encrypted local references only, no model, ordinary app registration or chat changes");
        dialog.Close();
        chat.Window.Close();
    }

    static async Task AppTests(ChatWindow chat)
    {
        AgentTests(chat);
        var dialog=chat.AppLibrary();
        Snapshot(dialog,"apps",490,398);
        // Exercise native layout and routed keyboard events without taking the
        // desktop foreground, changing a live profile or sending global input.
        dialog.Opacity=0;
        dialog.ShowActivated=false;
        dialog.Width=420;
        dialog.MaxHeight=400;
        dialog.Show();
        await Task.Delay(40);
        var pageRoot=(DockPanel)dialog.Content;
        var viewport=pageRoot.Children.OfType<ScrollViewer>().Single();
        Button Find(string name) => (Button)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(string name) => Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("OpenNavigator");
        dialog.UpdateLayout();
        Check(!Find("InspectBrowser").IsEnabled && !Find("ListWindows").IsEnabled &&
            Find("ChooseObserver").IsEnabled && chat.ObserverProgram==null &&
            LogicalTreeHelper.FindLogicalNode(dialog,"NavigationTask")==null,
            "Cylon navigation needs a separate target and explicit observer selection");
        Click("AppsBack");
        Click("OpenInspector");
        dialog.UpdateLayout();
        Check(!Find("ListWindows").IsEnabled && !Find("InspectBrowser").IsEnabled &&
            !Find("StopInspector").IsVisible && Find("ChooseObserver").IsEnabled && chat.ObserverProgram==null,
            "inspection is inactive until an observer is explicitly chosen");
        Snapshot(dialog,"apps-inspector",420,390);
        Click("AppsBack");
        Click("OpenAgents");
        ((Expander)LogicalTreeHelper.FindLogicalNode(dialog,"AgentManual")).IsExpanded=true;
        ((Expander)LogicalTreeHelper.FindLogicalNode(dialog,"AgentPaths")).IsExpanded=true;
        await Task.Delay(40);
        viewport.ScrollToEnd();
        dialog.UpdateLayout();
        var back=Find("AppsBack");
        var connect=Find("AgentConnect");
        Check(viewport.ScrollableHeight>0 && viewport.VerticalOffset>0 &&
            back.TranslatePoint(new Point(),pageRoot).Y>=0 &&
            connect.TranslatePoint(new Point(0,connect.ActualHeight),pageRoot).Y<=pageRoot.ActualHeight+1,
            "compact Apps window keeps navigation pinned and Connect reachable");
        Snapshot(dialog,"agents-scrolled",(int)pageRoot.ActualWidth,(int)pageRoot.ActualHeight);
        var paths=(Expander)LogicalTreeHelper.FindLogicalNode(dialog,"AgentPaths");
        paths.IsExpanded=false;
        ((TextBox)LogicalTreeHelper.FindLogicalNode(dialog,"AgentNode")).Clear();
        Click("AgentConnect");
        await Task.Delay(40);
        dialog.UpdateLayout();
        var error=(TextBlock)LogicalTreeHelper.FindLogicalNode(dialog,"ConnectionError");
        Check(paths.IsExpanded && error.IsVisible && error.Text.Contains("node.exe") && connect.IsEnabled &&
            error.TranslatePoint(new Point(0,error.ActualHeight),pageRoot).Y<=pageRoot.ActualHeight+1,
            "invalid setup explains which path to fix in the compact window");
        dialog.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(dialog),Environment.TickCount,System.Windows.Input.Key.Escape)
            {RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});
        dialog.UpdateLayout();
        Check(dialog.IsVisible && Find("OpenAgents")!=null && viewport.VerticalOffset==0,
            "Escape returns to the top of the directory without dismissing Apps");
        dialog.Close();
        var app=AppProfile.Parse("Demo","https://example.test/mcp");
        var mock=new RemoteApp();
        using (var client=new AppConnection(app,mock)) {
            await client.Discover(CancellationToken.None);
            var ranked=AppGuide.Ranked(client.Tools,"lookup an app");
            var review=chat.ReviewApp(app,client,ranked,"lookup","{}",(k,v)=>{throw new Exception();});
            Snapshot(review,"review",490,505);
            review.Close();
            Check(mock.Count==3 && ranked.Single()=="lookup","MCP discovers via HTTP events without running tools on dismiss");
            Check(await client.Call("lookup",Json.Read("{}"),CancellationToken.None)=="Arcane" && mock.Count==4,"MCP initialized session accepts one approved call");
            try { await client.Call("unknown",new {},CancellationToken.None); throw new Exception(); }
            catch (ArgumentException) {Check(mock.Count==4,"MCP rejects invented tools");}
        }
        foreach (string bad in new[]{"http://example.test/mcp","https://example.test/mcp?key=x","https://user@example.test","{\"mcpServers\":{}}"}) {
            try {AppProfile.Parse("Demo",bad);throw new Exception("accepted invalid app");} catch (ArgumentException) {}
        }
        Check(AppGuide.Requests("Check SSNapp status",AppGuide.Social) && !AppGuide.Requests("What is SSNapp?",AppGuide.Social) &&
            AppGuide.Mentions("Show Social Stream Ninja status",AppGuide.Social) && !AppGuide.Mentions("xssapp",AppGuide.Social) &&
            AppGuide.Quick("Check SSNapp status")=="ssapp_get_status" && AppGuide.Quick("Stop all sources")==null,"app mention routing and SSNapp read shortcuts");
        string root=Path.GetFullPath("build/apps-"+Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root,"socialstream"));
        try {
            string exe=Path.Combine(root,"socialstream","socialstream.exe");
            File.WriteAllText(exe,"never launched");
            File.WriteAllText(Path.Combine(root,"Demo.json"),"{\"mcpServers\":{\"a\":{\"url\":\"https://example.test/mcp\"}}}");
            File.WriteAllText(Path.Combine(root,"Bad.json"),"broken");
            Directory.CreateDirectory(Path.Combine(root,"Sound"));
            File.WriteAllText(Path.Combine(root,"Sound","session.json"),"unreadable session");
            Check(AgentInbox.LocalIds(root).SequenceEqual(new[]{"Sound"}),"only named Ninja profiles with session files appear");
            File.Copy(Path.Combine(root,"Demo.json"),Path.Combine(root,"Sound","arcane-mcp.json"));
            var items=AppDiscovery.Find(new[]{root},root);
            var social=AppProfile.Parse(AppGuide.Social,items[AppGuide.Social]);
            Check(items.Count==3 && items.ContainsKey("Sound") && items.ContainsKey("Demo") && social.Program==exe && social.Arguments.Single()=="--ssapp-mcp",
                "app discovery suggests installed SSNapp and valid local manifests without launching them");
            string query="Check my SSNapp chat, summarize the questions I missed, and read them aloud.";
            var apps=new[]{social,app};
            var events=Enumerable.Range(1,18).Select(n=>new {data=new {chatmessage="Question "+n+"?",privateField="omit"}}).ToArray();
            var excerpt=AppConnection.RecentMessages(Json.Read(Json.Write(new {events})));
            Check(excerpt.Contains("Question 18?") && !excerpt.Contains("Question 1?") && !excerpt.Contains("omit"),
                "recent chat selects the newest 12 messages and excludes unrelated fields");
            var plan=AppStep.Parse("Check SSNapp status, then list its sources, then ask Demo about sound",apps);
            Check(plan.Count==3 && plan[1].App==social && plan[2].App==app && !plan[2].Request.Contains("SSNapp") &&
                AppGuide.Quick(query)=="ssapp_get_recent_source_events" && AppStep.ReadAloud(query) &&
                !AppStep.ReadAloud("Do not read it aloud"),"ordered app steps, isolated requests and one-answer speech");
            try { AppStep.Parse("Check SSNapp status then list sources then show chat then ask Demo",apps); throw new Exception(); }
            catch (ArgumentException) { Check(true,"app actions capped before execution"); }
            var read=Json.Read("{\"annotations\":{\"readOnlyHint\":true}}");
            var docs=AppProfile.Parse("Microsoft Learn","https://learn.microsoft.com/api/mcp");
            docs.TrustedReads=true;
            var search=new AppStep {App=docs,Request="Ask Microsoft Learn about screen capture"};
            var spec=Json.Read("{\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"properties\":{\"query\":{}},\"required\":[\"query\"]}}");
            Check(search.SearchQuery()=="screen capture" && search.Trusted("microsoft_docs_search",spec,true) &&
                !search.Trusted("microsoft_docs_fetch",spec,true) && !search.Trusted("microsoft_docs_search",spec,false),
                "trusted docs searches accept only direct search words for a known tool");
            search.App=AppProfile.Parse("Microsoft Learn","https://example.test/mcp");
            Check(search.SearchQuery()==null,"custom endpoints do not inherit built-in search routing");
            const string status="ssapp_get_status";
            Check(!plan[0].Trusted(status,read,true),"reading without review is opt-in");
            social.TrustedReads=true;
            Check(plan[0].Trusted(status,read,true) && !plan[0].Trusted(status,read,false) &&
                !plan[0].Trusted("ssapp_start_source",read,true) && !plan[0].Trusted(status,Json.Read("{}"),true) &&
                !plan[0].Trusted(status,Json.Read("{\"annotations\":{\"readOnlyHint\":true,\"destructiveHint\":true}}"),true),
                "trusted reads exclude remote models, edits and contradictory tool hints");
            var prefs=new Preferences(Path.Combine(root,"private.txt"),@"Software\ArcaneNoInstallTest");
            var first=new ChatWindow(prefs);
            social.Remember=true;
            first.SaveApp(social.Name,social);
            first.SaveApp(app.Name,app);
            first.Window.Close();
            var second=new ChatWindow(prefs);
            Check(second.EnabledApp(social.Name)?.TrustedReads==true && second.EnabledApp(app.Name)==null &&
                !File.ReadAllText(Path.Combine(root,"private.apps")).Contains("example.test"),"encrypted app choices survive restart only when requested");
            second.SaveApp(social.Name,null);
            second.Window.Close();
            var third=new ChatWindow(prefs);
            Check(third.EnabledApp(social.Name)==null,"turning off a remembered app revokes access across restart");
            third.Window.Close();
            var longChat=Enumerable.Range(0,500).Select(n=>new Turn(n%2==0 ? "user" : "assistant","Test turn "+n)).ToList();
            var speed=new ChatWindow(prefs);
            var timer=Stopwatch.StartNew();
            speed.SelectChat(longChat);
            var messages=((StackPanel)speed.Window.FindName("Messages")).Children;
            Check(messages.Count==13 && speed.History.Count==500,"switch to 500 messages, first 12 controls built in "+timer.ElapsedMilliseconds+"ms");
            ((Button)messages[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(messages.Count==37 && longChat.Count==500,"history pages preserve all model context");
            speed.Window.Close();
        } finally { Directory.Delete(root,true); }
    }

    static async Task PopulatedFeed(string node,string script,string endpoint)
    {
        string setup=Json.Write(new {mcpServers=new {social=new {command=node,args=new[]{script},env=new {SSAPP_CONTROL_URL=endpoint}}}});
        var app=AppProfile.Parse(AppGuide.Social,setup);
        var file=Path.GetFullPath("build/feed-"+Guid.NewGuid()+".txt");
        var chat=new ChatWindow(new Preferences(file,@"Software\ArcaneNoInstallTest"));
        chat.EnableApp(app);
        var token=CancellationToken.None;
        var label=(TextBlock)chat.Window.FindName("QuestionStatus");
        try {
            using (var client=new AppConnection(app)) {
                await client.Discover(token);
                string first=await client.RecentChat(true,token);
                Check(first.Contains("download the app?") && !first.Contains("Earlier message 15"),"recent feed starts at the newest twelve events");
                Check((await client.RecentChat(true,token)).Contains("No new"),"repeated checks exclude previously read messages");
                var monitor=chat.WatchQuestions(app);
                for (int i=0;i<100 && !label.Text.Contains("2 new");i++) await Task.Delay(60);
                Check(label.Text.Contains("2 new") && chat.History.Count==0,"two new SSNapp questions, no inference or chat history");
                Snapshot(chat.Window,"question-watch",844,580);
                string delta=await client.RecentChat(true,token);
                Check(delta.Contains("camera again?") && !delta.Contains("download the app?"),"watching preserves the manual check position");
                chat.StopQuestions();
                await monitor;
                Check(label.Text=="" && ((DockPanel)chat.Window.FindName("QuestionBar")).Visibility==Visibility.Collapsed,
                    "stop cancels a live read and clears the alert");
            }
        } finally { chat.StopQuestions();chat.Window.Close();File.Delete(file); }
    }

    static async Task LiveSocial(string node,string script,string endpoint,string engine,string model)
    {
        string setup=Json.Write(new {mcpServers=new {social=new {command=node,args=new[]{script},env=new {SSAPP_CONTROL_URL=endpoint}}}});
        var app=AppProfile.Parse(AppGuide.Social,setup);
        app.TrustedReads=true;
        string file=Path.GetFullPath("build/live-"+Guid.NewGuid()+".txt");
        var chat=new ChatWindow(new Preferences(file,@"Software\ArcaneNoInstallTest"){Engine=engine});
        var other=new Preferences(Path.ChangeExtension(file,"other"),@"Software\ArcaneNoInstallTest");
        new ServiceOptions {Mcp=true}.Save(other.ServicePath);
        string pipe="Arcane.Pair."+Guid.NewGuid().ToString("N");
        var host=new ChatWindow(other){AutomationPipe=pipe};
        var desktop=AppProfile.Parse("Desktop",Json.Write(new {mcpServers=new {test=new {
            command=typeof(Smoke).Assembly.Location,args=new[]{"--mcp-test-adapter",pipe}
        }}}));
        var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
        timer.Tick+=(_,e)=>{
            foreach (var window in Application.Current.Windows.OfType<Window>().Where(w=>w.Title=="Use SSNapp?").ToArray()) window.Close();
            var dialog=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Use Desktop?" && w.IsVisible);
            if (dialog==null) return;
            var body=(StackPanel)((ScrollViewer)dialog.Content).Content;
            ((StackPanel)body.Children.OfType<Expander>().Single().Content).Children.OfType<ComboBox>().Single().SelectedItem="arcane_get_status";
            body.Children.OfType<TextBox>().Single().Text="{}";
            body.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single(b=>(string)b.Content=="Run once")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        try {
            host.StartServices(false);
            timer.Start();
            chat.EnableApp(app);
            var clock=Stopwatch.StartNew();
            string results=await chat.UseApps(AppStep.Parse("Check SSNapp status then list sources then show chat",new[]{app}),CancellationToken.None);
            Check(results!=null && results.Contains("ssapp_get_status") && results.Contains("ssapp_list_sources") &&
                results.Contains("ssapp_get_recent_source_events"),"live SSNapp status, sources and recent events in "+clock.ElapsedMilliseconds+"ms");
            await chat.OpenModel(model);
            string prompt="Check my SSNapp chat, summarize the questions I missed, and read them aloud.";
            chat.Prompt.Text=prompt;
            await chat.Send();
            Check(chat.History.Count==2 && chat.History[0].Text==prompt && chat.History[1].ReadOnce && chat.History[1].Text.Length>0,
                "live SSNapp events to local Arcane answer with one-shot speech requested");
            var pair=AppStep.Parse("List SSNapp sources then check Desktop status",new[]{app,desktop});
            results=await chat.UseApps(pair,CancellationToken.None);
            Check(results.Contains("ssapp_list_sources") && results.Contains("arcane_get_status"),
                "live SSNapp plus a separate Arcane MCP host, with review for the second step");
        } finally {
            timer.Stop(); chat.Window.Close(); host.Window.Close();
            File.Delete(file); File.Delete(other.ServicePath);
        }
    }

    static async Task SocialApp(string node,string script,string engine=null,string model=null)
    {
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try {
            string endpoint="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port;
            var fixture=Task.Run(async ()=>{
                var routes=new[]{"capabilities","status"};
                foreach (string route in engine==null ? routes : routes.Concat(routes)) {
                    using (var c=await server.AcceptTcpClientAsync())
                    using (var reader=new StreamReader(c.GetStream())) {
                        if (!(await reader.ReadLineAsync()).StartsWith("GET /api/v1/"+route+" ")) throw new Exception("Wrong route");
                        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) {}
                        string json="{\"ok\":true,\"payload\":{\"message\":\"fixture-ready\"}}";
                        var bytes=Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "+json.Length+"\r\n\r\n"+json);
                        await c.GetStream().WriteAsync(bytes,0,bytes.Length);
                    }
                }
            });
            var setup=Json.Write(new {mcpServers=new {social=new {command=node,args=new[]{script},env=new {SSAPP_CONTROL_URL=endpoint}}}});
            var app=AppProfile.Parse(AppGuide.Social,setup);
            var clock=Stopwatch.StartNew();
            using (var client=new AppConnection(app)) {
                await client.Discover(CancellationToken.None);
                var result=await client.Call("ssapp_get_status",Json.Read("{}"),CancellationToken.None);
                Check(result.Contains("fixture-ready"),"SSNapp real adapter + simulated control API, "+client.Tools.Count+" tools, status in "+clock.ElapsedMilliseconds+"ms");
            }
            if (engine!=null) {
                string file=Path.GetFullPath("build/app-"+Guid.NewGuid()+".txt");
                var chat=new ChatWindow(new Preferences(file,@"Software\ArcaneNoInstallTest"){Engine=engine});
                var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
                bool approved=false;
                try {
                    await chat.OpenModel(model);
                    chat.EnableApp(app);
                    timer.Tick+=(_,e)=>{
                        var review=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Use SSNapp?" && w.IsVisible);
                        if (review==null) return;
                        timer.Stop();
                        var body=(StackPanel)((ScrollViewer)review.Content).Content;
                        Snapshot(review,"ssnapp",490,270);
                        if ((string)((StackPanel)body.Children.OfType<Expander>().Single().Content).Children.OfType<ComboBox>().Single().SelectedItem!="ssapp_get_status") {review.Close();return;}
                        approved=true;
                        body.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single(b=>(string)b.Content=="Run once")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    timer.Start();
                    string prompt="Check SSNapp status. What is the exact message field?";
                    chat.Prompt.Text=prompt;
                    await chat.Send();
                    Check(approved && chat.History.Count==2 && chat.History[0].Text==prompt && chat.History[1].Text.Length>0,
                        "SSNapp mention, review and native response without storing the tool payload");
                    Console.WriteLine(chat.History[1].Text.Substring(0,Math.Min(140,chat.History[1].Text.Length)));
                } finally {timer.Stop(); chat.Window.Close();File.Delete(file);}
            }
            if (await Task.WhenAny(fixture,Task.Delay(3000))!=fixture) throw new Exception("Control fixture did not receive expected calls");
            await fixture;
        } finally {server.Stop();}
    }
}
