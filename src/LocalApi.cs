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
    // One immutable snapshot per successful selection, including while idle.
    // The browser surface accepts text only, even with a vision projector.
    internal sealed class BrowserModel
    {
        internal readonly string Name, Arch;
        internal readonly int Context;
        internal readonly bool Sampling, Thinking, JsonSchema;

        internal BrowserModel(string name, string arch, Features caps)
        {
            Name = name;
            Arch = arch;
            Context = caps.Context;
            Sampling = caps.Sampling;
            Thinking = caps.Thinking;
            JsonSchema = caps.Json;
        }
    }

    internal sealed class ChatRequest
    {
        internal readonly List<Turn> Turns = new List<Turn>();
        internal readonly int Limit;
        internal readonly BrowserModel Model;
        internal readonly Generation Options = new Generation();
        internal Action<string> Delta;
        internal Action BeforePrefill;
        internal int PromptTokens, CompletionTokens;
        internal string Answer, Reason;

        static ServiceError Unsupported(string reason) => new ServiceError(400,reason,"unsupported_input");

        static string Text(object content)
        {
            if (content is string text) return text;
            if (!(content is object[] parts)) throw Unsupported("Expected text or an array of text parts.");
            var result = new StringBuilder();
            foreach (var part in parts) {
                var type = Json.Str(part,"type");
                if ((type != "text" && type != "input_text") || !(Json.Get(part,"text") is string value))
                    throw Unsupported("The Desktop browser API accepts text parts only.");
                result.Append(value);
            }
            return result.ToString();
        }

        static double Number(object body, string key, double fallback = 0)
        {
            var value = Json.Get(body,key);
            if (value == null) return fallback;
            if (value is int || value is long || value is decimal || value is double) {
                double n = Convert.ToDouble(value);
                if (!double.IsInfinity(n) && !double.IsNaN(n)) return n;
            }
            throw new ServiceError(400,key + " must be a finite number.");
        }

        static object PickRawReasoningEffort(object ctk, object body)
        {
            var fromCtk = Json.Get(ctk,"reasoning_effort");
            if (fromCtk != null && (!(fromCtk is string cs) || !string.IsNullOrWhiteSpace(cs))) return fromCtk;
            var fromBody = Json.Get(body,"reasoning_effort");
            if (fromBody != null && (!(fromBody is string bs) || !string.IsNullOrWhiteSpace(bs))) return fromBody;
            var fromReasoning = Json.Get(Json.Get(body,"reasoning"),"effort");
            if (fromReasoning != null && (!(fromReasoning is string rs) || !string.IsNullOrWhiteSpace(rs))) return fromReasoning;
            return null;
        }

        static bool IsAsciiDigits1To3(string value)
        {
            if (value.Length < 1 || value.Length > 3) return false;
            for (int i = 0; i < value.Length; i++) {
                if (value[i] < '0' || value[i] > '9') return false;
            }
            return true;
        }

        internal ChatRequest(object body, BrowserModel model)
        {
            if (model == null) throw new ServiceError(503,"Load a local chat model in Desktop first.","model_not_found");
            Model = model;
            var requested = Json.Str(body,"model");
            if (!string.IsNullOrEmpty(requested) && requested != model.Name && requested != "local")
                throw new ServiceError(404,"The requested model is not selected.","model_not_found");
            if (!(Json.Get(body,"messages") is object[] messages) || messages.Length == 0 || messages.Length > 256)
                throw new ServiceError(400,"Provide up to 256 text messages.");
            foreach (var message in messages) {
                string role = Json.Str(message,"role"), text = Text(Json.Get(message,"content"));
                if ((role != "user" && role != "assistant" && !(role == "system" && Turns.Count == 0)) ||
                    string.IsNullOrWhiteSpace(text)) throw new ServiceError(400,"Expected text messages from user, assistant or an initial system message.");
                Turns.Add(new Turn(role,text));
            }
            if (Turns.Last().Role != "user") throw new ServiceError(400,"End with a user message.");
            var limit = Json.Get(body,"max_completion_tokens") ?? Json.Get(body,"max_tokens") ?? 512;
            if (!(limit is int n) || n < 1 || n > 8192) throw new ServiceError(400,"max_tokens must be 1 to 8192.");
            Limit = n;
            if (Json.Get(body,"tools") != null || Json.Get(body,"stop") != null || !Equals(Json.Get(body,"n") ?? 1,1) ||
                Number(body,"presence_penalty") != 0 || Number(body,"frequency_penalty") != 0)
                throw Unsupported("Use a single reply without tools, stop strings, presence or frequency penalties.");
            Options.Temperature = Number(body,"temperature");
            Options.TopP = Number(body,"top_p",1);
            Options.MinP = Number(body,"min_p");
            Options.Penalty = Number(body,"repetition_penalty",Number(body,"repeat_penalty",1));
            if (!((Json.Get(body,"top_k") ?? 0) is int k)) throw new ServiceError(400,"top_k must be an integer.");
            Options.TopK = k;
            var seed = Json.Get(body,"seed");
            if (seed != null) {
                if (!(seed is int || seed is long)) throw new ServiceError(400,"seed must be an integer.");
                Options.Seed = Convert.ToInt64(seed);
            }
            if (Options.Sampling && !model.Sampling)
                throw Unsupported("This model uses greedy decoding. Omit sampling options.");
            var ctk = Json.Get(body,"chat_template_kwargs");
            bool? explicitThinking = null;
            var rawEnable = Json.Get(ctk,"enable_thinking") ?? Json.Get(body,"enable_thinking");
            if (rawEnable != null) {
                if (!(rawEnable is bool enabled)) throw new ServiceError(400,"enable_thinking must be true or false.");
                explicitThinking = enabled;
            }
            if (!explicitThinking.HasValue) {
                var rawThinking = Json.Get(ctk,"thinking") ?? Json.Get(body,"thinking");
                if (rawThinking != null) {
                    if (rawThinking is bool tb) explicitThinking = tb;
                    else if (rawThinking is IDictionary<string,object>) {
                        var ttype = Json.Str(rawThinking,"type")?.Trim().ToLowerInvariant();
                        if (ttype == "disabled") explicitThinking = false;
                        else if (ttype == "enabled" || ttype == "adaptive") explicitThinking = true;
                        else throw new ServiceError(400,"thinking.type must be enabled, disabled or adaptive.");
                    } else throw new ServiceError(400,"thinking must be a boolean or an object with type.");
                }
            }
            object rawEffort = PickRawReasoningEffort(ctk, body);
            string arch = model.Arch?.Trim().ToLowerInvariant() ?? "";
            string modelKey = model.Name?.Trim().ToLowerInvariant() ?? "";
            bool isQwen4 = arch == "qwen4exp";
            bool isMuse = arch == "muse-glimmer";
            bool isInkling = arch == "inkling2" || arch == "inkling2_loop";
            bool isDeepSeek = arch == "deepseek41";
            bool isQwen38 = arch == "qwen3.8" || arch == "qwen38" ||
                ((modelKey.Contains("qwen3.8") || modelKey.Contains("qwen3-8") || modelKey.Contains("qwen-3-8")) &&
                 !modelKey.Contains("flash"));
            bool isNemochonk = arch == "nemochonk" ||
                modelKey.Contains("nemochonk") ||
                modelKey.Contains("mistral-5-nano") ||
                modelKey.Contains("mistral5-nano");
            bool supportsFineEffort = isQwen4 || isMuse || isInkling || isDeepSeek || isQwen38 || isNemochonk;

            bool effortIsOff = false;
            bool hasPositiveEffort = false;
            string normalizedEffort = null;
            bool isFineOnlyEffort = false;
            if (rawEffort != null) {
                if (rawEffort is bool) {
                    throw new ServiceError(400,"reasoning_effort must be a string or supported numeric budget.");
                } else if (rawEffort is int || rawEffort is long || rawEffort is decimal || rawEffort is double) {
                    double num = Convert.ToDouble(rawEffort);
                    if (double.IsNaN(num) || double.IsInfinity(num))
                        throw new ServiceError(400,"reasoning_effort must be a finite number.");
                    if (isInkling) {
                        if (num < 0.0 || num > 0.99)
                            throw new ServiceError(400,"reasoning_effort for Inkling-2 must be in [0.0, 0.99].");
                        if (num == 0.0) effortIsOff = true;
                        else {
                            hasPositiveEffort = true;
                            normalizedEffort = num.ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);
                        }
                    } else if (isDeepSeek) {
                        if (!(rawEffort is int || rawEffort is long))
                            throw new ServiceError(400,"reasoning_effort budget for DeepSeek-V4.1 must be an integer 1..100.");
                        long iv = Convert.ToInt64(rawEffort);
                        if (iv < 1 || iv > 100)
                            throw new ServiceError(400,"reasoning_effort budget for DeepSeek-V4.1 must be an integer 1..100.");
                        hasPositiveEffort = true;
                        normalizedEffort = iv.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    } else {
                        throw Unsupported("Numeric reasoning_effort budgets are not supported for this model.");
                    }
                } else if (rawEffort is string effortStr) {
                    var eff = effortStr.Trim().ToLowerInvariant();
                    if (eff.Length > 0) {
                        if (eff == "none" || eff == "off" || eff == "disabled") {
                            effortIsOff = true;
                        } else if (isDeepSeek && IsAsciiDigits1To3(eff)) {
                            int iv = int.Parse(eff,System.Globalization.CultureInfo.InvariantCulture);
                            if (iv < 1 || iv > 100)
                                throw new ServiceError(400,"reasoning_effort budget for DeepSeek-V4.1 must be an integer 1..100.");
                            hasPositiveEffort = true;
                            normalizedEffort = iv.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        } else if (eff == "minimal" || eff == "low" || eff == "medium" || eff == "high" || eff == "xhigh" || eff == "max" || eff == "ultra") {
                            hasPositiveEffort = true;
                            if (isQwen4) {
                                normalizedEffort = eff == "minimal" ? "low"
                                    : eff == "medium" ? "high"
                                    : (eff == "max" || eff == "ultra") ? "xhigh" : eff;
                            } else if (isMuse) {
                                normalizedEffort = eff == "minimal" ? "low"
                                    : (eff == "max" || eff == "ultra") ? "xhigh" : eff;
                            } else if (isDeepSeek || isInkling) {
                                if (eff == "ultra") throw new ServiceError(400,"Unsupported reasoning_effort: " + effortStr);
                                normalizedEffort = eff;
                            } else if (isQwen38) {
                                normalizedEffort = eff == "minimal" ? "low"
                                    : (eff == "high" || eff == "max" || eff == "ultra") ? "xhigh" : eff;
                            } else if (isNemochonk) {
                                normalizedEffort = eff == "minimal" ? "low"
                                    : eff == "medium" ? "high"
                                    : (eff == "xhigh" || eff == "ultra") ? "max" : eff;
                            } else {
                                // Boolean-only thinking model: "high" maps to On; other fine levels cannot be preserved.
                                isFineOnlyEffort = eff != "high";
                                normalizedEffort = eff;
                            }
                        } else {
                            throw new ServiceError(400,"Unsupported reasoning_effort: " + effortStr);
                        }
                    }
                } else {
                    throw new ServiceError(400,"reasoning_effort must be a string or supported numeric budget.");
                }
            }

            bool? resolvedThinking = explicitThinking;
            if (!resolvedThinking.HasValue) {
                if (effortIsOff) resolvedThinking = false;
                else if (hasPositiveEffort) resolvedThinking = true;
            }
            if (resolvedThinking.HasValue) {
                if (resolvedThinking.Value && !model.Thinking)
                    throw Unsupported("Thinking control is unavailable for this model.");
                if (model.Thinking) {
                    if (!resolvedThinking.Value) {
                        // Explicit enable_thinking/thinking=false wins over positive reasoning_effort (engine precedence).
                        Options.Thinking = "Off";
                        Options.ReasoningEffort = null;
                    } else {
                        if (isFineOnlyEffort && !supportsFineEffort)
                            throw Unsupported("Fine-grained reasoning_effort '" + normalizedEffort + "' is not supported for this model.");
                        Options.Thinking = "On";
                        if (explicitThinking == true && effortIsOff) {
                            // Engine precedence: enable_thinking=true overrides reasoning_effort=off -> high.
                            Options.ReasoningEffort = supportsFineEffort ? "high" : null;
                        } else if (supportsFineEffort && normalizedEffort != null) {
                            Options.ReasoningEffort = normalizedEffort;
                        } else {
                            Options.ReasoningEffort = null;
                        }
                    }
                }
            }
            var format = Json.Get(body,"response_format");
            if (format != null && Json.Str(format,"type") != "text") {
                if (!model.JsonSchema) throw Unsupported("Constrained JSON is unavailable for this model.");
                switch (Json.Str(format,"type")) {
                    case "json_object": Options.Format = "JSON object"; break;
                    case "json_schema":
                        var schema = Json.Get(Json.Get(format,"json_schema"),"schema");
                        if (Json.Str(schema,"type") != "object") throw new ServiceError(400,"Provide an object schema.");
                        Options.Format = "JSON schema";
                        Options.SchemaText = Json.Write(schema);
                        break;
                    default: throw Unsupported("Expected text, json_object or json_schema.");
                }
            }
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
        internal volatile BrowserModel Selected;
        internal volatile ArcaneServer Upstream;
        internal Func<SystemReadinessSnapshot> ReadinessProvider { get; set; }
        const int MaxLocalJsonBytes = 256 * 1024;
        const int MaxUpstreamJsonBytes = 16 * 1024 * 1024;
        const int MaxUpstreamResponseBytes = 32 * 1024 * 1024;
        static readonly string[] UpstreamForwardHeaders = {
            "anthropic-version", "anthropic-beta", "X-Arcane-Session", "X-Arcane-Session-Id"
        };
        internal string Address => options.Address;
        internal bool Uses(ServiceOptions next) =>
            options.Port==next.Port && options.LoopbackApps==next.LoopbackApps && options.Origins==next.Origins &&
            options.Voice==next.Voice && options.Native==next.Native;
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
                        try {
                            context.Response.StatusCode = 503;
                            context.Response.Close();
                        } catch (Exception) { try { context.Response.Abort(); } catch { } }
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

        static string MultipartFieldName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (ContentDispositionHeaderValue.TryParse(value,out var disposition))
                return string.Equals(disposition.DispositionType,"form-data",StringComparison.OrdinalIgnoreCase)
                    ? disposition.Name?.Trim('"') : null;
            // Browsers send raw UTF-8 bytes in filename="cafe.wav" (with non-ASCII accents) which fail .NET's strict ASCII parser.
            // Recording() only needs the ASCII form-data name parameter.
            int semi = value.IndexOf(';');
            string kind = (semi < 0 ? value : value.Substring(0,semi)).Trim();
            if (!string.Equals(kind,"form-data",StringComparison.OrdinalIgnoreCase) || semi < 0) return null;
            var match = System.Text.RegularExpressions.Regex.Match(value.Substring(semi + 1),
                @"(?:^|;)\s*name\s*=\s*(?:""([^""\r\n\\]*)""|([^;\s\r\n""]+))",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            return match.Success ? (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : null;
        }

        static byte[] Recording(HttpListenerRequest request,out string model,out string language)
        {
            model=request.QueryString["model"];
            language=request.QueryString["language"];
            if (!MediaTypeHeaderValue.TryParse(request.ContentType,out var type)) throw new ServiceError(415,"Expected audio.");
            var data = Receive(request,16 * 1024 * 1024);
            if (string.Equals(type.MediaType,"multipart/form-data",StringComparison.OrdinalIgnoreCase)) {
                var boundary = type.Parameters.FirstOrDefault(x => string.Equals(x.Name,"boundary",StringComparison.OrdinalIgnoreCase))?.Value.Trim('"');
                if (string.IsNullOrEmpty(boundary) || boundary.Length > 100) throw new ServiceError(400,"Invalid multipart boundary.");
                // Latin-1 gives a byte-for-character view, including arbitrary binary payloads.
                var text = Encoding.GetEncoding(28591).GetString(data);
                var marker = "--" + boundary;
                int pos = 0, start = -1, size = 0;
                for (int i = 0; i < 16 && text.IndexOf(marker,pos,StringComparison.Ordinal) == pos; i++) {
                    int end = text.IndexOf("\r\n\r\n",pos,StringComparison.Ordinal);
                    if (end < 0 || end - pos > 4096) break;
                    int next = text.IndexOf("\r\n" + marker,end+4,StringComparison.Ordinal);
                    if (next < 0) break;
                    var header = text.Substring(pos,end-pos).Split(new[]{"\r\n"},StringSplitOptions.None)
                        .FirstOrDefault(h=>h.StartsWith("Content-Disposition:",StringComparison.OrdinalIgnoreCase));
                    string field = header == null ? null : MultipartFieldName(header.Substring(header.IndexOf(':')+1).Trim());
                    if (field!=null) {
                        if (field=="file") {
                            if (start>=0) throw new ServiceError(400,"Provide only one recording.");
                            start=end+4;
                            size=next-start;
                        } else if (field=="model" || field=="language") {
                            if (next-end-4>128 || (field=="model" ? model : language)!=null)
                                throw new ServiceError(400,"Invalid or duplicate transcription option.");
                            var value=text.Substring(end+4,next-end-4).Trim();
                            if (field=="model") model=value;
                            else language=value;
                        }
                    }
                    pos = next+2;
                }
                if (size <= 0) throw new ServiceError(400,"Provide a recording in the file field.");
                var file = new byte[size];
                Buffer.BlockCopy(data,start,file,0,size);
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
                var up = Upstream;
                deadline.CancelAfter(up != null ? up.GenerationTimeout() : TimeSpan.FromMinutes(5));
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
                        response.Headers["Access-Control-Allow-Headers"] =
                            "Content-Type, Authorization, x-api-key, anthropic-version, anthropic-beta, X-Arcane-Session, X-Arcane-Session-Id";
                        response.Headers["Access-Control-Expose-Headers"] = "X-Audio-Sample-Rate, X-Audio-Format, " +
                            "X-Arcane-Audio-Sample-Rate, X-Arcane-Audio-Channels, X-Arcane-Audio-Sample-Format, " +
                            "X-Arcane-Session, X-Arcane-Prefix-Restored, X-Arcane-Vision-Policy, Retry-After";
                    }
                    if (request.HttpMethod == "OPTIONS") { response.StatusCode = 204; return; }
                    string path = request.Url.AbsolutePath;
                    var selected = Selected;
                    var upstream = Upstream;
                    string model = upstream?.Model ?? selected?.Name;
                    if (request.HttpMethod == "GET") {
                        switch (path) {
                            case "/favicon.ico":
                                Send(SpeechPack.Resource("favicon.ico"),"image/x-icon");
                                return;
                            case "/":
                            case "/index.html":
                            case "/arcane.js":
                            case "/demo.js":
                                response.Headers["Content-Security-Policy"] = "default-src 'self'; style-src 'unsafe-inline'; media-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'";
                                Send(SpeechPack.Resource(path == "/" ? "index.html" : path.Substring(1)),
                                    path.EndsWith(".js") ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8");
                                return;
                            case "/health":
                                var voices = speech.Voices(options.Native).ToArray();
                                var tts = voices.Any(v => v != Speech.Auto);
                                bool hasChat = upstream != null || selected != null;
                                var caps = new {
                                    chat = hasChat,
                                    text_parts = hasChat,
                                    sampling = upstream != null ? upstream.Caps.Sampling : (selected?.Sampling ?? false),
                                    thinking_control = upstream != null ? upstream.Caps.Thinking : (selected?.Thinking ?? false),
                                    json_schema = upstream != null ? upstream.Caps.Json : (selected?.JsonSchema ?? false),
                                    tools = upstream != null && upstream.Caps.Tools,
                                    vision = upstream != null && upstream.Caps.Images,
                                    audio_input = upstream != null && upstream.Caps.Audio,
                                    tts,
                                    audio_transcriptions = speech.Whisper.Ready
                                };
                                Respond(new {
                                    status = "ok",
                                    desktop_gateway = true,
                                    upstream_connected = upstream != null,
                                    coding_agent_proxy = upstream != null,
                                    endpoints = upstream != null
                                        ? new[] { "/v1/chat/completions", "/v1/messages", "/v1/responses" }
                                        : new[] { "/v1/chat/completions" },
                                    api_version = upstream?.ApiVersion,
                                    release_version = upstream?.ReleaseVersion,
                                    release_known = upstream != null && upstream.IsV211Compatible.HasValue,
                                    server_version = upstream?.ReleaseVersion,
                                    v211_compatible = upstream == null ? (bool?)false : upstream.IsV211Compatible,
                                    model,
                                    arch = upstream?.Arch ?? selected?.Arch,
                                    max_context = upstream != null ? upstream.Caps.Context : (selected?.Context ?? 0),
                                    max_concurrent_generations = hasChat ? 1 : 0,
                                    capabilities = caps,
                                    client_capabilities = caps,
                                    transcription_models = speech.TranscriptionModels,
                                    cohere_languages = Speech.Languages,
                                    voices,
                                    voice = options.Voice,
                                    formats = tts ? new[] { "wav", "pcm" } : new string[0],
                                    tts,
                                    streaming = tts,
                                    channels = 1,
                                    sample_format = "s16le"
                                });
                                return;
                            case "/v1/arcane/readiness":
                                var provider = ReadinessProvider;
                                var snapshot = provider != null
                                    ? provider()
                                    : ArcaneOnboardingService.ProbeSystem(
                                        installRoot: null,
                                        modelDirs: null,
                                        localPort: options.Port,
                                        activeModelId: model);
                                Respond(snapshot.ToPublicJsonObject());
                                return;
                            case "/v1/models":
                                if (upstream != null) {
                                    var ids = upstream.Models != null && upstream.Models.Length > 0
                                        ? upstream.Models
                                        : (string.IsNullOrEmpty(upstream.Model) ? Array.Empty<string>() : new[] { upstream.Model });
                                    Respond(new {
                                        @object = "list",
                                        data = ids.Select(mid => (object)new { id = mid, @object = "model", owned_by = "arcane" }).ToArray()
                                    });
                                } else {
                                    Respond(new {
                                        @object = "list",
                                        data = model == null ? new object[0] : new object[] { new { id = model, @object = "model", owned_by = "local" } }
                                    });
                                }
                                return;
                        }
                    }
                    if (request.HttpMethod != "POST") throw new ServiceError(404,"Unknown route.");
                    if (path == "/v1/audio/transcriptions") {
                        var recording=Recording(request,out var recognizer,out var language);
                        Respond(new { text=speech.Transcribe(recording,token,recognizer,language) });
                        return;
                    }
                    bool isCodingRoute = path == "/v1/messages" || path == "/v1/responses";
                    if (path != "/v1/chat/completions" && path != "/v1/audio/speech" && !isCodingRoute)
                        throw new ServiceError(404,"Unknown route.");
                    if (!MediaTypeHeaderValue.TryParse(request.ContentType,out var content) ||
                        !string.Equals(content.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))
                        throw new ServiceError(415,"Expected application/json.");
                    if (isCodingRoute && upstream == null)
                        throw new ServiceError(503,"Connect an Arcane server (v2.11+) in Desktop to use " + path + ".","upstream_required");
                    bool useUpstreamProxy = upstream != null && (path == "/v1/chat/completions" || isCodingRoute);
                    var bytes = Receive(request, useUpstreamProxy ? MaxUpstreamJsonBytes : MaxLocalJsonBytes);
                    object body;
                    try { body = Json.Map(Json.Read(new UTF8Encoding(false,true).GetString(bytes))); }
                    catch (Exception) { throw new ServiceError(400,"Invalid JSON object."); }
                    if (useUpstreamProxy) {
                        var map = (IDictionary<string, object>)body;
                        byte[] outBytes = bytes;
                        string reqModel = Json.Str(map, "model");
                        if (!string.IsNullOrEmpty(upstream.Model) &&
                            (string.IsNullOrEmpty(reqModel) || string.Equals(reqModel, "local", StringComparison.Ordinal))) {
                            map["model"] = upstream.Model;
                            outBytes = Encoding.UTF8.GetBytes(Json.Write(map));
                        }
                        RelayUpstreamPost(upstream, path.TrimStart('/'), outBytes, request, response, ref sent, token);
                        return;
                    }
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
                                    response.Headers["X-Arcane-Audio-Sample-Rate"] = rate.ToString();
                                    response.Headers["X-Arcane-Audio-Channels"] = "1";
                                    response.Headers["X-Arcane-Audio-Sample-Format"] = "s16le";
                                }
                                Stream(block,"application/octet-stream");
                            },token);
                            if (!sent) throw new ServiceError(502,"No audio returned.");
                        } else throw new ServiceError(400,"Request WAV for a file or PCM for streaming.");
                        return;
                    }
                    var job = new ChatRequest(body,selected);
                    string id = "chatcmpl-" + Guid.NewGuid().ToString("N");
                    void Delta(object delta, string finish = null) => Event(Json.Write(new {
                        id,model,@object="chat.completion.chunk",choices=new[]{new {index=0,delta,finish_reason=finish}} }));
                    if (!stream) generate(job,token);
                    else {
                        // HttpListener reports browser disconnects on writes. During
                        // prefill and private reasoning there may be no visible deltas.
                        // Start comments only after request and context validation.
                        var gate = new object();
                        bool finished = false;
                        var last = System.Diagnostics.Stopwatch.StartNew();
                        void Write(string part) {
                            lock (gate) {
                                if (finished || token.IsCancellationRequested) return;
                                try {
                                    if (part != null) Delta(new {content=part});
                                    else if (last.ElapsedMilliseconds >= 100)
                                        Stream(Encoding.UTF8.GetBytes(":\n\n"),"text/event-stream; charset=utf-8");
                                    last.Restart();
                                } catch (Exception) {
                                    finished = true;
                                    deadline.Cancel();
                                }
                            }
                        }
                        using (var timer = new Timer(_ => Write(null))) {
                            job.BeforePrefill = () => timer.Change(125,125);
                            job.Delta = Write;
                            try { generate(job,token); }
                            finally { lock (gate) finished = true; }
                        }
                        token.ThrowIfCancellationRequested();
                    }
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
                    Respond(new {error=new { code=error?.Code ?? "server_error",
                        message=error?.Message ?? "Local processing failed. Check the selected model or speech pack in Desktop." }});
                } finally { response.Close(); }
            }
        }

        static void RelayUpstreamPost(
            ArcaneServer upstream,
            string relativePath,
            byte[] bodyBytes,
            HttpListenerRequest request,
            HttpListenerResponse response,
            ref bool sent,
            CancellationToken token)
        {
            var fwd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in UpstreamForwardHeaders) {
                string val = request.Headers[name];
                if (!string.IsNullOrWhiteSpace(val)) fwd[name] = val;
            }
            System.Net.Http.HttpResponseMessage upResp;
            try {
                upResp = upstream.ProxyPostAsync(relativePath, bodyBytes, fwd, token).GetAwaiter().GetResult();
            } catch (System.Net.Http.HttpRequestException) {
                throw new ServiceError(502, "Could not reach the connected Arcane server.", "upstream_unreachable");
            }
            using (upResp) {
                response.StatusCode = (int)upResp.StatusCode;
                string mediaType = upResp.Content?.Headers?.ContentType?.MediaType;
                string fullContentType = upResp.Content?.Headers?.ContentType?.ToString()
                    ?? "application/json; charset=utf-8";
                foreach (var hdr in upResp.Headers) {
                    if (string.Equals(hdr.Key, "Retry-After", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(hdr.Key, "request-id", StringComparison.OrdinalIgnoreCase) ||
                        hdr.Key.StartsWith("X-Arcane-", StringComparison.OrdinalIgnoreCase) ||
                        hdr.Key.StartsWith("X-B70-", StringComparison.OrdinalIgnoreCase) ||
                        hdr.Key.StartsWith("anthropic-", StringComparison.OrdinalIgnoreCase)) {
                        string v = string.Join(", ", hdr.Value);
                        if (!string.IsNullOrEmpty(v) && !v.Any(char.IsControl))
                            response.Headers[hdr.Key] = v;
                    }
                }
                bool isSse = string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
                using (var upStream = upResp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (token.Register(() => { try { upStream.Dispose(); } catch { } })) {
                    if (isSse) {
                        response.SendChunked = true;
                        response.ContentType = fullContentType;
                        sent = true;
                        var buffer = new byte[8192];
                        int read;
                        while ((read = upStream.Read(buffer, 0, buffer.Length)) > 0) {
                            token.ThrowIfCancellationRequested();
                            response.OutputStream.Write(buffer, 0, read);
                            response.OutputStream.Flush();
                        }
                    } else {
                        using (var ms = new MemoryStream()) {
                            var buffer = new byte[16384];
                            int read;
                            while ((read = upStream.Read(buffer, 0, buffer.Length)) > 0) {
                                token.ThrowIfCancellationRequested();
                                if (ms.Length + read > MaxUpstreamResponseBytes)
                                    throw new ServiceError(502, "Upstream response exceeded size limit.");
                                ms.Write(buffer, 0, read);
                            }
                            var data = ms.ToArray();
                            response.ContentType = fullContentType;
                            response.ContentLength64 = data.Length;
                            sent = true;
                            if (data.Length > 0) response.OutputStream.Write(data, 0, data.Length);
                        }
                    }
                }
            }
        }

        public void Dispose()
        {
            shutdown.Cancel();
            listener.Close();
        }
    }
}
