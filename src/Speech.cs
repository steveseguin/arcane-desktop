using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class Speech : IDisposable
    {
        internal const string Auto = "Automatic", Neural = "Piper \u00B7 LJ Speech", Native = "Arcane server";
        internal const string Joe = "Piper \u00B7 Joe";
        internal readonly SpeechPack PiperJoe = new SpeechPack("piper-joe"), Kokoro = new SpeechPack("kokoro");
        internal static readonly Dictionary<string,string> KokoroVoices = new Dictionary<string,string> {
            { "Kokoro \u00B7 Heart (US)", "af_heart" }, { "Kokoro \u00B7 Michael (US)", "am_michael" },
            { "Kokoro \u00B7 Emma (UK)", "bf_emma" }, { "Kokoro \u00B7 George (UK)", "bm_george" }
        };
        internal readonly SpeechPack Piper = new SpeechPack("piper"), Whisper = new SpeechPack("whisper"), Tiny=new SpeechPack("tiny");
        internal readonly SpeechPack Base = new SpeechPack("whisper-base"), BaseEn = new SpeechPack("whisper-base.en");
        internal readonly SpeechPack TinyAsr = new SpeechPack("tinyasr");
        internal const string Transcribe2="cohere-transcribe-2.0", TranscribeNano="cohere-transcribe-2.0-nano";
        internal readonly Dictionary<string,SpeechPack> Cohere = new Dictionary<string,SpeechPack> {
            {Transcribe2,new SpeechPack(Transcribe2)}, {TranscribeNano,new SpeechPack(TranscribeNano)}
        };
        internal static readonly Dictionary<string,string> Languages = new Dictionary<string,string> {
            {"en","English"},{"ar","Arabic"},{"zh","Chinese"},{"nl","Dutch"},{"fr","French"},{"de","German"},
            {"el","Greek"},{"it","Italian"},{"ja","Japanese"},{"ko","Korean"},{"pl","Polish"},{"pt","Portuguese"},
            {"es","Spanish"},{"vi","Vietnamese"}
        };
        internal static string Language(string language)
        {
            var code=string.IsNullOrWhiteSpace(language) ? "en" : language.Trim().ToLowerInvariant();
            if (!Languages.ContainsKey(code)) throw new ServiceError(400,"Choose a supported two-letter language code for Cohere Transcribe 2.");
            return code;
        }
        internal SpeechPack RecordingPack(string model)
        {
            if (string.IsNullOrEmpty(model) || model=="whisper-1" || model=="whisper" || model=="whisper-small") return Whisper;
            if (Cohere.TryGetValue(model,out var pack)) return pack;
            throw new ServiceError(400,"Choose whisper-1, "+Transcribe2+" or "+TranscribeNano+".");
        }
        internal string[] TranscriptionModels => Cohere.Where(p=>p.Value.Ready).Select(p=>p.Key)
            .Concat(Whisper.Ready ? new[]{"whisper-1"} : Array.Empty<string>()).ToArray();
        internal readonly Dictionary<string,SpeechPack> Streaming = new Dictionary<string,SpeechPack> {
            {"xasr",new SpeechPack("xasr")},
            {"nemotron",new SpeechPack("nemotron")},
            {"nemotron35",new SpeechPack("nemotron35")}
        };
        // Auto-prefer staged multilingual whisper-base over whisper-base.en / whisper-tiny-en,
        // while always honoring an explicit user/CLI override verbatim.
        internal static string PreferredWhisperModel(string weightsDir, string explicitOverride = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitOverride)) return explicitOverride.Trim();
            if (string.IsNullOrWhiteSpace(weightsDir) || !Directory.Exists(weightsDir)) return null;
            bool HasWeights(string dir) =>
                Directory.Exists(dir) && File.Exists(Path.Combine(dir,"config.json")) &&
                (File.Exists(Path.Combine(dir,"model.safetensors")) || File.Exists(Path.Combine(dir,"model.bin")));
            foreach (var candidate in new[] { "whisper-base", "whisper-base.en", "whisper-base-en", "whisper-tiny-en", "whisper-tiny.en" }) {
                if (HasWeights(Path.Combine(weightsDir,candidate))) return candidate;
            }
            return null;
        }

        internal SpeechPack Recognizer(bool english,bool tinyAsr=false,string streaming=null,string explicitWhisper=null)
        {
            if (streaming!=null && Streaming.TryGetValue(streaming,out var pack)) return pack;
            if (tinyAsr) return TinyAsr;
            if (!string.IsNullOrWhiteSpace(explicitWhisper)) {
                string key = explicitWhisper.Trim().ToLowerInvariant();
                if (key=="whisper-base") return Base;
                if (key=="whisper-base.en" || key=="whisper-base-en") return BaseEn;
                if (key=="tiny" || key=="whisper-tiny-en" || key=="whisper-tiny.en") return Tiny;
                if (key=="whisper" || key=="whisper-small" || key=="whisper-1") return Whisper;
            }
            if (Base.Ready) return Base;
            if (BaseEn.Ready && english) return BaseEn;
            return english && Tiny.Ready ? Tiny : Whisper;
        }
        internal const int Rate = 22050;
        readonly Lazy<string[]> windows = new Lazy<string[]>(() => {
            try {
                using (var synth = new SpeechSynthesizer())
                    return synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).ToArray();
            } catch (Exception) { return new string[0]; }
        });
        readonly HttpClient client = new HttpClient(new HttpClientHandler {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false
        }) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 1024 * 1024 };
        readonly object healthGate = new object();
        string healthEndpoint;
        object healthData;
        DateTime healthUntil;

        internal IEnumerable<string> Voices(string endpoint)
        {
            yield return Auto;
            if (!string.IsNullOrEmpty(endpoint)) yield return Native;
            if (Piper.Ready) yield return Neural;
            foreach (var name in windows.Value) yield return name;
            if (PiperJoe.Ready) yield return Joe;
            if (Kokoro.Ready) foreach (var name in KokoroVoices.Keys) yield return name;
        }

        // Optional voices never change the Automatic route.
        internal SpeechPack VoicePack(string voice)
        {
            if (voice==Neural || (voice==Auto && Piper.Ready)) return Piper;
            if (voice==Joe) return PiperJoe;
            return voice!=null && KokoroVoices.ContainsKey(voice) ? Kokoro : null;
        }

        internal static bool OffersPcm(object data)
        {
            if (Json.Flag(data,"desktop_gateway") || Json.Str(data,"status") == "error") return false;
            var tts = Json.Get(data,"tts");
            // v2 universal servers nest helper metadata. A lazy helper may
            // have no formats until the first request. Command helpers are WAV only.
            if (tts is IDictionary<string,object>) {
                if (!Json.Flag(tts,"enabled")) return false;
            } else {
                if (!Json.Flag(data,"tts") && !Json.Flag(Json.Get(data,"capabilities"),"tts") &&
                    !Json.Flag(Json.Get(data,"client_capabilities"),"tts") &&
                    !(Json.Get(data,"backend") is string && Json.Flag(data,"streaming"))) return false;
                tts = data;
            }
            return !Equals(Json.Get(tts,"streaming"),false) &&
                (!(Json.Get(tts,"formats") is object[] formats) || formats.Contains("pcm")) &&
                (Json.Get(tts,"channels") == null || Equals(Json.Get(tts,"channels"),1)) &&
                (Json.Get(tts,"sample_format") == null || Json.Str(tts,"sample_format") == "s16le");
        }

        internal static bool OffersVoice(object healthData, string voiceId)
        {
            if (!OffersPcm(healthData)) return false;
            if (string.IsNullOrEmpty(voiceId)) return true;
            var tts = Json.Get(healthData,"tts") as IDictionary<string,object>;
            var voices = (Json.Get(healthData,"voices") ?? Json.Get(tts,"voices")) as object[];
            if (voices == null) return true;
            return voices.OfType<string>().Any(v => string.Equals(v,voiceId,StringComparison.OrdinalIgnoreCase));
        }

        internal static bool OffersStt(object data)
        {
            if (data == null || Json.Flag(data,"desktop_gateway") || Json.Str(data,"status") == "error") return false;
            if (Json.Flag(data,"stt_enabled")) return true;
            var stt = Json.Get(data,"stt");
            return stt is IDictionary<string,object> && Json.Flag(stt,"enabled");
        }

        internal static bool OffersMultilingualStt(object data)
        {
            if (!OffersStt(data)) return false;
            if (Json.Flag(data,"multilingual")) return true;
            var stt = Json.Get(data,"stt");
            return stt is IDictionary<string,object> && Json.Flag(stt,"multilingual");
        }

        void InvalidateHealth(string endpoint)
        {
            string key = (endpoint ?? "").TrimEnd('/');
            lock (healthGate) {
                if (string.Equals(healthEndpoint,key,StringComparison.OrdinalIgnoreCase)) {
                    healthEndpoint = null;
                    healthData = null;
                    healthUntil = DateTime.MinValue;
                }
            }
        }

        object ProbeHealth(string endpoint, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(endpoint)) return null;
            string key = endpoint.TrimEnd('/');
            var now = DateTime.UtcNow;
            lock (healthGate) {
                if (string.Equals(healthEndpoint,key,StringComparison.OrdinalIgnoreCase) && now < healthUntil)
                    return healthData;
            }
            object data = null;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(2000);
                try {
                    using (var response = client.GetAsync(key + "/health", limit.Token).GetAwaiter().GetResult()) {
                        if (response.IsSuccessStatusCode)
                            data = Json.Read(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                    }
                } catch (Exception) {
                    token.ThrowIfCancellationRequested();
                    data = null;
                }
            }
            lock (healthGate) {
                healthEndpoint = key;
                healthData = data;
                healthUntil = DateTime.UtcNow.AddSeconds(data != null ? 15 : 5);
            }
            return data;
        }

        bool HasNative(string endpoint, CancellationToken token) => OffersPcm(ProbeHealth(endpoint,token));

        internal bool HasNativeVoice(string endpoint, string voiceId, CancellationToken token) =>
            OffersVoice(ProbeHealth(endpoint,token),voiceId);

        internal bool HasNativeStt(string endpoint, CancellationToken token) =>
            OffersStt(ProbeHealth(endpoint,token));

        internal bool HasNativeMultilingualStt(string endpoint, CancellationToken token) =>
            OffersMultilingualStt(ProbeHealth(endpoint,token));

        // Use the native server's binary PCM stream when it advertises speech.
        // Keep rate metadata with the bytes. Never forward chat history or user settings.
        void FromServer(string endpoint, string text, Action<int,byte[]> output, CancellationToken token, string voiceId = null)
        {
            var body = new Dictionary<string,object> {
                { "model", "tts" }, { "input", text }, { "stream", true }, { "response_format", "pcm" }
            };
            if (!string.IsNullOrEmpty(voiceId)) body["voice"] = voiceId;
            var payload = Json.Write(body);
            string key = endpoint.TrimEnd('/');
            try {
                using (var request = new HttpRequestMessage(HttpMethod.Post, key + "/v1/audio/speech"))
                using (request.Content = new StringContent(payload, Encoding.UTF8, "application/json"))
                using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult()) {
                    int code = (int)response.StatusCode;
                    if (code == 501 || code == 503 || code == 404) CheckStructuredServerError(response);
                    response.EnsureSuccessStatusCode();
                    string Header(string name) => response.Headers.TryGetValues(name,out var values) ? values.FirstOrDefault() : null;
                    var hz = Header("X-Arcane-Audio-Sample-Rate");
                    if (!int.TryParse(hz ?? Header("X-Audio-Sample-Rate"),out int rate) || rate < 8000 || rate > 96000 ||
                        (hz != null && (Header("X-Arcane-Audio-Channels") != "1" || Header("X-Arcane-Audio-Sample-Format") != "s16le")) ||
                        (Header("X-Audio-Format") ?? "s16le-mono") != "s16le-mono")
                        throw new ServiceError(502,"Expected mono s16le audio and a valid sample rate from Arcane Server.","unsupported_audio_format");
                    using (var source = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (token.Register(source.Dispose)) {
                        var buffer = new byte[8192];
                        int n;
                        while ((n = source.Read(buffer,0,buffer.Length)) > 0) {
                            token.ThrowIfCancellationRequested();
                            var block = new byte[n];
                            Buffer.BlockCopy(buffer,0,block,0,n);
                            output(rate,block);
                        }
                    }
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception ex) when (token.IsCancellationRequested) {
                throw new OperationCanceledException(ex.Message, ex, token);
            } catch (Exception) {
                InvalidateHealth(endpoint);
                throw;
            }
        }

        internal string TranscribeFromServer(string endpoint, byte[] wav, CancellationToken token, string language = null)
        {
            if (string.IsNullOrWhiteSpace(endpoint)) throw new ServiceError(400,"Configure a native speech endpoint first.");
            if (wav == null || wav.Length == 0) return "";
            string key = endpoint.TrimEnd('/');
            string url = key + "/v1/audio/transcriptions";
            if (!string.IsNullOrWhiteSpace(language))
                url += "?language=" + Uri.EscapeDataString(language.Trim());
            try {
                using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                using (var content = new ByteArrayContent(wav)) {
                    content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                    request.Content = content;
                    using (var response = client.SendAsync(request, token).GetAwaiter().GetResult()) {
                        int code = (int)response.StatusCode;
                        if (code == 501 || code == 503 || code == 404) CheckStructuredServerError(response);
                        response.EnsureSuccessStatusCode();
                        var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        var parsed = Json.Read(body);
                        if (!(Json.Get(parsed,"text") is string text))
                            throw new ServiceError(502,"Expected transcription text from Arcane Server.");
                        return text.Trim();
                    }
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                throw;
            } catch (Exception ex) when (token.IsCancellationRequested) {
                throw new OperationCanceledException(ex.Message, ex, token);
            } catch (Exception) {
                InvalidateHealth(endpoint);
                throw;
            }
        }

        static void CheckStructuredServerError(HttpResponseMessage response)
        {
            try {
                int status = (int)response.StatusCode;
                var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                var parsed = Json.Read(body);
                var err = Json.Get(parsed, "error");
                string errCode = Json.Str(err, "code") ?? Json.Str(parsed, "code");
                var advice = ServerAdvice.Failure(status, errCode, response);
                if (advice != null && (advice.ErrorCode == "voice_server_required" || advice.IsModelSwap || advice.ErrorCode == "model_not_found")) {
                    throw new ServiceError(
                        advice.StatusCode != 0 ? advice.StatusCode : status,
                        advice.Message,
                        advice.ErrorCode,
                        advice.RetryAfterSeconds,
                        advice.IsTransient);
                }
            } catch (ServiceError) {
                throw;
            } catch (Exception) { }
        }

        static IEnumerable<string> Phrases(string text)
        {
            for (int start = 0; start < text.Length;) {
                int next = Math.Min(text.Length,start + 200);
                int space = -1;
                for (int i = start; i < next; i++) {
                    if (!char.IsWhiteSpace(text[i])) continue;
                    space = i;
                    if (i > start && (text[i] == '\n' || ".?!".IndexOf(text[i-1]) >= 0)) { next = i + 1; break; }
                }
                if (next < text.Length && space > start) next = space + 1;
                if (next - 1 > start && char.IsHighSurrogate(text[next - 1]) && next < text.Length) next--;
                string phrase = text.Substring(start,next - start).Trim();
                if (phrase.Length > 0) yield return phrase;
                start = next;
            }
        }

        // Deliver each block immediately. While the audio device drains it, the
        // producer can read the end marker and release the warm worker. A stop
        // must still abort unfinished synthesis and discard any queued block.
        internal static void PlayBlocks(Action<Action<byte[]>,CancellationToken> render,
            Action<byte[]> output,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var blocks=new BlockingCollection<byte[]>(1))
            using (var stop=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                var producer=Task.Run(()=>{
                    try { render(b=>blocks.Add(b,stop.Token),stop.Token); }
                    finally { blocks.CompleteAdding(); }
                });
                try {
                    foreach (var block in blocks.GetConsumingEnumerable(token)) {
                        token.ThrowIfCancellationRequested();
                        output(block);
                    }
                    token.ThrowIfCancellationRequested();
                } catch {
                    stop.Cancel();
                    try { producer.GetAwaiter().GetResult(); }
                    catch (Exception) { } // Preserve the original output or cancellation error.
                    throw;
                }
                producer.GetAwaiter().GetResult();
            }
        }

        internal void Speak(string text, string voice, string endpoint, Action<int,byte[]> output, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 8192)
                throw new ServiceError(400,"Enter 1 to 8192 characters for speech.");
            if (string.IsNullOrEmpty(voice) || voice == "default") voice = Auto;
            if (voice == Native) {
                if (string.IsNullOrEmpty(endpoint)) throw new ServiceError(400,"Configure a native speech endpoint first.");
                FromServer(endpoint,text,output,token);
                return;
            }
            if (voice == Auto && !string.IsNullOrEmpty(endpoint) && HasNative(endpoint,token)) {
                bool wrote = false;
                try {
                    FromServer(endpoint,text,(rate,block) => { wrote = true; output(rate,block); },token);
                    return;
                } catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception) when (!wrote) { } // Fall back cleanly to local voice.
            }
            if (voice != null && KokoroVoices.TryGetValue(voice, out var kokoroId) &&
                !string.IsNullOrEmpty(endpoint) && HasNativeVoice(endpoint,kokoroId,token)) {
                bool wrote = false;
                try {
                    FromServer(endpoint,text,(rate,block) => { wrote = true; output(rate,block); },token,kokoroId);
                    return;
                } catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception) when (!wrote && Kokoro.Ready) { } // Fall back cleanly to local Kokoro pack.
            }
            var pack=VoicePack(voice);
            if (pack!=null) {
                int rate=pack==Kokoro ? 24000 : Rate;
                string prefix=pack==Kokoro ? KokoroVoices[voice]+"\n" : "";
                foreach (string part in Phrases(text)) {
                    var input=Encoding.UTF8.GetBytes(prefix+part);
                    PlayBlocks((write,ct)=>pack.Run(input,write,ct), b=>output(rate,b), token);
                }
                return;
            }
            if (windows.Value.Length == 0) throw new ServiceError(503,"No Windows voice installed. Try the Piper pack.");
            if (voice != Auto && !windows.Value.Contains(voice)) throw new ServiceError(400,"Unknown voice.");
            using (var synth = new SpeechSynthesizer()) {
                if (voice != Auto) synth.SelectVoice(voice);
                var format = new SpeechAudioFormatInfo(Rate,AudioBitsPerSample.Sixteen,AudioChannel.Mono);
                foreach (string part in Phrases(text)) {
                    token.ThrowIfCancellationRequested();
                    using (var stream = new MemoryStream()) {
                        synth.SetOutputToAudioStream(stream,format);
                        synth.Speak(part);
                        synth.SetOutputToNull();
                        token.ThrowIfCancellationRequested();
                        if (stream.Length > 0) output(Rate,stream.ToArray());
                    }
                }
            }
        }

        internal byte[] Wave(string text, string voice, string endpoint, CancellationToken token)
        {
            using (var stream = new MemoryStream()) {
                stream.Position = 44;
                int rate = 0;
                Speak(text, voice, endpoint, (hz,b) => {
                    rate = hz;
                    if (stream.Position + b.Length > 64 * 1024 * 1024) throw new ServiceError(413,"Use a shorter speech input.");
                    stream.Write(b,0,b.Length);
                },token);
                return FinishWave(stream,rate);
            }
        }

        internal static byte[] FinishWave(MemoryStream stream,int rate)
        {
            if (stream.Length <= 44 || stream.Length % 2 != 0) throw new InvalidDataException("No complete speech audio.");
            stream.Position = 0;
            var w = new BinaryWriter(stream);
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write((int)stream.Length - 8);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate*2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write((int)stream.Length - 44);
            // Microphone previews are sized exactly. Reuse that buffer without
            // exposing any unused capacity from variable-length speech output.
            if (stream.TryGetBuffer(out var bytes) && bytes.Array.Length==stream.Length) return bytes.Array;
            return stream.ToArray();
        }

        internal string Transcribe(byte[] data,CancellationToken token,string model=null,string language=null)
        {
            string result = "";
            var pack=RecordingPack(model);
            pack.Run(data, b => result = Encoding.UTF8.GetString(b).Trim(),token,pack.Cohere ? Language(language) : null);
            return result;
        }

        internal string LiveWords(byte[] data,bool english,CancellationToken token,SpeechPack pack=null,string language=null)
        {
            pack=pack ?? Recognizer(english);
            var input=data;
            if (english && pack!=TinyAsr && !pack.Cohere) {
                var header=Encoding.ASCII.GetBytes("ARCANE-EN\n");
                input=new byte[data.Length+header.Length];
                header.CopyTo(input,0);
                data.CopyTo(input,header.Length);
            }
            string words="";
            pack.Run(input,b=>words=Encoding.UTF8.GetString(b).Trim(),token,language);
            return words;
        }

        public void Dispose()
        {
            foreach (var pack in Streaming.Values) pack.Dispose();
            foreach (var pack in Cohere.Values) pack.Dispose();
            Piper.Dispose(); PiperJoe.Dispose(); Kokoro.Dispose();
            Whisper.Dispose(); Tiny.Dispose(); Base.Dispose(); BaseEn.Dispose(); TinyAsr.Dispose(); client.Dispose();
        }
    }
}
