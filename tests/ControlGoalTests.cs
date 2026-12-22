using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// No browser, user profile, network or model required.
internal static partial class ControlGoalTests
{
    const string Goal="Go to Library, select Reports, and open Preview.";
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException("Goal: "+message);
    }

    sealed class Fixture : HttpMessageHandler
    {
        internal readonly ObservationSession Session;
        internal readonly List<string> Inputs=new List<string>();
        internal readonly List<string> Payloads=new List<string>();
        internal readonly string Mode;
        internal int Screen,PostReads,ExtraRevision;
        internal string Hidden="Private card notes";
        internal int? Suggestion=32;
        internal bool StatusOnly,Wizard;
        internal readonly Queue<string> Answers=new Queue<string>();
        internal string Origin="https://example.org";
        internal ControlGoal Active;
        internal bool Delayed => Mode.StartsWith("arrive loading");

        internal Fixture(string mode)
        {
            Mode=mode;
            Session=new ObservationSession("browser",Wire,()=>Task.CompletedTask);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var body=await request.Content.ReadAsStringAsync();
            var messages=(object[])Json.Get(Json.Read(body),"messages");
            string payload=Json.Str(messages[1],"content");
            Payloads.Add(payload);
            string reply="1 follow";
            if (Delayed) return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(Payloads.Count==1?"1 arrive":"none"));
            switch (Mode) {
                case "help": reply=Answers.Count==0?"none":Answers.Dequeue(); break;
                case "pause": Active.Pause(); break;
                case "injected": reply="1 follow\n2 activate"; break;
                case "invented route": reply="1 follow\nnext Invented"; break;
                case "mixed route": reply="1 follow\nnext Invented\n2 activate"; break;
                case "corrected route":
                    reply=Payloads.Count==1 ? "1 follow\nnext Reports\nnext Unlisted" :
                        Payloads.Count==2 ? "1 follow" : "3 done";
                    break;
                case "review hint": reply=Payloads.Count==1?"1 follow\nnext Preview":"2 activate"; break;
                case "inline route": reply=Payloads.Count==1?"1 follow next Reports next Preview":"2 activate"; break;
                case "inline invalid": reply="1 follow next NotInTask"; break;
                case "inline mixed": reply="1 follow next Reports\n2 activate"; break;
                case "inline overflow": reply="1 follow next Library next Reports next Preview next Preview"; break;
                case "bad scroll": reply=Payloads.Count==1?"0 down":"3 done"; break;
                case "wrong role": reply="2 follow"; break;
                case "arrive button": reply="2 arrive"; break;
                case "arrive mixed": reply="1 arrive\nnext Reports"; break;
                case "cycle": reply=Payloads.Count==3 ? "1 arrive" : "1 follow"; break;
                case "arrive": case "arrive mismatch": case "arrive duplicate": case "arrive old":
                case "arrive redirect": case "arrive unknown": case "arrive same":
                    reply=Payloads.Count==1 ? "1 arrive" : "none";
                    break;
                case "unsupported": reply="4 follow"; break;
                case "invented": reply="2 done"; break;
                case "stale": if (Payloads.Count==1) Screen=1; else reply="3 done"; break;
                case "redirect while planning": Origin="https://elsewhere.test"; Screen++; break;
                case "review": reply=Payloads.Count==1?"2 activate":"3 done"; break;
                case "wait": reply="wait"; break;
                case "continued": if (Screen==2) reply="3 done"; break;
            }
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(reply));
        }

        Task<string> Wire(string line,CancellationToken token)
        {
            var request=Json.Map(Json.Read(line));
            string op=Json.Str(request,"op");
            var requestId=request["requestId"];
            Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
            if (op=="hello") return Reply(new {kind="browser",version=4,
                operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
            if (op=="scene") {
                if (Delayed && Screen>0) {
                    PostReads++;
                    if (PostReads==1) return Reply(new {origin=Origin,scroll=new string[0],
                        document="page1",revision=0,nodes=new object[0]});
                    if (PostReads==2 || Mode=="arrive loading stuck") {
                        if (Mode=="arrive loading pause") Active.Pause();
                        if (Mode=="arrive loading redirect") Origin="https://elsewhere.test";
                        bool replaced=Mode=="arrive loading changed" || Mode=="arrive loading redirect";
                        return Reply(new {origin=Origin,scroll=new string[0],document=replaced?"another":"page1",
                            revision=1,nodes=new object[]{
                                new {id=22,role="heading",name="Library"},
                                new {id=23,role="status",name="Loading…"}
                            }});
                    }
                }
                string heading=Screen==0 || StatusOnly?"Home":Screen==1?"Library":"Reports "+Screen;
                if (Mode=="arrive old") heading="Library";
                if (Origin!="https://example.org") heading="Outside scope";
                string link=Mode.StartsWith("arrive") && Mode!="arrive mismatch" && Screen==0 ? "Library" : "Directory "+Screen;
                if (Mode=="inline route" && Screen==1) link="Reports";
                if (StatusOnly || Wizard) link="Contents";
                string document=Mode=="stale" || Mode=="arrive same" || Mode=="help" && Origin=="https://example.org" ? "same" : "page"+Screen;
                return Reply(new {origin=Origin,scroll=new string[0],document,revision=Delayed?PostReads:Screen+ExtraRevision,nodes=new object[]{
                    new {id=91,role="link",name=link,follow=true},
                    new {id=32,role="button",name=Wizard?"Next":"Preview"},
                    new {id=21,role="heading",name=heading},
                    new {id=18,role="status",name=StatusOnly && Screen>0?"Preview available":"Password hint"},
                    new {id=41,role="text",name=Hidden},
                    new {id=57,role="link",name="Disabled",disabled=true},
                    new {id=58,role="heading",name=Mode=="arrive duplicate" && Screen>0?"Library":"Other heading"}
                }});
            }
            if (op=="suggest" && Mode=="help") {
                Check(!request.ContainsKey("permit") && Json.Str(request,"text")==Goal,"local suggestion");
                return Reply(new {id=Suggestion});
            }
            Inputs.Add(op);
            Check((op=="follow" && Equals(request["id"],91)) || ((Mode=="review" || Mode=="help") && op=="activate" &&
                Equals(request["id"],32)),"invalid dispatch");
            if (Mode=="unknown" || Mode=="arrive unknown") return Reply(new {status="unknown"});
            if (Mode=="withheld") return Reply(new {status="withheld"});
            foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"}) {
                using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(request,"permit")))
                    Check(gate.WaitOne(0) && !gate.WaitOne(0),"one use per grant");
            }
            if (Mode!="stuck") Screen=Mode=="cycle" ? 1-Screen : Screen+1;
            if (Mode=="redirect" || Mode=="arrive redirect") Origin="https://elsewhere.test";
            return Reply(new {status="dispatched"});
        }
    }

    static async Task DelayedMenu()
    {
        int reads=0,inputs=0;
        Task<string> Exchange(string line,CancellationToken cancel)
        {
            var request=Json.Map(Json.Read(line));
            var requestId=request["requestId"];
            Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
            string op=Json.Str(request,"op");
            if (op=="hello") return Reply(new {kind="window",version=4,
                operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
            if (op=="scene") {
                // The first read after Invoke still sees the old window. The
                // next sees the menu frame before its children are ready.
                if (++reads<=2) return Reply(new {origin="",document="doc",revision=0,layer="window",
                    nodes=new[]{new {id=1,role="button",name="Details"}}});
                return Reply(new {origin="",document="doc",revision=reads-2,layer="menu",
                    nodes=reads==3?new object[0]:new object[]{new {id=2,role="menuitem",name="Properties"}}});
            }
            Check(op=="activate" && Equals(request["id"],1) && ++inputs==1,"unexpected menu input");
            foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(request,"permit")))
                    Check(gate.WaitOne(0) && !gate.WaitOne(0),"menu activation grants");
            return Reply(new {status="dispatched"});
        }
        var session=new ObservationSession("window",Exchange,()=>Task.CompletedTask,windowLayers:true);
        try {
            var token=CancellationToken.None;
            await session.StartGuideAsync(token);
            var choices=new NavigationChoices(await session.SceneAsync(token));
            var report=await choices.Local("click Details").RunAsync(session,()=>{},token);
            Check(inputs==1 && reads==4 && report.Completed==1 && session.Layer=="menu" &&
                report.Scene.Single().Name=="Properties","read the newly opened menu without repeating activation");
        } finally { await session.CloseAsync(); }
    }

    sealed class MenuPlanner : HttpMessageHandler
    {
        internal int Calls;
        internal string First;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(++Calls==1?First:"none")));
    }

    static async Task WindowLayers()
    {
        foreach (var malformed in new[]{"open File", "click File; fill Name with Paper", "click Tools; press ",
            "select Tools then click Password","open A; open B; open C; open D; open E; open F; open G"})
            Check(LocalClicks.Parse(malformed)==null,"invalid click sequence");
        const string route="Open \"Tools\", then choose “Preferences”, then click Done";
        Check(LocalClicks.Parse(route).SequenceEqual(new[]{"click Tools","click Preferences","click Done"}),"literal route");
        foreach (var mode in new[]{"ok","follow","arrive","button","duplicate","mismatch","unrequested","invalid","same revision","missing"}) {
            int sent=0;
            Task<string> Exchange(string line,CancellationToken cancel) {
                var request=Json.Map(Json.Read(line));
                var requestId=request["requestId"];
                Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
                string op=Json.Str(request,"op");
                if (op=="hello") return Reply(new {kind="window",version=4,
                    operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
                if (op=="scene") {
                    var nodes=new List<object>{new {id=sent+1,role=sent==2 || mode=="button"?"button":"menuitem",
                        name=sent==0?"Tools":sent==1?"Preferences":"Done"}};
                    if (mode=="button") return Reply(new {origin="",document="doc",revision=sent,nodes});
                    if (mode=="duplicate" && sent==1) nodes.Add(new {id=7,role="button",name="Preferences"});
                    string layer=mode=="invalid"?"foreign":new[]{"window","menu","dialog"}[sent];
                    if (mode=="missing") return Reply(new {origin="",document="doc",revision=0,nodes});
                    return Reply(new {origin="",document="doc",revision=mode=="same revision"?0:sent,layer,nodes});
                }
                Check(op=="activate" && Equals(request["id"],sent+1) && sent<2,"unexpected layered action");
                foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                    using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(request,"permit")))
                        Check(gate.WaitOne(0) && !gate.WaitOne(0),"layer grants");
                sent++;
                return Reply(new {status="dispatched"});
            }
            var session=new ObservationSession("window",Exchange,()=>Task.CompletedTask,windowLayers:mode!="unrequested" && mode!="button");
            var token=CancellationToken.None;
            var handler=new MenuPlanner {First=mode=="follow"?"1 follow\nnext Preferences":mode=="arrive" || mode=="button"?"1 arrive":"1 activate"};
            using (var model=new ArcaneServer("http://127.0.0.1",handler,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    Check(mode!="missing" && mode!="invalid" && mode!="unrequested","unapproved layer");
                    var goal=new ControlGoal(mode=="mismatch"?route.Replace("Tools","Projects"):route,session,scene);
                    var first=await goal.RunAsync(model,()=>{},_=>{},token);
                    Check(first.Review?.Steps.Single().Target.Name=="Tools" && sent==0,"menu needs review");
                    if (mode=="button") {
                        Check(first.Review.Steps.Single().Operation=="activate" && !first.Review.Final &&
                            first.Evidence==null && first.Actions==0,"a Windows button cannot be followed automatically");
                        continue;
                    }
                    var second=await goal.RunReviewedAsync(first.Review,()=>{},_=>{},token);
                    Check(mode!="same revision" && sent==1,"only the approved menu opened");
                    if (mode=="duplicate" || mode=="mismatch") {
                        Check(second.Review==null,"never infer a click from ambiguous labels or a different route");
                        continue;
                    }
                    Check(second.Review?.Steps.Single().Target.Name=="Preferences" && session.Layer=="menu","menu review");
                    var third=await goal.RunReviewedAsync(second.Review,()=>{},_=>{},token);
                    Check(third.Review?.Steps.Single().Target.Name=="Done" && session.Layer=="dialog" &&
                        sent==2 && handler.Calls==1,"new modal review without another call or click");
                } catch (System.IO.IOException) {
                    Check(session.Closed.IsCancellationRequested && (mode=="same revision"?sent==1:
                        (mode=="invalid" || mode=="unrequested" || mode=="missing") && sent==0),"unexpected layer failure");
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS opt-in menu and dialog boundaries, literal requests, separate reviews and fresh IDs");
    }

    internal static async Task Run()
    {
        await RouteChecks();
        await Recovery();
        await WindowLayers();
        await DelayedMenu();
        var fixtureView=new Fixture("arrive");
        ObservedControl Row(int id,string role,string name) => new ObservedControl(Json.Map(Json.Read(
            Json.Write(new {id,role,name,follow=role=="link"}))),true,true);
        var link=Row(1,"link","Editing");
        var heading=Row(2,"heading","3.1 Editing");
        var chapter=new GoalView(new[]{link,Row(3,"heading","3 Getting started")},fixtureView.Session);
        var section=new GoalView(new[]{heading},fixtureView.Session);
        Check(section.Arrival(chapter,link,true)==heading && section.Arrival(chapter,link,false)==null &&
            section.Arrival(new GoalView(new[]{link},fixtureView.Session),link,true)==null &&
            new GoalView(new[]{heading,Row(4,"heading","Editing")},fixtureView.Session).Arrival(chapter,link,true)==null,
            "numbered sections need a matching parent and a unique new destination");
        await fixtureView.Session.CloseAsync();
        foreach (string mode in new[]{"continued","review","pause","redirect","redirect while planning","stale","unknown",
            "withheld","stuck","cycle","limit","wrong role","unsupported","invented","injected","preview changed","wait",
            "invented route","mixed route","corrected route","review hint","bad scroll","arrive","arrive mismatch",
            "arrive button","arrive mixed","arrive duplicate","arrive old","arrive same","arrive redirect","arrive unknown",
            "arrive loading","arrive loading stuck","arrive loading pause","arrive loading changed","arrive loading redirect",
            "inline route","inline invalid","inline mixed","inline overflow"}) {
            var fixture=new Fixture(mode);
            using (var model=new ArcaneServer("http://127.0.0.1",fixture,true){Model="fixture",Session="old chat"}) {
                var session=fixture.Session;
                var token=CancellationToken.None;
                try {
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    var goal=fixture.Active=new ControlGoal(Goal,session,scene);
                    if (mode=="preview changed") fixture.Screen++;
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    if (new[]{"limit","unknown","withheld","stuck","pause","redirect","redirect while planning",
                        "arrive loading stuck","arrive unknown","arrive redirect","arrive loading changed",
                        "arrive loading redirect","preview changed","invented"}.Contains(mode))
                        Check(result.Recovery==null && !goal.CanHelp,"terminal stop cannot resume "+mode);
                    if (mode=="wrong role")
                        Check(result.Recovery?.Options.Single(o=>!o.Navigate).Target.Name=="Preview" && result.Review==null,
                            "mistaken follow offers a choice without proposing an input");
                    if (mode=="cycle")
                        Check(result.Recovery!=null && result.Recovery.Options.All(o=>!o.Navigate),"repeated move cannot be picked");
                    if (mode=="review") {
                        Check(result.Review!=null && goal.CanResume && fixture.Inputs.Count==0,"approval required");
                        var approved=result.Review;
                        result=await goal.RunReviewedAsync(approved,()=>{},_=>{},token);
                        Check(fixture.Inputs.SequenceEqual(new[]{"activate"}) && result.Evidence=="Library","review and resume");
                        try {
                            await goal.RunReviewedAsync(approved,()=>{},_=>{},token);
                            throw new Exception("replayed review");
                        } catch (InvalidOperationException) { Check(fixture.Inputs.Count==1,"no repeated review"); }
                    } else if (fixture.Delayed) {
                        int reads=mode=="arrive loading"?3:mode=="arrive loading stuck"?1+GoalView.MaxSettleReads:2;
                        Check(result.Calls==1 && result.Review==null && fixture.PostReads==reads &&
                            result.Evidence==(mode=="arrive loading"?"Library":null) &&
                            fixture.Inputs.SequenceEqual(new[]{"follow"}),"local settling "+mode);
                    } else if (mode.StartsWith("arrive")) {
                        // An identical pre-existing heading hides the ambiguous link.
                        bool rejected=mode=="arrive mixed" || mode=="arrive button" || mode=="arrive old";
                        bool terminal=mode=="arrive" || mode=="arrive unknown" || mode=="arrive redirect";
                        Check(result.Evidence==(mode=="arrive"?"Library":null) &&
                            result.Calls==(terminal || rejected?1:2) && result.Review==null &&
                            fixture.Inputs.Count==(rejected?0:1),"only new, matching destination evidence saves a call "+mode);
                    } else if (mode=="continued") {
                        Check(result.Actions==2 && result.Evidence=="Reports 2" && result.Calls==3 &&
                            fixture.Payloads[2].Contains("Directory 0") && fixture.Payloads[2].Contains("Directory 1"),
                            "goal and bounded history survive document changes");
                    } else if (mode=="stale") {
                        Check(result.Evidence=="Library" && result.Calls==2 && fixture.Inputs.Count==0,"discard stale move and replan");
                    } else if (mode=="corrected route") {
                        Check(result.Evidence=="Library" && result.Calls==3 && fixture.Inputs.SequenceEqual(new[]{"follow"}) &&
                            fixture.Payloads[1].Contains("No move made") && !fixture.Payloads[1].Contains("Unlisted"),
                            "discard the whole invalid route and ask once for a fresh move");
                    } else if (mode=="inline route") {
                        Check(result.Review?.Steps[0].Target.Name=="Preview" && result.Calls==2 &&
                            fixture.Inputs.SequenceEqual(new[]{"follow","follow"}),"inline stops still hold a button for review");
                    } else if (mode=="review hint") {
                        Check(result.Review?.Steps[0].Target.Name=="Preview" && result.Calls==2 &&
                            fixture.Inputs.SequenceEqual(new[]{"follow"}),"a route hint cannot click a button");
                    } else if (mode=="bad scroll") {
                        Check(result.Calls==2 && result.Evidence=="Home" && fixture.Inputs.Count==0,
                            "no input at an unavailable scroll edge");
                    } else {
                        int expected=mode=="limit"?ControlGoal.MaxMoves:mode=="cycle"?2:
                            new[]{"redirect","withheld","unknown","stuck"}.Contains(mode)?1:0;
                        Check(fixture.Inputs.Count==expected && result.Evidence==null && result.Review==null,"stop boundary "+mode);
                        if (mode.StartsWith("redirect") || mode=="pause") Check(result.Calls==1,"no additional call "+mode);
                        if (mode=="preview changed") Check(result.Calls==0,"preview changed before sharing");
                        if (mode=="wait") Check(result.Calls==3,"bounded wait");
                        if (mode=="invented route" || mode=="inline invalid") Check(result.Calls==2,"only one route correction");
                        if (mode=="inline mixed" || mode=="inline overflow") Check(result.Calls==1,"reject malformed inline route");
                        if (mode=="mixed route") Check(result.Calls==1,"mixed commands stop immediately");
                    }
                    Check(result.Calls==fixture.Payloads.Count && result.Calls<=ControlGoal.MaxCalls &&
                        fixture.Payloads.All(p=>Json.Str(Json.Read(p),"task")==Goal &&
                            !new[]{"old chat","Outside scope","Password hint","Private card notes","example.org","Disabled"}.Any(p.Contains)),
                        "scope and privacy "+mode);
                    Check(!session.Closed.IsCancellationRequested,"ordinary stop keeps browser available");
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS continuous goals, reviewed resume, new screens, stale decisions, origin boundaries, pause and no replay");
    }
}
