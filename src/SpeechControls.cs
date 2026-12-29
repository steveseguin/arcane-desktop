using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        async Task SetupVoice()
        {
            var missing=new[]{speech.Whisper,speech.Piper,speech.Tiny}.Where(p=>!p.Ready).ToArray();
            if (installing || missing.Length==0) return;
            string Name(SpeechPack pack)=>pack==speech.Piper ? "Piper (64 MB)" : pack==speech.Tiny ? "Whisper Tiny English (78 MB)" : "Whisper Small (486 MB)";
            var prompt="Install the missing voice packs for your Windows account?\n\n"+
                string.Join("\n",missing.Select(Name))+
                "\n\nSetup downloads models and Python dependencies from Hugging Face and PyPI. Keep Desktop open until it finishes.";
            if (System.Windows.MessageBox.Show(Window,prompt,"Set up voice",System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question)!=System.Windows.MessageBoxResult.Yes) return;
            await InstallPacks(missing,Name);
        }

        async Task InstallPack(SpeechPack pack,string name,string size)
        {
            if (installing) return;
            if (System.Windows.MessageBox.Show(Window,
                "Install " + name + " for this account? The model is about " + size +
                (pack==speech.Kokoro ? " from the kokoro-onnx GitHub release, plus a separate Python environment from PyPI. Requires 64-bit Python 3.11–3.14 with the py launcher. Choose Heart, Michael, Emma or George from the voice list after installation." :
                pack.Cohere ? " from Hugging Face (sakurasui quantized ONNX conversion), plus a Python environment from PyPI. Requires 64-bit Python 3.11+ with the py launcher." :
                pack.Streaming ? " from the sherpa-onnx GitHub release, plus a Python environment from PyPI. Requires 64-bit Python 3.11+ with the py launcher." :
                pack==speech.Tiny ? " from Hugging Face. Uses your Whisper installation when faster English voice chat is selected. It may miss more words." :
                " plus a separate Python environment. Setup uses the Python launcher (py -3), PyPI and Hugging Face.")+" Keep Desktop open during setup.",
                "Optional speech pack",System.Windows.MessageBoxButton.YesNo,System.Windows.MessageBoxImage.Question)
                != System.Windows.MessageBoxResult.Yes) return;
            await InstallPacks(new[]{pack},p=>name);
        }

        async Task InstallPacks(SpeechPack[] packs,Func<SpeechPack,string> name)
        {
            installing = true;
            PopulateVoices((string)Get<ComboBox>("Voice").SelectedItem);
            try {
                foreach (var pack in packs) {
                    Feedback("Installing "+name(pack)+"…");
                    await pack.Install();
                }
                Feedback(packs.Length==1 && (packs[0]==speech.PiperJoe || packs[0]==speech.Kokoro)
                    ? "Installed. Choose a voice above, preview it, then save settings." : "Voice setup complete.");
            }
            catch (System.ComponentModel.Win32Exception) { Feedback("Install 64-bit Python 3.11+ with the Windows py launcher first."); }
            catch (Exception ex) { Feedback(ex.Message); }
            finally {
                installing = false;
                PopulateVoices((string)Get<ComboBox>("Voice").SelectedItem);
                RefreshServices();
            }
        }

        async Task LocalTranscript()
        {
            if (Busy) return;
            var picker = new OpenFileDialog { Title="Transcribe a local recording",
                Filter="Recordings|*.wav;*.mp3;*.ogg;*.flac;*.m4a;*.webm;*.aac" };
            if (picker.ShowDialog(Window) != true || Busy) return;
            cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            Refresh("Transcribing…");
            try {
                if (new FileInfo(picker.FileName).Length > 16*1024*1024) throw new IOException("Select a recording up to 16 MiB.");
                var token = cancel.Token;
                var model=services.CohereModel;
                var language=services.CohereLanguage;
                var text = await Task.Run(() => speech.Transcribe(File.ReadAllBytes(picker.FileName),token,model,language),token);
                if (string.IsNullOrWhiteSpace(text)) throw new IOException("No speech detected.");
                Draft(Prompt.Text + (Prompt.Text.Length > 0 ? "\n" : "") + text);
                Notice("Transcript added to your draft. Review it before sending.",true);
            } catch (Exception ex) { Notice(cancel.IsCancellationRequested ? "Transcription cancelled." : ex.Message); }
            finally { EndOperation(); }
        }

        internal static bool AutoRead(Turn reply,Generation options) =>
            !reply.Raw && !reply.Spoken && !options.Structured && !reply.Building && reply.Creation==null &&
            reply.Notice==null && reply.Calls.Count==0 && !string.IsNullOrWhiteSpace(reply.Text) &&
            reply.Text.Length<=8192 && !reply.Text.Contains("```");

        void SpeakNow(string text,string voice,string endpoint,CancellationToken token,DuplexAudio duplex=null)
        {
            if (!Microphone.HasOutput) throw new IOException("Connect speakers or headphones, or use Save WAV.");
            using (var player = new Speaker(token,duplex)) {
                speech.Speak(text,voice,endpoint,player.Write,token);
                player.Finish();
            }
        }

        async Task PlaySpeech(string text, Button button,string voice,string endpoint)
        {
            if (playback != null) {
                playback.Cancel();
                if (speaking == button) return;
            }
            var current = playback = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            speaking = button;
            var label = button.Content;
            button.Content = "Stop audio";
            try {
                await Task.Run(() => SpeakNow(text,voice,endpoint,current.Token));
            } catch (Exception ex) {
                if (!current.IsCancellationRequested) {
                    if (PanelOpen("ServicesPanel")) Feedback(ex.Message); else Notice(ex.Message);
                }
            } finally {
                button.Content = label;
                if (playback == current) { playback = null; speaking = null; }
                current.Dispose();
            }
        }

        async Task SaveSpeech(string text)
        {
            var picker = new SaveFileDialog { Title="Save answer as audio", FileName="Arcane.wav", Filter="WAV audio|*.wav" };
            if (picker.ShowDialog(Window) != true) return;
            var opt = services;
            using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3))) {
                try {
                    var data = await Task.Run(() => speech.Wave(text,opt.Voice,opt.Native,limit.Token));
                    File.WriteAllBytes(picker.FileName,data);
                    Notice("WAV saved.",true);
                } catch (Exception ex) { Notice(ex.Message); }
            }
        }

        internal static string LatestRelease(string json, Version installed)
        {
            string latest = null;
            Version best = new Version(installed.Major,installed.Minor,installed.Build);
            int preview = 1;
            foreach (var release in Json.Read(json) as object[] ?? new object[0]) {
                var tag = Json.Str(release,"tag_name") ?? "";
                var match = Regex.Match(tag,@"^v(\d+\.\d+\.\d+)(?:-preview\.(\d+))?$");
                if (!match.Success || Json.Flag(release,"draft") || !Version.TryParse(match.Groups[1].Value,out var version)) continue;
                int number = int.MaxValue;
                if (match.Groups[2].Success && !int.TryParse(match.Groups[2].Value,out number)) continue;
                if (version > best || (version == best && number > preview)) {
                    latest = tag;
                    best = version;
                    preview = number;
                }
            }
            return latest;
        }

        async Task CheckUpdates(bool manual)
        {
            if (!Button("CheckNow").IsEnabled) return;
            Button("CheckNow").IsEnabled = false;
            if (manual) Feedback("Checking GitHub…");
            try {
                using (var client = new HttpClient { Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=2*1024*1024 }) {
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("ArcaneDesktop/" + Version.ToString(3));
                    string data = await client.GetStringAsync("https://api.github.com/repos/steveseguin/arcane-desktop/releases?per_page=20");
                    string tag = LatestRelease(data,Version);
                    string info = tag == null ? "Desktop " + Version.ToString(3) + " is up to date." : "Desktop " + tag + " is available on GitHub.";
                    if (manual) Feedback(info);
                    else if (tag != null && !closing) {
                        Notice(info + " Open Local services → Desktop to view releases.",true);
                        trayIcon?.ShowBalloonTip(7000,"Arcane Desktop",info, System.Windows.Forms.ToolTipIcon.Info);
                    }
                }
            } catch (Exception) { if (manual) Feedback("Could not check GitHub. Try View releases."); }
            finally { Button("CheckNow").IsEnabled = true; }
        }
    }
}
