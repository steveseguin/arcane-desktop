using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static async Task CheckTinyAsr(bool requirePack,string engine=null,string model=null)
    {
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        if (engine!=null) { prefs.Engine=Path.GetFullPath(engine); prefs.Context=32768; prefs.Limit=64; }
        File.WriteAllText(prefs.ServicePath,"{\"EnglishVoice\":true}");
        var chat=new ChatWindow(prefs);
        var speech=chat.speech;
        var pack=speech.TinyAsr;
        var none=CancellationToken.None;
        void Open() {
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
        }
        void Select(string name) {
            ((ComboBoxItem)chat.Window.FindName(name)).IsSelected=true;
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
        }
        try {
            Open();
            var option=(ComboBoxItem)chat.Window.FindName("TinyAsrChoice");
            Check(((ComboBoxItem)chat.Window.FindName("WhisperEnglish")).IsSelected &&
                !ServiceOptions.Read(prefs.ServicePath).TinyAsr && !pack.Loaded &&
                speech.Recognizer(false)==speech.Whisper && speech.Recognizer(true)==(speech.Tiny.Ready ? speech.Tiny : speech.Whisper),
                "existing English chat preference retains Whisper without loading TinyASR");
            Check(option.IsEnabled==pack.Ready &&
                (((Button)chat.Window.FindName("TinyAsrGuide")).Visibility==Visibility.Visible)==!pack.Ready,
                "TinyASR choice and setup guide follow the separate local pack");
            if (!pack.Ready) {
                if (requirePack) throw new InvalidOperationException("Install the optional TinyASR pack first.");
                return;
            }
            Select("TinyAsrChoice");
            var saved=ServiceOptions.Read(prefs.ServicePath);
            Open();
            Check(option.IsSelected && saved.TinyAsr && !saved.EnglishVoice && chat.RecognitionReady &&
                !pack.Loaded && speech.Recognizer(false,saved.TinyAsr)==pack && speech.Recognizer(true,saved.TinyAsr)==pack,
                "saved TinyASR handles both microphone modes, with lazy loading");
            if (requirePack) Snapshot(chat.Window,"tinyasr-speech",844,580);
            var decode=chat.MicrophoneDecoder(false,none,warm:true);
            var english=chat.MicrophoneDecoder(true,none);
            await Task.Run(()=>{
                var silence=Microphone.Wave(new byte[32000],16000);
                Check(decode(silence)=="" && pack.Loaded && !speech.Whisper.Loaded && !speech.Tiny.Loaded,
                    "TinyASR silence completes without starting Python");
                try { decode(Microphone.Wave(new byte[32000],22050)); throw new Exception("Accepted invalid rate"); }
                catch (EndOfStreamException) { }
                Check(!pack.Loaded && decode(silence)=="","TinyASR rejects invalid microphone format and restarts");
                using (var stop=new CancellationTokenSource()) {
                    stop.Cancel();
                    try { pack.Run(silence,_=>{},stop.Token); throw new Exception("Ignored cancellation"); }
                    catch (OperationCanceledException) { }
                }
                Check(!pack.Loaded && decode(silence)=="","cancelled TinyASR pipe is never reused");
            });
            if (requirePack) {
                chat.ServicesPanel(false);
                byte[] wave;
                using (var synth=new SpeechSynthesizer())
                using (var pcm=new MemoryStream()) {
                    synth.SelectVoiceByHints(VoiceGender.NotSet,VoiceAge.NotSet,0,
                        System.Globalization.CultureInfo.GetCultureInfo("en-US"));
                    synth.SetOutputToAudioStream(pcm,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
                    synth.Speak("What color is the sky on a clear day? Answer in one short sentence.");
                    synth.SetOutputToNull();
                    wave=Microphone.Wave(pcm.ToArray(),16000);
                }
                string preview=null;
                var transcript=new LiveTranscript(decode,text=>preview=text,none) {FinalWord=4};
                transcript.Start(wave,4);
                var words=await transcript.Finish(wave);
                Check(words==preview && words.ToLowerInvariant().Contains("sky") &&
                    words==await Task.Run(()=>english(wave)) && await Task.Run(()=>decode(Microphone.Wave(new byte[32000],16000)))=="",
                    "TinyASR preview, dictation and English chat agree, then silence clears the result");
                using (var stop=new CancellationTokenSource()) {
                    try {
                        await Task.Run(()=>pack.Run(wave,_=>stop.Cancel(),stop.Token));
                        throw new Exception("TinyASR ignored cancellation during output");
                    } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                }
                Check(!pack.Loaded && await Task.Run(()=>decode(wave))==words,"TinyASR restarts after mid-response cancellation");
                chat.InsertTranscript(words);
                Check(chat.Prompt.Text==words && chat.History.Count==0,"TinyASR dictation stays in the unsent draft");
                chat.Prompt.Clear();
                if (engine!=null) await TinyAsrVoiceTurn(chat,model,wave,words);
                Open();
            }
            chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
            Check(!pack.Loaded,"idle TinyASR worker released");
            Select("WhisperAuto");
            saved=ServiceOptions.Read(prefs.ServicePath);
            Check(!saved.TinyAsr && !saved.EnglishVoice && chat.RecognitionReady==speech.Whisper.Ready,
                "return to automatic Whisper recognition");
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    static async Task TinyAsrVoiceTurn(ChatWindow chat,string model,byte[] wave,string words)
    {
        using (var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3))) {
            var token=limit.Token;
            await chat.OpenModel(Path.GetFullPath(model),token);
            Check(chat.Engine?.Alive==true && chat.Engine.Caps.Context==32768,"local voice model ready at 32K");
            var decode=chat.MicrophoneDecoder(false,token);
            string spoken="";
            string voice=chat.speech.Voices("").First(v=>v!=Speech.Auto && v!=Speech.Neural);
            ((Button)chat.Window.FindName("Talk")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ListeningControls(false);
            var turn=chat.VoiceTurn(words,token,(answer,v,url,ct)=>{
                if (chat.speech.Wave(answer,voice,"",ct).Length<=44) throw new IOException("Empty reply audio");
                spoken+=answer;
            });
            string repeat=await Task.Run(()=>decode(wave),token);
            await turn;
            Console.WriteLine(words+" -> "+spoken);
            Check(repeat==words && chat.History.Count==2 && chat.Engine.Alive &&
                spoken.IndexOf("blue",StringComparison.OrdinalIgnoreCase)>=0,
                "TinyASR repeats the question during local generation and Windows synthesizes the reply");
            ((Button)chat.Window.FindName("EndVoice")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
