using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

internal static partial class ControlGoalTests
{
    sealed class ChangingScreen : HttpMessageHandler
    {
        internal int Calls,AfterToggle;
        internal readonly List<int> Sent=new List<int>();
        internal string Mode;
        internal bool Browser;
        internal string First;
        internal string Second="none";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var answer=++Calls==1?First:Second;
            return Task.FromResult(ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(answer)));
        }

        internal Task<string> Wire(string line,CancellationToken cancel)
        {
            var request=Json.Map(Json.Read(line));
            var requestId=request["requestId"];
            Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
            string op=Json.Str(request,"op");
            if (op=="hello") return Reply(new {kind=Browser?"browser":"window",version=4,
                operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
            if (op=="scene") {
                var nodes=new List<object>();
                int sent=Sent.Count;
                if (Browser) {
                    if (Calls>0 && sent==0) nodes.Add(new {id=7,role="link",name=Mode=="duplicate"?"Library":"Help",follow=true});
                    nodes.Add(new {id=Mode=="replaced" && Calls>0?44:12,role="link",
                        name=sent==0?"Library":"Resources",follow=true});
                    nodes.Add(new {id=40,role="heading",name=sent==0?(Mode=="heading" && Calls>0?"Other":"Home"):
                        sent==1?"Library":"Resources"});
                    if (Mode=="warning" && Calls>0) nodes.Add(new {id=6,role="alert",name="Failed"});
                    return Reply(new {origin="https://example.org",document="doc"+(Mode=="literal fragment"?0:sent),revision=Calls,
                        scroll=new string[0],nodes});
                }
                if (Mode.StartsWith("form")) {
                    bool reset=Mode=="form reset" || Mode=="form reverted" && sent>1 ||
                        Mode=="form before" && sent==1 && ++AfterToggle>1;
                    nodes.Add(new {id=1,role="checkbox",name="Custom",@checked=sent>0 && !reset});
                    nodes.Add(new {id=sent>0?22:2,role="textbox",name=sent>0 && Mode=="form changed"?"Other":"Label"});
                    if (sent>0 && Mode=="form duplicate") nodes.Add(new {id=23,role="textbox",name="Label"});
                    if (sent>0 && Mode=="form error") nodes.Add(new {id=3,role="alert",name="Invalid choice"});
                } else if (Mode=="resume") {
                    nodes.Add(new {id=1,role="button",name="Play clip",disabled=sent>0,actionable=sent==0});
                    nodes.Add(new {id=2,role="button",name="Pause clip",disabled=sent==0,actionable=sent>0});
                    nodes.Add(new {id=3,role="button",name="Stop clip"});
                } else {
                    nodes.Add(new {id=1,role="radio",name="Manual",selected=sent>0,actionable=true});
                    nodes.Add(new {id=Mode=="changed" && sent>0?3:2,role="radio",name="Large",selected=sent>1,actionable=true});
                }
                return Reply(new {origin="",document="window",revision=sent,nodes});
            }
            foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(request,"permit")))
                    Check(gate.WaitOne(0) && !gate.WaitOne(0),"fresh permit for each input");
            Sent.Add((int)request["id"]);
            return Reply(new {status=op=="apply"?"verified":"dispatched"});
        }
    }

    static async Task RouteChecks()
    {
        var token=CancellationToken.None;
        foreach (var request in new[]{"Open One then click Buy","Visit One, then open One",
            "Go to One then visit Two unless busy","Open One then open Two; confirm"}) {
            Check(ControlGoal.LiteralLinks(request)==null,"reject nonliteral route");
        }
        foreach (string mode in new[]{"toolbar","literal","duplicate","heading","replaced","warning",
            "pair","changed","duplicate input","mixed","early finish","resume",
            "literal fragment","form","form before","form reverted","form duplicate","form error","form reset","form changed"}) {
            bool web=mode=="literal fragment" || new[]{"toolbar","literal","duplicate","heading","replaced","warning"}.Contains(mode);
            var handler=new ChangingScreen{Browser=web,Mode=mode,
                First=web?"1 arrive":mode.StartsWith("form")?"1 on\n2 fill Studio\nfinish":
                    mode=="duplicate input"?"1 activate\n1 finish":mode=="mixed"?"1 activate\n2 on":
                    mode=="early finish"?"1 finish\n2 activate":mode=="resume"?"1 activate":"1 activate\n2 finish",
                Second=mode=="resume"?"3 done":"none"};
            var session=new ObservationSession(web?"browser":"window",handler.Wire,()=>Task.CompletedTask);
            using (var model=new ArcaneServer("http://127.0.0.1",handler,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var task=mode.StartsWith("literal")?"Open Library, then go to Resources.":web?"Find the library.":
                        mode.StartsWith("form")?"Enable custom and set Label to Studio":mode=="resume"?"Resume the clip":
                        "Use manual mode and large size.";
                    var goal=new ControlGoal(task,session,await session.SceneAsync(token));
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    async Task<GoalResult> Approve()
                    {
                        Check(result.Review!=null && goal.CanResume,"missing review "+mode);
                        return await goal.RunReviewedAsync(result.Review,()=>{},_=>{},token);
                    }
                    if (mode=="literal") Check(result.Evidence=="Resources" && handler.Calls==0 &&
                        handler.Sent.SequenceEqual(new[]{12,12}),"ordered exact links on distinct documents");
                    else if (mode=="literal fragment") Check(result.Evidence==null && handler.Calls==1 &&
                        handler.Sent.SequenceEqual(new[]{12}),"same-document change retires literal route");
                    else if (mode=="toolbar") Check(result.Evidence=="Library" && handler.Calls==1 &&
                        handler.Sent.SequenceEqual(new[]{12}),"rebind one shifted link");
                    else if (web || mode=="duplicate input" || mode=="mixed" || mode=="early finish")
                        Check(result.Review==null && result.Evidence==null && handler.Sent.Count==0,"reject "+mode);
                    else if (mode.StartsWith("form")) {
                        Check(result.Review?.Steps.Count==2,"initial form plan");
                        result=await Approve();
                        Check(handler.Sent.SequenceEqual(new[]{1}) && handler.Calls==1,"old plan retired "+mode);
                        if (mode=="form" || mode=="form before" || mode=="form reverted") {
                            Check(result.Review?.Steps.Single().Target.Id==22 && result.Review.Final,"new field review");
                            result=await Approve();
                            Check(result.Evidence==(mode=="form"?"Label":null) && handler.Calls==1 &&
                                handler.Sent.SequenceEqual(mode=="form before"?new[]{1}:new[]{1,22}),
                                "pending edit only with durable checkbox "+mode);
                        } else Check(result.Review==null && result.Evidence==null,"no fresh review "+mode);
                    } else {
                        Check(result.Review?.Steps.Single().Target.Id==1 && handler.Sent.Count==0,"first review "+mode);
                        result=await Approve();
                        Check(handler.Sent.SequenceEqual(new[]{1}),"first activation only "+mode);
                        if (mode=="pair") {
                            Check(result.Review?.Steps.Single().Target.Id==2 && result.Review.Final,"separate review");
                            result=await Approve();
                            Check(result.Evidence=="Large" && handler.Calls==1 &&
                                handler.Sent.SequenceEqual(new[]{1,2}),"two reviews one call");
                        } else if (mode=="resume") Check(result.Evidence=="Play clip" && handler.Calls==2,"verified resume");
                        else Check(result.Review==null && result.Evidence==null && handler.Calls==2,"retire replaced second click");
                    }
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS toolbar changes, literal links, separate clicks, playback resume and form redraws");
    }
}
