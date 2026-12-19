using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArcaneDesktop;

internal static class ControlPreviewTests
{
    static readonly Dictionary<int,string> Labels=new Dictionary<int,string>{{97001,"   Captions "},{97003,"Remember"}};

    static void Check(bool ok,string test)
    {
        if (!ok) throw new Exception("Control preview failed "+test);
    }

    static string ReadRequest(NetworkStream stream,string path)
    {
        stream.ReadTimeout=3000;
        var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
        Check(reader.ReadLine()==path+" HTTP/1.1","unexpected route");
        int length=0;
        string header;
        while ((header=reader.ReadLine())!="") {
            string name=header.Split(':')[0].ToLowerInvariant();
            if (name=="content-length") length=int.Parse(header.Split(':')[1]);
            if (name=="expect") Write(stream,"HTTP/1.1 100 Continue\r\n\r\n");
            Check(!new[]{"cookie","authorization","x-ctx-session","x-arcane-session"}.Contains(name),"ambient credentials");
        }
        Check(length<=8192,"payload size");
        var body=new char[length];
        Check(reader.ReadBlock(body,0,length)==length,"truncated request");
        return new string(body);
    }

    static void Write(NetworkStream stream,string text)
    {
        var bytes=Encoding.ASCII.GetBytes(text);
        stream.Write(bytes,0,bytes.Length);
    }

    static void CheckPayload(string text,string model)
    {
        var body=Json.Map(Json.Read(text));
        var messages=(object[])body["messages"];
        Check(messages.Length==2 && Json.Str(messages[0],"role")=="system" && Json.Str(messages[1],"role")=="user" &&
            Equals(body["model"],model) && Equals(body["stream"],true) && !body.ContainsKey("tools") &&
            !text.Contains("97001") && !text.Contains("97003"),"isolated messages");
        var data=Json.Map(Json.Read(Json.Str(messages[1],"content")));
        var labels=Json.Map(data["candidates"]);
        Check(data.Count==2 && Equals(data["request"],"Find captions") && labels.Count==2 &&
            Equals(labels["a"],"Captions") && Equals(labels["b"],"Remember"),"only reviewed text");
        var format=Json.Get(body["response_format"],"json_schema");
        var schema=Json.Get(format,"schema");
        var choices=Json.Get(Json.Get(Json.Get(schema,"properties"),"choice"),"enum") as object[];
        Check(Equals(Json.Get(format,"strict"),true) && Equals(Json.Get(schema,"additionalProperties"),false) &&
            choices.SequenceEqual(new[]{"a","b","none"}),"constrained candidates");
    }

    static string Events(string mode)
    {
        string Event(object delta,string finish=null) => "data: "+Json.Write(new {
            id="fixture-id",model=mode=="wrong-model" ? "other" : "fixture",@object="chat.completion.chunk",
            choices=new[]{new {index=0,delta,finish_reason=finish}}
        })+"\n\n";
        string content=mode=="abstain" ? "\"none\"}" : mode=="extra" ? "\"a\",\"private\":true}" :
            mode=="duplicate" ? "\"a\",\"choice\":\"a\"}" : mode=="unknown" ? "\"l\"}" : "\"a\"}";
        return Event(new {content="{\"choice\":"})+Event(new {content})+
            (mode=="tools" ? Event(new {tool_calls=new object[0]}) : "")+
            (mode=="missing-stop" ? "" : Event(new {},mode=="truncated" ? "length" : "stop"))+
            (mode=="missing-done" ? "" : "data: [DONE]\n\n");
    }

    static async Task InvalidInput(string endpoint)
    {
        foreach (var labels in new[]{new Dictionary<int,string>(),new Dictionary<int,string>{{0,"Name"}},
            new Dictionary<int,string>{{1," "}},new Dictionary<int,string>{{1,new string('x',161)}},
            Enumerable.Range(1,13).ToDictionary(i=>i,i=>i.ToString())}) {
            try { await ControlPreview.ChooseAsync(endpoint,"fixture","test",labels,CancellationToken.None); }
            catch (ArgumentException) { continue; }
            throw new Exception("Invalid preview labels accepted");
        }
        try { await ControlPreview.ChooseAsync(endpoint,"fixture","test",Labels,new CancellationToken(true)); }
        catch (OperationCanceledException) { return; }
        throw new Exception("A cancelled preview started");
    }

