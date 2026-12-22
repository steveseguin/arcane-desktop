using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

// Opt-in tests using two separate, packaged observers. No enumeration of the
// user's windows. The bridge below accepts only exact fixture operations.
internal static class ControlPairLive
{
    const string Api="https://api.openai.com/v1";
    const string Model="gpt-6-luna";
    const string Web="In A open the Dispatch board link, then copy the heading of the new page into Route name in B.";
    const string ReturnTrip="Copy the shift label from B into Return route in A.";
    const string Native="In A select the Exhibitors tab, then copy the displayed company name into Company in B.";
    const string Resume=Native+" Afterwards turn on Attended in A.";

    static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Never forward arbitrary rows, instructions from the caller, observer
    // metadata, window titles, URL paths or previous field contents.
    sealed class Planner : DelegatingHandler
    {
        internal readonly bool live;
        internal int Calls;
        internal string Goal;
        internal Planner(bool live):base(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,UseProxy=false
        }) { this.live=live; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (live && Goal==null && request.Method==HttpMethod.Get && request.RequestUri.AbsoluteUri==Api+"/models")
                return await base.SendAsync(request,token);
            Require(request.Method==HttpMethod.Post && request.RequestUri.AbsoluteUri==Api+"/chat/completions" &&
                (Goal==Web || Goal==Native || (!live && (Goal==Resume || Goal==ReturnTrip))) && !request.Headers.Contains("X-Ctx-Session") &&
                !request.Headers.Contains("X-Arcane-Session"),"Unexpected paired planner request.");
            string wire=await request.Content.ReadAsStringAsync();
            Require(!new[]{"127.0.0.1","Disposable exhibits","Disposable worksheet","Unshared draft"}.Any(wire.Contains),
                "Unexpected fixture metadata.");
            var body=Json.Map(Json.Read(wire));
            var messages=(object[])body["messages"];
            Require(body.Count==4 && Equals(body["model"],live?Model:"offline") && Equals(body["stream"],false) &&
                messages.All(m=>Json.Map(m).Count==2) &&
                messages.Length==2 && Json.Str(messages[0],"role")=="system" && Json.Str(messages[1],"role")=="user",
                "Unexpected paired planning envelope.");
            var payload=Json.Map(Json.Read(Json.Str(messages[1],"content")));
            Require(payload.Count==3 && Json.Str(payload,"task")==Goal,"Unexpected paired test task.");
            bool web=Goal==Web || Goal==ReturnTrip;
            string via=web?"Dispatch board":"Exhibitors";
            string source=web?"Redwood Pier":"Northwind Arts";
            string field=web?"Route name":"Company";
            var allowed=new[]{via,source,field,"Overview","Attended","Reference","Cargo index","Scroll"};
            if (web && !live) allowed=allowed.Concat(new[]{"Morning shift","Return route"}).ToArray();
            var states=new[]{"follow","selected","unselected","on","off","down","up","up or down"};
            var roles=new[]{"link","tab","heading","text","textbox","checkbox","page"};
            var rows=((object[])payload["controls"]).Cast<object[]>().ToArray();
            Require(rows.All(row=>row.Length>=3 && row.Length<=4 && row[0] is string id &&
                Regex.IsMatch(id,@"\A[AB][0-9]{1,3}\z") && roles.Contains(row[1] as string) &&
                allowed.Contains(row[2] as string) && (row.Length==3 || states.Contains(row[3] as string))),
                "Non-fixture controls would leave the test.");
            var history=((object[])payload["history"]).Cast<string>().ToArray();
            Require(history.SequenceEqual(new[]{"A followed "+via,"B copied to "+field}.Take(Calls)) &&
                Calls<(Goal==Resume?3:2),"Unexpected paired history.");
            string Id(string name,string side) {
                string id=(string)rows.Single(row=>Equals(row[2],name))[0];
                Require(id.StartsWith(side,StringComparison.Ordinal),"Unexpected fixture side.");
                return id;
            }
            bool revealed=rows.Any(row=>Equals(row[2],source));
            if (Goal==ReturnTrip) {
                Require(revealed && Calls==0,"Expected a fresh goal on the board.");
                Calls++;
                return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(
                    Id("Return route","A")+" copy "+Id("Morning shift","B")));
            }
            Require(revealed==(Calls!=0) && !Goal.Contains(source),"Unexpected value before navigation.");
            string answer=Calls==0 ? Id(via,"A")+" follow" : Calls==1 ?
                Id(field,"B")+" copy "+Id(source,"A") : Id("Attended","A")+" on";
            if (Calls==0 && Goal!=Resume)
                answer+="\n"+Id(field,"B")+" copy new "+(web?"heading":"text");
            Calls++;
            if (live) return await base.SendAsync(request,token);
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(answer));
        }
    }

    internal static async Task CheckPack(string observer,bool luna)
    {
        string key=null;
        if (luna) {
            Require(Console.IsInputRedirected,"Supply the key on redirected standard input.");
            key=Console.ReadLine()?.Trim();
            Require(!string.IsNullOrEmpty(key),"Missing test key.");
        }
        var app=Application.Current;
        var mode=app.ShutdownMode;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try {
            var handler=new Planner(luna);
            using (var model=new ArcaneServer(Api,handler,compatible:true,key:key)) {
                if (luna) await model.Connect(CancellationToken.None,Model);
                else model.Model="offline";
                await Site(observer,model,handler);
                await Exercise(observer,model,handler,Native);
                if (!luna) await Exercise(observer,model,handler,Resume);
            }
        } finally { app.ShutdownMode=mode; }
    }

    static async Task Exercise(string observer,ArcaneServer model,Planner handler,string task,string url=null)
    {
        bool web=task==Web,resume=task==Resume;
        string value=web?"Redwood Pier":"Northwind Arts",name=web?"Route name":"Company";
        var events=new List<string>();
        var inputs=new List<string>();
        var attended=new CheckBox {Content="Attended"};
        var tabs=new TabControl {
            Items={new TabItem {Header="Overview"},new TabItem {Header="Exhibitors",
                Content=new StackPanel {Children={new TextBlock {Text=value},attended}}}},SelectedIndex=0
        };
        var field=new TextBox();
        var decoy=new TextBox {Text="Unshared draft"};
        AutomationProperties.SetName(field,name);
        AutomationProperties.SetName(decoy,"Reference");
        var destination=new StackPanel {Children={field,decoy}};
        if (web && !handler.live) destination.Children.Add(new TextBlock {Text="Morning shift"});
        Window Show(UIElement content)
        {
            var window=new Window {Title=content==tabs?"Disposable exhibits":"Disposable worksheet",
                ShowActivated=false,ShowInTaskbar=false,
                WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=460,Height=160,Content=content};
            window.PreviewKeyDown+=(_,e)=>events.Add("key");
            window.PreviewMouseDown+=(_,e)=>events.Add("pointer");
            try { window.Show();window.UpdateLayout();return window; }
            catch { window.Close();throw; }
        }
        WindowView Bind(Window window) => new WindowView(new WindowInteropHelper(window).Handle,window.Title);
        string approved=null;
        int targetId=0;
        ObservationSession Open(string side,WindowView view)
        {
            var args=view==null ? new[]{"--browser"} : view.ObservationArguments();
            var pipe=new ObservationPipe(observer,args.Concat(new[]{"--guide"}).ToArray());
            async Task<string> Exchange(string line,CancellationToken cancel)
            {
                var frame=Json.Map(Json.Read(line));
                string op=Json.Str(frame,"op");
                if (op=="follow") {
                    Require(side=="A" && inputs.Count==0,"Unexpected automatic move.");
                    inputs.Add(side);
                } else if (op=="apply") {
                    bool exact=side=="B" ? Equals(frame["value"],value) :
                        (resume && Equals(frame["value"],true)) ||
                        (handler.Goal==ReturnTrip && Equals(frame["value"],"Morning shift"));
                    Require(approved==side && Equals(frame["id"],targetId) && exact,"Unexpected reviewed input.");
                    approved=null;
                    inputs.Add(side);
                } else Require(op=="hello" || op=="scene" || op=="read","Unexpected paired input.");
                string response=await pipe.ExchangeAsync(line,cancel);
                if (op=="apply" || op=="follow")
                    Require(Json.Str(Json.Get(Json.Read(response),"result"),"status")==
                        (op=="apply"?"verified":"dispatched"),"Unconfirmed paired input.");
                return response;
            }
            return new ObservationSession(view==null?"browser":"window",Exchange,pipe.CloseAsync);
        }

        Window left=null,right=null;
        ObservationSession a=null,b=null;
        using (var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(105))) {
            var token=deadline.Token;
            try {
                if (!web) left=Show(tabs);
                right=Show(destination);
                tabs.SelectionChanged+=(_,e)=>events.Add("tab "+tabs.SelectedIndex);
                attended.Checked+=(_,e)=>events.Add("attended");
                attended.Unchecked+=(_,e)=>events.Add("reverted");
                field.TextChanged+=(_,e)=>events.Add("fill "+field.Text);
                decoy.TextChanged+=(_,e)=>events.Add("decoy");
                var first=web?null:Bind(left);
                var second=Bind(right);
                a=Open("A",first);
                b=Open("B",second);
                string origin=web?new Uri(url).GetLeftPart(UriPartial.Authority):"";
                void Verify()
                {
                    first?.VerifyObservation();
                    second.VerifyObservation();
                    Require(a.Document==null || a.Origin==origin,"Unexpected fixture navigation.");
                }
                await Task.WhenAll(a.StartGuideAsync(token,url),b.StartGuideAsync(token));
                var scene=await PairScene.ReadAsync(a,b,Verify,token);
                Verify();
                handler.Goal=task;
                handler.Calls=0;
                var goal=new PairedGoal(task,scene);
                var watch=Stopwatch.StartNew();
                var result=await goal.RunAsync(model,Verify,_=>{},token);
                Require(result.Review?.Steps.Count==1 && goal.ReviewSide=="B" &&
                    goal.ReviewSummary.Contains(value) && goal.ReviewSummary.Contains(name) &&
                    inputs.SequenceEqual(new[]{"A"}) && field.Text=="" && events.Count==(web?0:1),
                    "Expected the exact copy to pause before editing B. "+result.Message);
                var copy=result.Review.Steps[0];
                Require(copy.Operation=="fill" && copy.Target.Role=="textbox" && copy.Target.Name==name &&
                    copy.Text==value && result.Calls==handler.Calls && (result.Calls==1 || result.Calls==2) &&
                    (handler.live || result.Calls==(resume?2:1)),
                    "Incorrect copy proposal.");
                int planCalls=result.Calls;
                approved="B";
                targetId=copy.Target.Id;
                result=await goal.RunReviewedAsync(result.Review,resume,Verify,_=>{},token);
                Require(field.Text==value && decoy.Text=="Unshared draft" && inputs.SequenceEqual(new[]{"A","B"}) &&
                    attended.IsChecked==false && approved==null,"Draft was not verified independently.");
                if (resume) {
                    Require(goal.ReviewSide=="A" && result.Review?.Steps.Count==1,"Expected a fresh review in A.");
                    var check=result.Review.Steps[0];
                    Require(check.Operation=="on" && check.Target.Name=="Attended" && check.Target.Role=="checkbox",
                        "Unexpected resumed input.");
                    approved="A";
                    targetId=check.Target.Id;
                    result=await goal.RunReviewedAsync(result.Review,false,Verify,_=>{},token);
                }
                var expected=new List<string>();
                if (!web) expected.Add("tab 1");
                expected.Add("fill "+value);
                if (resume) expected.Add("attended");
                Require(result.Review==null && approved==null && events.SequenceEqual(expected) &&
                    handler.Calls==(resume?3:planCalls) && field.Text==value && attended.IsChecked==resume &&
                    (web || tabs.SelectedIndex==1),"Unexpected final window events or calls.");
                Console.WriteLine("PASS paired {0}, {1} model {2} and {3} targeted inputs in {4} ms",
                    web?"browser to window":resume?"window review and return":"window to window",
                    handler.Calls,handler.Calls==1?"call":"calls",inputs.Count,watch.ElapsedMilliseconds);
                if (web && !handler.live) {
                    handler.Goal=ReturnTrip;
                    handler.Calls=0;
                    var back=new PairedGoal(ReturnTrip,goal.Scene);
                    var proposal=await back.RunAsync(model,Verify,_=>{},token);
                    var step=proposal.Review?.Steps.Single();
                    Require(back.ReviewSide=="A" && step?.Operation=="fill" && step.Target.Name=="Return route" &&
                        step.Text=="Morning shift" && inputs.Count==2,"Expected a reviewed browser draft.");
                    approved="A";
                    targetId=step.Target.Id;
                    var receipt=await back.RunReviewedAsync(proposal.Review,false,Verify,_=>{},token);
                    Require(receipt.Review==null && approved==null && inputs.SequenceEqual(new[]{"A","B","A"}) &&
                        events.SequenceEqual(expected) && handler.Calls==1 &&
                        back.Scene.A.View.Scene.Any(n=>n.Role=="heading" && n.Name=="Received once"),
                        "Browser did not confirm one exact transfer from Windows. "+receipt.Message);
                    Console.WriteLine("PASS reviewed window to browser transfer confirmed by the page");
                }
            } finally {
                try { await Task.WhenAll(a?.CloseAsync()??Task.CompletedTask,b?.CloseAsync()??Task.CompletedTask); }
                finally { left?.Close();right?.Close(); }
            }
        }
    }

    static async Task Site(string observer,ArcaneServer model,Planner handler)
    {
        var probe=new TcpListener(IPAddress.Loopback,0);
        probe.Start();
        int port;
        try { port=((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
        using (var site=new HttpListener()) {
            string root="http://127.0.0.1:"+port+"/"+Guid.NewGuid().ToString("N")+"/";
            site.Prefixes.Add(root);
            site.Start();
            var requests=new List<string>();
            async Task Serve()
            {
                while (site.IsListening) {
                    HttpListenerContext context;
                    try { context=await site.GetContextAsync(); }
                    catch (HttpListenerException) when (!site.IsListening) { break; }
                    catch (ObjectDisposedException) { break; }
                    using (var response=context.Response) {
                        string url=context.Request.Url.AbsoluteUri;
                        requests.Add(url);
                        string html;
                        if (context.Request.HttpMethod!="GET") { response.StatusCode=405;continue; }
                        if (url==root+"index") html="<h1>Cargo index</h1><a href='board'>Dispatch board</a>";
                        else if (url==root+"board") {
                            html="<h1>Redwood Pier</h1>";
                            if (!handler.live) html+="<input aria-label='Return route'><h2></h2><script>"+
                                "let count=0;document.querySelector('input').oninput=e=>{"+
                                "document.querySelector('h2').textContent=++count===1&&e.target.value==='Morning shift'"+
                                "?'Received once':'Wrong input'}</script>";
                        }
                        else { response.StatusCode=404;continue; }
                        var data=Encoding.UTF8.GetBytes("<!doctype html><link rel=icon href='data:,'>"+html);
                        response.ContentType="text/html; charset=utf-8";
                        response.ContentLength64=data.Length;
                        await response.OutputStream.WriteAsync(data,0,data.Length);
                    }
                }
            }
            var serving=Serve();
            try { await Exercise(observer,model,handler,Web,root+"index"); }
            finally { site.Stop();await serving; }
            Require(requests.SequenceEqual(new[]{root+"index",root+"board"}),"Unexpected loopback requests.");
        }
    }
}
