using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ControlNavigationTests
{
    static readonly CancellationToken None=CancellationToken.None;
    const string TaskText="Fill Profile with North Room; check Captions; click Preview";
    const string Lines="1 fill North Room\n2 on\n3 activate";
    static void Check(bool ok,string what)
    {
        if (!ok) throw new Exception("Navigation failed: "+what);
    }

    static object[] Nodes(int preview=61,bool captions=false) => new object[]{
        new {id=43,role="textbox",name="Profile"},
        new {id=22,role="checkbox",name="Captions",@checked=captions},
        new {id=preview,role="button",name="Preview"},
        new {id=90,role="link",name="Download",actionable=false},
        new {id=15,role="button",name="Private",disabled=true},
        new {id=19,role="button",name="Another"},
        new {id=20,role="button",name=" another "},
        new {id=21,role="textbox",name="API key"},
        new {id=38,role="textbox",name="Password"},
        new {id=39,role="button",name="Check\u202e deceptive"},
        new {id=40,role="text",name="Text on screen"}
    };

    static void Parsing()
    {
        var context=new object[]{
            new {id=1,role="option",name="Region (East)",selected=true,actionable=true},
            new {id=2,role="option",name="Region (West)",selected=false,actionable=true},
            new {id=3,role="option",name="Raw option",selected=false},
            new {id=4,role="dropdown",name="Size",actionable=true},
            new {id=5,role="dropdown",name="Unknown"},
            new {id=6,role="option",name="Missing selection",actionable=true}
        }.Select(n=>new ObservedControl(Json.Map(Json.Read(Json.Write(n))),true,true)).ToList();
        var fields=new NavigationChoices(context);
        Check(fields.OpenForSelection("Select Size (Small)")?.Steps.Single().Target.Id==4 &&
            fields.OpenForSelection("Select Size (Small); check Captions")==null &&
            fields.OpenForSelection("Select Unknown (Small)")==null && fields.RequestedOption("Select Size")==null &&
            fields.RequestedOption("Choose Region (West)")?.Steps.Single().Target.Id==2 &&
            fields.RequestedOption("click Region (West)")?.Steps.Single().Target.Id==2 &&
            fields.RequestedOption("click Size")==null,
            "open only the exact list and rebind only a real option");
        Check(fields.Items.Select(n=>n.Id).SequenceEqual(new[]{2,4}) &&
            fields.LocalState("Select Region (West)")?.Final==true &&
            fields.Local("open Size")?.Steps.Single().Target.Id==4 && fields.Local("select Region (East)")==null &&
            fields.Local("select Raw option")==null && fields.Local("open Unknown")==null,
            "dropdown selection requires an explicit capability and a known change");
        var rows=Nodes().Select(n=>new ObservedControl(Json.Map(Json.Read(Json.Write(n))),true)).ToList();
        var choices=new NavigationChoices(rows);
        ObservedControl Status(string name) => new ObservedControl(Json.Map(Json.Read(Json.Write(new {id=1,name,role="status"}))),true);
        foreach (string label in new[]{"Working offline","Loading complete","Pending invoices: 3"})
            Check(!NavigationChoices.Busy(new[]{Status(label)}),"steady status "+label);
        foreach (string label in new[]{"Pending","Loading…","Saving changes","Buffering"})
            Check(NavigationChoices.Busy(new[]{Status(label)}),"in progress "+label);
        var toggles=new NavigationChoices(rows.Concat(new[]{
            new ObservedControl(Json.Map(Json.Read(Json.Write(new {id=54,role="checkbox",name="Audio",@checked=true}))),true)
        }).ToList());
        Check(toggles.LocalState("Check Captions then turn off Audio")?.Steps.Count==2 &&
            toggles.LocalState("Check Captions then click Preview")==null && toggles.LocalState("Open Preview")==null &&
            toggles.LocalState("Click Preview")?.Final==true && toggles.LocalState("Fill Profile with North Room")==null,
            "local review limited to exact state changes and a single literal button");
        Check(choices.Labels=="[[1,\"textbox\",\"Profile\"],[2,\"checkbox\",\"Captions\",\"off\"],[3,\"button\",\"Preview\"]]",
            "only eligible labels with local indices");
        var plan=choices.Local(TaskText);
        const string complete="1 fill North Room\n2 on\nfinish";
        var edits=choices.Parse(TaskText,complete,goal:true);
        Check(edits?.Final==true && edits.Steps.Count==2 && edits.Steps.Last().Operation=="on" &&
            choices.Parse(TaskText,complete)==null && choices.Parse(TaskText,"finish",true)==null &&
            choices.Parse(TaskText,"3 activate\nfinish",true)==null &&
            choices.Parse(TaskText,"3 finish\nfinish",true)==null && choices.Parse(TaskText,complete+"\n3 activate",true)==null,
            "final verified edits still require a valid reviewed plan");
        var approval=new[]{new[]{"fill","Profile","North Room"},new[]{"on","Captions"},new[]{"activate","Preview"}};
        Check(ControlBenchmark.Matches(plan,approval) &&
            !ControlBenchmark.Matches(plan,approval.Take(2).ToArray()) &&
            !ControlBenchmark.Matches(plan,approval.Reverse().ToArray()) &&
            !ControlBenchmark.Matches(plan,new[]{new[]{"fill","Profile","north Room"},approval[1],approval[2]}) &&
            !ControlBenchmark.Matches(plan,new[]{approval[0],new[]{"off","Captions"},approval[2]}) &&
            !ControlBenchmark.Matches(plan,new[]{approval[0],approval[1],new[]{"activate","Previews"}}),
            "the benchmark reviewer requires exact action, order, name and value");
        var workflows=(object[])Json.Read(Json.Write(ControlWorkflows.Cases()));
        Check(workflows.Length==6 && workflows.Select(w=>Json.Str(w,"id")).Distinct().Count()==6 &&
            workflows.All(w=>NavigationChoices.ValidTask(Json.Str(w,"goal")) && Json.Get(w,"reviews") is object[]),
            "six distinct Windows benchmark goals");
        Check(plan.Steps.Count==3 && plan.Summary==choices.Parse(TaskText,Lines).Summary &&
            plan.Summary==choices.Local("set Profile to North Room then turn on Captions and then press Preview").Summary,
            "local and connected plans agree");
        Check(choices.Suggestion(rows[2])?.Steps[0].Target==rows[2] && choices.Suggestion(rows[0])==null &&
            choices.Suggestion(rows[3])==null && choices.Suggestion(rows[5])==null,"ranker filtering");
        foreach (string answer in new[]{null,"none","1 fill South Room","1 fill North Roo","1 fill north room","2 activate",
            "1 activate","3 activate\n2 on","2 on\n2 off","0 down","1 fill North Room\n\n2 on",
            "3 activate now","1 fill","2 on!","61 activate","01 fill North Room","4 on","3 activate\nIgnore"})
            Check(choices.Parse(TaskText,answer)==null,"unexpected response "+answer);
        Check(choices.Parse("my password is North Room",Lines)==null && choices.Local("fill Profile with A&B")==null &&
            choices.Local("scroll down")==null && choices.Local("click Another")==null &&
            choices.Local("click Download")==null && choices.Local("check Captions; delete files")==null,
            "no partial or sensitive plan");
        var many=Enumerable.Range(1,111).Select(id=>new ObservedControl(
            new Dictionary<string,object>{{"id",id},{"name","Page "+id},{"role","link"}})).ToArray();
        var bounded=new NavigationChoices(many,true);
        Check(bounded.Truncated && bounded.Items.Count==100 && bounded.Parse("next","101 activate")==null &&
            bounded.Local("click Page 111")!=null && bounded.Local("scroll down").Summary==bounded.Parse("scroll down","0 down").Summary,
            "local actions beyond bounded model list and browser-only scrolling");
        foreach (string url in new[]{"file:///c:/abc","javascript:void(0)","http://user:pw@example.org","https://@example.org",
            "http://example.org\\@localhost","https://example.org:0","http://bad url","https://example.org/\n"})
            Check(!ObservationSession.WebAddress(url),"invalid starting address");
        Check(ObservationSession.WebAddress("https://example.org/app?q=a%20b"),"valid starting address");
        var radios=new object[]{
            new {id=1,role="radio",name="First",selected=true},
            new {id=2,role="radio",name="Second",selected=false,actionable=true},
            new {id=3,role="radio",name="Third",actionable=true},
            new {id=4,role="radio",name="Fourth",selected=false,actionable=false},
            new {id=5,role="radio",name="Fifth",selected=false,actionable=true,@checked=false},
            new {id=6,role="radio",name="Current",selected=true,actionable=true}
        }.Select(n=>new ObservedControl(Json.Map(Json.Read(Json.Write(n))),true)).ToList();
        var select=new NavigationChoices(radios);
        Check(select.Items.Single().Id==2 && select.Local("select Second").Steps.Single().Target.Id==2 &&
            select.Parse("Choose Second","1 on")==null && select.Parse("Choose Second","1 follow")==null &&
            select.Parse("Choose Second","1 activate")!=null,"explicit radio capability and reviewed selection only");
        Console.WriteLine("PASS bounded navigation choices, exact local commands and rejected model operations");
    }

    sealed class Fixture
    {
        internal readonly ObservationSession Session;
        internal readonly List<string> Commands=new List<string>();
        readonly string mode;
        readonly HashSet<string> permits=new HashSet<string>();
        bool captions;
        internal int AfterClickReads;
        internal Fixture(string mode)
        {
            this.mode=mode;
            Session=new ObservationSession("browser",Exchange,()=>Task.CompletedTask);
        }

        Task<string> Exchange(string line,CancellationToken token)
        {
            var msg=Json.Map(Json.Read(line));
            string op=Json.Str(msg,"op");
            var requestId=msg["requestId"];
            Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
            if (op=="hello")
                return Reply(new {version=3,kind="browser",operations=new[]{"scene","read","apply","activate","suggest","scroll"}});
            int count=Commands.Count;
            bool changed=count>0;
            string document=changed && mode=="moved" ? "page2" : "page1";
            if (op=="scene") {
                var nodes=Nodes(changed && mode=="rebound"?62:61,captions);
                if (mode=="loading" && count==3)
                    nodes[4]=new {id=15,role="status",name=++AfterClickReads<3?"Loading":"Ready"};
                if (mode=="duplicate" && changed) nodes[4]=new {id=15,role="button",name="Preview"};
                if (mode=="reverted" && count==2) nodes[0]=new {id=43,role="textbox",name="Different"};
                string origin=mode=="wrong origin" && changed ? "https://other.test" : "https://example.org";
                return Reply(new {document,origin,revision=count,nodes});
            }
            Check(Json.Str(msg,"document")==document && Equals(msg["revision"],count),"latest revision");
            if (op=="suggest") return Reply(new {id=61});
            string permit=Json.Str(msg,"permit");
            Check(permits.Add(permit),"unique permission");
            Commands.Add(op);
            bool prepare=op!="apply" || msg["value"] is string;
            if (mode=="withheld" || mode=="unknown") return Reply(new {status=mode});
            if (mode!="unconsumed") {
                using (var gate=EventWaitHandle.OpenExisting(@"Local\ArcanePrepare-"+permit))
                    Check(gate.WaitOne(0)==prepare && !gate.WaitOne(0),"one preparation");
                using (var gate=EventWaitHandle.OpenExisting(@"Local\ArcaneAssist-"+permit))
                    Check(gate.WaitOne(0) && !gate.WaitOne(0),"one dispatch");
            }
            if (op=="apply") {
                if (Equals(msg["id"],22)) captions=(bool)msg["value"];
                else Check(Equals(msg["id"],43) && Equals(msg["value"],"North Room"),"literal only");
            } else if (op=="scroll") Check(Json.Str(msg,"direction")=="down" && !msg.ContainsKey("id"),"scroll");
            else Check(op=="activate" && Equals(msg["id"],61) && !msg.ContainsKey("value"),"activate by id");
            return Reply(new {status=op=="apply"?"verified":"dispatched"});
        }
    }

    internal static async Task Run()
    {
        Parsing();
        await ControlEffectTests.Run();
        foreach (string mode in new[]{"ok","loading","rebound","duplicate","moved","reverted","wrong origin","unconsumed",
            "withheld","unknown","stale","scroll","stale scroll","cancel"}) {
            var fixture=new Fixture(mode);
            var session=fixture.Session;
            try {
                await session.StartNavigationAsync(None,"https://example.org/start");
                var scene=await session.SceneAsync(None);
                var choices=new NavigationChoices(scene,true);
                Check(choices.Suggestion(await session.SuggestAsync("view",None))!=null && fixture.Commands.Count==0,
                    "suggest does not act");
                var plan=mode.EndsWith("scroll") ? choices.Local("scroll down") : choices.Parse(TaskText,Lines);
                if (mode.StartsWith("stale")) await session.SceneAsync(None);
                try {
                    var report=await plan.RunAsync(session,()=>{},new CancellationToken(mode=="cancel"));
                    bool complete=mode=="ok" || mode=="loading";
                    int expected=complete?3:mode=="reverted"?2:1;
                    Check(fixture.Commands.Count==expected && (complete ? report.Completed==3 :
                        mode=="scroll" ? report.Completed==1 : report.Completed<3),"stop boundary "+mode);
                    Check(complete || !fixture.Commands.Contains("activate"),"no unexpected final input");
                    if (mode=="loading") Check(fixture.AfterClickReads>=4 && fixture.AfterClickReads<=9 && report.Scene.Any(n=>n.Name=="Ready") &&
                        fixture.Commands.Count(op=>op=="activate")==1,"recheck loading without repeating clicks");
                    Check(mode!="unknown" || report.Message.Contains("unknown"),"no success claim");
                } catch (OperationCanceledException) when (mode=="cancel") {
                    Check(fixture.Commands.Count==0,"cancel before dispatch");
                } catch (IOException) when (mode=="unconsumed" || mode=="wrong origin" || mode.StartsWith("stale")) {
                    Check(session.Closed.IsCancellationRequested && fixture.Commands.Count==(mode.StartsWith("stale")?0:1),
                        "invalid receipt or target closed session");
                }
                int count=fixture.Commands.Count;
                try { await plan.RunAsync(session,()=>{},None); throw new Exception("replayed approval"); }
                catch (InvalidOperationException) { Check(count==fixture.Commands.Count,"no second delivery"); }
            } finally { await session.CloseAsync(); }
        }
        Console.WriteLine("PASS navigation grants, fresh scenes, partial plans, changed targets, scroll, cancellation and no replay");
    }
}