    static async Task Exercise(string mode)
    {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using (var stop=new CancellationTokenSource()) {
            try {
                string endpoint="http://"+listener.LocalEndpoint;
                if (mode=="direct") {
                    await InvalidInput(endpoint);
                    Check(!listener.Pending(),"sent before validation");
                }
                bool routed=mode=="routed" || mode=="wrong-slot" || mode=="missing-route";
                string model=routed ? "planner" : "fixture";
                var work=ControlPreview.ChooseAsync(" "+endpoint+" "," "+model+" "," Find captions ",Labels,stop.Token);
                int steps=mode=="missing" || mode=="redirect" ? 1 : mode=="unsupported" ? 2 : 3;
                for (int i=0;i<steps;i++) {
                    var next=listener.AcceptTcpClientAsync();
                    Check(await Task.WhenAny(next,work,Task.Delay(3500))==next,mode+" connection "+i);
                    using (var client=await next)
                    using (var stream=client.GetStream()) {
                        string route=i==0 ? "GET /v1/models" : i==1 ?
                            "GET /health"+(routed ? "?model=planner" : "") : "POST /v1/chat/completions";
                        string payload=ReadRequest(stream,route);
                        string body,type="application/json",status="200 OK",headers="";
                        if (i==0) {
                            var ids=routed ? new[]{"planner","fixture"} : new[]{mode=="missing" ? "other" : "fixture"};
                            body=Json.Write(new {data=ids.Select(id=>new {id,owned_by=routed ? "b70:test" : "local"}).ToArray()});
                            if (mode=="redirect") { status="302 Found"; headers="Location: "+endpoint+"/elsewhere\r\n"; }
                        } else if (i==1) {
                            body=Json.Write(new {status="ready",model="fixture",arch="test",max_context=4096,
                                client_capabilities=new {chat=true,json_schema=mode!="unsupported"}});
                        } else {
                            CheckPayload(payload,model);
                            type="text/event-stream";
                            body=Events(mode);
                            if (mode=="admission" || mode=="busy") status="503 Unavailable";
                            if (mode=="admission") headers="X-Arcane-Admission: rejected\r\n";
                            if (mode=="malformed") body="data: {private\n\n"+body;
                            if (mode=="duplicate-stop") body=body.Replace("\"finish_reason\":\"stop\"",
                                "\"finish_reason\":\"length\",\"finish_reason\":\"stop\"");
                            if (mode=="oversize") body=new string(' ',65537);
                            if (mode=="disconnect") break;
                        }
                        if (routed && i>0 && !(i==2 && mode=="missing-route"))
                            headers="X-B70-Model: fixture\r\nX-B70-Slot: "+(i==2 && mode=="wrong-slot" ? "other" : model)+"\r\n";
                        int length=body.Length+(mode=="short-body" && i==2 ? 20 : 0);
                        Write(stream,"HTTP/1.1 "+status+"\r\nContent-Type: "+type+"\r\n"+headers+
                            "Connection: close\r\nContent-Length: "+length+"\r\n\r\n");
                        if (mode=="cancel" && i==2) {
                            Write(stream,body.Substring(0,body.Length/2));
                            stop.Cancel();
                            Check(await Task.WhenAny(work,Task.Delay(2000))==work,"cancel pending stream");
                        } else if (mode!="oversize" || i!=2) Write(stream,body);
                    }
                }
                try {
                    int? result=await work;
                    Check(mode=="abstain" ? !result.HasValue :
                        (mode=="direct" || mode=="routed") && result==97001,mode+" accepted");
                } catch (OperationCanceledException) when (mode=="cancel") { }
                catch (IOException ex) {
                    Check(!new[]{"direct","routed","abstain","cancel"}.Contains(mode) &&
                        ex.Message.Contains("queue")==(mode=="admission") && !ex.ToString().Contains("private"),mode+" failure");
                }
                Check(!listener.Pending(),mode+" retried");
            } finally {
                stop.Cancel();
                listener.Stop();
            }
        }
    }

    internal static Task Run() => Task.Run(async ()=>{
        foreach (string invalid in new[]{"http://localhost:1","http://127.0.0.1:0","http://127.0.0.1:65536",
            "http://127.0.0.1:1/health","http://127.0.0.1:1?x","http://127.0.0.1:1#x","http://user@127.0.0.1:1"}) {
            try { await ControlPreview.ChooseAsync(invalid,"fixture","test",Labels,CancellationToken.None); }
            catch (ArgumentException) { continue; }
            throw new Exception("Unexpected preview endpoint accepted");
        }
        foreach (string mode in new[]{"direct","routed","abstain","missing","unsupported","wrong-slot","missing-route",
            "wrong-model","admission","busy","malformed","oversize","disconnect","truncated","missing-stop",
            "missing-done","tools","extra","duplicate","unknown","cancel","duplicate-stop","redirect","short-body"})
            await Exercise(mode);
        Console.WriteLine("PASS local preview route, completion, allowed IDs, admission, disconnect and cancellation");
    });
}
