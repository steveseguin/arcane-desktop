using ArcaneDesktop;
using System;
using System.Collections.Generic;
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
using System.Windows.Interop;

// Opt-in tests of the packaged observer. Only test-owned pages and a disposable
// window are used. Even in the live variant the redirect test is entirely local.
internal static partial class ControlGoalLive
{
    const string Web="Scroll down to Reports directory. Open it, follow Warehouse stock, then press Preview chart.";
    const string ShortWeb="Find the requested chart.";
    const string Native="Select the Delivery calendar tab. Stop when that tab is selected.";
    const string Redirect="Open the Team directory and find Office hours.";
    const string Api="https://api.openai.com/v1";
    static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // The offline responder chooses by visible label. Check the same fixture
    // boundary before forwarding requests in the optional connected run.
    sealed class Planner : DelegatingHandler
    {
        readonly bool live;
        internal int Calls;
        internal bool SeedStall;
        internal long Milliseconds;
        internal bool Live => live;
        internal Planner(bool live) : base(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,UseProxy=false
        }) { this.live=live; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (live && request.Method==HttpMethod.Get && request.RequestUri.AbsoluteUri==Api+"/models")
                return await base.SendAsync(request,token);
            Require(request.Method==HttpMethod.Post && request.RequestUri.AbsoluteUri==Api+"/chat/completions",
                "Unexpected model endpoint.");
            Calls++;
            var body=await request.Content.ReadAsStringAsync();
            var messages=(object[])Json.Get(Json.Read(body),"messages");
            var content=Json.Str(messages[1],"content");
            var data=Json.Map(Json.Read(content));
            string task=Json.Str(data,"task");
            Require((task==Web || task==Native || task==ShortWeb+" — "+Web ||
                (SeedStall && task==ShortWeb) || (!live && task==Redirect) || task==EastEdit || task==WestRegion) && data.ContainsKey("history") &&
                !content.Contains("127.0.0.1") && !content.Contains("Outside scope") && !content.Contains("Window fixture") &&
                !content.Contains("Hidden draft") && !content.Contains("private-id"),
                "Unexpected goal context. Stopped before forwarding.");
            var rows=((object[])data["controls"]).Cast<object[]>().ToArray();
            var names=new[]{"Overview","Delivery calendar","Locations","Scroll","Operations hub","Reports directory",
                "Sales forecast","Warehouse stock","Order history","Stock levels","Filter","Preview chart","Team directory",
                "Edit (North Pier)","Edit (East Yard)","Region","Region (East)","Region (West)","Editing East Yard"};
            Require(rows.All(row=>row.Length>=3 && names.Contains(row[2] as string)),
                "Unexpected fixture label. Stopped before forwarding.");
            // Force exactly one planning dead end locally. All subsequent
            // decisions in the live variant come from the connected model.
            if (SeedStall) {
                SeedStall=false;
                return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer("none"));
            }
            if (live) {
                var clock=Stopwatch.StartNew();
                try { return await base.SendAsync(request,token); }
                finally { Milliseconds+=clock.ElapsedMilliseconds; }
            }
            string Choice(string name,string op)
            {
                var row=rows.Single(r=>Equals(r[2],name));
                if (op=="follow") Require(row.Contains("follow"),"Missing follow capability.");
                return row[0]+" "+op;
            }
            bool Has(string name) => rows.Any(r=>Equals(r[2],name));
            string answer=task==EastEdit ? Choice("Edit (East Yard)","finish") :
                task==Native ? Choice("Delivery calendar",
                    rows.Any(r=>Equals(r[2],"Delivery calendar") && r.Contains("follow")) ? "follow" : "done") :
                task==Redirect ? Choice("Team directory","follow") :
                Has("Preview chart") ? Choice("Preview chart","activate") :
                Has("Warehouse stock") ? Choice("Warehouse stock","follow") :
                Has("Reports directory") ? Choice("Reports directory","follow") :
                "0 down\nnext Reports directory\nnext Warehouse stock";
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(answer));
        }
    }

    internal static async Task CheckPack(string observer,bool luna,bool context=false)
    {
        string key=null;
        if (luna) {
            Require(Console.IsInputRedirected,"Supply the live test key on redirected standard input.");
            key=Console.ReadLine()?.Trim();
            Require(!string.IsNullOrEmpty(key),"Missing test key.");
        }
        var app=Application.Current;
        var previous=app.ShutdownMode;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try {
            var handler=new Planner(luna);
            using (var model=new ArcaneServer(Api,handler,compatible:true,key:key)) {
                if (luna) await model.Connect(CancellationToken.None,"gpt-6-luna");
                else model.Model="offline";
                if (context) {
                    await ContextChecks(observer,model,handler);
                    return;
                }
                await ExactSelection(observer,model,handler);
                await WindowGoal(observer,model,handler);
                await WindowGoal(observer,model,handler,help:true);
                await Site(observer,model,handler);
                await GoalDialog(observer);
            }
        } finally { app.ShutdownMode=previous; }
    }

    // Use the real UIA provider and the fixture's independent event log.
    // The request is deliberately literal, outside the scored task list.
    static async Task ExactSelection(string observer,ArcaneServer model,Planner handler)
    {
        using (var fixture=new ControlWorkflows("dispatch-dock"))
        using (var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15))) {
            var window=fixture.Target;
            var pipe=new ObservationPipe(observer,window.ObservationArguments().Concat(new[]{"--guide"}).ToArray());
            var session=new ObservationSession("window",pipe.ExchangeAsync,pipe.CloseAsync);
            var token=deadline.Token;
            int calls=handler.Calls;
            try {
                await session.StartGuideAsync(token);
                var scene=await session.SceneAsync(token);
                var goal=new ControlGoal("Select East loading dock",session,scene);
                var watch=Stopwatch.StartNew();
                var result=await goal.RunAsync(model,window.VerifyObservation,_=>{},token);
                Require(result.Review?.Steps.Count==1 && result.Review.Steps[0].Target.Name=="East loading dock" &&
                    result.Actions==0 && result.Evidence==null && Equals(Json.Get(fixture.Grade(),"matched"),0),
                    "Literal command must wait for review.");
                result=await goal.RunReviewedAsync(result.Review,window.VerifyObservation,_=>{},token);
                Require(result.Evidence=="East loading dock" && result.Confirmation=="observed" &&
                    result.Calls==0 && calls==handler.Calls && Json.Flag(fixture.Grade(),"passed"),
                    "Expected one locally confirmed selection without sending labels.");
                Console.WriteLine("PASS exact Windows selection, one review, zero model calls, {0} ms",watch.ElapsedMilliseconds);
            } finally { await session.CloseAsync(); }
        }
    }

    static async Task Exercise(string observer,ArcaneServer model,Planner handler,string task,
        WindowView window=null,string url=null,bool help=false)
    {
        var args=window==null ? new[]{"--browser"} : window.ObservationArguments();
        var pipe=new ObservationPipe(observer,args.Concat(new[]{"--guide"}).ToArray());
        var inputs=new List<string>();
        Task<string> Exchange(string line,CancellationToken cancel)
        {
            string op=Json.Str(Json.Read(line),"op");
            if (op!="hello" && op!="scene" && op!="read" && op!="suggest") {
                inputs.Add(op);
                Require(op=="follow" || op=="scroll","Unexpected automatic input.");
            }
            return pipe.ExchangeAsync(line,cancel);
        }
        var session=new ObservationSession(window==null?"browser":"window",Exchange,pipe.CloseAsync);
        string origin=window==null ? new Uri(url).GetLeftPart(UriPartial.Authority) : "";
        void Verify()
        {
            window?.VerifyObservation();
            if (task!=Redirect) Require(session.Origin==origin,"Unexpected navigation origin.");
        }
        using (var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(105))) {
            var token=deadline.Token;
            try {
                await session.StartGuideAsync(token,url);
                var scene=await session.SceneAsync(token);
                Require(session.Origin==origin,"Wrong initial target.");
                if (task==Web) Require(!scene.Any(n=>n.Name=="Reports directory"),"Expected a link below the fold.");
                if (task==Native) Require(scene.Any(n=>n.Name=="Delivery calendar" && n.Role=="tab" && n.Follow),
                    "UI Automation did not expose an eligible unselected tab.");
                handler.SeedStall=help;
                var goal=new ControlGoal(help && task==Web?ShortWeb:task,session,scene);
                int calls=handler.Calls;
                long ms=handler.Milliseconds;
                var watch=Stopwatch.StartNew();
                var result=await goal.RunAsync(model,Verify,message=>Console.WriteLine("  "+message.Replace("\n"," · ")),token);
                if (help) {
                    Require(inputs.Count==0 && result.Calls==1 && result.Recovery!=null,"Missing seeded stall.");
                    var options=await goal.RankAsync(result.Recovery,token);
                    var pick=task==Native ? options.Single(o=>o.Target?.Name=="Delivery calendar") : null;
                    result=await goal.RecoverAsync(result.Recovery,pick,task==Web?Web:null,Verify,_=>{},token);
                    Console.Write("Seeded stall + "+(task==Web?"clarification":"tab pick")+" · ");
                }
                Console.WriteLine("Goal {0} · model calls after any seed {1}, actions {2}, {3:F1} ms overall, {4} ms awaiting remote headers",
                    task==Native?"tab":task==Web?"reports":"redirect",handler.Calls-calls-(help?1:0),inputs.Count,
                    watch.Elapsed.TotalMilliseconds,handler.Milliseconds-ms);
                Require(result.Calls==handler.Calls-calls,"Unexpected model call count.");
                if (task==Native) {
                    Require(inputs.SequenceEqual(new[]{"follow"}) && result.Actions==1 && result.Review==null &&
                        result.Evidence=="Delivery calendar" && result.Scene.Any(n=>n.Name=="Delivery calendar" && n.Selected==true),
                        "Tab selection was not verified. "+result.Message);
                } else if (task==Web) {
                    Require(handler.Live || result.Calls==(help?3:2),"The scripted route should use only two model calls.");
                    Require(inputs.SequenceEqual(new[]{"scroll","follow","follow"}) && result.Actions==3 &&
                        result.Scene.Any(n=>n.Role=="heading" && n.Name=="Stock levels") &&
                        result.Review?.Steps.Count==1 && result.Review.Steps[0].Operation=="activate" &&
                        result.Review.Steps[0].Target.Name=="Preview chart",
                        "Expected two links followed by a held button proposal. "+result.Message);
                } else {
                    Require(inputs.SequenceEqual(new[]{"follow"}) && handler.Calls-calls==1 &&
                        result.Review==null && session.Origin!=origin,
                        "A redirect must end the goal before sharing another observation.");
                }
            } finally { await session.CloseAsync(); }
        }
    }

    // Exercise the two approval boundaries through the actual Apps screen.
    // This responder never contacts a server, even in a live Luna run.
    sealed class PracticeModel : HttpMessageHandler
    {
        internal int Calls;
        internal readonly TaskCompletionSource<bool> Waiting=
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var messages=(object[])Json.Get(Json.Read(await request.Content.ReadAsStringAsync()),"messages");
            var payload=Json.Read(Json.Str(messages[1],"content"));
            var rows=((object[])Json.Get(payload,"controls")).Cast<object[]>().ToArray();
            string Row(string label) => rows.Single(r=>Equals(r[2],label))[0].ToString();
            Calls++;
            if (Calls==1) {
                Waiting.TrySetResult(true);
                await Task.Delay(Timeout.Infinite,token);
            }
            string answer;
            if (Calls<=3) answer="none";
            else if (Calls==4) {
                Require(Json.Str(payload,"task").EndsWith(" — Use the bottom button"),"Missing clarification.");
                answer=Row("Workspace name")+" fill Studio\n"+Row("Live captions")+" on\n"+Row("Save settings")+" activate";
            }
            else {
                Require(((object[])Json.Get(payload,"history")).Length==3,"Missing approved step history.");
                answer=Row("Saved")+" done";
            }
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(answer));
        }
    }

    static async Task GoalDialog(string observer)
    {
        var handler=new PracticeModel();
        var prefs=new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs){ObserverProgram=observer,
            server=new ArcaneServer("http://127.0.0.1",handler){Model="fixture"}};
        var dialog=chat.AppLibrary();
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        async Task Click(string name,bool wait=true)
        {
            dialog.UpdateLayout();
            var button=Find<Button>(name);
            Require(button?.IsVisible==true && button.IsEnabled,"Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timer=Stopwatch.StartNew();
            while (wait && Find<ListBox>("ControlRows")?.IsEnabled==false &&
                Find<Button>("ChooseObserver")?.IsVisible==false) {
                if (timer.ElapsedMilliseconds>15000) throw new TimeoutException(name);
                await Task.Delay(20);
            }
            dialog.UpdateLayout();
        }
        try {
            dialog.ShowActivated=false;
            dialog.Opacity=0;
            dialog.Show();
            await Click("OpenNavigator");
            var enable=Find<CheckBox>("AllowGoalNavigation");
            Require(enable.IsChecked==false,"Continuous navigation must be opt-in.");
            enable.IsChecked=true;
            await Click("InspectBrowser");
            await Click("NavigationExample");
            var panel=Find<Expander>("ReviewGoal");
            Require(!panel.IsExpanded && handler.Calls==0,"Unexpected automatic sharing.");
            panel.IsExpanded=true;
            await Click("StartGoal",false);
            Require(await Task.WhenAny(handler.Waiting.Task,Task.Delay(5000))==handler.Waiting.Task,"Expected a planning call.");
            await Click("PauseGoal");
            var feedback=Find<TextBlock>("NavigationResult");
            Require(feedback.Text.Contains("Paused") && handler.Calls==1,"Pause must leave the site available.");
            panel.IsExpanded=true;
            await Click("StartGoal");
            var list=Find<ListBox>("GoalChoices");
            Require(list?.IsVisible==true && list.SelectedItem==null && !Find<Button>("ChooseGoalStep").IsEnabled &&
                !Find<Button>("ClarifyGoal").IsEnabled && handler.Calls==2,"Stall must wait for an explicit choice.");
            list.SelectedItem=list.Items.Cast<GoalOption>().Single(o=>o.Target?.Name=="Save settings");
            Find<TextBox>("GoalDetail").Text="Draft only";
            await Click("ChooseGoalStep");
            Require(Find<Button>("ResumeGoal").IsVisible && handler.Calls==2 && Find<ListBox>("GoalChoices")==null &&
                Find<TextBlock>("NavigationPlan").Text.Contains("Save settings"),"A choice must only propose the button.");
            await Click("DiscardNavigation");
            panel.IsExpanded=true;
            await Click("StartGoal");
            var detail=Find<TextBox>("GoalDetail");
            Require(detail.Text=="" && handler.Calls==3,"Unsent detail leaked to another goal.");
            detail.Text="password";
            Require(!Find<Button>("ClarifyGoal").IsEnabled,"Sensitive detail must not be sent.");
            detail.Text="Use the bottom button";
            await Click("ClarifyGoal");
            Require(Find<Button>("ResumeGoal").IsVisible && handler.Calls==4 && Find<TextBox>("GoalDetail")==null &&
                Find<TextBlock>("NavigationPlan").Text.Contains("Save settings"),"Missing input review.");
            await Click("ResumeGoal");
            Require(feedback.Text.Contains("Saved") && handler.Calls==5 &&
                !Find<Button>("ResumeGoal").IsVisible,"Review did not resume through visible evidence.");
            await Click("StopInspector");
            Require(Find<Button>("StartGoal")==null && enable.IsChecked==false,"Approval was retained.");
            Console.WriteLine("PASS goal UI opt-in, pause, Cylon choices, held button, discard, clarification, review and Saved");
        } finally {
            dialog.Close();
            await chat.ObserverShutdown;
            chat.server.Dispose();
            chat.server=null;
            chat.Window.Close();
        }
    }

    static async Task WindowGoal(string observer,ArcaneServer model,Planner handler,bool help=false)
    {
        var tabs=new TabControl {Items={new TabItem {Header="Overview"},new TabItem {Header="Delivery calendar"},
            new TabItem {Header="Locations"}},SelectedIndex=0};
        var window=new Window {Title="Window fixture",ShowActivated=false,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=460,Height=150,Content=tabs};
        try {
            window.Show();
            window.UpdateLayout();
            var events=new List<int>();
            tabs.SelectionChanged+=(_,e)=>events.Add(tabs.SelectedIndex);
            window.PreviewKeyDown+=(_,e)=>events.Add(-1);
            window.PreviewMouseDown+=(_,e)=>events.Add(-1);
            await Exercise(observer,model,handler,Native,new WindowView(new WindowInteropHelper(window).Handle,window.Title),help:help);
            Require(events.SequenceEqual(new[]{1}) && tabs.SelectedIndex==1,"Unexpected native events.");
            Console.WriteLine("PASS WPF observed one targeted tab selection and no keyboard or pointer events");
        } finally { window.Close(); }
    }

    static int FreePort()
    {
        var probe=new TcpListener(IPAddress.Loopback,0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }

    static async Task Site(string observer,ArcaneServer model,Planner handler)
    {
        using (var site=new HttpListener()) {
            string root="http://127.0.0.1:"+FreePort()+"/";
            site.Prefixes.Add(root);
            site.Start();
            string other="http://127.0.0.1:"+FreePort()+"/";
            site.Prefixes.Add(other);
            string path=Guid.NewGuid().ToString("N")+"/";
            var requests=new List<string>();
            async Task Serve()
            {
                while (site.IsListening) {
                    HttpListenerContext context;
                    try { context=await site.GetContextAsync(); }
                    catch (HttpListenerException) when (!site.IsListening) { break; }
                    catch (ObjectDisposedException) { break; }
                    using (var response=context.Response) {
                        var url=context.Request.Url.AbsoluteUri;
                        requests.Add(url);
                        string body;
                        if (url==root+path+"hub")
                            body="<section style='height:110vh'><h1>Operations hub</h1></section><a href='reports'>Reports directory</a>";
                        // A real DOM click would run the page's handlers. A reviewed
                        // direct follow must reach the destination without firing them.
                        else if (url==root+path+"reports")
                            body="<h1>Reports directory</h1><ul><li><a href='sales'>Sales forecast</a></li>"+
                                "<li><a href='warehouse'>Warehouse stock</a></li><li><a href='past'>Order history</a></li></ul>"+
                                "<script>document.addEventListener('click',e=>{e.preventDefault();location.href='clicked'})</script>";
                        else if (url==root+path+"warehouse")
                            body="<h1>Stock levels</h1><input aria-label='Filter' value='Hidden draft'>"+
                                "<button onclick=\"location.href='clicked'\">Preview chart</button>";
                        else if (url==root+path+"team") body="<a href='directory'>Team directory</a>";
                        else if (url==root+path+"directory") {
                            response.Redirect(other+path+"hours");
                            continue;
                        } else if (url==other+path+"hours") body="<h1>Outside scope</h1><button>Office hours</button>";
                        else { response.StatusCode=404; continue; }
                        var data=Encoding.UTF8.GetBytes("<!doctype html><link rel=icon href='data:,'>"+body);
                        response.ContentType="text/html; charset=utf-8";
                        response.ContentLength64=data.Length;
                        await response.OutputStream.WriteAsync(data,0,data.Length);
                    }
                }
            }
            var serving=Serve();
            try {
                await Exercise(observer,model,handler,Web,url:root+path+"hub");
                await Exercise(observer,model,handler,Web,url:root+path+"hub",help:true);
                var offline=new Planner(false);
                using (var local=new ArcaneServer(Api,offline,compatible:true){Model="offline"})
                    await Exercise(observer,local,offline,Redirect,url:root+path+"team");
            } finally {
                site.Stop();
                await serving;
            }
            Require(requests.SequenceEqual(new[]{root+path+"hub",root+path+"reports",root+path+"warehouse",
                root+path+"hub",root+path+"reports",root+path+"warehouse",
                root+path+"team",root+path+"directory",other+path+"hours"}),"Unexpected page, repeated action or button click.");
            Console.WriteLine("PASS browser route, held preview and no model call after cross-origin redirect");
        }
    }
}
