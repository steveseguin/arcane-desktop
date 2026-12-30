using ArcaneDesktop;
using System;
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
    static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback,0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }
    static HttpClient Browser(LocalApi api)
    {
        return new HttpClient(new HttpClientHandler { UseProxy=false }) { BaseAddress=new Uri(api.Address) };
    }
    static StringContent Post(object body) => new StringContent(Json.Write(body),Encoding.UTF8,"application/json");

    static void CheckPcmQueue()
    {
        using (var stop=new CancellationTokenSource()) {
            stop.Cancel();
            try {
                Speech.PlayBlocks((send,token)=>{throw new Exception("Pre-cancelled producer started");},_=>{},stop.Token);
                throw new Exception("Pre-cancelled output succeeded");
            } catch (OperationCanceledException) {}
        }
        using (var stop=new CancellationTokenSource())
        using (var queued=new ManualResetEventSlim()) {
            bool finished=false;
            int played=0;
            try {
                Speech.PlayBlocks((send,token)=>{
                    try {
                        send(new byte[]{1});
                        send(new byte[]{2});
                        queued.Set();
                        send(new byte[]{3});
                    } finally { finished=true; }
                },block=>{
                    played+=block[0];
                    if (!queued.Wait(5000)) throw new TimeoutException("The worker blocked on the first audio write.");
                    stop.Cancel();
                },stop.Token);
                throw new Exception("Ignored cancellation while draining PCM");
            } catch (OperationCanceledException) {}
            Check(played==1 && finished,"stop drops queued speech and releases a blocked producer");
        }
        int sequence=0;
        Speech.PlayBlocks((send,ct)=>{send(new byte[]{4});send(new byte[]{5});},
            b=>sequence=10*sequence+b[0],CancellationToken.None);
        Check(sequence==45,"following request plays only its own ordered PCM");
        try {
            Speech.PlayBlocks((send,token)=>{
                for (int i=0;i<8;i++) send(new byte[]{1});
            },b=>{throw new IOException("device closed");},CancellationToken.None);
            throw new Exception("Output error lost");
        } catch (IOException ex) when (ex.Message=="device closed") {}
        try {
            Speech.PlayBlocks((send,token)=>{throw new ServiceError(429,"busy");},b=>{},CancellationToken.None);
            throw new Exception("Producer error lost");
        } catch (ServiceError ex) when (ex.Status==429) {}
        Check(true,"speech preserves playback and worker errors");
    }

    // Real local synthesis, no microphone, playback device or online service.
    static async Task CheckVoicePacks()
    {
        await Task.Run(CheckPcmQueue);
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        var speech=chat.speech;
        try {
            if (!speech.PiperJoe.Ready || !speech.Kokoro.Ready)
                throw new InvalidOperationException("Install Piper Joe and Kokoro in Local services first.");
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
            var voiceList=(ComboBox)chat.Window.FindName("Voice");
            var choice=Speech.KokoroVoices.Keys.First();
            voiceList.SelectedItem=choice;
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
            Check(ServiceOptions.Read(prefs.ServicePath).Voice==choice && !speech.Kokoro.Loaded,
                "Kokoro selection persists with no synthesis on save");
            using (var api=new LocalApi(new ServiceOptions {Port=FreePort()},speech,(job,ct)=>{}))
            using (var client=Browser(api)) {
                var health=Json.Read(await client.GetStringAsync("health"));
                var choices=(object[])Json.Get(health,"voices");
                foreach (string voice in new[]{Speech.Joe}.Concat(Speech.KokoroVoices.Keys)) {
                    int rate=voice==Speech.Joe ? Speech.Rate : 24000;
                    Check(choices.Contains(voice) && voiceList.Items.Contains(voice),voice+" in Desktop and API");
                    var result=await client.PostAsync("v1/audio/speech",Post(new {
                        voice,input="The blue train arrives at seven on Monday morning."
                    }));
                    result.EnsureSuccessStatusCode();
                    var wav=await result.Content.ReadAsByteArrayAsync();
                    Check(wav.Length>rate && BitConverter.ToInt32(wav,24)==rate && BitConverter.ToInt32(wav,40)==wav.Length-44 &&
                        wav.Skip(44).Any(b=>b!=0),voice+" speech WAV and sample rate");
                    if (speech.RecordingPack(Speech.TranscribeNano).Ready) {
                        var words=await Task.Run(()=>speech.Transcribe(wav,CancellationToken.None,Speech.TranscribeNano,"en"));
                        Check(words.ToLowerInvariant().Contains("blue train"),voice+" round trip through Cohere Nano");
                    }
                    var pcm=await client.PostAsync("v1/audio/speech",Post(new {voice,input="Ready. Here is the result.",stream=true}));
                    pcm.EnsureSuccessStatusCode();
                    Check(pcm.Headers.TransferEncodingChunked==true &&
                        pcm.Headers.GetValues("X-Arcane-Audio-Sample-Rate").Single()==rate.ToString() &&
                        (await pcm.Content.ReadAsByteArrayAsync()).Length>rate,voice+" streamed PCM");
                }
            }
            await Task.Run(()=>{
                foreach (var voice in new[]{Speech.Joe,Speech.KokoroVoices.Keys.First()}) {
                    var pack=speech.VoicePack(voice);
                    int writes=0;
                    using (var stop=new CancellationTokenSource()) {
                        try {
                            speech.Speak("Start here. Continue with another phrase.",voice,"",(rate,bytes)=>{
                                writes++;
                                // Simulate a slow speaker. The completed request should release
                                // the pipe while its first phrase is still playing.
                                for (int n=0;;n++) {
                                    try { pack.Run(Array.Empty<byte>(),_=>{},CancellationToken.None); break; }
                                    catch (ServiceError ex) when (ex.Status==429 && n<200) { Thread.Sleep(10); }
                                }
                                stop.Cancel();
                            },stop.Token);
                            throw new Exception("Ignored voice cancellation");
                        } catch (OperationCanceledException) {}
                    }
                    Check(writes==1 && pack.Loaded && speech.Wave("Ready.",voice,"",CancellationToken.None).Length>1000,
                        voice+" stopping playback keeps a finished worker warm");
                    // An in-flight pipe has no safe boundary yet. The following
                    // request must start fresh, even if the end marker was buffered.
                    using (var stop=new CancellationTokenSource()) {
                        var prefix=pack==speech.Kokoro ? Speech.KokoroVoices[voice]+"\n" : "";
                        try {
                            pack.Run(Encoding.UTF8.GetBytes(prefix+"Start here."),_=>stop.Cancel(),stop.Token);
                            throw new Exception("Ignored cancellation inside synthesis");
                        } catch (OperationCanceledException) {}
                    }
                    Check(!pack.Loaded && speech.Wave("Ready.",voice,"",CancellationToken.None).Length>1000,
                        voice+" interrupted synthesis discards the unfinished pipe and restarts");
                }
            });
            chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
            Check(!speech.PiperJoe.Loaded && !speech.Kokoro.Loaded,"idle local voices released");
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    static async Task CheckServices(ChatWindow chat)
    {
        await Task.Run(CheckPcmQueue);
        await CheckB70Connections();
        await CheckTinyAsr(false);
        var cfg = new ServiceOptions { Port=FreePort(),Origins="https://example.org" };
        Check(!cfg.ReadReplies,"automatic playback starts off");
        cfg.ReadReplies=true;
        var spoken=new Turn("assistant","An answer") { Reasoning="private" };
        var plain=new Generation();
        Check(ChatWindow.AutoRead(spoken,plain) && !ChatWindow.AutoRead(spoken,new Generation {Format="JSON object"}) &&
            !ChatWindow.AutoRead(new Turn("assistant","```cs\nint x;\n```"),plain) &&
            !ChatWindow.AutoRead(new Turn("assistant","heard"){Spoken=true},plain) &&
            !ChatWindow.AutoRead(new Turn("assistant","partial"){Notice="Stopped"},plain),"speak only complete chat replies once");
        Check(cfg.Allow("https://example.org") && cfg.Allow("http://localhost:3000") && cfg.Allow("http://127.0.0.1:9000") &&
            !cfg.Allow("https://example.org.invalid") && !cfg.Allow("null"),"exact CORS origins");
        cfg.LoopbackApps = false;
        Check(!cfg.Allow("http://localhost:3000") && cfg.Allow(cfg.Address),"same origin demo stays available");
        string path = Path.GetFullPath("build/test-" + Guid.NewGuid() + ".services");
        try {
            cfg.Save(path);
            var saved = ServiceOptions.Read(path);
            Check(saved.Port == cfg.Port && !saved.LoopbackApps && saved.Origins == cfg.Origins && !saved.LaunchServer && saved.ReadReplies,"service preferences");
        } finally { File.Delete(path); }
        Check(ChatWindow.LatestRelease("[{\"tag_name\":\"v0.5.0-preview.1\"},{\"tag_name\":\"v1.0.0\",\"draft\":true}]",
            new Version(0,4,0)) == "v0.5.0-preview.1","Desktop preview notifications ignore drafts");
        Check(ChatWindow.LatestRelease("[{\"tag_name\":\"v0.4.0-preview.2\"},{\"tag_name\":\"v0.4.0\"}]",
            new Version(0,4,0,0)) == "v0.4.0","stable release supersedes same-version previews");
        await CheckNativeRoute(chat.speech,false);
        await CheckNativeRoute(chat.speech,true);
        await CheckNativeVoice(chat.speech);
        await CheckSaveDuringSpeech();
        Check(!Speech.OffersPcm(new { }) && !Speech.OffersPcm(Json.Read("{\"tts\":{\"enabled\":false}}")) &&
            !Speech.OffersPcm(Json.Read("{\"tts\":{\"enabled\":true,\"formats\":[\"wav\"]}}")) &&
            !Speech.OffersPcm(Json.Read("{\"desktop_gateway\":true,\"tts\":true}")) &&
            Speech.OffersPcm(Json.Read("{\"tts\":{\"enabled\":true,\"loaded\":false}}")),
            "skip disabled, recursive and WAV-only speech routes while allowing lazy PCM");
        await CheckBrowserContract(chat.speech);
        chat.StartApi(cfg);
        try {
            chat.ServicesPanel(true);
            ((TextBox)chat.Window.FindName("ApiPort")).Text=cfg.Port.ToString();
            ((TextBox)chat.Window.FindName("Origins")).Text=cfg.Origins;
            ((CheckBox)chat.Window.FindName("LoopbackApps")).IsChecked=cfg.LoopbackApps;
            var tabs = (TabControl)chat.Window.FindName("ServiceTabs");
            var report=(TextBox)chat.Window.FindName("DiagnosticReport");
            Check(report.Text=="","opening services does not scan graphics hardware");
            for (int i=0; i<tabs.Items.Count; ++i) {
                tabs.SelectedIndex = i;
                await Task.Delay(50);
                if (((TabItem)chat.Window.FindName("DiagnosticsTab")).IsSelected) {
                    for (int n=0;n<100 && report.Text=="Reading hardware…";n++) await Task.Delay(50);
                    Check(report.Text.Contains(cfg.Address),"diagnostics report the running browser API");
                    Check(report.Text.Contains("\nWindow rendering "+RenderFallback.Mode+"\n"),"diagnostics report how the window is drawn");
                }
                Snapshot(chat.Window,"services-" + i,844,580);
            }
            tabs.SelectedIndex = 0;
            chat.ServicesPanel(false);
            using (var client = Browser(chat.api)) {
                client.DefaultRequestHeaders.Add("Origin","http://localhost:9001");
                Check((await client.GetAsync("health")).StatusCode == HttpStatusCode.Forbidden,"deny an unlisted origin");
                client.DefaultRequestHeaders.Remove("Origin");
                client.DefaultRequestHeaders.Add("Origin","https://example.org");
                var opt = await client.SendAsync(new HttpRequestMessage(HttpMethod.Options,"v1/audio/speech"));
                Check(opt.StatusCode == HttpStatusCode.NoContent && opt.Headers.GetValues("Access-Control-Allow-Origin").Single() ==
                    "https://example.org","browser preflight");
                Check((await client.GetStringAsync("/")).Contains("Local studio") &&
                    (await client.GetStringAsync("arcane.js")).Contains("class Arcane"),"embedded browser demo and SDK");
                using (var icon = await client.GetAsync("favicon.ico"))
                    Check(icon.IsSuccessStatusCode && icon.Content.Headers.ContentType.MediaType == "image/x-icon" &&
                        (await icon.Content.ReadAsByteArrayAsync()).SequenceEqual(File.ReadAllBytes("build/Arcane.ico")),
                        "browser demo serves the desktop icon");
                Check((await client.PostAsync("v1/chat/completions",Post(new {}))).StatusCode == HttpStatusCode.ServiceUnavailable,
                    "speech-only mode requires no GPU or chat model");
                Check((await client.PostAsync("v1/audio/speech",Post(new {input=""}))).StatusCode == HttpStatusCode.BadRequest,
                    "empty speech input rejected");
                var info = Json.Read(await client.GetStringAsync("/health"));
                Check(Equals(Json.Get(info,"max_concurrent_generations"),0) &&
                    !Json.Flag(Json.Get(info,"client_capabilities"),"chat") &&
                    Json.Flag(info,"tts")==chat.speech.Voices("").Any(v=>v!=Speech.Auto),
                    "speech-only health has no chat capacity");
                var voices = (object[])Json.Get(info,"voices");
                Check(voices.Contains(Speech.Joe)==chat.speech.PiperJoe.Ready &&
                    Speech.KokoroVoices.Keys.All(v=>voices.Contains(v)==chat.speech.Kokoro.Ready) &&
                    chat.speech.VoicePack(Speech.Auto)==(chat.speech.Piper.Ready ? chat.speech.Piper : null),
                    "optional local voices follow installations without changing Automatic");
                var voice = voices.Cast<string>().FirstOrDefault(v => v!=Speech.Auto && v!=Speech.Native && chat.speech.VoicePack(v)==null);
                if (voice != null) {
                    var response = await client.PostAsync("v1/audio/speech",Post(new {input="This is a short test.",voice}));
                    var wav = await response.Content.ReadAsByteArrayAsync();
                    Check(response.IsSuccessStatusCode && wav.Length > 1000 && Encoding.ASCII.GetString(wav,0,4) == "RIFF" &&
                        BitConverter.ToInt32(wav,40) == wav.Length-44 && BitConverter.ToInt32(wav,24)==Speech.Rate,"Windows WAV header and samples");
                    var pcm = await client.PostAsync("v1/audio/speech",Post(new {input="First phrase. Second phrase.",voice,stream=true}));
                    Check(pcm.Headers.TransferEncodingChunked == true && pcm.Headers.GetValues("X-Audio-Sample-Rate").Single()=="22050" &&
                        pcm.Headers.GetValues("X-Arcane-Audio-Sample-Rate").Single()=="22050" &&
                        pcm.Headers.GetValues("X-Arcane-Audio-Channels").Single()=="1" &&
                        pcm.Headers.GetValues("X-Arcane-Audio-Sample-Format").Single()=="s16le" &&
                        pcm.Headers.GetValues("Access-Control-Expose-Headers").Any(h=>h.Contains("X-Arcane-Audio-Sample-Format")) &&
                        (await pcm.Content.ReadAsByteArrayAsync()).Length > 1000,"chunked PCM16 audio");
                } else Console.WriteLine("SKIPPED Windows audio. No Windows voices available.");
                if (chat.speech.Piper.Ready && chat.speech.Whisper.Ready) {
                    var speech = await client.PostAsync("v1/audio/speech",Post(new {
                        voice=Speech.Neural, input="The blue train arrives at seven on Monday morning." }));
                    speech.EnsureSuccessStatusCode();
                    using (var form = new MultipartFormDataContent()) {
                        form.Add(new ByteArrayContent(await speech.Content.ReadAsByteArrayAsync()),"file","clip.wav");
                        var words = await client.PostAsync("v1/audio/transcriptions",form);
                        var transcript = await words.Content.ReadAsStringAsync();
                        bool recognized=words.IsSuccessStatusCode && transcript.ToLowerInvariant().Contains("blue train");
                        Check(recognized,"Piper WAV to multipart Whisper transcription" +
                            (recognized ? "" : " received HTTP "+(int)words.StatusCode+" "+transcript));
                    }
                    chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
                    Check(!chat.speech.Whisper.Loaded && !chat.speech.Piper.Loaded,"idle speech packs released");
                } else Console.WriteLine("SKIPPED optional pack round trip. Install Piper and Whisper to test.");
            }
        } finally { chat.StopApi(); }
        chat.StartApi(cfg);
        chat.StopApi();
        Check(chat.api==null,"stop and rebind on the same port");
    }

    static async Task CheckSaveDuringSpeech()
    {
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")));
        using (var mock=new HttpListener()) {
            var endpoint="http://127.0.0.1:"+FreePort();
            mock.Prefixes.Add(endpoint+"/");
            mock.Start();
            var config=new ServiceOptions { Port=FreePort(), Voice=Speech.Native, Native=endpoint };
            config.Save(prefs.ServicePath);
            var chat=new ChatWindow(prefs);
            void Click(string id) => ((Button)chat.Window.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try {
                chat.ServicesPanel(true);
                ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
                Click("ServerToggle");
                var listener=chat.api;
                using (var client=Browser(listener)) {
                    var pending=mock.GetContextAsync();
                    var call=client.PostAsync("v1/audio/speech",Post(new {input="Test",stream=true}));
                    if (await Task.WhenAny(pending,call,Task.Delay(10000))!=pending)
                        throw new Exception("Speech request did not reach the local voice.");
                    using (var reply=(await pending).Response) {
                        reply.Headers["X-Audio-Sample-Rate"]="24000";
                        reply.SendChunked=true;
                        reply.OutputStream.Write(new byte[1200],0,1200);
                        ((TextBox)chat.Window.FindName("IdleMinutes")).Text="19";
                        Click("SaveServices");
                        Check(listener==chat.api && ServiceOptions.Read(prefs.ServicePath).Idle==19,
                            "saving desktop preferences keeps the active listener");
                        reply.OutputStream.Write(new byte[1200],0,1200);
                    }
                    using (var audio=await call)
                        Check(audio.IsSuccessStatusCode && (await audio.Content.ReadAsByteArrayAsync()).Length==2400,
                            "a streaming browser voice request survives a settings save");
                    ((CheckBox)chat.Window.FindName("LoopbackApps")).IsChecked=false;
                    Click("SaveServices");
                    client.DefaultRequestHeaders.Add("Origin","http://localhost:9001");
                    Check(chat.api!=null && listener!=chat.api && (await client.GetAsync("health")).StatusCode==HttpStatusCode.Forbidden,
                        "changing browser origin permissions takes effect immediately");
                }
            } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
        }
    }

    static async Task CheckNativeRoute(Speech speech,bool v2)
    {
        var address = "http://127.0.0.1:" + FreePort();
        using (var mock = new HttpListener())
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10))) {
            mock.Prefixes.Add(address + "/");
            mock.Start();
            var call = Task.Run(() => speech.Wave("Example",Speech.Auto,address,deadline.Token));
            foreach (var path in new[] {"/health","/v1/audio/speech"}) {
                var incoming = mock.GetContextAsync();
                if (await Task.WhenAny(incoming,call,Task.Delay(10000)) != incoming)
                    throw new Exception("Native route did not reach " + path);
                var ctx = await incoming;
                Check(ctx.Request.Url.AbsolutePath == path,"mock native speech " + path);
                using (var response = ctx.Response) {
                    if (path == "/health") response.Close(Encoding.UTF8.GetBytes(v2 ?
                        "{\"tts\":{\"enabled\":true,\"formats\":[\"pcm\",\"wav\"],\"streaming\":true}}" : "{\"tts\":true}"),false);
                    else {
                        if (v2) {
                            response.Headers["X-Arcane-Audio-Sample-Rate"] = "24000";
                            response.Headers["X-Arcane-Audio-Channels"] = "1";
                            response.Headers["X-Arcane-Audio-Sample-Format"] = "s16le";
                        } else response.Headers["X-Audio-Sample-Rate"] = "24000";
                        response.Close(new byte[2400],false);
                    }
                }
            }
            var wave = await call;
            Check(wave.Length==2444 && BitConverter.ToInt32(wave,24)==24000,"native adapter preserves PCM rate");
        }
    }

    static async Task CheckNativeVoice(Speech speech)
    {
        const string healthJson = "{\"status\":\"ready\",\"backend\":\"arcane-voice\",\"model\":\"kokoro-82m\"," +
            "\"sample_rate\":24000,\"channels\":1,\"sample_format\":\"s16le\",\"voices\":[\"af_heart\",\"am_michael\"]," +
            "\"formats\":[\"wav\",\"pcm\"],\"streaming\":true,\"loaded\":true,\"stt_enabled\":true," +
            "\"stt_model\":\"whisper-tiny-en\",\"multilingual\":false}";
        const string multiHealthJson = "{\"status\":\"ready\",\"backend\":\"arcane-voice\",\"model\":\"kokoro-82m\"," +
            "\"sample_rate\":24000,\"channels\":1,\"sample_format\":\"s16le\",\"voices\":[\"af_heart\",\"am_michael\"]," +
            "\"formats\":[\"wav\",\"pcm\"],\"streaming\":true,\"loaded\":true,\"stt_enabled\":true," +
            "\"stt_model\":\"whisper-base\",\"multilingual\":true}";
        var health = Json.Read(healthJson);
        var multiHealth = Json.Read(multiHealthJson);
        Check(Speech.OffersPcm(health) && Speech.OffersStt(health) && !Speech.OffersMultilingualStt(health) &&
            Speech.OffersStt(multiHealth) && Speech.OffersMultilingualStt(multiHealth) &&
            Speech.OffersVoice(health,"af_heart") && Speech.OffersVoice(health,"am_michael") &&
            Speech.OffersVoice(health,null) && !Speech.OffersVoice(health,"bf_emma"),
            "arcane-voice health advertises PCM, STT, multilingual flag and supported Kokoro voices");
        Check(Speech.OffersStt(Json.Read("{\"status\":\"ok\",\"stt\":{\"enabled\":true}}")) &&
            !Speech.OffersMultilingualStt(Json.Read("{\"status\":\"ok\",\"stt\":{\"enabled\":true}}")) &&
            Speech.OffersMultilingualStt(Json.Read("{\"status\":\"ok\",\"stt\":{\"enabled\":true,\"multilingual\":true}}")) &&
            !Speech.OffersMultilingualStt(Json.Read("{\"status\":\"ok\",\"stt\":{\"enabled\":false,\"multilingual\":true}}")) &&
            !Speech.OffersStt(Json.Read("{\"status\":\"ok\",\"stt\":{\"enabled\":false}}")) &&
            !Speech.OffersStt(Json.Read("{}")) && !Speech.OffersStt(null),
            "OffersStt and OffersMultilingualStt recognize nested stt flags and reject disabled STT");
        var gateway = Json.Read("{\"desktop_gateway\":true,\"backend\":\"arcane-voice\",\"streaming\":true,\"stt_enabled\":true,\"multilingual\":true,\"voices\":[\"af_heart\"]}");
        var errored = Json.Read("{\"status\":\"error\",\"backend\":\"arcane-voice\",\"streaming\":true,\"stt_enabled\":true,\"multilingual\":true,\"voices\":[\"af_heart\"]}");
        var wavOnly = Json.Read("{\"status\":\"ready\",\"backend\":\"arcane-voice\",\"formats\":[\"wav\"],\"streaming\":true,\"voices\":[\"af_heart\"]}");
        var noVoices = Json.Read("{\"tts\":{\"enabled\":true,\"formats\":[\"pcm\"]}}");
        Check(!Speech.OffersPcm(gateway) && !Speech.OffersStt(gateway) && !Speech.OffersMultilingualStt(gateway) && !Speech.OffersVoice(gateway,"af_heart") &&
            !Speech.OffersPcm(errored) && !Speech.OffersStt(errored) && !Speech.OffersMultilingualStt(errored) && !Speech.OffersVoice(errored,"af_heart") &&
            !Speech.OffersVoice(wavOnly,"af_heart") && Speech.OffersVoice(noVoices,"af_heart"),
            "native capability checks reject desktop_gateway, error status and WAV-only while allowing unlisted voices");

        // Local loopback fake arcane-voice server: Kokoro voice forwarding + Whisper STT + cache.
        var address = "http://127.0.0.1:" + FreePort();
        int healthHits = 0, sttHits = 0;
        string postedVoice = null, postedInput = null, postedFormat = null, sttContentType = null, sttQuery = null;
        bool postedStream = false;
        byte[] postedWav = null;
        var samplePcm = new byte[4800];
        for (int i = 0; i < samplePcm.Length; i += 2) {
            short sample = (short)(Math.Sin(i * 0.05) * 8000);
            samplePcm[i] = (byte)(sample & 0xff);
            samplePcm[i + 1] = (byte)((sample >> 8) & 0xff);
        }
        using (var mock = new HttpListener())
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15))) {
            mock.Prefixes.Add(address + "/");
            mock.Start();
            var server = Task.Run(async () => {
                while (!stop.IsCancellationRequested) {
                    HttpListenerContext ctx;
                    try { ctx = await mock.GetContextAsync(); }
                    catch (Exception) { break; }
                    using (var res = ctx.Response) {
                        var path = ctx.Request.Url.AbsolutePath;
                        if (path == "/health") {
                            Interlocked.Increment(ref healthHits);
                            res.ContentType = "application/json";
                            res.Close(Encoding.UTF8.GetBytes(healthJson),false);
                        } else if (path == "/v1/audio/speech") {
                            using (var reader = new StreamReader(ctx.Request.InputStream,Encoding.UTF8)) {
                                var body = Json.Read(reader.ReadToEnd());
                                postedVoice = Json.Str(body,"voice");
                                postedInput = Json.Str(body,"input");
                                postedFormat = Json.Str(body,"response_format");
                                postedStream = Json.Flag(body,"stream");
                            }
                            res.Headers["X-Arcane-Audio-Sample-Rate"] = "24000";
                            res.Headers["X-Arcane-Audio-Channels"] = "1";
                            res.Headers["X-Arcane-Audio-Sample-Format"] = "s16le";
                            res.SendChunked = true;
                            res.OutputStream.Write(samplePcm,0,samplePcm.Length / 2);
                            res.OutputStream.Flush();
                            res.OutputStream.Write(samplePcm,samplePcm.Length / 2,samplePcm.Length - samplePcm.Length / 2);
                            res.Close();
                        } else if (path == "/v1/audio/transcriptions") {
                            Interlocked.Increment(ref sttHits);
                            sttContentType = ctx.Request.ContentType;
                            sttQuery = ctx.Request.Url.Query;
                            using (var ms = new MemoryStream()) {
                                ctx.Request.InputStream.CopyTo(ms);
                                postedWav = ms.ToArray();
                            }
                            res.ContentType = "application/json";
                            res.Close(Encoding.UTF8.GetBytes("{\"text\":\"  Check fleet status.  \"}"),false);
                        } else {
                            res.StatusCode = 404;
                            res.Close();
                        }
                    }
                }
            });
            try {
                var wave = await Task.Run(() => speech.Wave("Check fleet status.","Kokoro · Heart (US)",address,stop.Token));
                Check(postedVoice == "af_heart" && postedInput == "Check fleet status." && postedFormat == "pcm" && postedStream &&
                    wave.Length == 44 + samplePcm.Length && Encoding.ASCII.GetString(wave,0,4) == "RIFF" &&
                    BitConverter.ToInt32(wave,24) == 24000 && BitConverter.ToInt32(wave,40) == samplePcm.Length &&
                    wave.Skip(44).SequenceEqual(samplePcm),
                    "Kokoro · Heart (US) forwards voice=af_heart and streams 24 kHz s16le PCM");
                Check(await Task.Run(() => speech.HasNativeStt(address,stop.Token)) && healthHits == 1,
                    "HasNativeStt reuses cached health probe without extra round-trips");
                var transcript = await Task.Run(() => speech.TranscribeFromServer(address,wave,stop.Token));
                Check(transcript == "Check fleet status." && string.IsNullOrEmpty(sttQuery) &&
                    (sttContentType ?? "").StartsWith("audio/wav",StringComparison.OrdinalIgnoreCase) &&
                    postedWav != null && postedWav.SequenceEqual(wave),
                    "TranscribeFromServer posts audio/wav to /v1/audio/transcriptions and trims text");
                var frTranscript = await Task.Run(() => speech.TranscribeFromServer(address,wave,stop.Token,"fr"));
                Check(frTranscript == "Check fleet status." && sttQuery == "?language=fr",
                    "TranscribeFromServer forwards explicit language query parameter");

                // Cohere selection must never divert to native STT; English Whisper uses native STT.
                // Multilingual Whisper must NOT divert to an English-only native server.
                var prefs = new Preferences(Path.GetFullPath(Path.Combine("build","nv-" + Guid.NewGuid() + ".txt")),@"Software\ArcaneNoInstallTest");
                var nativeOpt = new ServiceOptions { Port = FreePort(), Native = address, EnglishVoice = true };
                nativeOpt.Save(prefs.ServicePath);
                var voiceWin = new ChatWindow(prefs);
                try {
                    var enDecoder = voiceWin.MicrophoneDecoder(true,stop.Token);
                    Check(await Task.Run(() => enDecoder(wave)) == "Check fleet status." && string.IsNullOrEmpty(sttQuery),
                        "MicrophoneDecoder routes Whisper English through native STT");
                    int beforeAutoStt = sttHits;
                    var autoDecoder = voiceWin.MicrophoneDecoder(false,stop.Token);
                    if (!voiceWin.speech.Whisper.Ready) {
                        bool failedLocally = false;
                        try { await Task.Run(() => autoDecoder(wave)); }
                        catch (ServiceError ex) when (ex.Status == 503 && ex.Code == "model_not_found") { failedLocally = true; }
                        Check(failedLocally && sttHits == beforeAutoStt,
                            "MicrophoneDecoder does not route non-English Whisper to an English-only native server");
                    } else {
                        Check(!await Task.Run(() => voiceWin.speech.HasNativeMultilingualStt(address,stop.Token)) && sttHits == beforeAutoStt,
                            "English-only native server reports HasNativeMultilingualStt=false");
                    }
                } finally { voiceWin.Window.Close(); }
                var cohereOpt = new ServiceOptions { Port = FreePort(), Native = address, CohereModel = Speech.TranscribeNano };
                cohereOpt.Save(prefs.ServicePath);
                var cohereWin = new ChatWindow(prefs);
                try {
                    int beforeHits = healthHits;
                    var cohereDecoder = cohereWin.MicrophoneDecoder(true,stop.Token);
                    if (!cohereWin.speech.RecordingPack(Speech.TranscribeNano).Ready) {
                        bool failedLocally = false;
                        try { await Task.Run(() => cohereDecoder(wave)); }
                        catch (ServiceError ex) when (ex.Status == 503 && ex.Code == "model_not_found") { failedLocally = true; }
                        Check(failedLocally && healthHits == beforeHits,"Cohere selection stays on Cohere instead of native STT");
                    } else {
                        Check(healthHits == beforeHits,"Cohere selection does not probe native STT");
                    }
                } finally { cohereWin.Window.Close(); File.Delete(prefs.ServicePath); }
            } finally {
                stop.Cancel();
                mock.Close();
                try { await server; } catch (Exception) { }
            }
        }

        // Multilingual native server (whisper-base): non-English MicrophoneDecoder routes with ?language=auto.
        var multiAddress = "http://127.0.0.1:" + FreePort();
        string multiQuery = null;
        int multiSttHits = 0;
        using (var multiMock = new HttpListener())
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15))) {
            multiMock.Prefixes.Add(multiAddress + "/");
            multiMock.Start();
            var server = Task.Run(async () => {
                while (!stop.IsCancellationRequested) {
                    HttpListenerContext ctx;
                    try { ctx = await multiMock.GetContextAsync(); }
                    catch (Exception) { break; }
                    using (var res = ctx.Response) {
                        if (ctx.Request.Url.AbsolutePath == "/health") {
                            res.ContentType = "application/json";
                            res.Close(Encoding.UTF8.GetBytes(multiHealthJson),false);
                        } else if (ctx.Request.Url.AbsolutePath == "/v1/audio/transcriptions") {
                            Interlocked.Increment(ref multiSttHits);
                            multiQuery = ctx.Request.Url.Query;
                            res.ContentType = "application/json";
                            res.Close(Encoding.UTF8.GetBytes("{\"text\":\"  Bonjour la flotte.  \"}"),false);
                        } else {
                            res.StatusCode = 404;
                            res.Close();
                        }
                    }
                }
            });
            var prefs = new Preferences(Path.GetFullPath(Path.Combine("build","nvm-" + Guid.NewGuid() + ".txt")),@"Software\ArcaneNoInstallTest");
            try {
                new ServiceOptions { Port = FreePort(), Native = multiAddress, EnglishVoice = false }.Save(prefs.ServicePath);
                var multiWin = new ChatWindow(prefs);
                try {
                    Check(await Task.Run(() => multiWin.speech.HasNativeMultilingualStt(multiAddress,stop.Token)),
                        "multilingual native server advertises HasNativeMultilingualStt=true");
                    var autoDecoder = multiWin.MicrophoneDecoder(false,stop.Token);
                    var multiText = await Task.Run(() => autoDecoder(new byte[]{1,2,3,4}));
                    Check(multiText == "Bonjour la flotte." && multiSttHits == 1 && multiQuery == "?language=auto",
                        "MicrophoneDecoder routes non-English Whisper to multilingual native STT with ?language=auto");
                    var enDecoder = multiWin.MicrophoneDecoder(true,stop.Token);
                    var enText = await Task.Run(() => enDecoder(new byte[]{1,2,3,4}));
                    Check(enText == "Bonjour la flotte." && multiSttHits == 2 && multiQuery == "?language=en",
                        "MicrophoneDecoder pins ?language=en when English Whisper routes to a multilingual native server");
                } finally { multiWin.Window.Close(); }
            } finally {
                stop.Cancel();
                multiMock.Close();
                try { await server; } catch (Exception) { }
                File.Delete(prefs.ServicePath);
            }
        }

        // Graceful fallback when native server returns 503 or is unreachable.
        var failingAddress = "http://127.0.0.1:" + FreePort();
        int failingHealthHits = 0;
        bool failHealth = false;
        using (var failing = new HttpListener())
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15))) {
            failing.Prefixes.Add(failingAddress + "/");
            failing.Start();
            var server = Task.Run(async () => {
                while (!stop.IsCancellationRequested) {
                    HttpListenerContext ctx;
                    try { ctx = await failing.GetContextAsync(); }
                    catch (Exception) { break; }
                    using (var res = ctx.Response) {
                        if (ctx.Request.Url.AbsolutePath == "/health" && !failHealth) {
                            Interlocked.Increment(ref failingHealthHits);
                            res.ContentType = "application/json";
                            res.Close(Encoding.UTF8.GetBytes(healthJson),false);
                        } else {
                            res.StatusCode = 503;
                            res.Close();
                        }
                    }
                }
            });
            try {
                Check(await Task.Run(() => speech.HasNativeStt(failingAddress,stop.Token)),"healthy server initially advertises native STT");
                bool sttFailed = false;
                try { await Task.Run(() => speech.TranscribeFromServer(failingAddress,new byte[]{1,2,3,4},stop.Token)); }
                catch (HttpRequestException) { sttFailed = true; }
                Check(sttFailed,"TranscribeFromServer surfaces 503 for caller fallback");
                failHealth = true;
                Check(!await Task.Run(() => speech.HasNativeStt(failingAddress,stop.Token)) && failingHealthHits == 1,
                    "503 invalidates cached health so re-probe observes degraded server");
                if (speech.Voices("").Any(v => v != Speech.Auto)) {
                    failHealth = false;
                    var fallbackWave = await Task.Run(() => speech.Wave("Fallback works.",Speech.Auto,failingAddress,stop.Token));
                    Check(fallbackWave.Length > 1000 && Encoding.ASCII.GetString(fallbackWave,0,4) == "RIFF",
                        "Auto speech falls back cleanly to local voice when native server returns 503");
                }
            } finally {
                stop.Cancel();
                failing.Close();
                try { await server; } catch (Exception) { }
            }
        }

        // Local whisper-base auto-preference over whisper-base.en / whisper-tiny-en while honoring explicit override.
        var weightsRoot = Path.Combine(Path.GetTempPath(),"arcane-whisper-pref-" + Guid.NewGuid().ToString("N"));
        try {
            Directory.CreateDirectory(weightsRoot);
            void Stage(string name) {
                var d = Path.Combine(weightsRoot,name);
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d,"config.json"),"{}");
                File.WriteAllBytes(Path.Combine(d,"model.safetensors"),new byte[]{1});
            }
            Check(Speech.PreferredWhisperModel(weightsRoot) == null,"empty weights dir returns null");
            Stage("whisper-tiny-en");
            Check(Speech.PreferredWhisperModel(weightsRoot) == "whisper-tiny-en","falls back to whisper-tiny-en when alone");
            Stage("whisper-base.en");
            Check(Speech.PreferredWhisperModel(weightsRoot) == "whisper-base.en","prefers whisper-base.en over whisper-tiny-en");
            Stage("whisper-base");
            Check(Speech.PreferredWhisperModel(weightsRoot) == "whisper-base",
                "auto-prefers multilingual whisper-base over whisper-base.en when both are staged");
            Check(Speech.PreferredWhisperModel(weightsRoot,"whisper-base.en") == "whisper-base.en" &&
                Speech.PreferredWhisperModel(weightsRoot,"whisper-tiny-en") == "whisper-tiny-en",
                "explicit whisper model override always wins over auto-preference");
            Check(speech.Recognizer(true,explicitWhisper:"whisper-base.en") == speech.BaseEn &&
                speech.Recognizer(false,explicitWhisper:"whisper-base") == speech.Base,
                "Speech.Recognizer honors explicit whisper-base / whisper-base.en overrides");
        } finally {
            try { Directory.Delete(weightsRoot,true); } catch (Exception) { }
        }

        // Unreachable endpoint fails fast and falls back cleanly.
        var deadAddress = "http://127.0.0.1:" + FreePort();
        Check(!await Task.Run(() => speech.HasNativeStt(deadAddress,CancellationToken.None)) &&
            !await Task.Run(() => speech.HasNativeVoice(deadAddress,"af_heart",CancellationToken.None)),
            "unreachable native endpoint reports unavailable cleanly");
        if (speech.Voices("").Any(v => v != Speech.Auto)) {
            var localWave = await Task.Run(() => speech.Wave("Unreachable fallback.",Speech.Auto,deadAddress,CancellationToken.None));
            Check(localWave.Length > 1000 && Encoding.ASCII.GetString(localWave,0,4) == "RIFF",
                "Auto speech falls back cleanly to local voice when native endpoint is unreachable");
        }
    }

    static async Task CheckBrowserContract(Speech speech)
    {
        var features = new Features { Sampling=true, Json=true, Thinking=true, Context=2048, Images=true };
        var selected = new BrowserModel("fixture","qwen3",features);
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var api = new LocalApi(new ServiceOptions { Port=FreePort() }, speech, (job,token) => {
            if (job.Turns.Last().Text == "pause") {
                job.BeforePrefill();
                if (token.WaitHandle.WaitOne(5000)) cancelled.TrySetResult(true);
                token.ThrowIfCancellationRequested();
                return;
            }
            job.Options.Validate(features);
            job.Answer = job.Turns.Last().Text;
            job.Reason = "stop";
        }) { Selected=selected })
        using (var client = Browser(api)) {
            const string path = "/v1/chat/completions";
            var user = new {role="user",content=new[]{new {type="text",text="Who asked "},new {type="text",text="about the mic?"}}};
            var body = new {model="local",messages=new object[]{new {role="system",content="One sentence."},user},
                temperature=.65,top_p=.92,repetition_penalty=1.1,enable_thinking=false,stream=false};
            var job = new ChatRequest(Json.Read(Json.Write(body)),selected);
            Check(job.Options.Temperature==.65 && job.Options.TopP==.92 && job.Options.Penalty==1.1 && job.Options.Thinking=="Off" &&
                job.Turns[0].Role=="system","browser sampling and thinking reach the worker options");
            var reply = await client.PostAsync(path,Post(body));
            Check(reply.IsSuccessStatusCode && (await reply.Content.ReadAsStringAsync()).Contains("Who asked about the mic?"),
                "Social Stream Ninja text parts and sampling");
            var health = Json.Read(await client.GetStringAsync("health"));
            var caps = Json.Get(health,"client_capabilities");
            Check(Json.Flag(caps,"text_parts") && Json.Flag(caps,"sampling") && Json.Flag(caps,"thinking_control") &&
                Json.Flag(caps,"json_schema") && !Json.Flag(caps,"vision") && Equals(Json.Get(health,"max_concurrent_generations"),1),
                "advertise browser capabilities separately from window attachments");
            async Task Reject(object request,int status,string code) {
                var response = await client.PostAsync(path,Post(request));
                var error = Json.Get(Json.Read(await response.Content.ReadAsStringAsync()),"error");
                Check((int)response.StatusCode == status && Json.Str(error,"code")==code, "API rejects " + code);
            }
            await Reject(new {messages=new[]{user},model="stale"},404,"model_not_found");
            await Reject(new {messages=new[]{user},temperature="0.7"},400,"invalid_request_error");
            await Reject(new {messages=new[]{new {role="user",content=new object[]{new {type="text",text="see"},
                new {type="image_url",image_url=new {url="ignored"}}}}}},400,"unsupported_input");
            api.Selected = new BrowserModel("greedy","x",new Features());
            await Reject(body,400,"unsupported_input");
            api.Selected = selected;
            using (var request = new HttpRequestMessage(HttpMethod.Post,path) {
                Content=Post(new {messages=new[]{new {role="user",content="pause"}},stream=true}) }) {
                request.Headers.ConnectionClose = true;
                using (var replyStream = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead)) {
                    var source = await replyStream.Content.ReadAsStreamAsync();
                    Check(source.ReadByte()==':',"SSE comments during silent prefill");
                }
            }
            Check(await Task.WhenAny(cancelled.Task,Task.Delay(3500))==cancelled.Task,"disconnect cancels a silent stream");
        }
    }

    static async Task CheckApiModel(ChatWindow chat)
    {
        var original = chat.Prompt.Text;
        chat.StartApi(new ServiceOptions { Port=FreePort() });
        try {
            chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
            Check(chat.Engine == null,"idle worker released");
            using (var client = Browser(chat.api)) {
                var messages = new[] {new {role="user",content="What is 2 + 2? Answer with one digit."}};
                var health = Json.Read(await client.GetStringAsync("health"));
                Check(Json.Flag(Json.Get(health,"capabilities"),"chat") && Json.Str(health,"arch") != null &&
                    (int)Json.Get(health,"max_context")>0,"idle model keeps discovered capabilities");
                var req = await client.PostAsync("v1/chat/completions",Post(new {messages,stream=true,max_tokens=256}));
                var events = await req.Content.ReadAsStringAsync();
                Check(req.IsSuccessStatusCode && events.Contains("[DONE]") && events.Contains("\"content\"") &&
                    chat.Engine != null && chat.Engine.Alive, "reload on browser chat and stream text " +
                    (req.IsSuccessStatusCode ? "" : events));
                var basic = await client.PostAsync("v1/chat/completions",Post(new {messages,max_tokens=256}));
                Check(basic.IsSuccessStatusCode && (await basic.Content.ReadAsStringAsync()).Contains("completion_tokens"),
                    "browser non-streaming reply and usage");
                if (chat.Engine.Caps.Sampling && chat.Engine.Caps.Json) {
                    var result = await client.PostAsync("v1/chat/completions",Post(new {
                        model="local",temperature=.25, top_p=.9, top_k=40, seed=42,enable_thinking=false,
                        messages=new[]{new {role="user",content=new[]{new {type="text",text="Answer 2+2 as JSON with integer answer."}}}},
                        response_format=new {type="json_schema",json_schema=new {name="reply",schema=Json.Read(schema)}} }));
                    var raw = await result.Content.ReadAsStringAsync();
                    Check(result.IsSuccessStatusCode && raw.Contains("\\\"answer\\\""),"browser constrained sampling " +
                        (result.IsSuccessStatusCode ? "" : raw));
                }
                string oversized = OversizedPrompt((int)Json.Get(health,"max_context"));
                var overflow = await client.PostAsync("v1/chat/completions",Post(new {
                    messages=new[]{new {role="user",content=oversized}},stream=true,max_tokens=1 }));
                Check(overflow.StatusCode==HttpStatusCode.BadRequest &&
                    (await overflow.Content.ReadAsStringAsync()).Contains("context_length_exceeded"),
                    "context errors precede SSE headers");
                if (Environment.GetEnvironmentVariable("ARCANE_TEST_BROWSER") == "1") {
                    var start = new System.Diagnostics.ProcessStartInfo("node","tests/browser.cjs") {
                        UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true
                    };
                    start.EnvironmentVariables["ARCANE_TEST_ADDRESS"] = chat.api.Address;
                    using (var browser = System.Diagnostics.Process.Start(start)) {
                        var stdout = browser.StandardOutput.ReadToEndAsync();
                        var stderr = browser.StandardError.ReadToEndAsync();
                        await Task.Run(() => browser.WaitForExit());
                        Console.Write(await stdout);
                        Console.Write(await stderr);
                        Check(browser.ExitCode==0,"browser integration");
                    }
                }
                Check(chat.Prompt.Text == original && chat.History.Count == 0,"browser chat does not touch Desktop history or draft");
            }
        } finally { chat.StopApi(); }
    }
}
