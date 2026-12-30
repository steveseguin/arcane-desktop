using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    // No microphone or speakers. Use the exact capture buffers from the WebRTC
    // room simulation, including leading audio retained during double-talk.
    static async Task CohereEcho(string[] paths)
    {
        bool failed=false;
        int tested=0;
        using (var speech=new Speech()) {
            foreach (string key in new[]{Speech.TranscribeNano,Speech.Transcribe2}) {
                var pack=speech.Cohere[key];
                if (!pack.Ready) continue;
                tested++;
                foreach (var path in paths) {
                    var rooms=EchoRooms(path,out bool negative);
                    int ok=0,repeats=0,missed=0,wrong=0;
                    for (int j=0;j<rooms.GetLength(1);j++) {
                        string phrase=negative ? Distractors[j] : ReplayPhrases[j].Phrase;
                        for (int i=0;i<rooms.GetLength(0);i++) {
                            var room=rooms[i,j];
                            if (room.Interrupts!=1 || room.Start<0 || room.Cut<room.Start || !room.Overlap || room.CohereWave==null) {
                                missed++;
                                continue;
                            }
                            var words=await Task.Run(()=>speech.LiveWords(room.CohereWave,false,CancellationToken.None,pack,"en"));
                            string status;
                            if (words.Length==0 || LiveTranscript.RepeatAfterOverlap(words)) {
                                repeats++;
                                status="held";
                            } else if (negative ? !LocalControl(words) : ReplayPhrases[j].Accept(words)) {
                                ok++;
                                status=negative ? "chat" : "ok";
                            } else {
                                wrong++;
                                status="wrong route";
                            }
                            Console.WriteLine($"{key} render {i} {status} {phrase} -> {words}");
                        }
                    }
                    Console.WriteLine($"{key} mix={Path.GetFileName(path)} accepted={ok} repeat={repeats} missed={missed} wrong={wrong}");
                    failed|=wrong!=0 || missed!=0 || (!negative && ok==0);
                }
            }
        }
        Check(tested>0 && !failed,"Cohere replay with no missed interruptions or incorrect actions");
    }

    static async Task CheckQuietTail()
    {
        // The early request may finish after more speech. It must never send or
        // display a partial command, nor replace a response from the full clip.
        foreach (var tail in new[]{"silent","soft","resumed","action","failed","cancel"}) {
            using (var gate=new ManualResetEventSlim())
            using (var started=new ManualResetEventSlim())
            using (var cancel=new CancellationTokenSource())
            using (var audio=new MemoryStream()) {
                int calls=0,displayed=0;
                byte[] preview=null;
                var input=new LiveTranscript(pcm=>{
                    if (Interlocked.Increment(ref calls)!=1) return "complete utterance";
                    preview=pcm;
                    started.Set();
                    if (!gate.Wait(5000)) throw new TimeoutException();
                    if (tail=="failed") throw new IOException("preview failed");
                    return tail=="action" ? "Switch to Orchard." : "early utterance";
                },_=>Interlocked.Increment(ref displayed),cancel.Token) {AfterPause=true};
                var vad=new Microphone.Utterance(true);
                var frame=new byte[32*Microphone.LiveMs];
                void Feed(short value) {
                    for (int j=0;j<frame.Length;j+=2) {
                        frame[j]=(byte)value;
                        frame[j+1]=(byte)(value>>8);
                    }
                    var trim=vad.ReadFrame(frame,false,null);
                    vad.CaptureAudio(audio,frame,trim,input);
                }
                for (int i=0;i<25;i++) Feed(1600);
                for (int i=0;i<2;i++) Feed(0);
                Check(!vad.Complete && await Task.Run(()=>started.Wait(3000)),"early local decode starts inside the pause for "+tail);
                if (tail=="soft") Feed(120);
                if (tail=="resumed") Feed(1600);
                while (!vad.Complete) Feed(0);
                input.FinalWord=vad.LastWord;
                input.FinalWave=vad.RecognitionWave(audio);
                if (tail=="cancel") cancel.Cancel();
                gate.Set();
                try {
                    var result=await input.Finish(input.FinalWave);
                    Check(displayed==0 && (tail=="silent" ?
                        calls==1 && result=="early utterance" && input.FinalWave.SequenceEqual(preview) :
                        tail!="cancel" && calls==2 && result=="complete utterance"),"Cohere speculative decode "+tail);
                } catch (OperationCanceledException) when (tail=="cancel") {
                    Check(displayed==0 && calls==1,"cancelled preview does not publish or retry");
                }
            }
        }
        await CohereFeedback();
        await CohereEndpoints();
        await CoherePartialStability();
        Check(LiveTranscript.RepeatAfterOverlap("List of optimized projects.") &&
            !LiveTranscript.RepeatAfterOverlap("List projects.") &&
            !LiveTranscript.RepeatAfterOverlap("How do you organize projects?"),"hold ambiguous project lists during overlap");
        Check(!string.IsNullOrWhiteSpace(Computer.SoundDevice(true)) && !string.IsNullOrWhiteSpace(Computer.SoundDevice(false)),
            "Windows reports endpoint names or a fallback without opening an audio stream");
        Check(SpeakerCheck.Describe(true,false,true,200,800,18).Contains("before playback") &&
            SpeakerCheck.Describe(false,true,true,871,883,16).Contains("barely changed") &&
            SpeakerCheck.Describe(false,false,true,871,883,16).Contains("No clear change") &&
            SpeakerCheck.Describe(false,true,true,70,800,17).Contains("during playback") &&
            SpeakerCheck.Describe(false,false,true,70,800,17).Contains("17 dB"),
            "speaker check separates room noise, unclear routes, self-interruption and attenuation");
    }

    static async Task CohereEndpoints()
    {
        foreach (string mode in new[]{"sentence","release","fragment","control","soft","dictate","resume"}) {
            using (var audio=new MemoryStream()) {
                var vad=new Microphone.Utterance(true,mode=="dictate");
                byte[] preview=null;
                var input=new LiveTranscript(data=>{
                    preview=data;
                    return mode=="fragment" ? "I have another question about" :
                        mode=="control" ? "Please switch to Orchard." : "Can you explain the result?";
                },_=>{},CancellationToken.None) {AfterPause=true};
                void Feed(byte value) {
                    var data=Enumerable.Repeat(value,32*Microphone.LiveMs).ToArray();
                    vad.CaptureAudio(audio,data,vad.ReadFrame(data,false,null),input,feedback:true);
                }
                void Soft() {
                    var soft=new byte[32*Microphone.LiveMs];
                    for (int i=0;i<soft.Length;i+=2) soft[i]=100;
                    vad.CaptureAudio(audio,soft,vad.ReadFrame(soft,false,null),input,feedback:true);
                }
                for (int i=0;i<30;i++) Feed(8);
                if (mode=="release") Soft(); else Feed(0);
                Feed(0);
                Check(await Task.Run(()=>SpinWait.SpinUntil(()=>input.Available,3000)) && preview!=null,
                    "Cohere starts a pause decode at 80 ms for "+mode);
                for (int i=0;i<5;i++) Feed(0);
                Check(!vad.Complete,"Cohere tolerates a 280 ms hesitation for "+mode);
                if (mode=="resume") {
                    Feed(8);
                    Check(!vad.Complete && vad.QuietMs==0,"speech during the grace period keeps the turn open");
                    continue;
                }
                if (mode=="soft") Soft(); else Feed(0);
                bool early=mode=="sentence" || mode=="release";
                Check(early ? vad.Complete && vad.RecognitionWave(audio).SequenceEqual(preview) :
                    !vad.Complete,"only a complete non-control sentence can finish at 320 ms for "+mode);
                while (!vad.Complete) Feed(0);
                Check(vad.QuietMs==(early ? 320 : mode=="dictate" ? 800 : 400),
                    "Cohere endpoint preserves the required quiet period for "+mode);
            }
        }
    }

    static async Task CohereFeedback()
    {
        foreach (string mode in new[]{"speech","control","cancel","resumed","overlap"}) {
            using (var audio=new MemoryStream())
            using (var cancel=new CancellationTokenSource()) {
                int calls=0,shown=0;
                string partial=null;
                var transcript=new LiveTranscript(wave=>{
                    if (Interlocked.Increment(ref calls)>1) return "the whole sentence";
                    return mode=="control" ? "Stop listening." : "the first few words";
                },text=>{ partial=text; shown++; },cancel.Token) {AfterPause=true};
                var vad=new Microphone.Utterance(true) { WaitForInterrupt=mode=="overlap" };
                var sound=Enumerable.Repeat((byte)8,32*Microphone.LiveMs).ToArray();
                var silence=new byte[sound.Length];
                void Feed(byte[] frame) {
                    bool trim=vad.ReadFrame(frame,false,()=>{});
                    vad.CaptureAudio(audio,frame,trim,transcript,feedback:true);
                }
                if (mode=="resumed") {
                    for (int i=0;i<20;i++) Feed(sound);
                    Feed(silence);
                    Feed(silence);
                } else for (int i=0;i<32;i++) Feed(sound);
                Check(await Task.Run(()=>SpinWait.SpinUntil(()=>transcript.Available,3000)),
                    "bounded Cohere preview finishes for "+mode);
                if (mode=="cancel") cancel.Cancel();
                Feed(sound);
                Feed(sound);
                Check(mode=="speech" ? shown==1 && partial=="the first few words…" : shown==0,
                    "only current non-control speech appears once as a draft for "+mode);
                if (mode=="cancel" || mode=="overlap") {
                    Check(calls==(mode=="cancel" ? 1 : 0),"no extra decode for "+mode);
                    continue;
                }
                transcript.FinalWord=vad.LastWord;
                Check(await transcript.Finish(vad.RecognitionWave(audio))=="the whole sentence" && calls==2,
                    "a display snapshot never supplies the final for "+mode);
            }
        }
    }

    static async Task CoherePartialStability()
    {
        // 1. Deterministic local-agreement stabilizer: monotonic prefix commit,
        //    no backwards flicker on transient short hypotheses, deduplication,
        //    and sliding-window overlap merging past 6 seconds.
        var stab=new PartialStabilizer();
        Check(stab.Update("The blue train")=="The blue train" && stab.CommittedCount==0,
            "first partial emits draft immediately before agreement");
        Check(stab.Update("The blue train arrives at")=="The blue train arrives at" &&
            stab.Committed=="The blue train" && stab.CommittedCount==3,
            "second partial commits agreed prefix monotonically");
        Check(stab.Update("The blue")=="The blue train" && stab.Committed=="The blue train",
            "transient shorter hypothesis never flickers backwards past committed prefix");
        Check(stab.Update("The blue")==null,"unchanged stabilized output is deduplicated");
        Check(stab.Update("The blue train arrives at seven")=="The blue train arrives at seven" &&
            stab.Committed=="The blue train",
            "advancing partial preserves committed prefix and extends speculative tail");
        Check(stab.Update("The blue train arrives at seven on")=="The blue train arrives at seven on" &&
            stab.Committed=="The blue train arrives at seven",
            "agreed continuation advances committed prefix");
        Check(stab.Update("arrives at seven on Monday morning",sliding:true)==
            "The blue train arrives at seven on Monday morning" &&
            stab.Committed=="The blue train arrives at seven on",
            "sliding-window tail merges onto committed prefix without duplicating overlap");

        // 2. Bounded sliding window & adaptive latency pacing across long (>6s) utterances.
        using (var audio=new MemoryStream()) {
            var emitted=new System.Collections.Generic.List<string>();
            var sizes=new System.Collections.Generic.List<int>();
            int call=0;
            int maxWindowBytes=44+16000*2*3/10+6000*16000*2/1000;
            var vad=new Microphone.Utterance(true);
            var sound=Enumerable.Repeat((byte)8,32*Microphone.LiveMs).ToArray();
            var silence=new byte[sound.Length];
            int frameIndex=0;
            var transcript=new LiveTranscript(wave=>{
                sizes.Add(wave.Length);
                int n=Interlocked.Increment(ref call);
                Thread.Sleep(25);
                // Before 6s (frame <= 150) the decoder receives the full utterance;
                // past 6s it receives a bounded 6s sliding window ending at the latest audio.
                if (frameIndex>150) {
                    return frameIndex>168
                        ? "on Monday morning in Toronto every single week"
                        : "arrives at seven on Monday morning in Toronto";
                }
                if (n==1) return "The blue train";
                if (n==2) return "The blue train arrives at";
                if (n==3) return "The blue train arrives at seven";
                return "The blue train arrives at seven on Monday";
            },text=>emitted.Add(text),CancellationToken.None) {AfterPause=true};
            // Feed 7.6 seconds (190 frames) of continuous speech, waiting briefly
            // whenever a preview launches so deterministic order is preserved.
            for (int i=0;i<190;i++) {
                frameIndex=i;
                bool trim=vad.ReadFrame(sound,false,null);
                vad.CaptureAudio(audio,sound,trim,transcript,feedback:true);
                if (!transcript.Available)
                    Check(await Task.Run(()=>SpinWait.SpinUntil(()=>transcript.Available,3000)),
                        "incremental preview completes promptly at frame "+i);
            }
            for (int i=0;i<2;i++) {
                bool trim=vad.ReadFrame(silence,false,null);
                vad.CaptureAudio(audio,silence,trim,transcript,feedback:true);
            }
            Check(emitted.Count>=4 && emitted.Last().StartsWith("The blue train",StringComparison.Ordinal) &&
                emitted.Last().Contains("Toronto") && emitted.Last().Contains("week") &&
                transcript.CommittedPrefix.StartsWith("The blue train",StringComparison.Ordinal),
                "incremental Cohere partials stabilize prefix and continue past 6s ("+emitted.Count+" updates)");
            Check(sizes.All(len=>len<=maxWindowBytes+1280) && sizes.Last()<=maxWindowBytes,
                "sliding-window previews stay bounded at <=6s audio for bounded latency variance");
            int p90=transcript.PreviewP90Ms();
            Check(p90>0 && p90<500 && transcript.NextPreviewFrames(Microphone.LiveMs)>=16,
                "preview latency tracker reports bounded p90 ("+p90+" ms) and adaptive cadence");
        }
    }

    static async Task CheckCohere(bool real)
    {
        await CheckQuietTail();
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs) {AutomationPipe="Arcane.Test."+Guid.NewGuid().ToString("N")};
        var speech=chat.speech;
        var language=(ComboBox)chat.Window.FindName("CohereLanguage");
        var options=(DockPanel)chat.Window.FindName("CohereOptions");
        void Open() {
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
        }
        void Save() {
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
        }
        try {
            Open();
            if (real) ((CheckBox)chat.Window.FindName("Mcp")).IsChecked=true;
            var auto=(ComboBoxItem)chat.Window.FindName("WhisperAuto");
            Check(auto.IsSelected && options.Visibility==Visibility.Collapsed && speech.RecordingPack("whisper-1")==speech.Whisper &&
                speech.RecordingPack(null)==speech.Whisper,"Cohere is opt-in for Desktop and local requests");
            Check(language.Items.Count==14 && Speech.Language(null)=="en" && Speech.Language(" FR ")=="fr","Cohere language selection");
            foreach (string name in new[]{"CohereFull","CohereNano"}) {
                var choice=(ComboBoxItem)chat.Window.FindName(name);
                choice.IsSelected=true;
                string key=(string)choice.Tag;
                var pack=speech.RecordingPack(key);
                Check(pack.Cohere && !pack.Loaded && options.Visibility==Visibility.Visible &&
                    (((Button)chat.Window.FindName("InstallLive")).Visibility==Visibility.Visible)==!pack.Ready &&
                    speech.TranscriptionModels.Contains(key)==pack.Ready,key+" installation and discovery");
                if (!pack.Ready) {
                    if (real) throw new InvalidOperationException("Install both Cohere packs before running --cohere.");
                    continue;
                }
                language.SelectedValue="es";
                Save();
                Open();
                var saved=ServiceOptions.Read(prefs.ServicePath);
                Check(choice.IsSelected && saved.CohereModel==key && (string)language.SelectedValue=="es" && saved.CohereLanguage=="es" &&
                    chat.RecognitionReady && chat.RecordingReady && saved.StreamingAsr==null && !saved.TinyAsr,key+" selection persists");
                language.SelectedValue="en";
                if (real) Snapshot(chat.Window,name+"-speech",844,580);
                Save();
                if (real) await CohereRecording(chat,key);
                Open();
            }
            auto.IsSelected=true;
            Save();
            Check(ServiceOptions.Read(prefs.ServicePath).CohereModel==null && chat.RecordingReady==speech.Whisper.Ready,
                "return to Whisper for recordings");
            using (var api=new LocalApi(new ServiceOptions {Port=FreePort()},speech,(job,ct)=>{}))
            using (var client=Browser(api)) {
                var health=Json.Read(await client.GetStringAsync("health"));
                var models=(object[])Json.Get(health,"transcription_models");
                Check(Json.Map(Json.Get(health,"cohere_languages")).Count==14,"browser can list Cohere languages");
                foreach (var key in speech.Cohere.Keys)
                    Check(models.Contains(key)==speech.Cohere[key].Ready,key+" API discovery");
                foreach (var query in new[]{"model=unknown","model="+Speech.Transcribe2+"&language=zz"}) {
                    using (var content=new ByteArrayContent(Microphone.Wave(new byte[3200],16000))) {
                        content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                        var result=await client.PostAsync("v1/audio/transcriptions?"+query,content);
                        Check(result.StatusCode==HttpStatusCode.BadRequest,"invalid transcription options rejected before loading");
                    }
                }
            }
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }

    static async Task CohereRecording(ChatWindow chat,string key)
    {
        var token=CancellationToken.None;
        var speech=chat.speech;
        var pack=speech.RecordingPack(key);
        var pcm=SpeechSamples("The blue train arrives at seven on Monday morning.");
        var wave=Microphone.Wave(pcm,16000);
        var clock=Stopwatch.StartNew();
        var input=chat.MicrophoneTranscript(false,token,_=>{},warm:true);
        bool cut=false;
        var words=await input.Listen(()=>{
            var vad=new Microphone.Utterance(true) {WaitForInterrupt=true};
            var frame=new byte[32*Microphone.LiveMs];
            using (var audio=new MemoryStream()) {
                for (int offset=-100*frame.Length;!vad.Complete && offset<pcm.Length+32000;offset+=frame.Length) {
                    Array.Clear(frame,0,frame.Length);
                    if (offset>=0 && offset<pcm.Length) Buffer.BlockCopy(pcm,offset,frame,0,Math.Min(frame.Length,pcm.Length-offset));
                    bool trim=vad.ReadFrame(frame,false,()=>cut=true);
                    vad.BufferAudio(audio,frame,trim,input.AfterPause);
                }
                input.FinalWave=vad.RecognitionWave(audio);
                input.FinalWord=vad.LastWord;
                input.Overlap=vad.Overlap;
                return vad.HasSpeech && vad.Complete;
            }
        });
        Check(input.AfterPause && !input.Streaming && cut && input.Overlap && input.FinalWave.Length<wave.Length+64000 &&
            words.ToLowerInvariant().Contains("blue train") &&
            pack.Loaded && !speech.Whisper.Loaded,key+" microphone utterance in "+clock.ElapsedMilliseconds+" ms");
        await PacedCohere(chat,key,pcm);
        using (var api=new LocalApi(new ServiceOptions {Port=FreePort()},speech,(job,ct)=>{}))
        using (var client=Browser(api))
        using (var form=new MultipartFormDataContent()) {
            form.Add(new ByteArrayContent(wave),"file","clip.wav");
            form.Add(new StringContent(key),"model");
            form.Add(new StringContent("en"),"language");
            clock.Restart();
            var result=await client.PostAsync("v1/audio/transcriptions",form);
            var transcript=await result.Content.ReadAsStringAsync();
            Check(result.IsSuccessStatusCode && transcript.ToLowerInvariant().Contains("blue train") && !speech.Whisper.Loaded,
                key+" multipart recording in "+clock.ElapsedMilliseconds+" ms");
        }
        var call=await chat.McpCall("arcane_transcribe",Json.Read(Json.Write(new {
            audio=Convert.ToBase64String(wave),model=key,language="en"
        })),token);
        Check(Json.Write(call).ToLowerInvariant().Contains("blue train") && !speech.Whisper.Loaded,key+" MCP recording");
        await Task.Run(()=>{
            var expected=speech.Transcribe(wave,token,key);
            Check(speech.Transcribe(Microphone.Wave(new byte[32000],16000),token,key)=="",key+" silence");
            var beep=new byte[32000];
            for (int i=0;i<8000;i++) BitConverter.GetBytes((short)(2000*Math.Sin(i/5.0))).CopyTo(beep,8000+2*i);
            Check(speech.Transcribe(Microphone.Wave(beep,16000),token,key)=="",key+" no spurious words from an isolated tone");
            var longer=pcm.Concat(new byte[32*30000]).Concat(SpeechSamples("Look at the green garden.")).ToArray();
            var both=speech.Transcribe(Microphone.Wave(longer,16000),token,key).ToLowerInvariant();
            Check(both.Contains("train") && both.Contains("garden"),key+" both sides of a long gap");
            try { speech.Transcribe(new byte[128],token,key); throw new Exception("Invalid recording accepted"); }
            catch (ServiceError ex) when (ex.Status==400) {}
            Check(pack.Loaded && speech.Transcribe(wave,token,key)==expected,key+" recover from unreadable audio without a reload");
            using (var stop=new CancellationTokenSource()) {
                try { pack.Run(wave,_=>stop.Cancel(),stop.Token,"en"); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) {}
            }
            Check(!pack.Loaded && speech.Transcribe(wave,token,key)==expected,key+" restart after cancellation");
        });
        chat.ExpireIdle(DateTime.UtcNow.AddDays(2));
        Check(!pack.Loaded,key+" idle release");
    }

    // A warm hands-free turn at real capture cadence. Compare the endpoint
    // with a separate offline decode of the same full recording.
    static async Task PacedCohere(ChatWindow chat,string key,byte[] pcm)
    {
        var clock=new Stopwatch();
        long first=-1,end=0,endpoint=0;
        var input=chat.MicrophoneTranscript(false,CancellationToken.None,text=>{
            if (first<0 && text.Length>0) first=clock.ElapsedMilliseconds;
        });
        var words=await input.Listen(()=>{
            var vad=new Microphone.Utterance(true);
            var frame=new byte[32*Microphone.LiveMs];
            using (var audio=new MemoryStream()) {
                clock.Start();
                for (int pos=0;!vad.Complete && pos<pcm.Length+32000;pos+=frame.Length) {
                    Array.Clear(frame,0,frame.Length);
                    if (pos<pcm.Length) Buffer.BlockCopy(pcm,pos,frame,0,Math.Min(frame.Length,pcm.Length-pos));
                    int due=(pos+frame.Length)/32;
                    while (clock.ElapsedMilliseconds<due) Thread.Sleep(1);
                    bool trim=vad.ReadFrame(frame,false,null);
                    if (vad.QuietMs==0) end=due;
                    vad.CaptureAudio(audio,frame,trim,input,feedback:true);
                }
                input.FinalWord=vad.LastWord;
                input.FinalWave=vad.RecognitionWave(audio);
                endpoint=clock.ElapsedMilliseconds;
                return vad.Complete && vad.HasSpeech;
            }
        });
        long finish=clock.ElapsedMilliseconds;
        var expected=await Task.Run(()=>chat.speech.Transcribe(input.FinalWave,CancellationToken.None,key,"en"));
        Console.WriteLine($"{key} partial_ms={first} end_ms={end} endpoint_ms={endpoint} last_voice_to_text_ms={finish-end} final={words}");
        Check(words==expected && words.ToLowerInvariant().Contains("blue train") && first<endpoint,
            key+" paced microphone agrees with full audio and has no late preview");
    }
}
