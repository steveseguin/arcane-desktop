using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Called on the dispatcher. Muting invalidates just the microphone read,
    // including a final transcript still waiting for its decoder. The request
    // and the speaker each have their own independent cancellation lifetime.
    internal sealed class VoiceInput
    {
        readonly object gate=new object();
        TaskCompletionSource<bool> resume;
        CancellationTokenSource capture;
        readonly bool measure;
        VoiceLatency pending;
        internal bool Muted { get { lock (gate) return resume!=null; } }
        internal VoiceInput(bool measure=false) { this.measure=measure; }

        internal void Track(LiveTranscript transcript)
        {
            lock (gate) pending=transcript.Latency=measure ? new VoiceLatency() : null;
        }

        internal VoiceLatency TakeTiming()
        {
            lock (gate) {
                var turn=pending;
                pending=null;
                return turn;
            }
        }

        internal void SetMuted(bool muted)
        {
            CancellationTokenSource toCancel=null;
            TaskCompletionSource<bool> toWake=null;
            lock (gate) {
                bool isMuted=resume!=null;
                if (isMuted==muted) return;
                if (muted) {
                    pending=null;
                    resume=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    toCancel=capture;
                } else {
                    toWake=resume;
                    resume=null;
                }
            }
            if (toCancel!=null) {
                try { toCancel.Cancel(); }
                catch (ObjectDisposedException) { }
            }
            toWake?.TrySetResult(true);
        }

        internal async Task<string> Read(CancellationToken session,Func<CancellationToken,Task<string>> listen)
        {
            while (true) {
                session.ThrowIfCancellationRequested();
                TaskCompletionSource<bool> waiting;
                lock (gate) waiting=resume;
                if (waiting!=null) {
                    using (session.Register(()=>waiting.TrySetCanceled(session)))
                        await waiting.Task;
                    continue;
                }
                using (var attempt=CancellationTokenSource.CreateLinkedTokenSource(session)) {
                    lock (gate) {
                        if (resume!=null) continue;
                        capture=attempt;
                    }
                    try {
                        string text=await listen(attempt.Token);
                        attempt.Token.ThrowIfCancellationRequested();
                        return text;
                    } catch (Exception) when (attempt.IsCancellationRequested && !session.IsCancellationRequested) {
                        // Discard the partial. Resume starts with a fresh input stream.
                    } finally {
                        lock (gate) if (ReferenceEquals(capture,attempt)) capture=null;
                    }
                }
            }
        }
    }
}
