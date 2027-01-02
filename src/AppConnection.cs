using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class AppProfile
    {
        public string Name {get;set;}
        public string Setup {get;set;}
        internal bool Remember, TrustedReads;
        internal EventPosition ReadPosition;
        internal string Program, Control;
        internal string[] Arguments;
        internal Uri Url;
        internal string Target => Url?.AbsoluteUri ?? (Program==null ? "Paste the setup from SSNapp." :
            Program+"\n"+Json.Write(Arguments)+(Control==null ? "" : "\n"+Control));
        internal static Uri Endpoint(string value)
        {
            if (!Uri.TryCreate(value,UriKind.Absolute,out Uri uri) || uri.UserInfo!="" || uri.Query!="" ||
                uri.Fragment!="" || !(uri.Scheme=="https" || (uri.Scheme=="http" && uri.IsLoopback)))
                throw new ArgumentException("Use an HTTPS or local HTTP address without credentials, query or fragment.");
            return uri;
        }

        internal static AppProfile Parse(string label,string setup)
        {
            string name=label.Trim();
            if (!Regex.IsMatch(name,@"^[\p{L}\d][\p{L}\d ._-]{1,39}$"))
                throw new ArgumentException("Choose a short app name with 2 to 40 letters, numbers, dots, spaces or dashes.");
            var profile=new AppProfile {Name=name,Setup=setup.Trim()};
            if (profile.Setup.Length>16384) throw new ArgumentException("This setup is too long.");
            if (!profile.Setup.StartsWith("{")) { profile.Url=Endpoint(profile.Setup); return profile; }
            var entries=Json.Map(Json.Get(Json.Read(profile.Setup),"mcpServers"));
            if (entries.Count!=1) throw new ArgumentException("Paste one MCP server at a time.");
            var spec=Json.Map(entries.First().Value);
            if (spec.Keys.Except(new[]{"url","command","args","env","type"}).Any())
                throw new ArgumentException("Use an MCP URL or an executable and arguments. Extra settings aren't supported.");
            if (Json.Str(spec,"url") is string url) { profile.Url=Endpoint(url); return profile; }
            var program=Json.Str(spec,"command");
            if (program==null || program.Any(char.IsControl) || program.IndexOf(':',2)>=0 ||
                !Regex.IsMatch(program,@"^[A-Za-z]:[\\/]") ||
                !program.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(program))
                throw new ArgumentException("Choose a trusted, installed .exe using its full local path.");
            profile.Program=Path.GetFullPath(program);
            var args=Json.Get(spec,"args") ?? Array.Empty<object>();
            if (!(args is object[] items) || items.Any(x=>!(x is string s) || s.IndexOfAny(new[]{'\r','\n','\0'})>=0))
                throw new ArgumentException("Use an array of text arguments.");
            profile.Arguments=items.Cast<string>().ToArray();
            if (Json.Get(spec,"env") is object env) {
                var vars=Json.Map(env);
                if (vars.Keys.Any(k=>k!="SSAPP_CONTROL_URL")) throw new ArgumentException("Only SSNapp's local control URL is supported.");
                if (vars.Count>0) {
                    var control=Endpoint(Json.Str(vars,"SSAPP_CONTROL_URL"));
                    if (!control.IsLoopback) throw new ArgumentException("Use SSNapp on this computer.");
                    profile.Control=control.AbsoluteUri.TrimEnd('/');
                }
            }
            return profile;
        }
    }

    // One client per interaction. Nothing runs during ordinary chat, including discovery.
    internal sealed class AppConnection : IDisposable
    {
        const string Version="2025-06-18";
        const int MaxChars=1024*1024;
        readonly AppProfile profile;
        readonly HttpClient http;
        Process child;
        string session;
        int sequence;
        bool disposed;
        internal readonly Dictionary<string,object> Tools=new Dictionary<string,object>();

        internal AppConnection(AppProfile profile,HttpMessageHandler handler=null)
        {
            this.profile=profile;
            if (profile.Url!=null) http=new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect=false,UseCookies=false,UseProxy=false
            });
        }

        internal static string Quote(string value) => "\""+Regex.Replace(value,@"(\\*)(""|$)",m=>
            new string('\\',m.Groups[1].Length*2)+(m.Groups[2].Length==0 ? "" : "\\\""))+"\"";

        // .NET Framework writes the console encoding's byte order mark to a child
        // as soon as Process.Start redirects its input. In a UTF-8 console that
        // mark would arrive in front of the first line. Call before every start.
        internal static void PlainInput()
        {
            if (Console.InputEncoding.CodePage==65001 && Console.InputEncoding.GetPreamble().Length!=0)
                Console.InputEncoding=new UTF8Encoding(false);
        }

        internal async Task Discover(CancellationToken token)
        {
            if (disposed) throw new ObjectDisposedException(nameof(AppConnection));
            token.ThrowIfCancellationRequested();
            if (http==null) {
                if (child!=null) throw new InvalidOperationException("Already connected.");
                var start=new ProcessStartInfo {
                    FileName=profile.Program, Arguments=string.Join(" ",profile.Arguments.Select(Quote)),
                    WorkingDirectory=Path.GetDirectoryName(profile.Program),UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    StandardOutputEncoding=Encoding.UTF8
                };
                if (profile.Control!=null) start.EnvironmentVariables["SSAPP_CONTROL_URL"]=profile.Control;
                PlainInput();
                child=Process.Start(start);
                if (child==null) throw new IOException("Could not start this app.");
                child.BeginErrorReadLine();
            }
            var result=await Send("initialize",new {protocolVersion=Version,capabilities=new {},
                clientInfo=new {name="Arcane Desktop",version=typeof(AppConnection).Assembly.GetName().Version.ToString()}},token);
            if (Json.Str(result,"protocolVersion")!=Version || Json.Get(Json.Get(result,"capabilities"),"tools")==null)
                throw new IOException("This app needs MCP 2025-06-18 with tools.");
            await Send("notifications/initialized",new {},token,true);
            string cursor=null;
            for (int page=0;page<8;page++) {
                var list=await Send("tools/list",cursor==null ? (object)new {} : new {cursor},token);
                foreach (var tool in Json.Get(list,"tools") as object[] ?? Array.Empty<object>()) {
                    var name=Json.Str(tool,"name");
                    if (name!=null && Regex.IsMatch(name,@"^[\w.-]{1,128}$") && Tools.Count<512 && !Tools.ContainsKey(name))
                        Tools.Add(name,tool);
                }
                cursor=Json.Str(list,"nextCursor");
                if (string.IsNullOrEmpty(cursor)) break;
            }
            if (Tools.Count==0) throw new IOException("No tools found in this app.");
        }

        internal async Task<string> Call(string name,object arguments,CancellationToken token)
        {
            if (!Tools.ContainsKey(name)) throw new ArgumentException("Choose a listed tool.");
            var result=await Send("tools/call",new {name,arguments=Json.Map(arguments)},token);
            return TextResult(result);
        }

        // Receipts need the full structured result, never the shortened text intended for a model.
        internal async Task<object> Ninja(string name,object arguments,CancellationToken token)
        {
            if (http!=null || !Tools.ContainsKey(name) || (name!="p2p_status" && name!="p2p_peers" &&
                name!="p2p_handoff" && name!="p2p_receipt")) throw new IOException("Unsupported Ninja operation.");
            var result=await Send("tools/call",new {name,arguments},token);
            if (Json.Flag(result,"isError")) throw new IOException("Ninja could not complete this request.");
            return Json.Map(Json.Get(result,"structuredContent"));
        }

        internal async Task<EventPage> Events(long afterId,int limit,bool wait,CancellationToken token)
        {
            string name=wait ? "ssapp_wait_for_source_events" : "ssapp_get_recent_source_events";
            if (profile.Name!=AppGuide.Social || !Tools.TryGetValue(name,out var tool) || !AppStep.ReadOnly(tool))
                throw new ArgumentException("This version of SSNapp needs read-only event support.");
            object arguments=wait ? (object)new {afterId,limit,timeoutMs=15000} : new {afterId,limit};
            var result=await Send("tools/call",new {name,arguments},token);
            if (Json.Flag(result,"isError")) TextResult(result);
            return new EventPage(Json.Get(Json.Get(result,"structuredContent"),"result"));
        }

        internal async Task<string> RecentChat(bool since,CancellationToken token)
        {
            var head=await Events(0,1,false,token);
            long after=head.Start(profile.ReadPosition,since);
            if (head.Latest==after) {
                profile.ReadPosition=new EventPosition(head.Instance,head.Latest);
                return "No new messages were captured.";
            }
            var page=await Events(after,12,false,token);
            if (head.Instance!=page.Instance || page.Latest<head.Latest) throw new IOException("SSNapp restarted. Check chat again.");
            var messages=RecentMessages(page.Data);
            profile.ReadPosition=new EventPosition(page.Instance,page.Cursor);
            return (page.Lost ? "Older messages expired. " : "")+messages+(page.More ? " More events are available." : "");
        }

        internal static string RecentMessages(object page)
        {
            if (!(Json.Get(page,"events") is object[] events)) throw new IOException("SSNapp did not return recent events.");
            var messages=events.Reverse().Select(e=>Json.Get(e,"data")).Select(d=>new {
                author=EventPage.Clean(Json.Str(d,"chatname"),36),message=EventPage.Message(d)
            }).Where(m=>!string.IsNullOrWhiteSpace(m.message)).Take(12).ToArray();
            return messages.Length==0 ? "No chat messages in the latest captured events." : Json.Write(messages);
        }

        static string TextResult(object result)
        {
            var parts=Json.Get(result,"content") as object[] ?? Array.Empty<object>();
            string value=string.Join("\n",parts.Where(p=>Json.Str(p,"type")=="text").Select(p=>Json.Str(p,"text")));
            if (value.Length==0 && Json.Get(result,"structuredContent") is object data) value=Json.Write(data);
            if (Json.Flag(result,"isError")) throw new ArgumentException("The app reported a problem. "+value.Substring(0,Math.Min(500,value.Length)));
            if (value.Length==0) throw new ArgumentException("The app returned no text. Check the app before trying again.");
            return value.Length<=3200 ? value : value.Substring(0,3200)+"\n[truncated]";
        }

        async Task<object> Send(string method,object parameters,CancellationToken token,bool notify=false)
        {
            token.ThrowIfCancellationRequested();
            int id=++sequence;
            var request=new Dictionary<string,object>{{"jsonrpc","2.0"},{"method",method},{"params",parameters}};
            if (!notify) request.Add("id",id);
            string json=Json.Write(request);
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(method=="tools/call" ? 35000 : 12000);
                var stop=timeout.Token;
                if (http==null) {
                    using (stop.Register(Kill)) {
                        var bytes=Encoding.UTF8.GetBytes(json+"\n");
                        await child.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length,stop);
                        await child.StandardInput.BaseStream.FlushAsync(stop);
                        return notify ? null : await Receive(child.StandardOutput,"stdio",id,stop);
                    }
                }
                using (var message=new HttpRequestMessage(HttpMethod.Post,profile.Url)) {
                    message.Headers.Add("Accept","application/json, text/event-stream");
                    if (method!="initialize") message.Headers.Add("MCP-Protocol-Version",Version);
                    if (session!=null) message.Headers.Add("Mcp-Session-Id",session);
                    message.Content=new StringContent(json,Encoding.UTF8,"application/json");
                    using (var response=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,stop))
                    using (stop.Register(response.Dispose)) {
                        response.EnsureSuccessStatusCode();
                        if (method=="initialize" && response.Headers.TryGetValues("Mcp-Session-Id",out var values)) {
                            var list=values.Take(2).ToList();
                            if (list.Count!=1 || !ValidSessionId(list[0]))
                                throw new IOException("Invalid MCP session header.");
                            session=list[0];
                        }
                        if (notify) return null;
                        var type=response.Content.Headers.ContentType?.MediaType;
                        if (type!="application/json" && type!="text/event-stream")
                            throw new IOException("Expected an MCP JSON or event stream response.");
                        using (var reader=new StreamReader(await response.Content.ReadAsStreamAsync(),Encoding.UTF8))
                            return await Receive(reader,type,id,stop);
                    }
                }
            }
        }

        static bool ValidSessionId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length>256) return false;
            for (int i=0;i<value.Length;i++) {
                char c=value[i];
                if (c<0x21 || c>0x7E) return false;
            }
            return true;
        }

        static async Task<object> Receive(TextReader reader,string type,int id,CancellationToken stop)
        {
            var buffer=new char[4096];
            var line=new StringBuilder();
            var data=new StringBuilder();
            int total=0;
            while (true) {
                stop.ThrowIfCancellationRequested();
                int count;
                try { count=await reader.ReadAsync(buffer,0,buffer.Length); }
                catch (ObjectDisposedException) when (stop.IsCancellationRequested) {
                    stop.ThrowIfCancellationRequested();
                    throw;
                } catch (IOException) when (stop.IsCancellationRequested) {
                    stop.ThrowIfCancellationRequested();
                    throw;
                }
                if ((total+=count)>MaxChars) throw new IOException("App reply is too large.");
                if (type=="application/json") {
                    if (count==0) return Result(data.ToString(),id) ?? throw new IOException("Unexpected app reply.");
                    data.Append(buffer,0,count);
                    continue;
                }
                if (count==0) {
                    if (line.Length>0) {
                        string trailing=line.ToString();
                        line.Clear();
                        if (type=="text/event-stream") {
                            if (trailing.StartsWith("data:",StringComparison.Ordinal)) data.AppendLine(trailing.Substring(5));
                        } else if (!string.IsNullOrWhiteSpace(trailing)) {
                            var answer=Result(trailing,id);
                            if (answer!=null) return answer;
                        }
                    }
                    if (type=="text/event-stream" && data.Length>0) {
                        string pendingEvent=data.ToString();
                        data.Clear();
                        if (!string.IsNullOrWhiteSpace(pendingEvent)) {
                            var answer=Result(pendingEvent,id);
                            if (answer!=null) return answer;
                        }
                    }
                    throw new IOException("The app closed before answering.");
                }
                for (int i=0;i<count;i++) {
                    if (buffer[i]!='\n') { if (buffer[i]!='\r') line.Append(buffer[i]); continue; }
                    string value=line.ToString();
                    line.Clear();
                    if (type=="text/event-stream") {
                        if (value.StartsWith("data:",StringComparison.Ordinal)) data.AppendLine(value.Substring(5));
                        if (value.Length!=0) continue;
                        value=data.ToString();
                        data.Clear();
                    }
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    var answer=Result(value,id);
                    if (answer!=null) return answer;
                }
            }
        }

        static object Result(string json,int id)
        {
            var response=Json.Map(Json.Read(json));
            if (!Equals(Json.Get(response,"id"),id) || response.ContainsKey("method")) return null;
            if (response.ContainsKey("error")) throw new IOException(Json.Str(response["error"],"message") ?? "App request failed.");
            return Json.Get(response,"result") ?? throw new IOException("Missing app result.");
        }

        void Kill() { try { if (child!=null && !child.HasExited) child.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} }
        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            http?.Dispose();
            var proc=child;
            child=null;
            if (proc==null) return;
            try { proc.StandardInput.Close(); }
            catch (IOException) {}
            catch (InvalidOperationException) {}
            finally {
                try { if (!proc.HasExited) proc.Kill(); }
                catch (InvalidOperationException) {}
                catch (System.ComponentModel.Win32Exception) {}
                proc.Dispose();
            }
        }
    }
}
