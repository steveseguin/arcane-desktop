using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// No browser, user profile, network or model required.
internal static class ControlGoalTests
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
        internal int Screen;
        internal string Origin="https://example.org";
        internal ControlGoal Active;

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
            switch (Mode) {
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
                string heading=Screen==0?"Home":Screen==1?"Library":"Reports "+Screen;
                if (Mode=="arrive old") heading="Library";
                if (Origin!="https://example.org") heading="Outside scope";
                string link=Mode.StartsWith("arrive") && Mode!="arrive mismatch" && Screen==0 ? "Library" : "Directory "+Screen;
                if (Mode=="inline route" && Screen==1) link="Reports";
                string document=Mode=="stale" || Mode=="arrive same" ? "same" : "page"+Screen;
                return Reply(new {origin=Origin,scroll=new string[0],document,revision=Screen,nodes=new object[]{
                    new {id=91,role="link",name=link,follow=true},
                    new {id=32,role="button",name="Preview"},
                    new {id=21,role="heading",name=heading},
                    new {id=18,role="status",name="Password hint"},
                    new {id=41,role="text",name="Private card notes"},
                    new {id=57,role="link",name="Disabled",disabled=true},
                    new {id=58,role="heading",name=Mode=="arrive duplicate" && Screen>0?"Library":"Other heading"}
                }});
            }
            Inputs.Add(op);
            Check((op=="follow" && Equals(request["id"],91)) || (Mode=="review" && op=="activate" &&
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

    internal static async Task Run()
    {
        foreach (string mode in new[]{"continued","review","pause","redirect","redirect while planning","stale","unknown",
            "withheld","stuck","cycle","limit","wrong role","unsupported","invented","injected","preview changed","wait",
            "invented route","mixed route","corrected route","review hint","bad scroll","arrive","arrive mismatch",
            "arrive button","arrive mixed","arrive duplicate","arrive old","arrive same","arrive redirect","arrive unknown",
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
                    if (mode=="review") {
                        Check(result.Review!=null && goal.CanResume && fixture.Inputs.Count==0,"approval required");
                        var approved=result.Review;
                        result=await goal.RunReviewedAsync(approved,()=>{},_=>{},token);
                        Check(fixture.Inputs.SequenceEqual(new[]{"activate"}) && result.Evidence=="Library","review and resume");
                        try {
                            await goal.RunReviewedAsync(approved,()=>{},_=>{},token);
                            throw new Exception("replayed review");
                        } catch (InvalidOperationException) { Check(fixture.Inputs.Count==1,"no repeated review"); }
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
