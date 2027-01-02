using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class NoWords : IOException
    {
        internal readonly bool Overlap;
        internal NoWords(bool overlap=false) : base(overlap ? "The reply was muted. Please repeat your question. Nothing was sent." :
            "I didn\u2019t catch that. Try again closer to the microphone.") { Overlap=overlap; }
    }

    // Stabilizes incremental partial hypotheses via local agreement.
    // Words confirmed by two consecutive hypotheses are committed monotonically
    // so live drafts never flicker backwards, and sliding windows past 6s merge
    // seamlessly onto the committed prefix.
    internal sealed class PartialStabilizer
    {
        readonly List<string> committed=new List<string>();
        string[] previous;
        string lastEmitted="";

        internal string Committed => string.Join(" ",committed);
        internal int CommittedCount => committed.Count;

        static string[] SplitWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
            return Regex.Split(text.Trim(),@"\s+").Where(w=>w.Length>0).ToArray();
        }

        static string NormalizeWord(string word) =>
            Regex.Replace((word ?? "").Replace('\u2019','\'').ToLowerInvariant(),@"^[^\p{L}\p{N}']+|[^\p{L}\p{N}']+$","");

        static bool SameWord(string a,string b)
        {
            string na=NormalizeWord(a),nb=NormalizeWord(b);
            return na.Length>0 ? na==nb : string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        }

        internal string Update(string hypothesis,bool sliding=false)
        {
            var words=SplitWords(hypothesis);
            if (words.Length==0) return null;
            if (previous==null) {
                previous=words;
                string first=string.Join(" ",words);
                lastEmitted=first;
                return first;
            }
            if (sliding && committed.Count>0) {
                words=MergeSliding(words);
            }
            int limit=Math.Min(previous.Length,words.Length);
            int agreed=0;
            while (agreed<limit && SameWord(previous[agreed],words[agreed])) agreed++;
            if (agreed>committed.Count) {
                committed.Clear();
                for (int i=0;i<agreed;i++) committed.Add(words[i]);
            }
            previous=words;
            string merged;
            if (words.Length<=committed.Count) {
                merged=string.Join(" ",committed);
            } else {
                var combined=new List<string>(words.Length);
                combined.AddRange(committed);
                for (int i=committed.Count;i<words.Length;i++) combined.Add(words[i]);
                merged=string.Join(" ",combined);
            }
            if (string.Equals(merged,lastEmitted,StringComparison.Ordinal)) return null;
            lastEmitted=merged;
            return merged;
        }

        string[] MergeSliding(string[] windowWords)
        {
            // Find the longest suffix of committed that matches a prefix of windowWords.
            int maxOverlap=Math.Min(committed.Count,windowWords.Length);
            int bestOverlap=0;
            for (int len=maxOverlap;len>=1;len--) {
                bool match=true;
                for (int i=0;i<len;i++) {
                    if (!SameWord(committed[committed.Count-len+i],windowWords[i])) { match=false; break; }
                }
                if (match) { bestOverlap=len; break; }
            }
            if (bestOverlap==0) {
                // Also try matching the tail of previous (including uncommitted words).
                int prevMax=Math.Min(previous.Length,windowWords.Length);
                for (int len=prevMax;len>=1;len--) {
                    bool match=true;
                    for (int i=0;i<len;i++) {
                        if (!SameWord(previous[previous.Length-len+i],windowWords[i])) { match=false; break; }
                    }
                    if (match) {
                        var keep=new List<string>(previous.Length-len+windowWords.Length);
                        for (int i=0;i<previous.Length-len;i++) keep.Add(previous[i]);
                        keep.AddRange(windowWords);
                        return keep.ToArray();
                    }
                }
            }
            var result=new List<string>(committed.Count+windowWords.Length-bestOverlap);
            result.AddRange(committed);
            for (int i=bestOverlap;i<windowWords.Length;i++) result.Add(windowWords[i]);
            return result.ToArray();
        }
    }

    // Live packs stream each frame once. Legacy packs may reuse a complete
    // preview after a pause. Only final text can leave the microphone session.
    internal sealed class LiveTranscript
    {
        readonly Func<byte[],string> decode;
        readonly Action<string> display;
        readonly CancellationToken token;
        readonly PartialStabilizer stabilizer=new PartialStabilizer();
        readonly List<int> previewLatencies=new List<int>();
        Task<string> preview=Task.FromResult("");
        int last=-1;
        int previewWord=-1;
        bool previewSliding;
        int lastPreviewMs;
        string shown;
        internal int FinalWord;
        internal bool Available => preview.IsCompleted;
        internal string CommittedPrefix => stabilizer.Committed;
        internal int LastPreviewMs => Volatile.Read(ref lastPreviewMs);
        internal byte[] FinalWave;
        internal Action Captured;
        internal VoiceLatency Latency;
        internal bool Overlap;
        readonly SpeechPack pack;
        readonly BlockingCollection<byte[]> frames;
        readonly Queue<byte[]> lead;
        Task<string> reader;
        internal bool Streaming => pack!=null;
        // Offline Cohere packs can decode a snapshot during a short pause.
        internal bool AfterPause;

        internal LiveTranscript(SpeechPack pack,Action<string> display,CancellationToken token)
        {
            if (!pack.Streaming) throw new ArgumentException("Choose a streaming recognizer.");
            this.pack=pack;
            this.display=display;
            this.token=token;
            frames=new BlockingCollection<byte[]>(5000/Microphone.LiveMs);
            lead=new Queue<byte[]>();
        }

        // Capture never waits on model loading, the decoder or the dispatcher.
        // Keep up to 400 ms of onset. While cancelling a speaker, preserve
        // 800 ms of cleaned audio for quiet initial words during double-talk.
        internal void Push(byte[] pcm,bool confirmed,bool overlap=false,byte[] onset=null)
        {
            if (!Streaming) throw new InvalidOperationException("Not a streaming transcript.");
            if (pcm==null) throw new ArgumentNullException(nameof(pcm));
            if (reader!=null && reader.IsCompleted) reader.GetAwaiter().GetResult();
            lead.Enqueue((byte[])pcm.Clone());
            if (!confirmed) {
                while (lead.Count>(overlap ? 800 : 400)/Microphone.LiveMs) lead.Dequeue();
                return;
            }
            while (lead.Count!=0) {
                var frame=lead.Dequeue();
                if (onset!=null && (lead.Count+1)*frame.Length<=onset.Length)
                    Buffer.BlockCopy(onset,onset.Length-(lead.Count+1)*frame.Length,frame,0,frame.Length);
                if (!frames.TryAdd(frame))
                    throw new IOException("Speech recognition fell behind. Try a smaller microphone model.");
            }
        }

        string ReadStream()
        {
            bool final=false;
            string text="";
            // Keep references to at most two seconds of already cloned PCM.
            // Only a one-word pause during playback needs a second look.
            var shortTurn=new List<byte[]>();
            IEnumerable<byte[]> Input() {
                yield return new[]{(byte)'B'};
                foreach (var block in frames.GetConsumingEnumerable(token)) {
                    if (shortTurn!=null && shortTurn.Count*Microphone.LiveMs>=2000) shortTurn=null;
                    shortTurn?.Add(block);
                    yield return block;
                }
                final=true;
                text=null; // A missing final response must never commit a preview.
                yield return new[]{Overlap ? (byte)'I' : (byte)'F'};
            }
            pack.Run(Input(),block=>{
                text=Encoding.UTF8.GetString(block).Trim();
                if (!final && !token.IsCancellationRequested) display(text);
            },token);
            if (Overlap && AmbiguousPause(text,shortTurn)) return "";
            return text;
        }

        // Echo cancellation can hide the first word of "don't pause". Two
        // distinct voiced bursts make a one-word "pause" unsafe to accept.
        // This only asks for a repeat and never constructs a command.
        internal static bool AmbiguousPause(string text,List<byte[]> frames)
        {
            if (frames==null || !CheckIn.Clean(text).Equals("pause",StringComparison.OrdinalIgnoreCase)) return false;
            var power=new long[frames.Count];
            long peak=0;
            for (int i=0;i<frames.Count;i++) {
                var block=frames[i];
                if (block==null || block.Length<2) continue;
                long sum=0;
                for (int n=0;n<block.Length;n+=2) {
                    int sample=BitConverter.ToInt16(block,n);
                    sum+=sample*sample;
                }
                power[i]=sum/(block.Length/2);
                peak=Math.Max(peak,power[i]);
            }
            // Require two 80 ms bursts separated by at least 80 ms below
            // one third of peak RMS. Ignore quieter pre-roll echo and
            // keep the microphone's usual noise floor.
            long threshold=Math.Max(350*350,peak/9);
            int loud=0,quiet=0;
            bool voice=false,gap=false;
            foreach (long frame in power) {
                if (frame<threshold) {
                    loud=0;
                    if (++quiet*Microphone.LiveMs>=80 && voice) gap=true;
                } else {
                    quiet=0;
                    if (++loud*Microphone.LiveMs<80) continue;
                    if (gap) return true;
                    voice=true;
                }
            }
            return false;
        }

        internal async Task<string> Listen(Func<bool?> capture)
        {
            if (Streaming) reader=Task.Run((Func<string>)ReadStream,token);
            bool? heard=null;
            string result=null;
            Exception captureError=null;
            try {
                heard=await Task.Run(capture,token).ConfigureAwait(false);
                if (heard==true) Captured?.Invoke();
            } catch (Exception ex) {
                captureError=ex;
                throw;
            } finally {
                if (Streaming) {
                    frames.CompleteAdding();
                    try {
                        result=await reader.ConfigureAwait(false);
                    } catch (Exception) when (captureError!=null && !token.IsCancellationRequested) {
                        // Preserve the capture failure while observing the reader task fault.
                    } finally { frames.Dispose(); }
                }
            }
            token.ThrowIfCancellationRequested();
            if (!heard.HasValue) return null; // Opted-in guide tip.
            if (!heard.Value) throw new IOException("Listening paused. Start again when you\u2019re ready.");
            if (!Streaming) result=await Finish(FinalWave).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(result) || Overlap && RepeatAfterOverlap(result)) throw new NoWords(Overlap);
            Latency?.Recognized();
            return result;
        }

        // A detector can mute playback reliably even when the recognizer loses
        // the first word. Never guess the missing verb or send a short fragment
        // as the user's next request. A fresh turn after playback is unrestricted.
        internal static bool RepeatAfterOverlap(string text)
        {
            if (CheckIn.Quiet(text) || CheckIn.End(text) || CheckIn.Aside(text)) return false;
            string words=CheckIn.Clean(text);
            if (words.Length>0 && Regex.IsMatch(words,@"\b(?:talking|listening|speaking|reading)(?:,? please)?$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return true;
            // Overlap can change "switch" into "which" or "switched".
            // These short fragments are never permission to switch.
            if (Regex.IsMatch(words,@"^(?:(?:to|please|i|we|you|he|she|it|they|let's) )?(?:which|switched) to \S+(?: \S+){0,3}$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return true;
            // A clipped local request can acquire a modifier ("list of ... projects").
            // During overlap, ask again instead of passing it to the chat model.
            if (Regex.IsMatch(words,@"^(?:please )?list (?:of )?\S+(?: \S+)? projects?$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return true;
            // During playback an echo or a damaged "please" can add a word
            // or two before a project command. Never act on a guessed prefix
            // or forward a possible local project name as a new question.
            int space=words.IndexOf(' ');
            for (int n=0;n<2 && space>=0;n++) {
                string rest=words.Substring(space+1);
                // Two framing words can be an ordinary question, such as
                // "Should I switch to Python?" Keep that distinction.
                if (CheckIn.ListProjects(rest) || CheckIn.Needs(rest) || (n==0 && CheckIn.Switch(rest))) return true;
                space=words.IndexOf(' ',space+1);
            }
            // Limit the short-phrase rule to space-delimited scripts. Do not
            // turn a complete unsegmented sentence into a one-word fragment.
            return !Regex.IsMatch(words,@"[\u0e00-\u0eff\u3040-\u30ff\u3400-\u9fff]") &&
                Regex.Matches(words,@"[\p{L}\p{N}]+(?:['\u2019][\p{L}\p{N}]+)*").Count<=3;
        }

        internal LiveTranscript(Func<byte[],string> decode,Action<string> display,CancellationToken token)
        {
            this.decode=decode;
            this.display=display;
            this.token=token;
        }

        internal void DiscardPreview()
        {
            if (last>=0) previewWord=-1;
            last=-1;
        }

        // Poll from the capture loop, never from a late worker callback.
        // In-flight speech snapshots may update the display but cannot be
        // reused for a final, even if the next frame starts a pause.
        internal void ShowPreview(int word)
        {
            if (previewWord<0 || preview.Status!=TaskStatus.RanToCompletion || token.IsCancellationRequested) return;
            int age=(word-previewWord)*Microphone.LiveMs;
            bool sliding=previewSliding;
            previewWord=-1;
            previewSliding=false;
            string text=preview.Result;
            int maxAge=Math.Min(1600,Math.Max(800,LastPreviewMs+400));
            if (age>maxAge || string.IsNullOrWhiteSpace(text)) return;
            string stable=stabilizer.Update(text,sliding);
            if (string.IsNullOrWhiteSpace(stable) || stable==shown) return;
            shown=stable;
            display(stable.TrimEnd('.','\u2026',' ')+"\u2026");
        }

        // Adapt spacing between display-only previews to observed decode time
        // so the single offline worker pipe stays free for pause speculation.
        internal int NextPreviewFrames(int frameMs)
        {
            int observed=LastPreviewMs;
            int intervalMs=Math.Max(640,Math.Min(1600,observed*2+200));
            return Math.Max(16,(intervalMs+frameMs-1)/frameMs);
        }

        internal int PreviewP90Ms()
        {
            lock (previewLatencies) {
                if (previewLatencies.Count==0) return 0;
                var sorted=previewLatencies.OrderBy(v=>v).ToArray();
                int idx=Math.Min(sorted.Length-1,(int)Math.Ceiling(sorted.Length*0.9)-1);
                return sorted[idx];
            }
        }

        // Only a reusable pause decode may shorten the wait. Cohere adds
        // punctuation even to some fragments, so retain the normal grace
        // period on short answers and when a sentence sounds unfinished.
        internal bool CompleteSentence(int word)
        {
            if (last!=word || preview.Status!=TaskStatus.RanToCompletion || token.IsCancellationRequested) return false;
            string text=preview.Result;
            return !string.IsNullOrEmpty(text) && Regex.IsMatch(text,@"(?:\S+\s+){3}\S+[.!?\u3002\uFF01\uFF1F]$");
        }

        internal void Start(byte[] wave,int word,bool displayOnly=false,bool sliding=false)
        {
            if (!Available || last==word) return;
            last=displayOnly ? -1 : word;
            previewWord=word;
            previewSliding=sliding;
            preview=Task.Run(()=>{
                var watch=System.Diagnostics.Stopwatch.StartNew();
                try {
                    var text=decode(wave);
                    int elapsed=(int)watch.ElapsedMilliseconds;
                    Volatile.Write(ref lastPreviewMs,elapsed);
                    lock (previewLatencies) previewLatencies.Add(elapsed);
                    if (AfterPause) {
                        // A local action must always be recognized from the complete recording.
                        if (CheckIn.Quiet(text) || CheckIn.End(text) || CheckIn.Aside(text) || CheckIn.Switch(text)) return "";
                    } else if (!string.IsNullOrEmpty(text) && !token.IsCancellationRequested) display(text);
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
        readonly VoiceLatency timing;
        readonly CancellationToken token;
        int sent;
        bool code,speaking;
        internal Task Complete {get;private set;}=Task.CompletedTask;

        internal LiveSpeech(Action<string> play,Action started,CancellationToken token,VoiceLatency timing=null)
        {
            this.play=play;
            this.started=started;
            this.timing=timing;
            this.token=token;
        }

        // Start with a short group of words, keeping articles and prepositions
        // with what follows. Leave later chunks long enough for natural pacing.
        static readonly Regex Linker=new Regex(@"\b(?:a|an|the|and|but|or|of|to|with|for|from|on|in|if|that|this|your|our|is|are|can|will|not)$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        // Called on the dispatcher, only with visible answer text from ReplyStream.
        internal void Push(string answer,bool done)
        {
            if (answer==null || code || token.IsCancellationRequested || sent>=8192 || answer.Length<=sent) return;
            if (timing!=null && !speaking && !string.IsNullOrWhiteSpace(answer)) timing.Text();
            int end=Math.Min(8192,answer.Length);
            if (end==8192 && end<answer.Length && char.IsHighSurrogate(answer[end-1])) end--;
            int fence=answer.IndexOf("\u0060\u0060\u0060",sent,StringComparison.Ordinal);
            if (fence>=0) { end=fence; code=true; }
            int cut=done || code ? end : sent;
            if (!done && !code) {
                for (int i=sent+1;i<end;i++) {
                    if (!char.IsWhiteSpace(answer[i])) continue;
                    bool breath=i-sent>=(sent==0 ? 12 : 28) && ",;:".IndexOf(answer[i-1])>=0;
                    bool opening=sent==0 && i>=12 && (i>=28 || !Linker.IsMatch(answer.Substring(0,i)));
                    if (answer[i]=='\n' || ".?!\u3002\uFF01\uFF1F".IndexOf(answer[i-1])>=0 || breath ||
                        opening || i-sent>=160) { cut=i+1; break; }
                }
            }
            if (cut<=sent) return;
            string part=answer.Substring(sent,cut-sent).Trim();
            sent=cut;
            if (part.Length==0) return;
            if (!speaking) { speaking=true; timing?.Phrase(); started(); }
            var previous=Complete;
            Complete=Task.Run(async ()=>{
                await previous.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                play(part);
            });
        }
    }
}
