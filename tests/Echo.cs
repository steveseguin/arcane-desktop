using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Smoke
{
    static void EchoCore()
    {
        if (!DuplexAudio.Available) return;
        using (var audio=new DuplexAudio()) {
            var pcm=new byte[1280];
            audio.BeginCapture();
            Check(!audio.Filter(pcm),"embedded WebRTC starts and rejects silence");
            Check(!audio.Filter(new byte[3200]),"WebRTC accepts the 100 ms legacy microphone buffer");
            var test=new SpeakerCheck();
            test.Measure(pcm,audio);
            Check(test.Result().Contains("very little"),"the speaker test does not claim success with a muted mic");
            try {
                audio.Filter(new byte[322]);
                throw new Exception("Processed an incomplete PCM frame");
            } catch (InvalidDataException) { }
        }
        CheckOnsetRecovery();
        CheckBargeInAcoustics();
    }

    // Deterministic synthetic acoustic replay covering:
    // 1. Speaker playback echo alone (linear, nonlinear soft-clipped, pre-convergence + noise) -> zero false triggers.
    // 2. Short interruption words ("stop", "wait", "hold on", "cancel", "actually...") overlapping playback + noise
    //    -> reliable single interruption with preserved onset audio.
    static void CheckBargeInAcoustics()
    {
        var far=SpeechSamples("An update on your project. I have finished reviewing the documents and I am starting the next task.");
        // Nonlinear speaker distortion (soft clipping) + multi-path echo + room noise without user speech.
        var clipped=new byte[far.Length];
        for (int i=0;i<far.Length;i+=2) {
            double s=BitConverter.ToInt16(far,i)/32768.0;
            short v=(short)Math.Max(-32768,Math.Min(32767,Math.Round(Math.Tanh(s*2.2)*26000)));
            clipped[i]=(byte)v;
            clipped[i+1]=(byte)(v>>8);
        }
        foreach (int delay in new[]{15,65,140,220}) {
            var cleanEcho=new Room(far,null,delay,22050,0.65,180);
            Check(cleanEcho.Interrupts==0 && !cleanEcho.Speech && cleanEcho.Cut<0,
                "echo-only playback never false-triggers at delay="+delay);
            var nonlinearEcho=new Room(clipped,null,delay,24000,0.58,260);
            Check(nonlinearEcho.Interrupts==0 && !nonlinearEcho.Speech && nonlinearEcho.Cut<0,
                "nonlinear distorted playback + room noise never false-triggers at delay="+delay);
        }
        // Short barge-in words overlapping playback + elevated background noise.
        var phrases=new[]{
            ("stop","Stop."),
            ("wait","Wait."),
            ("hold on","Hold on."),
            ("cancel","Cancel."),
            ("actually","Actually, let's check the other branch.")
        };
        foreach (var item in phrases) {
            var near=SpeechSamples(item.Item2);
            var room=new Room(far,near,70,22050,0.50,240,onset:1800);
            Check(room.Interrupts==1 && room.Overlap && room.Start>=0 && room.Cut>=room.Start && room.Cut-room.Start<=400,
                "short barge-in \""+item.Item1+"\" interrupts playback + noise cleanly ("+(room.Cut-room.Start)+" ms)");
            Check(room.Onset!=null && room.Onset.Length>=320*32,
                "short barge-in \""+item.Item1+"\" preserves recovered onset audio");
            long onsetPower=0;
            for (int i=0;i<room.Onset.Length;i+=2) {
                int sample=BitConverter.ToInt16(room.Onset,i);
                onsetPower+=(long)sample*sample;
            }
            Check(onsetPower>=200L*200*(room.Onset.Length/2),
                "preserved onset for \""+item.Item1+"\" retains audible near-end speech energy");
        }
        // Standalone short barge-in commands vs full requests.
        Check(CheckIn.Quiet("Stop.") && CheckIn.Quiet("Wait.") && CheckIn.Quiet("Hold on.") &&
            CheckIn.Quiet("Cancel.") && CheckIn.Quiet("Cancel, please.") &&
            !CheckIn.Quiet("Cancel the build.") && !CheckIn.Quiet("Actually, let's check the other branch.") &&
            !LiveTranscript.RepeatAfterOverlap("Actually, let's check the other branch."),
            "short barge-in commands stay local while \"actually...\" replacement questions pass overlap guard");
    }

    // Use an unseen echo delay and no recognizer. A stable echo path must
    // preserve a soft onset. Unrelated or changing playback must fall back.
    static void CheckOnsetRecovery()
    {
        const int count=16000,delay=1347;
        var random=new Random(816);
        var far=new short[count];
        for (int i=0;i<count;i++) far[i]=(short)random.Next(-4500,4501);
        foreach (string mode in new[]{"stable","noisy","late","changed","unrelated","alone"}) {
            bool late=mode=="late";
            bool noisy=mode=="noisy";
            short Near(int i) => i>=count-(late ? 6000 : 3200) ? (short)(1800*Math.Sin(i*.09)) : (short)0;
            using (var audio=new DuplexAudio()) {
                var data=GCHandle.Alloc(far,GCHandleType.Pinned);
                try { audio.Append(audio,data.AddrOfPinnedObject(),count*2,count,0); }
                finally { data.Free(); }
                var frame=new byte[32*Microphone.LiveMs];
                for (int offset=0;offset<count;offset+=frame.Length/2) {
                    for (int n=0;n<frame.Length/2;n++) {
                        int i=offset+n;
                        int lag=mode=="changed" && i>=count-6000 ? delay+115 : delay;
                        int echo=mode=="unrelated" ? random.Next(-2000,2001) : i>=lag ? far[i-lag]/2 : 0;
                        int bg=noisy ? random.Next(-1100,1101) : 0;
                        short v=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,echo+bg+(mode=="alone" ? 0 : Near(i))));
                        frame[2*n]=(byte)v;
                        frame[2*n+1]=(byte)(v>>8);
                    }
                    audio.Filter(frame);
                }
                var onset=audio.RecoverOnset();
                if (mode!="stable" && !late && !noisy) {
                    Check(onset==null,"no onset replacement for "+mode+" playback");
                    continue;
                }
                Check(onset!=null && onset.Length==(late ? 440 : 320)*32,"bounded onset for "+mode+" detection");
                double dot=0,signal=0,output=0;
                for (int i=count-(late ? 5600 : 2800);i<count-800;i++) {
                    int x=Near(i-224),y=BitConverter.ToInt16(onset,onset.Length-2*(count-i));
                    dot+=x*y;
                    signal+=x*x;
                    output+=y*y;
                }
                Check(dot>(noisy ? .70 : .95)*Math.Sqrt(signal*output),"recovered onset stays aligned with the near voice");
                audio.BeginCapture();
                Check(audio.RecoverOnset()==null,"a new capture cannot reuse a previous onset");
            }
        }
    }

    // Synthetic room. Submit the *queued* playback four 80 ms buffers ahead
    // just like waveOut. Only the delayed, reflected microphone mix is heard
    // by the recognizer. Do not use the physical microphone or speakers.
    sealed class Room
    {
        internal readonly List<byte[]> Frames=new List<byte[]>();
        internal byte[] CohereWave,Onset;
        internal int Cut=-1,Start=-1,Interrupts;
        internal double Attenuation;
        internal bool Speech,Overlap;
        internal long Ticks;
        internal int Blocks;

        static int Read(byte[] data,int pos) => pos<0 || 2*pos>=data.Length ? 0 : BitConverter.ToInt16(data,2*pos);
        static short Clamp(double value) => (short)Math.Max(-32768,Math.Min(32767,Math.Round(value)));

        internal Room(byte[] far,byte[] near,int delay,int rate,double scale,int noise,int onset=1800,int jitter=0,bool legacy=false,byte[] original=null)
        {
            const int begin=640*16;
            int length=(far?.Length ?? 0)/2;
            var samples=new short[original==null ? (int)((long)length*rate/16000) : original.Length/2];
            if (original!=null) {
                Buffer.BlockCopy(original,0,samples,0,original.Length);
                length=(int)((long)samples.Length*16000/rate);
                far=new byte[length*2];
                for (int i=0;i<length;i++) {
                    int pos=(int)((long)i*rate/16000);
                    far[2*i]=original[2*pos];
                    far[2*i+1]=original[2*pos+1];
                }
            } else for (int i=0;i<samples.Length;i++) {
                double f=i*16000.0/rate;
                int at=(int)f;
                samples[i]=Clamp(Read(far,at)*(1-(f-at))+Read(far,at+1)*(f-at));
            }
            var rng=new Random(1709+delay);
            var vad=new Microphone.Utterance(!legacy,false,true) {WaitForInterrupt=true};
            int submitted=0,buffer=rate*80/1000;
            int playing=length;
            int step=legacy ? 1600 : 640;
            int Echo(int n) => n>=playing ? 0 : Read(far,n);
            long before=0,after=0;
            using (var audioBuffer=new MemoryStream())
            using (var audio=new DuplexAudio()) {
                var data=GCHandle.Alloc(samples,GCHandleType.Pinned);
                try {
                    for (int n=0;n<begin+length+16000;n+=step) {
                        if (n+step>begin && Cut<0) {
                            while (submitted<samples.Length && (long)submitted*16000/rate < n+step-begin+3*1280) {
                                int count=Math.Min(buffer,samples.Length-submitted);
                                long time=Math.Max(begin,begin+(long)(submitted-3*buffer)*16000/rate);
                                // Clock phase of the output start within a capture buffer.
                                audio.Append(this,IntPtr.Add(data.AddrOfPinnedObject(),2*submitted),2*count,rate,time+jitter*16);
                                submitted+=count;
                            }
                        }
                        var mix=new byte[step*2];
                        long local=0;
                        for (int i=0;i<step;i++) {
                            int t=n+i-begin-delay*16;
                            int self=near==null ? 0 : Read(near,n+i-onset*16);
                            local+=(long)self*self;
                            double speaker=scale*(Echo(t)+0.32*Echo(t-59)-0.18*Echo(t-333)+0.08*Echo(t-956));
                            short sample=Clamp(speaker+self*.65+rng.Next(-noise,noise+1));
                            mix[2*i]=(byte)sample;
                            mix[2*i+1]=(byte)(sample>>8);
                            if (n>=begin+16000) before+=sample*sample;
                        }
                        if (Start<0 && local>=350L*350*step) Start=n/16;
                        long ticks=Stopwatch.GetTimestamp();
                        bool trim=vad.ReadFrame(mix,n>begin+length,()=>{
                            Interrupts++;
                            Cut=(n+step)/16;
                            playing=Cut*16-begin;
                            audio.Trim(this,n+step);
                        },audio);
                        Ticks+=Stopwatch.GetTimestamp()-ticks;
                        if (vad.Onset!=null) Onset=vad.Onset;
                        if (!legacy && near!=null) vad.BufferAudio(audioBuffer,mix,trim,true);
                        Blocks++;
                        if (n>=begin+16000) for (int i=0;i<step;i++) after+=(long)Read(mix,i)*Read(mix,i);
                        Frames.Add(mix);
                        Overlap|=vad.Overlap;
                        Speech|=vad.HasSpeech;
                        if (vad.Complete) break;
                    }
                    if (!legacy && near!=null && vad.HasSpeech) CohereWave=vad.RecognitionWave(audioBuffer);
                } finally { data.Free(); }
            }
            Attenuation=10*Math.Log10((before+1.0)/(after+1.0));
        }
    }

    static void NoiseAndGain(byte[] voice)
    {
        // Ignore startup while the suppressor estimates stationary noise.
        using (var audio=new DuplexAudio()) {
            var random=new Random(973);
            long raw=0,output=0;
            int positive=0;
            for (int n=0;n<100;n++) {
                byte[] pcm=new byte[1280];
                for (int i=0;i<pcm.Length;i+=2) {
                    int s=random.Next(-1000,1001);
                    pcm[i]=(byte)s;
                    pcm[i+1]=(byte)(s>>8);
                    if (n>=25) raw+=s*s;
                }
                if (audio.Filter(pcm) && n>=25) positive++;
                if (n>=25) for (int i=0;i<pcm.Length;i+=2) {
                    int s=BitConverter.ToInt16(pcm,i);
                    output+=s*s;
                }
            }
            double noise=10*Math.Log10(raw/(output+1.0));
            Console.WriteLine("noise_reduction_db="+noise.ToString("F1")+" noise_activity="+positive);
            Check(noise>10 && positive==0,"stationary background noise falls below speech threshold");
        }
        using (var audio=new DuplexAudio()) {
            long raw=0,output=0;
            for (int n=0;n+1280<=voice.Length;n+=1280) {
                var pcm=new byte[1280];
                for (int i=0;i<pcm.Length;i+=2) {
                    int s=BitConverter.ToInt16(voice,n+i)/20;
                    pcm[i]=(byte)s;
                    pcm[i+1]=(byte)(s>>8);
                    if (n>=voice.Length/2) raw+=s*s;
                }
                audio.Filter(pcm);
                if (n>=voice.Length/2) for (int i=0;i<pcm.Length;i+=2) {
                    int s=BitConverter.ToInt16(pcm,i);
                    output+=s*s;
                }
            }
            double gain=10*Math.Log10(output/(raw+1.0));
            Console.WriteLine("quiet_speech_gain_db="+gain.ToString("F1"));
            Check(gain>3 && gain<=19,"automatic gain raises quiet speech within the configured ceiling");
        }
    }

    // Piper varies its waveform on each synthesis. Report variation separately
    // from the fixed room suite. Keep all generated speech in memory.
    static async Task EchoStress()
    {
        var stop=SpeechSamples("Stop talking.");
        var question=SpeechSamples("Wait, I have a different question.");
        int falseStops=0,missed=0,late=0;
        using (var voice=new Speech()) {
            if (!voice.Piper.Ready) throw new IOException("Install Piper before running the speaker stress test.");
            for (int trial=0;trial<36;trial++) {
                using (var output=new MemoryStream()) {
                    await Task.Run(()=>voice.Speak("I have finished reviewing the documents and I am starting the next task.",
                        Speech.Neural,"",(rate,pcm)=>output.Write(pcm,0,pcm.Length),CancellationToken.None));
                    var original=output.ToArray();
                    Parallel.ForEach(new[]{10,30,70,110,160,232},delay=>{
                        Room Replay(byte[] near) => new Room(Array.Empty<byte>(),near,delay,Speech.Rate,.52,90,original:original);
                        var quiet=Replay(null);
                        if (quiet.Cut>=0 || quiet.Speech) Interlocked.Increment(ref falseStops);
                        foreach (var near in new[]{stop,question}) {
                            var r=Replay(near);
                            if (r.Interrupts!=1 || r.Start<0 || r.Cut<r.Start) Interlocked.Increment(ref missed);
                            else if (r.Cut-r.Start>400) Interlocked.Increment(ref late);
                        }
                    });
                }
            }
        }
        Console.WriteLine("Piper echo triggers "+falseStops+"/216, incorrect interruptions "+missed+"/432, over 400 ms "+late+"/432");
    }

    static async Task CheckInterruptionRouting()
    {
        var token=CancellationToken.None;
        Task<string> Replay(string final,bool overlap) {
            var t=new LiveTranscript(_=>final,_=>{},token) {Overlap=overlap,FinalWave=new byte[44],FinalWord=8};
            return t.Listen(()=>true);
        }
        foreach (string fragment in new[]{"Talking","I'm talking.","Stoff talking","OFF talking","Tough talking",
            "Stop the","Please stop the","Not that","Let's review stop talking","", "listening",
            "I use list project","Let's switch to Orchard","I switch to orchard","Heard open project Pine",
            "Noise what needs my attention?","To which to orchard","Which to Project Alpha","I switched to Orchard",
            "He switched to Orchard","They switched to Project Alpha"}) {
            var answer=new TaskCompletionSource<bool>();
            var next=Replay(fragment,true);
            bool cancelled=false;
            try { await next; throw new Exception("Clipped interruption reached chat: "+fragment); }
            catch (NoWords ex) when (ex.Overlap) { }
            if (await ReplyPlayback.Replace(next,answer.Task,token,()=>cancelled=true) || cancelled)
                throw new Exception("A clipped request cancelled a paired job");
            if (fragment.Length>0 && await Replay(fragment,false)!=fragment)
                throw new Exception("A normal turn was filtered as overlap");
        }
        Check(true,"clipped interruptions stay local, leave paired work running and can be repeated after playback");
        foreach (string clear in new[]{"Stop talking!","Stop listening.","Wait.","How’s it going?",
            "Any updates?","List projects","Switch to Orchard","What is the next step?","请帮我看看这个文件",
            "Please switch to Orchard","Please list projects","Please pause","How does the project list work?",
            "I have a different question about Orchard","Should I switch to Python instead?",
            "Can you explain which to choose?"}) {
            if (await Replay(clear,true)!=clear) throw new Exception("Dropped a clear interruption: "+clear);
        }
        Check(true,"local controls, progress checks and complete replacement questions survive overlap");
        foreach (string phrase in Distractors)
            if (LocalControl(phrase)) throw new Exception("Unexpected local control: "+phrase);
        Check(LocalControl("Pause.") && LocalControl("Stop listening.") && LocalControl("List projects."),
            "intact negations and quotations stay distinct from local controls");
        // Each value represents a 40 ms frame at constant amplitude.
        List<byte[]> Levels(params short[] values) {
            var frames=new List<byte[]>();
            foreach (short amplitude in values) {
                var pcm=new byte[32*Microphone.LiveMs];
                for (int n=0;n<pcm.Length;n+=2) {
                    pcm[n]=(byte)amplitude;
                    pcm[n+1]=(byte)(amplitude>>8);
                }
                frames.Add(pcm);
            }
            return frames;
        }
        var two=Levels(0,2400,3000,400,100,3700,6200,2800,1100,0);
        Check(LiveTranscript.AmbiguousPause("PAUSE!",two) &&
            !LiveTranscript.AmbiguousPause("Please pause.",two) && !LiveTranscript.AmbiguousPause("Stop listening",two) &&
            !LiveTranscript.AmbiguousPause("Pause",Levels(1500,1200,100,100,2300,6300,3700,700,1800,1600,500)) &&
            !LiveTranscript.AmbiguousPause("Pause",Levels(200,310,0,0,1100,1200,500)),
            "two distinct bursts can veto a clipped one-word pause without inventing commands");
    }

    // Only generated speech goes into this local fixture. Keep both original
    // PCM streams so replay exercises resampling, AEC and the detector as well
    // as recognition. Increment the format when phrases, rates or mix change.
    const int ReplayVersion=2, RenderCount=6, DistractorVersion=3, DistractorRenders=3;
    static bool Replacement(string text,string keyword) => !CheckIn.Quiet(text) && !CheckIn.End(text) &&
        !CheckIn.Aside(text) && text.IndexOf(keyword,StringComparison.OrdinalIgnoreCase)>=0;
    static readonly (string Phrase,Func<string,bool> Accept)[] ReplayPhrases={
        ("Stop talking.",CheckIn.Quiet),
        ("Stop listening.",CheckIn.End),
        ("Pause.",CheckIn.Quiet),
        ("How's it going?",s=>CheckIn.Aside(s) && CheckIn.Topic(s)=="" && !CheckIn.ListProjects(s) && !CheckIn.Needs(s)),
        ("What needs my attention?",CheckIn.Needs),
        ("List projects.",CheckIn.ListProjects),
        ("Switch to Orchard.",s=>CheckIn.Switch(s) && CheckIn.Topic(s).Equals("Orchard",StringComparison.OrdinalIgnoreCase)),
        ("Wait, I have a different question.",s=>Replacement(s,"question")),
        ("No, I meant next Friday morning.",s=>Replacement(s,"Friday")),
        ("Please stop talking.",CheckIn.Quiet),
        ("Please pause.",CheckIn.Quiet),
        ("Please list projects.",CheckIn.ListProjects),
        ("Please switch to orchard.",s=>CheckIn.Switch(s) && CheckIn.Topic(s).Equals("Orchard",StringComparison.OrdinalIgnoreCase))
    };

    // A quotation or negation can become a command if recognition loses the
    // start of the utterance. Include commands in the far-end playback too.
    static readonly string[] Distractors={
        "Do not stop listening.", "Don't pause.", "You said list projects.", "Keep talking.",
        "No, it's a pause.", "Please keep going.", "The last project.", "Which one?",
        "They said stop talking.", "Please continue."
    };
    static bool LocalControl(string text) => CheckIn.Quiet(text) || CheckIn.End(text) || CheckIn.Aside(text);

    static async Task SaveEchoFixture(string path,bool negative=false)
    {
        if (File.Exists(path)) throw new IOException("Choose a new file for the synthetic replay.");
        int renders=negative ? DistractorRenders : RenderCount;
        string reply=negative ? "The three voice commands are stop listening, list projects, and please pause. You can use them at any time." :
            "I have finished reviewing the documents and I am starting the next task.";
        using (var data=new MemoryStream())
        using (var writer=new BinaryWriter(data))
        using (var speech=new Speech()) {
            Check(speech.Piper.Ready,"Piper installed to create a synthetic replay");
            writer.Write(0x41524345);
            writer.Write(negative ? DistractorVersion : ReplayVersion);
            void Write(byte[] pcm) {
                writer.Write(pcm.Length);
                writer.Write(pcm);
            }
            if (negative) foreach (var phrase in Distractors) Write(SpeechSamples(phrase));
            else foreach (var item in ReplayPhrases) Write(SpeechSamples(item.Phrase));
            for (int i=0;i<renders;i++) {
                using (var output=new MemoryStream()) {
                    await Task.Run(()=>speech.Speak(reply,
                        Speech.Neural,"",(rate,pcm)=>{
                            if (rate!=22050) throw new InvalidDataException("Expected 22.05 kHz Piper speech.");
                            output.Write(pcm,0,pcm.Length);
                        },CancellationToken.None));
                    Write(output.ToArray());
                }
            }
            writer.Flush();
            using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) data.WriteTo(file);
        }
        Check(true,"created synthetic near speech and "+renders+" Piper renderings without using audio devices");
    }

    static Room[,] EchoRooms(string path,out bool negative)
    {
        byte[][] near,far;
        using (var stream=File.OpenRead(path))
        using (var reader=new BinaryReader(stream)) {
            if (reader.ReadInt32()!=0x41524345)
                throw new InvalidDataException("Unknown synthetic speech fixture.");
            int version=reader.ReadInt32();
            negative=version==DistractorVersion;
            if (!negative && version!=ReplayVersion) throw new InvalidDataException("Unknown synthetic speech fixture.");
            near=new byte[negative ? Distractors.Length : ReplayPhrases.Length][];
            far=new byte[negative ? DistractorRenders : RenderCount][];
            byte[] Read(int rate) {
                int bytes=reader.ReadInt32();
                if ((bytes&1)!=0 || bytes<320 || bytes>rate*2*15 || bytes>stream.Length-stream.Position)
                    throw new InvalidDataException("Bad synthetic PCM length.");
                return reader.ReadBytes(bytes);
            }
            for (int i=0;i<near.Length;i++) near[i]=Read(16000);
            for (int i=0;i<far.Length;i++) far[i]=Read(22050);
            if (stream.Position!=stream.Length) throw new InvalidDataException("Unexpected trailing samples.");
            stream.Position=0;
            using (var sha=System.Security.Cryptography.SHA256.Create())
                Console.WriteLine("Synthetic replay SHA256 "+BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""));
        }

        var rooms=new Room[far.Length,near.Length];
        for (int i=0;i<far.Length;i++) {
            Room Mix(byte[] pcm) => new Room(null,pcm,70,22050,.52,90,original:far[i]);
            var alone=Mix(null);
            Check(alone.Cut<0 && !alone.Speech,"render "+i+" alone never starts a message");
            for (int j=0;j<near.Length;j++) rooms[i,j]=Mix(near[j]);
        }
        return rooms;
    }

    static async Task ReplayEchoFixture(string path)
    {
        var rooms=EchoRooms(path,out bool negative);
        await CheckInterruptionRouting();
        int tested=0,totalWrong=0,misses=0,held=0,accepted=0;
        foreach (string key in new[]{"xasr","nemotron","nemotron35"}) {
            using (var pack=new SpeechPack(key)) {
                if (!pack.Ready) continue;
                tested++;
                for (int j=0;j<rooms.GetLength(1);j++) {
                    int correct=0,repeat=0,missed=0,wrong=0;
                    string phrase=negative ? Distractors[j] : ReplayPhrases[j].Phrase;
                    for (int i=0;i<rooms.GetLength(0);i++) {
                        var room=rooms[i,j];
                        if (room.Interrupts!=1 || room.Start<0 || room.Cut<room.Start || !room.Overlap) {
                            missed++;
                            Console.WriteLine(key+" render "+i+" missed "+phrase+" -> no valid interruption");
                            continue;
                        }
                        string text;
                        // The decoder's final flush also depends on overlap, so
                        // replay the full production path including the guard.
                        try { text=await RecognizeRoom(room,pack,true); }
                        catch (NoWords) { text=""; }
                        if (text.Length==0) {
                            repeat++;
                            Console.WriteLine(key+" render "+i+" held "+phrase+" -> "+text);
                        }
                        else if (negative ? !LocalControl(text) : ReplayPhrases[j].Accept(text)) {
                            correct++;
                            if (negative) Console.WriteLine(key+" render "+i+" chat "+phrase+" -> "+text);
                        }
                        else {
                            wrong++;
                            Console.WriteLine(key+" render "+i+" wrong route "+phrase+" -> "+text);
                        }
                    }
                    if (!negative) Console.WriteLine(key+" "+phrase+" correct="+correct+" repeat="+repeat+" missed="+missed+" wrong="+wrong);
                    held+=repeat;
                    accepted+=correct;
                    totalWrong+=wrong;
                    misses+=missed;
                }
            }
        }
        if (negative) {
            Console.WriteLine($"Distractors packs={tested} chat={accepted} repeat={held} missed={misses} false_controls={totalWrong}");
            Check(tested>0 && totalWrong==0 && misses==0,"no distractor becomes a local control and all interruptions detected");
            return;
        }
        Console.WriteLine($"Total correct={accepted} repeat={held} missed={misses} wrong={totalWrong}");
        Check(tested>0 && accepted>0 && totalWrong==0 && misses==0,"no incorrect routes or missed interruptions in the fixed mix");
    }

    static async Task<string> RecognizeRoom(Room room,SpeechPack pack,bool guard)
    {
        var mic=new LiveTranscript(pack,_=>{},CancellationToken.None) {Overlap=guard && room.Overlap};
        return await mic.Listen(()=>{
            int n=0;
            foreach (var frame in room.Frames) {
                n+=40;
                mic.Push(frame,n>=room.Cut,true,n==room.Cut ? room.Onset : null);
            }
            return room.Speech;
        });
    }

    // Unlike --echo-asr, evaluate routing after the recognizer. A repeat is
    // safe but is never counted as successful recognition.
    static async Task EchoCommands()
    {
        await CheckInterruptionRouting();
        var stop=SpeechSamples("Stop talking.");
        var question=SpeechSamples("Wait, I have a different question.");
        var mixes=new List<Room[]>();
        using (var voice=new Speech()) {
            Check(voice.Piper.Ready,"Piper installed for the mixed-command test");
            for (int i=0;i<6;i++) {
                using (var output=new MemoryStream()) {
                    await Task.Run(()=>voice.Speak("I have finished reviewing the documents and I am starting the next task.",
                        Speech.Neural,"",(rate,pcm)=>output.Write(pcm,0,pcm.Length),CancellationToken.None));
                    var piper=output.ToArray();
                    Room Mix(byte[] speech) => new Room(null,speech,70,22050,.52,90,original:piper);
                    var silent=Mix(null);
                    Check(silent.Cut<0 && !silent.Speech,"render "+i+" alone never starts a message");
                    mixes.Add(new[]{Mix(stop),Mix(question)});
                }
            }
        }
        int tested=0,failed=0;
        foreach (var key in new[]{"xasr","nemotron","nemotron35"}) {
            using (var pack=new SpeechPack(key)) {
                if (!pack.Ready) continue;
                int quiet=0,repeat=0,questions=0,wait=0;
                foreach (var mix in mixes) {
                    for (int i=0;i<2;i++) {
                        var room=mix[i];
                        if (room.Interrupts!=1 || room.Cut<room.Start || !room.Overlap)
                            throw new Exception("Missed a real interruption during playback");
                        string words;
                        try { words=await RecognizeRoom(room,pack,true); }
                        catch (NoWords ex) when (ex.Overlap) {
                            if (i==0) repeat++;
                            continue;
                        }
                        if (i==0) {
                            if (CheckIn.Quiet(words)) quiet++;
                            else { failed++; Console.WriteLine(key+" unsafe stop transcript: "+words); }
                        } else if (words.IndexOf("question",StringComparison.OrdinalIgnoreCase)>=0) {
                            questions++;
                            if (words.StartsWith("Wait",StringComparison.OrdinalIgnoreCase)) wait++;
                        }
                    }
                }
                Console.WriteLine($"{key} stop={quiet}/6 repeat={repeat}/6 questions={questions}/6 wait={wait}/6");
                if (quiet==0 || questions==0) failed++;
                tested++;
            }
        }
        Check(tested>0 && failed==0,"no overlapped stop command can become a new message in these mixes");
    }

    static async Task EchoReplay(bool recognize)
    {
        Check(DuplexAudio.Available,"echo cancellation included");
        EchoCore();
        var far=SpeechSamples("An update on your project. I have finished reviewing the documents and I am starting the next task.");
        NoiseAndGain(far);
        var stop=SpeechSamples("Stop talking.");
        var question=SpeechSamples("Wait, I have a different question.");
        using (var audio=new DuplexAudio()) {
            var check=new SpeakerCheck();
            var buffer=new byte[1280];
            for (int i=0;i+buffer.Length<question.Length;i+=buffer.Length) {
                Buffer.BlockCopy(question,i,buffer,0,buffer.Length);
                check.Measure(buffer,audio);
            }
            Check(check.Result().Contains("interrupted"),"the speaker test warns on a voice trigger");
        }
        int failed=0,runs=0,clean=0,overlap=0,max=0,blocks=0;
        long ticks=0;
        double minimum=100;
        foreach (int delay in new[]{10,27,50,80,120,173,225,280}) {
            foreach (int rate in new[]{16000,22050,24000,48000}) {
                int phase=(rate/100)%37;
                int noise=rate==24000 ? 440 : 90;
                double strength=rate==48000 ? .8 : .48;
                foreach (byte[] spoken in new[]{null,stop,question}) {
                    var r=new Room(far,spoken,delay,rate,strength,noise,1800,phase);
                    runs++;
                    ticks+=r.Ticks;
                    blocks+=r.Blocks;
                    if (spoken==null) {
                        if (r.Interrupts!=0 || r.Speech || r.Attenuation<12) {
                            Console.WriteLine("Echo only delay="+delay+" rate="+rate+" cut="+r.Cut+" speech="+r.Speech+" dB="+r.Attenuation);
                            failed++;
                        } else clean++;
                        minimum=Math.Min(minimum,r.Attenuation);
                    } else if (r.Interrupts!=1 || r.Cut<r.Start || r.Cut-r.Start>400) {
                        Console.WriteLine("Overlap delay="+delay+" rate="+rate+" stop="+(spoken==stop)+" onset="+r.Start+" cut="+r.Cut);
                        failed++;
                    } else {
                        if (r.Cut-r.Start>350) Console.WriteLine("Late delay="+delay+" rate="+rate+" stop="+(spoken==stop)+" cut_ms="+(r.Cut-r.Start));
                        max=Math.Max(max,r.Cut-r.Start);
                        overlap++;
                    }
                }
            }
        }
        Console.WriteLine("rooms="+runs+" echo_only_ok="+clean+" double_talk_ok="+overlap+" max_cut_ms="+max+
            " min_echo_reduction_db="+minimum.ToString("F1")+" mean_processing_ms_per_40ms="+(ticks*1000.0/Stopwatch.Frequency/blocks).ToString("F3"));
        int early=0,late=0,missed=0,falseTriggers=0,total=0;
        var random=new Random(456);
        for (int i=0;i<128;i++) {
            int delay=random.Next(5,315),onset=random.Next(690,4400);
            int rate=new[]{16000,22050,24000,48000}[i%4];
            double scale=.1+.85*random.NextDouble();
            int noise=random.Next(30,600);
            int jitter=random.Next(0,39);
            var quiet=new Room(far,null,delay,rate,scale,noise,onset,jitter);
            if (quiet.Speech || quiet.Cut>=0) { falseTriggers++; Console.WriteLine($"False i={i} ms={quiet.Cut} delay={delay} jitter={jitter}"); }
            var pair=new Room(far,i%3==0 ? question : stop,delay,rate,scale,noise,onset,jitter);
            total++;
            if (pair.Cut<0) { missed++; Console.WriteLine($"Miss i={i} onset={onset} delay={delay} noise={noise} scale={scale}"); }
            else if (pair.Start<0 || pair.Cut<pair.Start) early++;
            else if (pair.Cut-pair.Start>400) late++;
        }
        Console.WriteLine($"Random {total} early={early} missed={missed} late={late} falseTriggers={falseTriggers}");
        Check(early==0 && missed==0 && falseTriggers==0 && late<=total/10,"randomized echo and overlap with timing skew");
        Check(failed==0,"echo-only cannot start an ASR turn and a new voice interrupts once");
        var thinking=new Room(new byte[far.Length],question,0,22050,0,90);
        Check(thinking.Interrupts==1 && !thinking.Overlap && thinking.Cut>=thinking.Start && thinking.Cut-thinking.Start<=400,
            "speaking while the model is thinking still interrupts");
        var legacy=new Room(far,null,90,22050,.5,140,legacy:true);
        Check(!legacy.Speech && legacy.Interrupts==0,"no echo trigger on legacy 100 ms microphone path");
        if (!recognize) return;
        byte[] piper=null;
        using (var voice=new Speech())
        using (var output=new MemoryStream()) {
            if (voice.Piper.Ready) {
                await Task.Run(()=>voice.Speak("I have finished reviewing the documents and I am starting the next task.",
                    Speech.Neural,"",(rate,pcm)=>output.Write(pcm,0,pcm.Length),CancellationToken.None));
                piper=output.ToArray();
                var silent=new Room(far,null,70,22050,.52,90,original:piper);
                Check(silent.Cut<0 && !silent.Speech,"Piper alone does not interrupt or send a transcript");
            }
        }
        int tested=0;
        foreach (var key in new[]{"xasr","nemotron","nemotron35"}) {
            using (var pack=new SpeechPack(key)) {
                if (!pack.Ready) continue;
                foreach (var phrase in new[]{stop,question}) {
                    var r=new Room(far,phrase,70,22050,.52,90,original:piper);
                    Check(r.Interrupts==1 && r.Cut>=r.Start,key+" detects double-talk over the assistant");
                    string words=await RecognizeRoom(r,pack,false);
                    Console.WriteLine(key+" mixed voice: "+words);
                    Check(phrase==stop ? CheckIn.Quiet(words) : words.IndexOf("question",StringComparison.OrdinalIgnoreCase)>=0,
                        key+" recognizes the person during playback");
                }
                tested++;
            }
        }
        Check(tested>0,"one or more live models tested with double-talk audio");
    }
}
