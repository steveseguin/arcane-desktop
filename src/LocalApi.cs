using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class ChatRequest
    {
        internal readonly List<Turn> Turns = new List<Turn>();
        internal readonly int Limit;
        internal readonly string Model;
        internal Action<string> Delta;
        internal int PromptTokens, CompletionTokens;
        internal string Answer, Reason;

        internal ChatRequest(object body, string model)
        {
            if (model == null) throw new ServiceError(503,"Load a local chat model in Desktop first.");
            Model = model;
            var requested = Json.Str(body,"model");
            if (!string.IsNullOrEmpty(requested) && requested != model && requested != "local")
                throw new ServiceError(404,"The requested model is not selected.");
            if (!(Json.Get(body,"messages") is object[] messages) || messages.Length == 0 || messages.Length > 256)
                throw new ServiceError(400,"Provide up to 256 text messages.");
            foreach (var message in messages) {
                string role = Json.Str(message,"role"), text = Json.Str(message,"content");
                if ((role != "user" && role != "assistant" && !(role == "system" && Turns.Count == 0)) ||
                    string.IsNullOrWhiteSpace(text)) throw new ServiceError(400,"Expected text messages from user, assistant or an initial system message.");
                Turns.Add(new Turn(role,text));
            }
            if (Turns.Last().Role != "user") throw new ServiceError(400,"End with a user message.");
            var limit = Json.Get(body,"max_tokens") ?? 512;
            if (!(limit is int n) || n < 1 || n > 8192) throw new ServiceError(400,"max_tokens must be 1 to 8192.");
            Limit = n;
            if (Json.Get(body,"tools") != null || Json.Get(body,"response_format") != null ||
                (Json.Get(body,"temperature") != null && Json.Get(body,"temperature").ToString() != "0"))
                throw new ServiceError(400,"Desktop serves greedy text chat. Use Arcane Server for other generation options.");
        }
    }

    // An optional loopback listener. Callers can use the selected model, never change
    // its path or retrieve Desktop chat history. No filesystem-backed web routes.
    internal sealed class LocalApi : IDisposable
    {
        readonly HttpListener listener = new HttpListener();
        readonly CancellationTokenSource shutdown = new CancellationTokenSource();
        readonly Speech speech;
        readonly Action<ChatRequest,CancellationToken> generate;
        readonly ServiceOptions options;
        internal volatile string Model;
        internal volatile string Arch;
        internal int Context;
        internal string Address => options.Address;
        readonly SemaphoreSlim slots = new SemaphoreSlim(8);
        internal LocalApi(ServiceOptions config,Speech speech,Action<ChatRequest,CancellationToken> generate)
        {
            config.Validate();
            options = config;
            this.speech = speech;
            this.generate = generate;
            listener.Prefixes.Add(Address + "/");
            try { listener.Start(); } catch { listener.Close(); throw; }
            _ = Task.Run(Accept);
        }

        async Task Accept()
        {
            try {
                while (!shutdown.IsCancellationRequested) {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    if (!slots.Wait(0)) {
                        context.Response.StatusCode = 503;
                        context.Response.Close();
                        continue;
                    }
                    _ = Task.Run(() => {
                        try { Handle(context); }
                        catch (Exception) { try { context.Response.Abort(); } catch { } }
                        finally { slots.Release(); }
                    });
                }
            } catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        static byte[] Receive(HttpListenerRequest request,int maximum)
        {
            if (request.ContentLength64 > maximum) throw new ServiceError(413,"Request too large.");
            using (var data = new MemoryStream()) {
                var buffer = new byte[32768];
                int n;
                while ((n = request.InputStream.Read(buffer,0,buffer.Length)) > 0) {
                    if (data.Length + n > maximum) throw new ServiceError(413,"Request too large.");
                    data.Write(buffer,0,n);
                }
                return data.ToArray();
            }
        }

        static byte[] Recording(HttpListenerRequest request)
        {
            if (!MediaTypeHeaderValue.TryParse(request.ContentType,out var type)) throw new ServiceError(415,"Expected audio.");
            var data = Receive(request,16 * 1024 * 1024);
            if (type.MediaType == "multipart/form-data") {
                var boundary = type.Parameters.FirstOrDefault(x => x.Name == "boundary")?.Value.Trim('"');
                if (string.IsNullOrEmpty(boundary) || boundary.Length > 100) throw new ServiceError(400,"Invalid multipart boundary.");
                // Latin-1 gives a byte-for-character view, including arbitrary binary payloads.
                var text = Encoding.GetEncoding(28591).GetString(data);
                var marker = "--" + boundary;
                int pos = 0, size = 0;
                for (int i = 0; i < 16 && text.IndexOf(marker,pos,StringComparison.Ordinal) == pos; i++) {
                    int end = text.IndexOf("\r\n\r\n",pos,StringComparison.Ordinal);
                    if (end < 0 || end - pos > 4096) break;
                    int next = text.IndexOf("\r\n" + marker,end+4,StringComparison.Ordinal);
                    if (next < 0) break;
                    var headers = text.Substring(pos,end-pos);
                    if (headers.Contains("name=\"file\"") || headers.Contains("name=file;")) {
                        pos = end+4;
                        size = next-pos;
                        break;
                    }
                    pos = next+2;
                }
                if (size <= 0) throw new ServiceError(400,"Provide a recording in the file field.");
                var file = new byte[size];
                Buffer.BlockCopy(data,pos,file,0,size);
                data = file;
            } else if (!type.MediaType.StartsWith("audio/",StringComparison.OrdinalIgnoreCase))
                throw new ServiceError(415,"Expected an audio file.");
            if (data.Length < 12) throw new ServiceError(400,"Empty recording.");
            string magic = Encoding.ASCII.GetString(data,0,4);
            if (magic != "RIFF" && magic != "OggS" && magic != "fLaC" && !magic.StartsWith("ID3") &&
                data[0] != 0xff && BitConverter.ToUInt32(data,0) != 0xa3df451a && Encoding.ASCII.GetString(data,4,4) != "ftyp")
                throw new ServiceError(415,"Unsupported recording format.");
            return data;
        }

        void Handle(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;
            bool sent = false;
            void Send(byte[] data,string type) {
                response.ContentType = type;
                response.ContentLength64 = data.Length;
                sent = true;
                response.OutputStream.Write(data,0,data.Length);
            }
            void Respond(object data) => Send(Encoding.UTF8.GetBytes(Json.Write(data)),"application/json; charset=utf-8");
            void Stream(byte[] bytes,string type) {
                if (!sent) {
                    response.SendChunked = true;
                    response.ContentType = type;
                    sent = true;
                }
                response.OutputStream.Write(bytes,0,bytes.Length);
                response.OutputStream.Flush();
            }
            void Event(string data) => Stream(Encoding.UTF8.GetBytes("data: " + data + "\n\n"),"text/event-stream; charset=utf-8");

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token)) {
                deadline.CancelAfter(TimeSpan.FromMinutes(5));
                var token = deadline.Token;
                using (token.Register(() => { try { response.Abort(); } catch { } }))
                try {
                    string origin = request.Headers["Origin"];
                    response.Headers["Cache-Control"] = "no-store";
                    response.Headers["Vary"] = "Origin";
                    response.Headers["X-Content-Type-Options"] = "nosniff";
                    if (!IPAddress.IsLoopback(request.RemoteEndPoint.Address) ||
                        request.Headers["Host"] != request.Url.Authority || request.Url.GetLeftPart(UriPartial.Authority) != Address ||
                        !options.Allow(origin)) throw new ServiceError(403,"Origin not allowed.");
                    if (origin != null) {
                        response.Headers["Access-Control-Allow-Origin"] = origin;
                        response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                        response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Authorization";
                        response.Headers["Access-Control-Expose-Headers"] = "X-Audio-Sample-Rate, X-Audio-Format";
                    }
                    if (request.HttpMethod == "OPTIONS") { response.StatusCode = 204; return; }
                    string path = request.Url.AbsolutePath;
                    string model = Model;
                    if (request.HttpMethod == "GET") {
                        switch (path) {
                            case "/":
                            case "/index.html":
                            case "/arcane.js":
                            case "/demo.js":
                                response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'unsafe-inline'; media-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'";
                                Send(SpeechPack.Resource(path == "/" ? "index.html" : path.Substring(1)),
                                    path.EndsWith(".js") ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8");
                                return;
                            case "/health":
                                Respond(new { status="ok",desktop_gateway=true, model,arch=Arch,max_context=Context,
                                    capabilities=new { chat=model != null, tts=true, audio_transcriptions=speech.Whisper.Ready },
                                    voices=speech.Voices(options.Native).ToArray(),voice=options.Voice,
                                    formats=new[]{"wav","pcm"},tts=true });
                                return;
                            case "/v1/models":
                                Respond(new { @object="list",data=model == null ? new object[0] :
                                    new object[]{new { id=model,@object="model",owned_by="local" }} });
                                return;
                        }
                    }
                    if (request.HttpMethod != "POST") throw new ServiceError(404,"Unknown route.");
                    if (path == "/v1/audio/transcriptions") {
                        Respond(new { text=speech.Transcribe(Recording(request),token) });
                        return;
                    }
                    if (path != "/v1/chat/completions" && path != "/v1/audio/speech") throw new ServiceError(404,"Unknown route.");
                    if (!MediaTypeHeaderValue.TryParse(request.ContentType,out var content) || content.MediaType != "application/json")
                        throw new ServiceError(415,"Expected application/json.");
                    var bytes = Receive(request,256 * 1024);
                    object body;
                    try { body = Json.Map(Json.Read(new UTF8Encoding(false,true).GetString(bytes))); }
                    catch (Exception) { throw new ServiceError(400,"Invalid JSON object."); }
                    bool stream = Json.Flag(body,"stream");
                    if (path == "/v1/audio/speech") {
                        string text = Json.Str(body,"input"), voice = Json.Str(body,"voice");
                        if (string.IsNullOrEmpty(voice) || voice == "default") voice = options.Voice;
                        string format = Json.Str(body,"response_format") ?? (stream ? "pcm" : "wav");
                        if (format == "wav" && !stream) {
                            Send(speech.Wave(text,voice,options.Native,token),"audio/wav");
                        } else if (format == "pcm") {
                            speech.Speak(text,voice,options.Native,(rate,block) => {
                                if (!sent) {
                                    response.Headers["X-Audio-Sample-Rate"] = rate.ToString();
                                    response.Headers["X-Audio-Format"] = "s16le-mono";
                                }
                                Stream(block,"application/octet-stream");
                            },token);
                            if (!sent) throw new ServiceError(502,"No audio returned.");
                        } else throw new ServiceError(400,"Request WAV for a file or PCM for streaming.");
                        return;
                    }
                    var job = new ChatRequest(body,model);
                    string id = "chatcmpl-" + Guid.NewGuid().ToString("N");
                    void Delta(object delta, string finish = null) => Event(Json.Write(new {
                        id,model,@object="chat.completion.chunk",choices=new[]{new {index=0,delta,finish_reason=finish}} }));
                    if (stream) job.Delta = part => Delta(new {content=part});
                    generate(job,token);
                    var usage = new { prompt_tokens=job.PromptTokens,completion_tokens=job.CompletionTokens,
                        total_tokens=job.PromptTokens+job.CompletionTokens };
                    if (stream) {
                        Delta(new {},job.Reason);
                        if (Json.Flag(Json.Get(body,"stream_options"),"include_usage"))
                            Event(Json.Write(new {id,model,choices=new object[0],usage}));
                        Event("[DONE]");
                    } else Respond(new { id,model,@object="chat.completion",usage,choices=new[]{new {
                        index=0,message=new {role="assistant",content=job.Answer},finish_reason=job.Reason }} });
                } catch (Exception ex) {
                    if (sent || token.IsCancellationRequested) { response.Abort(); return; }
                    var error = ex as ServiceError;
                    response.StatusCode = error?.Status ?? 500;
                    Respond(new {error=new { message=error?.Message ?? "Local processing failed. Check the selected model or speech pack in Desktop." }});
                } finally { response.Close(); }
            }
        }

        public void Dispose()
        {
            shutdown.Cancel();
            listener.Close();
        }
    }
}
