using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Playback owns its own lifetime. Muting never cancels the paired request.
    internal sealed class ReplyPlayback
    {
        readonly CancellationTokenSource stop;
        readonly LiveSpeech phrases;
        readonly object gate=new object();
        Speaker player;
        bool disposed;
        internal readonly CancellationToken Token;
        internal ReplyPlayback(Speech speech,CancellationToken parent,Action started,
            Action<string,CancellationToken> play=null,string voice=Speech.Auto,DuplexAudio duplex=null,VoiceLatency timing=null)
        {
            stop=CancellationTokenSource.CreateLinkedTokenSource(parent);
            Token=stop.Token;
            phrases=new LiveSpeech(part=>{
                if (play!=null) play(part,Token);
                else {
                    Speaker sp;
                    lock (gate) {
                        if (disposed || Token.IsCancellationRequested) return;
                        if (player==null) player=new Speaker(Token,duplex);
                        sp=player;
                    }
                    speech.Speak(part,voice,"",(rate,bytes)=>{
                        timing?.Audio(bytes.Length);
                        sp.Write(rate,bytes);
                    },Token);
                }
            },started,Token,timing);
        }
        // The listener consumes all local controls and asides internally.
        // Only a usable new question can supersede a live text request.
        internal static async Task<bool> Replace(Task<string> next,Task<bool> reply,CancellationToken token,Action cancel)
        {
            if (next==null || reply==null || cancel==null) return false;
            if (await Task.WhenAny(next,reply)!=next || reply.IsCompleted || token.IsCancellationRequested ||
                next.Status!=TaskStatus.RanToCompletion || string.IsNullOrWhiteSpace(next.Result) || next.Result.Length>2000)
                return false;
            cancel();
            return true;
        }
        internal void Push(string text) => phrases.Push(text,false);
        internal void Mute()
        {
            lock (gate) { if (disposed) return; }
            try { if (!Token.IsCancellationRequested) stop.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        internal async Task<bool> Finish(string complete)
        {
            try {
                if (complete==null) Mute();
                else phrases.Push(complete,true);
                await phrases.Complete;
                Speaker sp;
                lock (gate) sp=player;
                if (sp!=null) await Task.Run(sp.Finish,Token);
                return true;
            } catch (Exception) { return Token.IsCancellationRequested; }
            finally {
                Mute();
                Speaker sp;
                bool disposeStop=false;
                lock (gate) {
                    sp=player;
                    player=null;
                    if (!disposed) {
                        disposed=true;
                        disposeStop=true;
                    }
                }
                sp?.Dispose();
                if (disposeStop) stop.Dispose();
            }
        }
    }
}
