using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ControlDraftTests
{
    static readonly CancellationToken None=CancellationToken.None;
    static readonly object Label=new {id=1,role="heading",name="Studio West-2"};
    static readonly object Field=new {id=1,role="textbox",name="Workspace name"};

    static void Check(bool ok,string message)
    {
        if (!ok) throw new Exception("Control draft: "+message);
    }

    static void Targets()
    {
        ObservedControl Node(int id,string name,string role="textbox",bool disabled=false) =>
            new ObservedControl(new Dictionary<string,object>{{"id",id},{"name",name},{"role",role},{"disabled",disabled}});
        var scene=Enumerable.Range(1,4096).Select(i=>Node(i,"Field "+i)).ToArray();
        scene[0]=Node(1,"FIELD  2","heading",true);
        scene[2]=Node(4,"Different label");
        scene[4]=Node(5,"Password");
        scene[5]=Node(6,"  Field\t7  ");
        scene[7]=Node(8,"Field 8",disabled:true);
        scene[8]=Node(9,"Field 9","button");
        scene[9]=Node(10,"Field 11");
        Check(ControlRequest.DraftTargets(scene).SequenceEqual(scene.Skip(11)),
            "4096 rows preserve order and reject repeated IDs, duplicate normalized labels and ineligible fields");
        Check(!ControlRequest.DraftTargets(new[]{scene[11],null}).Any(),"invalid scene");
    }

    // Separate in-memory peers deliberately use overlapping IDs.
    sealed class Peer
    {
        internal readonly ObservationSession Session;
        internal object[] Nodes;
        internal int Revision=1,Scenes,Writes;
        internal string Outcome="verified",Value;
        internal Action Reading,Applying;

        internal Peer(string kind,bool assisted)
        {
            Session=new ObservationSession(kind,(line,token)=>{
                var body=Json.Read(line);
                int requestId=(int)Json.Get(body,"requestId");
                Task<string> Reply(object result) => Task.FromResult(Json.Write(new {requestId,result}));
                switch (Json.Str(body,"op")) {
                    case "hello":
                        return Reply(new {kind,version=assisted ? 2 : 1,
                            operations=assisted ? new[]{"scene","read","apply"} : new[]{"scene","read"}});
                    case "scene":
                        Scenes++;
                        Reading?.Invoke();
                        return Reply(new {document=kind,revision=Revision,nodes=Nodes});
                    case "read": return Reply(Nodes[0]);
                    case "apply":
                        Writes++;
                        Value=Json.Str(body,"value");
                        Check(Equals(Json.Get(body,"id"),1) && Json.Str(body,"document")=="window","destination binding");
                        if (Outcome=="verified") {
                            foreach (string prefix in new[]{@"Local\ArcanePrepare-",@"Local\ArcaneAssist-"})
                                using (var grant=EventWaitHandle.OpenExisting(prefix+Json.Str(body,"permit")))
                                    Check(grant.WaitOne(0),"missing approval");
                        }
                        Applying?.Invoke();
                        return Reply(new {status=Outcome});
                    default: throw new InvalidOperationException();
                }
            },()=>Task.CompletedTask);
        }

        internal async Task<ObservedControl> Publish(params object[] nodes)
        {
            Nodes=nodes;
            return (await Session.SceneAsync(None))[0];
        }
    }

    static async Task Review()
    {
        var web=new Peer("browser",false);
        var app=new Peer("window",true);
        await web.Session.StartAsync(None);
        await app.Session.StartAssistedAsync(None);
        var target=await app.Publish(Field);
        ControlDraft Bind(ObservedControl source) => ControlDraft.Review(web.Session,source,app.Session,target);
        foreach (string role in new[]{"text","heading","status"}) {
            var source=await web.Publish(new {id=1,role,name="Studio West-2"});
            var draft=Bind(source);
            Check(draft?.Source==source && draft.Target==target && draft.Text==source.Name,"exact preview");
        }
        foreach (var text in new[]{"","123456","Password","API key","Click Save","Turn it on","Studio and send",
            "Name\nNow","A\u200bB","Alpha--Beta",new string('x',101)})
            Check(Bind(await web.Publish(new {id=1,role="heading",name=text}))==null,"unsafe source");
        foreach (var node in new object[]{new {id=1,role="button",name="Studio"},
            new {id=1,role="text",name="Studio",disabled=true},new {id=1,role="status",name="Studio",selected=false}})
            Check(Bind(await web.Publish(node))==null,"unsupported source");
        Check(Bind(await web.Publish(Label,new {id=2,role="text",name="STUDIO  WEST-2"}))==null,"duplicate source");
        var valid=await web.Publish(Label);
        Check(Bind(await web.Session.ReadAsync(1,None))==null,"individual reads cannot grant a scene binding");
        foreach (var node in new object[]{new {id=1,role="textbox",name="Password"},
            new {id=1,role="textbox",name="Name",disabled=true},new {id=1,role="checkbox",name="Name"}}) {
            target=await app.Publish(node);
            Check(Bind(valid)==null,"unsupported destination");
        }
        target=await app.Publish(Field,new {id=2,role="textbox",name="workspace name"});
        Check(Bind(valid)==null && web.Writes==0 && app.Writes==0,"duplicate destination and no preview writes");
        await web.Session.CloseAsync();
        await app.Session.CloseAsync();
    }

    static async Task Commit(string mode,string expected,bool submit=false)
    {
        var web=new Peer("browser",false);
        var app=new Peer("window",true);
        await web.Session.StartAsync(None);
        await app.Session.StartAssistedAsync(None);
        var source=await web.Publish(Label);
        var target=await app.Publish(Field);
        var draft=ControlDraft.Review(web.Session,source,app.Session,target,mode=="expired" ? TimeSpan.Zero : (TimeSpan?)null);
        using (var stop=new CancellationTokenSource()) {
            switch (mode) {
                case "source": web.Nodes=new object[]{new {id=1,role="heading",name="Studio East"}}; break;
                case "replacement": app.Nodes=new object[]{new {id=2,role="textbox",name="Workspace name"}}; break;
                case "duplicate": app.Nodes=new object[]{Field,new {id=2,role="textbox",name="Workspace name"}}; break;
                case "disabled": app.Nodes=new object[]{new {id=1,role="textbox",name="Workspace name",disabled=true}}; break;
                case "revision": web.Revision++; break;
                case "refreshed": await web.Publish(Label); break;
                case "closed": await app.Session.CloseAsync(); break;
                case "cancel": web.Reading=stop.Cancel; break;
                case "late": app.Applying=stop.Cancel; break;
                default: app.Outcome=mode; break;
            }
            bool checkedWindow=false;
            var result=await draft.CommitAsync(stop.Token,()=>{
                if (mode=="title") throw new InvalidOperationException();
                if (mode=="stop") stop.Cancel();
                checkedWindow=app.Scenes==2 && web.Scenes==2 && app.Writes==0;
            });
            Check(result==expected && await draft.CommitAsync(None)=="withheld",mode+" receipt and replay");
            Check(web.Writes==0 && app.Writes==(submit ? 1 : 0) && (!submit || checkedWindow && app.Value==source.Name),
                mode+" dispatch count and exact reviewed text");
        }
        await web.Session.CloseAsync();
        await app.Session.CloseAsync();
    }

    internal static async Task Run()
    {
        Targets();
        await Review();
        foreach (string mode in new[]{"source","replacement","duplicate","disabled","revision","refreshed",
            "closed","expired","cancel","stop","title"}) await Commit(mode,"withheld");
        foreach (string status in new[]{"verified","unchanged","withheld","unknown"}) await Commit(status,status,true);
        await Commit("late","unknown",true);
        await Commit("invalid","unknown",true);
        Console.WriteLine("PASS reviewed browser text drafts, stale targets, receipts and single-use approval");
    }
}
