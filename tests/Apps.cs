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

    static async Task AppTests(ChatWindow chat)
    {
        var dialog=chat.AppLibrary();
        Snapshot(dialog,"apps",490,390);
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
