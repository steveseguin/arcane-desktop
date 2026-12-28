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
            if (result!=0) throw new IOException("Can’t open the microphone. Check your input device and Windows microphone permissions.");
        }

        internal sealed class Utterance
        {
            readonly bool streaming, dictate;
            readonly int ms;
            int frames,voiced,quiet,consecutive,leading;
            internal Utterance(bool streaming=false,bool dictate=false) {
                this.streaming=streaming;
                this.dictate=dictate;
                ms=streaming ? LiveMs : 100;
            }
            internal int LastWord => frames-quiet;
            internal bool Interrupt => consecutive*ms>=(streaming ? 160 : 300);
            internal bool Preview => HasSpeech && (quiet==2 || (quiet==0 && voiced%24==0));
            internal bool WaitForInterrupt;
            internal bool HasSpeech => !WaitForInterrupt && voiced*ms>=(streaming ? 120 : 200);
            internal bool CanOfferTip => voiced==0 && quiet*ms>=3500;
            internal double Level { get; private set; }
            int Pause => streaming ? (dictate ? 800 : voiced*ms>=800 ? 400 : 560) : (voiced>=12 ? 700 : 1100);
            internal bool Complete => !WaitForInterrupt && (HasSpeech ? quiet*ms>=Pause || frames*ms>=45000 : frames*ms>=15000);
            // Waiting through a spoken answer must not consume the user's
            // listening time or feed a long silent prefix to recognition.
            internal bool TrimPlayback(bool finished) {
                if (!WaitForInterrupt) return false;
                if (finished) WaitForInterrupt=false;
                if (consecutive!=0 || !finished && quiet<3) return false;
                frames=voiced=quiet=leading=0;
                return true;
            }
            internal bool ReadFrame(byte[] pcm,bool finished,Action interrupt)
            {
                bool trim=TrimPlayback(finished);
                Add(pcm);
                if (WaitForInterrupt && Interrupt) {
                    WaitForInterrupt=false;
                    interrupt();
                }
                return trim;
            }

            internal void Add(byte[] pcm)
            {
                long energy=0;
                for (int i=0;i<pcm.Length;i+=2) {
                    int sample=BitConverter.ToInt16(pcm,i);
                    energy+=sample*sample;
                }
                frames++;
                Level=Math.Min(1,Math.Sqrt((double)energy/(pcm.Length/2))/4000);
                if (energy>=350L*350*(pcm.Length/2)) { voiced++; consecutive++; quiet=0; }
                else { consecutive=0; quiet++; if (voiced==0) leading++; }
            }

            internal byte[] RecognitionWave(MemoryStream audio)
            {
                // Keep half a second of soft speech before the first loud frame.
                // Only trim recognition input. The listening clock includes the wait.
                int skip=Math.Max(0,leading-5)*Chunk;
                return Wave(audio.GetBuffer(),Rate,skip,(int)audio.Length-skip);
            }
        }

        internal static byte[] Wave(byte[] pcm,int rate) => Wave(pcm,rate,0,pcm.Length);

        static byte[] Wave(byte[] pcm,int rate,int offset,int count)
        {
            // Whisper can miss the first word of a question starting at sample zero.
            int start=44+rate*2*3/10;
            using (var audio=new MemoryStream(start+count)) {
                audio.Position=start;
                audio.Write(pcm,offset,count);
                return Speech.FinishWave(audio,rate);
            }
        }

        internal static Task<string> Listen(CancellationToken token,Action<double> level,bool dictate,
            LiveTranscript transcript,Action interrupt=null,Func<bool> tipReady=null,CancellationToken reply=default(CancellationToken)) =>
            transcript.Listen(()=>Capture(token,level,dictate,transcript,interrupt,tipReady,reply));

        static bool? Capture(CancellationToken token,Action<double> level,bool dictate,LiveTranscript transcript,
            Action interrupt,Func<bool> tipReady,CancellationToken reply)
        {
            token.ThrowIfCancellationRequested();
            if (!dictate && !HasOutput) throw new IOException("Connect speakers or headphones, or use Dictate.");
            var format=new Format { Tag=1, Channels=1, Hz=Rate, Bytes=Rate*2, Align=2, Bits=16 };
            int chunk=transcript.Streaming ? Rate*2*LiveMs/1000 : Chunk;
            var buffers=new IntPtr[transcript.Streaming ? 12 : 5];
            int size=Marshal.SizeOf<Header>();
            using (var signal=new AutoResetEvent(false))
            using (var audio=new MemoryStream()) {
                var events=new WaitHandle[] {token.WaitHandle,signal};
                var speech=new Utterance(transcript.Streaming,dictate) {WaitForInterrupt=interrupt!=null};
                Check(waveInOpen(out var input,-1,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
                try {
                    for (int i=0;i<buffers.Length;i++) {
                        IntPtr h=buffers[i]=Marshal.AllocHGlobal(size+chunk);
                        Marshal.StructureToPtr(new Header { Data=IntPtr.Add(h,size),Length=chunk },h,false);
                        Check(waveInPrepareHeader(input,h,size));
                        Check(waveInAddBuffer(input,h,size));
                    }
                    Check(waveInStart(input));
                    var pcm=new byte[chunk];
                    int next=0;
                    while (!speech.Complete) {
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
                        if (speech.ReadFrame(pcm,reply.IsCancellationRequested,interrupt)) audio.SetLength(0);
                        if (speech.CanOfferTip && tipReady?.Invoke()==true) return null;
                        level(speech.Level);
                        Check(waveInAddBuffer(input,h,size));
                        if (transcript.Streaming) transcript.Push(pcm,speech.HasSpeech);
                        else {
                            audio.Write(pcm,0,chunk);
                            if (speech.Preview && transcript.Available)
                                transcript.Start(speech.RecognitionWave(audio),speech.LastWord);
                        }
                        next=(next+1)%buffers.Length;
                    }
                    transcript.FinalWord=speech.LastWord;
                    if (speech.HasSpeech && !transcript.Streaming) transcript.FinalWave=speech.RecognitionWave(audio);
                    return speech.HasSpeech;
                } finally {
                    waveInReset(input);
                    foreach (var h in buffers) if (h!=IntPtr.Zero) {
                        waveInUnprepareHeader(input,h,size);
                        Marshal.FreeHGlobal(h);
                    }
                    waveInClose(input);
                }
            }
        }
    }
}
