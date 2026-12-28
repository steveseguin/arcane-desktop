using ArcaneDesktop;
using System;
using System.Diagnostics;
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
    static async Task CheckStreamingAsr(string[] args)
    {
        int size=32*Microphone.LiveMs;
        var quiet=new byte[size];
        var sound=Enumerable.Repeat((byte)8,size).ToArray();
        var vad=new Microphone.Utterance(true) {WaitForInterrupt=true};
        int interrupts=0;
        Action interrupt=()=>interrupts++;
        for (int i=0;i<500;i++) vad.ReadFrame(quiet,false,interrupt);
        for (int i=0;i<3;i++) vad.ReadFrame(sound,false,interrupt);
        Check(!vad.Complete && !vad.HasSpeech && interrupts==0,"live headset ignores silence and a 120 ms sound");
        vad.ReadFrame(quiet,false,interrupt);
        for (int i=0;i<4;i++) vad.ReadFrame(sound,false,interrupt);
        Check(vad.HasSpeech && interrupts==1,"160 ms of speech interrupts once without waiting for recognition");
        for (int i=0;i<24;i++) vad.ReadFrame(sound,true,interrupt);
        for (int i=0;i<9;i++) vad.ReadFrame(quiet,true,interrupt);
        Check(!vad.Complete && interrupts==1,"a brief mid-sentence pause keeps the turn open");
        vad.ReadFrame(quiet,true,interrupt);
        Check(vad.Complete,"live conversation commits after 400 ms of quiet");
        vad=new Microphone.Utterance(true,true);
        for (int i=0;i<4;i++) vad.Add(sound);
        for (int i=0;i<19;i++) vad.Add(quiet);
        Check(!vad.Complete,"dictation leaves time for a longer pause");
        vad.Add(quiet);
        Check(vad.Complete,"live dictation commits after 800 ms");
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        bool reply=args?.Length==3;
        if (reply) { prefs.Engine=Path.GetFullPath(args[1]); prefs.Context=32768; prefs.Limit=512; }
        var chat=new ChatWindow(prefs);
        var none=CancellationToken.None;
        void Click(string name) => ((Button)chat.Window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Open() {
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
        }
        try {
            if (reply) {
                await chat.OpenModel(Path.GetFullPath(args[2]),none);
                Check(chat.Engine?.Alive==true && chat.Engine.Caps.Context==32768,"local chat ready at 32K");
                await Task.Run(()=>chat.speech.Speak("Ready.",Speech.Neural,"",(hz,data)=>{},none));
            }
            int tested=0;
            foreach (var entry in chat.speech.Streaming) {
                var key=entry.Key;
                var pack=entry.Value;
                Open();
                var option=(ComboBoxItem)chat.Window.FindName("Live_"+key);
                option.IsSelected=true;
                Check((((Button)chat.Window.FindName("InstallLive")).Visibility==Visibility.Visible)==!pack.Ready,
                    "install prompt matches local files for "+key);
                if (!pack.Ready) {
                    chat.ServicesPanel(false);
                    continue;
                }
                Click("SaveServices");
                chat.ServicesPanel(false);
                var saved=ServiceOptions.Read(prefs.ServicePath);
                Open();
                Check(option.IsSelected && saved.StreamingAsr==key && !saved.EnglishVoice && !saved.TinyAsr &&
                    chat.RecognitionReady && !pack.Loaded && chat.speech.Recognizer(false,false,key)==pack,
                    key+" preference persists without opening the mic or starting inference");
                chat.ServicesPanel(false);
                if (args==null) continue;
                tested++;
                var load=Stopwatch.StartNew();
                await Task.Run(()=>pack.Run(Array.Empty<byte>(),_=>{},none));
                Console.WriteLine(key+" load_ms="+load.ElapsedMilliseconds);
                await ReplaySpeech(chat,key,"Wait, I have a different question.","question",true,false);
                await ReplaySpeech(chat,key,"Stop.","stop",true,false);
                await ReplaySpeech(chat,key,"What time is it in Toronto?","toronto",false,false);
                await ReplaySpeech(chat,key,"Tell me a story about a little red fox.","fox",false,false);
                await ReplaySpeech(chat,key,"No, I meant next Friday morning.","friday",false,false);
                await ReplaySpeech(chat,key,"Can you explain how solar panels work?","solar",false,reply);
                using (var stop=new CancellationTokenSource()) {
                    var input=chat.MicrophoneTranscript(false,stop.Token,_=>{});
                    try {
                        await input.Listen(()=>{
                            input.Push(sound,true);
                            stop.Cancel();
                            return true;
                        });
                        throw new Exception("Cancelled stream returned text");
                    } catch (OperationCanceledException) { }
                }
                Check(!pack.Loaded,key+" drops the pipe on cancellation");
                await Task.Run(()=>pack.Run(Array.Empty<byte>(),_=>{},none));
                pack.Expire(DateTime.UtcNow.AddMinutes(1));
                Check(!pack.Loaded,key+" restarts and expires");
            }
            if (args!=null) Check(tested!=0,"at least one streaming model installed");
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    // Replay the same 40 ms PCM buffers that waveIn supplies. Exercise the real
    // worker, UI choice, decoder cache, turn detector and optional reply pipeline.
    // No microphone or physical audio output is used.
    static async Task ReplaySpeech(ChatWindow chat,string key,string phrase,string keyword,bool headset,bool reply)
    {
        byte[] samples;
        using (var synth=new SpeechSynthesizer())
        using (var pcm=new MemoryStream()) {
            synth.SelectVoiceByHints(VoiceGender.NotSet,VoiceAge.NotSet,0,
                System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            synth.SetOutputToAudioStream(pcm,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            synth.Speak(phrase);
            synth.SetOutputToNull();
            samples=pcm.ToArray();
        }
        var none=CancellationToken.None;
        var clock=new Stopwatch();
        long partial=-1,start=-1,end=-1,cut=-1,endpoint=-1;
        var input=chat.MicrophoneTranscript(false,none,text=>{
            if (text.Length>0 && partial<0) partial=clock.ElapsedMilliseconds;
        });
        Check(input.Streaming,key+" routes live frames to the selected model");
        string final=await input.Listen(()=>{
            var vad=new Microphone.Utterance(true) { WaitForInterrupt=headset };
            var frame=new byte[32*Microphone.LiveMs];
            clock.Start();
            for (int pos=0;!vad.Complete && pos<samples.Length+32000;pos+=frame.Length) {
                Array.Clear(frame,0,frame.Length);
                if (pos<samples.Length) Buffer.BlockCopy(samples,pos,frame,0,Math.Min(frame.Length,samples.Length-pos));
                int due=(pos+frame.Length)/32;
                while (clock.ElapsedMilliseconds<due) Thread.Sleep(1);
                vad.ReadFrame(frame,false,()=>cut=clock.ElapsedMilliseconds);
                if (vad.Level>=350.0/4000) {
                    if (start<0) start=due-Microphone.LiveMs;
                    end=due;
                }
                input.Push(frame,vad.HasSpeech);
            }
            endpoint=clock.ElapsedMilliseconds;
            return vad.Complete && vad.HasSpeech;
        });
        long finished=clock.ElapsedMilliseconds;
        Console.WriteLine(key+" partial_ms="+(partial<0 ? -1 : partial-start)+" cut_ms="+(cut<0 ? -1 : cut-start)+
            " last_voice_to_text_ms="+(finished-end)+" flush_ms="+(finished-endpoint)+" final="+final);
        Check(final.IndexOf(keyword,StringComparison.OrdinalIgnoreCase)>=0 &&
            (!headset || cut>=0) && (keyword=="stop" || partial>=0 && partial<end) &&
            (keyword!="stop" || final.Trim(' ','.','!','?').ToLowerInvariant()=="stop"),
            key+" final words and turn isolation for "+keyword);
        if (!reply) return;
        long audio=-1;
        ((Button)chat.Window.FindName("Talk")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        chat.ListeningControls(false);
        await chat.VoiceTurn(final,none,(part,v,url,token)=>{
            chat.speech.Speak(part,Speech.Neural,"",(hz,bytes)=>{
                if (audio<0 && bytes.Length>0) audio=clock.ElapsedMilliseconds;
            },token);
        });
        Console.WriteLine(key+" last_voice_to_first_pcm_ms="+(audio-end)+" text_to_first_pcm_ms="+(audio-finished));
        Check(audio>=finished && chat.History.Last().Text.Length>0,key+" local conversational reply produces Piper audio");
        ((Button)chat.Window.FindName("EndVoice")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        chat.SelectChat(new System.Collections.Generic.List<Turn>());
    }
}
