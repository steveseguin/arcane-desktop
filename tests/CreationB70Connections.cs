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
}
