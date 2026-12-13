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

    static async Task CheckServices(ChatWindow chat)
    {
        var cfg = new ServiceOptions { Port=FreePort(),Origins="https://example.org" };
        Check(cfg.Allow("https://example.org") && cfg.Allow("http://localhost:3000") && cfg.Allow("http://127.0.0.1:9000") &&
            !cfg.Allow("https://example.org.invalid") && !cfg.Allow("null"),"exact CORS origins");
        cfg.LoopbackApps = false;
        Check(!cfg.Allow("http://localhost:3000") && cfg.Allow(cfg.Address),"same origin demo stays available");
        string path = Path.GetFullPath("build/test-" + Guid.NewGuid() + ".services");
        try {
            cfg.Save(path);
            var saved = ServiceOptions.Read(path);
            Check(saved.Port == cfg.Port && !saved.LoopbackApps && saved.Origins == cfg.Origins && !saved.LaunchServer,"service preferences");
        } finally { File.Delete(path); }
        Check(ChatWindow.LatestRelease("[{\"tag_name\":\"v0.5.0-preview.1\"},{\"tag_name\":\"v1.0.0\",\"draft\":true}]",
            new Version(0,4,0)) == "v0.5.0-preview.1","Desktop preview notifications ignore drafts");
        Check(ChatWindow.LatestRelease("[{\"tag_name\":\"v0.4.0-preview.2\"},{\"tag_name\":\"v0.4.0\"}]",
            new Version(0,4,0,0)) == "v0.4.0","stable release supersedes same-version previews");
        await CheckNativeRoute(chat.speech);
        chat.StartApi(cfg);
        try {
            chat.ServicesPanel(true);
            var tabs = (TabControl)chat.Window.FindName("ServiceTabs");
            for (int i=0; i<tabs.Items.Count; ++i) {
                tabs.SelectedIndex = i;
                await Task.Delay(50);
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
                Check((await client.PostAsync("v1/chat/completions",Post(new {}))).StatusCode == HttpStatusCode.ServiceUnavailable,
                    "speech-only mode requires no GPU or chat model");
                Check((await client.PostAsync("v1/audio/speech",Post(new {input=""}))).StatusCode == HttpStatusCode.BadRequest,
                    "empty speech input rejected");
                var info = Json.Read(await client.GetStringAsync("/health"));
                var voices = (object[])Json.Get(info,"voices");
                var voice = voices.Cast<string>().FirstOrDefault(v => v != Speech.Neural && v != Speech.Auto);
                if (voice != null) {
                    var response = await client.PostAsync("v1/audio/speech",Post(new {input="This is a short test.",voice}));
                    var wav = await response.Content.ReadAsByteArrayAsync();
                    Check(response.IsSuccessStatusCode && wav.Length > 1000 && Encoding.ASCII.GetString(wav,0,4) == "RIFF" &&
                        BitConverter.ToInt32(wav,40) == wav.Length-44 && BitConverter.ToInt32(wav,24)==Speech.Rate,"Windows WAV header and samples");
                    var pcm = await client.PostAsync("v1/audio/speech",Post(new {input="First phrase. Second phrase.",voice,stream=true}));
                    Check(pcm.Headers.TransferEncodingChunked == true && pcm.Headers.GetValues("X-Audio-Sample-Rate").Single()=="22050" &&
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
                        Check(words.IsSuccessStatusCode && transcript.ToLowerInvariant().Contains("blue train"),
                            "Piper WAV to multipart Whisper transcription");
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

    static async Task CheckNativeRoute(Speech speech)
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
                    if (path == "/health") response.Close(Encoding.UTF8.GetBytes("{\"tts\":true}"),false);
                    else {
                        response.Headers["X-Audio-Sample-Rate"] = "24000";
                        response.Close(new byte[2400],false);
                    }
                }
            }
            var wave = await call;
            Check(wave.Length==2444 && BitConverter.ToInt32(wave,24)==24000,"native adapter preserves PCM rate");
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
                var req = await client.PostAsync("v1/chat/completions",Post(new {messages,stream=true,max_tokens=256}));
                var events = await req.Content.ReadAsStringAsync();
                Check(req.IsSuccessStatusCode && events.Contains("[DONE]") && events.Contains("\"content\"") &&
                    chat.Engine != null && chat.Engine.Alive, "reload on browser chat and stream text " +
                    (req.IsSuccessStatusCode ? "" : events));
                var basic = await client.PostAsync("v1/chat/completions",Post(new {messages,max_tokens=256}));
                Check(basic.IsSuccessStatusCode && (await basic.Content.ReadAsStringAsync()).Contains("completion_tokens"),
                    "browser non-streaming reply and usage");
                Check(chat.Prompt.Text == original && chat.History.Count == 0,"browser chat does not touch Desktop history or draft");
            }
        } finally { chat.StopApi(); }
    }
}
