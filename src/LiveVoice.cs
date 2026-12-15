using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // A single pending recognition can overlap the pause. A later word invalidates
    // the preview, so only the final complete utterance ever reaches the model.
    internal sealed class LiveTranscript
    {
        readonly Func<byte[],string> decode;
        readonly Action<string> display;
        readonly CancellationToken token;
        Task<string> preview=Task.FromResult("");
        int last=-1;
        internal int FinalWord;
        internal bool Available => preview.IsCompleted;

        internal LiveTranscript(Func<byte[],string> decode,Action<string> display,CancellationToken token)
        {
            this.decode=decode;
            this.display=display;
            this.token=token;
        }

        internal void Start(byte[] wave,int word)
        {
            if (!Available || last==word) return;
            last=word;
            preview=Task.Run(()=>{
                try {
                    var text=decode(wave);
                    if (text.Length>0 && !token.IsCancellationRequested) display(text);
                    return text;
                } catch (Exception) {return "";} // A preview failure is retried with the final audio.
            },token);
        }

        internal async Task<string> Finish(byte[] wave)
        {
            string text=await preview;
            token.ThrowIfCancellationRequested();
            return last==FinalWord && !string.IsNullOrWhiteSpace(text) ? text : await Task.Run(()=>decode(wave),token);
        }
    }

    internal sealed class LiveSpeech
    {
        readonly Action<string> play;
        readonly Action started;
        readonly CancellationToken token;
        int sent;
        bool code,speaking;
        internal Task Complete {get;private set;}=Task.CompletedTask;

        internal LiveSpeech(Action<string> play,Action started,CancellationToken token)
        {
            this.play=play;
            this.started=started;
            this.token=token;
        }

        // Called on the dispatcher, only with visible answer text from ReplyStream.
        internal void Push(string answer,bool done)
        {
            if (code || token.IsCancellationRequested || sent>=8192 || answer.Length<=sent) return;
            int end=Math.Min(8192,answer.Length);
            int fence=answer.IndexOf("\u0060\u0060\u0060",sent,StringComparison.Ordinal);
            if (fence>=0) { end=fence; code=true; }
            int cut=done || code ? end : sent;
            if (!done && !code) {
                for (int i=sent+1;i<end;i++) {
                    if (!char.IsWhiteSpace(answer[i])) continue;
                    bool breath=i-sent>=(sent==0 ? 12 : 28) && ",;:".IndexOf(answer[i-1])>=0;
                    if (answer[i]=='\n' || ".?!。！？".IndexOf(answer[i-1])>=0 || breath ||
                        i-sent>=(sent==0 ? 38 : 160)) { cut=i+1; break; }
                }
            }
            if (cut<=sent) return;
            string part=answer.Substring(sent,cut-sent).Trim();
            sent=cut;
            if (part.Length==0) return;
            if (!speaking) { speaking=true; started(); }
            var previous=Complete;
            Complete=Task.Run(async ()=>{
                await previous.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                play(part);
            });
        }
    }
}
