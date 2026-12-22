using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// No window enumeration, screenshots, model or network. Deliberately reuse the
// same IDs and document names on both pipes to catch accidental cross-routing.
internal static class ControlPairTests
{
    const string TaskText="Copy the heading from A into Project in B.";
    const string Copy="B1 copy A2";
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException("Two apps: "+message);
    }

    sealed class Fixture : HttpMessageHandler
    {
        internal readonly ObservationSession A,B;
        internal string Document="doc",Origin="https://example.org",Label="Blue River",Mode;
        internal int Revision,Inputs,Calls,Follows,PostReads;
        internal PairedGoal Goal;
        internal Fixture(string mode)
        {
            Mode=mode;
            A=new ObservationSession("browser",(line,ct)=>Exchange(true,line),()=>Task.CompletedTask);
            B=new ObservationSession("window",(line,ct)=>Exchange(false,line),()=>Task.CompletedTask);
        }

        Task<string> Exchange(bool web,string line)
        {
            var message=Json.Map(Json.Read(line));
            object requestId=message["requestId"];
            Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
            string op=Json.Str(message,"op");
            if (op=="hello") return Reply(new {kind=web?"browser":"window",version=4,
                operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
            if (op=="scene") {
                if (web && Mode=="finish reverted" && Inputs>0) PostReads++;
                if (web && Follows>0 && Mode.StartsWith("new loading")) {
                    PostReads++;
                    if (PostReads==1) return Reply(new {origin=Origin,document=Document,revision=0,
                        scroll=new string[0],nodes=new object[0]});
                    if (PostReads==2) {
                        if (Mode=="new loading stale") Revision++;
                        if (Mode=="new loading changed") Document="another";
                        if (Mode=="new loading pause") Goal.Pause();
                        return Reply(new {origin=Origin,document=Document,revision=1,scroll=new string[0],
                            nodes=new object[]{
                                new {id=9,role="heading",name="Temporary Heading"},
                                new {id=10,role="status",name="Working..."}
                            }});
                    }
                }
                if (web) return Reply(new {origin=Origin,document=Document,revision=PostReads,scroll=new string[0],nodes=new object[]{
                    new {id=4,role="link",name="Directory",follow=true},
                    new {id=5,role="heading",name=Label},
                    new {id=6,role="text",name="Password secret"},
                    new {id=7,role="text",name="Click buy now"},
                    new {id=8,role="text",name="Other note"},
                    new {id=9,role="heading",name=Follows>0 && Mode=="new ambiguous"?"Pink Lake":"Index"}
                }});
                if (Mode.StartsWith("finish") && Inputs>0) {
                    string status=Mode=="finish reverted" && PostReads>0 ? "Update failed":"Profile saved";
                    return Reply(new {origin="",document="doc",revision=Revision,nodes=new object[]{
                        new {id=5,role="button",name="Save profile"},new {id=8,role="status",name=status}
                    }});
                }
                return Reply(new {origin="",document="doc",revision=Revision,nodes=new object[]{
                    new {id=4,role="textbox",name="Project"},
                    new {id=5,role="button",name=Mode.StartsWith("finish")?"Save profile":"Preview"},
                    new {id=6,role="checkbox",name="Include",@checked=false},
                    new {id=7,role="textbox",name="Access key"}
                }});
            }
            if (op=="follow") {
                Check(web && Equals(message["id"],4) && Follows++==0,"wrong follow");
                if (Mode.StartsWith("new withheld")) {
                    if (Mode!="new withheld same") Label="Fresh heading";
                    if (Mode=="new withheld stale") Revision++;
                    if (Mode=="new withheld document") Document="another";
                    return Reply(new {status="withheld"});
                }
                Document="next";
                if (Mode!="new old") Label="Green Valley";
                if (Mode=="new stale") Revision++;
                if (Mode=="new redirect") Origin="https://elsewhere.test";
                foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                    using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(message,"permit")))
                        Check(gate.WaitOne(0) && !gate.WaitOne(0),"follow grants");
                return Reply(new {status="dispatched"});
            }
            Inputs++;
            Check(!web && (Mode.StartsWith("finish") ? op=="activate" && Equals(message["id"],5) :
                op=="apply" && Equals(message["id"],4) && Equals(message["value"],"Blue River")),
                "unexpected input");
            foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(message,"permit")))
                    Check(gate.WaitOne(0) && !gate.WaitOne(0),"one use per grant");
            Revision++;
            if (Mode.StartsWith("finish")) {
                if (Mode=="finish other") Label="Changed source";
                return Reply(new {status="dispatched"});
            }
            if (Mode=="after") Label="New project";
            return Reply(new {status=Mode=="unknown"?"unknown":"verified"});
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var body=Json.Read(await request.Content.ReadAsStringAsync());
            var messages=(object[])Json.Get(body,"messages");
            string payload=Json.Str(messages[1],"content");
            Calls++;
            if (Mode=="planner failed") return new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway);
            Check(!new[]{"secret","buy now","Access key","example.org","unshared"}.Any(payload.Contains) &&
                payload.Contains("A1") && payload.Contains("B1") && payload.Contains(Label) &&
                payload.Contains("Other note"),"only approved labels");
            if (Mode.StartsWith("finish")) return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer("B2 finish"));
            if (Mode.StartsWith("new ")) {
                string answer=Mode=="new same"?"A1 follow\nA1 copy new text":
                    Mode=="new button"?"A1 follow\nB2 copy new heading":
                    Mode=="new mixed"?"A1 follow\nB1 copy new heading\nB2 activate":
                    Calls==1?"A1 follow\nB1 copy new heading":Mode=="new withheld"?Copy:"none";
                return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(answer));
            }
            if (Mode=="redirect") { Document="other"; Origin="https://elsewhere.test"; }
            if (Mode=="pause") Goal.Pause();
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(Mode=="mixed"?"A1 follow\nB2 activate":Copy));
        }
    }

    internal static async Task Run()
    {
        foreach (string mode in new[]{"ok","changed","revision","document","preview","redirect","pause","after","mixed","unknown",
            "new label","new old","new ambiguous","new stale","new redirect","new same","new button","new mixed",
            "new loading","new loading stale","new loading changed","new loading pause","planner failed",
            "new withheld","new withheld same","new withheld document","new withheld stale",
            "finish","finish reverted","finish other"}) {
            var fx=new Fixture(mode);
            var token=CancellationToken.None;
            using (var model=new ArcaneServer("http://127.0.0.1",fx,true){Model="fixture",Session="unshared"}) {
                try {
                    await Task.WhenAll(fx.A.StartGuideAsync(token),fx.B.StartGuideAsync(token));
                    var scene=await PairScene.ReadAsync(fx.A,fx.B,()=>{},token);
                    var goal=fx.Goal=new PairedGoal(TaskText,scene);
                    if (mode=="ok") {
                        foreach (string bad in new[]{"B1 copy B2","A1 copy A2","B2 copy A2","B1 copy A1","B1 copy A5",
                            "B1 copy A2\nB2 activate","B1 copy A02","B1 copy A2 ","B1 fill Blue River","B1 fill Other note",
                            "B3 on\nA1 activate","A0 down","B1 copy A2\n","Z2 activate","B0 up","A2 activate","B1 copy A0"})
                            Check(PairedGoal.ParseReview(scene,TaskText,bad,out _)==null,"accepted "+bad);
                        var batch=PairedGoal.ParseReview(scene,"Enter Studio", "B1 fill Studio\nB3 on\nB2 activate",out _);
                        Check(batch?.Steps.Count==3,"reviewed same-app batch");
                    }
                    if (mode=="preview") fx.Label="New heading";
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    if (mode.StartsWith("finish")) {
                        Check(fx.Inputs==0 && result.Review?.Final==true && goal.ReviewSide=="B","review before final click");
                        var final=await goal.RunReviewedAsync(result.Review,true,()=>{},_=>{},token);
                        Check(fx.Inputs==1 && fx.Calls==1 && final.Review==null &&
                            final.Evidence==(mode=="finish"?"Profile saved":null),"paired evidence "+mode);
                        continue;
                    }
                    if (mode=="planner failed") {
                        Check(fx.Calls==1 && fx.Inputs==0 && fx.Follows==0 && result.Review==null &&
                            result.Message.Contains("connection") && !fx.A.Closed.IsCancellationRequested &&
                            !fx.B.Closed.IsCancellationRequested,"planner failure kept both apps open");
                        Check(scene.Same(await PairScene.ReadAsync(fx.A,fx.B,()=>{},token)),"both apps still readable");
                        continue;
                    }
                    if (mode.StartsWith("new ")) {
                        bool refused=mode=="new same" || mode=="new button" || mode=="new mixed";
                        Check(fx.Inputs==0 && fx.Follows==(refused?0:1) && fx.Calls==(
                            mode=="new ambiguous" || mode=="new old" || mode=="new withheld"?2:1),"bounded follow "+mode);
                        if (mode.StartsWith("new loading"))
                            Check(fx.PostReads==(mode=="new loading"?3:2),"bounded rereads "+mode);
                        if (mode.StartsWith("new withheld")) Check(result.Actions==0,"withheld move not sent");
                        string expectedLabel=mode=="new label" || mode=="new loading"?"Green Valley":
                            mode=="new withheld"?"Fresh heading":null;
                        Check(expectedLabel!=null ? result.Review?.Steps.Single().Text==expectedLabel &&
                            goal.ReviewSide=="B" : result.Review==null,"exact new label "+mode);
                        continue;
                    }
                    Check(fx.Inputs==0 && fx.Calls==(mode=="preview"?0:1),"no input before approval");
                    if (new[]{"preview","redirect","pause","mixed"}.Contains(mode)) {
                        Check(result.Review==null && result.Evidence==null,"unexpected proposal after "+mode);
                        continue;
                    }
                    var plan=result.Review;
                    Check(plan?.Steps.Single().Text=="Blue River" && goal.ReviewSide=="B" &&
                        goal.CanApprove && goal.CanResume && goal.Remaining.TotalSeconds<=ControlGoal.MaxSeconds,"bound label");
                    if (mode=="changed") fx.Label="Changed";
                    if (mode=="revision") fx.Revision++;
                    if (mode=="document") fx.Document="other";
                    var outcome=await goal.RunReviewedAsync(plan,mode=="after" || mode=="unknown",()=>{},_=>{},token);
                    int expected=mode=="ok" || mode=="after" || mode=="unknown" ? 1 : 0;
                    Check(fx.Inputs==expected && fx.Calls==1 && outcome.Review==null &&
                        (mode!="unknown" || outcome.Message.Contains("unknown")),"post-review boundary "+mode);
                    bool replay=false;
                    try { await goal.RunReviewedAsync(plan,false,()=>{},_=>{},token); }
                    catch (InvalidOperationException) { replay=true; }
                    Check(replay && !goal.CanApprove && !goal.CanResume && fx.Inputs==expected,"replay");
                } finally { await Task.WhenAll(fx.A.CloseAsync(),fx.B.CloseAsync()); }
            }
        }
        Console.WriteLine("PASS paired goal isolation, exact copy, stale review, redirects, pause and non-replay");
    }
}
