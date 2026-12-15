using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    sealed class RemoteApp : HttpMessageHandler
    {
        public int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var input=Json.Read(await request.Content.ReadAsStringAsync());
            var method=Json.Str(input,"method");
            Count++;
            if (Count>1 && (request.Headers.GetValues("Mcp-Session-Id").Single()!="test" ||
                request.Headers.GetValues("MCP-Protocol-Version").Single()!="2025-06-18")) throw new Exception("Missing session");
            object result;
            if (method=="initialize") result=new {protocolVersion="2025-06-18",capabilities=new {tools=new {}}};
            else if (method=="notifications/initialized") return new HttpResponseMessage(HttpStatusCode.Accepted);
            else if (method=="tools/list") result=new {tools=new[]{new {name="lookup",description="Find a topic",inputSchema=new {type="object"}}}};
            else if (method=="tools/call") result=new {content=new[]{new {type="text",text="Arcane"}}};
            else throw new Exception("Unexpected RPC");
            string json=Json.Write(new {jsonrpc="2.0",id=Json.Get(input,"id"),result});
            var response=new HttpResponseMessage(HttpStatusCode.OK);
            if (Count==1) response.Headers.Add("Mcp-Session-Id","test");
            response.Content=method=="tools/list" ? new StringContent(": hello\n\ndata: "+json+"\n\n",Encoding.UTF8,"text/event-stream") :
                new StringContent(json,Encoding.UTF8,"application/json");
            return response;
        }
    }

    static async Task AppTests(ChatWindow chat)
    {
        var dialog=chat.AppLibrary();
        Snapshot(dialog,"apps",490,390);
        dialog.Close();
        var app=AppProfile.Parse("Demo","https://example.test/mcp");
        var mock=new RemoteApp();
        using (var client=new AppConnection(app,mock)) {
            await client.Discover(CancellationToken.None);
            var ranked=AppGuide.Ranked(client.Tools,"lookup an app");
            var review=chat.ReviewApp(app,client,ranked,"lookup","{}",(k,v)=>{throw new Exception();});
            Snapshot(review,"review",490,505);
            review.Close();
            Check(mock.Count==3 && ranked.Single()=="lookup","MCP discovers via HTTP events without running tools on dismiss");
            Check(await client.Call("lookup",Json.Read("{}"),CancellationToken.None)=="Arcane" && mock.Count==4,"MCP initialized session accepts one approved call");
            try { await client.Call("unknown",new {},CancellationToken.None); throw new Exception(); }
            catch (ArgumentException) {Check(mock.Count==4,"MCP rejects invented tools");}
        }
        foreach (string bad in new[]{"http://example.test/mcp","https://example.test/mcp?key=x","https://user@example.test","{\"mcpServers\":{}}"}) {
            try {AppProfile.Parse("Demo",bad);throw new Exception("accepted invalid app");} catch (ArgumentException) {}
        }
        Check(AppGuide.Requests("Check SSNapp status",AppGuide.Social) && !AppGuide.Requests("What is SSNapp?",AppGuide.Social) &&
            AppGuide.Mentions("Show Social Stream Ninja status",AppGuide.Social) && !AppGuide.Mentions("xssapp",AppGuide.Social) &&
            AppGuide.Quick("Check SSNapp status")=="ssapp_get_status" && AppGuide.Quick("Stop all sources")==null,"app mention routing and SSNapp read shortcuts");
    }

    static async Task SocialApp(string node,string script,string engine=null,string model=null)
    {
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try {
            string endpoint="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port;
            var fixture=Task.Run(async ()=>{
                var routes=new[]{"capabilities","status"};
                foreach (string route in engine==null ? routes : routes.Concat(routes)) {
                    using (var c=await server.AcceptTcpClientAsync())
                    using (var reader=new StreamReader(c.GetStream())) {
                        if (!(await reader.ReadLineAsync()).StartsWith("GET /api/v1/"+route+" ")) throw new Exception("Wrong route");
                        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) {}
                        string json="{\"ok\":true,\"payload\":{\"message\":\"fixture-ready\"}}";
                        var bytes=Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "+json.Length+"\r\n\r\n"+json);
                        await c.GetStream().WriteAsync(bytes,0,bytes.Length);
                    }
                }
            });
            var setup=Json.Write(new {mcpServers=new {social=new {command=node,args=new[]{script},env=new {SSAPP_CONTROL_URL=endpoint}}}});
            var app=AppProfile.Parse(AppGuide.Social,setup);
            var clock=Stopwatch.StartNew();
            using (var client=new AppConnection(app)) {
                await client.Discover(CancellationToken.None);
                var result=await client.Call("ssapp_get_status",Json.Read("{}"),CancellationToken.None);
                Check(result.Contains("fixture-ready"),"SSNapp real adapter + simulated control API, "+client.Tools.Count+" tools, status in "+clock.ElapsedMilliseconds+"ms");
            }
            if (engine!=null) {
                string file=Path.GetFullPath("build/app-"+Guid.NewGuid()+".txt");
                var chat=new ChatWindow(new Preferences(file,@"Software\ArcaneNoInstallTest"){Engine=engine});
                var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
                bool approved=false;
                try {
                    await chat.OpenModel(model);
                    chat.EnableApp(app);
                    timer.Tick+=(_,e)=>{
                        var review=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Use SSNapp?" && w.IsVisible);
                        if (review==null) return;
                        timer.Stop();
                        var body=(StackPanel)((ScrollViewer)review.Content).Content;
                        Snapshot(review,"ssnapp",490,390);
                        if ((string)body.Children.OfType<ComboBox>().Single().SelectedItem!="ssapp_get_status") {review.Close();return;}
                        approved=true;
                        body.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single(b=>(string)b.Content=="Run once")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    timer.Start();
                    string prompt="Check SSNapp status. What is the exact message field?";
                    chat.Prompt.Text=prompt;
                    await chat.Send();
                    Check(approved && chat.History.Count==2 && chat.History[0].Text==prompt && chat.History[1].Text.Length>0,
                        "SSNapp mention, review and native response without storing the tool payload");
                    Console.WriteLine(chat.History[1].Text.Substring(0,Math.Min(140,chat.History[1].Text.Length)));
                } finally {timer.Stop(); chat.Window.Close();File.Delete(file);}
            }
            if (await Task.WhenAny(fixture,Task.Delay(3000))!=fixture) throw new Exception("Control fixture did not receive expected calls");
            await fixture;
        } finally {server.Stop();}
    }
}
