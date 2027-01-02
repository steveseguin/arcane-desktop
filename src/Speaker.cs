using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Format = ArcaneDesktop.Microphone.Format;
using Header = ArcaneDesktop.Microphone.Header;

namespace ArcaneDesktop
{
    // PCM arrives in arbitrary chunks, sometimes in the middle of a sample.
    // Queue at most four 80 ms buffers. The producer waits when playback falls behind.
    internal sealed class Speaker : IDisposable
    {
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device,int id,ref Format format,IntPtr callback,IntPtr instance,int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);

        readonly AutoResetEvent signal=new AutoResetEvent(false);
        readonly CancellationToken token;
        readonly DuplexAudio duplex;
        readonly object playback=new object();
        readonly CancellationTokenRegistration interrupt;
        readonly WaitHandle[] events;
        readonly IntPtr[] buffers=new IntPtr[4];
        readonly int size=Marshal.SizeOf<Header>();
        IntPtr device;
        int rate,capacity,next,used;
        bool disposed;

        internal Speaker(CancellationToken token,DuplexAudio duplex=null)
        {
            this.duplex=duplex;
            this.token=token;
            events=new WaitHandle[] {token.WaitHandle,signal};
            // Discard queued audio immediately, even if synthesis or generation
            // is still unwinding. Serialize reset with the last possible write.
            interrupt=token.Register(()=>{
                lock (playback) {
                    if (device!=IntPtr.Zero) {
                        waveOutReset(device);
                        duplex?.Reset(this);
                    }
                }
            });
        }

        static void Check(int result)
        {
            if (result!=0) throw new IOException("Can\u2019t play audio. Check your Windows output device or choose Save WAV.");
        }

        void Open(int hz)
        {
            if (hz<8000 || hz>96000) throw new InvalidDataException("Invalid speech sample rate.");
            var format=new Format {Tag=1,Channels=1,Hz=hz,Bytes=2*hz,Align=2,Bits=16};
            Check(waveOutOpen(out var output,-1,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000));
            device=output;
            rate=hz;
            capacity=2*(hz*80/1000);
            for (int i=0;i<buffers.Length;i++) {
                var h=buffers[i]=Marshal.AllocHGlobal(size+capacity);
                Marshal.StructureToPtr(new Header {Data=IntPtr.Add(h,size),Length=capacity},h,false);
                Check(waveOutPrepareHeader(device,h,size));
            }
        }

        void Wait(IntPtr h)
        {
            // WHDR_INQUEUE remains set until the driver releases this buffer.
            while ((Marshal.PtrToStructure<Header>(h).Flags & 16)!=0) {
                token.ThrowIfCancellationRequested();
                if (WaitHandle.WaitAny(events,3000)==WaitHandle.WaitTimeout)
                    throw new IOException("The audio device stopped responding.");
            }
            token.ThrowIfCancellationRequested();
        }

        void Submit()
        {
            var h=buffers[next];
            // dwBufferLength is immediately after lpData in WAVEHDR.
            Marshal.WriteInt32(h,IntPtr.Size,used);
            lock (playback) {
                if (disposed || device==IntPtr.Zero) throw new ObjectDisposedException(nameof(Speaker));
                token.ThrowIfCancellationRequested();
                Check(waveOutWrite(device,h,size));
                duplex?.Submit(this,IntPtr.Add(h,size),used,rate);
            }
            used=0;
            next=(next+1)%buffers.Length;
        }

        internal void Write(int hz,byte[] bytes)
        {
            if (bytes==null) throw new ArgumentNullException(nameof(bytes));
            if (disposed) throw new ObjectDisposedException(nameof(Speaker));
            token.ThrowIfCancellationRequested();
            if (bytes.Length==0) return;
            if (device==IntPtr.Zero) Open(hz);
            if (rate!=hz) throw new InvalidDataException("Speech sample rate changed during playback.");
            for (int pos=0;pos<bytes.Length;) {
                var h=buffers[next];
                if (used==0) Wait(h);
                int n=Math.Min(bytes.Length-pos,capacity-used);
                Marshal.Copy(bytes,pos,IntPtr.Add(h,size+used),n);
                used+=n;
                pos+=n;
                if (used==capacity) Submit();
            }
        }

        internal void Finish()
        {
            token.ThrowIfCancellationRequested();
            if (device==IntPtr.Zero || used%2!=0) throw new InvalidDataException("No complete speech audio.");
            if (used>0) Submit();
            foreach (var h in buffers) Wait(h);
        }

        public void Dispose()
        {
            // Dispose the token registration outside playback lock so any in-flight
            // interrupt callback finishes cleanly without deadlock.
            interrupt.Dispose();
            bool shouldDisposeSignal=false;
            lock (playback) {
                if (disposed) return;
                disposed=true;
                shouldDisposeSignal=true;
                if (device!=IntPtr.Zero) {
                    waveOutReset(device);
                    duplex?.Reset(this);
                    for (int i=0;i<buffers.Length;i++) {
                        var h=buffers[i];
                        if (h!=IntPtr.Zero && waveOutUnprepareHeader(device,h,size)==0) {
                            Marshal.FreeHGlobal(h);
                            buffers[i]=IntPtr.Zero;
                        }
                    }
                    waveOutClose(device);
                    device=IntPtr.Zero;
                }
            }
            if (shouldDisposeSignal) signal.Dispose();
        }
    }
}
