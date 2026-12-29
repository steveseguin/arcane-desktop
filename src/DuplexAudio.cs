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
        // A short 4 kHz history for the residual echo check below.
        const int Lookback=1600;
        readonly short[] played=new short[Lookback+400],heard=new short[400];
        readonly Stopwatch clock=Stopwatch.StartNew();
        long Now => clock.ElapsedTicks*Rate/Stopwatch.Frequency;
        long first,end,cursor;
        int renderFrames;
        bool recentVoice;
        internal bool Settled => renderFrames>=35;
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
                recentVoice=false;
                Array.Clear(played,0,played.Length);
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
            int samples=bytes/2;
            if (samples==0) return;
            long start=Math.Max(cursor,now-4*Frame);
            if (writer!=owner || start>end+Frame) {
                if (start<end) end=start;
                if (start-end>=reference.Length) first=end=start;
                while (end<start) reference[end++%reference.Length]=0;
                writer=owner;
            }
            // Each full buffer spans 80 ms. The last one can be shorter.
            int count=(samples*Rate+hz/2)/hz;
            for (int i=0;i<count;i++) {
                int pos=i*hz;
                int offset=pos/Rate;
                int a=Marshal.ReadInt16(data,offset*2);
                int b=Marshal.ReadInt16(data,Math.Min(offset+1,samples-1)*2);
                reference[end++%reference.Length]=(short)(a+(b-a)*(pos%Rate)/Rate);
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
        double PlaybackMatch(int count)
        {
            double mic=0,output=0;
            for (int i=0;i<count;i++) {
                mic+=heard[i]*heard[i];
                output+=played[i]*played[i];
            }
            if (mic==0) return 0;
            double best=0;
            for (int start=0;start<=Lookback;start++) {
                if (output>count*10000) {
                    double dot=0;
                    for (int i=0;i<count;i++) dot+=heard[i]*played[start+i];
                    best=Math.Max(best,dot*dot/(mic*output));
                }
                if (start<Lookback) output+=(double)played[start+count]*played[start+count]-played[start]*played[start];
            }
            return best;
        }

        internal bool Filter(byte[] pcm)
        {
            lock (gate) {
                if (processor==IntPtr.Zero) throw new ObjectDisposedException(nameof(DuplexAudio));
                if (pcm.Length==0 || pcm.Length>3200 || pcm.Length%(2*Frame)!=0)
                    throw new InvalidDataException("Incomplete microphone frame.");
                return Process(pcm);
            }
        }

        bool Process(byte[] pcm)
        {
            int blocks=pcm.Length/(2*Frame),speech=0,count=pcm.Length/8;
            Array.Copy(played,count,played,0,Lookback);
            long energy=0,input=0,low=0;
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
                Buffer.BlockCopy(capture,0,pcm,offset,Frame*2);
            }
            // Reject low-energy VAD hangover and isolated high-frequency
            // hiss. The eight-sample sum measures low-frequency content.
            // Keep one following block eligible after a clear near-end voice
            // (correlation below .70), even if echo briefly dominates again.
            RecentPlayback=renderFrames>0 && cursor<=end+Rate*4/10;
            bool prior=recentVoice;
            recentVoice=false;
            if (speech*2<blocks || energy<210L*210*(pcm.Length/2)) return false;
            if (renderFrames==0) return true;
            if (low*2<=3*input) return false;
            double match=PlaybackMatch(count);
            recentVoice=match<0.70*0.70;
            bool local=prior || match<0.85*0.85;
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
                Array.Clear(render,0,Frame);
                Array.Clear(capture,0,Frame);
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
