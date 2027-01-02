using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ArcaneDesktop;

internal static partial class Smoke
{
    static void Throws(Action test) {
        try { test(); } catch (ArgumentException) { return; }
        throw new Exception("Expected invalid input to fail");
    }

    static readonly string schema = "{\"type\":\"object\",\"properties\":{\"answer\":{\"type\":\"integer\"}},\"required\":[\"answer\"],\"additionalProperties\":false}";
    static ChatWindow FreshWindow() => new ChatWindow(new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()), @"Software\ArcaneNoInstallTest"));
    static async Task ServerCheck(string host)
    {
        var chat = FreshWindow();
        using (var server = new ArcaneServer(host)) {
            try {
                await server.Connect(CancellationToken.None);
                chat.SwitchServer(server);
                Check(server.Model.Length > 0, "server " + server.Model + " on " + server.Arch);
                chat.Prompt.Text = "What is 2 + 2? Reply with the number only.";
                await chat.Send();
                var notice = (TextBlock)chat.Window.FindName("Notice");
                Check(chat.History.Count == 2 && chat.History[1].Text.Length > 0, "live response " + notice.Text);
                Console.WriteLine(chat.History[1].Text.Substring(0,Math.Min(100,chat.History[1].Text.Length)));
                chat.EditOptions(new Generation { Input = "Raw prompt" },128);
                chat.ApplyOptions();
                chat.Prompt.Text = "The capital of France is";
                await chat.Send();
                Check(chat.History.Count == 4 && chat.History[3].Text.Length > 0,"raw completion " + notice.Text);
                if (server.Caps.Json) {
                    chat.SelectChat(new List<Turn>());
                    chat.Options = new Generation { Format = "JSON schema", SchemaText = schema };
                    chat.Prompt.Text = "What is 2 + 2? Return a JSON object with an integer answer.";
                    await chat.Send();
                    Check(chat.History.Count == 2 && Json.Get(Json.Read(chat.History[1].Text),"answer") is int,
                        "live server schema " + notice.Text);
                }
                Snapshot(chat.Window,"live");
                chat.SwitchServer(null);
            } finally { chat.Window.Close(); }
        }
    }

    static async Task LocalOptions(ChatWindow chat)
    {
        if (chat.Engine.Architecture != "qwen2" && chat.Engine.Architecture != "qwen3") return;
        var caps = chat.Engine.Caps;
        if (!caps.Json || !caps.Sampling) return;
        var ids = chat.Engine.Format(new[] {new Turn("user","10, 11 12")},out _,new Generation { Input="Token IDs" });
        Check(ids == "10 11 12","explicit raw token IDs");
        Throws(() => chat.Engine.Format(new[] {new Turn("user","10,-1")},out _,new Generation { Input="Token IDs" }));
        chat.SelectChat(new List<Turn>());
        const string question = "What is 2 + 2?";
        chat.EditOptions(new Generation { Format="JSON schema" },128);
        chat.ApplyOptions();
        chat.Prompt.Text=question;
        var worker=chat.Engine;
        await chat.Send();
        Check(chat.Engine==worker && worker.Alive && chat.History.Count==2 && chat.History[0].Text==question &&
            Json.Str(Json.Read(chat.History[1].Text),"answer")!=null,
            "default schema without a JSON request keeps the original chat text and worker");
        chat.SelectChat(new List<Turn>());
        var gen = new Generation { SystemPrompt = "Return a JSON object with an integer answer.", Temperature = .25,
            Seed = 42, TopP = .9, TopK = 40, MinP = .05, Penalty = 1.05, Format = "JSON schema", SchemaText = schema };
        chat.EditOptions(gen,256);
        Check(((Expander)chat.Window.FindName("Sampling")).IsExpanded,"active sampling settings are visible");
        chat.ApplyOptions();
        Check(chat.Options.Seed == 42 && chat.Options.Structured, "sampling and schema form");
        chat.Prompt.Text = "What is 2 + 2? Return JSON.";
        await chat.Send();
        var notice = (TextBlock)chat.Window.FindName("Notice");
        Check(chat.History.Count == 2 && Json.Get(Json.Read(chat.History[1].Text),"answer") is int,
            "real worker structured sampling " + notice.Text);
        chat.SelectChat(new List<Turn>());
        chat.EditOptions(new Generation { Thinking = caps.Thinking ? "Off" : "Auto" },256);
        Check(!((Expander)chat.Window.FindName("Sampling")).IsExpanded,"default sampling stays collapsed");
        chat.ApplyOptions();
        chat.Prompt.Text = "What is 2 + 2? Reply with just the number.";
        await chat.Send();
        Check(chat.History.Count == 2 && chat.History[1].Text.Length > 0 && !chat.History[1].Text.StartsWith("{")
            && chat.History[1].Reasoning.Length == 0, "real worker resets sampling and JSON, thinking off " + notice.Text);
        if (!caps.Thinking) return;
        chat.SelectChat(new List<Turn>());
        chat.EditOptions(new Generation { Thinking = "On" },512);
        Snapshot(chat.Window,"options",844,580);
        chat.ApplyOptions();
        chat.Prompt.Text = "What is 2 + 2? Answer with just the number.";
        await chat.Send();
        Check(chat.History.Count == 2 && chat.History[1].Reasoning.Length > 0 && chat.History[1].Text.Length > 0 &&
            !chat.History[1].Text.Contains("</think>"), "real worker thinking on, separate final answer " + notice.Text);
        Snapshot(chat.Window,"reasoning");
    }

    sealed class Fixture : HttpMessageHandler
    {
        internal string Request, Session;
        internal string Answer="Ready";
        internal string Access;
        internal bool SingleModel, Daemon;
        internal string Checkpoint, Selector;
        internal bool Incomplete, Refuse, WaitForStop, LengthLimit, EmptyReply;
        internal int Requests, RejectContext;
        static string Event(object delta) => "data: " + Json.Write(new {choices=new[] {new {delta}}}) + "\n\n";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            string body;
            Access=req.Headers.Authorization?.Scheme;
            if (req.RequestUri.AbsolutePath == "/ctxkeeper/status") {
                return SingleModel ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                    new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent("{}",Encoding.UTF8,"application/json")};
            } else if (Daemon && req.RequestUri.AbsolutePath=="/v1/models") {
                body=Json.Write(new {data=new[] {new {id="voice"},new {id="camera"},new {id="camera+ctx"}}});
            } else if (Daemon && req.RequestUri.AbsolutePath=="/health") {
                Selector=req.RequestUri.Query;
                bool camera=Selector.StartsWith("?model=camera");
                body=Json.Write(new { model="underlying",arch="lfm2",slots=1,max_context=4096,
                    prefix_checkpoint=new {enabled=true,dir_configured=true},
                    client_capabilities=new {chat=true,vision=camera,audio_input=false,audio_transcriptions=!camera} });
            } else if (req.RequestUri.AbsolutePath == "/health" && SingleModel) {
                body = Json.Write(new { status="ok" });
            } else if (req.RequestUri.AbsolutePath == "/v1/models" && SingleModel) {
                body = Json.Write(new { data=new[] {new {id="vision.gguf"}},models=new[]{new {capabilities=new[]{"multimodal"}}} });
            } else if (req.RequestUri.AbsolutePath == "/health") {
                body = Json.Write(new { model="Test model", arch="qwen35", max_context=4096, vision_helper=true, audio_helper=true,
                    tool_dialect="qwen", capabilities=new {vision=false,sampling=true,json_schema=true} });
            } else if (req.RequestUri.AbsolutePath == "/v1/audio/transcriptions") {
                Check(req.Content is MultipartFormDataContent, "multipart transcript request");
                body = "{\"text\":\"Spoken text\"}";
            } else {
                Check(req.RequestUri.AbsolutePath == "/v1/chat/completions","server chat endpoint");
                Session=req.Headers.TryGetValues("X-Ctx-Session",out var sessions) ? sessions.Single() : null;
                Checkpoint=req.Headers.TryGetValues("X-Arcane-Session",out var keys) ? keys.Single() : null;
                Request = await req.Content.ReadAsStringAsync();
                if (++Requests<=RejectContext)
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) {
                        Content=new StringContent("{\"error\":{\"code\":\"context_length_exceeded\",\"message\":\"Too many tokens\"}}") };
                if (Refuse) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) {Content=new StringContent("Try later")};
                if (WaitForStop) await Task.Delay(10000,ct);
                body = Event(new {reasoning_content="test"}) + Event(new {content=Answer});
                if (EmptyReply) body="";
                if (LengthLimit) body+="data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"length\"}]}\n\n";
                if (Request.Contains("\"tools\":") && !Request.Contains("\"role\":\"tool\"")) {
                    body = Event(new { tool_calls = new[] {new {index=0,id="c1",function=new {name="time", arguments="{"}}} }) +
                        Event(new { tool_calls = new[] {new { index=0,function=new {arguments="}"}}} });
                }
                if (!Incomplete) body += "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":43,\"completion_tokens\":7}}\n\ndata: [DONE]\n\n";
            }
            var response=new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(body)};
            if (Daemon) response.Headers.Add("X-B70-Slot","worker");
            if (Checkpoint!=null) {
                response.Headers.Add("X-Arcane-Session",Checkpoint);
                response.Headers.Add("X-Arcane-Prefix-Restored","12");
            }
            return response;
        }
    }

    // Run the test executable as a pipe peer. A real WPF decoder and the production
    // Worker must agree on RGB layout, transfer lifetime and the full picture ID range.
    static int VisionFixture(string[] args)
    {
        bool textOnly=!args.Contains("--vision");
        bool planning=textOnly && args[1].EndsWith(".planning-fixture.gguf",StringComparison.Ordinal);
        bool partialUtf8=textOnly && args[1].EndsWith(".partial-utf8-fixture.gguf",StringComparison.Ordinal);
        if (textOnly && !planning && !partialUtf8 && args[1]!=typeof(Smoke).Assembly.Location) return 2;
        Console.WriteLine("@@CAP g2=1 vision=1");
        Console.WriteLine("@@READY arch=qwen35 tok=1 ctx=512 vocab=12 eos=11");
        string file = null;
        while (true) {
            string command = Console.ReadLine();
            if (command == null) return 3;
            var f = command.Split(' ');
            switch (f[0]) {
                case "Q": return 0;
                case "E":
                    if (f.Length < 2 || f[1].Length == 0) { Console.WriteLine("@@IDS"); break; }
                    var controls = new[] {"<|im_start|>","<|im_end|>","<|vision_start|>","<|vision_end|>","<|endoftext|>"};
                    int id = Array.FindIndex(controls,x=>BitConverter.ToString(Encoding.UTF8.GetBytes(x)).Replace("-","")==f[1]);
                    Console.WriteLine("@@IDS " + (id < 0 ? 6 : id));
                    break;
                case "E0": Console.WriteLine("@@IDS 7"); break;
                case "V":
                    Console.WriteLine("@@VOCAB 12");
                    // The local planning fixture emits "2 on" for a synthetic checkbox.
                    for (int i=0; i<12; i++) Console.WriteLine(planning && i==8 ? "32206F6E" : partialUtf8 && i==8 ? "F09F98" : "41");
                    break;
                case "R": Console.WriteLine("@@OK"); break;
                case "I":
                    file = f[4];
                    if (f[2] != "1" || f[3] != "1" || !File.ReadAllBytes(file).SequenceEqual(new byte[] {255,0,0}))
                        return 4;
                    Console.WriteLine("@@IMG " + f[1] + " 3 100 0.1");
                    break;
                case "F":
                    var fedTokens = command.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries);
                    if (textOnly ? fedTokens.Length>513 : file == null || File.Exists(file) || !command.Contains(" 2 100 101 102 3 ")) return 5;
                    Console.WriteLine("@@FED " + (fedTokens.Length-1));
                    break;
                case "G2":
                    Console.WriteLine("@@TOK 8");
                    Console.WriteLine("@@DONE reason=stop");
                    break;
                default:
                    Console.Error.WriteLine("Unexpected vision test command " + BitConverter.ToString(Encoding.UTF8.GetBytes(f[0])));
                    return 6;
            }
        }
    }

    static Attachment TestImage(Features caps,int width=1,int channel=0)
    {
        var rgb=new byte[width*width*3];
        for (int i=channel;i<rgb.Length;i+=3) rgb[i]=255;
        var image = System.Windows.Media.Imaging.BitmapSource.Create(width,width,96,96,
            System.Windows.Media.PixelFormats.Rgb24,null,rgb,width*3);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using (var buf = new MemoryStream()) {
            encoder.Save(buf);
            return new Attachment("pixel.png",buf.ToArray(),caps);
        }
    }

    // Explicit local check only. Never save or transmit the camera frame.
    static async Task VoiceCheck()
    {
        var chat=FreshWindow();
        void Click(string id) => ((Button)chat.Window.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90)))
        using (var host=new ArcaneServer("http://127.0.0.1:11434")) {
            var token=timeout.Token;
            try {
                await host.Connect(token);
                Check(host.Caps.Images,"local vision server");
                chat.SwitchServer(host);
                var sample=new System.Windows.Forms.Form { Text="Arcane capture test",Width=260,Height=180,
                    ShowInTaskbar=false,Left=-9000,Top=-9000,StartPosition=System.Windows.Forms.FormStartPosition.Manual,
                    BackColor=System.Drawing.Color.Red };
                try {
                    sample.Show();
                    await Task.Delay(350,token);
                    var view=new WindowView(sample.Handle,sample.Text);
                    var shot=await view.Picture(token);
                    var part=ChatWindow.GuideQuestion("test",shot,host.Caps).Files.Single();
                    var pixels=new System.Windows.Media.Imaging.FormatConvertedBitmap(part.Preview,System.Windows.Media.PixelFormats.Rgb24,null,0);
                    var rgb=new byte[3];
                    pixels.CopyPixels(new Int32Rect(pixels.PixelWidth/2,pixels.PixelHeight/2,1,1),rgb,3,0);
                    Check(part.Format=="jpeg" && rgb[0]>190 && rgb[1]<55 && rgb[2]<55,"selected red test window captured for guidance "+string.Join(",",rgb));
                } finally {sample.Close();}
                var cameras=await Task.Run(Camera.List);
                if (cameras.Count==1 && cameras[0].Name=="OBS Virtual Camera") {
                    var take=(Button)chat.Window.FindName("Take");
                    Click("Camera");
                    for (int i=0;i<2;i++) {
                        for (int n=0;!take.IsEnabled && n<120;n++) await Task.Delay(100,token);
                        Check(take.IsEnabled,"virtual camera frame "+(i+1));
                        Click("Take");
                        if (i==0) Click("Retake");
                    }
                    Click("CancelCamera");
                    Check(((Image)chat.Window.FindName("Viewfinder")).Source==null,"discard local preview");
                    Click("Camera");
                    var guide=(Button)chat.Window.FindName("CameraGuide");
                    for (int n=0;!guide.IsEnabled && n<120;n++) await Task.Delay(100,token);
                    Click("CameraGuide");
                    Check(((Image)chat.Window.FindName("VoicePhoto")).Source!=null && chat.History.Count==0,"live guide shows camera consent before sharing");
                    Click("EndVoice");
                    Check(((Image)chat.Window.FindName("VoicePhoto")).Source==null,"ending guide clears the local preview");
                } else Console.WriteLine("SKIPPED camera check requires OBS Virtual Camera as the sole device");
                if (Microphone.HasOutput) {
                    using (var speaker=new Speaker(token)) {
                        speaker.Write(22050,new byte[31]);
                        speaker.Write(22050,new byte[44069]);
                        speaker.Finish();
                        Check(true,"one second of silence through bounded Windows playback with split samples");
                    }
                    using (var skip=new CancellationTokenSource(150))
                    using (var speaker=new Speaker(skip.Token)) {
                        try { await Task.Run(()=>speaker.Write(24000,new byte[240000])); throw new Exception("Did not stop"); }
                        catch (OperationCanceledException) { Check(true,"interrupt queued silence"); }
                    }
                } else Console.WriteLine("SKIPPED Windows playback. No output device.");
                var speech=chat.speech;
                string words=await Task.Run(()=> {
                    var question=speech.Wave("What color is this picture? Answer with just the color.",Speech.Neural,"",token);
                    return speech.Transcribe(Microphone.Wave(question.Skip(44).ToArray(),Speech.Rate),token);
                });
                Check(words.Length>0,"Piper to Whisper question");
                chat.AddFiles(new[] {TestImage(host.Caps,160)});
                Click("Talk");
                chat.ListeningControls(false);
                await chat.VoiceTurn(words,token,(answer,voice,endpoint,ct)=>{
                    Check(answer.IndexOf("red",StringComparison.OrdinalIgnoreCase)>=0,"spoken question about red image");
                    Check(speech.Wave(answer,Speech.Neural,"",ct).Length>44,"synthesize visible answer");
                });
                Click("EndVoice");
            } finally { chat.Window.Close(); }
        }
    }

    static async Task LiveChecks()
    {
        await CheckInterruptionRouting();
        var token=CancellationToken.None;
        int calls=0;
        var random=new Random(31415);
        var progress=new CheckIn { Projects=new[] {
            new CheckIn.Project { Id="1",Name="Orchard" },new CheckIn.Project {Id="2",Name="Orchard South"}
        }};
        for (int i=0;i<300;i++) {
            string prefix=new[]{"","  By the way,  ","Arcane, "," /btw ","Please "}[random.Next(5)];
            string suffix=new[]{"","?","...","! ","？"}[random.Next(5)];
            string phrase=prefix+new[]{"status on ","How’s ","what is the progress for "}[i%3]+
                "Orchard South"+(i%3==1 ? " doing" : "")+suffix;
            if (!CheckIn.Aside(phrase) || progress.Find(phrase)?.Id!="2") throw new Exception("Missed aside "+phrase);
        }
        Check(!CheckIn.Aside("How is it going to work?") && !CheckIn.Aside("show my projects in a new UI") &&
            CheckIn.Quiet("Stop talking!") && !CheckIn.Quiet("Stop the server") && CheckIn.End("Stop listening.") &&
            !CheckIn.Command("/btwing") && CheckIn.Switch("Switch projects to Orchard.") &&
            progress.Find("Orch")==null,"300 speech variants select exact projects and ordinary instructions stay in chat");
        Check(CheckIn.Aside("Any updates?") && CheckIn.Aside("What are you working on right now?") &&
            CheckIn.Aside("Slash B T W Orchard") && progress.Find("Slash B T W Orchard")?.Id=="1" &&
            CheckIn.Aside("Any updates on Orchard?") && progress.Find("Any updates on Orchard?")?.Id=="1" &&
            CheckIn.Quiet("Hold on, please.") && !CheckIn.Quiet("Hold on to the handle") &&
            CheckIn.Aside("List project.") && progress.Answer("List project.","").Contains("Orchard South") &&
            !CheckIn.Aside("What's happening with the memory allocator?") &&
            !CheckIn.Aside("By the way, write a new parser."),
            "conversational status and mute stay local without capturing unrelated instructions");
        progress.Projects[1].Name="ORCHARD";
        Check(progress.Find("Orchard")==null,"ambiguous project names require a selection");
        progress.Remote=Json.Read(@"{""connected"":false,""jobs"":[{""peer"":""studio"",""status"":""running""}]}");
        Check(progress.Answer("status","Ready").Contains("offline, last known"),"offline work never looks fresh");
        using (var owner=new CancellationTokenSource()) {
            int played=0;
            var audible=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var playback=new ReplyPlayback(null,owner.Token,()=>{},(part,ct)=>{
                Interlocked.Increment(ref played);
                audible.TrySetResult(true);
                ct.WaitHandle.WaitOne(2000);
                ct.ThrowIfCancellationRequested();
            });
            playback.Push("Hello. Next");
            await Task.WhenAny(audible.Task,Task.Delay(1500));
            Check(audible.Task.IsCompleted,"first paired phrase starts before final output");
            playback.Push("Hello. Next phrase. Later");
            playback.Mute();
            playback.Push("Hello. Next phrase. Later text.");
            bool ok=await playback.Finish("Hello. Next phrase. Later text.");
            playback.Mute();
            Check(ok && played==1 && !owner.IsCancellationRequested,"mute discards queued and late speech without cancelling generation");
        }
        for (int i=0;i<256;i++) {
            var next=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var job=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int stops=0,scenario=random.Next(7);
            var check=ReplyPlayback.Replace(next.Task,job.Task,token,()=>stops++);
            if (scenario==0) job.SetResult(true);
            else if (scenario==1) next.SetCanceled();
            else if (scenario==2) next.SetResult("  ");
            else if (scenario==3) next.SetResult(new string('x',2001));
            else next.SetResult("A new question");
            bool replaced=await check;
            job.TrySetResult(true);
            next.TrySetResult("Too late");
            if (replaced!=(scenario>=4) || stops!=(replaced ? 1 : 0)) throw new Exception("Wrong live request cancelled");
        }
        Check(true,"256 interruption races preserve completed replies, oversized turns and cancelled microphone input");
        for (int i=0;i<64;i++) {
            string speech="",answer="A short answer. Two more words, and one final line. \u0060\u0060\u0060code should stay silent";
            var queue=new LiveSpeech(part=>speech+=part+" ",()=>{},token);
            for (int n=1;n<answer.Length;n+=random.Next(1,19)) queue.Push(answer.Substring(0,n),false);
            queue.Push(answer,true);
            await queue.Complete;
            if (speech.Trim()!=answer.Split('\u0060')[0].Trim()) throw new Exception("Lost or repeated audio across a chunk boundary");
        }
        Check(true,"64 reply chunk patterns speak phrases once and keep code silent");
        var transcript=new LiveTranscript(b=>(++calls).ToString(),_=>{},token);
        transcript.Start(new byte[1],3);
        transcript.FinalWord=3;
        Check(await transcript.Finish(new byte[1])=="1" && calls==1,"reuse early transcript if nothing followed the pause");
        transcript.FinalWord=6;
        Check(await transcript.Finish(new byte[1])=="2","more speech invalidates early transcript");
        string words="";
        var live=new LiveSpeech(part=>words+=part+" ",()=>{},token);
        var turn=new Turn("assistant","");
        var stream=new ReplyStream(turn,()=>live.Push(turn.Text,false));
        stream.Push("<thi"); stream.Push("nk>secret</think>First.");
        stream.Push(" Second");
        await live.Complete;
        Check(words=="First. ","the first visible sentence plays before the reply is complete");
        stream.Push(" answer.");
        stream.Finish();
        live.Push(turn.Text,true);
        await live.Complete;
        Check(words=="First. Second answer. ","spoken answer drains once in order");
        words="";
        var early=new LiveSpeech(part=>words+=part+" ",()=>{},token);
        early.Push("On the left side, choose the blue button",false);
        await early.Complete;
        Check(words=="On the left side, ","voice begins at a natural opening clause");
        early.Push("On the left side, choose the blue button.",true);
        await early.Complete;
        Check(words=="On the left side, choose the blue button. ","early speech preserves the full reply");
        words="";
        var opening=new LiveSpeech(part=>words+=part+" ",()=>{},token);
        opening.Push("I recommend the ",false);
        await opening.Complete;
        Check(words=="","the first phrase keeps a trailing article with its noun");
        opening.Push("I recommend the model for this ",false);
        await opening.Complete;
        Check(words=="I recommend the model ","a complete opening group starts before a long reply");
        opening.Push("I recommend the model for this test.",true);
        await opening.Complete;
        Check(words=="I recommend the model for this test. ","early speech emits every word exactly once");
    }

    static async Task VoiceTiming(string engine,string model)
    {
        var token=CancellationToken.None;
        using (var worker=new Worker(engine,model,0,2048,null))
        using (var speech=new Speech()) {
            await Task.Run(worker.Load);
            var options=new Generation().ForVoice(worker.Caps);
            foreach (string subject in new[]{"ice","snow","rain","wind","clouds","fog"}) {
                var question=speech.Wave("Explain "+subject+" in two short sentences.",Speech.Neural,"",token);
                var wave=Microphone.Wave(question.Skip(44).ToArray(),Speech.Rate);
                var clock=System.Diagnostics.Stopwatch.StartNew();
                string text=speech.LiveWords(wave,true,token);
                long asr=clock.ElapsedMilliseconds, first=-1, audio=-1;
                if (text.Length==0) throw new Exception("No words");
                var voice=new LiveSpeech(part=>speech.Speak(part,Speech.Neural,"",(hz,b)=>{
                    if (audio<0) audio=clock.ElapsedMilliseconds;
                },token),()=>{},token);
                var turn=new Turn("assistant","");
                var stream=new ReplyStream(turn,()=>{
                    if (first<0 && turn.Text.Length>0) first=clock.ElapsedMilliseconds;
                    voice.Push(turn.Text,false);
                });
                await Task.Run(()=>worker.Generate(new[]{new Turn("user",text)},128,s=>stream.Push(s),options,()=>stream.Push("<think>")));
                long done=clock.ElapsedMilliseconds;
                stream.Finish();
                voice.Push(turn.Text,true);
                await voice.Complete;
                if (audio<0) throw new Exception("No speech");
                Console.WriteLine("{0} asr={1} first={2} generated={3} audio={4} ms, {5} chars",subject,asr,first,done,audio,turn.Text.Length);
            }
        }
    }

    // No installed preferences, saved conversations or remote connections are used.
    // Time the normal Desktop chat path. Read the assistant's visible answer on
    // the dispatcher. Worker setup and hidden reasoning are separate from text.
    static async Task LocalLatency(string engine, string model, bool vision, int context)
    {
        var prefs = new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt"),
            @"Software\ArcaneNoInstallTest") { Limit=256 };
        model = Program.ApplyLaunchOptions(prefs,new[] {"--engine",engine,"--model",model,"--context",context.ToString()});
        var chat = new ChatWindow(prefs);
        try {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using (var loading = new CancellationTokenSource())
                await chat.OpenModel(Path.GetFullPath(model), loading.Token);
            long load = timer.ElapsedMilliseconds;
            Check(chat.Engine?.Alive==true && (!vision || chat.Engine.Caps.Images), "local model ready");
            int pid = chat.Engine.ProcessId;
            Console.WriteLine("LOAD " + Json.Write(new { model=Path.GetFileName(model), vision, load_ms=load, pid }));
            bool allCorrect = true;
            async Task Ask(string label, string prompt, string expected) {
                int before = chat.History.Count;
                chat.Prompt.Text = prompt;
                timer.Restart();
                var send = chat.Send();
                long first = -1;
                bool sawReading = false;
                while (!send.IsCompleted) {
                    if (((TextBlock)chat.Window.FindName("Status")).Text.StartsWith("Reading ")) sawReading=true;
                    if (chat.History.Count==before+2 && !string.IsNullOrWhiteSpace(chat.History.Last().Text)) {
                        first = timer.ElapsedMilliseconds;
                        break;
                    }
                    await Task.WhenAny(send, Task.Delay(15));
                }
                await send;
                long done = timer.ElapsedMilliseconds;
                Check(chat.History.Count==before+2 && chat.Engine.Alive && chat.Engine.ProcessId==pid,
                    "same worker and completed exchange " + label);
                var turn = chat.History.Last();
                var answer = turn.Text.Trim();
                bool correct = answer.Trim('*','.','!',' ').Equals(expected,StringComparison.OrdinalIgnoreCase);
                Console.WriteLine("TURN " + Json.Write(new {
                    label, first_ms=first<0 && answer.Length>0 ? done : first, done_ms=done,
                    prompt_tokens=chat.Engine.Caps.PromptTokens, reused=chat.Engine.Restored,
                    generated=turn.OutputTokens, answer, expected, correct, sawReading, metrics=turn.Metrics
                }));
                allCorrect &= correct;
                Check(answer.Length>0, "nonempty visible answer " + label);
            }
            chat.SelectChat(new List<Turn>());
            if (context>=2048) {
                Check(chat.Engine.Caps.Context>=context,"worker accepted a " + context + "-token context");
                var log = new StringBuilder("Use this warehouse log to look up locker assignments.\n")
                    .Append("Avery Quinn was assigned locker 47 in the east hall.\n");
                int records = context==32768 ? 132 : 60;
                for (int i=1; i<=records; ++i)
                    log.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                        "Worker {0:D3} was assigned locker {1} in the west hall.\n",i,120+i);
                log.Append("What is Avery Quinn's locker number? Answer only with the two digits.");
                await Ask("long prompt",log.ToString(),"47");
                int initial = chat.Engine.Caps.PromptTokens;
                Check(initial>(context==32768 ? 2052 : 1024) && initial<context,"prompt crossed the test boundary");
                await Ask("middle lookup","Which locker did worker 038 get? Answer only with the number.","158");
                Check(chat.Engine.Caps.PromptTokens>initial && chat.Engine.Restored>=initial,
                    "worker retained the long prompt and restored its prefix");
                await Ask("early lookup","What is Quinn's first name? Answer with one word.","Avery");
                Check(chat.Engine.Restored>=initial,"worker reused the original prompt again");
            } else if (vision) {
                chat.AddFiles(new[]{TestImage(chat.Engine.Caps,384,0)});
                await Ask("image","What color fills the image? Reply with one word.","red");
                await Ask("image follow-up","Translate that color into French. Reply with one word.","rouge");
            } else {
                await Ask("arithmetic","What is 9 times 7? Answer with just the number.","63");
                await Ask("arithmetic follow-up","Add 8 to that result. Answer with just the number.","71");
                chat.SelectChat(new List<Turn>());
                await Ask("geography","What is the capital of France? Reply with just the city name.","Paris");
                await Ask("geography follow-up","Which river runs through that city? Reply with just the river name.","Seine");
            }
            Check(allCorrect, "local replies match expected answers");
        } finally { chat.Unload(); chat.Window.Close(); }
    }

    // Exercise an interrupted stream followed by a change of engine and model.
    // Preferences are scoped to this test. No user settings or chats are changed.
    static async Task LocalHandoff(string[] args)
    {
        var prefs = new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt"),
            @"Software\ArcaneNoInstallTest") {Engine=Path.GetFullPath(args[1]), Context=4096, Limit=256};
        var chat = new ChatWindow(prefs);
        try {
            using (var loading = new CancellationTokenSource())
                await chat.OpenModel(Path.GetFullPath(args[2]),loading.Token);
            Check(chat.Engine?.Alive==true,"initial worker ready for handoff");
            using (var first = System.Diagnostics.Process.GetProcessById(chat.Engine.ProcessId)) {
                chat.SelectChat(new List<Turn>());
                chat.Prompt.Text = "List 100 English nouns, one per line. Start with apple.";
                var send = chat.Send();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (!send.IsCompleted && timer.ElapsedMilliseconds<60000 &&
                       (chat.History.Count<2 || chat.History.Last().Text.Length<24))
                    await Task.WhenAny(send,Task.Delay(15));
                bool streaming = !send.IsCompleted && chat.History.Count==2 && chat.History.Last().Text.Length>=24;
                chat.Stop();
                await send;
                Check(streaming && first.WaitForExit(5000) && chat.Engine==null,"stop releases streaming worker");
            }
            prefs.Engine = Path.GetFullPath(args[3]);
            chat.Options = new Generation();
            chat.SelectChat(new List<Turn>());
            using (var loading = new CancellationTokenSource())
                await chat.OpenModel(Path.GetFullPath(args[4]),loading.Token);
            Check(chat.Engine?.Alive==true,"replacement worker ready");
            if (chat.Engine.Caps.Thinking) chat.Options.Thinking = "Off";
            using (var second = System.Diagnostics.Process.GetProcessById(chat.Engine.ProcessId)) {
                chat.Prompt.Text = "What is 9 times 7? Answer with just the number.";
                await chat.Send();
                Check(chat.History.Count==2 && chat.Engine?.ProcessId==second.Id,
                    "replacement worker completes a turn " + ((TextBlock)chat.Window.FindName("Notice")).Text);
                string answer = chat.History.Last().Text.Trim().TrimEnd('.','*').TrimStart('*');
                Console.WriteLine("Replacement answer " + answer);
                // Small models sometimes show the equation despite the requested format.
                Check(answer=="63" || answer=="9 \u00d7 7 = 63" || answer=="9 * 7 = 63","replacement answers correctly");
                chat.Unload();
                Check(second.WaitForExit(5000),"unload releases replacement worker");
            }
        } finally { chat.Unload(); chat.Window.Close(); }
    }

    static async Task LocalModelCheck(string engine, string model, bool vision,int context)
    {
        var prefs = new Preferences(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt"),
            @"Software\ArcaneNoInstallTest") {Engine=Path.GetFullPath(engine), Context=context, Limit=128};
        var chat = new ChatWindow(prefs);
        try {
            using (var loading = new CancellationTokenSource())
                await chat.OpenModel(Path.GetFullPath(model), loading.Token);
            var notice = (TextBlock)chat.Window.FindName("Notice");
            Check(chat.Engine?.Alive==true, "worker ready " + notice.Text);
            if (context==32768) Check(chat.Engine.Caps.Context==context,"worker confirmed 32,768 tokens");
            Console.WriteLine(chat.Engine.Device + " " + chat.Engine.Architecture);
            if (vision) Check(chat.Engine.Caps.Images,"detected projector and worker vision capability");
            for (int i=0; i<(vision ? 2 : 1); i++) {
                chat.SelectChat(new List<Turn>());
                string answer = vision ? (i==0 ? "red" : "blue") : "63";
                if (vision) chat.AddFiles(new[]{TestImage(chat.Engine.Caps,384,i*2)});
                chat.Prompt.Text = vision ? "What color fills the image? Reply with one word." :
                    "What is 9 times 7? Answer with just the number.";
                await chat.Send();
                Check(chat.History.Count==2,"completed chat " + notice.Text);
                var text = chat.History.Last().Text.Trim().TrimEnd('.','!','*').TrimStart('*');
                Check(text.Equals(answer,StringComparison.OrdinalIgnoreCase), "expected "+answer+", received "+text);
                var saved=Json.Read(chat.History.Last().Measurement);
                Check(Json.Flag(saved,"images")==vision && Json.Get(saved,"firstVisibleMs")!=null &&
                    Convert.ToInt32(Json.Get(saved,"promptTokens"))==chat.Engine.Caps.PromptTokens,
                    "local performance data matches this turn");
                Snapshot(chat.Window,"local-"+chat.Engine.Architecture+"-"+answer);
            }
        } finally { chat.Unload(); chat.Window.Close(); }
    }

    static async Task CheckVision()
    {
        string exe = typeof(Smoke).Assembly.Location;
        using (var worker = new Worker(exe,exe,0,512,exe)) {
            await Task.Run(worker.Load);
            var turn = new Turn("user","Describe this.");
            turn.Files.Add(TestImage(worker.Caps));
            string output = "";
            await Task.Run(() => worker.Generate(new[] {turn},8,t => output += t));
            Check(output == "A","native image fixture verifies RGB, projector, delimiters, picture IDs and cleanup");
        }
    }

    static async Task CheckModelPicker()
    {
        var chat=FreshWindow();
        var win=chat.Window;
        void Click(string id) => ((Button)win.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var picker=(ComboBox)win.FindName("ServerModel");
        var address=(TextBox)win.FindName("Address");
        using (var mock=new HttpListener()) {
            string url="http://127.0.0.1:"+FreePort();
            mock.Prefixes.Add(url+"/");
            mock.Start();
            try {
                Click("Server");
                address.Text=url;
                for (int step=0;step<2;step++) {
                    Click("Connect");
                    foreach (string path in step==0 ? new[]{"/health","/v1/models"} :
                        new[]{"/health","/v1/models","/health?model=vision%2Bctx"}) {
                        var incoming=mock.GetContextAsync();
                        if (await Task.WhenAny(incoming,Task.Delay(5000))!=incoming) throw new IOException("Expected "+path);
                        var ctx=await incoming;
                        using (var response=ctx.Response) {
                            Check(ctx.Request.RawUrl==path,"desktop discovery "+path);
                            response.Headers["X-B70-Slot"]="one";
                            response.Close(Encoding.UTF8.GetBytes(path=="/v1/models" ?
                                Json.Write(new {data=new[]{new {id="text"},new {id="vision+ctx"}}}) :
                                Json.Write(new {model="actual",arch="lfm2",client_capabilities=new {chat=true,vision=path.Contains("?")}})),false);
                        }
                    }
                    for (int i=0;i<100 && !address.IsEnabled;i++) await Task.Delay(10);
                    if (step==0) {
                        Check(chat.server==null && picker.Items.Count==2,"choose a model before connecting");
                        picker.SelectedIndex=1;
                        Snapshot(win,"server-models",844,580);
                    ((Expander)win.FindName("ConnectionDetails")).IsExpanded=true;
                    Snapshot(win,"server-expanded",844,580);
                    var connect=(Button)win.FindName("Connect");
                    Check(connect.TranslatePoint(new Point(0,connect.ActualHeight),(UIElement)win.Content).Y<=580,
                        "server actions remain visible with sign-in expanded");
                    }
                }
                Check(chat.server?.Model=="vision+ctx" && chat.server.Caps.Images &&
                    ((Button)win.FindName("Talk")).Visibility==Visibility.Visible,"selected server enables camera and voice");
            } finally { win.Close(); }
        }
    }

    static async Task CheckFeatures()
    {
        await CheckVision();
        await CheckModelPicker();
        foreach (var tag in new[] {"think","thinking"}) {
            var turn = new Turn("assistant","");
            var stream = new ReplyStream(turn,() => {});
            foreach (char c in "<"+tag+">internal</"+tag+">\n\n") {
                stream.Push(c.ToString());
                if (turn.Text.Length > 0) throw new Exception("Partial thinking tag or thought leaked");
            }
            stream.Push("Use `<think>` here.");
            stream.Finish();
            Check(turn.Reasoning == "internal" && turn.Text == "Use `<think>` here.","chunked " + tag + " and literal inline tag");
        }
        var empty = new Turn("assistant","");
        var run = new ReplyStream(empty,() => {});
        run.Push("<think>\n</think>42");
        run.Finish();
        Check(empty.Text == "42" && empty.Reasoning == "", "hide empty blocks");
        var shortTurn = new Turn("assistant","");
        run = new ReplyStream(shortTurn,() => {});
        run.Push("<think>incomplete");
        run.Finish();
        Check(shortTurn.Notice != null && shortTurn.Text == "", "no answer when limit cuts off thinking");
        var caps = new Features();
        var structured = new Generation {Format="JSON object"};
        var request = new Turn("user","Name the capital of France.");
        var explicitJson = new Turn("user","Return JSON.");
        Check(structured.ForLocalChat(request).Text.EndsWith("Return a JSON object.") &&
            request.Text=="Name the capital of France." && structured.ForLocalChat(explicitJson)==explicitJson,
            "add a format hint only to an unprompted structured request");
        structured.SystemPrompt="Use json for every answer.";
        Check(structured.ForLocalChat(request)==request &&
            new Generation {Format="JSON object",Input="Raw prompt"}.ForLocalChat(request)==request,
            "leave explicit system instructions and raw input unchanged");
        Throws(() => new Generation { Temperature = .5 }.Validate(caps));
        Throws(() => new Generation { Format = "JSON object" }.Validate(caps));
        Throws(() => new Generation { Thinking = "On" }.Validate(caps));
        Throws(() => new Attachment("a.png",new byte[]{1},caps));
        Throws(() => new ArcaneServer("file:///C:/"));
        try {
            WindowView.CheckPicture(System.Windows.Media.Imaging.BitmapSource.Create(20,20,96,96,
                System.Windows.Media.PixelFormats.Gray8,null,new byte[400],20));
            throw new Exception("Accepted blank capture");
        } catch (IOException) { Check(true,"blank window captures stop sharing"); }
        var scene=new GuideChange();
        void Observe(byte shade,long ms) => scene.Observe(System.Windows.Media.Imaging.BitmapSource.Create(32,24,96,96,
            System.Windows.Media.PixelFormats.Gray8,null,Enumerable.Repeat(shade,32*24).ToArray(),32),ms);
        Observe(65,0); Observe(68,2000); Observe(220,2400); Observe(69,4000);
        Check(!scene.Ready,"guide ignores small changes and passing motion");
        Observe(220,5000); Observe(218,6100);
        Check(!scene.Ready,"guide waits for the new picture to settle");
        Observe(219,6500);
        Check(scene.Ready,"a sustained view change can trigger the optional tip");
        Throws(() => new ArcaneServer("http://example.test/v1",compatible:true,key:"fixture"));
        var endpoint=new Fixture {Daemon=true};
        using (var other=new ArcaneServer("https://example.test/v1",endpoint,true,"fixture",true)) {
            await other.Connect(CancellationToken.None);
            Check(other.Models.Length==3 && other.Model==null && endpoint.Access=="Bearer" && endpoint.Selector==null,
                "optional compatible server lists models without Arcane health requests");
            await other.Connect(CancellationToken.None,"camera+ctx");
            var response=new Turn("assistant","");
            await other.Generate(new[]{new Turn("user","hello")},64,new Generation(),response,(s,r)=>{},CancellationToken.None);
            Check(other.Caps.Images && !other.UsesKeeper && !other.Caps.Audio && !endpoint.Request.Contains("stream_options") &&
                endpoint.Request.Contains("\"max_tokens\":64") && !endpoint.Request.Contains("max_completion_tokens") &&
                endpoint.Session==null && endpoint.Checkpoint==null,"compatible endpoint sends only standard chat controls");
        }
        using (var hosted=new ArcaneServer("https://api.openai.com/v1",new Fixture(),compatible:true)) {
            hosted.Model="gpt-6-luna";
            var turns=new[]{new Turn("user","hello")};
            var hostedChat=Json.Map(Json.Read(hosted.Request(turns,2048,new Generation())));
            Check(Equals(hostedChat["max_completion_tokens"],2048) && !hostedChat.ContainsKey("max_tokens") &&
                Json.Flag(hostedChat["stream_options"],"include_usage"),"OpenAI chat uses the completion limit and streaming usage");
            var raw=Json.Map(Json.Read(hosted.Request(turns,256,new Generation {Input="Raw prompt"})));
            Check(Equals(raw["max_tokens"],256) && !raw.ContainsKey("max_completion_tokens") && !raw.ContainsKey("stream_options"),
                "raw completions retain their existing request format");
        }
        var chat = FreshWindow();
        void Click(string id) => ((Button)chat.Window.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Worker.RestoredCount("@@FED 17 0 2.3 restored=12 eval=5 restore_ms=0.4",17)==12 &&
            Worker.RestoredCount("@@FED 17 0 2.3 restored=9 eval=5",17)==null &&
            Worker.RestoredCount("@@FED 17 0 2.3",17)==null,"trust only matching prefix cache receipts");
        Check(Worker.PromptTime("32760 19 1075201.00 restored=0 eval=32760")==1075201 &&
            Worker.PromptTime("101 332 10.17 restored=101 eval=0")==10.17 &&
            Worker.PromptTime("17")==null && Worker.PromptTime("2 1 NaN")==null,
            "read prompt milliseconds independently of cache use or missing legacy fields");
        Check(Worker.DecodeSpeed("@@DONE 5 400.00",5,false)==10 &&
            Worker.DecodeSpeed("@@DONE 5 500.00",5,true)==10 &&
            Worker.DecodeSpeed("@@DONE 5 400.00 reason=context",5,false)==10,
            "decode excludes the first pending token and includes an explicit stop step");
        Check(Worker.DecodeSpeed("@@DONE 1 0.01",1,false)==null &&
            Worker.DecodeSpeed("@@DONE 3 12.3",4,false)==null && Worker.DecodeSpeed("@@DONE 2 0.00",2,false)==null &&
            Worker.DecodeSpeed("@@DONE reason=stop",1,true)==null,
            "ignore invalid, empty and legacy decode timings");
        var receipt=BenchmarkExport.Create(@"C:\private\gemma-4-12B-it-Q8_0.gguf",12669645728,"gemma4",
            "private · Xe-LPG",true,32768,2009,12,73500,5,10,73550,74000,false);
        var parsed=Json.Read(receipt);
        Check(Json.Str(parsed,"schema")=="arcane.desktop.measurement.v1" && !receipt.Contains("private") &&
            Json.Str(parsed,"model")=="google/gemma-4-12B-it" && Json.Str(parsed,"gpu")=="xe_lpg" &&
            Json.Flag(parsed,"baseline") && Convert.ToInt32(Json.Get(parsed,"reusedTokens"))==12,"export timing and hints only");
        var hidden=BenchmarkExport.Create("gemma-4-12B-it-Q8_0.gguf",123456,"private","private",false,1024,
            3,null,null,1,null,null,1,true);
        Check(!hidden.Contains("private") && !hidden.Contains("123456") && Json.Get(Json.Read(hidden),"model")==null,
            "ignore mismatched architecture and unrecognized names");
        var metrics=new Features {Context=32768,PromptTokens=2009};
        Check(metrics.Metrics(5,75,10,73500).Contains("tok/s decode") &&
            metrics.Metrics(5,75,10,73500).Contains("s prompt") &&
            metrics.Metrics(5,75).Contains("tok/s overall"),"label decode, prompt and fallback throughput separately");
        using (var compatible=new ArcaneServer("http://127.0.0.1:11434",new Fixture {SingleModel=true})) {
            await compatible.Connect(CancellationToken.None);
            Check(compatible.Caps.Images && !compatible.Caps.Video && !compatible.Caps.Tools && compatible.Model=="vision.gguf",
                "single-model vision server advertises image support only");
            compatible.Keeper=true;
            try { await compatible.Connect(CancellationToken.None); throw new Exception("Accepted ordinary server as proxy"); }
            catch(IOException ex) { Check(ex.Message.Contains("ctxkeeper"),"avoid silently bypassing ctxkeeper"); }
        }
        using (var proxy=new ArcaneServer("http://127.0.0.1:18200",new Fixture()) {Keeper=true}) {
            await proxy.Connect(CancellationToken.None);
            Check(proxy.Model=="Test model","accept ctxkeeper with JSON status and upstream health");
        }
        StackPanel LastMessage() {
            var messages = ((StackPanel)chat.Window.FindName("Messages")).Children;
            return (StackPanel)((Border)messages[messages.Count-1]).Child;
        }
        async Task Activate(string label) {
            var button = LastMessage().Children.OfType<Button>().Single(b => Equals(b.Content,label));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var status = (TextBlock)chat.Window.FindName("Status");
            for (int i=0; i<300 && status.Text != "Ready"; ++i) await Task.Delay(10);
            Check(status.Text == "Ready","finish " + label);
        }
        chat.SelectChat(new List<Turn> { new Turn("user","Example"), new Turn("assistant","**Bold**\n```python\nprint(1)\n```") });
        var block = LastMessage().Children.OfType<Border>().Single();
        var code = ((DockPanel)block.Child).Children.OfType<TextBox>().Single();
        Check(code.Text == "print(1)" && code.IsReadOnly, "fenced code renders without delimiters");
        var fixture = new Fixture();
        var server = new ArcaneServer("http://127.0.0.1:8001",fixture);
        await server.Connect(CancellationToken.None);
        chat.SelectChat(new List<Turn> {new Turn("user","private"), new Turn("assistant","private")});
        chat.Options.SystemPrompt = "private";
        chat.Prompt.Text = "private";
        bool supportsImages=server.Caps.Images;
        server.Caps.Images=false;
        chat.SwitchServer(server);
        Check(chat.History.Count == 0 && chat.Prompt.Text == "" && chat.Options.SystemPrompt.Length == 0, "isolate server session");
        Check(((Button)chat.Window.FindName("Camera")).Visibility==Visibility.Collapsed &&
            ((Button)chat.Window.FindName("ShowWindow")).Visibility==Visibility.Collapsed,
            "a server without vision offers no camera or window capture");
        server.Caps.Images=supportsImages;
        chat.SelectChat(new List<Turn>());
        Check(((Button)chat.Window.FindName("Camera")).Visibility==Visibility.Visible,
            "a vision model offers camera capture");
        Check(((CheckBox)chat.Window.FindName("SaveChats")).Visibility == Visibility.Collapsed &&
            ((WrapPanel)chat.Window.FindName("Features")).Children.Count == 8, "server badges and local history isolation");
        var options=(Grid)chat.Window.FindName("OptionsOverlay");
        var sample=(Expander)chat.Window.FindName("Sampling");
        var topK=(TextBox)chat.Window.FindName("TopK");
        var topP=(TextBox)chat.Window.FindName("TopP");
        var optionError=(TextBlock)chat.Window.FindName("OptionError");
        chat.EditOptions(chat.Options,256);
        topK.Text="2.5";
        chat.ApplyOptions();
        Check(options.Visibility==Visibility.Visible && sample.IsExpanded && topK.SelectedText=="2.5" &&
            optionError.Text.Contains("Top K") && chat.Options.TopK==0,"invalid whole number reveals the exact sampling field");
        topK.Text="12";
        topP.Text="1.5";
        sample.IsExpanded=false;
        chat.ApplyOptions();
        Check(sample.IsExpanded && topP.SelectedText=="1.5" && optionError.Text.Contains("Top P") &&
            topK.Text=="12" && chat.Options.TopK==0,"range correction preserves other edits without applying them");
        Snapshot(chat.Window,"options-invalid",844,580);
        topP.Text="0.8";
        Check(optionError.Text=="" && topP.BorderBrush!=optionError.Foreground,"editing the highlighted number clears the warning");
        ((TextBox)chat.Window.FindName("Tools")).Text="[]";
        chat.ApplyOptions();
        Check(((Expander)chat.Window.FindName("ToolArea")).IsExpanded && optionError.Text.Contains("function"),
            "invalid tools reopen their section");
        chat.EditOptions(new Generation {Format="JSON schema", SchemaText="not json"},256);
        chat.ApplyOptions();
        var schemaField=(TextBox)chat.Window.FindName("Schema");
        Check(optionError.Text.StartsWith("Enter a valid JSON schema") && schemaField.BorderBrush==optionError.Foreground &&
            !chat.Options.Structured,"malformed schema shows guidance on the field without applying it");
        schemaField.Text=schema;
        Check(optionError.Text=="","editing the invalid schema clears its warning");
        Click("CloseOptions");
        var bytes = new byte[]{1,2,3};
        var audio = new Attachment("clip.ogg",bytes,server.Caps);
        chat.AddFiles(new[] {TestImage(server.Caps),new Attachment("clip.mp4",bytes,server.Caps),audio});
        chat.Prompt.Text = "Describe the media.";
        chat.Prompt.CaretIndex=6;
        var mediaChat=chat.History;
        var attachments=(WrapPanel)chat.Window.FindName("Attachments");
        Button FileAction(int index,string action) =>
            ((StackPanel)((Border)attachments.Children[index]).Child).Children.OfType<Button>()
                .Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==action);
        Click("NewChat");
        Check(attachments.Children.Count==0,"attachments do not leak to a new chat");
        chat.Prompt.Text="another draft";
        chat.SelectChat(mediaChat);
        Check(chat.Prompt.CaretIndex==6 && chat.Prompt.Text=="Describe the media." && attachments.Children.Count==3,
            "chat restores text, caret and files");
        Snapshot(chat.Window,"media",844,580);
        await chat.Send();
        Check(chat.History.Count == 2 && chat.History[1].Text == "Ready" && chat.History[1].Reasoning == "test"
            && fixture.Request.Contains("image_url") && fixture.Request.Contains("video_url") && fixture.Request.Contains("input_audio")
            && !fixture.Request.Contains("private"), "media content parts and separate streamed reasoning");
        var original = chat.History[1];
        Check(fixture.Session==null,"ordinary servers receive no session header");
        server.Keeper=true;
        Check(original.Metrics.Contains("50 / ") && original.Metrics.Contains("tok/s") &&
            server.Caps.SuggestedLimit == 1024, "server usage and model defaults");
        await Activate("Retry");
        var session=fixture.Session;
        Check(session?.StartsWith("desktop-")==true,"ctxkeeper receives an opaque session key");
        Check(chat.History.Count == 2 && original != chat.History[1] && chat.History[0].Files.Count == 3,
            "retry replaces one exchange and preserves attachments");
        var completed=chat.History.ToArray();
        fixture.Incomplete=true;
        await Activate("Retry");
        Check(chat.History.SequenceEqual(completed) && attachments.Children.Count==0 &&
            ((TextBlock)chat.Window.FindName("Notice")).Text.Contains("previous answer"),
            "interrupted retry keeps the original exchange and clears partial output");
        Snapshot(chat.Window,"retry-interrupted",844,580);
        fixture.Incomplete=false;
        fixture.WaitForStop=true;
        var retrying=Activate("Retry");
        chat.Stop();
        await retrying;
        fixture.WaitForStop=false;
        Check(chat.History.SequenceEqual(completed) && chat.Prompt.Text=="" && attachments.Children.Count==0,
            "stopping a retry keeps the original answer and media");
        fixture.Refuse=true;
        chat.Prompt.Text="  Follow up on this.  ";
        chat.Prompt.Select(3,6);
        chat.AddFiles(new[]{audio});
        await chat.Send();
        Check(chat.History.SequenceEqual(completed) && attachments.Children.Count==1 &&
            chat.Prompt.Text=="  Follow up on this.  " && chat.Prompt.SelectionStart==3 && chat.Prompt.SelectionLength==6,
            "failed send restores exact draft, selection and files");
        chat.Prompt.Clear();
        await chat.Send();
        Check(chat.Prompt.Text=="" && attachments.Children.Count==1,"failed media-only send leaves the prompt empty");
        fixture.Refuse=false;
        chat.AddFiles(new[]{new Attachment("practice notes.wav",bytes,server.Caps),
            new Attachment("Morning practice recording.ogg",bytes,server.Caps)});
        Click("Companion");
        Snapshot(chat.Window,"audio-compact",484,400);
        var transcribe=FileAction(2,"Transcribe Morning practice recording.ogg");
        Check(transcribe.TranslatePoint(new Point(),attachments).Y>30 &&
            transcribe.TranslatePoint(new Point(0,transcribe.ActualHeight),attachments).Y<=78,
            "wrapped recording controls fit in the compact composer");
        transcribe.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i=0;i<100 && attachments.Children.Count==3;i++) await Task.Delay(10);
        Check(chat.Prompt.Text=="Spoken text" && chat.Prompt.CaretIndex==chat.Prompt.Text.Length &&
            attachments.Children.Count==2 && FileAction(0,"Transcribe clip.ogg")!=null,
            "transcribe acts on one recording and leaves the others in the draft");
        FileAction(1,"Remove practice notes.wav").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FileAction(0,"Remove clip.ogg").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(attachments.Children.Count==0 && chat.Prompt.Text=="Spoken text","remove file keeps the transcript");
        Click("Companion");
        chat.Prompt.Clear();
        Check(await server.Transcribe(audio, CancellationToken.None) == "Spoken text", "transcript");
        chat.Options = new Generation { ToolText = "[{\"type\":\"function\",\"function\":{\"name\":\"time\",\"parameters\":{\"type\":\"object\"}}}]" };
        chat.Prompt.Text = "What time is it?";
        await chat.Send();
        var call = chat.History.Last().Calls.Single();
        Check(call.Id == "c1" && call.Name == "time" && call.Arguments == "{}", "assemble tool request without executing it");
        LastMessage().Children.OfType<TextBox>().Single(b=>!b.IsReadOnly).Text = "noon";
        await Activate("Send results");
        Check(fixture.Request.Contains("\"tool_call_id\":\"c1\"") && fixture.Request.Contains("noon")
            && chat.History.Count == 6 && chat.History.Last().Text == "Ready","tool result association and follow-up");
        Check(fixture.Session==session,"same ctxkeeper session across follow-ups");
        chat.SelectChat(new List<Turn>());
        chat.Options = new Generation();
        var frame=(Image)chat.Window.FindName("Viewfinder");
        ((Grid)chat.Window.FindName("CameraOverlay")).Visibility=Visibility.Visible;
        chat.CameraUnavailable("No camera found. Connect a camera and try again.");
        Check(((Button)chat.Window.FindName("PickPhoto")).Visibility==Visibility.Visible &&
            ((Border)chat.Window.FindName("PreviewFrame")).Visibility==Visibility.Collapsed &&
            new[]{"Take","UsePhoto","KeepPhoto","Retake","AskPhoto"}.All(name=>
                ((Button)chat.Window.FindName(name)).Visibility==Visibility.Collapsed),
            "camera failure offers a file on a vision model without a blank preview");
        Snapshot(chat.Window,"camera-unavailable",844,580);
        var photoPath=Path.Combine("build","review-"+Guid.NewGuid()+".png");
        var originalPhoto=TestImage(server.Caps,512).Data;
        try {
            File.WriteAllBytes(photoPath,originalPhoto);
            var review=chat.ReviewPhoto(photoPath);
            Click("CancelCamera");
            await review;
            Check(frame.Source==null && attachments.Children.Count==0,"closing during file preview discards a late photo");
            ((Grid)chat.Window.FindName("CameraOverlay")).Visibility=Visibility.Visible;
            await chat.ReviewPhoto(photoPath);
            Snapshot(chat.Window,"review-file",844,580);
            Check(((BitmapSource)frame.Source).PixelWidth==512 && attachments.Children.Count==0 &&
                ((Button)chat.Window.FindName("Retake")).Visibility==Visibility.Collapsed &&
                ((Button)chat.Window.FindName("PickPhoto")).Visibility==Visibility.Visible,
                "a picked photo has a large review and can be replaced before attachment");
            File.WriteAllBytes(photoPath,bytes);
            await chat.ReviewPhoto(photoPath);
            Check(frame.Source==null && ((Button)chat.Window.FindName("UsePhoto")).Visibility==Visibility.Collapsed &&
                ((Button)chat.Window.FindName("PickPhoto")).Visibility==Visibility.Visible,
                "a failed replacement cannot attach the previous photo");
            File.WriteAllBytes(photoPath,originalPhoto);
            await chat.ReviewPhoto(photoPath);
            Click("AskPhoto");
            var voiceImage=(Image)chat.Window.FindName("VoicePhoto");
            Check(((BitmapSource)voiceImage.Source).PixelWidth==160 && chat.History.Count==0 && attachments.Children.Count==1,
                "asking by voice keeps only the draft thumbnail until the user confirms");
            Click("EndVoice");
            await chat.Send();
            Check(chat.History.First().Files.Single().Data.SequenceEqual(originalPhoto) &&
                fixture.Request.Contains("data:image/png;base64,"),"picked photos preserve the original file and format");
            chat.SelectChat(new List<Turn>());
        } finally { File.Delete(photoPath); }
        ((Grid)chat.Window.FindName("CameraOverlay")).Visibility=Visibility.Visible;
        frame.Source=TestImage(server.Caps).Preview;
        ((Button)chat.Window.FindName("Take")).IsEnabled=true;
        Click("Take");
        Snapshot(chat.Window,"review-photo",844,580);
        Check(attachments.Children.Count==0 && ((Button)chat.Window.FindName("UsePhoto")).Visibility==Visibility.Visible,
            "review before adding a photo");
        Click("UsePhoto");
        Check(frame.Source==null && attachments.Children.Count==1 && chat.History.Count==0,"photo is only a draft until Send");
        await chat.Send();
        Check(fixture.Session!=null && fixture.Session!=session && fixture.Request.Contains("data:image/jpeg;base64,"),
            "second ctxkeeper chat gets a fresh session and sends JPEG");
        chat.SelectChat(mediaChat);
        chat.Prompt.Text="Continue";
        await chat.Send();
        Check(fixture.Session==session,"A to B to A restores the original ctxkeeper key");
        chat.SelectChat(new List<Turn>());
        ((Grid)chat.Window.FindName("CameraOverlay")).Visibility=Visibility.Visible;
        frame.Source=TestImage(server.Caps,160).Preview;
        Click("Take");
        int requestsBeforeVoice=fixture.Requests;
        Click("AskPhoto");
        Snapshot(chat.Window,"voice-photo",844,580);
        Check(((Image)chat.Window.FindName("VoicePhoto")).Source!=null && chat.History.Count==0 &&
            attachments.Children.Count==1 && fixture.Requests==requestsBeforeVoice,"voice reviews a photo before sharing");
        string expectedVoiceHint=ChatWindow.VoiceSetupHint(true,false,chat.RecognitionReady,Microphone.HasInput,
            chat.RecordingReady,"your words and this photo",server.Address,true,false,Microphone.HasOutput);
        string actualVoiceHint=((TextBlock)chat.Window.FindName("VoiceHint")).Text;
        Check(actualVoiceHint==expectedVoiceHint,
            "voice photo review shows the active input/output readiness hint");
        Click("EndVoice");
        Check(attachments.Children.Count==1 && chat.History.Count==0 && fixture.Requests==requestsBeforeVoice,
            "cancelling voice keeps the unsent photo");
        Click("Talk");
        string spoken=null;
        chat.ListeningControls(false);
        var speaking=chat.VoiceTurn("What do you see?",CancellationToken.None,(answer,v,url,ct)=>{
            spoken=answer;
            if (!ct.WaitHandle.WaitOne(5000)) throw new Exception("Skip did not cancel playback");
            ct.ThrowIfCancellationRequested();
        });
        var skip=(Button)chat.Window.FindName("SkipVoice");
        Check(skip.Visibility==Visibility.Visible,"voice can skip while waiting for the first word");
        for (int i=0;i<100 && spoken==null;i++) await Task.Delay(10);
        Snapshot(chat.Window,"voice-answer",844,580);
        Click("SkipVoice");
        await speaking;
        Check(spoken=="Ready" && chat.History.Count==2 && chat.History[0].Spoken &&
            fixture.Request.Contains("data:image/jpeg;base64,") && !fixture.Request.Contains("input_audio") &&
            ((Grid)chat.Window.FindName("VoiceOverlay")).Visibility==Visibility.Visible,
            "voice sends only the transcript and photo, excludes reasoning and skips speech without exiting");
        Click("EndVoice");
        int monitorStarts=0;
        Click("Talk");
        var shortVoice=(CheckBox)chat.Window.FindName("ShortVoice");
        Check(shortVoice.IsChecked==false && fixture.Request.Contains("Speak naturally."),
            "voice keeps the original prompt by default");
        shortVoice.IsChecked=true;
        chat.ListeningControls(false);
        var barge=chat.VoiceTurn("Answer once",CancellationToken.None,(answer,v,url,ct)=>{
            chat.Window.Dispatcher.BeginInvoke(new Action(()=>Click("SkipVoice")));
            if (!ct.WaitHandle.WaitOne(3000)) throw new Exception("Interrupt timed out.");
            ct.ThrowIfCancellationRequested();
        },()=>{
            monitorStarts++;
        });
        await barge;
        Check(fixture.Request.Contains("Answer briefly in plain speech") && chat.Options.SystemPrompt.Length==0 &&
            new Generation {SystemPrompt="Keep me"}.ForVoice(server.Caps,true).SystemPrompt=="Keep me",
            "short voice instructions apply to this turn and preserve custom instructions and typed chat");
        Check(monitorStarts==1 && chat.History.Last().Text=="Ready","headset listening begins once and interruption keeps the reply");
        fixture.LengthLimit=true;
        try {
            await chat.VoiceTurn("Length check",CancellationToken.None,(part,v,url,ct)=>{
                throw new Exception("Unfinished final words played after the limit");
            });
            throw new Exception("Truncated voice response reported success");
        } catch (IOException ex) {
            Check(chat.History.Last().HitReplyLimit>0 && ex.Message.Contains("reply limit") &&
                ex.Message.Contains("shorter answer") && !ex.Message.Contains("Ready"),
                "a truncated voice turn explains the reply limit without repeating the partial answer");
        } finally { fixture.LengthLimit=false; }
        fixture.WaitForStop=true;
        int prior=chat.History.Count;
        bool listening=false;
        var thinking=chat.VoiceTurn("Skip before playback",CancellationToken.None,(a,v,url,ct)=>{},()=>listening=true);
        Check(listening,"headset is armed before the first reply token");
        Click("QuietVoice");
        await Task.Delay(60);
        Check(!thinking.IsCompleted && ((Button)chat.Window.FindName("QuietVoice")).Visibility==Visibility.Collapsed &&
            skip.Visibility==Visibility.Visible,"silencing a reply leaves generation running and Skip available");
        Click("SkipVoice");
        await thinking;
        fixture.WaitForStop=false;
        Check(chat.Prompt.Text=="" && chat.History.Count==prior && skip.Visibility==Visibility.Collapsed,
            "skipping before speech leaves the next voice turn ready and the draft empty");
        Click("EndVoice");
        chat.SelectChat(new List<Turn>());
        chat.SaveNote("*","Private test preference");
        var offer=(CheckBox)chat.Window.FindName("OfferTip");
        chat.StartGuide(null,new WindowView(IntPtr.Zero,"Test preview"),TestImage(server.Caps,160).Preview);
        Check(shortVoice.IsChecked==false && shortVoice.Visibility==Visibility.Collapsed,
            "a fresh guide does not inherit the short voice prompt");
        Check(offer.IsChecked==false,"automatic tips default off");
        offer.IsChecked=true;
        chat.ListeningControls(false);
        await chat.VoiceTurn("[Guide tip] Suggest a step.",CancellationToken.None,(a,v,u,ct)=>{},automatic:true);
        Check(offer.IsChecked==false && fixture.Request.Contains("data:image/jpeg;base64,") &&
            !fixture.Request.Contains("Private test preference") && chat.History[0].Files.Count==0,
            "optional tip uses one view, excludes private memory and consumes consent");
        Click("EndVoice");
        Check(offer.Visibility==Visibility.Collapsed && offer.IsChecked==false,"ending sharing resets tip consent");
        chat.SaveNote("*","");
        fixture.Incomplete = true;
        chat.Options = new Generation();
        chat.SelectChat(new List<Turn>());
        chat.Prompt.Text = "Test";
        await chat.Send();
        Check(chat.History.Last().Notice != null && ((TextBlock)chat.Window.FindName("Notice")).Text.Contains("closed"),
            "detect incomplete server stream");
        chat.SwitchServer(null);
        Check(chat.History.Count == 2 && chat.Prompt.Text == "private" && chat.Options.SystemPrompt == "private",
            "restore local chat and unsent draft");
        var routing=new Fixture {Daemon=true};
        using (var host=new ArcaneServer("http://127.0.0.1:8001",routing)) {
            await host.Connect(CancellationToken.None);
            Check(host.Model==null && host.Models.Length==3,"daemon offers loaded IDs for selection");
            await host.Connect(CancellationToken.None,"camera+ctx");
            Check(host.UsesKeeper && !host.CanResume && routing.Selector=="?model=camera%2Bctx","encoded ctxkeeper route");
            await host.Connect(CancellationToken.None,"camera");
            Check(host.Caps.Images && host.Transcriptions && !host.Caps.Audio && host.Model=="camera" && host.CanResume,
                "selected vision and primary speech capabilities are independent");
            chat.SwitchServer(host);
            chat.Prompt.Text="First";
            await chat.Send();
            Check(routing.Checkpoint==null && routing.Request.Contains("\"model\":\"camera\""),"no implicit disk session");
            chat.EditOptions(new Generation(),128);
            ((CheckBox)chat.Window.FindName("Resume")).IsChecked=true;
            chat.ApplyOptions();
            var former=chat.History;
            chat.Prompt.Text="Second";
            await chat.Send();
            string key=routing.Checkpoint;
            Check(key?.StartsWith("desktop-")==true && routing.Session==null && chat.History.Last().Metrics.Contains("12 prompt tokens reused"),
                "opt-in checkpoint receipt");
            Click("NewChat");
            chat.Prompt.Text="Other";
            await chat.Send();
            Check(routing.Checkpoint!=null && routing.Checkpoint!=key,"separate server checkpoints");
            chat.SelectChat(former);
            chat.Prompt.Text="Return";
            await chat.Send();
            Check(routing.Checkpoint==key,"restore original checkpoint id after switching");
            chat.AddFiles(new[] {TestImage(host.Caps)});
            await chat.Send();
            Check(routing.Checkpoint==null,"no checkpoint for media");
            chat.SwitchServer(null);
        }
        chat.Window.Close();
    }
}
