using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ObservationSessionTests
{
    static readonly CancellationToken None=CancellationToken.None;
    static readonly object Box=new {id=7,role="checkbox",name="Remember",@checked=false};
    static string Reply(int requestId,object result) => Json.Write(new {requestId,result});
    static string Hello(string kind="browser") => Reply(1,new {version=1,kind,operations=new[]{"scene","read"}});
    static string Scene(int requestId=2,int revision=1,string document="a_1-b") =>
        Reply(requestId,new {document,revision,nodes=new[]{Box}});

    sealed class Pipe
    {
        internal readonly List<string> Requests=new List<string>();
        internal readonly ObservationSession Session;
        internal Func<Task<string>> Next;
        internal CancellationToken LastToken;
        internal int Closes;

        internal Pipe(string kind,params string[] lines)
        {
            Session=new ObservationSession(kind,(line,token)=>{
                int index=Requests.Count;
                Requests.Add(line);
                LastToken=token;
                return index<lines.Length ? Task.FromResult(lines[index]) : Next();
            },()=>{
                Interlocked.Increment(ref Closes);
                return Task.CompletedTask;
            });
        }
    }

    static void Check(bool condition,string message)
    {
        if (!condition) throw new Exception("Observation session: "+message);
    }

    static async Task Rejected(Task task,string message)
    {
        try { await task; }
        catch (IOException ex) {
            Check(!ex.ToString().Contains("private"),"raw child data in error");
            return;
        }
        throw new Exception("Expected rejection: "+message);
    }

    static async Task Cancelled(Task task)
    {
        Check(await Task.WhenAny(task,Task.Delay(2000))==task,"cancellation waited for the child");
        try { await task; }
        catch (OperationCanceledException) { return; }
        throw new Exception("Observation continued after cancellation.");
    }

    static async Task ReadOnly()
    {
        foreach (var kind in new[]{"browser","window"}) {
            var scene=Reply(2,new {document="a_1-b",revision=0,nodes=new[]{
                Box,new {id=8,name="",role="option",selected=false},
                new {id=9,name="Group",role="checkbox",@checked="mixed",disabled=true}
            }});
            var updated=Reply(3,new {id=7,role="checkbox",name="Remember",@checked=true,selected=true});
            var pipe=new Pipe(kind,Hello(kind),scene,updated,Scene(4,0),
                Reply(5,new {document="a_1-b",revision=1,nodes=new object[0]}));
            var session=pipe.Session;
            await session.StartAsync(None);
            var nodes=await session.SceneAsync(None);
            Check(nodes.Count==3 && nodes[0].Id==7 && nodes[0].Checked=="false" && !nodes[0].Disabled &&
                nodes[0].Selected==null && nodes[1].Checked==null && nodes[1].Selected==false &&
                nodes[2].Checked=="mixed" && nodes[2].Disabled,"typed scene states");
            var node=await session.ReadAsync(7,None);
            Check(node.Id==7 && node.Name=="Remember" && node.Role=="checkbox" && node.Checked=="true" &&
                node.Selected==true && nodes[0].Checked=="false","read state without changing the saved snapshot");
            await session.SceneAsync(None);
            Check((await session.SceneAsync(None)).Count==0,"empty scene");
            await Rejected(session.ReadAsync(7,None),"expired ID");
            Check(pipe.Requests.SequenceEqual(new[]{
                Json.Write(new {requestId=1,op="hello",version=1}),
                Json.Write(new {requestId=2,op="scene"}),
                Json.Write(new {requestId=3,op="read",document="a_1-b",id=7}),
                Json.Write(new {requestId=4,op="scene"}),
                Json.Write(new {requestId=5,op="scene"})
            }),"only negotiated observations, with sequential request IDs");
            await session.CloseAsync();
            Check(pipe.Closes==1,"close once");
        }
    }

    static async Task InvalidReplies()
    {
        var unstarted=new Pipe("browser");
        await Rejected(unstarted.Session.SceneAsync(None),"scene before hello");
        Check(unstarted.Requests.Count==0,"no request before hello");
        foreach (var line in new[]{
            null,"{private",Hello()+"\n",Hello("window"),
            Hello().Replace("\"version\":1","\"version\":\"1\""),
            Hello().Replace("\"requestId\":1","\"requestId\":true"),
            Hello().Replace("\"read\"","\"read\",\"click\""),
            Hello().Replace("\"read\"","\"scene\""),
            Json.Write(new {requestId=1,error="private"})
        }) {
            var pipe=new Pipe("browser",line);
            await Rejected(pipe.Session.StartAsync(None),"invalid handshake");
            await Cancelled(pipe.Session.SceneAsync(None));
            Check(pipe.Requests.Count==1 && pipe.Closes==1,"failed handshake retired child");
        }
        string Nodes(params object[] nodes) => Reply(2,new {document="doc",revision=1,nodes});
        foreach (var line in new[]{
            Scene(3),Scene(2,-1),Scene(document:""),Scene(document:"a/b"),Scene(document:new string('a',129)),
            Reply(2,new {document="doc",revision="1",nodes=new[]{Box}}),
            Reply(2,new {document="doc",revision=1,nodes=new[]{Box},extra="private"}),
            Reply(2,new {document="doc",revision=1,nodes=Box}),Nodes(Box,Box),
            Nodes(Enumerable.Range(1,4097).Select(id=>(object)new {id,role="button",name=""}).ToArray()),
            Nodes(new {id=true,role="button",name="A"}),Nodes(new {id=0,role="button",name="A"}),
            Nodes(new {id=1,role="button",name=new string('b',1025)}),Nodes(new {id=1,role="",name="A"}),
            Nodes(new {id=1,role="button",name="A",disabled=1}),Nodes(new {id=1,role="button",name="A",selected="true"}),
            Nodes(new {id=1,role="checkbox",name="A",@checked="false"}),
            Nodes(new {id=1,role="textbox",name="A",@protected=true}),Nodes(new {id=1,role="textbox",name="A",value="private"})
        }) {
            var pipe=new Pipe("browser",Hello(),line);
            await pipe.Session.StartAsync(None);
            await Rejected(pipe.Session.SceneAsync(None),"invalid scene");
            Check(pipe.Closes==1,"invalid scene retired child");
        }
        foreach (var line in new[]{Scene(3,0),Scene(3,2,"new-document")}) {
            var pipe=new Pipe("browser",Hello(),Scene(),line);
            await pipe.Session.StartAsync(None);
            await pipe.Session.SceneAsync(None);
            await Rejected(pipe.Session.SceneAsync(None),"stale or replaced document");
            await Cancelled(pipe.Session.ReadAsync(7,None));
            Check(pipe.Closes==1 && pipe.Requests.Count==3,"stale scene retired child and saved IDs");
        }
        foreach (var line in new[]{
            Reply(3,new {id=8,role="checkbox",name="Remember"}),Reply(3,new {id=7,role="button",name="Remember"}),
            Reply(3,new {id=7,role="checkbox",name="remember"}),Reply(3,new {id=7,role="checkbox",name="Remember",value="private"}),
            Json.Write(new {requestId=3,result=Box,error="private"})
        }) {
            var pipe=new Pipe("browser",Hello(),Scene(),line);
            await pipe.Session.StartAsync(None);
            await pipe.Session.SceneAsync(None);
            await Rejected(pipe.Session.ReadAsync(7,None),"invalid control identity or reply");
            Check(pipe.Closes==1,"invalid read retired child");
        }
        var failed=new Pipe("browser") {Next=()=>throw new IOException("private")};
        await Rejected(failed.Session.StartAsync(None),"transport failure");
        Check(failed.Closes==1,"transport failure retired child");
    }

    static async Task Interrupt(bool close)
    {
        var late=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pipe=new Pipe("window",Hello("window"),Scene()) {Next=()=>late.Task};
        var session=pipe.Session;
        await session.StartAsync(None);
        await session.SceneAsync(None);
        using (var stop=new CancellationTokenSource()) {
            var pending=session.ReadAsync(7,stop.Token);
            var queued=session.SceneAsync(None);
            Check(pipe.Requests.Count==3,"only one exchange in flight");
            if (close) await session.CloseAsync();
            else stop.Cancel();
            await Cancelled(pending);
            await Cancelled(queued);
            Check(pipe.LastToken.IsCancellationRequested,"signal cancellation to transport");
            late.SetResult(Reply(3,Box));
            await Cancelled(session.ReadAsync(7,None));
            await session.CloseAsync();
            Check(pipe.Closes==1 && pipe.Requests.Count==3,"no further exchanges after interrupt");
        }
    }

    static async Task Approvals()
    {
        var hello=Reply(1,new {version=2,kind="window",operations=new[]{"scene","read","apply"}});
        await Rejected(new Pipe("window",hello).Session.StartAsync(None),"implicit upgrade");
        await Rejected(new Pipe("window",Hello("window")).Session.StartAssistedAsync(None),"implicit downgrade");
        foreach (string state in new[]{"cancel","stale","invalid","unconsumed","consumed"}) {
            var wait=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pipe=new Pipe("window",hello,Scene()) {Next=()=>wait.Task};
            var session=pipe.Session;
            await session.StartAssistedAsync(None);
            var scene=await session.SceneAsync(None);
            var change=ControlRequest.Resolve("Turn it on",scene.Single(),scene);
            if (state=="stale") {
                wait.SetResult(Scene(3));
                await session.SceneAsync(None);
                await Rejected(session.ApplyAsync(change,None),"expired scene");
                Check(pipe.Requests.Count==3,"no stale write reached pipe");
                continue;
            }
            var pending=session.ApplyAsync(change,None);
            var command=Json.Map(Json.Read(pipe.Requests.Last()));
            Check(Json.Str(command,"op")=="apply" && Equals(Json.Get(command,"id"),7) &&
                  Equals(Json.Get(command,"value"),true),"exact reviewed effect");
            using (var approval=EventWaitHandle.OpenExisting(@"Local\ArcaneAssist-"+Json.Str(command,"permit"))) {
                using (var prepare=EventWaitHandle.OpenExisting(@"Local\ArcanePrepare-"+Json.Str(command,"permit"))) {
                    if (state=="consumed") Check(prepare.WaitOne(0) && !prepare.WaitOne(0),"one preflight");
                }
                if (state=="cancel") {
                    await session.CloseAsync();
                    Check(!approval.WaitOne(0),"approval revoked on Stop");
                    wait.TrySetResult(Reply(3,new {status="verified"}));
                    await Cancelled(pending);
                } else {
                    if (state=="consumed") Check(approval.WaitOne(0) && !approval.WaitOne(0),"single use");
                    wait.SetResult(Reply(3,new {status=state=="invalid" ? "ok" : "verified"}));
                    if (state=="consumed") {
                        Check(await pending=="verified","approved result");
                        await Rejected(session.ApplyAsync(change,None),"repeat");
                    } else await Rejected(pending,state);
                }
            }
            Check(pipe.Requests.Count==3 && pipe.Closes==1,"no replay after one dispatch");
        }
        Console.WriteLine("PASS exact approval, revocation, invalid replies and no replay");
    }

    internal static async Task Run()
    {
        await ReadOnly();
        await Approvals();
        await InvalidReplies();
        await Interrupt(false);
        await Interrupt(true);
        Console.WriteLine("PASS Read-only observation protocol, identity checks and interruption");
    }
}
