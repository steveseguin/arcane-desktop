using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Queue short buffers for live recognition. Legacy previews use 100 ms frames.
    internal static class Microphone
    {
        const int Rate=16000, Chunk=Rate/10*2;
        internal const int LiveMs=40;
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        internal struct Format {
            internal ushort Tag,Channels;
            internal int Hz,Bytes;
            internal ushort Align,Bits,Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Header {
            internal IntPtr Data;
            internal int Length,Recorded;
            internal IntPtr User;
            internal int Flags,Loops;
            internal IntPtr Next,Reserved;
        }
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr input,int device,ref Format format,IntPtr callback,IntPtr instance,int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr input,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr input,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr input);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr input);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr input,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr input);
        [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
        internal static bool HasInput => waveInGetNumDevs()!=0;
        internal static bool HasOutput => waveOutGetNumDevs()!=0;

        static void Check(int result)
        {
            if (result!=0) throw new IOException("Can\u2019t open the microphone. Check your input device and Windows microphone permissions.");
        }

        internal sealed class Utterance
        {
            readonly bool streaming, dictate, cleaned;
            readonly int ms;
            int frames,voiced,quiet,consecutive,leading,recent,strong;
            int attempted=-1,silentFrames,nextDisplayVoiced=32;
            bool quickEnd;
            bool confirmed;
            internal Utterance(bool streaming=false,bool dictate=false,bool cleaned=false) {
                this.cleaned=cleaned;
                this.streaming=streaming;
                this.dictate=dictate;
                ms=streaming ? LiveMs : 100;
            }
            internal int LastWord => frames-quiet;
            internal int QuietMs => quiet*ms;
            // AEC3 may briefly attenuate a syllable during double-talk.
            // Require three voice-positive 40 ms buffers out of four, with
            // speech still present. Raw headset and legacy timing is unchanged.
            internal bool Interrupt => cleaned && streaming ? recent==7 || recent==11 || recent==13 || recent==15 :
                consecutive*ms>=(streaming ? 160 : 300);
            internal bool Preview => HasSpeech && (quiet==2 || (quiet==0 && voiced%24==0));
            internal bool WaitForInterrupt;
            internal bool Overlap { get; private set; }
            internal byte[] Onset { get; private set; }
            internal bool HasSpeech => !WaitForInterrupt && (confirmed || voiced*ms>=(streaming ? 120 : 200));
            internal bool CanOfferTip => voiced==0 && quiet*ms>=3500;
            internal double Level { get; private set; }
            int Pause => streaming ? (dictate ? 800 : voiced*ms>=800 ? 400 : 560) : (voiced>=12 ? 700 : 1100);
            internal bool Complete => !WaitForInterrupt && (HasSpeech ? quickEnd || quiet*ms>=Pause || frames*ms>=45000 : frames*ms>=15000);
            // Waiting through a spoken answer must not consume the user's
            // listening time or feed a long silent prefix to recognition.
            internal bool TrimPlayback(bool finished) {
                if (!WaitForInterrupt) return false;
                if (finished) WaitForInterrupt=false;
                if (consecutive!=0 || !finished && quiet<3) return false;
                frames=voiced=quiet=leading=recent=strong=0;
                return true;
            }
            internal bool ReadFrame(byte[] pcm,bool finished,Action interrupt,DuplexAudio duplex=null)
            {
                bool trim=TrimPlayback(finished);
                Onset=null;
                bool? filtered=duplex?.Filter(pcm);
                Add(pcm,filtered,duplex?.Settled==true && duplex.ClearVoice);
                // Once WebRTC has seen 350 ms of non-silent render, two
                // consecutive speech frames suffice if at least one is loud.
                bool clear=cleaned && streaming && consecutive>=2 && strong!=0 && duplex?.Settled==true;
                if (WaitForInterrupt && (Interrupt || clear)) {
                    Overlap=duplex?.RecentPlayback ?? true;
                    WaitForInterrupt=false;
                    confirmed=true;
                    interrupt();
                    if (Overlap && streaming) Onset=duplex?.RecoverOnset();
                }
                return trim;
            }

            internal void Add(byte[] pcm,bool? speech=null,bool clearVoice=false)
            {
                if (pcm==null) throw new ArgumentNullException(nameof(pcm));
                int samples=pcm.Length/2;
                if (samples==0) {
                    frames++;
                    Level=0;
                    consecutive=0;
                    quiet++;
                    if (voiced==0) leading++;
                    recent=(recent<<1)&15;
                    strong=(strong<<1)&3;
                    return;
                }
                long energy=0;
                for (int i=0;i+1<pcm.Length;i+=2) {
                    int sample=BitConverter.ToInt16(pcm,i);
                    energy+=sample*sample;
                }
                frames++;
                Level=Math.Min(1,Math.Sqrt((double)energy/samples)/4000);
                bool active=speech ?? (energy>=350L*350*samples);
                long strongThreshold=clearVoice ? 420L*420 : 500L*500;
                recent=((recent<<1)|(active ? 1 : 0))&15;
                strong=((strong<<1)|(active && energy>=strongThreshold*samples ? 1 : 0))&3;
                if (active) { voiced++; consecutive++; quiet=0; }
                else { consecutive=0; quiet++; if (voiced==0) leading++; }
            }

            internal void BufferAudio(MemoryStream audio,byte[] pcm,bool trim,bool afterPause)
            {
                if (trim) {
                    // Keep a short lead during double-talk, never the entire spoken reply.
                    int keep=afterPause && WaitForInterrupt ? Math.Min((int)audio.Length,Rate*2*8/10) : 0;
                    if (keep>0) Buffer.BlockCopy(audio.GetBuffer(),(int)audio.Length-keep,audio.GetBuffer(),0,keep);
                    audio.SetLength(keep);
                }
                audio.Write(pcm,0,pcm.Length);
                if (Onset!=null && audio.Length>=Onset.Length)
                    Buffer.BlockCopy(Onset,0,audio.GetBuffer(),(int)audio.Length-Onset.Length,Onset.Length);
            }

            internal void CaptureAudio(MemoryStream audio,byte[] pcm,bool trim,LiveTranscript transcript,bool feedback=false)
            {
                BufferAudio(audio,pcm,trim,transcript.AfterPause);
                if (!transcript.AfterPause) {
                    if (Preview && transcript.Available) transcript.Start(RecognitionWave(audio),LastWord);
                    return;
                }
                // Never speculate across playback. Even soft audio below the
                // speech threshold invalidates a padded pause decode.
                if (Overlap || !HasSpeech) return;
                bool silent=quiet>0 && Level<=48.0/4000;
                silentFrames=silent ? silentFrames+1 : 0;
                if (!silent) transcript.DiscardPreview();
                if (Complete || !transcript.Available) return;
                if (feedback) transcript.ShowPreview(LastWord);
                int spokenMs=(frames-leading)*ms;
                // Allow a soft release in the first 80 ms captured in the
                // snapshot. Require 240 ms of silence and a finished sentence
                // before saving up to two buffers on a hands-free turn.
                if (spokenMs<=6000 && feedback && !dictate && voiced*ms>=1200 && QuietMs>=320 &&
                    silentFrames*ms>=240 && transcript.CompleteSentence(LastWord)) {
                    quickEnd=true;
                    return;
                }
                if (spokenMs<=6000 && silent && QuietMs>=80 && QuietMs<=Pause-160 && attempted!=LastWord) {
                    attempted=LastWord;
                    transcript.Start(RecognitionWave(audio,Pause-QuietMs),LastWord);
                } else if (feedback && quiet==0 && voiced>=nextDisplayVoiced) {
                    // Bound repeated offline work and adapt spacing to observed
                    // decode latency so the single model pipe stays available
                    // for the higher priority pause decode.
                    bool sliding=spokenMs>6000;
                    nextDisplayVoiced=voiced+transcript.NextPreviewFrames(ms);
                    transcript.Start(sliding ? RecognitionWindow(audio,6000) : RecognitionWave(audio),
                        LastWord,displayOnly:true,sliding:sliding);
                }
            }

            internal byte[] RecognitionWindow(MemoryStream audio,int windowMs)
            {
                long len=audio.Length;
                long rawSkip=streaming ? Math.Max(0L,(long)leading*ms-(Overlap ? 800 : 500))*Rate*2/1000 :
                    Math.Max(0L,(long)leading-5)*Chunk;
                int skip=(int)Math.Max(0L,Math.Min(len,rawSkip));
                long maxBytes=(long)Math.Max(0,windowMs)*Rate*2/1000;
                long available=len-skip;
                if (available>maxBytes) skip=(int)Math.Max(0L,len-maxBytes);
                return Wave(audio.GetBuffer(),Rate,skip,(int)(len-skip),0);
            }

            internal byte[] RecognitionWave(MemoryStream audio,int trailingMs=0)
            {
                if (quickEnd) trailingMs=Pause-QuietMs;
                trailingMs=Math.Max(0,trailingMs);
                // Keep half a second of soft speech before the first loud frame.
                // Only trim recognition input. The listening clock includes the wait.
                long len=audio.Length;
                long rawSkip=streaming ? Math.Max(0L,(long)leading*ms-(Overlap ? 800 : 500))*Rate*2/1000 :
                    Math.Max(0L,(long)leading-5)*Chunk;
                int skip=(int)Math.Max(0L,Math.Min(len,rawSkip));
                int padding=(int)Math.Min(int.MaxValue/2L,(long)trailingMs*Rate*2/1000);
                return Wave(audio.GetBuffer(),Rate,skip,(int)(len-skip),padding);
            }
        }

        internal static byte[] Wave(byte[] pcm,int rate) => Wave(pcm,rate,0,pcm.Length);

        static byte[] Wave(byte[] pcm,int rate,int offset,int count,int padding=0)
        {
            // Whisper can miss the first word of a question starting at sample zero.
            int start=44+rate*2*3/10;
            using (var audio=new MemoryStream(start+count+padding)) {
                audio.Position=start;
                audio.Write(pcm,offset,count);
                if (padding!=0) audio.SetLength(start+count+padding);
                return Speech.FinishWave(audio,rate);
            }
        }

        internal static Task<string> Listen(CancellationToken token,Action<double> level,bool dictate,
            LiveTranscript transcript,Action interrupt=null,Func<bool> tipReady=null,CancellationToken reply=default(CancellationToken),DuplexAudio duplex=null) =>
            transcript.Listen(()=>Capture(token,level,dictate,transcript,interrupt,tipReady,reply,duplex));

        static bool? Capture(CancellationToken token,Action<double> level,bool dictate,LiveTranscript transcript,
            Action interrupt,Func<bool> tipReady,CancellationToken reply,DuplexAudio duplex)
        {
            token.ThrowIfCancellationRequested();
            if (!dictate && !HasOutput) throw new IOException("Connect speakers or headphones, or use Dictate.");
            using (var audio=new MemoryStream()) {
                bool shortFrames=transcript.Streaming || transcript.AfterPause;
                var speech=new Utterance(shortFrames,dictate,duplex!=null) {WaitForInterrupt=interrupt!=null};
                bool tip=false;
                Read(token,shortFrames,duplex,null,pcm=>{
                    bool trim=speech.ReadFrame(pcm,reply.IsCancellationRequested,interrupt,duplex);
                    if (speech.CanOfferTip && tipReady?.Invoke()==true) { tip=true; return false; }
                    level(speech.Level);
                    if (transcript.Streaming) transcript.Push(pcm,speech.HasSpeech,duplex!=null && interrupt!=null,speech.Onset);
                    else speech.CaptureAudio(audio,pcm,trim,transcript,feedback:true);
                    if (!speech.Complete) return true;
                    if (speech.HasSpeech) transcript.Latency?.Endpoint(speech.QuietMs);
                    return false;
                });
                if (tip) return null;
                transcript.Overlap=speech.Overlap;
                transcript.FinalWord=speech.LastWord;
                if (speech.HasSpeech && !transcript.Streaming) transcript.FinalWave=speech.RecognitionWave(audio);
                return speech.HasSpeech;
            }
        }

        // Callers consume each recycled buffer synchronously. The local speaker
        // test uses the same capture path without creating a recognizer.
        internal static void Read(CancellationToken token,bool streaming,DuplexAudio duplex,Action ready,Func<byte[],bool> receive)
        {
            token.ThrowIfCancellationRequested();
            var format=new Format { Tag=1, Channels=1, Hz=Rate, Bytes=Rate*2, Align=2, Bits=16 };
            int chunk=streaming ? Rate*2*LiveMs/1000 : Chunk;
            var buffers=new IntPtr[streaming ? 12 : 5];
            int size=Marshal.SizeOf<Header>();
            using (var signal=new AutoResetEvent(false)) {
                var events=new WaitHandle[] {token.WaitHandle,signal};
                Check(waveInOpen(out var input,-1,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
                try {
                    for (int i=0;i<buffers.Length;i++) {
                        IntPtr h=buffers[i]=Marshal.AllocHGlobal(size+chunk);
                        Marshal.StructureToPtr(new Header { Data=IntPtr.Add(h,size),Length=chunk },h,false);
                        Check(waveInPrepareHeader(input,h,size));
                        Check(waveInAddBuffer(input,h,size));
                    }
                    duplex?.BeginCapture();
                    Check(waveInStart(input));
                    var pcm=new byte[chunk];
                    int next=0;
                    ready?.Invoke();
                    while (true) {
                        token.ThrowIfCancellationRequested();
                        IntPtr h=buffers[next];
                        var info=Marshal.PtrToStructure<Header>(h);
                        if ((info.Flags&1)==0) {
                            if (WaitHandle.WaitAny(events,2000)==WaitHandle.WaitTimeout)
                                throw new IOException("The microphone stopped responding.");
                            continue;
                        }
                        if (info.Recorded!=chunk) throw new IOException("The microphone disconnected.");
                        Marshal.Copy(info.Data,pcm,0,chunk);
                        if (!receive(pcm)) return;
                        Check(waveInAddBuffer(input,h,size));
                        next=(next+1)%buffers.Length;
                    }
                } finally {
                    waveInReset(input);
                    foreach (var h in buffers) if (h!=IntPtr.Zero) {
                        if (waveInUnprepareHeader(input,h,size)==0) Marshal.FreeHGlobal(h);
                    }
                    waveInClose(input);
                }
            }
        }
    }
}
