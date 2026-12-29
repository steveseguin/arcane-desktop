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
        TaskCompletionSource<bool> resume;
        CancellationTokenSource capture;
        readonly bool measure;
        VoiceLatency pending;
        internal bool Muted => resume!=null;
        internal VoiceInput(bool measure=false) { this.measure=measure; }

        internal void Track(LiveTranscript transcript)
        {
            pending=transcript.Latency=measure ? new VoiceLatency() : null;
        }

        internal VoiceLatency TakeTiming()
        {
            var turn=pending;
            pending=null;
            return turn;
        }

        internal void SetMuted(bool muted)
        {
            if (Muted==muted) return;
            if (muted) {
                pending=null;
                resume=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                capture?.Cancel();
            } else {
                var waiting=resume;
                resume=null;
                waiting.TrySetResult(true);
            }
        }

        internal async Task<string> Read(CancellationToken session,Func<CancellationToken,Task<string>> listen)
        {
            while (true) {
                session.ThrowIfCancellationRequested();
                var waiting=resume;
                if (waiting!=null) {
                    using (session.Register(()=>waiting.TrySetCanceled()))
                        await waiting.Task;
                    continue;
                }
                using (var attempt=CancellationTokenSource.CreateLinkedTokenSource(session)) {
                    capture=attempt;
                    try {
                        string text=await listen(attempt.Token);
                        attempt.Token.ThrowIfCancellationRequested();
                        return text;
                    } catch (Exception) when (attempt.IsCancellationRequested && !session.IsCancellationRequested) {
                        // Discard the partial. Resume starts with a fresh input stream.
                    } finally { capture=null; }
                }
            }
        }
    }
}
