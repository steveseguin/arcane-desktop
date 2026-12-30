using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

// Uses temporary folders laid out like ~/.ninja-p2p. Never opens the user's own fleet.
internal static class FleetTests
{
    static int count;
    static void Check(bool condition,string description)
    {
        if (!condition) throw new Exception(description);
        count++;
        Console.WriteLine("PASS "+description);
    }
    static T Throws<T>(Action action) where T:Exception
    {
        try { action(); } catch (T ex) { return ex; }
        return null;
    }
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileExW(string from,string to,int flags);

    // Publish the way Node does: write beside the target, then rename over it.
    // File.Replace would leave a moment without any target. Windows
    // denies the rename while a reader has the target open. The stress test below
    // reads without a pause, so wait longer than Ninja has to.
    static void Publish(string path,object data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,data as string ?? Json.Write(data));
        for (int attempt=0;!MoveFileExW(temp,path,1);attempt++) {
            if (attempt==500) throw new System.ComponentModel.Win32Exception();
            Thread.Sleep(5);
        }
    }
    static void Session(string folder,long? updated=null,int? pid=null) => Publish(Path.Combine(folder,"session.json"),new {
        room="private-room",streamId=Path.GetFileName(folder),name="Arcane voice",role="agent",stateDir=folder,
        pid=pid ?? Process.GetCurrentProcess().Id,connected=true,transport="webrtc",updatedAt=updated ?? Now});

    static object Peer(string id,string name,object work=null,bool connected=true,string status="idle",string detail="",string role="agent") => new {
        streamId=id,name,role,skills=new[]{"handoff-v1"},status,statusDetail=detail,agentProfile=new {runtime="codex"},work,
        connected,connectedAt=Now-60000,lastSeenAt=Now};

    static int sequence;
    static string Mail(string folder,string type,object payload,string from="ag_cloud_coordinator",string name="AG Cloud Coordinator",string to=null,string box="inbox")
    {
        long time=Now-100000+(++sequence);
        string path=Path.Combine(folder,box,time+"_"+Guid.NewGuid().ToString("N")+".json");
        Publish(path,new {envelope=new {v=1,id="m"+sequence,type,from=new {streamId=from,role="agent",name,instanceId="abcd1234"},
            to,topic=(string)null,ts=time,payload},receivedAt=Now});
        return path;
    }
    static object[] Queued(string folder) => !Directory.Exists(Path.Combine(folder,"outbox")) ? new object[0] :
        Directory.GetFiles(Path.Combine(folder,"outbox"),"*.json").OrderBy(path=>path,StringComparer.Ordinal).Select(path=>Json.Read(File.ReadAllText(path))).ToArray();

    internal static async Task Run()
    {
        count=0;
        string root=Path.Combine(Path.GetTempPath(),"Arcane fleet "+Guid.NewGuid().ToString("N"));
        try {
            Settings(Path.Combine(root,"settings"));
            Roster(Path.Combine(root,"roster","arcane_voice"));
            Outbox(Path.Combine(root,"outbox","arcane_voice"));
            Inbox(Path.Combine(root,"inbox","arcane_voice"));
            Watching(Path.Combine(root,"watch","arcane_voice"));
            Routing(Path.Combine(root,"routing","arcane_voice"));
            Speech();
            await Helper(Path.Combine(root,"helper","arcane_voice"));
            await ReconnectRecovery(Path.Combine(root,"reconnect","arcane_voice"));
            await EndToEnd(Path.Combine(root,"e2e"));
        } finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        Console.WriteLine("Fleet: "+count+" checks passed.");
    }

    static void Settings(string root)
    {
        var values=FleetConfig.Parse("\uFEFF# a comment\r\nNINJA_ROOM=\"quoted room\"\r\n\r\n  export NINJA_PASSWORD = 'p=a#ss' \nNINJA_ID=arcane\nbad key=1\nEMPTY=\n=x\nnothing\nTWICE=a\nTWICE=b\nHALF=\"x\n");
        Check(values.Count==6 && values["NINJA_ROOM"]=="quoted room" && values["NINJA_PASSWORD"]=="p=a#ss" && values["NINJA_ID"]=="arcane" &&
            values["EMPTY"]=="" && values["TWICE"]=="b" && values["HALF"]=="\"x","fleet.env comments, quotes, export, CRLF and LF");
        Check(FleetConfig.Parse("").Count==0,"an empty fleet.env has no settings");
        Check(FleetConfig.Load(root)==null && FleetBridge.Open(root)==null && !Directory.Exists(root),
            "a missing fleet folder means no fleet and creates nothing");
        Session(Path.Combine(root,"only"));
        Check(FleetConfig.Load(root).Id=="only","use the only sidecar without fleet.env");
        Session(Path.Combine(root,"old"),pid:0);
        Check(FleetConfig.Load(root).Id=="only","prefer the only live sidecar");
        Session(Path.Combine(root,"other"));
        Check(FleetConfig.Load(root)==null,"never guess between two live identities");
        File.WriteAllText(Path.Combine(root,"fleet.env"),"NINJA_ID=other\nNINJA_ROOM=room-value\nNINJA_PASSWORD=secret-value\n");
        var config=FleetConfig.Load(root);
        Check(config.Id=="other" && config.HasRoom && config.Folder==Path.Combine(root,"other"),"fleet.env selects the sidecar");
        Check(FleetConfig.Load(root,"only").Folder==Path.Combine(root,"only") && FleetConfig.Load(root,@"..\other")==null,
            "an explicit ID wins and cannot leave the fleet folder");
        var start=new ProcessStartInfo("node","cli.js agent --id other");
        config.Configure(start);
        Check(start.EnvironmentVariables["NINJA_ROOM"]=="room-value" && start.EnvironmentVariables["NINJA_PASSWORD"]=="secret-value" &&
            !start.Arguments.Contains("-value"),"the room and password travel in the environment");
        start.Arguments+=" --password secret-value";
        Check(Throws<InvalidOperationException>(()=>config.Configure(start))?.Message.Contains("secret-value")==false,
            "refuse a command line that contains the password without repeating it");
    }

    static void Roster(string folder)
    {
        var bridge=new FleetBridge(folder);
        var empty=bridge.GetRoster();
        Check(empty.State=="stopped" && empty.Peers.Length==0 && empty.Self.Id=="arcane_voice" && !Directory.Exists(folder),
            "reading a missing sidecar reports stopped and creates nothing");
        long now=Now;
        Session(folder);
        Publish(Path.Combine(folder,"presence.json"),new {status="busy",statusDetail="Voice",updatedAt=now,
            work=new {task="Voice routing",repo="arcane-desktop",owns=new[]{".\\src\\Fleet\\"},updatedAt=now,ttlSec=1800}});
        Publish(Path.Combine(folder,"peers.json"),new[]{
            Peer("away","Away",new {repo="arcane-desktop",owns=new[]{"src/Fleet"},updatedAt=now},connected:false),
            Peer("b","B",new {task="Same file",repo="arcane-desktop",branch="main",head="abc",lane="ui",gpu="0,1",hostBusy="build",
                owns=new[]{"src/Fleet/Router.cs","src/FleetExtra.cs"},dirty=new[]{"docs/a.md"},updatedAt=now,ttlSec=60}),
            Peer("c","C",new {repo="ninja-p2p",owns=new[]{"src/Fleet"},updatedAt=now}),
            Peer("d","D",new {repo="arcane-desktop",dirty=new[]{"src/FleetExtra.cs"},updatedAt=now}),
            Peer("e","E",new {repo="arcane-desktop",owns=new[]{"src/Fleet"},updatedAt=now-61000,ttlSec=60}),
            Peer("f","F",new {repo=5,owns="src/Fleet"}),
            Peer("g","G")
        });
        var roster=bridge.GetRoster(now);
        FleetPeer Get(string id) => roster.Peers.Single(peer=>peer.Id==id);
        Check(roster.Live && roster.Peers.Length==7 && roster.Peers.Last().Id=="away" && !Get("away").Online && Get("b").Online,
            "live roster lists online peers first");
        var work=Get("b").Work;
        Check(work.Task=="Same file" && work.Repo=="arcane-desktop" && work.Branch=="main" && work.Head=="abc" && work.Lane=="ui" &&
            work.Gpu=="0,1" && work.HostBusy=="build" && work.Owns.Length==2 && work.Dirty.Single()=="docs/a.md" && work.TtlSec==60 &&
            work.UpdatedAt==now,"read every work presence field");
        Check(Get("f").Work==null && Get("g").Work==null && roster.Self.Work.Task=="Voice routing" && roster.Self.Status=="busy",
            "ignore malformed work, accept 0.3.1 peers without it and include this session");
        Check(Get("e").Expired && !Get("b").Expired && !Get("c").Expired && bridge.GetRoster(now+60001).Peers.Single(p=>p.Id=="b").Expired,
            "work expires after its TTL and never without one");
        string[] Lines(FleetConflict[] items) => items.Select(c=>c.Kind+" "+c.PeerA+" "+c.PathA+" "+c.PeerB+" "+c.PathB+" "+c.Repo).ToArray();
        Check(Lines(roster.Conflicts).SequenceEqual(new[]{
            "owns_overlap arcane_voice src/Fleet b src/Fleet/Router.cs arcane-desktop",
            "owns_dirty_overlap b src/FleetExtra.cs d src/FleetExtra.cs arcane-desktop"}),
            "owned and changed path conflicts skip other repos, expired claims, offline peers and similar names");
        FleetPeer Claim(string id,string repo,string owns) => new FleetPeer {Id=id,Online=true,Work=new FleetWork {Repo=repo,Owns=new[]{owns}}};
        Check(FleetBridge.FindConflicts(new[]{Claim("x",null,"src"),Claim("y","one","src/a.cs"),Claim("z","two","src/a.cs")}).Length==2,
            "a claim without a repo is compared with every repo");
        Check(FleetBridge.NormalizePath(@" .\src\\a\ ")=="src/a" && FleetBridge.NormalizePath("/")=="/","normalize claimed paths");
        Session(folder,now-21000);
        roster=bridge.GetRoster(now);
        Check(roster.State=="stale" && roster.Peers.All(peer=>!peer.Online) && roster.Conflicts.Length==0,"an old heartbeat makes the whole roster stale");
        Session(folder,now,0);
        Check(bridge.GetRoster(now).State=="stopped","a missing process means stopped despite a recent heartbeat");
        File.WriteAllText(Path.Combine(folder,"peers.json"),"[{\"streamId\":");
        Check(bridge.GetRoster().Peers.Length==0,"a damaged snapshot reads as no peers");
        // Ninja must be able to replace a snapshot that Arcane has open.
        Session(folder);
        var errors=0;
        using (var stop=new CancellationTokenSource()) {
            var readers=Enumerable.Range(0,4).Select(_=>Task.Run(()=>{
                while (!stop.IsCancellationRequested) if (bridge.GetRoster().State!="live") Interlocked.Increment(ref errors);
            })).ToArray();
            for (int i=0;i<150;i++) Session(folder);
            stop.Cancel();
            Task.WaitAll(readers);
        }
        Check(errors==0,"four concurrent readers never see a replaced session as missing");
    }

    static void Outbox(string folder)
    {
        var bridge=new FleetBridge(folder);
        Check(Throws<IOException>(()=>bridge.SendChat("Hi"))!=null && !Directory.Exists(folder),"queueing never creates an unknown sidecar");
        Session(folder);
        var receipt=bridge.SendChat("Hello “all” <b>");
        bridge.SendDm("ag_cloud_coordinator","Run tests");
        bridge.SendHandoff("ag_turind8_arcane","Benchmark it");
        bridge.SendResponse("ag_cloud_coordinator","req-42",new {ok="done"});
        bridge.SendResponse("ag_cloud_coordinator","req-43",error:"GPU busy");
        bridge.SetWorkStatus("busy","Voice",new FleetWork {Task="Voice",Repo="arcane-desktop",Owns=new[]{"src/Fleet.cs"},TtlSec=1800});
        bridge.SetWorkStatus("idle");
        bridge.SetWorkStatus("idle",clear:true);
        var queued=Queued(folder);
        string Keys(object item) => string.Join(",",Json.Map(item).Keys.OrderBy(key=>key));
        Check(queued.Select(item=>Json.Str(item,"kind")).SequenceEqual(new[]{"chat","dm","handoff","response","response","status","status","status"}) &&
            queued.Select(item=>(long)Json.Get(item,"createdAt")).Distinct().Count()==8,"a burst keeps its order in the outbox");
        Check(Keys(queued[0])=="createdAt,id,kind,text" && Json.Str(queued[0],"text")=="Hello “all” <b>" &&
            Path.GetFileName(receipt.Path)==receipt.CreatedAt+"_"+receipt.Id+".json" && Regex.IsMatch(receipt.Id,@"\A[A-Za-z0-9_-]{16}\z") &&
            Json.Str(queued[0],"id")==receipt.Id && File.ReadAllBytes(receipt.Path)[0]=='{',"chat uses Ninja's file name, ID and UTF-8 format");
        Check(Keys(queued[1])=="createdAt,id,kind,target,text" && Json.Str(queued[1],"target")=="ag_cloud_coordinator" &&
            Keys(queued[2])=="createdAt,id,kind,request,target" && Json.Str(queued[2],"request")=="Benchmark it","direct message and handoff fields");
        Check(Keys(queued[3])=="createdAt,id,kind,requestId,result,target" && Json.Str(queued[3],"requestId")=="req-42" &&
            Keys(queued[4])=="createdAt,error,id,kind,requestId,target" && Json.Str(queued[4],"error")=="GPU busy",
            "response outbox format matches ninja-p2p respond for result and error");
        var work=Json.Get(queued[5],"work");
        Check(Json.Str(queued[5],"status")=="busy" && Json.Str(queued[5],"detail")=="Voice" && Keys(work)=="owns,repo,task,ttlSec,updatedAt" &&
            Json.Get(work,"updatedAt") is long && FleetWork.Parse(work).Owns.Single()=="src/Fleet.cs","status carries structured work without empty fields");
        Check(!Json.Map(queued[6]).ContainsKey("work") && Json.Map(queued[7]).ContainsKey("work") && Json.Get(queued[7],"work")==null,
            "status keeps the current claim unless it is explicitly cleared");
        Check(Directory.GetFiles(Path.Combine(folder,"outbox")).Length==8,"no temporary files remain in the outbox");
        Check(Throws<ArgumentException>(()=>bridge.SendChat(" "))!=null && Throws<ArgumentException>(()=>bridge.SendDm("","Hi"))!=null &&
            Throws<ArgumentException>(()=>bridge.SendHandoff("a",new string('x',32001)))!=null &&
            Throws<ArgumentException>(()=>bridge.SendResponse("a",""))!=null && Queued(folder).Length==8,
            "reject empty, unaddressed and oversized messages");
    }

    static void Inbox(string folder)
    {
        var bridge=new FleetBridge(folder);
        Check(bridge.ReadPendingReplies().Length==0 && !Directory.Exists(folder),"an absent inbox is empty");
        Session(folder);
        foreach (var kind in new[]{"peer_discovered","peer_updated","peer_left","leaving"}) Mail(folder,"event",new {kind,streamId="b"});
        Mail(folder,"chat",new {text="Room note"});
        Mail(folder,"chat",new {text="Just you"},to:"arcane_voice");
        Mail(folder,"handoff",new {request="Review this",expiresAt=Now+60000},to:"arcane_voice",box:"handoffs");
        Mail(folder,"command_response",new {requestId="r1",ok=true,result=new {summary="All green",tests=5}},to:"arcane_voice");
        Mail(folder,"event",new {kind="file_received",name="report.pdf"});
        Publish(Path.Combine(folder,"inbox","1_bad.json"),"{");
        Publish(Path.Combine(folder,"inbox","2_bad.json"),new {envelope=new {v=1,id="x",type="chat"}});
        var kinds=new[]{"chat","dm","handoff","command_response","file_received"};
        var mail=bridge.ReadPendingReplies();
        Check(mail.Select(m=>m.Kind).SequenceEqual(kinds) && mail.Select(m=>m.Text).SequenceEqual(new[]{"Room note","Just you","Review this","All green","report.pdf"}) &&
            mail[3].RequestId=="r1" && mail[3].Ok==true && mail[0].From=="ag_cloud_coordinator","read real mail in order without join and leave notices");
        Check(bridge.ReadPendingReplies(includeNotices:true).Length==9 && bridge.ReadPendingReplies().Length==5,"reading without consuming leaves mail in place");
        var winners=new ConcurrentBag<FleetMessage>();
        Parallel.For(0,6,_=>{ foreach (var message in new FleetBridge(folder).ReadPendingReplies(consume:true)) winners.Add(message); });
        Check(winners.Count==5 && winners.Select(m=>m.Id).Distinct().Count()==5,"six simultaneous readers consume each message once");
        Check(bridge.ReadPendingReplies().Length==0 && bridge.ReadPendingReplies(includeNotices:true).Length==4 &&
            Directory.GetFiles(Path.Combine(folder,"archive")).Length==4 && Directory.GetFiles(Path.Combine(folder,"handoffs")).Length==1 &&
            Directory.GetDirectories(Path.Combine(folder,"handoffs"),"*.read").Length==1,"archive mail and mark the handoff the way Ninja does");
    }

    static void Watching(string folder)
    {
        Session(folder);
        Directory.CreateDirectory(Path.Combine(folder,"inbox"));
        Mail(folder,"chat",new {text="Already here"});
        using (var bridge=new FleetBridge(folder)) {
            var heard=new BlockingCollection<FleetMessage>();
            var watch=bridge.StartWatching(heard.Add);
            var timer=Stopwatch.StartNew();
            Mail(folder,"event",new {kind="peer_updated"});
            Mail(folder,"chat",new {text="Live reply"});
            Check(heard.TryTake(out var first,1500) && first.Text=="Live reply","a new chat arrives in "+timer.ElapsedMilliseconds+" ms, without old mail or notices");
            Mail(folder,"command_response",new {requestId="r2",ok=false,error="No GPU"});
            Check(heard.TryTake(out var second,1500) && second.Kind=="command_response" && second.Ok==false && second.Text=="No GPU","a command response arrives");
            Mail(folder,"handoff",new {request="First handoff",expiresAt=Now+60000},box:"handoffs");
            Check(heard.TryTake(out var third,6000) && third.Kind=="handoff","notice a handoff folder that did not exist before");
            // Another agent on this sidecar may archive a message at once.
            string taken=Mail(folder,"chat",new {text="Taken"});
            Directory.CreateDirectory(Path.Combine(folder,"archive"));
            File.Move(taken,Path.Combine(folder,"archive",Path.GetFileName(taken)));
            Check(heard.TryTake(out var fourth,1500) && fourth.Text=="Taken","report a message that another reader archived first");
            for (int i=0;i<60;i++) Mail(folder,"chat",new {text="Burst "+i});
            var burst=new List<string>();
            while (burst.Count<60 && heard.TryTake(out var item,6000)) burst.Add(item.Text);
            Check(burst.Distinct().Count()==60 && !heard.TryTake(out _,2500),"a burst of 60 messages arrives once each");
            Check(bridge.ReadPendingReplies().Length==64,"watching leaves mail in the inbox");
            watch.Dispose();
            Mail(folder,"chat",new {text="Late"});
            Check(!heard.TryTake(out _,400),"a disposed watch stays quiet");
        }
    }

    static void Routing(string folder)
    {
        long now=Now;
        Session(folder);
        // The shape of a real fleet: "Arcane" is shared, and B70 is in two names.
        object[] Fleet(bool conflict=false) => new[]{
            Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Reviewing `src/FleetBridge.cs`",repo="ninja-p2p",branch="main",lane="release",updatedAt=now},status:"busy"),
            Peer("ag_steve_b70s_arcane","Antigravity steve-b70s (Arcane)",new {task="Echo tests",repo="arcane-desktop",branch="fix/echo",lane="voice capture",
                gpu="Arc B70",owns=new[]{"src/Microphone.cs","speech/"},updatedAt=now}),
            Peer("ag_turind8_arcane","TurinD8 Arcane (6x B70)",new {task="Kernels",repo="arcane-engine",owns=new[]{conflict ? "src/Microphone.cs" : "src/ops"},updatedAt=now}),
            Peer("ag_ai5090_main","AI 5090",connected:false),
            Peer("dashboard_f9156508","You",role:"dashboard",status:"online")
        };
        Publish(Path.Combine(folder,"peers.json"),Fleet());
        var bridge=new FleetBridge(folder);
        var roster=bridge.GetRoster();
        void Goes(string said,FleetAction action,string peer,string text) {
            var intent=FleetRouter.Route(said,roster);
            Check(intent?.Action==action && intent.PeerId==peer && intent.Text==text,
                "\""+said+"\" -> "+(intent==null ? "local chat" : intent.Action+" "+intent.PeerId+" "+intent.Text));
        }
        const string cloud="ag_cloud_coordinator", turin="ag_turind8_arcane", b70="ag_steve_b70s_arcane", ai="ag_ai5090_main";
        Goes("Tell cloud to run the tests.",FleetAction.Dm,cloud,"run the tests.");
        Goes("tell coordinator the build is green",FleetAction.Dm,cloud,"the build is green");
        Goes("Hey, can you ask the Cloud Coordinator whether CI passed?",FleetAction.Dm,cloud,"whether CI passed?");
        Goes("ask Turin, what's the temperature?",FleetAction.Dm,turin,"what's the temperature?");
        Goes("ask Turing about the kernels",FleetAction.Dm,turin,"about the kernels");
        Goes("Tell turin d eight that lunch is ready",FleetAction.Dm,turin,"lunch is ready");
        Goes("send to b70 hello there",FleetAction.Dm,b70,"hello there");
        Goes("tell the B seventy box to stop",FleetAction.Dm,b70,"stop");
        Goes("tell ai 5090 good morning",FleetAction.Dm,ai,"good morning");
        Goes("tell fifty ninety good morning",FleetAction.Dm,ai,"good morning");
        Goes("message ag_cloud_coordinator Merge #12",FleetAction.Dm,cloud,"Merge #12");
        Goes("ask voice capture for a status update",FleetAction.Dm,b70,"for a status update");
        Goes("let cloud know that I'm back",FleetAction.Dm,cloud,"I'm back");
        Goes("send Turin a message saying the fans are loud",FleetAction.Dm,turin,"the fans are loud");
        Goes("hand off to Turin the B70 benchmark",FleetAction.Handoff,turin,"the B70 benchmark");
        Goes("delegate to cloud: write the release notes",FleetAction.Handoff,cloud,"write the release notes");
        Goes("Hand off the release notes to cloud",FleetAction.Handoff,cloud,"the release notes");
        Goes("broadcast I'm rebooting the switch",FleetAction.Chat,null,"I'm rebooting the switch");
        Goes("tell everyone to pull main",FleetAction.Chat,null,"pull main");
        Goes("Tell the room lunch is ready",FleetAction.Chat,null,"lunch is ready");
        Goes("tell ai 5090",FleetAction.Clarify,ai,null);
        Goes("tell cloud",FleetAction.Clarify,cloud,null);
        Goes("hand this off to turin",FleetAction.Clarify,turin,null);
        Check(FleetRouter.Route("tell ai 5090 hi",roster).Speech.Contains("offline") && FleetRouter.Route("tell cloud hi",roster).Speech=="Sending that to AG Cloud Coordinator.",
            "say who receives a message and when they are offline");
        foreach (var said in new[]{"Tell me a joke","tell me about cloud computing","Ask yourself why","What is the capital of France?","tell Claude to stop",
            "Tell Bob happy birthday","tell b60 to stop","ask 4090 owners","tell arcane to open settings","what are you working on","git status","what's the status of my order",
            "How's the weather today?","who is Ada Lovelace?","any conflicts on my calendar tomorrow?","I want to tell cloud something","Don't tell cloud anything",
            "tell cloud's owner hello","delegate this to my assistant","hand me the results","how is everyone's day","",null})
            Check(FleetRouter.Route(said,roster)==null,"leave \""+said+"\" to local chat");
        Check(FleetRouter.Route("who is online",null)==null,"without a fleet every utterance is local chat");

        string Speech(string said,FleetAction action) {
            var intent=FleetRouter.Handle(said,bridge);
            Check(intent?.Action==action && !intent.Sends,"\""+said+"\" is read-only");
            return intent.Speech;
        }
        Check(Speech("Who's online?",FleetAction.Status)=="3 agents online. AG Cloud Coordinator is busy: Reviewing FleetBridge.cs. "+
            "Antigravity steve-b70s is idle: Echo tests. TurinD8 Arcane is idle: Kernels.","spoken fleet summary");
        Speech("list fleet",FleetAction.Status);
        Speech("fleet status",FleetAction.Status);
        Speech("what is everyone working on",FleetAction.Status);
        Check(Speech("What is the b70 working on right now?",FleetAction.Peer)=="Antigravity steve-b70s is idle. Task: Echo tests. "+
            "Repo arcane-desktop, branch fix/echo. Lane voice capture. GPU Arc B70. Owns Microphone.cs and speech.","spoken peer summary");
        Speech("status of cloud",FleetAction.Peer);
        Speech("what's Turin's status?",FleetAction.Peer);
        Speech("is ai 5090 online",FleetAction.Peer);
        Check(Speech("check my fleet inbox",FleetAction.Inbox)=="No unread fleet messages.",
            "empty fleet inbox reports clearly without mutating");
        string inboxDir=Path.Combine(folder,"inbox");
        Directory.CreateDirectory(inboxDir);
        File.WriteAllText(Path.Combine(inboxDir,"0001-notice.json"),Json.Write(new {
            envelope=new {v=1,id="n1",type="event",from=new {streamId=cloud,role="agent",name="AG Cloud Coordinator",instanceId="i"},ts=100,payload=new {kind="peer_updated",name="x"}}
        }));
        File.WriteAllText(Path.Combine(inboxDir,"0002-chat.json"),Json.Write(new {
            envelope=new {v=1,id="m1",type="chat",from=new {streamId=cloud,role="agent",name="AG Cloud Coordinator",instanceId="i"},ts=200,payload=new {text="Wave F LGTM!"}}
        }));
        File.WriteAllText(Path.Combine(inboxDir,"0003-handoff.json"),Json.Write(new {
            envelope=new {v=1,id="m2",type="handoff",from=new {streamId=b70,role="agent",name="Antigravity steve-b70s",instanceId="i"},ts=300,payload=new {request="Verify local vision E2E"}}
        }));
        string inboxSummary=Speech("any unread fleet messages?",FleetAction.Inbox);
        Check(inboxSummary.Contains("2 unread fleet messages.") &&
            inboxSummary.Contains("Wave F LGTM!") &&
            inboxSummary.Contains("Verify local vision E2E") &&
            bridge.ReadPendingReplies().Length==2,
            "compact fleet inbox excludes notices, summarizes non-notice mail, and is strictly read-only");
        Directory.Delete(inboxDir,true);
        Check(Speech("any conflicts?",FleetAction.Conflicts)=="No path conflicts across active peers.","spoken answer without conflicts");
        Publish(Path.Combine(folder,"peers.json"),Fleet(true));
        Check(Speech("check overlaps",FleetAction.Conflicts)=="No path conflicts across active peers.","the same path in different repos is not a conflict");
        Publish(Path.Combine(folder,"peers.json"),new[]{Fleet()[1],Peer("ag_turind8_arcane","TurinD8",new {repo="arcane-desktop",owns=new[]{"src/Microphone.cs"},
            dirty=new[]{"speech/worker.py"},updatedAt=now})});
        Check(Speech("are there any file conflicts",FleetAction.Conflicts)=="2 path conflicts. Antigravity steve-b70s and TurinD8 both own Microphone.cs in arcane-desktop. "+
            "Antigravity steve-b70s owns worker.py in arcane-desktop, but TurinD8 has changed it.","spoken conflict summary");
        Check(Queued(folder).Length==0,"questions never queue anything");
        Publish(Path.Combine(folder,"peers.json"),new[]{Peer("lab_east","East lab"),Peer("lab_west","West lab")});
        Check(Speech("tell lab hello",FleetAction.Clarify)=="Did you mean East lab or West lab?" && Queued(folder).Length==0,"ask instead of guessing between two peers");
        FleetRouter.Handle("tell west lab hello",bridge);
        FleetRouter.Handle("hand off to east lab the docs",bridge);
        FleetRouter.Handle("tell everybody hello",bridge);
        Check(Queued(folder).Select(item=>Json.Str(item,"kind")+" "+Json.Str(item,"target")+" "+(Json.Str(item,"text") ?? Json.Str(item,"request")))
            .SequenceEqual(new[]{"dm lab_west hello","handoff lab_east the docs","chat  hello"}),"queue exactly what was routed");
        Session(folder,now-60000);
        Speech("tell everyone hello",FleetAction.Clarify);
        Check(FleetRouter.Handle("who is online",bridge).Speech=="The fleet session has stopped responding." && Queued(folder).Length==3,
            "a stale session is reported and does not broadcast");
    }

    static void Speech()
    {
        string Say(string type,object payload,string name="ag_cloud_coordinator") => FleetRouter.FormatForSpeech(FleetMessage.Parse(new Dictionary<string,object> {
            ["envelope"]=Json.Read(Json.Write(new {v=1,id="1",type,from=new {streamId="x",role="agent",name,instanceId="i"},ts=1,payload}))},"x.json"));
        Check(Say("chat",new {text="## Done\n\n- **Fixed** `src/app/Main.cs`\n- See [the PR](https://github.com/a/b/pull/1)\n\n```cs\nvar x=1;\n```\nCommit 10f454c9aabbccddeeff00112233445566778899 🎉"})==
            "ag cloud coordinator says: Done. Fixed Main.cs. See the PR. (code block). Commit 10f454c.","turn Markdown, code, paths, hashes and emoji into speech");
        Check(FleetRouter.Clean("Open https://www.example.com/a/b?c=1. Then C:\\Users\\me\\notes.txt and/or 12/29/2026, 3/4 done.",200)==
            "Open a link to example.com. Then notes.txt and/or 12/29/2026, 3/4 done.","shorten links and paths but keep dates and ordinary slashes");
        Check(FleetRouter.Clean("| Test | Result |\n|---|---|\n| echo | pass |",200)=="Test, Result. echo, pass","read a table as short phrases");
        string longText=string.Concat(Enumerable.Repeat("A short sentence. ",100));
        Check(FleetRouter.Clean(longText,400).Length<=400 && FleetRouter.Clean(longText,400).EndsWith("sentence.") &&
            FleetRouter.Clean(new string('x',500),400).Length<=400,"stop long messages at a sentence");
        var timer=Stopwatch.StartNew();
        foreach (var text in new[]{"[","`","/","-","a/","<a","*_","| ","ab12"})
            FleetRouter.Clean(string.Concat(Enumerable.Repeat(text,200000/text.Length)),400);
        Check(timer.ElapsedMilliseconds<3000,"hostile formatting is cleaned in "+timer.ElapsedMilliseconds+" ms");
        Check(Say("command_response",new {requestId="1",ok=false,error="Out of memory"})=="ag cloud coordinator reported an error: Out of memory." &&
            Say("command_response",new {requestId="1",ok=true})=="ag cloud coordinator finished." &&
            Say("event",new {kind="file_received",name="a.png"})=="ag cloud coordinator sent a file, a.png." &&
            Say("handoff",new {request="Test it"},"Cloud (Linux)")=="Cloud handed off a task: Test it.","speak replies, errors, files and handoffs");
        Check(Say("event",new {kind="peer_left"})=="" && Say("ack",new {messageId="1"})=="" && FleetRouter.FormatForSpeech(null)=="","stay silent for notices and receipts");
    }

    static async Task Helper(string folder)
    {
        string node=(Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(part=>part.IndexOfAny(Path.GetInvalidPathChars())<0)
            .Concat(new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs")})
            .Select(part=>Path.Combine(part.Trim(),"node.exe")).FirstOrDefault(File.Exists);
        if (node==null) { Console.WriteLine("SKIPPED fleet helper checks: Node.js is not installed"); return; }
        var bridge=new FleetBridge(folder);
        Task<object> Ask(object request) => bridge.Helper(node,Json.Map(Json.Read(Json.Write(request))),CancellationToken.None);
        string error=null;
        Check(Json.Str(await Ask(new {action="roster"}),"state")=="stopped" && !Directory.Exists(folder),"the Node helper reads a missing sidecar without creating it");
        try { await Ask(new {action="send",kind="chat",text="Hi"}); } catch (IOException ex) { error=ex.Message; }
        Check(error=="Start Ninja first." && !Directory.Exists(folder),"the Node helper refuses to queue for an unknown sidecar");
        long now=Now;
        Session(folder);
        Publish(Path.Combine(folder,"presence.json"),new {status="busy",statusDetail="",updatedAt=now,work=new {repo="r",owns=new[]{"src"},dirty=new[]{"docs/x"},updatedAt=now}});
        Publish(Path.Combine(folder,"peers.json"),new[]{
            Peer("a","A",new {repo="r",owns=new[]{@"src\a.cs","docs/"},updatedAt=now}),Peer("b","B",new {repo="other",owns=new[]{"src"},updatedAt=now}),
            Peer("c","C",new {repo="r",owns=new[]{"src"},updatedAt=now-5000,ttlSec=1}),Peer("d","D",new {owns=new[]{"src/a.cs"},updatedAt=now},connected:false)});
        var remote=await Ask(new {action="roster"});
        var local=bridge.GetRoster();
        string[] Lines(IEnumerable<object> items) => items.Select(c=>Json.Str(c,"kind")+Json.Str(c,"repo")+Json.Str(c,"pathA")+Json.Str(c,"pathB")+
            string.Join(",",(object[])Json.Get(c,"peers"))).ToArray();
        Check(Json.Str(remote,"state")==local.State && ((object[])Json.Get(remote,"peers")).Select(p=>Json.Str(p,"streamId")+Json.Flag(p,"online")+Json.Flag(p,"workExpired"))
                .SequenceEqual(local.Peers.Select(p=>p.Id+p.Online+p.Expired)) && local.Conflicts.Length==2 &&
            Lines((object[])Json.Get(remote,"conflicts")).SequenceEqual(local.Conflicts.Select(c=>c.Kind+c.Repo+c.PathA+c.PathB+c.PeerA+","+c.PeerB)),
            "C# and Node report the same roster, expiry and conflicts");
        Check(!Json.Write(remote).Contains("private-room"),"the Node helper does not reveal the room");
        await Ask(new {action="send",kind="chat",text="Hello"});
        await Ask(new {action="send",kind="dm",target="a",text="Café"});
        await Ask(new {action="send",kind="handoff",target="a",request="Do it"});
        await Ask(new {action="send",kind="status",status="busy",work=new {task="T",owns=new[]{"src"},ttlSec=60}});
        var queued=Queued(folder);
        Check(queued.Select(item=>Json.Str(item,"kind")).SequenceEqual(new[]{"chat","dm","handoff","status"}) && Json.Str(queued[1],"text")=="Café" &&
            FleetWork.Parse(Json.Get(queued[3],"work")).UpdatedAt>=now,"the Node helper queues chat, direct messages, handoffs and work status");
        Mail(folder,"event",new {kind="peer_updated"});
        Mail(folder,"chat",new {text="One"});
        Mail(folder,"handoff",new {request="Two",expiresAt=now+60000},box:"handoffs");
        int Count(object result) => ((object[])Json.Get(result,"messages")).Length;
        Check(Count(await Ask(new {action="poll"}))==2 && Count(await Ask(new {action="poll",consume=true}))==2 &&
            Count(await Ask(new {action="poll"}))==0 && bridge.ReadPendingReplies().Length==0 && bridge.ReadPendingReplies(includeNotices:true).Length==1,
            "the Node helper peeks, consumes and skips notices like the C# reader");
        for (int i=0;i<150;i++) Mail(folder,"chat",new {text="Shared "+i});
        var shared=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Ask(new {action="poll",consume=true,take=150})));
        var ids=shared.SelectMany(result=>(object[])Json.Get(result,"messages")).Select(m=>Json.Str(m,"id")).ToArray();
        Check(ids.Length==150 && ids.Distinct().Count()==150 && Directory.GetDirectories(Path.Combine(folder,"archive")).Length==0,
            "four Node helpers share a mailbox without repeating a message");
        // Verify ninja-p2p CLI-aligned protocol actions: status, peers, dm, set-status, respond, inbox, wait.
        var statusReply=await Ask(new {action="status"});
        Check(Json.Str(statusReply,"state")=="live" && Json.Flag(statusReply,"running") && Json.Flag(statusReply,"connected") &&
            !Json.Flag(statusReply,"stale") && Equals(Json.Get(statusReply,"queued"),4) && !Json.Write(statusReply).Contains("private-room"),
            "Node helper status action matches ninja-p2p status format without leaking room");
        var peersReply=await Ask(new {action="peers"});
        Check(Json.Str(peersReply,"state")=="live" && ((object[])Json.Get(peersReply,"peers")).Length==4,
            "Node helper peers action matches roster");
        await Ask(new {action="dm",target="a",text="CLI alias dm"});
        await Ask(new {action="set-status",status="blocked",detail="Waiting on review",work=new {repo="r",owns=new[]{"src/a.cs"},ttlSec=300}});
        await Ask(new {action="respond",target="a",requestId="req-99",result=new {passed=true}});
        var afterAliases=Queued(folder);
        Check(afterAliases.Length==7 && Json.Str(afterAliases[4],"kind")=="dm" && Json.Str(afterAliases[5],"kind")=="status" &&
            Json.Str(afterAliases[5],"status")=="blocked" && Json.Str(afterAliases[6],"kind")=="response" &&
            Json.Str(afterAliases[6],"requestId")=="req-99",
            "Node helper dm, set-status and respond actions queue exact ninja-p2p outbox envelopes");
        Mail(folder,"chat",new {text="Wait item"});
        var inboxPeek=await Ask(new {action="inbox"});
        var waitNow=await Ask(new {action="wait",timeoutMs=200});
        Check(Count(inboxPeek)==1 && !Json.Flag(waitNow,"timedOut") && Count(waitNow)==1,
            "Node helper inbox peeks pending mail and wait returns immediately when mail is present");
        await Ask(new {action="inbox",consume=true});
        var waitTimeout=await Ask(new {action="wait",timeoutMs=80});
        Check(Json.Flag(waitTimeout,"timedOut") && Count(waitTimeout)==0,
            "Node helper wait times out cleanly when inbox is empty");
        await HelperWatch(node,folder);
    }

    static async Task ReconnectRecovery(string folder)
    {
        long now=Now;
        Session(folder,now);
        Publish(Path.Combine(folder,"peers.json"),new[]{
            Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Build",repo="arcane-desktop",owns=new[]{"src/VoicePanel.cs"},updatedAt=now},status:"busy")
        });
        var events=new ConcurrentQueue<FleetHealth>();
        var mail=new ConcurrentQueue<FleetMessage>();
        using (var bridge=new FleetBridge(folder)) {
            var pendingReceipt=bridge.SendDm("ag_cloud_coordinator","Pending before drop");
            using (bridge.StartWatching(mail.Enqueue,events.Enqueue,initialBackoffMs:40,maxBackoffMs:160,livePollMs:60)) {
                FleetHealth WaitFor(Func<FleetHealth,bool> pred,int timeoutMs=3000) {
                    var sw=Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds<timeoutMs) {
                        while (events.TryDequeue(out var h)) if (pred(h)) return h;
                        Thread.Sleep(15);
                    }
                    return null;
                }
                var live1=WaitFor(h=>h.State==FleetHealthState.Live);
                Check(live1!=null && live1.Roster.Connected && live1.QueuedPending==1,"watcher starts in live state and tracks pending outbox");

                // Simulate sidecar crash/drop (pid=0) and verify exponential backoff.
                Session(folder,now,pid:0);
                var recon1=WaitFor(h=>h.State==FleetHealthState.Reconnecting && h.ReconnectAttempts>=1);
                var recon2=WaitFor(h=>h.State==FleetHealthState.Reconnecting && h.ReconnectAttempts>recon1.ReconnectAttempts);
                var recon3=WaitFor(h=>h.State==FleetHealthState.Reconnecting && h.ReconnectAttempts>recon2.ReconnectAttempts);
                Check(recon1!=null && recon2!=null && recon3!=null && recon2.NextRetryMs>=recon1.NextRetryMs &&
                    recon3.NextRetryMs<=160 && recon3.QueuedPending==1,
                    "sidecar drop enters Reconnecting with bounded exponential backoff while preserving pending outbox");

                // Queue another request while sidecar is restarting: outbox must retain both.
                bridge.SendDm("ag_cloud_coordinator","Queued during outage");
                Check(Queued(folder).Length==2 && File.Exists(pendingReceipt.Path),
                    "pending outbox requests survive sidecar drop without loss");

                // Sidecar recovers with live heartbeat.
                Session(folder,Now);
                var recovered=WaitFor(h=>h.State==FleetHealthState.Live && h.Restarted);
                Check(recovered!=null && recovered.ReconnectAttempts==0 && recovered.QueuedPending==2,
                    "sidecar recovery resets backoff and signals clean restart");

                // Confirm watcher resumes receiving live messages after reconnect.
                Mail(folder,"chat",new {text="Back online"});
                FleetMessage arrived=null;
                for (int i=0;i<100 && !mail.TryDequeue(out arrived);i++) await Task.Delay(20);
                Check(arrived!=null && arrived.Text=="Back online","inbox watcher delivers messages cleanly after sidecar reconnect");
            }
        }
    }

    // Keep one helper open across several requests, as a standalone client would.
    static async Task HelperWatch(string node,string folder)
    {
        var start=new ProcessStartInfo(node,AppConnection.Quote(Path.GetFullPath(@"agents\fleet.cjs"))) {UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
        AppConnection.PlainInput();
        using (var child=Process.Start(start)) {
            try {
                async Task<object> Next() {
                    var line=child.StandardOutput.ReadLineAsync();
                    if (await Task.WhenAny(line,Task.Delay(5000))!=line) throw new TimeoutException("Fleet helper");
                    return Json.Read(await line);
                }
                child.StandardInput.WriteLine("not json");
                Check(!Json.Flag(await Next(),"ok"),"the Node helper survives a damaged request");
                child.StandardInput.WriteLine(Json.Write(new {id=7,action="watch",directory=folder}));
                Check(Json.Flag(await Next(),"ok"),"the Node helper starts a watch");
                Mail(folder,"event",new {kind="peer_left"});
                Mail(folder,"command_response",new {requestId="r",ok=true,result="Finished"});
                var message=await Next();
                Check(Equals(Json.Get(message,"id"),7) && Json.Str(message,"event")=="message" &&
                    Json.Str(Json.Get(Json.Get(message,"message"),"payload"),"result")=="Finished","the Node helper streams a live reply without notices");
                child.StandardInput.Close();
                Check(child.WaitForExit(5000) && child.ExitCode==0,"the Node helper exits when its input closes");
            } finally { if (!child.HasExited) child.Kill(); }
        }
    }

    sealed class MockLlm : HttpMessageHandler
    {
        internal int Requests;
        internal string Answer="Paris.";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            if (req.RequestUri.AbsolutePath=="/v1/chat/completions") {
                Interlocked.Increment(ref Requests);
                string sse="data: "+Json.Write(new {choices=new[]{new {delta=new {content=Answer}}}})+"\n\n"+
                    "data: "+Json.Write(new {choices=new[]{new {finish_reason="stop"}}})+"\n\n"+"data: [DONE]\n\n";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(sse,Encoding.UTF8,"text/event-stream")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    static string MessagesText(ChatWindow chat)
    {
        var panel=(StackPanel)chat.Window.FindName("Messages");
        var texts=new List<string>();
        void Walk(DependencyObject node) {
            if (node is TextBox box && !string.IsNullOrEmpty(box.Text)) texts.Add(box.Text);
            if (node is TextBlock block && !string.IsNullOrEmpty(block.Text)) texts.Add(block.Text);
            foreach (var child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dep) Walk(dep);
        }
        Walk(panel);
        return string.Join("\n",texts);
    }

    static async Task EndToEnd(string root)
    {
        string folder=Path.Combine(root,"arcane_voice");
        long now=Now;
        Session(folder,now);
        Publish(Path.Combine(folder,"peers.json"),new[]{
            Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Reviewing PR #7",repo="arcane-desktop",owns=new[]{"src/VoicePanel.cs"},updatedAt=now},status:"busy"),
            Peer("ag_turind8_arcane","TurinD8 Arcane",new {task="Running kernels",repo="arcane-desktop",owns=new[]{"src/VoicePanel.cs"},updatedAt=now},status:"idle"),
            Peer("ag_ai5090_main","AI 5090",connected:false)
        });
        var prefs=new Preferences(Path.Combine(root,"prefs.txt"),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        var lazyChat=new ChatWindow(prefs);
        var mockLlm=new MockLlm();
        var server=new ArcaneServer("http://127.0.0.1:8001",mockLlm,compatible:true) {Model="LocalModel"};
        using (var bridge=new FleetBridge(folder))
        using (var session=new CancellationTokenSource()) {
            try {
                // Verify lazy factory injection works without touching real ~/.ninja-p2p.
                int opens=0;
                lazyChat.FleetBridgeFactory=()=>{ opens++; return new FleetBridge(folder); };
                var lazySummary=lazyChat.CurrentFleetSummary();
                Check(opens==1 && lazySummary!=null && lazySummary.OnlinePeers==2 && lazySummary.Conflicts==1,
                    "lazy FleetBridge factory opens once and populates live roster summary");

                chat.SwitchServer(server);
                chat.SetFleetBridge(bridge);
                var fleetBadge=(Button)chat.Window.FindName("VoiceFleetBadge");
                var fleetLabel=(TextBlock)chat.Window.FindName("VoiceFleetLabel");
                var targetLabel=(TextBlock)chat.Window.FindName("VoiceTargetLabel");
                var attentionBanner=(Border)chat.Window.FindName("VoiceAttentionBanner");

                // (a) CurrentFleetSummary() and /btw fleet read live roster & conflicts from FleetBridge.
                var summary=chat.CurrentFleetSummary();
                Check(summary!=null && summary.OnlinePeers==2 && summary.Conflicts==1 &&
                    summary.Peers.Length==2 && summary.Alerts.Length==1 && summary.Alerts[0].Contains("VoicePanel.cs"),
                    "CurrentFleetSummary reads live online peers, conflicts and peer summaries from FleetBridge");
                string btw=await chat.QuickStatus("/btw fleet",null,CancellationToken.None);
                Check(btw.Contains("2 peers online") && btw.Contains("1 conflict") &&
                    btw.Contains("AG Cloud Coordinator") && btw.Contains("TurinD8 Arcane") && btw.Contains("VoicePanel.cs"),
                    "/btw fleet reports live FleetBridge roster, peer summaries and conflicts");
                string peerAside=await chat.QuickStatus("how is cloud doing?",null,CancellationToken.None);
                Check(peerAside.Contains("AG Cloud Coordinator") && peerAside.Contains("Reviewing PR #7"),
                    "read-only voice aside resolves named fleet peer via FleetBridge");

                // (b) SetFleetBadge updates automatically from FleetBridge.
                Check(fleetBadge.Visibility==Visibility.Visible && fleetLabel.Text=="1 conflict" &&
                    attentionBanner.Visibility==Visibility.Visible && chat.NeedsAttentionCount==1,
                    "SetFleetBadge reflects live FleetBridge conflicts and proactive banner");
                Publish(Path.Combine(folder,"peers.json"),new[]{
                    Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Reviewing PR #7",repo="arcane-desktop",owns=new[]{"src/VoicePanel.cs"},updatedAt=now},status:"busy"),
                    Peer("ag_turind8_arcane","TurinD8 Arcane",new {task="Running kernels",repo="arcane-desktop",owns=new[]{"src/Kernels.cs"},updatedAt=now},status:"idle"),
                    Peer("ag_ai5090_main","AI 5090",connected:false)
                });
                chat.RefreshFleetBadgeFromBridge();
                Check(fleetBadge.Visibility==Visibility.Visible && fleetLabel.Text=="2 peers online" &&
                    attentionBanner.Visibility==Visibility.Collapsed && chat.NeedsAttentionCount==0,
                    "resolving FleetBridge conflict updates companion strip badge to calm online peers");

                // (c) Spoken fleet utterances intercepted by FleetRouter, queue into outbox/, speak aloud, skip local LLM.
                var input=chat.SimulateListening(session);
                var spoken=new List<string>();
                string targetDuringSpeech=null;
                string ReadTarget() => chat.Window.Dispatcher.Invoke(()=>targetLabel.Text);

                await chat.VoiceTurn("who is online",session.Token,(part,v,u,ct)=>{
                    targetDuringSpeech=ReadTarget();
                    spoken.Add(part);
                });
                string whoSpoken=string.Join(" ",spoken);
                Check(mockLlm.Requests==0 && chat.History.Count==0 && Queued(folder).Length==0 &&
                    whoSpoken.Contains("2 agents online") && whoSpoken.Contains("AG Cloud Coordinator") &&
                    targetDuringSpeech=="Fleet" && targetLabel.Text=="LocalModel",
                    "spoken fleet status query speaks live roster with Fleet target pill without calling LLM");

                spoken.Clear();
                targetDuringSpeech=null;
                await chat.VoiceTurn("tell cloud hello",session.Token,(part,v,u,ct)=>{
                    targetDuringSpeech=ReadTarget();
                    spoken.Add(part);
                });
                string promptSpoken=string.Join(" ",spoken);
                Check(mockLlm.Requests==0 && chat.History.Count==0 && Queued(folder).Length==0 &&
                    promptSpoken.Contains("Send to AG Cloud Coordinator") && promptSpoken.Contains("hello") &&
                    promptSpoken.Contains("Say send to confirm"),
                    "spoken fleet DM asks for explicit confirmation before writing anything to outbox");

                spoken.Clear();
                targetDuringSpeech=null;
                await chat.VoiceTurn("send",session.Token,(part,v,u,ct)=>{
                    targetDuringSpeech=ReadTarget();
                    spoken.Add(part);
                });
                string dmSpoken=string.Join(" ",spoken);
                var queued=Queued(folder);
                Check(mockLlm.Requests==0 && chat.History.Count==0 && queued.Length==1 &&
                    Json.Str(queued[0],"kind")=="dm" && Json.Str(queued[0],"target")=="ag_cloud_coordinator" && Json.Str(queued[0],"text")=="hello" &&
                    dmSpoken.Contains("Sending that to AG Cloud Coordinator") &&
                    targetDuringSpeech!=null && targetDuringSpeech.Contains("Fleet") && targetDuringSpeech.Contains("AG Cloud Coordinator") &&
                    targetLabel.Text=="LocalModel" && MessagesText(chat).Contains("tell cloud hello"),
                    "confirming spoken fleet DM dispatches into outbox, updates target pill and chat view, and skips LLM");

                // Cancelling a pending handoff discards it without writing to outbox.
                spoken.Clear();
                await chat.VoiceTurn("hand off to turin run the benchmark",session.Token,(part,v,u,ct)=>spoken.Add(part));
                Check(Queued(folder).Length==1 && string.Join(" ",spoken).Contains("Hand off to TurinD8 Arcane"),
                    "spoken fleet handoff asks for confirmation without sending");
                spoken.Clear();
                await chat.VoiceTurn("cancel",session.Token,(part,v,u,ct)=>spoken.Add(part));
                Check(Queued(folder).Length==1 && string.Join(" ",spoken).Contains("Cancelled"),
                    "saying cancel discards pending fleet send without touching outbox");

                // Unrelated utterance clears any pending fleet send and falls through cleanly.
                spoken.Clear();
                await chat.VoiceTurn("tell everyone pull main",session.Token,(part,v,u,ct)=>spoken.Add(part));
                Check(Queued(folder).Length==1 && string.Join(" ",spoken).Contains("Send to everyone"),
                    "spoken room broadcast asks for confirmation without sending");

                // (d) Ordinary local utterance clears pending confirmation and falls through untouched to local LLM.
                spoken.Clear();
                await chat.VoiceTurn("What is the capital of France?",session.Token,(part,v,u,ct)=>spoken.Add(part));
                Check(mockLlm.Requests==1 && chat.History.Count==2 &&
                    chat.History[0].Text=="What is the capital of France?" && chat.History[1].Text=="Paris." &&
                    string.Join(" ",spoken).Contains("Paris.") && Queued(folder).Length==1,
                    "ordinary local voice utterance clears pending fleet confirmation and falls through to the LLM");

                // (e) Active voice watcher surfaces incoming chat/dm/command_response, refreshes badge, respects mute.
                var incomingSpoken=new ConcurrentQueue<string>();
                chat.StartFleetWatch(session.Token,play:(part,v,u,ct)=>incomingSpoken.Enqueue(part),
                    initialBackoffMs:40,maxBackoffMs:160,livePollMs:60);
                Publish(Path.Combine(folder,"peers.json"),new[]{
                    Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Reviewing PR #7",repo="arcane-desktop",branch="feat/voice",owns=new[]{"src/VoicePanel.cs"},gpu="B70",updatedAt=now},status:"busy"),
                    Peer("ag_turind8_arcane","TurinD8 Arcane",new {task="Editing voice",repo="arcane-desktop",owns=new[]{"src/VoicePanel.cs"},updatedAt=now},status:"busy")
                });
                Mail(folder,"chat",new {text="Build is green"},from:"ag_cloud_coordinator",name:"AG Cloud Coordinator",to:"arcane_voice");
                string firstIncoming=null;
                for (int i=0;i<150 && !incomingSpoken.TryDequeue(out firstIncoming);i++) await Task.Delay(20);
                Check(firstIncoming=="AG Cloud Coordinator says: Build is green." &&
                    fleetLabel.Text=="1 conflict" && MessagesText(chat).Contains("Build is green"),
                    "incoming fleet DM during voice refreshes badge, posts transcript line and speaks aloud");

                // (f) Proactive blocker & completion alerts + rich dashboard peer info (repo, branch, locks, GPU).
                Publish(Path.Combine(folder,"peers.json"),new[]{
                    Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="Waiting on GPU lock",repo="arcane-desktop",branch="feat/voice",owns=new[]{"src/VoicePanel.cs"},gpu="B70",updatedAt=now},status:"blocked"),
                    Peer("ag_turind8_arcane","TurinD8 Arcane",new {task="Kernels verified",repo="arcane-engine",branch="main",owns=new[]{"src/ops.cpp"},updatedAt=now},status:"done")
                });
                var richSummary=chat.CurrentFleetSummary();
                Check(richSummary.NeedsAttention==1 && richSummary.Conflicts==0 &&
                    richSummary.Alerts.Any(a=>a.Contains("AG Cloud Coordinator is blocked") && a.Contains("GPU lock")) &&
                    richSummary.Completions.Any(c=>c.Contains("TurinD8 Arcane completed") && c.Contains("Kernels verified")) &&
                    richSummary.Peers.Any(p=>p.Contains("arcane-desktop@feat/voice") && p.Contains("locks: VoicePanel.cs") && p.Contains("GPU B70")),
                    "fleet summary surfaces remote peer blockers, completions, active repo/branch, locks and GPU");
                string blockedBtw=await chat.QuickStatus("/btw what's blocked?",null,CancellationToken.None);
                string peerBtw=await chat.QuickStatus("/btw how is cloud doing?",null,CancellationToken.None);
                string blockedSendBtw=await chat.QuickStatus("/btw tell cloud hi",null,CancellationToken.None);
                Check(blockedBtw.Contains("AG Cloud Coordinator is blocked") &&
                    peerBtw.Contains("AG Cloud Coordinator") && peerBtw.Contains("Waiting on GPU lock") &&
                    Queued(folder).Length==1,
                    "/btw read-only queries resolve fleet blockers and named peers without sending messages");

                // (g) Sidecar drop clears stuck conflict/attention badges -> Fleet reconnecting -> clean recovery.
                Session(folder,now,pid:0);
                bool sawReconnecting=false;
                for (int i=0;i<150;i++) {
                    if (fleetLabel.Text=="Fleet reconnecting" && attentionBanner.Visibility==Visibility.Collapsed && chat.NeedsAttentionCount==0) {
                        sawReconnecting=true; break;
                    }
                    await Task.Delay(20);
                }
                Check(sawReconnecting,"sidecar drop clears stuck attention banner and shows Fleet reconnecting badge");
                Session(folder,Now);
                Publish(Path.Combine(folder,"peers.json"),new[]{
                    Peer("ag_cloud_coordinator","AG Cloud Coordinator",new {task="All green",repo="arcane-desktop",updatedAt=Now},status:"idle"),
                    Peer("ag_turind8_arcane","TurinD8 Arcane",new {task="Idle",repo="arcane-engine",updatedAt=Now},status:"idle")
                });
                bool sawRecovered=false;
                for (int i=0;i<150;i++) {
                    if (fleetLabel.Text=="2 peers online" && attentionBanner.Visibility==Visibility.Collapsed) {
                        sawRecovered=true; break;
                    }
                    await Task.Delay(20);
                }
                Check(sawRecovered,"sidecar recovery restores calm peer count badge cleanly");

                input.SetMuted(true);
                Mail(folder,"command_response",new {requestId="r9",ok=true,result=new {summary="Kernels passed"}},
                    from:"ag_turind8_arcane",name:"TurinD8 Arcane",to:"arcane_voice");
                bool postedMuted=false;
                for (int i=0;i<150 && !(postedMuted=MessagesText(chat).Contains("Kernels passed"));i++) await Task.Delay(20);
                await Task.Delay(300);
                Check(postedMuted && incomingSpoken.IsEmpty && attentionBanner.Visibility==Visibility.Visible &&
                    ((TextBlock)chat.Window.FindName("VoiceAttentionText")).Text.Contains("Kernels passed"),
                    "incoming fleet command_response posts to chat view, surfaces completion banner and skips playback while muted");

                chat.StopFleetWatch();
                input.SetMuted(false);
                Mail(folder,"chat",new {text="After stop"},from:"ag_cloud_coordinator",name:"AG Cloud Coordinator");
                await Task.Delay(350);
                Check(incomingSpoken.IsEmpty && !MessagesText(chat).Contains("After stop"),
                    "stopping fleet watch cleanly halts incoming message announcements");
            } finally {
                session.Cancel();
                chat.StopFleetWatch();
                chat.Window.Close();
                lazyChat.Window.Close();
                server.Dispose();
            }
        }
    }
}
