using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        internal string Second="2 done",LastRequest;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            LastRequest=await request.Content.ReadAsStringAsync();
            return ControlNavigatorModel.Reply(ControlNavigatorModel.Answer(++Calls==1?First:Second));
        }
    }

    static async Task NativeStateChecks()
    {
        foreach (string mode in new[]{"check","choice","duplicate","busy","new preview","retained","revert","replaced",
            "late alert","wrong layer","multi","all","old check","transport","rollback","status bar","play click",
            "play intermediate","offline","loading clears","no receipt","two sentences","early finish","preserve","expand goal"}) {
            int sent=0,reads=0,after=0;
            bool play=mode=="transport" || mode=="rollback" || mode.StartsWith("play ");
            bool button=mode=="status bar" || mode=="no receipt";
            bool choice=mode=="choice";
            bool local=mode=="check" || mode=="offline" || mode=="no receipt" || mode=="play click" || choice;
            bool skip=mode=="duplicate" || mode=="busy" || mode=="new preview" || mode=="old check" || mode=="loading clears";
            var elapsed=new Stopwatch();
            string label=play?"Play preview":choice?"North":"Show details";
            var handler=new Planner {First=mode=="old check"?"1 done":mode=="play intermediate"?"1 activate":
                play || button?"1 finish":mode=="early finish"?"1 on\nfinish":"1 on",
                Second=button || mode=="play intermediate" || mode=="expand goal"?"none":"1 done"};
            Task<string> Exchange(string line,CancellationToken cancel)
            {
                var request=Json.Map(Json.Read(line));
                var requestId=request["requestId"];
                Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
                string op=Json.Str(request,"op");
                if (op=="hello") return Reply(new {kind="window",version=4,
                    operations=new[]{"scene","read","apply","activate","suggest","scroll","follow"}});
                if (op=="scene") {
                    reads++;
                    if (sent>0) after++;
                    var nodes=new List<object>();
                    if (play) {
                        bool active=sent>0;
                        nodes.Add(new {id=1,role="button",name=label,disabled=active,actionable=!active});
                        nodes.Add(new {id=2,role="button",name="Pause preview"});
                        nodes.Add(new {id=3,role="button",name="Stop preview",disabled=!active,actionable=active});
                        if (mode=="rollback" && elapsed.ElapsedMilliseconds>=550)
                            nodes.Add(new {id=4,role="alert",name="Playback failed"});
                    } else if (choice) {
                        nodes.Add(new {id=1,role="listitem",name=label,selected=sent>0,actionable=sent==0});
                        if (sent>0) nodes.Add(new {id=2,role="heading",name=label});
                    } else if (button) {
                        nodes.Add(new {id=1,role="button",name="Save settings"});
                        nodes.Add(new {id=2,role="statusbar",name=sent==0?"Ready":"Hidden result message"});
                    } else {
                        bool value=mode=="old check" || sent>0 && !(mode=="revert" && after>1);
                        nodes.Add(new {id=(mode=="replaced" && after>1 || mode=="new preview" && reads>1)?5:1,
                            role="checkbox",name=label,@checked=value});
                        if (mode=="duplicate") nodes.Add(new {id=2,role="checkbox",name=label,@checked=false});
                        if (mode=="late alert" && after>1) nodes.Add(new {id=2,role="alert",name="Update failed"});
                        if (mode=="busy" || mode=="loading clears" && reads==1) nodes.Add(new {id=2,role="status",name="Loading"});
                        if (mode=="offline") nodes.Add(new {id=2,role="status",name="Working offline"});
                    }
                    return Reply(new {origin="",document="doc",revision=mode=="expand goal"?sent:reads,nodes,
                        layer=mode=="wrong layer" && after>1?"dialog":"window"});
                }
                bool edit=!choice && !play && !button;
                Check(!skip && op==(edit?"apply":"activate") && sent==0 && Equals(request["id"],1),"one approved input "+mode);
                foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"}) {
                    using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(request,"permit")))
                        Check(gate.WaitOne(0) && !gate.WaitOne(0),"one use "+mode);
                }
                sent++;
                elapsed.Start();
                return Reply(new {status=edit?"verified":"dispatched"});
            }
            var token=CancellationToken.None;
            var session=new ObservationSession("window",Exchange,()=>Task.CompletedTask,windowLayers:true);
            using (var model=new ArcaneServer("http://127.0.0.1",handler,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    string request=choice?"Choose North":mode=="play click"?"Click Play preview":mode=="no receipt"?"Click Save settings":
                        mode=="two sentences" || mode=="early finish"?"Reveal the details. Open Reports":
                        mode=="preserve"?"Reveal the details. Leave the selection alone.":
                        mode=="all"?"Enable all options":play?"Start playback of the preview":
                        mode=="status bar"?"Save settings":mode=="multi"?"Show the details then save":
                        local || skip && mode!="old check"?"Turn on Show details":"Reveal the details";
                    var goal=new ControlGoal(request,session,scene);
                    var result=await goal.RunAsync(model,()=>{},_=>{},token);
                    Check(sent==0 && result.Evidence==null,"no implicit input or proof "+mode);
                    if (skip) {
                        Check(result.Review==null && handler.Calls==(mode=="old check"?1:0),"reject "+mode);
                        continue;
                    }
                    Check(result.Review!=null && handler.Calls==(local?0:1),"review before action "+mode);
                    result=await goal.RunReviewedAsync(result.Review,()=>{},_=>{},token);
                    if (mode=="expand goal") {
                        Check(result.Recovery?.Options.Count==0 && sent==1,"cannot pick an already verified option");
                        handler.Second="1 done";
                        result=await goal.RecoverAsync(result.Recovery,null,"Then save changes",()=>{},_=>{},token);
                        Check(result.Evidence==null && handler.Calls==3,"old checkbox receipt cannot finish a new request");
                    }
                    bool success=local && mode!="no receipt" || mode=="retained" || mode=="preserve" || mode=="transport";
                    Check(sent==1 && result.Review==null && (result.Evidence!=null)==success,"state "+mode);
                    if (local) Check(handler.Calls==0,"local command used model");
                    if (mode=="status bar") Check(handler.Calls==2 && !handler.LastRequest.Contains("Hidden result"),
                        "keep status bar local");
                    if (mode=="play intermediate") Check(handler.Calls==2 && handler.LastRequest.Contains("Play disabled and Stop enabled"),
                        "intermediate click does not complete the task");
                    if (mode=="transport") {
                        var change=goal.LastClick;
                        Check(handler.Calls==1 && change.CheckMs>=800 &&
                            change.Supports(change.Proof,result.Scene,request),"stable playback transition");
                        ObservedControl Row(int id,string name,bool disabled=false,string role="button") =>
                            new ObservedControl(Json.Map(Json.Read(Json.Write(new {id,name,role,disabled,actionable=!disabled}))),true,true);
                        void Reject(params ObservedControl[] rows) =>
                            Check(!change.Supports(change.Proof,rows,request),"unverified playback");
                        var a=result.Scene[0]; var b=result.Scene[1]; var c=result.Scene[2];
                        Reject(a,b,Row(3,c.Name,true));
                        Reject(a,b,Row(9,c.Name));
                        Reject(a,b,Row(3,"Stop recording"));
                        Reject(a,b,c,Row(9,c.Name));
                        Reject(a,Row(2,b.Name,true),c);
                        Reject(a,b,c,Row(9,"Buffering",false,"status"));
                        Reject(a,b,c,Row(9,"Failed to play",false,"text"));
                        Reject(a,b,c,Row(9,"Unexpected",false,"alert"));
                    }
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS reviewed local state, bound checkbox receipts and stable native playback controls");
    }

    internal static async Task Run()
    {
        await NativeStateChecks();
        foreach (string mode in new[]{"stable","delayed","intermediate","stale","unchanged","rebound","negated","flash",
            "conflict","private","alert","origin","redirect","unknown","paused","selected","different","undo","before click",
            "wrong undo","menu","menu redirect","menu unknown","zero","partial","unrelated","wrong total","wrong cart",
            "disabled","late failure","native delay","slow busy","text only","page counter","all updated",
            "smaller batch","generic save","verified edit","failed edit"}) {
            int sent=0,reads=0;
            var elapsed=new Stopwatch();
            bool native=mode=="native delay";
            bool edit=mode=="verified edit" || mode=="failed edit";
            string button=mode=="zero" || mode=="all updated" || mode=="smaller batch" ? "Update records" :
                mode=="generic save" ? "Save" : mode=="partial" ? "Send invitations" :
                mode=="wrong total" ? "Estimate tax" : mode=="wrong cart" ? "Calculate price" :
                mode=="text only" || mode=="page counter" ? "Next" : "Save profile";
            bool menu=mode.StartsWith("menu");
            bool select=mode=="selected" || mode=="different";
            ControlGoal goal=null;
            Task<string> Exchange(string line,CancellationToken cancel) {
                var msg=Json.Map(Json.Read(line));
                var requestId=msg["requestId"];
                Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
                string op=Json.Str(msg,"op");
                if (op=="hello") return Reply(new {kind=native?"window":"browser",version=4,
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
                    if (edit) {
                        nodes.Add(new {id=5,role="checkbox",name="Captions",@checked=sent>0});
                        if (sent>0 && mode=="failed edit") nodes.Add(new {id=6,role="status",name="Update failed"});
                        return Reply(new {origin,document,revision=sent,scroll=new string[0],nodes});
                    }
                    bool waiting=clicked && mode=="disabled" && elapsed.ElapsedMilliseconds<400;
                    if (mode=="before click") nodes.Add(new {id=5,role="checkbox",name="Public",@checked=sent>0});
                    if (select) nodes.Add(new {id=clicked && mode=="different"?4:1,role="radio",name="Public",
                        selected=clicked,actionable=true});
                    else nodes.Add(new {id=1,role="button",name=mode=="undo"?(clicked?"Undo bookmark":"Add bookmark"):
                        mode=="wrong undo"?(clicked?"Undo Oaks inspection":"Mark Pines inspected"):button,disabled=waiting});
                    if (mode=="text only" || mode=="page counter") {
                        nodes.Add(new {id=2,role=mode=="text only"?"text":"heading",
                            name=mode=="text only"? (clicked?"Private paragraph two":"Private paragraph one"):
                            (clicked?"Page 2 of 5":"Page 1 of 5")});
                        return Reply(new {origin,document,revision=sent,scroll=new string[0],nodes});
                    }
                    if (mode=="stale" || mode=="rebound" || mode=="before click" && sent>0 ||
                        clicked && !select && !mode.Contains("undo") && mode!="unchanged" && !waiting &&
                        !(native && elapsed.ElapsedMilliseconds<500)) {
                        string name=mode=="negated"?"Profile was not saved":mode=="private"?"API key saved":
                            mode=="zero"?"0 records updated":mode=="partial"?"2 of 10 invitations sent":
                            mode=="all updated" || mode=="smaller batch"?"3 of 3 records updated":
                            mode=="unrelated" || mode=="generic save"?"Another user profile saved":
                            mode=="wrong total"?"Order total: $50.00":mode=="wrong cart"?"Cart total $24.00":
                            mode=="slow busy" && elapsed.ElapsedMilliseconds<1500?"Saving…":
                            mode=="late failure" && elapsed.ElapsedMilliseconds>=600?"Save failed":
                            mode=="flash" && reads>1?"Failed to save":mode=="delayed" && reads<3?"Saving…":
                            mode=="rebound" && clicked?" PROFILE   saved ":"Profile saved";
                        nodes.Add(new {id=mode=="rebound" && clicked ? 7:2,role=mode=="alert"?"alert":"status",name});
                    }
                    if (clicked && (mode=="stale" || mode=="before click")) nodes.Add(new {id=8,role="heading",name="Another section"});
                    if (clicked && mode=="conflict") nodes.Add(new {id=9,role="status",name="Check your connection"});
                    if (native) return Reply(new {origin="",document,revision=reads,nodes});
                    return Reply(new {origin,document,revision=sent,scroll=new string[0],nodes});
                }
                string expected=menu?(sent==0?"follow":"scroll"):(edit || mode=="before click") && sent==0?"apply":"activate";
                Check(op==expected && sent<(mode=="before click" || menu?2:1),"extra input "+mode);
                sent++;
                elapsed.Restart();
                if (mode=="unknown" || mode=="menu unknown" && sent==2) return Reply(new {status="unknown"});
                foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"}) {
                    if (op=="apply" && prefix.Contains("Prepare")) continue;
                    using (var gate=EventWaitHandle.OpenExisting(prefix+Json.Str(msg,"permit")))
                        Check(gate.WaitOne(0) && !gate.WaitOne(0),"grant "+mode);
                }
                if (mode=="paused") goal.Pause();
                return Reply(new {status=op=="apply"?"verified":"dispatched"});
            }
            var session=new ObservationSession(native?"window":"browser",Exchange,()=>Task.CompletedTask);
            var token=CancellationToken.None;
            var handler=new Planner {First=edit?"1 on\nfinish":menu?"1 arrive":mode=="intermediate"?"1 activate":
                mode=="before click"?"1 on\n2 finish":"1 finish"};
            if (mode=="text only" || mode=="page counter") {handler.First="1 activate";handler.Second="1 finish";}
            using (var model=new ArcaneServer("http://127.0.0.1",handler,true){Model="fixture"}) {
                try {
                    await session.StartGuideAsync(token);
                    var scene=await session.SceneAsync(token);
                    string request=edit?"Turn on Captions":menu?"Open Reference":select?"Select Public":mode=="undo"?"Add bookmark":
                        button=="Next"?"Click Next twice":mode=="all updated"?"Update all 3 records":
                        mode=="smaller batch"?"Update all 7 selected records":mode=="generic save"?"Save my profile":button;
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
                    if (edit) {
                        Check(sent==1 && handler.Calls==1 && result.Review==null &&
                            (mode=="verified edit" ? result.Confirmation=="values" && result.Evidence=="Captions" :
                             result.Evidence==null && result.Confirmation==null),"verified settings only "+mode);
                        continue;
                    }
                    if (button=="Next") {
                        Check(result.Review!=null && sent==1 && result.Evidence==null && handler.Calls==2 &&
                            !handler.LastRequest.Contains("Private paragraph"),"progress without disclosure or replay "+mode);
                        continue;
                    }
                    bool confirmed=mode=="stable" || mode=="delayed" || mode=="intermediate" || mode=="selected" ||
                        mode=="undo" || mode=="menu" || mode=="disabled" || native || mode=="slow busy" ||
                        mode=="all updated";
                    Check((result.Evidence!=null)==confirmed && result.Review==null,"evidence "+mode+" "+result.Message);
                    Check(sent==(menu || mode=="before click"?2:1),"input count "+mode);
                    if (confirmed) Check(handler.Calls==(mode=="intermediate" || mode=="all updated"?2:1),"model trips "+mode);
                    if (mode=="flash" || mode=="unchanged" || mode=="negated" || mode=="conflict" ||
                        mode=="zero" || mode=="partial" || mode=="late failure")
                        Check(handler.Calls==1,"no retry "+mode);
                } finally { await session.CloseAsync(); }
            }
        }
        Console.WriteLine("PASS reviewed effects, stable evidence, stale and reverted results, selection, no replay and menu scroll");
    }
}
