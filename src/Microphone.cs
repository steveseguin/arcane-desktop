using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ArcaneDesktop
{
    // Short, queued 100 ms buffers. Close the input before transcribing or playing a reply.
    internal static class Microphone
    {
        const int Rate=16000, Chunk=Rate/10*2;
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
            int frames,voiced,quiet,consecutive,leading;
            internal int LastWord => frames-quiet;
            internal bool Interrupt => consecutive>=3;
            internal bool Preview => HasSpeech && (quiet==2 || (quiet==0 && voiced%24==0));
            internal bool WaitForInterrupt;
            internal bool HasSpeech => !WaitForInterrupt && voiced>=2;
            internal bool CanOfferTip => voiced==0 && quiet>=35;
            internal double Level { get; private set; }
            internal bool Complete => !WaitForInterrupt && (HasSpeech ? quiet>=(voiced>=12 ? 7 : 11) || frames>=450 : frames>=150);
            // Waiting through a spoken answer must not consume the user's
            // listening time or feed a long silent prefix to recognition.
            internal bool TrimPlayback(bool finished) {
                if (!WaitForInterrupt) return false;
                if (finished) WaitForInterrupt=false;
                if (consecutive!=0 || !finished && quiet<3) return false;
                frames=voiced=quiet=leading=0;
                return true;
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

        internal static byte[] Listen(CancellationToken token,Action<double> level,bool dictate,LiveTranscript transcript,Action interrupt=null,
            Func<bool> tipReady=null,CancellationToken reply=default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            if (!dictate && !HasOutput) throw new IOException("Connect speakers or headphones, or use Dictate.");
            var format=new Format { Tag=1, Channels=1, Hz=Rate, Bytes=Rate*2, Align=2, Bits=16 };
            var buffers=new IntPtr[5];
            int size=Marshal.SizeOf<Header>();
            using (var signal=new AutoResetEvent(false))
            using (var audio=new MemoryStream()) {
                var events=new WaitHandle[] {token.WaitHandle,signal};
                var speech=new Utterance {WaitForInterrupt=interrupt!=null};
                Check(waveInOpen(out var input,-1,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
                try {
                    for (int i=0;i<buffers.Length;i++) {
                        IntPtr h=buffers[i]=Marshal.AllocHGlobal(size+Chunk);
                        Marshal.StructureToPtr(new Header { Data=IntPtr.Add(h,size),Length=Chunk },h,false);
                        Check(waveInPrepareHeader(input,h,size));
                        Check(waveInAddBuffer(input,h,size));
                    }
                    Check(waveInStart(input));
                    var pcm=new byte[Chunk];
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
                        if (info.Recorded!=Chunk) throw new IOException("The microphone disconnected.");
                        Marshal.Copy(info.Data,pcm,0,Chunk);
                        if (speech.TrimPlayback(reply.IsCancellationRequested)) audio.SetLength(0);
                        if (!speech.WaitForInterrupt) interrupt=null;
                        speech.Add(pcm);
                        // Empty audio signals an opted-in tip. Null still means a quiet timeout.
                        if (speech.CanOfferTip && tipReady?.Invoke()==true) return Array.Empty<byte>();
                        if (interrupt!=null && speech.Interrupt) { speech.WaitForInterrupt=false; interrupt(); interrupt=null; }
                        level(speech.Level);
                        audio.Write(pcm,0,Chunk);
                        Check(waveInAddBuffer(input,h,size));
                        if (speech.Preview && transcript.Available)
                            transcript.Start(speech.RecognitionWave(audio),speech.LastWord);
                        next=(next+1)%buffers.Length;
                    }
                    transcript.FinalWord=speech.LastWord;
                    return speech.HasSpeech ? speech.RecognitionWave(audio) : null;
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
