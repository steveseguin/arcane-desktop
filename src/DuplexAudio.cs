using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ArcaneDesktop
{
    // One processor per conversation, including its progress asides. Only the
    // microphone thread drives WebRTC. The output thread supplies a timed copy
    // of buffers actually accepted by waveOut, never speculative TTS output.
    internal sealed class DuplexAudio : IDisposable
    {
        internal static bool Available => typeof(DuplexAudio).Assembly.GetManifestResourceInfo("duplex.dll")!=null;
        internal const string Unavailable="Echo cancellation is unavailable. Reopen Voice and use headphones with echo cancellation off.";
        const int Rate=16000, Frame=160;
        readonly object gate=new object();
        readonly short[] reference=new short[Rate*2];
        readonly short[] render=new short[Frame],capture=new short[Frame];
        // 480 ms to fit the echo path, 80 ms to validate it independently,
        // and up to 440 ms for an interruption detected late.
        const int Train=48*Frame, Validate=8*Frame, Lead=44*Frame, History=Train+Validate+Lead;
        readonly short[] microphone=new short[History],clean=new short[Lead];
        int recorded;
        // A short 4 kHz history for raw and post-AEC residual echo checks.
        const int Lookback=1600;
        readonly short[] played=new short[Lookback+400],heard=new short[400],cleanedHeard=new short[400];
        readonly Stopwatch clock=Stopwatch.StartNew();
        long Now => clock.ElapsedTicks*Rate/Stopwatch.Frequency;
        long first,end,cursor;
        int renderFrames,lastEchoLag=-1;
        bool recentVoice;
        double ambientPower;
        internal bool Settled => renderFrames>=35;
        // True when the latest voice-positive frame had cleanly low raw and residual echo match.
        internal bool ClearVoice { get; private set; }
        // Only used on the capture thread, just after processing a frame.
        // A reply can be computing for seconds before any audio is submitted.
        internal bool RecentPlayback { get; private set; }
        object writer;
        IntPtr processor;
        readonly Native native;

        internal DuplexAudio()
        {
            try {
                native=Library.Value;
                processor=native.Create();
                if (processor==IntPtr.Zero) throw new IOException(Unavailable);
            } catch (Exception ex) { throw new IOException(Unavailable,ex); }
        }

        internal void BeginCapture()
        {
            lock (gate) {
                cursor=Now;
                recorded=0;
                recentVoice=false;
                RecentPlayback=false;
                ClearVoice=false;
                lastEchoLag=-1;
                ambientPower=0;
                Array.Clear(played,0,played.Length);
                Array.Clear(heard,0,heard.Length);
                Array.Clear(cleanedHeard,0,cleanedHeard.Length);
            }
        }
        internal void Submit(object owner,IntPtr data,int bytes,int hz)
        {
            lock (gate) {
                if (processor==IntPtr.Zero) return;
                Append(owner,data,bytes,hz,Now);
            }
        }

        // The producer can queue 320 ms ahead. Pin a contiguous run to its
        // first submission, leaving a small lead for low-latency devices.
        // Ring timestamps are samples in the microphone's 16 kHz timebase.
        internal void Append(object owner,IntPtr data,int bytes,int hz,long now)
        {
            if (data==IntPtr.Zero || hz<=0 || bytes<2) return;
            int samples=bytes/2;
            long start=Math.Max(cursor,now-4*Frame);
            if (writer!=owner || start>end+Frame) {
                if (start<end) end=start;
                if (start-end>=reference.Length) first=end=start;
                while (end<start) reference[end++%reference.Length]=0;
                writer=owner;
            }
            // Each full buffer spans 80 ms. The last one can be shorter.
            long count=((long)samples*Rate+hz/2)/hz;
            for (long i=0;i<count;i++) {
                long pos=i*hz;
                int offset=(int)(pos/Rate);
                int a=Marshal.ReadInt16(data,offset*2);
                int b=Marshal.ReadInt16(data,Math.Min(offset+1,samples-1)*2);
                reference[end++%reference.Length]=(short)(a+(b-a)*(int)(pos%Rate)/Rate);
            }
            first=Math.Max(first,end-reference.Length);
        }

        internal void Reset(object owner)
        {
            lock (gate) Trim(owner,Now);
        }

        internal void Trim(object owner,long now)
        {
            if (writer!=owner) return;
            // Drop queued future samples when the device is reset. Retain
            // played samples while the room and input device still echo.
            end=Math.Min(end,Math.Max(cursor,now));
            writer=null;
        }

        // AEC3 removes most of the render signal. Resampling on different
        // devices can leave enough of a loud phrase for the VAD to trigger.
        // Search up to 400 ms of reference for the strongest time-shifted
        // match. Return squared normalized correlation, independent of volume.
        double PlaybackMatch(short[] signal,int count,out int bestLag)
        {
            bestLag=-1;
            double mic=0,output=0;
            for (int i=0;i<count;i++) {
                mic+=signal[i]*signal[i];
                output+=played[i]*played[i];
            }
            if (mic==0) return 0;
            double best=0;
            for (int start=0;start<=Lookback;start++) {
                if (output>count*10000) {
                    double dot=0;
                    for (int i=0;i<count;i++) dot+=signal[i]*played[start+i];
                    double score=dot*dot/(mic*output);
                    if (score>best) { best=score; bestLag=start; }
                }
                if (start<Lookback) output+=(double)played[start+count]*played[start+count]-played[start]*played[start];
            }
            return best;
        }

        // Measure post-AEC residual correlation only near the detected echo lag
        // (+/-1 ms at 4 kHz). Checking the aligned lag rejects real residual echo
        // (including nonlinear distortion and pre-convergence leakage) without
        // false-rejecting near-end vowels that happen to match another lag.
        double AlignedMatch(short[] signal,int count,int centerLag)
        {
            if (centerLag<0) return 0;
            double mic=0;
            for (int i=0;i<count;i++) mic+=signal[i]*signal[i];
            if (mic==0) return 0;
            int min=Math.Max(0,centerLag-4), max=Math.Min(Lookback,centerLag+4);
            double best=0;
            for (int start=min;start<=max;start++) {
                double output=0,dot=0;
                for (int i=0;i<count;i++) {
                    double p=played[start+i];
                    output+=p*p;
                    dot+=signal[i]*p;
                }
                if (output>count*10000) best=Math.Max(best,dot*dot/(mic*output));
            }
            return best;
        }

        internal bool Filter(byte[] pcm)
        {
            if (pcm==null) throw new ArgumentNullException(nameof(pcm));
            lock (gate) {
                if (processor==IntPtr.Zero) throw new ObjectDisposedException(nameof(DuplexAudio));
                if (pcm.Length==0 || pcm.Length>3200 || pcm.Length%(2*Frame)!=0)
                    throw new InvalidDataException("Incomplete microphone frame.");
                bool track=pcm.Length==2*Rate*Microphone.LiveMs/1000;
                if (track) {
                    Array.Copy(microphone,pcm.Length/2,microphone,0,History-pcm.Length/2);
                    Buffer.BlockCopy(pcm,0,microphone,History*2-pcm.Length,pcm.Length);
                    recorded=Math.Min(History,recorded+pcm.Length/2);
                } else recorded=0;
                bool voice=Process(pcm);
                if (track) {
                    Array.Copy(clean,pcm.Length/2,clean,0,Lead-pcm.Length/2);
                    Buffer.BlockCopy(pcm,0,clean,Lead*2-pcm.Length,pcm.Length);
                }
                return voice;
            }
        }

        // Only after AEC3 has independently confirmed a barge-in. Learn the
        // strongest echo paths from earlier playback, before the first word.
        // AEC3's nonlinear suppressor can erase the entire initial consonant.
        internal byte[] RecoverOnset() => RecoverOnset(32*Frame);

        byte[] RecoverOnset(int lead)
        {
            const int search=40*Frame;
            int skip=Lead-lead,history=History-skip;
            var speaker=new short[history+search];
            var micSnapshot=new short[history];
            var cleanSnapshot=new short[lead];
            lock (gate) {
                if (processor==IntPtr.Zero || recorded<history || !RecentPlayback) return null;
                long start=cursor-speaker.Length;
                for (int i=0;i<speaker.Length;i++)
                    if (start+i>=first && start+i<end) speaker[i]=reference[(start+i)%reference.Length];
                Array.Copy(microphone,skip,micSnapshot,0,history);
                Array.Copy(clean,skip,cleanSnapshot,0,lead);
            }
            var residual=new float[history];
            for (int i=0;i<history;i++) residual[i]=micSnapshot[i];
            // Matching pursuit. Use a decimated dot product to locate each
            // reflection, then fit and subtract it at the full capture rate.
            int min=0,max=search;
            for (int path=0;path<8;path++) {
                double best=0;
                int at=0;
                for (int start=min;start<=max;start++) {
                    double cross=0,power=0;
                    for (int i=0;i<Train;i+=8) {
                        int s=speaker[start+i];
                        cross+=residual[i]*s;
                        power+=s*s;
                    }
                    double score=cross*cross/(power+1);
                    if (score>best) { best=score; at=start; }
                }
                if (path==0) {
                    min=Math.Max(0,at-10*Frame);
                    max=Math.Min(search,at+2*Frame);
                }
                double dot=0,energy=0;
                for (int i=0;i<Train;i++) {
                    int s=speaker[at+i];
                    dot+=residual[i]*s;
                    energy+=s*s;
                }
                if (energy<Train*10000L) return null;
                float gain=(float)(dot/energy);
                for (int i=0;i<history;i++) residual[i]-=gain*speaker[at+i];
            }
            // A moving device, weak reference or nonlinear path must fall
            // back to the normal AEC. Check unseen playback as well.
            // Under elevated stationary room noise, allow an orthogonal fit on
            // the training window while requiring the validation window's error
            // ratio to stay consistent with training (so a late onset still
            // triggers the wider Lead recovery window).
            bool Stable(int start,int end,double maxRatio,out double ratio) {
                double raw=0,error=0,estPower=0,cross=0;
                for (int i=start;i<end;i++) {
                    double m=micSnapshot[i],r=residual[i],e=m-r;
                    raw+=m*m;
                    error+=r*r;
                    estPower+=e*e;
                    cross+=r*e;
                }
                ratio=raw>0 ? error/raw : 1;
                if (raw<=(end-start)*10000L) return false;
                if (ratio<.20) return true;
                return ratio<maxRatio && estPower>raw*.50 && cross*cross<.02*error*estPower;
            }
            if (!Stable(0,Train,.45,out double trainRatio)) return null;
            // A late cut can put the first syllable in the validation
            // window. Try one earlier fit with the same acceptance checks.
            double valLimit=Math.Min(.45,Math.Max(.20,trainRatio*1.35));
            if (!Stable(Train,Train+Validate,valLimit,out _)) return lead<Lead ? RecoverOnset(Lead) : null;
            // The estimate must not still carry (or over-subtract) the echo.
            double crossPower=0,near=0,far=0;
            for (int i=history-lead;i<history;i++) {
                double x=residual[i],y=micSnapshot[i]-x;
                crossPower+=x*y;
                near+=x*x;
                far+=y*y;
            }
            if (near<lead*210L*210 || crossPower*crossPower>.16*near*far) return null;
            // Account for the 14 ms processing delay of the embedded mono
            // WebRTC pipeline and blend into its AGC output at both ends.
            const int delay=14*Rate/1000;
            var result=new short[lead];
            for (int i=0;i<lead;i++) {
                double weight=.9*Math.Min(1,Math.Min(i,lead-i)/(2.0*Frame));
                double v=cleanSnapshot[i]*(1-weight)+weight*1.4*residual[history-lead+i-delay];
                result[i]=(short)Math.Max(short.MinValue,Math.Min(short.MaxValue,v));
            }
            var bytes=new byte[lead*2];
            Buffer.BlockCopy(result,0,bytes,0,bytes.Length);
            return bytes;
        }

        bool Process(byte[] pcm)
        {
            int blocks=pcm.Length/(2*Frame),speech=0,count=pcm.Length/8;
            Array.Copy(played,count,played,0,Lookback);
            long energy=0,input=0,low=0,cleanLow=0;
            for (int block=0;block<blocks;block++) {
                for (int i=0;i<Frame;i++,cursor++)
                    render[i]=cursor>=first && cursor<end ? reference[cursor%reference.Length] : (short)0;
                int offset=block*Frame*2;
                Buffer.BlockCopy(pcm,offset,capture,0,Frame*2);
                for (int i=0;i<Frame;i++) input+=capture[i]*capture[i];
                for (int i=0;i<Frame;i+=8) {
                    int sum=0;
                    for (int j=i;j<i+8;j++) sum+=capture[j];
                    low+=(long)sum*sum;
                }
                for (int i=0;i<Frame;i+=4) {
                    int n=(block*Frame+i)/4;
                    played[Lookback+n]=(short)((render[i]+render[i+1]+render[i+2]+render[i+3])/4);
                    heard[n]=(short)((capture[i]+capture[i+1]+capture[i+2]+capture[i+3])/4);
                }
                if (renderFrames<35) {
                    for (int i=0;i<Frame;i++)
                        if (render[i]>300 || render[i]<-300) { renderFrames++; break; }
                }
                // AEC3 estimates the changing acoustic delay. This is only
                // the initial device latency estimate, not a fixed alignment.
                int voice=native.Process(processor,render,capture,60);
                if (voice<0) throw new IOException(Unavailable);
                speech+=voice;
                for (int i=0;i<Frame;i++) energy+=capture[i]*capture[i];
                for (int i=0;i<Frame;i+=8) {
                    int sum=0;
                    for (int j=i;j<i+8;j++) sum+=capture[j];
                    cleanLow+=(long)sum*sum;
                }
                for (int i=0;i<Frame;i+=4) {
                    int n=(block*Frame+i)/4;
                    cleanedHeard[n]=(short)((capture[i]+capture[i+1]+capture[i+2]+capture[i+3])/4);
                }
                Buffer.BlockCopy(capture,0,pcm,offset,Frame*2);
            }
            // Reject low-energy VAD hangover and isolated high-frequency
            // hiss. The eight-sample sum measures low-frequency content.
            // Keep one following block eligible after a clear near-end voice
            // (low raw and residual correlation), even if echo briefly dominates again.
            RecentPlayback=renderFrames>0 && cursor<=end+Rate*4/10;
            bool prior=recentVoice;
            recentVoice=false;
            ClearVoice=false;
            int samples=pcm.Length/2;
            if (speech*2<blocks || energy<210L*210*samples) {
                if (!RecentPlayback && speech==0) {
                    double mean=(double)energy/samples;
                    ambientPower=ambientPower==0 ? mean : ambientPower*0.92+mean*0.08;
                } else if (RecentPlayback && !prior && speech==0 && energy>0 && lastEchoLag>=0) {
                    // Adaptively duck residual echo aligned with the tracked echo path
                    // so playback tails do not pollute ASR pre-roll.
                    double resDuck=AlignedMatch(cleanedHeard,count,lastEchoLag);
                    if (resDuck>=0.42) Array.Clear(pcm,0,pcm.Length);
                    else if (resDuck>=0.25) {
                        for (int i=0;i<pcm.Length;i+=2) {
                            short s=(short)(BitConverter.ToInt16(pcm,i)/4);
                            pcm[i]=(byte)s;
                            pcm[i+1]=(byte)(s>>8);
                        }
                    }
                }
                return false;
            }
            if (renderFrames==0) { ClearVoice=true; return true; }
            if (low*2<=3*input && cleanLow*2<=3*energy) return false;
            double match=PlaybackMatch(heard,count,out int echoLag);
            if (echoLag>=0 && match>=0.36) lastEchoLag=echoLag;
            int lag=echoLag>=0 ? echoLag : lastEchoLag;
            double residualMatch=AlignedMatch(cleanedHeard,count,lag);
            bool residualEcho=RecentPlayback && (
                residualMatch>=0.52 ||
                (match>=0.65*0.65 && residualMatch>=0.35) ||
                (!Settled && (match>=0.70*0.70 || residualMatch>=0.36)));
            recentVoice=match<0.70*0.70 && residualMatch<0.30;
            bool local=prior || (match<0.85*0.85 && !residualEcho);
            ClearVoice=local && recentVoice;
            // Do not let a rejected echo become a word in the ASR pre-roll.
            if (!local) Array.Clear(pcm,0,pcm.Length);
            return local;
        }

        public void Dispose()
        {
            lock (gate) {
                if (processor==IntPtr.Zero) return;
                native.Release(processor);
                processor=IntPtr.Zero;
                writer=null;
                Array.Clear(reference,0,reference.Length);
                Array.Clear(played,0,played.Length);
                Array.Clear(heard,0,heard.Length);
                Array.Clear(cleanedHeard,0,cleanedHeard.Length);
                Array.Clear(render,0,Frame);
                Array.Clear(capture,0,Frame);
                Array.Clear(microphone,0,History);
                Array.Clear(clean,0,Lead);
            }
        }

        // The application can remain a single file. Load only the
        // exact embedded bytes, by absolute path with system dependencies.
        static readonly Lazy<Native> Library=new Lazy<Native>(()=>new Native());
        sealed class Native
        {
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
            static extern IntPtr LoadLibraryEx(string path,IntPtr file,int flags);
            [DllImport("kernel32.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
            static extern IntPtr GetProcAddress(IntPtr module,string name);
            internal delegate IntPtr Open();
            internal delegate void Close(IntPtr p);
            internal delegate int FilterFrame(IntPtr p,[In] short[] render,[In,Out] short[] mic,int delay);
            internal readonly Open Create;
            internal readonly Close Release;
            internal readonly FilterFrame Process;

            internal Native()
            {
                byte[] dll=SpeechPack.Resource("duplex.dll");
                using (var sha=SHA256.Create()) {
                    string digest=BitConverter.ToString(sha.ComputeHash(dll)).Replace("-","");
                    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Arcane Desktop","Speech","WebRTC",digest);
                    Directory.CreateDirectory(folder);
                    string path=Path.Combine(folder,"duplex.dll");
                    Install(Path.Combine(folder,"NOTICE.txt"),SpeechPack.Resource("WebRTC-NOTICE.txt"));
                    Install(path,dll);
                    using (var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                        if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=digest)
                            throw new InvalidDataException(Unavailable);
                        var module=LoadLibraryEx(path,IntPtr.Zero,0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32
                        if (module==IntPtr.Zero) throw new IOException(Unavailable);
                        Create=Marshal.GetDelegateForFunctionPointer<Open>(GetProcAddress(module,"CreateProcessor"));
                        Release=Marshal.GetDelegateForFunctionPointer<Close>(GetProcAddress(module,"ReleaseProcessor"));
                        Process=Marshal.GetDelegateForFunctionPointer<FilterFrame>(GetProcAddress(module,"ProcessFrame"));
                    }
                }
            }

            static void Install(string path,byte[] bytes)
            {
                if (File.Exists(path)) return;
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    File.WriteAllBytes(temp,bytes);
                    try { File.Move(temp,path); }
                    catch (IOException) when (File.Exists(path)) { }
                } finally { File.Delete(temp); }
            }
        }
    }
}
