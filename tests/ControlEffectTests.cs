using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ArcaneDesktop;

internal static class ControlEffectTests
{
    static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    sealed class Planner : HttpMessageHandler
    {
        internal int Calls;
        internal string First;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(++Calls==1?First:"2 done")));
    }

    internal static async Task Run()
    {
        foreach (string mode in new[]{"stable","delayed","intermediate","stale","unchanged","rebound","negated","flash",
            "conflict","private","alert","origin","redirect","unknown","paused","selected","different","undo","before click",
            "wrong undo","menu","menu redirect","menu unknown"}) {
            int sent=0,reads=0;
            bool menu=mode.StartsWith("menu");
            bool select=mode=="selected" || mode=="different";
            ControlGoal goal=null;
            Task<string> Exchange(string line,CancellationToken cancel) {
                var msg=Json.Map(Json.Read(line));
                var requestId=msg["requestId"];
                Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
                string op=Json.Str(msg,"op");
                if (op=="hello") return Reply(new {kind="browser",version=4,
                    operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
                if (op=="scene") {
                    bool clicked=sent>(mode=="before click"?1:0);
                    if (clicked) reads++;
                    string origin=clicked && mode=="origin"?"https://outside.test":"https://example.org";
                    string document=!clicked?"first":mode=="redirect" && reads>1 || mode=="menu redirect" && sent==2 ?
                        "third":mode=="redirect" || mode=="origin" || menu?"second":"first";
                    if (menu) {
                        var rows=new List<object>{new {id=1,role="link",name="Reference",follow=true}};
                        if (sent>0) rows.Add(new {id=4,role="button",name="Toolbar"});
                        if (sent==2) rows.Add(new {id=2,role="heading",name="Reference"});
                        return Reply(new {origin,document,revision=sent,scroll=new[]{"down"},nodes=rows});
                    }
                    var nodes=new List<object>();
                    if (mode=="before click") nodes.Add(new {id=5,role="checkbox",name="Public",@checked=sent>0});
                    if (select) nodes.Add(new {id=clicked && mode=="different"?4:1,role="radio",name="Public",
                        selected=clicked,actionable=true});
                    else nodes.Add(new {id=1,role="button",name=mode=="undo"?(clicked?"Undo bookmark":"Add bookmark"):
                        mode=="wrong undo"?(clicked?"Undo Oaks inspection":"Mark Pines inspected"):"Save profile"});
                    if (mode=="stale" || mode=="rebound" || mode=="before click" && sent>0 ||
                        clicked && !select && !mode.Contains("undo") && mode!="unchanged") {
                        string name=mode=="negated"?"Profile was not saved":mode=="private"?"API key saved":
                            mode=="flash" && reads>1?"Failed to save":mode=="delayed" && reads<3?"Saving…":
                            mode=="rebound" && clicked?" PROFILE   saved ":"Profile saved";
                        nodes.Add(new {id=mode=="rebound" && clicked ? 7:2,role=mode=="alert"?"alert":"status",name});
                    }
                    if (clicked && (mode=="stale" || mode=="before click")) nodes.Add(new {id=8,role="heading",name="Another section"});
                    if (clicked && mode=="conflict") nodes.Add(new {id=9,role="status",name="Check your connection"});
                    return Reply(new {origin,document,revision=sent,scroll=new string[0],nodes});
                }
                string expected=menu?(sent==0?"follow":"scroll"):mode=="before click" && sent==0?"apply":"activate";
                Check(op==expected && sent<(mode=="before click" || menu?2:1),"extra input "+mode);
                sent++;
                if (mode=="unknown" || mode=="menu unknown" && sent==2) return Reply(new {status="unknown"});
                foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"}) {
                    if (op=="apply" && prefix.Contains("Prepare")) continue;
                    using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(msg,"permit")))
                        Check(gate.WaitOne(0) && !gate.WaitOne(0),"grant "+mode);
                }
                if (mode=="paused") goal.Pause();
                return Reply(new {status=op=="apply"?"verified":"dispatched"});
            }
            var session=new ObservationSession("browser",Exchange,()=>Task.CompletedTask);
            var token=CancellationToken.None;
            var handler=new Planner {First=menu?"1 arrive":mode=="intermediate"?"1 activate":
                mode=="before click"?"1 on\n2 finish":"1 finish"};
            using (var model=new ArcaneServer("http://127.0.0.1",handler,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    string request=menu?"Open Reference":select?"Select Public":mode=="undo"?"Add bookmark":"Save profile";
                    if (mode=="stable") {
                        var choices=new NavigationChoices(scene,true);
                        Check(choices.Parse(request,"1 finish")==null && choices.Parse(request,"1 finish now",true)==null &&
                            choices.Parse(request,"1 finish\n1 activate",true)==null,"finish syntax");
                    }
                    goal=new ControlGoal(request,session,scene);
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    if (!menu) {
                        Check(result.Review!=null && sent==0,"approval "+mode);
                        result=await goal.RunReviewedAsync(result.Review,()=>{},_=>{},token);
                    }
                    bool confirmed=mode=="stable" || mode=="delayed" || mode=="intermediate" || mode=="selected" ||
                        mode=="undo" || mode=="menu";
                    Check((result.Evidence!=null)==confirmed && result.Review==null,"evidence "+mode+" "+result.Message);
                    Check(sent==(menu || mode=="before click"?2:1),"input count "+mode);
                    if (confirmed) Check(handler.Calls==(mode=="intermediate"?2:1),"model trips "+mode);
                    if (mode=="flash" || mode=="unchanged" || mode=="negated" || mode=="conflict")
                        Check(handler.Calls==1,"no retry "+mode);
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS reviewed effects, stable evidence, stale and reverted results, selection, no replay and menu scroll");
    }
}
