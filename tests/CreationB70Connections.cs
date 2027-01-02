using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    sealed class B70Mock : HttpMessageHandler
    {
        internal int Posts,Checks;
        internal string Selected,Slot="left",Model="qwen",ReplyModel="qwen",ReplySlot="left";
        internal Func<HttpResponseMessage> Problem;
        internal Action OnCheck;
        internal bool Unloaded,Idle;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path=request.RequestUri.PathAndQuery;
            if (request.Method==HttpMethod.Post) {
                if (path!="/v1/chat/completions") throw new Exception(path);
                Posts++;
                if (Problem!=null) return Task.FromResult(Problem());
                return Task.FromResult(Reply("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n",ReplySlot,ReplyModel));
            }
            if (request.Method!=HttpMethod.Get) throw new Exception(path);
            if (path=="/health") return Task.FromResult(Idle ? Reply("{\"status\":\"idle\"}") :
                Reply("{\"model\":\"primary\"}","home","primary"));
            if (path=="/v1/models") return Task.FromResult(Reply(Json.Write(new {
                data=new[]{"qwen","left","left+ctx","qwen-chat"}.Select(id=>new {id}).ToArray()
            })));
            if (path!="/health?model="+Uri.EscapeDataString(Selected)) throw new Exception(path);
            Checks++;
            OnCheck?.Invoke();
            if (Unloaded) return Task.FromResult(Reject(404,new {code="model_not_found",error="private"}));
            return Task.FromResult(Reply(Json.Write(new {
                status="ready",model=Model,arch="qwen4exp",max_context=32768,client_capabilities=new {chat=true},
                max_concurrent_generations=4,in_flight_admitted=6,max_in_flight=8,
                replica_status=new[]{new {waiting_requests=2},new {waiting_requests=1}}
            }),Slot,Model));
        }
        static HttpResponseMessage Reply(string body,string slot=null,string model=null)
        {
            var result=new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(body)};
            if (slot!=null) result.Headers.Add("X-B70-Slot",slot);
            if (model!=null) result.Headers.Add("X-B70-Model",model);
            return result;
        }
        internal static HttpResponseMessage Reject(int status,object body,string retry=null,bool rejected=false)
        {
            var result=new HttpResponseMessage((HttpStatusCode)status) {Content=Post(body)};
            if (rejected) result.Headers.Add("X-Arcane-Admission","rejected");
            if (retry!=null) result.Headers.TryAddWithoutValidation("Retry-After",retry);
            return result;
        }
    }

    static async Task CheckB70Connections()
    {
        const string endpoint="http://127.0.0.1:8001";
        var token=CancellationToken.None;
        var mock=new B70Mock {Selected="qwen",Idle=true};
        using (var host=new ArcaneServer(endpoint,mock)) {
            string output="";
            Task<int> Send() => host.Generate(new[]{new Turn("user","Hello")},32,new Generation(),
                new Turn("assistant",""),(s,t)=>output+=s,token);
            async Task Expect(Func<Task> call,string fragment,int postCount,string description) {
                int posts=mock.Posts;
                output="";
                try { await call(); throw new Exception(description); }
                catch (ServerAdvice e) {
                    Check(e.Message.Contains(fragment) && !e.Message.Contains("private") && output=="" &&
                        mock.Posts==posts+postCount,description);
                }
            }
            await Expect(()=>host.Connect(token),"idle",0,"idle B70 daemon explains how to load a model");
            mock.Idle=false;
            await Expect(()=>host.Connect(token,"gone"),"Reconnect",0,"a vanished selection requires new discovery");
            await host.Connect(token,mock.Selected);
            Check(host.RuntimeDetails.Contains("Slot left") && host.RuntimeDetails.Contains("Waiting requests: 3") &&
                host.RuntimeDetails.Contains("6 of 8") && host.RuntimeDetails.Contains("Parallel generations: 4"),
                "selected B70 worker reports actual queue counts and admission capacity");
            mock.Slot="right";
            await Send();
            Check(output=="ok" && mock.Posts==1 && mock.Checks==2,"one model ID can balance across B70 replica slots");
            mock.Unloaded=true;
            await Expect(Send,"no longer available",0,"missing model stops before the daemon can fall back");
            mock.Unloaded=false;
            mock.ReplyModel="different";
            await Expect(Send,"Reconnect",1,"discard a switched response before accepting text");
            mock.ReplyModel=null;
            await Expect(Send,"Reconnect",1,"discard a response missing its known model identity");
            mock.Slot="left";
            mock.ReplyModel="qwen";
            mock.Selected="left+ctx";
            await host.Connect(token,mock.Selected);
            mock.Model="new";
            await Expect(Send,"Reconnect",0,"reassigned +ctx alias blocks a prompt before submission");
            mock.Model="qwen";
            mock.Selected="left";
            await host.Connect(token,mock.Selected);
            mock.ReplySlot="right";
            await Expect(Send,"Reconnect",1,"an explicit slot name cannot move to another replica");
            await Expect(()=>host.PlanControlsAsync("show", "[[1,\"button\",\"Show\"]]",token),"Reconnect",1,
                "the control planner discards a reply from a different slot without retrying");
            mock.ReplySlot="left";
            using (var stop=new CancellationTokenSource()) {
                int before=mock.Posts;
                mock.OnCheck=stop.Cancel;
                try {
                    await host.Generate(new[]{new Turn("user","Never send")},32,new Generation(),
                        new Turn("assistant",""),(_,t)=>{},stop.Token);
                    throw new Exception("Ignored stop during health check");
                } catch (OperationCanceledException) {
                    Check(mock.Posts==before,"cancelling a B70 route check prevents the generation request");
                }
            }
        }
        mock=new B70Mock();
        using (var host=new ArcaneServer(endpoint,mock) {Model="test"}) {
            async Task Rejected(Func<HttpResponseMessage> response,string hint) {
                mock.Problem=response;
                int before=mock.Posts;
                try {
                    await host.Generate(new[]{new Turn("user","Hello")},32,new Generation(),new Turn("assistant",""),(_,t)=>{},token);
                    throw new Exception("Unexpectedly accepted "+hint);
                } catch (ServerAdvice ex) {
                    Check(ex.Message.Contains(hint) && !ex.Message.Contains("private") && mock.Posts==before+1 &&
                        mock.Checks==0,"server advice and one POST only: "+hint);
                }
            }
            await Rejected(()=>B70Mock.Reject(409,new {code="worker_busy",error="private"}),"cannot switch models");
            await Rejected(()=>B70Mock.Reject(409,new {code="slot_changed",error="private"}),"Reconnect");
            await Rejected(()=>B70Mock.Reject(503,new {error=new {code="model_not_found",message="private"}}),"idle");
            await Rejected(()=>B70Mock.Reject(503,new {error=new {code="server_busy",message="private"}},"1"),"1 second.");
            await Rejected(()=>B70Mock.Reject(503,new {error="private"},"19"),"19 seconds.");
            await Rejected(()=>B70Mock.Reject(503,new {error="private"},"2",true),"not queued. Try again in 2 seconds.");
            await Rejected(()=>B70Mock.Reject(429,new {error="private"},DateTimeOffset.UtcNow.AddMinutes(1).ToString("R")),"Try again in");
            await Rejected(()=>B70Mock.Reject(429,new {error="private"},"bad hint"),"Wait for capacity");
            await Rejected(()=>B70Mock.Reject(401,new {error="private"}),"API key");
            var chat=FreshWindow();
            try {
                chat.SwitchServer(host);
                int before=mock.Posts;
                mock.Problem=()=>B70Mock.Reject(503,new {error="private"},"3",true);
                chat.Prompt.Text="Keep this draft";
                await chat.Send();
                Check(chat.Prompt.Text=="Keep this draft" && chat.History.Count==0 && mock.Posts==before+1,
                    "an admission refusal restores the draft without creating a phantom turn");
            } finally { chat.Window.Close(); }
        }
        await CheckB70Bookmark();
        await CheckStudioVisionConnection();
        await CheckV211HealthAndSessionAffinity();
        await CheckWaveFSThinkingControlAndStreamingAudit();
        await CheckWaveGZCodingAgentBridgeAndV211Release();
        await CheckWaveHcRealtimeCatalogAndModelHost();
    }

    sealed class StudioMock : HttpMessageHandler
    {
        internal string LastBody;
        internal int Posts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path=request.RequestUri.PathAndQuery;
            if (request.Method==HttpMethod.Post && path=="/v1/chat/completions") {
                Posts++;
                LastBody=await request.Content.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"I see a red banner on your screen.\"}}]}\n\ndata: [DONE]\n\n")
                };
            }
            if (path=="/health") return new HttpResponseMessage(HttpStatusCode.OK) {
                Content=new StringContent(Json.Write(new {
                    status="ready",studio=true,capabilities=new {vision=true,realtime=true,stt_stream_ws=true},
                    models=new {
                        vl=new {state="ready",kind="llm",vision=true},
                        chat=new {state="ready",kind="llm",vision=false}
                    }
                }))
            };
            if (path=="/v1/models") return new HttpResponseMessage(HttpStatusCode.OK) {
                Content=new StringContent(Json.Write(new {
                    @object="list",
                    data=new object[] {
                        new {id="vl",kind="llm",vision=true,input_modalities=new[]{"text","image"}},
                        new {id="chat",kind="llm",vision=false,input_modalities=new[]{"text"}}
                    }
                }))
            };
            throw new Exception("unexpected studio path "+path);
        }
    }

    static async Task CheckStudioVisionConnection()
    {
        const string endpoint="http://127.0.0.1:8001";
        var token=CancellationToken.None;
        var studioMock=new StudioMock();
        using (var host=new ArcaneServer(endpoint,studioMock)) {
            await host.Connect(token);
            Check(host.Model==null && host.Models.SequenceEqual(new[]{"vl","chat"}),
                "multi-model Studio server lists LLM models for picker selection");
            await host.Connect(token,"vl");
            Check(host.Model=="vl" && host.Arch=="studio" && host.Caps.Images && host.Caps.Video && host.Transcriptions,
                "selected Studio vision model enables local image, video, and transcription capabilities");

            // ScreenVision intent classifier (positive screen/window + negative general prompts).
            Check(ScreenVision.DetectIntent("What is on my screen?")==ScreenCaptureTarget.Screen,
                "detects spoken/typed screen vision question");
            Check(ScreenVision.DetectIntent("Look at my screen and summarize it")==ScreenCaptureTarget.Screen,
                "detects imperative look-at-screen prompt");
            Check(ScreenVision.DetectIntent("What is in this active window?")==ScreenCaptureTarget.ActiveWindow,
                "detects active window vision prompt");
            Check(ScreenVision.DetectIntent("How do I take a screenshot on Windows?")==ScreenCaptureTarget.None,
                "how-to screenshot question does not auto-capture");
            Check(ScreenVision.DetectIntent("Fix the CSS layout on small screens")==ScreenCaptureTarget.None,
                "CSS screen question does not auto-capture");

            // Auto screen-capture -> local Studio Vision turn in ChatWindow (both chat & voice paths).
            var pixels=new byte[32*32*3];
            for (int i=0;i<pixels.Length;i+=3) { pixels[i]=220; pixels[i+1]=40; pixels[i+2]=40; }
            var sampleFrame=System.Windows.Media.Imaging.BitmapSource.Create(
                32,32,96,96,System.Windows.Media.PixelFormats.Rgb24,null,pixels,32*3);
            sampleFrame.Freeze();

            var chat=FreshWindow();
            try {
                ScreenCaptureTarget seenTarget=ScreenCaptureTarget.None;
                chat.SwitchServer(host);
                chat.ScreenCaptureProvider=t=>{ seenTarget=t; return sampleFrame; };
                chat.Prompt.Text="What is on my screen?";
                await chat.Send();
                Check(seenTarget==ScreenCaptureTarget.Screen && studioMock.Posts==1 &&
                    studioMock.LastBody!=null && studioMock.LastBody.Contains("data:image/jpeg;base64,") &&
                    chat.History.Count==2 && chat.History[1].Text.Contains("red banner") &&
                    chat.History[0].Files.Count==0,
                    "screen vision prompt attaches live JPEG to local Studio Vision without bloating chat history");

                // VoiceTurn path with active-window capture & zero cloud APIs.
                seenTarget=ScreenCaptureTarget.None;
                string spokenOut="";
                await chat.VoiceTurn("Look at this window",token,(part,v,n,ct)=>spokenOut+=part);
                Check(seenTarget==ScreenCaptureTarget.ActiveWindow && studioMock.Posts==2 &&
                    spokenOut.Contains("red banner"),
                    "VoiceTurn auto-captures active window and speaks local Studio Vision answer");
            } finally { chat.Window.Close(); }

            // Non-vision model refuses cleanly without fabricating screen contents.
            using (var textOnly=new ArcaneServer(endpoint,new StudioMock(),compatible:true,images:false)) {
                await textOnly.Connect(token,"chat");
                Check(!textOnly.Caps.Images,"non-vision compatible model keeps Caps.Images false");
                var chat2=FreshWindow();
                try {
                    chat2.SwitchServer(textOnly);
                    chat2.Prompt.Text="What is on my screen?";
                    await chat2.Send();
                    Check(chat2.History.Count==0 && ((TextBlock)chat2.Window.FindName("Notice")).Text.Contains("vision model"),
                        "non-vision model explains clearly instead of guessing screen contents");
                } finally { chat2.Window.Close(); }
            }
        }
        using (var compat=new ArcaneServer(endpoint,new StudioMock(),compatible:true)) {
            await compat.Connect(token,"vl");
            Check(compat.Model=="vl" && compat.Caps.Images,
                "OpenAI-compatible listing with input_modalities=['text','image'] enables local vision");
        }
    }

    sealed class V211Mock : HttpMessageHandler
    {
        internal readonly System.Collections.Generic.List<string> StickyHeaders=new System.Collections.Generic.List<string>();
        internal readonly System.Collections.Generic.List<string> SessionHeaders=new System.Collections.Generic.List<string>();
        internal bool CompatibleMode;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path=request.RequestUri.PathAndQuery;
            if (request.Method==HttpMethod.Get && path=="/v1/models") {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(new {
                        data=new[]{new {id="minicpm-o-5.5",input_modalities=new[]{"text","image"}}}
                    }))
                });
            }
            if (request.Method==HttpMethod.Get && (path=="/health" || path.StartsWith("/health?"))) {
                var resp=new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(new {
                        status="ready",model="minicpm-o-5.5",arch="qwen35moe",slots=4,max_context=32768,
                        vision="MiniCPM-o-5_5-vision-F16.gguf",
                        native_audio="MiniCPM-o-5_5-audio-F16.gguf",
                        native_tts="MiniCPM-o-5_5-tts-F16.gguf",
                        native_token2wav="token2wav-gguf",
                        native_omni=true,
                        vision_framing="minicpmo5",
                        vision_max_slice_nums_default=9,
                        omni_video_streaming=true,
                        audio_helper=false,
                        tts_helper=false,
                        tts=new {enabled=false},
                        sticky_hits=12,
                        sticky_fallbacks=1,
                        capabilities=new {sampling=true,json_schema=true},
                        client_capabilities=new {chat=true,vision=true,audio_input=false,audio_transcriptions=false,thinking_control=true}
                    }))
                };
                resp.Headers.Add("X-B70-Slot","minicpm-o-5.5");
                resp.Headers.Add("X-B70-Model","minicpm-o-5.5");
                return Task.FromResult(resp);
            }
            if (request.Method==HttpMethod.Post && path.EndsWith("/v1/chat/completions")) {
                string sticky=request.Headers.TryGetValues("X-Arcane-Session-Id",out var sid) ? sid.Single() : null;
                StickyHeaders.Add(sticky);
                SessionHeaders.Add(request.Headers.TryGetValues("X-Arcane-Session",out var s) ? s.Single() : null);
                bool stream=request.Content.ReadAsStringAsync().Result.Contains("\"stream\":true");
                var resp=new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=stream
                        ? new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"v211 ok\"}}]}\n\ndata: [DONE]\n\n")
                        : new StringContent(Json.Write(new {choices=new[]{new {index=0,finish_reason="stop",message=new {role="assistant",content="1 activate"}}}}),Encoding.UTF8,"application/json")
                };
                if (!CompatibleMode) {
                    resp.Headers.Add("X-B70-Slot","minicpm-o-5.5");
                    resp.Headers.Add("X-B70-Model","minicpm-o-5.5");
                    if (sticky!=null) {
                        resp.Headers.Add("X-Arcane-Session",sticky);
                        resp.Headers.Add("X-Arcane-Prefix-Restored","8273");
                    }
                    if (EmitVisionHeaders) {
                        resp.Headers.Add("X-Arcane-Vision-Rows","578");
                        resp.Headers.Add("X-Arcane-Vision-Cached","1");
                        resp.Headers.Add("X-Arcane-Vision-Encode-Ms","4.2500");
                        resp.Headers.Add("X-Arcane-Vision-Vit-Ms","18.5000");
                    }
                }
                return Task.FromResult(resp);
            }
            throw new Exception("unexpected v211 mock path "+path);
        }
        internal bool EmitVisionHeaders;
    }

    static async Task CheckV211HealthAndSessionAffinity()
    {
        var token=CancellationToken.None;
        // 1. Validate _session_id()-compatible session ID guard.
        Check(ArcaneServer.IsValidSessionId("desktop-0123456789abcdef0123456789abcdef") &&
            ArcaneServer.IsValidSessionId("thread.1") &&
            !ArcaneServer.IsValidSessionId(null) &&
            !ArcaneServer.IsValidSessionId("") &&
            !ArcaneServer.IsValidSessionId("../escape") &&
            !ArcaneServer.IsValidSessionId("bad.lock") &&
            !ArcaneServer.IsValidSessionId(".hidden") &&
            !ArcaneServer.IsValidSessionId("has space") &&
            !ArcaneServer.IsValidSessionId(new string('a',65)),
            "ArcaneServer.IsValidSessionId enforces universal_server.py _session_id rules");

        // 2. Parse v2.11 /health fields cleanly (native_omni, vision_max_slice_nums_default, sticky counters).
        var mock=new V211Mock();
        using (var host=new ArcaneServer("http://127.0.0.1:8001",mock)) {
            await host.Connect(token,"minicpm-o-5.5");
            Check(host.NativeOmni && host.OmniVideoStreaming && host.VisionMaxSliceNumsDefault==9 &&
                host.NativeAudio=="MiniCPM-o-5_5-audio-F16.gguf" &&
                host.NativeTts=="MiniCPM-o-5_5-tts-F16.gguf" &&
                host.NativeToken2Wav=="token2wav-gguf" &&
                host.StickyHits==12 && host.StickyFallbacks==1 &&
                host.Caps.Images && host.Caps.Video && !host.Transcriptions &&
                host.RuntimeDetails.Contains("Native omni active"),
                "v2.11 /health parses native_omni, vision_max_slice_nums_default, and sticky counters cleanly");

            // 3. Invalid session IDs are never emitted, and control planner omits session headers.
            host.Session="../invalid";
            string outText="";
            await host.Generate(new[]{new Turn("user","hi")},16,new Generation(),new Turn("assistant",""),(s,t)=>outText+=s,token);
            Check(mock.StickyHeaders.Count==1 && mock.StickyHeaders[0]==null && mock.SessionHeaders[0]==null,
                "invalid session ID is never sent on the wire");

            host.Session="desktop-valid123";
            string plan=await host.PlanControlsAsync("click","[[1,\"button\",\"Go\"]]",token);
            Check(plan=="1 activate" && mock.StickyHeaders.Count==2 && mock.StickyHeaders[1]==null && mock.SessionHeaders[1]==null,
                "control planner never leaks X-Arcane-Session-Id or X-Arcane-Session");

            // 4. Per-chat stable X-Arcane-Session-Id across multi-turn chat, distinct across new chats.
            mock.StickyHeaders.Clear();
            mock.SessionHeaders.Clear();
            var chat=FreshWindow();
            try {
                chat.SwitchServer(host);
                chat.Prompt.Text="Turn 1";
                await chat.Send();
                chat.Prompt.Text="Turn 2";
                await chat.Send();
                Check(mock.StickyHeaders.Count==2 &&
                    ArcaneServer.IsValidSessionId(mock.StickyHeaders[0]) &&
                    mock.StickyHeaders[0]==mock.StickyHeaders[1] &&
                    mock.SessionHeaders.All(s=>s==null),
                    "local Arcane multi-turn chat emits one stable validated X-Arcane-Session-Id across turns");

                // Switching to a fresh conversation produces a distinct session ID.
                chat.SelectChat(new System.Collections.Generic.List<Turn>());
                chat.Prompt.Text="New chat turn 1";
                await chat.Send();
                Check(mock.StickyHeaders.Count==3 &&
                    ArcaneServer.IsValidSessionId(mock.StickyHeaders[2]) &&
                    mock.StickyHeaders[2]!=mock.StickyHeaders[0],
                    "a separate chat conversation gets a distinct X-Arcane-Session-Id");
            } finally { chat.Window.Close(); }
        }

        // 5. Remote OpenAI / third-party Compatible servers NEVER receive X-Arcane-Session-Id.
        var remoteMock=new V211Mock {CompatibleMode=true};
        using (var remote=new ArcaneServer("https://api.openai.com/v1",remoteMock,compatible:true,key:"sk-test")) {
            await remote.Connect(token,"minicpm-o-5.5");
            remote.Session="desktop-should-not-leak";
            string outText="";
            await remote.Generate(new[]{new Turn("user","hi")},16,new Generation(),new Turn("assistant",""),(s,t)=>outText+=s,token);
            Check(remoteMock.StickyHeaders.Count==1 && remoteMock.StickyHeaders[0]==null && remoteMock.SessionHeaders[0]==null,
                "remote OpenAI-compatible endpoints never receive X-Arcane-Session-Id");
        }

        // 6. Wave EF: sticky X-Arcane-Session-Id captures echoed X-Arcane-Prefix-Restored & X-Arcane-Vision-* metadata.
        var metaMock=new V211Mock {EmitVisionHeaders=true};
        using (var host=new ArcaneServer("http://127.0.0.1:8001",metaMock)) {
            await host.Connect(token,"minicpm-o-5.5");
            host.Session="desktop-ec01";
            string outText="";
            await host.Generate(new[]{new Turn("user","hi")},16,new Generation(),new Turn("assistant",""),(s,t)=>outText+=s,token);
            Check(host.Restored==8273 && host.VisionRows==578 && host.VisionCached==true &&
                host.VisionEncodeMs==4.25 && host.VisionVitMs==18.5,
                "sticky v2.11 session captures X-Arcane-Prefix-Restored and X-Arcane-Vision-* headers");
            metaMock.EmitVisionHeaders=false;
            await host.Generate(new[]{new Turn("user","hi again")},16,new Generation(),new Turn("assistant",""),(s,t)=>outText+=s,token);
            Check(host.Restored==8273 && host.VisionRows==null && host.VisionCached==null &&
                host.VisionEncodeMs==null && host.VisionVitMs==null,
                "vision metadata headers reset cleanly on subsequent text-only generations");
        }

        // 7. Wave EF: Studio mode parses Caps.Context and Caps.Thinking; Speech rejects native_omni without --voice-server.
        var studioHealthObj=Json.Read(Json.Write(new {
            status="ok",native_omni=true,audio_helper=false,tts_helper=false,
            tts=new {enabled=false},
            client_capabilities=new {chat=true,vision=true,audio_input=false,audio_transcriptions=false,tts=false}
        }));
        Check(!Speech.OffersPcm(studioHealthObj) && !Speech.OffersStt(studioHealthObj),
            "Speech.OffersPcm and OffersStt return false for v2.11 native_omni /health without --voice-server");

        // Studio Connect reads context_length and thinking_control cleanly.
        var studioServerMock=new StudioV211Mock();
        using (var studioHost=new ArcaneServer("http://127.0.0.1:8001",studioServerMock)) {
            await studioHost.Connect(token,"minicpm-o-5.5");
            Check(studioHost.Arch=="studio" && studioHost.NativeOmni &&
                studioHost.Caps.Context==32768 && studioHost.Caps.Thinking &&
                studioHost.Caps.Images && studioHost.Caps.Video && !studioHost.Transcriptions,
                "Studio Connect parses context_length, thinking_control, and native_omni cleanly");
        }

        // 8. Wave EF: Wave DY 501 voice_server_required maps cleanly to ServerAdvice and Speech ServiceError.
        var advice501=ServerAdvice.Failure(501,"voice_server_required");
        Check(advice501!=null && advice501.Message.Contains("--voice-server"),
            "ServerAdvice.Failure maps Wave DY 501 voice_server_required to clear local guidance");

        string vsUrl="http://127.0.0.1:"+FreePort();
        using (var listener=new HttpListener()) {
            listener.Prefixes.Add(vsUrl+"/");
            listener.Start();
            var serve=Task.Run(async ()=>{
                for (int i=0;i<2;i++) {
                    var ctx=await listener.GetContextAsync();
                    using (var r=ctx.Response) {
                        r.StatusCode=501;
                        r.ContentType="application/json";
                        var body=Encoding.UTF8.GetBytes(Json.Write(new {error=new {
                            code="voice_server_required",
                            message="Native omni loaded; start --voice-server for /v1/audio/*"
                        }}));
                        r.Close(body,false);
                    }
                }
            });
            using (var sp=new Speech()) {
                ServiceError sttErr=null, ttsErr=null;
                try { sp.TranscribeFromServer(vsUrl,new byte[]{1,2,3,4},token); }
                catch (ServiceError ex) { sttErr=ex; }
                try { sp.Speak("hello",Speech.Native,vsUrl,(hz,b)=>{},token); }
                catch (ServiceError ex) { ttsErr=ex; }
                Check(sttErr?.Status==501 && sttErr.Code=="voice_server_required" &&
                    ttsErr?.Status==501 && ttsErr.Code=="voice_server_required",
                    "Speech.TranscribeFromServer and Speak surface structured 501 voice_server_required");
            }
            await serve;
        }

        // 9. Wave ES: v2.11 /health prefill_stall_timeout_s + #804 host_cache_budget + long-context timeout scaling.
        await CheckV211LongContextTimeoutAndHostCacheBudget();

        // 10. Wave FB: v2.11 Wave FA vision telemetry headers/payload, realtime video_policy + request_hd, and Wave EV/EW /health fields.
        await CheckWaveFBV211VisionPolicyAndRealtimeProtocol();

        // 11. Wave FK: #810 hot-swap 503/404 structured error classification, Retry-After bounds, and v2.11 numeric semver + SHA-256 verification.
        await CheckWaveFKV211SemverAnd810HotSwapErrors();
    }

    sealed class LongCtxBudgetMock : HttpMessageHandler
    {
        internal double? AdvertisedPrefillTimeoutSeconds;
        internal string BudgetStatus="unsafe";
        internal string BudgetWarning="Host KV cache budget exceeds available RAM: 6 replica(s) x 1024 MiB = 6144 MiB vs MemAvailable=4282 MiB";
        internal string CapSource="user_explicit";
        internal string BudgetScope="startup_plan";
        internal int? LiveMemAvailableMiB=3936;
        internal bool CancelDuringGenerate;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path=request.RequestUri.PathAndQuery;
            if (request.Method==HttpMethod.Get && path=="/health") {
                var budget=new System.Collections.Generic.Dictionary<string,object> {
                    ["budget_scope"]=BudgetScope,
                    ["cap_source"]=CapSource,
                    ["status"]=BudgetStatus,
                    ["warning"]=BudgetWarning,
                    ["live_mem_available_mib"]=LiveMemAvailableMiB
                };
                var payload=new System.Collections.Generic.Dictionary<string,object> {
                    ["status"]="ready",
                    ["model"]="deepseek-v4.1-flash",
                    ["arch"]="deepseek41",
                    ["slots"]=1,
                    ["max_context"]=1048576,
                    ["prefill_stall_timeout_s"]=AdvertisedPrefillTimeoutSeconds,
                    ["live_mem_available_mib"]=LiveMemAvailableMiB,
                    ["host_cache_budget"]=budget,
                    ["capabilities"]=new {sampling=true,json_schema=true},
                    ["client_capabilities"]=new {chat=true}
                };
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(payload),Encoding.UTF8,"application/json")
                };
            }
            if (request.Method==HttpMethod.Post && path=="/v1/chat/completions") {
                if (CancelDuringGenerate) {
                    await Task.Delay(Timeout.Infinite,token);
                }
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"longctx ok\"}}]}\n\ndata: [DONE]\n\n")
                };
            }
            throw new Exception("unexpected longctx mock path "+path);
        }
    }

    static async Task CheckV211LongContextTimeoutAndHostCacheBudget()
    {
        var token=CancellationToken.None;
        // Standard 300s /health keeps 600s client floor; 600s -> 660s; 1200s -> 1260s; huge value clamped to 4h.
        var mock=new LongCtxBudgetMock {AdvertisedPrefillTimeoutSeconds=1200.0};
        using (var host=new ArcaneServer("http://127.0.0.1:8001",mock)) {
            await host.Connect(token);
            Check(host.PrefillStallTimeoutSeconds==1200.0 &&
                host.GenerationTimeout()==TimeSpan.FromSeconds(1260) &&
                host.HostCacheStatus=="unsafe" &&
                host.HostCacheCapSource=="user_explicit" &&
                host.HostCacheBudgetScope=="startup_plan" &&
                host.LiveMemAvailableMiB==3936 &&
                host.HostCacheWarning!=null && host.HostCacheWarning.Contains("6144 MiB") &&
                host.RuntimeDetails.Contains("Host RAM warning: ") &&
                host.RuntimeDetails.Contains("6144 MiB"),
                "ReadV211Health and B70Route.Snapshot parse prefill_stall_timeout_s, host_cache_budget, live_mem_available_mib, and unsafe RAM warning");

            // User cancellation token still cancels immediately even with extended 1260s generation timeout.
            mock.CancelDuringGenerate=true;
            using (var cts=new CancellationTokenSource()) {
                cts.CancelAfter(40);
                bool canceled=false;
                try {
                    await host.Generate(new[]{new Turn("user","1M prompt")},16,new Generation(),
                        new Turn("assistant",""),(_,__)=>{},cts.Token);
                } catch (OperationCanceledException) { canceled=true; }
                Check(canceled,"user cancellation token cancels long-context generation immediately");
            }
            mock.CancelDuringGenerate=false;

            // Advisory-only warning (status=ok, cap_source=default) surfaces as Host RAM note, and 600s scales to 660s.
            mock.AdvertisedPrefillTimeoutSeconds=600.0;
            mock.BudgetStatus="ok";
            mock.CapSource="default";
            mock.BudgetWarning="Advisory: 1M FP4 KV snapshot exceeds 1024 MiB default.\nSet B70_HOST_CACHE_MB=2048 explicitly.";
            await host.Connect(token);
            Check(host.PrefillStallTimeoutSeconds==600.0 &&
                host.GenerationTimeout()==TimeSpan.FromSeconds(660) &&
                host.HostCacheCapSource=="default" &&
                host.RuntimeDetails.Contains("Host RAM note: Advisory:") &&
                !host.RuntimeDetails.Contains("Host RAM warning:"),
                "advisory host_cache_budget warning surfaces as Host RAM note and 600s scales GenerationTimeout to 660s");

            // 300s keeps 600s floor; absurdly large value clamps safely to 4h; null warning adds no RAM warning line.
            mock.AdvertisedPrefillTimeoutSeconds=300.0;
            mock.BudgetWarning=null;
            await host.Connect(token);
            Check(host.GenerationTimeout()==TimeSpan.FromMinutes(10) &&
                !host.RuntimeDetails.Contains("Host RAM"),
                "300s prefill timeout preserves 10-minute floor and omits RAM line when warning is absent");

            mock.AdvertisedPrefillTimeoutSeconds=999999.0;
            await host.Connect(token);
            Check(host.GenerationTimeout()==TimeSpan.FromHours(4),
                "excessive prefill_stall_timeout_s clamps safely to 4-hour maximum");
        }
    }

    sealed class WaveFBProtocolMock : HttpMessageHandler
    {
        internal bool EmitWave7SliceHeaders;
        internal bool EmitVisionMetaChunk;
        internal bool EmitLegacyVisionHeadersOnly;
        internal bool EmitExplicitOverrideBudget=true;
        internal bool EmitMinimalLegacyHealth;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var path=request.RequestUri.PathAndQuery;
            if (request.Method==HttpMethod.Get && path=="/health") {
                if (EmitMinimalLegacyHealth) {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                        Content=new StringContent(Json.Write(new {
                            status="ready",model="legacy-qwen",arch="qwen3",max_context=8192,
                            capabilities=new {sampling=true},client_capabilities=new {chat=true}
                        }),Encoding.UTF8,"application/json")
                    });
                }
                var budget=new System.Collections.Generic.Dictionary<string,object> {
                    ["budget_scope"]="startup_plan",
                    ["evaluated_at_utc"]="2026-12-31T02:20:00Z",
                    ["cap_source"]=EmitExplicitOverrideBudget ? "user_explicit" : "planner_auto",
                    ["explicit_override"]=EmitExplicitOverrideBudget,
                    ["per_replica_cap_mib"]=EmitExplicitOverrideBudget ? 448 : 419,
                    ["aggregate_cap_mib"]=EmitExplicitOverrideBudget ? 2688 : 2514,
                    ["mem_available_mib"]=3543,
                    ["live_mem_available_mib"]=3210,
                    ["headroom_after_cap_mib"]=EmitExplicitOverrideBudget ? -169 : 5,
                    ["status"]=EmitExplicitOverrideBudget ? "unsafe" : "ok",
                    ["warning"]=EmitExplicitOverrideBudget ? "Host KV cache budget exceeds available RAM" : null
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(new {
                        status="ready",model="minicpm-o-5.5",arch="qwen35moe",slots=1,max_context=131072,
                        native_omni=true,omni_video_streaming=true,vision_max_slice_nums_default=9,
                        prefill_stall_timeout_s=600.0,
                        live_mem_available_mib=3180,
                        host_cache_budget=budget,
                        capabilities=new {sampling=true,vision=true},
                        client_capabilities=new {chat=true,vision=true}
                    }),Encoding.UTF8,"application/json")
                });
            }
            if (request.Method==HttpMethod.Post && path=="/v1/chat/completions") {
                var sb=new StringBuilder();
                sb.Append("data: {\"choices\":[{\"delta\":{\"content\":\"vision reply\"}}]}\n\n");
                if (EmitVisionMetaChunk) {
                    var vm=new System.Collections.Generic.Dictionary<string,object> {
                        ["image_count"]=1,
                        ["vision_policy"]=EmitWave7SliceHeaders ? "exact_slice_cache" : "full",
                        ["scope_label"]=EmitWave7SliceHeaders ? "exact_slice_cache_lossless" : "fresh_full_detail",
                        ["effective_max_slice_nums"]=9,
                        ["rows"]=578,
                        ["cached"]=false,
                        ["vision_encode_ms"]=12.5,
                        ["vit_gpu_ms"]=8.25,
                        ["slice_cache_hits"]=EmitWave7SliceHeaders ? (object)6 : null,
                        ["slice_cache_misses"]=EmitWave7SliceHeaders ? (object)3 : null,
                        ["slice_cache_ms"]=EmitWave7SliceHeaders ? (object)0.45 : null
                    };
                    sb.Append("data: ").Append(Json.Write(new {
                        choices=new[]{new {delta=new {},finish_reason="stop"}},
                        usage=new {prompt_tokens=612,completion_tokens=4},
                        vision_meta=vm
                    })).Append("\n\n");
                }
                sb.Append("data: [DONE]\n\n");
                var resp=new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(sb.ToString(),Encoding.UTF8,"text/event-stream")
                };
                if (EmitWave7SliceHeaders) {
                    resp.Headers.Add("X-Arcane-Max-Slice-Nums","9");
                    resp.Headers.Add("X-Arcane-Vision-Policy","exact_slice_cache");
                    resp.Headers.Add("X-Arcane-Vision-Rows","578");
                    resp.Headers.Add("X-Arcane-Vision-Cached","0");
                    resp.Headers.Add("X-Arcane-Vision-Encode-Ms","12.5000");
                    resp.Headers.Add("X-Arcane-Vision-Vit-Ms","8.2500");
                    resp.Headers.Add("X-Arcane-Vision-Slice-Hits","6");
                    resp.Headers.Add("X-Arcane-Vision-Slice-Misses","3");
                } else if (EmitLegacyVisionHeadersOnly) {
                    resp.Headers.Add("X-Arcane-Vision-Rows","578");
                    resp.Headers.Add("X-Arcane-Vision-Cached","0");
                }
                return Task.FromResult(resp);
            }
            throw new Exception("unexpected Wave FB mock path "+path);
        }
    }

    static async Task CheckWaveFBV211VisionPolicyAndRealtimeProtocol()
    {
        var token=CancellationToken.None;

        // 1. ArcaneVideoPolicy defaults strictly to "full" and rejects invalid policy strings fail-closed.
        Check(ArcaneVideoPolicy.Normalize(null)=="full" &&
            ArcaneVideoPolicy.Normalize("")=="full" &&
            ArcaneVideoPolicy.Normalize("  FULL ")=="full" &&
            !ArcaneVideoPolicy.IsOptInNonDefault("full") &&
            ArcaneVideoPolicy.Normalize("exact_slice_cache")=="exact_slice_cache" &&
            ArcaneVideoPolicy.IsOptInNonDefault("exact_slice_cache") &&
            ArcaneVideoPolicy.Normalize("adaptive_overview")=="adaptive_overview" &&
            ArcaneVideoPolicy.IsOptInNonDefault("adaptive_overview") &&
            ArcaneVideoPolicy.Normalize("adaptive")=="adaptive",
            "ArcaneVideoPolicy normalizes canonical v2.11 policies and defaults strictly to full");

        bool badPolicyRejected=false;
        try { ArcaneVideoPolicy.Normalize("drop_everything"); }
        catch (ArgumentException) { badPolicyRejected=true; }
        Check(badPolicyRejected,"ArcaneVideoPolicy.Normalize rejects unknown video policies fail-closed");

        // 2. RealtimeVideoSessionOptions: default=full omits video_policy query; opt-in policies append it; session.update serializes cleanly.
        var defOpts=new RealtimeVideoSessionOptions();
        Check(defOpts.Policy=="full","RealtimeVideoSessionOptions defaults strictly to full");
        var defUri=defOpts.BuildRealtimeUri("http://127.0.0.1:8001","minicpm-o-5.5","ga");
        Check(defUri.AbsoluteUri=="ws://127.0.0.1:8001/v1/realtime?model=minicpm-o-5.5&protocol=ga",
            "default full realtime URI omits opt-in video_policy query for legacy compatibility");

        var scOpts=new RealtimeVideoSessionOptions {Policy="exact_slice_cache"};
        var scUri=scOpts.BuildRealtimeUri("https://127.0.0.1:8443","minicpm-o-5.5");
        Check(scUri.AbsoluteUri=="wss://127.0.0.1:8443/v1/realtime?model=minicpm-o-5.5&video_policy=exact_slice_cache",
            "opt-in exact_slice_cache appends video_policy query parameter over wss");

        var adapOpts=new RealtimeVideoSessionOptions {
            Policy="adaptive_overview",KeyframeIntervalFrames=4,KeyframeIntervalMs=2000,MaxPendingFrames=2
        };
        var adapUri=adapOpts.BuildRealtimeUri("http://127.0.0.1:8001");
        Check(adapUri.AbsoluteUri=="ws://127.0.0.1:8001/v1/realtime?video_policy=adaptive_overview",
            "opt-in adaptive_overview appends video_policy=adaptive_overview");
        var updObj=Json.Read(adapOpts.SerializeSessionUpdate());
        var updVideo=Json.Get(Json.Get(updObj,"session"),"video");
        Check(Json.Str(updObj,"type")=="session.update" &&
            Json.Str(updVideo,"policy")=="adaptive_overview" &&
            Equals(Json.Get(updVideo,"keyframe_interval_frames"),4) &&
            Equals(Json.Get(updVideo,"keyframe_interval_ms"),2000) &&
            Equals(Json.Get(updVideo,"max_pending_frames"),2),
            "RealtimeVideoSessionOptions.SerializeSessionUpdate emits exact session.video contract");

        // 3. RealtimeVideoEvents: input_video_buffer.request_hd, append, clear, reset, and processed event parsing.
        var hdObj=Json.Read(RealtimeVideoEvents.SerializeRequestHd("user_zoom"));
        Check(Json.Str(hdObj,"type")=="input_video_buffer.request_hd" && Json.Str(hdObj,"reason")=="user_zoom",
            "RealtimeVideoEvents.SerializeRequestHd emits input_video_buffer.request_hd with reason");
        var hdDefault=Json.Read(RealtimeVideoEvents.SerializeRequestHd());
        Check(Json.Str(hdDefault,"reason")=="on_demand","SerializeRequestHd defaults reason to on_demand");

        bool ctrlReasonRejected=false;
        try { RealtimeVideoEvents.SerializeRequestHd("bad\nreason"); }
        catch (ArgumentException) { ctrlReasonRejected=true; }
        Check(ctrlReasonRejected,"SerializeRequestHd rejects control characters in reason");

        var appendObj=Json.Read(RealtimeVideoEvents.SerializeAppendFrame(2,2,new byte[12],150,requestHd:true,hdReason:"ocr_focus"));
        Check(Json.Str(appendObj,"type")=="input_video_buffer.append" &&
            Equals(Json.Get(appendObj,"width"),2) && Equals(Json.Get(appendObj,"height"),2) &&
            Equals(Json.Get(appendObj,"timestamp_ms"),150) &&
            Equals(Json.Get(appendObj,"request_hd"),true) && Json.Str(appendObj,"hd_reason")=="ocr_focus" &&
            Convert.FromBase64String(Json.Str(appendObj,"rgb_base64")).Length==12,
            "RealtimeVideoEvents.SerializeAppendFrame validates RGB24 byte length and encodes request_hd");

        // Parse Wave 7 processed event WITH engine slice-cache counters AND pre-Wave-7 event WITHOUT counters.
        string w7ProcJson=Json.Write(new {
            type="input_video_buffer.processed",frame_seq=3,frame_id="f3",image_id="img3",timestamp_ms=300,
            policy="exact_slice_cache",scope_label="exact_slice_cache_lossless",max_slice_nums=9,
            is_fresh_full_detail=false,is_hd_frame=true,hd_reason="",cached_slices=6,total_slices=9,
            engine_slice_cache_supported=true,engine_slice_hits=6,engine_slice_misses=3,engine_slice_cache_ms=0.45,
            vit_batch_yields=1,prefill_chunk_yields=2
        });
        Check(RealtimeVideoEvents.TryParseProcessedEvent(w7ProcJson,out var w7Ev) &&
            w7Ev.Policy=="exact_slice_cache" && w7Ev.ScopeLabel=="exact_slice_cache_lossless" &&
            w7Ev.MaxSliceNums==9 && w7Ev.EngineSliceCacheSupported==true &&
            w7Ev.EngineSliceHits==6 && w7Ev.EngineSliceMisses==3 && w7Ev.EngineSliceCacheMs==0.45 &&
            w7Ev.CachedSlices==6 && w7Ev.TotalSlices==9 && w7Ev.VitBatchYields==1 && w7Ev.PrefillChunkYields==2,
            "TryParseProcessedEvent surfaces exact Wave 7 slice-cache counters and yields");

        string preW7ProcJson=Json.Write(new {
            type="input_video_buffer.committed",frame_seq=1,timestamp_ms=100,max_slice_nums=9,
            engine_slice_cache_supported=false
        });
        Check(RealtimeVideoEvents.TryParseProcessedEvent(preW7ProcJson,out var preEv) &&
            preEv.Policy=="full" && preEv.EngineSliceCacheSupported==false &&
            preEv.EngineSliceHits==null && preEv.EngineSliceMisses==null && preEv.EngineSliceCacheMs==null,
            "TryParseProcessedEvent defaults policy to full and keeps absent slice-cache counters null");

        Check(RealtimeVideoEvents.TryParseHdRequestedEvent(
            Json.Write(new {type="input_video_buffer.hd_requested",reason="user_zoom",pending_hd=true}),
            out string hdReasonParsed,out bool hdPending) && hdReasonParsed=="user_zoom" && hdPending,
            "TryParseHdRequestedEvent parses input_video_buffer.hd_requested");

        // 4. End-to-end ArcaneServer Wave EV/EW /health + Wave FA vision headers & SSE vision_meta parsing.
        var mock=new WaveFBProtocolMock {EmitWave7SliceHeaders=true,EmitVisionMetaChunk=true,EmitExplicitOverrideBudget=true};
        using (var host=new ArcaneServer("http://127.0.0.1:8001",mock)) {
            await host.Connect(token);
            Check(host.HostCacheBudget!=null &&
                host.HostCacheCapSource=="user_explicit" &&
                host.HostCacheExplicitOverride==true &&
                host.HostCacheBudget.ExplicitOverride==true &&
                host.HostCachePerReplicaCapMiB==448 &&
                host.HostCacheAggregateCapMiB==2688 &&
                host.HostCacheHeadroomAfterCapMiB==-169 &&
                host.LiveMemAvailableMiB==3180 &&
                host.HostCacheBudget.StartupMemAvailableMiB==3543 &&
                host.HostCacheEvaluatedAtUtc=="2026-12-31T02:20:00Z" &&
                host.PrefillStallTimeoutSeconds==600.0 &&
                host.RealtimeUri().AbsoluteUri=="ws://127.0.0.1:8001/v1/realtime" &&
                host.RealtimeUri(adapOpts,"ga").AbsoluteUri=="ws://127.0.0.1:8001/v1/realtime?protocol=ga&video_policy=adaptive_overview",
                "ArcaneServer exposes Wave EV/EW /health host_cache_budget DTO including explicit_override, headroom, and caps");

            string replyText="";
            await host.Generate(new[]{new Turn("user","describe")},16,new Generation(),new Turn("assistant",""),(s,t)=>replyText+=s,token);
            Check(replyText=="vision reply" &&
                host.VisionPolicy=="exact_slice_cache" &&
                host.VisionScopeLabel=="exact_slice_cache_lossless" &&
                host.VisionEffectiveMaxSliceNums==9 &&
                host.VisionSliceHits==6 &&
                host.VisionSliceMisses==3 &&
                host.VisionSliceCacheMs==0.45 &&
                host.LastVisionTelemetry!=null &&
                host.LastVisionTelemetry.VisionPolicy=="exact_slice_cache" &&
                host.LastVisionTelemetry.SliceCacheMs==0.45,
                "ArcaneServer parses Wave FA X-Arcane-Vision-* headers and SSE vision_meta slice-cache telemetry");

            // Pre-Wave-7 full vision turn (no slice hits/misses/ms): defaults strictly to full, NEVER fabricates hits!
            mock.EmitWave7SliceHeaders=false;
            mock.EmitVisionMetaChunk=true;
            await host.Generate(new[]{new Turn("user","describe again")},16,new Generation(),new Turn("assistant",""),(_,__)=>{},token);
            Check(host.VisionPolicy=="full" &&
                host.VisionScopeLabel=="fresh_full_detail" &&
                host.VisionSliceHits==null &&
                host.VisionSliceMisses==null &&
                host.VisionSliceCacheMs==null,
                "pre-Wave-7 vision_meta defaults strictly to full and never fabricates slice-cache hits");

            // Legacy vision headers without X-Arcane-Vision-Policy default strictly to "full" with null slice counters.
            mock.EmitVisionMetaChunk=false;
            mock.EmitLegacyVisionHeadersOnly=true;
            await host.Generate(new[]{new Turn("user","legacy vision")},16,new Generation(),new Turn("assistant",""),(_,__)=>{},token);
            Check(host.VisionPolicy=="full" && host.VisionRows==578 &&
                host.VisionSliceHits==null && host.VisionSliceMisses==null && host.VisionSliceCacheMs==null,
                "legacy vision headers without policy default strictly to full with null slice-cache counters");

            // Planner-auto clamped /health reports explicit_override=false, cap_source=planner_auto, headroom=+5.
            mock.EmitExplicitOverrideBudget=false;
            await host.Connect(token);
            Check(host.HostCacheCapSource=="planner_auto" &&
                host.HostCacheExplicitOverride==false &&
                host.HostCachePerReplicaCapMiB==419 &&
                host.HostCacheAggregateCapMiB==2514 &&
                host.HostCacheHeadroomAfterCapMiB==5,
                "planner_auto /health exposes explicit_override=false and positive clamped headroom");

            // Backward compatibility: reconnecting to minimal legacy /health resets all v2.11 host-cache fields to null.
            mock.EmitMinimalLegacyHealth=true;
            await host.Connect(token);
            Check(host.HostCacheBudget==null &&
                host.HostCacheExplicitOverride==null &&
                host.HostCacheCapSource==null &&
                host.LiveMemAvailableMiB==null &&
                host.PrefillStallTimeoutSeconds==null,
                "reconnecting to a legacy server without v2.11 /health fields resets all budget DTO properties to null");
        }
    }

    sealed class StudioV211Mock : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            string path=request.RequestUri.AbsolutePath;
            if (path.EndsWith("/health")) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(new {
                        status="ok",studio=true,native_omni=true,omni_video_streaming=true,
                        vision_max_slice_nums_default=9,audio_helper=false,tts_helper=false,
                        tts=new {enabled=false},
                        capabilities=new {sampling=true,json_schema=true},
                        client_capabilities=new {chat=true,vision=true,audio_transcriptions=false,tts=false}
                    }))
                });
            }
            if (path.EndsWith("/v1/models")) {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content=new StringContent(Json.Write(new {data=new[]{new {
                        id="minicpm-o-5.5",kind="llm",native_omni=true,vision=true,
                        context_length=32768,thinking_control=true,input_modalities=new[]{"text","image"}
                    }}}))
                });
            }
            throw new Exception("unexpected studio mock path "+path);
        }
    }

    static async Task CheckB70Bookmark()
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/b70-review-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneDesktopTest-"+Guid.NewGuid());
        string url="http://127.0.0.1:"+FreePort();
        var book=new ConnectionBook(Path.ChangeExtension(prefs.HistoryPath,".connections"));
        book.Update(new ConnectionProfile(url,"saved"));
        var chat=new ChatWindow(prefs);
        T Find<T>(string name) where T:FrameworkElement => (T)chat.Window.FindName(name);
        try {
            using (var mock=new HttpListener()) {
                mock.Prefixes.Add(url+"/");
                mock.Start();
                chat.OpenServerDialog();
                var choices=Find<ComboBox>("ConnectionList");
                choices.SelectedItem=choices.Items.Cast<ComboBoxItem>().Single(item=>item.Tag is ConnectionProfile);
                var models=Find<ComboBox>("ServerModel");
                var connect=Find<Button>("Connect");
                async Task Offer(string name) {
                    connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var incoming=mock.GetContextAsync();
                    if (await Task.WhenAny(incoming,Task.Delay(5000))!=incoming) throw new Exception("No model lookup");
                    var ctx=await incoming;
                    if (ctx.Request.HttpMethod!="GET" || ctx.Request.RawUrl!="/health") throw new Exception("Expected health only");
                    using (var response=ctx.Response) {
                        response.Close(Encoding.UTF8.GetBytes(Json.Write(new {model=name,arch="test",capabilities=new {}})),false);
                    }
                    for (int i=0;i<100 && !connect.IsEnabled;i++) await Task.Delay(10);
                }
                await Offer("replacement");
                Check(chat.server==null && Equals(models.SelectedItem,"replacement") && Equals(connect.Content,"Use model"),
                    "a different single model at a saved address requires explicit review");
                await Offer("different");
                Check(chat.server==null && models.Items.Count==0 && Equals(connect.Content,"Connect") &&
                    Find<TextBlock>("ConnectError").Text.Contains("Reconnect"),"a changed model invalidates the old picker and allows rediscovery");
                await Offer("replacement");
                await Offer("replacement");
                var saved=new ConnectionBook(Path.ChangeExtension(prefs.HistoryPath,".connections"));
                Check(chat.server?.Model=="replacement" && saved.Saved.Single().Model=="saved",
                    "reviewed replacement connects without editing the original bookmark");
            }
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }

    static async Task CheckWaveFKV211SemverAnd810HotSwapErrors()
    {
        var token = CancellationToken.None;

        // 1. Numeric semver ordering: v2.11.1 > v2.11 > v2.10 > v2.9 (NEVER lexicographic '9' > '1')!
        var unsorted = new[] {
            "arcane-v2.9-universal-bmg_g31-ubuntu2404-x86_64",
            "arcane-v2.11-universal-bmg_g31-ubuntu2404-x86_64",
            "unversioned-bundle",
            "arcane-v2.10-universal-bmg_g31-ubuntu2404-x86_64",
            "arcane-v2.11.1-universal-bmg_g31-ubuntu2404-x86_64"
        };
        var ordered = ArcaneReleaseVersion.OrderNewestFirst(unsorted);
        Check(ordered.SequenceEqual(new[] {
            "arcane-v2.11.1-universal-bmg_g31-ubuntu2404-x86_64",
            "arcane-v2.11-universal-bmg_g31-ubuntu2404-x86_64",
            "arcane-v2.10-universal-bmg_g31-ubuntu2404-x86_64",
            "arcane-v2.9-universal-bmg_g31-ubuntu2404-x86_64",
            "unversioned-bundle"
        }), "ArcaneReleaseVersion.OrderNewestFirst ranks v2.11.1 > v2.11 > v2.10 > v2.9 > unversioned");
        Check(ArcaneReleaseVersion.TryParse("arcane-v2.11-universal", out int maj, out int min, out int pat) &&
            maj == 2 && min == 11 && pat == 0 &&
            ArcaneReleaseVersion.Compare("v2.11", "v2.9") > 0 &&
            ArcaneReleaseVersion.Compare("v2.10", "v2.9") > 0,
            "ArcaneReleaseVersion.TryParse normalizes 2-part versions and compares numerically");

        // 2. Manifest binary SHA-256 verification (valid, mismatch, missing, path traversal fail-closed).
        string tmpBundle = Path.Combine(Path.GetTempPath(), "arcane-fk-bundle-" + Guid.NewGuid().ToString("N"));
        try {
            string binDir = Path.Combine(tmpBundle, "bin");
            Directory.CreateDirectory(binDir);
            byte[] payload = Encoding.UTF8.GetBytes("arcane-v2.11-binary");
            string binPath = Path.Combine(binDir, "arcane.exe");
            File.WriteAllBytes(binPath, payload);
            string goodHash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                goodHash = BitConverter.ToString(sha.ComputeHash(payload)).Replace("-", "").ToLowerInvariant();

            var validManifest = Json.Read(Json.Write(new {
                binaries = new { engine = new { path = "bin/arcane.exe", sha256 = goodHash } }
            }));
            Check(ArcaneReleaseVersion.VerifyManifestBinaries(tmpBundle, validManifest, out string okErr) && okErr == null,
                "ArcaneReleaseVersion.VerifyManifestBinaries accepts valid SHA-256 binary");

            var badHashManifest = Json.Read(Json.Write(new {
                binaries = new { engine = new { path = "bin/arcane.exe", sha256 = new string('0', 64) } }
            }));
            Check(!ArcaneReleaseVersion.VerifyManifestBinaries(tmpBundle, badHashManifest, out string badHashErr) &&
                badHashErr != null && badHashErr.Contains("SHA-256 mismatch"),
                "ArcaneReleaseVersion.VerifyManifestBinaries rejects tampered binary checksum");

            var missingManifest = Json.Read(Json.Write(new {
                binaries = new { engine = new { path = "bin/missing.exe", sha256 = goodHash } }
            }));
            Check(!ArcaneReleaseVersion.VerifyManifestBinaries(tmpBundle, missingManifest, out string missErr) &&
                missErr != null && missErr.Contains("Missing binary"),
                "ArcaneReleaseVersion.VerifyManifestBinaries rejects missing binary");

            var travManifest = Json.Read(Json.Write(new {
                binaries = new { engine = new { path = "../outside.exe", sha256 = goodHash } }
            }));
            Check(!ArcaneReleaseVersion.VerifyManifestBinaries(tmpBundle, travManifest, out string travErr) &&
                travErr != null && travErr.Contains("escapes bundle root"),
                "ArcaneReleaseVersion.VerifyManifestBinaries rejects path traversal outside bundle root");
        } finally {
            if (Directory.Exists(tmpBundle)) Directory.Delete(tmpBundle, true);
        }

        // 3. Retry-After parsing bounds (integer, missing, invalid, <=0, clamped ceiling, HTTP-date).
        var fixedNow = new DateTimeOffset(2026, 12, 31, 3, 30, 0, TimeSpan.Zero);
        Check(ServerAdvice.ParseRetryAfterHeaderValue("2", fixedNow) == 2 &&
            ServerAdvice.ParseRetryAfterHeaderValue(" 1 ", fixedNow) == 1 &&
            ServerAdvice.ParseRetryAfterHeaderValue("999999", fixedNow) == ServerAdvice.MaxRetryAfterSeconds &&
            ServerAdvice.ParseRetryAfterHeaderValue("0", fixedNow) == null &&
            ServerAdvice.ParseRetryAfterHeaderValue("-5", fixedNow) == null &&
            ServerAdvice.ParseRetryAfterHeaderValue("bad hint", fixedNow) == null &&
            ServerAdvice.ParseRetryAfterHeaderValue(null, fixedNow) == null &&
            ServerAdvice.ParseRetryAfterHeaderValue(fixedNow.AddSeconds(45).ToString("R"), fixedNow) == 45 &&
            ServerAdvice.ParseRetryAfterHeaderValue(fixedNow.AddSeconds(-10).ToString("R"), fixedNow) == null &&
            ServerAdvice.ParseRetryAfterHeaderValue(fixedNow.AddDays(5).ToString("R"), fixedNow) == ServerAdvice.MaxRetryAfterSeconds,
            "ServerAdvice.ParseRetryAfterHeaderValue handles integer, HTTP-date, invalid, <=0, and ceiling clamping");

        // 4. Wave FD/FG #810 hot-swap error classification end-to-end through ArcaneServer.Generate!
        var mock = new B70Mock();
        using (var host = new ArcaneServer("http://127.0.0.1:8001", mock) { Model = "muse" }) {
            async Task<ServerAdvice> ExpectAdvice(Func<HttpResponseMessage> resp) {
                mock.Problem = resp;
                try {
                    await host.Generate(new[] { new Turn("user", "Hello") }, 16, new Generation(),
                        new Turn("assistant", ""), (_, t) => { }, token);
                    throw new Exception("Expected ServerAdvice");
                } catch (ServerAdvice ex) {
                    Check(!ex.Message.Contains("private"), "ServerAdvice must never leak untrusted server error body");
                    return ex;
                }
            }

            var loading = await ExpectAdvice(() => B70Mock.Reject(503,
                new { error = new { code = "model_loading", message = "private loading" } }, "2"));
            Check(loading.StatusCode == 503 && loading.ErrorCode == "model_loading" &&
                loading.IsTransient && loading.IsModelSwap && !loading.RefreshModels &&
                loading.RetryAfterSeconds == 2 && loading.Message.Contains("loading") && loading.Message.Contains("2 seconds."),
                "503 model_loading + Retry-After: 2 classifies as transient model swap");

            var reloading = await ExpectAdvice(() => B70Mock.Reject(503,
                new { error = new { code = "model_reloading", message = "private reloading" } }, "2"));
            Check(reloading.StatusCode == 503 && reloading.ErrorCode == "model_reloading" &&
                reloading.IsTransient && reloading.IsModelSwap && !reloading.RefreshModels &&
                reloading.RetryAfterSeconds == 2 && reloading.Message.Contains("reloading") && reloading.Message.Contains("2 seconds."),
                "503 model_reloading + Retry-After: 2 classifies as transient model swap");

            var reloadingNoRetry = await ExpectAdvice(() => B70Mock.Reject(503,
                new { error = new { code = "model_reloading", message = "private no retry" } }, null));
            Check(reloadingNoRetry.StatusCode == 503 && reloadingNoRetry.ErrorCode == "model_reloading" &&
                reloadingNoRetry.IsTransient && reloadingNoRetry.IsModelSwap &&
                reloadingNoRetry.RetryAfterSeconds == null && reloadingNoRetry.Message.Contains("shortly"),
                "503 model_reloading without Retry-After still classifies as transient swap (not fatal IOException)");

            var unloading = await ExpectAdvice(() => B70Mock.Reject(503,
                new { error = new { code = "model_unloading", message = "private unloading" } }, "1"));
            Check(unloading.StatusCode == 503 && unloading.ErrorCode == "model_unloading" &&
                unloading.IsTransient && unloading.IsModelSwap && unloading.RefreshModels &&
                unloading.RetryAfterSeconds == 1 && unloading.Message.Contains("unloading") && unloading.Message.Contains("1 second."),
                "503 model_unloading + Retry-After: 1 classifies as transient swap with model refresh");

            var notFound = await ExpectAdvice(() => B70Mock.Reject(404,
                new { error = new { code = "model_not_found", message = "private not found" } }, null));
            Check(notFound.StatusCode == 404 && notFound.ErrorCode == "model_not_found" &&
                !notFound.IsTransient && !notFound.IsModelSwap && notFound.RefreshModels &&
                notFound.RetryAfterSeconds == null && notFound.Message.Contains("no longer available"),
                "404 model_not_found classifies cleanly as non-transient missing model requiring refresh");
        }

        // 5. Speech.TranscribeFromServer surfaces structured ServiceError for 503 model_reloading + 404 model_not_found.
        string spUrl = "http://127.0.0.1:" + FreePort();
        using (var listener = new HttpListener()) {
            listener.Prefixes.Add(spUrl + "/");
            listener.Start();
            var serve = Task.Run(async () => {
                var responses = new (int status, string retry, string code)[] {
                    (503, "2", "model_reloading"),
                    (404, null, "model_not_found")
                };
                foreach (var item in responses) {
                    var ctx = await listener.GetContextAsync();
                    using (var r = ctx.Response) {
                        r.StatusCode = item.status;
                        r.ContentType = "application/json";
                        if (item.retry != null) r.AddHeader("Retry-After", item.retry);
                        var body = Encoding.UTF8.GetBytes(Json.Write(new {
                            error = new { code = item.code, message = "private speech body" }
                        }));
                        r.Close(body, false);
                    }
                }
            });
            using (var sp = new Speech()) {
                ServiceError e503 = null, e404 = null;
                try { sp.TranscribeFromServer(spUrl, new byte[] { 1, 2, 3, 4 }, token); }
                catch (ServiceError ex) { e503 = ex; }
                try { sp.TranscribeFromServer(spUrl, new byte[] { 1, 2, 3, 4 }, token); }
                catch (ServiceError ex) { e404 = ex; }
                Check(e503 != null && e503.Status == 503 && e503.Code == "model_reloading" &&
                    e503.IsTransient && e503.IsModelSwap && e503.RetryAfterSeconds == 2 &&
                    !e503.Message.Contains("private"),
                    "Speech.TranscribeFromServer surfaces structured transient 503 model_reloading ServiceError");
                Check(e404 != null && e404.Status == 404 && e404.Code == "model_not_found" &&
                    !e404.IsTransient && !e404.IsModelSwap && e404.RetryAfterSeconds == null &&
                    !e404.Message.Contains("private"),
                    "Speech.TranscribeFromServer surfaces structured 404 model_not_found ServiceError");
            }
            await serve;
        }
    }

    sealed class HangingSseStream : Stream
    {
        readonly byte[] initial;
        int offset;
        readonly TaskCompletionSource<bool> release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal HangingSseStream(string initialText) { initial = Encoding.UTF8.GetBytes(initialText); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int off, int count) => ReadAsync(buffer, off, count, CancellationToken.None).GetAwaiter().GetResult();
        public override async Task<int> ReadAsync(byte[] buffer, int off, int count, CancellationToken ct)
        {
            if (offset < initial.Length) {
                int n = Math.Min(count, initial.Length - offset);
                Buffer.BlockCopy(initial, offset, buffer, off, n);
                offset += n;
                return n;
            }
            // Deliberately ignore ct and Dispose to reproduce .NET Framework network streams that outlive cancellation.
            await release.Task.ConfigureAwait(false);
            return 0;
        }
        protected override void Dispose(bool disposing)
        {
            // Keep release uncompleted to prove ReadStreamLineAsync does not hang on stubborn streams.
            base.Dispose(disposing);
        }
        public override long Seek(long o, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int off, int count) => throw new NotSupportedException();
    }

    sealed class WaveFSMock : HttpMessageHandler
    {
        internal object HealthBody;
        internal Func<HttpRequestMessage, HttpResponseMessage> PostHandler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri.AbsolutePath == "/health") {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(Json.Write(HealthBody), Encoding.UTF8, "application/json")
                });
            }
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/v1/chat/completions") {
                return Task.FromResult(PostHandler(request));
            }
            throw new Exception("unexpected WaveFSMock path " + request.RequestUri.PathAndQuery);
        }
    }

    static async Task CheckWaveFSThinkingControlAndStreamingAudit()
    {
        var token = CancellationToken.None;
        // 1. ReadV211Health parses client_capabilities.thinking_control cleanly (true, false, legacy fallback for lfm2moe/deepseek41/muse-glimmer).
        var mock = new WaveFSMock();
        using (var host = new ArcaneServer("http://127.0.0.1:8001", mock)) {
            mock.HealthBody = new {
                status = "ready", model = "lfm2.5-24b-a2b", arch = "lfm2moe", max_context = 32768,
                client_capabilities = new { chat = true, thinking_control = true, json_schema = true }
            };
            await host.Connect(token);
            Check(host.ThinkingControl == true && host.Caps.Thinking,
                "ReadV211Health parses client_capabilities.thinking_control=true for lfm2moe");

            mock.HealthBody = new {
                status = "ready", model = "llama-plain", arch = "llama", max_context = 8192,
                client_capabilities = new { chat = true, thinking_control = false }
            };
            await host.Connect(token);
            Check(host.ThinkingControl == false && !host.Caps.Thinking,
                "ReadV211Health parses client_capabilities.thinking_control=false");

            foreach (var arch in new[] { "lfm2moe", "deepseek41", "muse-glimmer" }) {
                mock.HealthBody = new {
                    status = "ready", model = "m-" + arch, arch, max_context = 8192,
                    capabilities = new { chat = true }
                };
                await host.Connect(token);
                Check(host.ThinkingControl == null && host.Caps.Thinking,
                    "legacy /health fallback without client_capabilities recognizes thinking arch " + arch);
            }

            // 2. Request() emits strict JSON booleans + reasoning_effort="none" on Off/Structured (never string "false").
            mock.HealthBody = new {
                status = "ready", model = "lfm2.5-24b-a2b", arch = "lfm2moe", max_context = 32768,
                client_capabilities = new { chat = true, thinking_control = true, json_schema = true }
            };
            await host.Connect(token);
            var turns = new[] { new Turn("user", "hi") };
            var reqOff = Json.Map(Json.Read(host.Request(turns, 64, new Generation { Thinking = "Off" })));
            Check(reqOff["enable_thinking"] is bool bOff && !bOff && Equals(reqOff["reasoning_effort"], "none"),
                "ArcaneServer.Request(Off) emits boolean enable_thinking=false and reasoning_effort=none");

            var reqJson = Json.Map(Json.Read(host.Request(turns, 64, new Generation { Format = "JSON object" })));
            Check(reqJson["enable_thinking"] is bool bJson && !bJson && Equals(reqJson["reasoning_effort"], "none"),
                "ArcaneServer.Request(JSON) emits boolean enable_thinking=false and reasoning_effort=none");

            var reqOn = Json.Map(Json.Read(host.Request(turns, 64, new Generation { Thinking = "On" })));
            Check(reqOn["enable_thinking"] is bool bOn && bOn && !reqOn.ContainsKey("reasoning_effort"),
                "ArcaneServer.Request(On) emits boolean enable_thinking=true without reasoning_effort override");

            var reqAuto = Json.Map(Json.Read(host.Request(turns, 64, new Generation { Thinking = "Auto" })));
            Check(!reqAuto.ContainsKey("enable_thinking") && !reqAuto.ContainsKey("reasoning_effort"),
                "ArcaneServer.Request(Auto) omits thinking overrides");

            // 3. LocalApi.ChatRequest honors reasoning_effort, reasoning.effort, thinking.type=disabled, and rejects string "false".
            var thinkModel = new BrowserModel("lfm2.5-24b-a2b", "lfm2moe", new Features { Thinking = true, Sampling = true, Json = true });
            var plainModel = new BrowserModel("llama", "llama", new Features { Thinking = false, Sampling = true });
            var baseMsgs = new[] { new { role = "user", content = "hi" } };
            foreach (var payload in new object[] {
                new { messages = baseMsgs, reasoning_effort = "none" },
                new { messages = baseMsgs, reasoning_effort = "off" },
                new { messages = baseMsgs, chat_template_kwargs = new { reasoning_effort = "disabled" } },
                new { messages = baseMsgs, reasoning = new { effort = "none" } },
                new { messages = baseMsgs, thinking = new { type = "disabled" } },
                new { messages = baseMsgs, thinking = false },
                new { messages = baseMsgs, enable_thinking = false, reasoning_effort = "high" }
            }) {
                var parsed = new ChatRequest(Json.Read(Json.Write(payload)), thinkModel);
                Check(parsed.Options.Thinking == "Off", "LocalApi ChatRequest maps off toggle to Thinking=Off");
            }
            var parsedHigh = new ChatRequest(Json.Read(Json.Write(new { messages = baseMsgs, reasoning_effort = "high" })), thinkModel);
            Check(parsedHigh.Options.Thinking == "On", "LocalApi ChatRequest maps reasoning_effort=high to Thinking=On");
            foreach (var badPayload in new object[] {
                new { messages = baseMsgs, enable_thinking = "false" },
                new { messages = baseMsgs, reasoning_effort = "turbo" },
                new { messages = baseMsgs, thinking = new { type = "bogus" } }
            }) {
                bool rejected400 = false;
                try { _ = new ChatRequest(Json.Read(Json.Write(badPayload)), thinkModel); }
                catch (ServiceError ex) when (ex.Status == 400) { rejected400 = true; }
                Check(rejected400, "LocalApi ChatRequest rejects malformed thinking/reasoning_effort with HTTP 400");
            }
            bool rejectedUnsupported = false;
            try { _ = new ChatRequest(Json.Read(Json.Write(new { messages = baseMsgs, reasoning_effort = "high" })), plainModel); }
            catch (ServiceError ex) when (ex.Status == 400 && ex.Code == "unsupported_input") { rejectedUnsupported = true; }
            Check(rejectedUnsupported, "LocalApi ChatRequest rejects reasoning_effort=high on non-thinking model");

            // 4. SSE & cancellation/timeout fixes in ArcaneServer.GenerateOnce():
            // (a) Empty data: keepalive line skipped cleanly
            mock.PostHandler = _ => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("data:\n\ndata:   \n\ndata: {\"choices\":[{\"delta\":{\"content\":\"kept\"}}]}\n\ndata: [DONE]\n\n")
            };
            string keptOut = "";
            await host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (s, _) => keptOut += s, token);
            Check(keptOut == "kept", "SSE parser ignores empty data: keepalive lines cleanly");

            // (b) Malformed mid-stream JSON raises clean IOException (not raw ArgumentException)
            mock.PostHandler = _ => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("data: {not-valid-json\n\n")
            };
            bool malformedIo = false;
            try { await host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (_, __) => { }, token); }
            catch (IOException ex) when (ex.Message.Contains("Malformed stream event")) { malformedIo = true; }
            Check(malformedIo, "malformed mid-stream SSE JSON raises clean IOException");

            // (c) Missing/null tool_calls[].index raises IOException instead of silently corrupting index 0
            mock.HealthBody = new {
                status = "ready", model = "lfm2.5-24b-a2b", arch = "lfm2moe", max_context = 32768, tool_dialect = "lfm3",
                client_capabilities = new { chat = true, thinking_control = true }
            };
            await host.Connect(token);
            mock.PostHandler = _ => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"id\":\"c1\",\"function\":{\"name\":\"ping\",\"arguments\":\"{}\"}}]}}]}\n\ndata: [DONE]\n\n")
            };
            bool badToolIdx = false;
            try {
                await host.Generate(turns, 16, new Generation {
                    ToolText = "[{\"type\":\"function\",\"function\":{\"name\":\"ping\",\"parameters\":{\"type\":\"object\"}}}]"
                }, new Turn("assistant", ""), (_, __) => { }, token);
            } catch (IOException ex) when (ex.Message.Contains("Invalid tool index")) { badToolIdx = true; }
            Check(badToolIdx, "missing/null SSE tool_calls[].index fails closed with Invalid tool index");

            // (d) Stubborn mid-stream SSE read cancels promptly with OperationCanceledException (not ObjectDisposedException or hang)
            mock.PostHandler = _ => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StreamContent(new HangingSseStream("data: {\"choices\":[{\"delta\":{\"content\":\"part\"}}]}\n\n"))
            };
            using (var cts = new CancellationTokenSource()) {
                string partial = "";
                cts.CancelAfter(60);
                bool canceledCleanly = false;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try {
                    await host.Generate(turns, 16, new Generation(), new Turn("assistant", ""), (s, _) => partial += s, cts.Token);
                } catch (OperationCanceledException) { canceledCleanly = true; }
                sw.Stop();
                Check(canceledCleanly && partial == "part" && sw.ElapsedMilliseconds < 2000,
                    "cancelling mid-stream SSE on a stubborn stream raises OperationCanceledException promptly");
            }
        }
    }

    sealed class WaveGZUpstreamMock : HttpMessageHandler
    {
        internal int PostCount;
        internal string LastPath;
        internal string LastBody;
        internal System.Collections.Generic.Dictionary<string, string> LastHeaders =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal object HealthPayload = new {
            status = "ready",
            arcane_version = "arcane-v2.11-universal",
            model = "Qwen4-35B-A3B-XeBit4",
            arch = "qwen4exp",
            max_context = 131072,
            tool_dialect = "qwen4",
            client_capabilities = new {
                chat = true, sampling = true, thinking_control = true, json_schema = true, vision = true
            }
        };
        internal Func<HttpRequestMessage, int, HttpResponseMessage> OnPost;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var path = request.RequestUri.PathAndQuery;
            if (request.Method == HttpMethod.Get && path == "/health") {
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(Json.Write(HealthPayload), Encoding.UTF8, "application/json")
                };
            }
            if (request.Method == HttpMethod.Post) {
                int call = Interlocked.Increment(ref PostCount);
                LastPath = path;
                LastBody = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                LastHeaders.Clear();
                foreach (var h in request.Headers)
                    LastHeaders[h.Key] = string.Join(", ", h.Value);
                if (OnPost != null) return OnPost(request, call);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    static async Task CheckWaveGZCodingAgentBridgeAndV211Release()
    {
        var token = CancellationToken.None;
        var mock = new WaveGZUpstreamMock();
        var delays = new System.Collections.Generic.List<int>();

        using (var upstream = new ArcaneServer("http://127.0.0.1:8011", mock)) {
            upstream.RetryDelayAsync = (ms, ct) => {
                ct.ThrowIfCancellationRequested();
                delays.Add(ms);
                return Task.CompletedTask;
            };
            await upstream.Connect(token);

            // 1. ArcaneReleaseVersion wired into ArcaneServer /health version detection.
            Check(upstream.ServerVersion == "arcane-v2.11-universal" && upstream.IsAtLeastV211,
                "ArcaneServer reads arcane_version and verifies IsAtLeastV211");
            Check(ArcaneReleaseVersion.IsAtLeast("arcane-v2.11.1-universal") &&
                ArcaneReleaseVersion.IsAtLeast("arcane-v2.11-universal") &&
                !ArcaneReleaseVersion.IsAtLeast("arcane-v2.10-universal") &&
                !ArcaneReleaseVersion.IsAtLeast("arcane-v2.9-universal") &&
                !ArcaneReleaseVersion.IsAtLeast(null),
                "ArcaneReleaseVersion.IsAtLeast enforces numeric semver >= v2.11");

            // 2. VerifyReleaseManifestFile & SelectNewestVerifiedBundle (numeric order + SHA-256 tamper rejection).
            string tempRoot = Path.Combine(Path.GetTempPath(), "arcane-wavegz-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try {
                Func<string, string, byte[], bool, string> writeBundle = (folderName, tag, payload, corruptSha) => {
                    string dir = Path.Combine(tempRoot, folderName);
                    Directory.CreateDirectory(Path.Combine(dir, "bin"));
                    string binPath = Path.Combine(dir, "bin", "b70_engine");
                    File.WriteAllBytes(binPath, payload);
                    string sha;
                    using (var hasher = System.Security.Cryptography.SHA256.Create())
                        sha = BitConverter.ToString(hasher.ComputeHash(payload)).Replace("-", "").ToLowerInvariant();
                    if (corruptSha) sha = new string('0', 64);
                    File.WriteAllText(Path.Combine(dir, "manifest.json"), Json.Write(new {
                        release = tag,
                        binaries = new {
                            engine = new { path = "bin/b70_engine", sha256 = sha }
                        }
                    }), Encoding.UTF8);
                    return dir;
                };

                string b29 = writeBundle("arcane-v2.9-universal", "arcane-v2.9-universal", Encoding.UTF8.GetBytes("v29"), false);
                string b210 = writeBundle("arcane-v2.10-universal", "arcane-v2.10-universal", Encoding.UTF8.GetBytes("v210"), false);
                string b211 = writeBundle("arcane-v2.11-universal", "arcane-v2.11-universal", Encoding.UTF8.GetBytes("v211"), false);

                Check(ArcaneReleaseVersion.VerifyReleaseManifestFile(b211, Path.Combine(b211, "manifest.json"),
                    out string parsedTag, out string manifestErr, ArcaneReleaseVersion.RecommendedEngineRelease) &&
                    parsedTag == "arcane-v2.11-universal" && manifestErr == null,
                    "VerifyReleaseManifestFile passes valid v2.11 bundle with SHA-256 verification");
                Check(!ArcaneReleaseVersion.VerifyReleaseManifestFile(b210, Path.Combine(b210, "manifest.json"),
                    out _, out string minErr, ArcaneReleaseVersion.RecommendedEngineRelease) &&
                    minErr != null && minErr.Contains("older than required minimum"),
                    "VerifyReleaseManifestFile rejects bundle older than minimum v2.11");

                string chosen = ArcaneReleaseVersion.SelectNewestVerifiedBundle(
                    new[] { b29, b211, b210 }, out string chosenVer, out string selErr,
                    ArcaneReleaseVersion.RecommendedEngineRelease);
                Check(chosen == b211 && chosenVer == "arcane-v2.11-universal" && selErr == null,
                    "SelectNewestVerifiedBundle chooses numeric v2.11 over v2.9/v2.10");

                // Corrupt v2.11 SHA-256 -> falls back cleanly to verified v2.10 when minimum is v2.10, and fails when minimum is v2.11!
                string b211Bad = writeBundle("arcane-v2.11-universal-bad", "arcane-v2.11-universal", Encoding.UTF8.GetBytes("tampered"), true);
                string fallback = ArcaneReleaseVersion.SelectNewestVerifiedBundle(
                    new[] { b29, b211Bad, b210 }, out string fbVer, out string fbErr, "arcane-v2.10-universal");
                Check(fallback == b210 && fbVer == "arcane-v2.10-universal" && fbErr == null,
                    "SelectNewestVerifiedBundle skips SHA-256 tampered v2.11 and falls back to verified v2.10");
                string strictFail = ArcaneReleaseVersion.SelectNewestVerifiedBundle(
                    new[] { b29, b211Bad, b210 }, out _, out string strictErr, ArcaneReleaseVersion.RecommendedEngineRelease);
                Check(strictFail == null && strictErr != null,
                    "SelectNewestVerifiedBundle fails closed when no verified >= v2.11 bundle exists");
            } finally {
                try { Directory.Delete(tempRoot, true); } catch { }
            }

            // 3. #810 503 Retry-After bounded backoff on ProxyPostAsync + non-retryable guards.
            delays.Clear();
            mock.PostCount = 0;
            mock.OnPost = (_, call) => {
                if (call == 1) return B70Mock.Reject(503, new { error = new { code = "model_loading", message = "loading" } }, "2");
                if (call == 2) return B70Mock.Reject(503, new { error = new { code = "model_reloading", message = "reloading" } }, "1");
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{\"id\":\"ok-after-swap\"}", Encoding.UTF8, "application/json")
                };
            };
            using (var resp = await upstream.ProxyPostAsync("v1/chat/completions", Encoding.UTF8.GetBytes("{\"messages\":[]}"), null, token)) {
                string txt = await resp.Content.ReadAsStringAsync();
                Check(resp.StatusCode == HttpStatusCode.OK && txt.Contains("ok-after-swap") &&
                    mock.PostCount == 3 && delays.Count == 2 && delays[0] == 2000 && delays[1] == 1000,
                    "#810 503 model_loading/model_reloading retries transparently with exact Retry-After delays");
            }

            // Clamped Retry-After + total delay budget exhaustion returns final 503 cleanly.
            delays.Clear();
            mock.PostCount = 0;
            mock.OnPost = (_, __) => B70Mock.Reject(503, new { error = new { code = "model_loading", message = "still loading" } }, "999");
            using (var resp = await upstream.ProxyPostAsync("v1/chat/completions", Encoding.UTF8.GetBytes("{}"), null, token)) {
                Check((int)resp.StatusCode == 503 && delays.Count == 2 && delays[0] == 10000 && delays[1] == 10000 && mock.PostCount == 3,
                    "#810 Retry-After: 999 clamps to 10s/step and stops at 25s total cap");
            }

            // Non-retryable 404, 429, 503 idle, 503 error, and 503 admission rejected MUST NOT retry!
            foreach (var nr in new Func<HttpResponseMessage>[] {
                () => B70Mock.Reject(404, new { error = new { code = "model_not_found" } }),
                () => B70Mock.Reject(429, new { error = new { code = "rate_limited" } }, "1"),
                () => B70Mock.Reject(503, new { status = "idle", error = "idle" }, "1"),
                () => B70Mock.Reject(503, new { status = "error", error = "broken" }, "1"),
                () => B70Mock.Reject(503, new { error = "full" }, "1", rejected: true)
            }) {
                delays.Clear();
                mock.PostCount = 0;
                mock.OnPost = (_, __) => nr();
                using (var resp = await upstream.ProxyPostAsync("v1/messages", Encoding.UTF8.GetBytes("{}"), null, token)) {
                    Check(mock.PostCount == 1 && delays.Count == 0,
                        "non-retryable status " + (int)resp.StatusCode + " does not trigger hot-swap backoff");
                }
            }

            // Cancellation during Retry-After backoff aborts immediately.
            using (var cts = new CancellationTokenSource()) {
                upstream.RetryDelayAsync = (ms, ct) => Task.Delay(ms, ct);
                mock.PostCount = 0;
                mock.OnPost = (_, __) => B70Mock.Reject(503, new { error = new { code = "model_loading" } }, "10");
                cts.CancelAfter(40);
                bool cancelled = false;
                try {
                    using (await upstream.ProxyPostAsync("v1/responses", Encoding.UTF8.GetBytes("{}"), null, cts.Token)) { }
                } catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled && mock.PostCount == 1, "hot-swap backoff honors CancellationToken immediately");
                upstream.RetryDelayAsync = (ms, ct) => { ct.ThrowIfCancellationRequested(); delays.Add(ms); return Task.CompletedTask; };
            }

            // 4. LocalApi coding-agent bridge (/v1/chat/completions tools+stop+image_url+large max_tokens,
            //    /v1/messages Anthropic streaming+non-streaming, /v1/responses OpenAI streaming+non-streaming).
            var speech = new Speech();
            using (var api = new LocalApi(new ServiceOptions { Port = FreePort() }, speech, (job, ct) => { }))
            using (var client = Browser(api)) {
                // Without Upstream: /v1/messages and /v1/responses fail closed with 503 upstream_required,
                // and local BrowserModel STILL rejects tools cleanly (conservative local guard preserved).
                var localModel = new BrowserModel("tiny-0.5b", "qwen2", new Features { Context = 4096, Sampling = true });
                api.Selected = localModel;
                api.Upstream = null;

                var noUpMsg = await client.PostAsync("v1/messages", Post(new { model = "local", messages = new[] { new { role = "user", content = "hi" } } }));
                Check((int)noUpMsg.StatusCode == 503 && (await noUpMsg.Content.ReadAsStringAsync()).Contains("upstream_required"),
                    "/v1/messages returns 503 upstream_required when no ArcaneServer is connected");
                var noUpResp = await client.PostAsync("v1/responses", Post(new { model = "local", input = "hi" }));
                Check((int)noUpResp.StatusCode == 503 && (await noUpResp.Content.ReadAsStringAsync()).Contains("upstream_required"),
                    "/v1/responses returns 503 upstream_required when no ArcaneServer is connected");
                var localTools = await client.PostAsync("v1/chat/completions", Post(new {
                    model = "local",
                    messages = new[] { new { role = "user", content = "hi" } },
                    tools = new[] { new { type = "function", function = new { name = "f" } } }
                }));
                Check((int)localTools.StatusCode == 400, "local in-process BrowserModel preserves conservative tool guard");

                // Connect Upstream (arcane-v2.11-universal): /health & /v1/models reflect upstream coding-agent bridge.
                api.Upstream = upstream;
                var h = Json.Read(await client.GetStringAsync("health"));
                Check(Json.Flag(h, "upstream_connected") && Json.Flag(h, "coding_agent_proxy") &&
                    Json.Flag(h, "v211_compatible") && Json.Str(h, "server_version") == "arcane-v2.11-universal" &&
                    Json.Flag(Json.Get(h, "capabilities"), "tools") && Json.Flag(Json.Get(h, "capabilities"), "vision"),
                    "LocalApi /health advertises upstream coding_agent_proxy, v211_compatible, tools, and vision");
                var m = Json.Read(await client.GetStringAsync("v1/models"));
                var mlist = (object[])Json.Get(m, "data");
                Check(mlist.Length == 1 && Json.Str(mlist[0], "id") == "Qwen4-35B-A3B-XeBit4",
                    "LocalApi /v1/models exposes connected upstream flagship model");

                // (a) /v1/chat/completions with tools, tool_choice, stop, penalties, image_url, max_tokens=32768, 300 messages, model="local":
                mock.OnPost = (_, __) => {
                    var r = new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent("{\"id\":\"cmpl-1\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"tool_calls\":[{\"id\":\"tc1\",\"type\":\"function\",\"function\":{\"name\":\"read_file\",\"arguments\":\"{\\\"path\\\":\\\"a.cs\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}",
                            Encoding.UTF8, "application/json")
                    };
                    r.Headers.TryAddWithoutValidation("X-Arcane-Prefix-Restored", "16384");
                    return r;
                };
                var manyMsgs = Enumerable.Range(0, 299).Select(i => (object)new { role = (i % 2 == 0 ? "user" : "assistant"), content = "m" + i }).ToList();
                manyMsgs.Add(new {
                    role = "user",
                    content = new object[] {
                        new { type = "text", text = "inspect" },
                        new { type = "image_url", image_url = new { url = "data:image/png;base64,AAAA" } }
                    }
                });
                var chatResp = await client.PostAsync("v1/chat/completions", Post(new {
                    model = "local",
                    messages = manyMsgs,
                    max_tokens = 32768,
                    stop = new[] { "</tool>" },
                    presence_penalty = 0.2,
                    frequency_penalty = 0.1,
                    tool_choice = "auto",
                    tools = new[] { new { type = "function", function = new { name = "read_file", parameters = new { type = "object" } } } }
                }));
                string chatTxt = await chatResp.Content.ReadAsStringAsync();
                var sentObj = Json.Read(mock.LastBody);
                var sentMsgs = Json.Get(sentObj, "messages") as object[];
                var sentStops = Json.Get(sentObj, "stop") as object[];
                var sentTools = Json.Get(sentObj, "tools") as object[];
                var sentLastParts = sentMsgs != null && sentMsgs.Length == 300
                    ? Json.Get(sentMsgs[299], "content") as object[] : null;
                Check(chatResp.StatusCode == HttpStatusCode.OK && mock.LastPath == "/v1/chat/completions" &&
                    Json.Str(sentObj, "model") == "Qwen4-35B-A3B-XeBit4" &&
                    Equals(Json.Get(sentObj, "max_tokens"), 32768) &&
                    Json.Str(sentObj, "tool_choice") == "auto" &&
                    sentStops != null && sentStops.Length == 1 && Equals(sentStops[0], "</tool>") &&
                    sentTools != null && sentTools.Length == 1 && Json.Str(Json.Get(sentTools[0], "function"), "name") == "read_file" &&
                    sentLastParts != null && sentLastParts.Length == 2 && Json.Str(sentLastParts[1], "type") == "image_url" &&
                    chatTxt.Contains("tool_calls") &&
                    chatResp.Headers.GetValues("X-Arcane-Prefix-Restored").Single() == "16384",
                    "LocalApi /v1/chat/completions forwards tools, stop, penalties, image_url, 32768 max_tokens, 300 msgs, and X-Arcane headers");

                // (b) /v1/messages (Anthropic Claude Code) streaming SSE + header forwarding + error status preservation:
                mock.OnPost = (_, __) => {
                    var r = new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent("event: message_start\ndata: {\"type\":\"message_start\"}\n\nevent: content_block_delta\ndata: {\"delta\":{\"text\":\"hello claude\"}}\n\n",
                            Encoding.UTF8, "text/event-stream")
                    };
                    r.Headers.TryAddWithoutValidation("request-id", "req_anth_1");
                    return r;
                };
                using (var anthReq = new HttpRequestMessage(HttpMethod.Post, "v1/messages") {
                    Content = Post(new { model = "local", max_tokens = 4096, stream = true, messages = new[] { new { role = "user", content = "hi" } } })
                }) {
                    anthReq.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                    anthReq.Headers.TryAddWithoutValidation("anthropic-beta", "prompt-caching-2024-07-31");
                    anthReq.Headers.TryAddWithoutValidation("X-Arcane-Session-Id", "claude-sess-1");
                    using (var anthResp = await client.SendAsync(anthReq)) {
                        string sse = await anthResp.Content.ReadAsStringAsync();
                        Check(anthResp.StatusCode == HttpStatusCode.OK && mock.LastPath == "/v1/messages" &&
                            mock.LastHeaders["anthropic-version"] == "2023-06-01" &&
                            mock.LastHeaders["anthropic-beta"] == "prompt-caching-2024-07-31" &&
                            mock.LastHeaders["X-Arcane-Session-Id"] == "claude-sess-1" &&
                            anthResp.Content.Headers.ContentType.MediaType == "text/event-stream" &&
                            anthResp.Headers.GetValues("request-id").Single() == "req_anth_1" &&
                            sse.Contains("hello claude"),
                            "LocalApi /v1/messages proxies Anthropic SSE stream and headers cleanly for Claude Code");
                    }
                }

                // (c) /v1/responses (OpenAI Codex) non-streaming + upstream 400 error body preservation:
                mock.OnPost = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{\"id\":\"resp_1\",\"output_text\":\"codex ok\"}", Encoding.UTF8, "application/json")
                };
                var respOk = await client.PostAsync("v1/responses", Post(new { model = "local", input = "fix bug" }));
                string respTxt = await respOk.Content.ReadAsStringAsync();
                Check(respOk.StatusCode == HttpStatusCode.OK && mock.LastPath == "/v1/responses" &&
                    mock.LastBody.Contains("\"Qwen4-35B-A3B-XeBit4\"") && respTxt.Contains("codex ok"),
                    "LocalApi /v1/responses proxies OpenAI Responses JSON cleanly for Codex");

                mock.OnPost = (_, __) => new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content = new StringContent("{\"error\":{\"type\":\"invalid_request_error\",\"message\":\"bad tool schema\"}}",
                        Encoding.UTF8, "application/json")
                };
                var resp400 = await client.PostAsync("v1/responses", Post(new { input = "bad" }));
                string errTxt = await resp400.Content.ReadAsStringAsync();
                Check((int)resp400.StatusCode == 400 && errTxt.Contains("bad tool schema"),
                    "LocalApi upstream proxy preserves upstream HTTP 400 status and JSON error body verbatim");
            }
        }
    }

    sealed class LoopbackWsMockServer : IDisposable
    {
        readonly System.Net.Sockets.TcpListener listener;
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        readonly System.Collections.Concurrent.ConcurrentQueue<string> received =
            new System.Collections.Concurrent.ConcurrentQueue<string>();
        readonly Task acceptTask;
        System.Net.Sockets.NetworkStream activeStream;
        readonly object writeLock = new object();

        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        internal Uri UriFor(string pathAndQuery) => new Uri("ws://127.0.0.1:" + Port + pathAndQuery);
        internal string LastRequestPath { get; private set; }
        internal string LastAuthorization { get; private set; }
        internal Action<string, LoopbackWsMockServer> OnClientText { get; set; }

        internal LoopbackWsMockServer()
        {
            listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            acceptTask = Task.Run(() => AcceptLoopAsync(cts.Token));
        }

        internal string[] ReceivedSnapshot() => received.ToArray();

        internal void SendText(string text)
        {
            var payload = Encoding.UTF8.GetBytes(text);
            SendFrame(0x81, payload);
        }

        internal void SendClose()
        {
            SendFrame(0x88, new byte[] { 0x03, 0xE8 }); // 1000 NormalClosure
        }

        void SendFrame(byte finOpcode, byte[] payload)
        {
            var stream = activeStream;
            if (stream == null) return;
            lock (writeLock) {
                using (var ms = new MemoryStream()) {
                    ms.WriteByte(finOpcode);
                    if (payload.Length < 126) {
                        ms.WriteByte((byte)payload.Length);
                    } else if (payload.Length <= 65535) {
                        ms.WriteByte(126);
                        ms.WriteByte((byte)((payload.Length >> 8) & 0xFF));
                        ms.WriteByte((byte)(payload.Length & 0xFF));
                    } else {
                        ms.WriteByte(127);
                        long len = payload.Length;
                        for (int i = 7; i >= 0; i--) ms.WriteByte((byte)((len >> (8 * i)) & 0xFF));
                    }
                    ms.Write(payload, 0, payload.Length);
                    var frame = ms.ToArray();
                    try {
                        stream.Write(frame, 0, frame.Length);
                        stream.Flush();
                    } catch { }
                }
            }
        }

        async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested) {
                System.Net.Sockets.TcpClient client = null;
                try {
                    var accept = listener.AcceptTcpClientAsync();
                    if (await Task.WhenAny(accept, Task.Delay(Timeout.Infinite, token)).ConfigureAwait(false) != accept)
                        return;
                    client = await accept.ConfigureAwait(false);
                } catch {
                    return;
                }
                _ = Task.Run(() => HandleClientAsync(client, token));
            }
        }

        static async Task<bool> ReadExactAsync(Stream stream, byte[] buf, int count, CancellationToken token)
        {
            int offset = 0;
            while (offset < count) {
                int n = await stream.ReadAsync(buf, offset, count - offset, token).ConfigureAwait(false);
                if (n <= 0) return false;
                offset += n;
            }
            return true;
        }

        async Task HandleClientAsync(System.Net.Sockets.TcpClient client, CancellationToken token)
        {
            using (client)
            using (var stream = client.GetStream()) {
                var headerBuf = new MemoryStream();
                var one = new byte[1];
                while (!token.IsCancellationRequested) {
                    int n = await stream.ReadAsync(one, 0, 1, token).ConfigureAwait(false);
                    if (n <= 0) return;
                    headerBuf.WriteByte(one[0]);
                    if (headerBuf.Length >= 4) {
                        var arr = headerBuf.ToArray();
                        int l = arr.Length;
                        if (arr[l - 4] == '\r' && arr[l - 3] == '\n' && arr[l - 2] == '\r' && arr[l - 1] == '\n')
                            break;
                    }
                }
                string reqText = Encoding.ASCII.GetString(headerBuf.ToArray());
                var lines = reqText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return;
                var parts = lines[0].Split(' ');
                LastRequestPath = parts.Length >= 2 ? parts[1] : "";
                string wsKey = null;
                LastAuthorization = null;
                foreach (var line in lines.Skip(1)) {
                    int colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    string name = line.Substring(0, colon).Trim();
                    string val = line.Substring(colon + 1).Trim();
                    if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase)) wsKey = val;
                    if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)) LastAuthorization = val;
                }
                if (string.IsNullOrEmpty(wsKey)) return;
                string acceptVal;
                using (var sha1 = System.Security.Cryptography.SHA1.Create()) {
                    acceptVal = Convert.ToBase64String(sha1.ComputeHash(
                        Encoding.ASCII.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                }
                string handshake = "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Sec-WebSocket-Accept: " + acceptVal + "\r\n\r\n";
                var hsBytes = Encoding.ASCII.GetBytes(handshake);
                await stream.WriteAsync(hsBytes, 0, hsBytes.Length, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
                activeStream = stream;

                var hdr2 = new byte[2];
                while (!token.IsCancellationRequested) {
                    if (!await ReadExactAsync(stream, hdr2, 2, token).ConfigureAwait(false)) break;
                    int opcode = hdr2[0] & 0x0F;
                    bool masked = (hdr2[1] & 0x80) != 0;
                    long len = hdr2[1] & 0x7F;
                    if (len == 126) {
                        var ext = new byte[2];
                        if (!await ReadExactAsync(stream, ext, 2, token).ConfigureAwait(false)) break;
                        len = (ext[0] << 8) | ext[1];
                    } else if (len == 127) {
                        var ext = new byte[8];
                        if (!await ReadExactAsync(stream, ext, 8, token).ConfigureAwait(false)) break;
                        len = 0;
                        for (int i = 0; i < 8; i++) len = (len << 8) | ext[i];
                    }
                    var mask = new byte[4];
                    if (masked && !await ReadExactAsync(stream, mask, 4, token).ConfigureAwait(false)) break;
                    var payload = new byte[len];
                    if (len > 0 && !await ReadExactAsync(stream, payload, (int)len, token).ConfigureAwait(false)) break;
                    if (masked) {
                        for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];
                    }
                    if (opcode == 0x8) {
                        SendClose();
                        break;
                    }
                    if (opcode == 0x9) {
                        SendFrame(0x8A, payload);
                        continue;
                    }
                    if (opcode == 0x1) {
                        string msg = Encoding.UTF8.GetString(payload);
                        received.Enqueue(msg);
                        try { OnClientText?.Invoke(msg, this); } catch { }
                    }
                }
            }
        }

        public void Dispose()
        {
            try { cts.Cancel(); } catch { }
            try { listener.Stop(); } catch { }
            try { acceptTask.Wait(500); } catch { }
            cts.Dispose();
        }
    }

    static async Task CheckWaveHcRealtimeCatalogAndModelHost()
    {
        // 1. /v1/realtime ClientWebSocket client (ArcaneRealtimeClient) over loopback WebSocket mock server
        using (var wsMock = new LoopbackWsMockServer()) {
            var processedEv = new TaskCompletionSource<RealtimeVideoProcessedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            var hdEv = new TaskCompletionSource<Tuple<string, bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var audioEv = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var transcriptEv = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var staleFlag = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var freshText = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var doneEv = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var staleLeaked = false;

            wsMock.OnClientText = (raw, srv) => {
                var obj = Json.Read(raw);
                string kind = Json.Str(obj, "type");
                if (kind == RealtimeVideoEvents.TypeAppend) {
                    srv.SendText(Json.Write(new {
                        type = RealtimeVideoEvents.TypeProcessed,
                        frame_seq = 1,
                        frame_id = "f1",
                        policy = ArcaneVideoPolicy.ExactSliceCache,
                        max_slice_nums = 9,
                        is_fresh_full_detail = true,
                        engine_slice_cache_supported = true,
                        engine_slice_hits = 6,
                        engine_slice_misses = 3,
                        engine_slice_cache_ms = 0.42
                    }));
                } else if (kind == RealtimeVideoEvents.TypeRequestHd) {
                    srv.SendText(Json.Write(new {
                        type = RealtimeVideoEvents.TypeHdRequested,
                        reason = Json.Str(obj, "reason"),
                        pending_hd = true
                    }));
                } else if (kind == "session.update") {
                    string reqPol = Json.Str(Json.Get(Json.Get(obj, "session"), "video"), "policy");
                    if (reqPol == ArcaneVideoPolicy.AdaptiveOverview) {
                        // Mirror real universal_server.py (173db7d8): adaptive_overview normalizes to adaptive.
                        srv.SendText(Json.Write(new {
                            type = "session.updated",
                            session = new { video = new { policy = ArcaneVideoPolicy.Adaptive } }
                        }));
                    }
                } else if (kind == "response.cancel") {
                    string cancelledId = Json.Str(obj, "prompt_id");
                    // Race a stale delta for the cancelled prompt_id to prove suppression!
                    srv.SendText(Json.Write(new {
                        type = "response.text.delta",
                        prompt_id = cancelledId,
                        delta = "STALE_SHOULD_NOT_EMIT"
                    }));
                    srv.SendText(Json.Write(new {
                        type = "response.audio.delta",
                        prompt_id = cancelledId,
                        delta = Convert.ToBase64String(new byte[] { 9, 9, 9, 9 })
                    }));
                } else if (kind == "response.create") {
                    string pid = Json.Str(obj, "prompt_id");
                    if (pid == "prompt_fresh_2") {
                        srv.SendText(Json.Write(new {
                            type = "response.audio.delta",
                            prompt_id = pid,
                            delta = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 })
                        }));
                        srv.SendText(Json.Write(new {
                            type = "response.audio_transcript.delta",
                            prompt_id = pid,
                            delta = "Seeing your screen."
                        }));
                        srv.SendText(Json.Write(new {
                            type = "response.text.delta",
                            prompt_id = pid,
                            delta = "fresh omni reply"
                        }));
                        srv.SendText(Json.Write(new {
                            type = "response.done",
                            response_id = "resp_omni_2",
                            prompt_id = pid
                        }));
                    }
                }
            };

            var opts = new RealtimeVideoSessionOptions {
                Policy = ArcaneVideoPolicy.ExactSliceCache,
                KeyframeIntervalFrames = 8,
                MaxPendingFrames = 4
            };
            Uri wsUri = opts.BuildRealtimeUri("http://127.0.0.1:" + wsMock.Port, "MiniCPM-o-5.5", "ga");
            using (var rt = new ArcaneRealtimeClient()) {
                rt.EventReceived += ev => {
                    if (ev.IsStalePrompt && ev.TextDelta == "STALE_SHOULD_NOT_EMIT")
                        staleFlag.TrySetResult(true);
                };
                rt.TextDelta += (pid, delta) => {
                    if (delta == "STALE_SHOULD_NOT_EMIT") staleLeaked = true;
                    if (pid == "prompt_fresh_2") freshText.TrySetResult(delta);
                };
                rt.AudioDelta += (pid, pcm) => {
                    if (pid != "prompt_fresh_2") staleLeaked = true;
                    else audioEv.TrySetResult(pcm);
                };
                rt.AudioTranscriptDelta += (_, delta) => transcriptEv.TrySetResult(delta);
                rt.VideoProcessed += ev => processedEv.TrySetResult(ev);
                rt.HdRequested += (reason, pending) => hdEv.TrySetResult(Tuple.Create(reason, pending));
                rt.ResponseDone += (_, pid) => doneEv.TrySetResult(pid);

                await rt.ConnectAsync(wsUri, "secret-token-hc", opts, CancellationToken.None);
                Check(rt.IsConnected && rt.RequestedVideoPolicy == ArcaneVideoPolicy.ExactSliceCache &&
                    rt.ActiveVideoPolicy == null && !rt.IsVideoPolicyConfirmed &&
                    wsMock.LastAuthorization == "Bearer secret-token-hc" &&
                    wsMock.LastRequestPath.Contains("video_policy=exact_slice_cache") &&
                    wsMock.LastRequestPath.Contains("model=MiniCPM-o-5.5"),
                    "ArcaneRealtimeClient connects with bearer auth, query params, and unconfirmed opt-in exact_slice_cache");

                var policyUpdatedEv = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                rt.VideoPolicyUpdated += p => policyUpdatedEv.TrySetResult(p);

                await rt.UpdateSessionAsync(new RealtimeVideoSessionOptions { Policy = ArcaneVideoPolicy.AdaptiveOverview },
                    instructions: "Be concise.", voice: "af_heart", modalities: new[] { "text", "audio" });
                await Task.WhenAny(policyUpdatedEv.Task, Task.Delay(4000));
                Check(policyUpdatedEv.Task.IsCompleted &&
                    rt.RequestedVideoPolicy == ArcaneVideoPolicy.AdaptiveOverview &&
                    rt.ActiveVideoPolicy == ArcaneVideoPolicy.Adaptive &&
                    rt.IsVideoPolicyConfirmed &&
                    ArcaneVideoPolicy.AreEquivalent(rt.RequestedVideoPolicy, rt.ActiveVideoPolicy),
                    "ArcaneRealtimeClient cleanly accepts server-normalized policy='adaptive' when requesting 'adaptive_overview'");

                await rt.AppendAudioAsync(new byte[] { 10, 20, 30, 40 });
                await rt.CommitAudioAsync();
                await rt.AppendVideoFrameAsync(2, 2, new byte[12], 1234L);
                await rt.RequestHdAsync("user_inspect");
                await rt.SendUserTextAsync("What is on screen?");

                string p1 = await rt.CreateResponseAsync("prompt_cancel_1");
                Check(p1 == "prompt_cancel_1" && rt.ActivePromptId == "prompt_cancel_1",
                    "ArcaneRealtimeClient tracks ActivePromptId on CreateResponseAsync");
                await rt.CancelResponseAsync();
                Check(rt.ActivePromptId == null, "CancelResponseAsync clears ActivePromptId");

                string p2 = await rt.CreateResponseAsync("prompt_fresh_2");
                Check(p2 == "prompt_fresh_2", "CreateResponseAsync starts replacement prompt_id");

                var completed = await Task.WhenAll(
                    Task.WhenAny(processedEv.Task, Task.Delay(4000)),
                    Task.WhenAny(hdEv.Task, Task.Delay(4000)),
                    Task.WhenAny(staleFlag.Task, Task.Delay(4000)),
                    Task.WhenAny(audioEv.Task, Task.Delay(4000)),
                    Task.WhenAny(transcriptEv.Task, Task.Delay(4000)),
                    Task.WhenAny(freshText.Task, Task.Delay(4000)),
                    Task.WhenAny(doneEv.Task, Task.Delay(4000)));
                Check(processedEv.Task.IsCompleted && processedEv.Task.Result.EngineSliceHits == 6 &&
                    processedEv.Task.Result.Policy == ArcaneVideoPolicy.ExactSliceCache,
                    "ArcaneRealtimeClient decodes input_video_buffer.processed telemetry");
                Check(hdEv.Task.IsCompleted && hdEv.Task.Result.Item1 == "user_inspect" && hdEv.Task.Result.Item2,
                    "ArcaneRealtimeClient decodes input_video_buffer.hd_requested");
                Check(staleFlag.Task.IsCompleted && !staleLeaked,
                    "ArcaneRealtimeClient marks and suppresses stale text/audio deltas for cancelled prompt_id");
                Check(audioEv.Task.IsCompleted && audioEv.Task.Result.SequenceEqual(new byte[] { 1, 2, 3, 4 }) &&
                    transcriptEv.Task.IsCompleted && transcriptEv.Task.Result == "Seeing your screen." &&
                    freshText.Task.IsCompleted && freshText.Task.Result == "fresh omni reply" &&
                    doneEv.Task.IsCompleted && doneEv.Task.Result == "prompt_fresh_2" &&
                    rt.LastCompletedPromptId == "prompt_fresh_2",
                    "ArcaneRealtimeClient streams live duplex PCM audio, transcript, text, and response.done");

                await rt.ResetSessionAsync();
                await rt.CloseAsync();
                var sentTypes = wsMock.ReceivedSnapshot()
                    .Select(s => Json.Str(Json.Read(s), "type")).ToArray();
                Check(sentTypes.Contains("session.update") &&
                    sentTypes.Contains("input_audio_buffer.append") &&
                    sentTypes.Contains("input_audio_buffer.commit") &&
                    sentTypes.Contains("input_audio_buffer.clear") &&
                    sentTypes.Contains(RealtimeVideoEvents.TypeAppend) &&
                    sentTypes.Contains(RealtimeVideoEvents.TypeRequestHd) &&
                    sentTypes.Contains(RealtimeVideoEvents.TypeReset) &&
                    sentTypes.Contains("response.cancel"),
                    "ArcaneRealtimeClient sends full /v1/realtime omni voice + video + reset frame sequence");

                rt.Dispose();
                rt.Dispose(); // idempotent
                bool disposedRejected = false;
                try { await rt.AppendAudioAsync(new byte[] { 1, 2 }); }
                catch (ObjectDisposedException) { disposedRejected = true; }
                Check(disposedRejected, "ArcaneRealtimeClient disposal is idempotent and rejects post-dispose sends");
            }

            // Pre-cancelled connect must throw OperationCanceledException cleanly without leaking.
            using (var cancelled = new CancellationTokenSource())
            using (var rt2 = new ArcaneRealtimeClient()) {
                cancelled.Cancel();
                bool threw = false;
                try { await rt2.ConnectAsync(wsMock.UriFor("/v1/realtime"), null, null, cancelled.Token); }
                catch (OperationCanceledException) { threw = true; }
                Check(threw && !rt2.IsConnected, "ArcaneRealtimeClient honors pre-cancelled connect token");
            }
        }

        // 2. Upgraded Catalog.cs Tier-1/Tier-2 hardware-verified flagships + guardrails
        var requiredIds = new[] {
            "qwen4-35b-a3b", "qwen3.8-27b", "inkling-2-mini", "muse-glimmer-1.5-30b",
            "minicpm-o-5.5-omni", "gemma-4-26b-a4b", "gemma-4-26b-a4b-ud-q4_k_m", "gemma-4-12b",
            "ajax-9b", "skycua-27b", "mistral-5-nano-nemochonk-95b", "deepseek-v4.1-flash-1214",
            "qwen3-0.6b-compact"
        };
        foreach (var id in requiredIds)
            Check(Catalog.FindById(id) != null, "Catalog contains required entry " + id);
        Check(Catalog.Flagships.Length == 12 &&
            Catalog.Flagships.All(f => ArcaneReleaseVersion.IsAtLeast(f.MinEngineRelease, ArcaneReleaseVersion.RecommendedEngineRelease)),
            "Catalog exposes 12 Tier-1/Tier-2 entries targeting arcane-v2.11+ (incl. Ajax-9B/SkyCUA-27B on v2.12+ and standalone Gemma 26B Q4)");

        var q38 = Catalog.FindById("qwen3.8-27b");
        var q38Fit = q38.CheckHardwareFit(1, 32, 32, requestedHostCacheMiB: 1024);
        Check(q38.RecommendedHostCacheMiB >= 4096 && q38Fit.Fits && q38Fit.EffectiveHostCacheMiB >= 4096 &&
            q38Fit.Warning != null && q38Fit.Warning.Contains("4096"),
            "Qwen 3.8 27B preset enforces B70_HOST_CACHE_MB>=4096 (TurinD8 3.08 GiB dense 24K KV)");

        var omni = Catalog.FindById("minicpm-o-5.5-omni");
        Check(omni.SupportsOmni && omni.SupportsVision && omni.RecommendedKv == "f16",
            "MiniCPM-o 5.5 Live Omni preset enforces --kv f16 and omni/vision capabilities");

        var nemo = Catalog.FindById("mistral-5-nano-nemochonk-95b");
        var nemo1x48 = nemo.CheckHardwareFit(1, 32, 48);
        var nemo1x32 = nemo.CheckHardwareFit(1, 32, 32);
        var nemo2x32 = nemo.CheckHardwareFit(2, 64, 32);
        Check(nemo.Name.Contains("Mistral 5 Nano (NemoChonk 95B)") &&
            nemo1x48.Fits && nemo1x48.Mode == "hybrid_host_offload" &&
            !nemo1x32.Fits &&
            nemo2x32.Fits && nemo2x32.Mode == "vram",
            "Mistral 5 Nano (NemoChonk 95B) branding and 1x B70+48GiB / 2x-4x B70 sizing guardrails");

        var gemma26 = Catalog.FindById("gemma-4-26b-a4b");
        Check(gemma26.CheckHardwareFit(1, 32, 32).RecommendedQuant.Contains("Q4_K_M") &&
            gemma26.CheckHardwareFit(2, 64, 32).RecommendedQuant.Contains("UD-Q8_K_XL"),
            "Gemma 4 26B-A4B selects Q4_K_M on 1x B70 and UD-Q8_K_XL TP2 on 2x B70");

        var ds = Catalog.FindById("deepseek-v4.1-flash-1214");
        Check(!ds.CheckHardwareFit(1, 32, 64).Fits &&
            ds.CheckHardwareFit(1, 32, 200).Fits &&
            ds.CheckHardwareFit(6, 192, 64).Mode == "vram",
            "DeepSeek V4.1 Flash 1214 (748B) enforces 1-6x B70 VRAM+RAM sizing guardrails");

        // Wave HG live-silicon preset sync: Inkling-2-Mini INK_SNAP_MAX_MB=1536, Muse & Gemma 4 26B B70_HOST_CACHE_MB>=2048
        var ink = Catalog.FindById("inkling-2-mini");
        var inkEnv = ink.RecommendedServerEnv();
        var inkFitLow = ink.CheckHardwareFit(1, 32, 32, requestedHostCacheMiB: 1024, requestedInkSnapMaxMiB: 512);
        Check(ink.RecommendedInkSnapMaxMiB == 1536 &&
            inkEnv["INK_SNAP_MAX_MB"] == "1536" &&
            inkEnv["B70_HOST_CACHE_MB"] == "1024" &&
            inkFitLow.Fits && inkFitLow.EffectiveInkSnapMaxMiB == 1536 &&
            inkFitLow.Warning != null && inkFitLow.Warning.Contains("INK_SNAP_MAX_MB>=1536"),
            "Inkling-2-Mini preset enforces INK_SNAP_MAX_MB=1536 default and raises under-budget requests");

        var muse = Catalog.FindById("muse-glimmer-1.5-30b");
        var museEnv = muse.RecommendedServerEnv();
        var museFitLow = muse.CheckHardwareFit(1, 32, 32, requestedHostCacheMiB: 1024);
        Check(muse.RecommendedHostCacheMiB >= 2048 &&
            museEnv["B70_HOST_CACHE_MB"] == "2048" &&
            museFitLow.Fits && museFitLow.EffectiveHostCacheMiB >= 2048,
            "Muse Glimmer 1.5 preset defaults B70_HOST_CACHE_MB=2048 for 32K multi-turn");

        var gemmaEnv = gemma26.RecommendedServerEnv();
        Check(gemma26.RecommendedHostCacheMiB >= 2048 &&
            gemmaEnv["B70_HOST_CACHE_MB"] == "2048" &&
            gemma26.CheckHardwareFit(2, 64, 32, requestedHostCacheMiB: 512).EffectiveHostCacheMiB >= 2048,
            "Gemma 4 26B-A4B TP2 preset defaults B70_HOST_CACHE_MB=2048 for 32K multi-turn");

        // Wave HG: Windows 11 oneAPI 2026.3.0 & <=2026.2 engine runtime validation + universal_server.py launcher
        string rtRoot = Path.Combine(Path.GetTempPath(), "arcane-hg-winrt-" + Guid.NewGuid().ToString("N"));
        try {
            string dir20263 = Path.Combine(rtRoot, "oneapi-2026-3");
            string dirLegacy = Path.Combine(rtRoot, "oneapi-2026-2");
            string dirMixed = Path.Combine(rtRoot, "oneapi-mixed");
            string dirBroken = Path.Combine(rtRoot, "oneapi-broken");
            Directory.CreateDirectory(dir20263);
            Directory.CreateDirectory(dirLegacy);
            Directory.CreateDirectory(dirMixed);
            Directory.CreateDirectory(dirBroken);

            Action<string, string[]> seedFiles = (dir, names) => {
                foreach (var n in names)
                    File.WriteAllBytes(Path.Combine(dir, n), new byte[] { 0x4D, 0x5A, 0x90, 0x00 });
            };

            seedFiles(dir20263, new[] {
                "arcane.exe", "arcane_tokenizer.exe", "libmmd.dll", "sycl9.dll",
                "ur_win_proxy_loader.dll", "ur_loader_shared.dll", "umf.dll", "libhwloc-15.dll"
            });
            File.WriteAllText(Path.Combine(dir20263, "arcane-build-provenance.json"),
                "{\"aot_target\":\"intel_gpu_bmg_g31\",\"xe_lpg\":false}");
            var v20263 = WindowsEngineRuntime.ValidateEngineDirectory(dir20263, requireTokenizer: true);
            Check(v20263.Valid && v20263.OneApiLayout == "2026.3+" &&
                v20263.AotTarget == "intel_gpu_bmg_g31" &&
                v20263.StagedDlls.Length == 6 && v20263.MissingDlls.Length == 0 && v20263.Warnings.Length == 0,
                "WindowsEngineRuntime validates oneAPI 2026.3.0 staged layout (ur_loader_shared.dll + 5 core DLLs)");

            seedFiles(dirLegacy, new[] {
                "arcane.exe", "libmmd.dll", "sycl9.dll", "ur_win_proxy_loader.dll",
                "ur_adapter_level_zero.dll", "ur_adapter_level_zero_v2.dll", "umf.dll", "libhwloc-15.dll"
            });
            var vLegacy = WindowsEngineRuntime.ValidateEngineDirectory(dirLegacy);
            Check(vLegacy.Valid && vLegacy.OneApiLayout == "2026.0-2026.2" && vLegacy.StagedDlls.Length == 7,
                "WindowsEngineRuntime preserves backward compatibility with oneAPI <=2026.2 split UR adapters");

            seedFiles(dirMixed, new[] {
                "arcane.exe", "libmmd.dll", "sycl9.dll", "ur_win_proxy_loader.dll",
                "ur_loader_shared.dll", "ur_adapter_level_zero.dll", "umf.dll", "libhwloc-15.dll"
            });
            var vMixed = WindowsEngineRuntime.ValidateEngineDirectory(dirMixed);
            Check(vMixed.Valid && vMixed.OneApiLayout == "2026.3+" && vMixed.Warnings.Length == 1,
                "WindowsEngineRuntime warns when stale legacy UR adapter DLL coexists with ur_loader_shared.dll");

            seedFiles(dirBroken, new[] { "arcane.exe", "libmmd.dll", "sycl9.dll" });
            File.WriteAllBytes(Path.Combine(dirBroken, "umf.dll"), Array.Empty<byte>()); // 0-byte broken symlink
            var vBroken = WindowsEngineRuntime.ValidateEngineDirectory(dirBroken);
            Check(!vBroken.Valid && vBroken.MissingDlls.Contains("umf.dll") && vBroken.MissingDlls.Contains("libhwloc-15.dll"),
                "WindowsEngineRuntime rejects missing or zero-byte runtime DLLs with explicit names");

            // universal_server.py launcher: python -B default AND -I -B isolated mode + Inkling preset env
            string fakeSrv = Path.Combine(rtRoot, "universal_server.py");
            string fakeGguf = Path.Combine(rtRoot, "Inkling-2-Mini.gguf");
            File.WriteAllText(fakeSrv, "# stub\n");
            File.WriteAllBytes(fakeGguf, new byte[] { 0x47, 0x47, 0x55, 0x46 });
            var psiB = WindowsEngineRuntime.BuildUniversalServerLaunch(
                "python", fakeSrv, Path.Combine(dir20263, "arcane.exe"), fakeGguf,
                port: 8011, contextLength: 32768, card: 0, preset: ink, isolatedMode: false);
            var psiI = WindowsEngineRuntime.BuildUniversalServerLaunch(
                "python", fakeSrv, Path.Combine(dir20263, "arcane.exe"), fakeGguf,
                port: 8012, contextLength: 32768, card: 0, preset: muse, isolatedMode: true);
            Check(psiB.Arguments.StartsWith("-B ") &&
                psiB.Arguments.Contains("--engine") &&
                psiB.EnvironmentVariables["INK_SNAP_MAX_MB"] == "1536" &&
                psiB.EnvironmentVariables["B70_HOST_CACHE_MB"] == "1024",
                "WindowsEngineRuntime.BuildUniversalServerLaunch emits python -B with Inkling INK_SNAP_MAX_MB=1536");
            Check(psiI.Arguments.StartsWith("-I -B ") &&
                psiI.EnvironmentVariables["B70_HOST_CACHE_MB"] == "2048",
                "WindowsEngineRuntime.BuildUniversalServerLaunch supports isolated python -I -B with Muse host cache");

            var discovered = WindowsEngineRuntime.DiscoverCandidateEngineDirs(Path.Combine(dir20263, "arcane.exe"));
            Check(discovered.Contains(Path.GetFullPath(dir20263), StringComparer.OrdinalIgnoreCase),
                "WindowsEngineRuntime.DiscoverCandidateEngineDirs finds installed native Windows engine directory");
        } finally {
            try { Directory.Delete(rtRoot, true); } catch { }
        }

        bool unpinnedRejected = false;
        try { await Catalog.FindById("qwen4-35b-a3b").Fetch(Path.GetTempPath(), null, CancellationToken.None); }
        catch (InvalidOperationException) { unpinnedRejected = true; }
        Check(unpinnedRejected && Catalog.FindById("qwen3-0.6b-compact").HasVerifiedHash,
            "Catalog.Fetch fails closed for unpinned flagships while compact starter retains verified SHA-256");

        // 3. ModelHost.cs remote ArcaneServer P2P sharing (server != null lockout lifted!)
        var remoteMock = new WaveGZUpstreamMock {
            OnPost = (_, __) => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(
                    "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"internal thought\"}}]}\n\n" +
                    "data: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n\n" +
                    "data: {\"choices\":[{\"delta\":{\"content\":\"from 6x B70!\"}}]}\n\n" +
                    "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":4}}\n\n" +
                    "data: [DONE]\n\n",
                    Encoding.UTF8, "text/event-stream")
            }
        };
        using (var upstream = new ArcaneServer("http://127.0.0.1:8001", remoteMock))
        using (var otherServer = new ArcaneServer("http://127.0.0.1:8002", remoteMock)) {
            await upstream.Connect(CancellationToken.None);
            Check(upstream.SupportsResponsesApi, "ArcaneServer exposes SupportsResponsesApi on v2.11+ upstream");
            var respMock = new WaveGZUpstreamMock {
                OnPost = (req, _) => req.RequestUri.AbsolutePath == "/v1/responses"
                    ? new HttpResponseMessage(HttpStatusCode.OK) {
                        Content = new StringContent("{\"id\":\"resp_hg_1\",\"status\":\"completed\",\"output\":[]}", Encoding.UTF8, "application/json")
                    }
                    : new HttpResponseMessage(HttpStatusCode.NotFound)
            };
            using (var respSrv = new ArcaneServer("http://127.0.0.1:8003", respMock))
            using (var respMsg = await respSrv.PostResponsesAsync(Encoding.UTF8.GetBytes("{\"model\":\"qwen4\",\"input\":\"hi\"}"), null, CancellationToken.None)) {
                string respBody = await respMsg.Content.ReadAsStringAsync();
                Check(respMsg.StatusCode == HttpStatusCode.OK && respBody.Contains("resp_hg_1"),
                    "ArcaneServer.PostResponsesAsync routes directly to /v1/responses");
            }
            var localModel = new BrowserModel("local-qwen", "qwen3", new Features());
            var remoteModel = ModelHost.BuildUpstreamModel(upstream);
            Check(remoteModel.Name == "Qwen4-35B-A3B-XeBit4" &&
                ModelHost.RemoteShareKey(upstream) == "server:http://127.0.0.1:8001#Qwen4-35B-A3B-XeBit4",
                "ModelHost derives remote flagship BrowserModel and stable RemoteShareKey from ArcaneServer");

            // Local target checks (preserved)
            Check(ModelHost.CanShareTarget(localModel, localModel, null, null, false, false) &&
                !ModelHost.CanShareTarget(localModel, localModel, upstream, null, false, false),
                "ModelHost preserves local-only guard when share is bound to local BrowserModel");
            // Remote ArcaneServer target checks (server != null lockout lifted!)
            Check(ModelHost.CanShareTarget(remoteModel, null, upstream, upstream, false, false) &&
                !ModelHost.CanShareTarget(remoteModel, null, otherServer, upstream, false, false) &&
                !ModelHost.CanShareTarget(remoteModel, null, null, upstream, false, false) &&
                !ModelHost.CanShareTarget(remoteModel, null, upstream, upstream, true, false) &&
                !ModelHost.CanShareTarget(remoteModel, null, upstream, upstream, false, true),
                "ModelHost lifts server!=null lockout for ArcaneServer-backed shares while enforcing identity & lifecycle");

            var liveParts = new System.Collections.Generic.List<string>();
            var progress = new SyncProgress<string>(s => liveParts.Add(s));
            string peerReply = await ModelHost.AnswerViaUpstreamAsync(upstream, "Ping 6x B70", progress, CancellationToken.None);
            Check(peerReply == "Hello from 6x B70!" &&
                liveParts.Count == 2 && liveParts[0] == "Hello " && liveParts[1] == "Hello from 6x B70!",
                "ModelHost.AnswerViaUpstreamAsync streams clean non-thinking peer replies from remote ArcaneServer");

            using (var cancelCts = new CancellationTokenSource()) {
                cancelCts.Cancel();
                bool cancelledOk = false;
                try { await ModelHost.AnswerViaUpstreamAsync(upstream, "Cancel me", null, cancelCts.Token); }
                catch (OperationCanceledException) { cancelledOk = true; }
                Check(cancelledOk, "ModelHost.AnswerViaUpstreamAsync honors cancellation token");
            }
        }

        await CheckWaveHJWin11InstallerAndAgents();
        await CheckWaveHLModelBundleAndLocalImport();
        await CheckWaveHNOnboardingAndReadinessApi();
        await CheckWave1BV212Backend();
        await CheckWaveC4BackendFixes();
        await CheckTrackE2Backend();
        await CheckTrackF3Backend();
        await CheckTrackG2Backend();
        await CheckTrackL1Backend();
        await CheckTrackM1Backend();
        await CheckTrackN2Backend();
        await CheckTrackO1Backend();
        await CheckTrackP1Backend();
        CheckTrackQ1Backend();
        await CheckTrackR3Backend();
        await CheckTrackS4Backend();
        CheckTrackT2Backend();
        CheckTrackU1Backend();
        CheckTrackU2Backend();
        CheckTrackV1Backend();
        CheckTrackV2Backend();
        CheckTrackW1Backend();
        CheckTrackW2Backend();
        CheckTrackW3Backend();
        CheckTrackW4Backend();
        CheckTrackW5Backend();
        await CheckTrackW6Issues();
        await CheckTrackW7Issues();
        CheckTrackW8Backend();
        CheckTrackW9Backend();
        CheckTrackW10Backend();
        await CheckTrackW11Issues();
        CheckTrackW12Backend();
        CheckTrackW13Backend();
        CheckTrackW14Backend();
        CheckTrackW15Backend();
        CheckTrackW16Backend();
        CheckTrackW17Backend();
        CheckTrackW18Backend();
        await CheckTrackW19Backend();
        CheckTrackW20Backend();
        await CheckTrackW21Backend();
        await CheckTrackW22Backend();
        await CheckTrackW23Backend();
    }

    sealed class SyncProgress<T> : IProgress<T>
    {
        readonly Action<T> cb;
        internal SyncProgress(Action<T> cb) { this.cb = cb; }
        public void Report(T value) => cb(value);
    }
}
