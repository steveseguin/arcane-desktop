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
        bool profile=args!=null && args.Length>=4;
        bool reply=profile || args?.Length==3;
        if (reply) { prefs.Engine=Path.GetFullPath(args[1]); prefs.Context=32768; prefs.Limit=profile ? 128 : 512; }
        if (profile && args.Length>=5) {
            if (!int.TryParse(args[4],out var limit) || !Preferences.Limits.Contains(limit))
                throw new ArgumentException("Use a Desktop reply limit from "+string.Join(", ",Preferences.Limits));
            prefs.Limit=limit;
        }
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
                var voice=args.Length==6 ? args[5] : Speech.Neural;
                if (chat.speech.VoicePack(voice)?.Ready!=true)
                    throw new InvalidOperationException("Choose an installed Piper or Kokoro voice.");
                Console.WriteLine("voice="+voice+" reply_limit="+prefs.Limit);
                await Task.Run(()=>chat.speech.Speak("Ready.",voice,"",(hz,data)=>{},none));
            }
            if (profile && chat.speech.Cohere.TryGetValue(args[3],out var recorder)) {
                if (!recorder.Ready) throw new InvalidOperationException("Install this Cohere model first.");
                Open();
                ((ComboBoxItem)chat.Window.FindName(args[3]==Speech.Transcribe2 ? "CohereFull" : "CohereNano")).IsSelected=true;
                Click("SaveServices");
                chat.ServicesPanel(false);
                await Task.Run(()=>recorder.Run(Array.Empty<byte>(),_=>{},none,"en"));
                await ProfileQuestions(chat,args);
                return;
            }
            int tested=0;
            foreach (var entry in chat.speech.Streaming) {
                var key=entry.Key;
                if (profile && key!=args[3]) continue;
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
                if (profile) {
                    await ProfileQuestions(chat,args);
                    continue;
                }
                await ReplaySpeech(chat,key,"Wait, I have a different question.","question",true,false);
                await ReplaySpeech(chat,key,"Stop.","stop",true,false,CheckIn.Quiet);
                await ReplaySpeech(chat,key,"Stop talking.","mute",true,false,CheckIn.Quiet);
                await ReplaySpeech(chat,key,"How's it going?","progress",true,false,CheckIn.Aside);
                await ReplaySpeech(chat,key,"What needs my attention?","requests",true,false,CheckIn.Aside);
                await ReplaySpeech(chat,key,"List projects.","projects",true,false,text=>CheckIn.Aside(text) && CheckIn.ListProjects(text) &&
                    CheckIn.Clean(text).EndsWith("projects",StringComparison.OrdinalIgnoreCase));
                await ReplaySpeech(chat,key,"Switch to Orchard.","switch",true,false,
                    text=>CheckIn.Switch(text) && CheckIn.Topic(text).Equals("Orchard",StringComparison.OrdinalIgnoreCase));
                await ReplaySpeech(chat,key,"Stop listening.","end",true,false,CheckIn.End);
                await ReplaySpeech(chat,key,"What time is it in Toronto?","toronto",false,false);
                await ReplaySpeech(chat,key,"Tell me a story about a little red fox.","fox",false,false);
                await ReplaySpeech(chat,key,"No, I meant next Friday morning.","friday",false,false);
                await ReplaySpeech(chat,key,"Can you explain how solar panels work?","solar",false,reply);
                // A cancelled task which never started owns no frames. Its
                // cancellation must not close a previous clean idle pipe.
                using (var stop=new CancellationTokenSource()) {
                    stop.Cancel();
                    var idle=chat.MicrophoneTranscript(false,stop.Token,_=>{});
                    try {
                        await idle.Listen(()=>{ throw new Exception("Cancelled capture started"); });
                        throw new Exception("Pre-cancelled stream returned text");
                    } catch (OperationCanceledException) { }
                    Check(pack.Loaded,key+" pre-cancelled listener leaves idle model available");
                }
                // Wait for real partial text so cancellation cannot race the
                // scheduled reader and accidentally retest the idle case.
                using (var stop=new CancellationTokenSource())
                using (var started=new ManualResetEventSlim()) {
                    var samples=SpeechSamples("Tell me a story about a little red fox.");
                    var input=chat.MicrophoneTranscript(false,stop.Token,text=>{ if (text.Length>0) started.Set(); });
                    try {
                        await input.Listen(()=>{
                            var frame=new byte[size];
                            for (int i=0;i+size<=samples.Length;i+=size) {
                                Buffer.BlockCopy(samples,i,frame,0,size);
                                input.Push(frame,true);
                            }
                            if (!started.Wait(5000)) throw new Exception("No partial transcript before cancellation");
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
            if (args!=null) Check(tested!=0,profile ? "installed live model "+args[3] : "at least one streaming model installed");
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    // Keep the same loaded models. Each turn starts a fresh chat.
    static async Task ProfileQuestions(ChatWindow chat,string[] args)
    {
        var concise=args[0]=="--voice-profile-short";
        var key=args[3];
        var voice=args.Length==6 ? args[5] : Speech.Neural;
        Console.WriteLine("short_voice_prompt="+concise);
        await ReplaySpeech(chat,key,"Can you explain how solar panels work?","solar",false,true,concise:concise,voice:voice);
        await ReplaySpeech(chat,key,"Define a variable in one sentence.","variable",false,true,concise:concise,voice:voice);
        await ReplaySpeech(chat,key,"Why do leaves turn red in the fall?","red",false,true,concise:concise,voice:voice);
    }

    static byte[] SpeechSamples(string phrase)
    {
        using (var synth=new SpeechSynthesizer())
        using (var pcm=new MemoryStream()) {
            synth.SelectVoiceByHints(VoiceGender.NotSet,VoiceAge.NotSet,0,
                System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            synth.SetOutputToAudioStream(pcm,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            synth.Speak(phrase);
            synth.SetOutputToNull();
            return pcm.ToArray();
        }
    }

    // Replay the same 40 ms PCM buffers that waveIn supplies. Exercise the real
    // worker, UI choice, decoder cache, turn detector and optional reply pipeline.
    // No microphone or physical audio output is used.
    static async Task ReplaySpeech(ChatWindow chat,string key,string phrase,string keyword,bool headset,bool reply,
        Func<string,bool> control=null,bool concise=false,string voice=Speech.Neural,Action<string,bool> scoreRoute=null)
    {
        var samples=SpeechSamples(phrase);
        var none=CancellationToken.None;
        var clock=new Stopwatch();
        long partial=-1,start=-1,end=-1,cut=-1,endpoint=-1;
        var input=chat.MicrophoneTranscript(false,none,text=>{
            if (text.Length>0 && partial<0) partial=clock.ElapsedMilliseconds;
        });
        var gate=new VoiceInput(reply);
        gate.Track(input);
        Check(input.Streaming || input.AfterPause,key+" routes live frames to the selected model");
        string final=await input.Listen(()=>{
            var buffer=new MemoryStream();
            var vad=new Microphone.Utterance(true) { WaitForInterrupt=headset };
            var frame=new byte[32*Microphone.LiveMs];
            clock.Start();
            for (int pos=0;!vad.Complete && pos<samples.Length+32000;pos+=frame.Length) {
                Array.Clear(frame,0,frame.Length);
                if (pos<samples.Length) Buffer.BlockCopy(samples,pos,frame,0,Math.Min(frame.Length,samples.Length-pos));
                int due=(pos+frame.Length)/32;
                while (clock.ElapsedMilliseconds<due) Thread.Sleep(1);
                bool trim=vad.ReadFrame(frame,false,()=>cut=clock.ElapsedMilliseconds);
                if (vad.Level>=350.0/4000) {
                    if (start<0) start=due-Microphone.LiveMs;
                    end=due;
                }
                if (input.Streaming) input.Push(frame,vad.HasSpeech);
                else vad.CaptureAudio(buffer,frame,trim,input);
            }
            input.Overlap=vad.Overlap;
            if (input.AfterPause) {
                input.FinalWave=vad.RecognitionWave(buffer);
                input.FinalWord=vad.LastWord;
            }
            buffer.Dispose();
            endpoint=clock.ElapsedMilliseconds;
            input.Latency?.Endpoint(vad.QuietMs);
            return vad.Complete && vad.HasSpeech;
        });
        long finished=clock.ElapsedMilliseconds;
        Console.WriteLine(key+" partial_ms="+(partial<0 ? -1 : partial-start)+" cut_ms="+(cut<0 ? -1 : cut-start)+
            " last_voice_to_text_ms="+(finished-end)+" flush_ms="+(finished-endpoint)+" final="+final);
        if (scoreRoute!=null) { scoreRoute(final,cut>=0); return; }
        if (control!=null) {
            Check(cut>=0 && control(final),key+" spoken "+keyword+" stays a local command");
        } else {
            Check(final.IndexOf(keyword,StringComparison.OrdinalIgnoreCase)>=0 &&
                (!headset || cut>=0) && (input.AfterPause ? partial<0 : partial>=0 && partial<end) &&
                !CheckIn.Aside(final) && !CheckIn.Quiet(final) && !CheckIn.End(final),
                key+" final words and turn isolation for "+keyword);
        }
        if (!reply) return;
        var timing=gate.TakeTiming();
        long audio=-1;
        double through=0,silence=0,largest=0;
        int phrases=0;
        ((Button)chat.Window.FindName("Talk")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((CheckBox)chat.Window.FindName("ShortVoice")).IsChecked=concise;
        chat.ListeningControls(false);
        await chat.VoiceTurn(final,none,(part,v,url,token)=>{
            phrases++;
            chat.speech.Speak(part,voice,"",(hz,bytes)=>{
                if (bytes.Length==0) return;
                timing.Audio(bytes.Length);
                var now=clock.Elapsed.TotalMilliseconds;
                if (audio<0) audio=(long)now;
                else if (now>through) {
                    silence+=now-through;
                    largest=Math.Max(largest,now-through);
                }
                // Ideal continuous playback. This sink never opens a device or
                // blocks synthesis on waveOut's physical queue.
                through=Math.Max(now,through)+500.0*bytes.Length/hz;
            },token);
        },timing:timing);
        Console.WriteLine(key+" last_voice_to_first_pcm_ms="+(audio-end)+" text_to_first_pcm_ms="+(audio-finished));
        Console.WriteLine(key+" timing_ms="+timing.Total+" "+timing.Detail?.Replace("\n"," / "));
        Console.WriteLine(key+" phrases="+phrases+" estimated_audio_gap_ms="+Math.Round(silence)+
            " largest_gap_ms="+Math.Round(largest));
        Check(timing.Total>=0 && Math.Abs(timing.Total-(audio-end))<=100,
            key+" voice panel timing agrees with paced replay within 100 ms");
        Check(audio>=finished && chat.History.Last().Text.Length>0,key+" local conversational reply produces speech audio");
        ((Button)chat.Window.FindName("EndVoice")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        chat.SelectChat(new System.Collections.Generic.List<Turn>());
    }
}
