using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArcaneDesktop;

internal static class ControlNavigatorModel
{
    const string Goal="Use Studio as my profile, turn on updates and continue.";
    const string Rows="[[1,\"textbox\",\"Profile name\"],[2,\"checkbox\",\"Updates\",\"off\"],[3,\"button\",\"Next\"]]";
    const string Plan="1 fill Studio\n2 on\n3 activate";

    internal sealed class Handler : HttpMessageHandler
    {
        internal int Calls;
        internal string Body,Path;
        internal bool Session;
        internal HttpResponseMessage Reply;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            Path=request.Method+" "+request.RequestUri.AbsoluteUri;
            Session=request.Headers.Contains("X-Ctx-Session") || request.Headers.Contains("X-Arcane-Session");
            Body=await request.Content.ReadAsStringAsync();
            if (Reply==null) throw new HttpRequestException("private diagnostic");
            return Reply;
        }
    }

    sealed class PausedBody : MemoryStream
    {
        internal readonly TaskCompletionSource<bool> Reading=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly TaskCompletionSource<int> finish=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)
        {
            Reading.TrySetResult(true);
            return finish.Task; // Simulate a Framework stream that ignores the token.
        }
        protected override void Dispose(bool disposing)
        {
            finish.TrySetCanceled();
            base.Dispose(disposing);
        }
    }

    static void Check(bool condition,string message)
    {
        if (!condition) throw new Exception("Control planner "+message);
    }

    internal static string Answer(string content=Plan) => Json.Write(new {
        choices=new[]{new {index=0,finish_reason="stop",message=new {role="assistant",content}}}
    });
    internal static HttpResponseMessage Reply(string body,HttpStatusCode status=HttpStatusCode.OK) =>
        new HttpResponseMessage(status){Content=new StringContent(body,Encoding.UTF8,"application/json")};

    static async Task Request(bool hosted)
    {
        string usage=hosted?"\"usage\":{\"prompt_tokens\":45,\"completion_tokens\":11,\"completion_tokens_details\":{\"reasoning_tokens\":7}},":"";
        var handler=new Handler { Reply=Reply(Answer().Insert(1,usage+"\n  \"id\": \"fixture: \\\"quoted\\\" \\\\path\", ")) };
        string url=hosted ? "https://api.openai.com" : "http://127.0.0.1:8099/proxy";
        using (var server=new ArcaneServer(url+"/v1",handler,compatible:true) {
            Model=hosted ? "gpt-6-luna" : "fixture",Session="private history",CanResume=true,
            Restored=19,Status="prior generation"
        }) {
            server.Caps.PromptTokens=91;
            bool metered=false;
            server.ControlUsage=(ms,input,output,reasoning)=>metered=ms>=0 && (hosted ?
                input==45 && output==11 && reasoning==7 : input==null && output==null && reasoning==null);
            var result=await server.PlanControlsAsync(Goal,Rows,CancellationToken.None);
            Check(metered,"optional timing and token counts");
            Check(handler.Calls==1 && handler.Path=="POST "+url+"/v1/chat/completions" && result==Plan,"route");
            var body=Json.Map(Json.Read(handler.Body));
            Check(!body.ContainsKey("reasoning_effort"),"keep the planner's normal reasoning setting");
            Check(Equals(body["model"],server.Model) && Equals(body["stream"],false) &&
                body[hosted ? "max_completion_tokens" : "max_tokens"] is int limit && limit>0 &&
                !body.ContainsKey(hosted ? "max_tokens" : "max_completion_tokens"),"limits");
            var messages=(object[])body["messages"];
            var data=Json.Map(Json.Read(Json.Str(messages[1],"content")));
            Check(!handler.Session && !handler.Body.Contains("private history") && !body.ContainsKey("tools") &&
                messages.Length==2 && Json.Str(messages[0],"role")=="system" && Json.Str(messages[1],"role")=="user" &&
                data.Count==2 && Equals(data["task"],Goal) && Json.Write(data["controls"])==Rows &&
                server.Session=="private history" && server.Status=="prior generation" && server.Caps.PromptTokens==91 &&
                server.Restored==19,"isolation");
        }
    }

    static async Task Disclosure(string task,string rows,bool paired,bool expected)
    {
        var handler=new Handler {Reply=Reply(Answer("none"))};
        using (var server=new ArcaneServer("http://127.0.0.1:8099",handler){Model="fixture"}) {
            await server.PlanControlsAsync(task,rows,CancellationToken.None,Array.Empty<string>(),paired);
            var messages=(object[])Json.Get(Json.Read(handler.Body),"messages");
            Check(Json.Str(messages[0],"content").Contains("reveal hidden options")==expected &&
                Json.Str(Json.Read(Json.Str(messages[1],"content")),"task")==task,"disclosure hint scope");
        }
    }

    static async Task Reject(HttpResponseMessage response)
    {
        var handler=new Handler {Reply=response};
        using (var server=new ArcaneServer("http://127.0.0.1:8099",handler){ Model="fixture" }) {
            try { await server.PlanControlsAsync(Goal,Rows,CancellationToken.None); }
            catch (IOException error) {
                Check(handler.Calls==1 && error.InnerException==null && !error.Message.Contains("private"),"private failure or retry");
                return;
            }
            throw new Exception("Control planner accepted an invalid response");
        }
    }

    internal static async Task Run()
    {
        await LocalControlTests.Run();
        await Request(true);
        await Request(false);
        await Disclosure("Show the update options",Rows,false,true);
        await Disclosure("Show the update options",Rows,true,false);
        await Disclosure("Show the update options","[[1,\"button\",\"More\"]]",false,false);
        await Disclosure(Goal,Rows,false,false);
        string answer=Answer();
        await Reject(null);
        await Reject(Reply("private error",HttpStatusCode.BadRequest));
        foreach (var body in new[]{"{private",new string(' ',65537),Answer(""),Answer(new string('x',1025)),
            answer.Replace("\"stop\"","\"length\""),answer.Replace("\"stop\"","\"content_filter\""),
            answer.Replace("\"assistant\"","\"user\""),answer.Insert(1,"\"error\":\"private\","),
            answer.Replace("\"finish_reason\":","\"finish_reason\":\"length\",\"finish_reason\":"),
            answer.Replace("\"content\":","\"content\":\"private\",\"content\":"),
            answer.Replace("\"content\":","\"refusal\":\"private\",\"content\":"),
            answer.Replace("\"content\":","\"tool_calls\":[{}],\"content\":")})
            await Reject(Reply(body));
        var paused=new PausedBody();
        var content=new StreamContent(paused);
        content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var handler=new Handler {Reply=new HttpResponseMessage(HttpStatusCode.OK) { Content=content }};
        using (var server=new ArcaneServer("http://127.0.0.1:8099",handler){Model="fixture",Keeper=true})
        using (var stop=new CancellationTokenSource()) {
            try { await server.PlanControlsAsync(Goal,Rows,stop.Token); throw new Exception("Allowed ctxkeeper"); }
            catch (InvalidOperationException) { }
            server.Keeper=false;
            try { await server.PlanControlsAsync(Goal,Rows,new CancellationToken(true)); throw new Exception("Ignored Stop"); }
            catch (OperationCanceledException) { }
            Check(handler.Calls==0,"sent after cancellation or to ctxkeeper");
            var work=server.PlanControlsAsync(Goal,Rows,stop.Token);
            Check(await Task.WhenAny(paused.Reading.Task,work,Task.Delay(3000))==paused.Reading.Task,"waiting for body");
            stop.Cancel();
            Check(await Task.WhenAny(work,Task.Delay(2000))==work,"waiting after Stop");
            try { await work; throw new Exception("Accepted a cancelled reply"); }
            catch (OperationCanceledException) { }
        }
        Console.WriteLine("PASS one isolated control planning call, OpenAI and compatible limits, malformed replies and Stop");
    }
}
