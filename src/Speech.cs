using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;

namespace ArcaneDesktop
{
    internal sealed class Speech : IDisposable
    {
        internal const string Auto = "Automatic", Neural = "Piper · LJ Speech", Native = "Arcane server";
        internal readonly SpeechPack Piper = new SpeechPack("piper"), Whisper = new SpeechPack("whisper");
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

        internal IEnumerable<string> Voices(string endpoint)
        {
            yield return Auto;
            if (!string.IsNullOrEmpty(endpoint)) yield return Native;
            if (Piper.Ready) yield return Neural;
            foreach (var name in windows.Value) yield return name;
        }

        bool HasNative(string endpoint, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(2000);
                try {
                    using (var response = client.GetAsync(endpoint + "/health", limit.Token).GetAwaiter().GetResult()) {
                        if (!response.IsSuccessStatusCode) return false;
                        var data = Json.Read(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                        return !Json.Flag(data,"desktop_gateway") &&
                            (Json.Flag(data,"tts") || Json.Flag(Json.Get(data,"capabilities"),"tts"));
                    }
                } catch (Exception) { token.ThrowIfCancellationRequested(); return false; }
            }
        }

        // Use the native server's binary PCM stream when it advertises speech.
        // Keep rate metadata with the bytes. Never forward chat history or user settings.
        void FromServer(string endpoint, string text, Action<int,byte[]> output, CancellationToken token)
        {
            var payload = Json.Write(new { model = "tts", voice = "default", input = text, stream = true, response_format = "pcm" });
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint + "/v1/audio/speech"))
            using (request.Content = new StringContent(payload, Encoding.UTF8, "application/json"))
            using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult()) {
                response.EnsureSuccessStatusCode();
                if (!response.Headers.TryGetValues("X-Audio-Sample-Rate",out var values) ||
                    !int.TryParse(values.FirstOrDefault(),out int rate) || rate < 8000 || rate > 96000)
                    throw new InvalidDataException("Expected mono PCM16 with X-Audio-Sample-Rate.");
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
                if (char.IsHighSurrogate(text[next - 1]) && next < text.Length) next--;
                string phrase = text.Substring(start,next - start).Trim();
                if (phrase.Length > 0) yield return phrase;
                start = next;
            }
        }

        internal void Speak(string text, string voice, string endpoint, Action<int,byte[]> output, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 8192)
                throw new ServiceError(400,"Enter 1 to 8192 characters for speech.");
            if (string.IsNullOrEmpty(voice) || voice == "default") voice = Auto;
            if (voice == Native || (voice == Auto && !string.IsNullOrEmpty(endpoint) && HasNative(endpoint,token))) {
                if (string.IsNullOrEmpty(endpoint)) throw new ServiceError(400,"Configure a native speech endpoint first.");
                FromServer(endpoint,text,output,token);
                return;
            }
            if (voice == Neural || (voice == Auto && Piper.Ready)) {
                foreach (string part in Phrases(text))
                    Piper.Run(Encoding.UTF8.GetBytes(part), b => output(Rate,b), token);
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
            return stream.ToArray();
        }

        internal string Transcribe(byte[] data,CancellationToken token)
        {
            string result = "";
            Whisper.Run(data, b => result = Encoding.UTF8.GetString(b).Trim(),token);
            return result;
        }

        public void Dispose() { Piper.Dispose(); Whisper.Dispose(); client.Dispose(); }
    }
}
