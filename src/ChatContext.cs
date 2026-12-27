using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // A request-local view of one chat. Rebuild from the original turns on each
    // send so an old detail can become relevant again. Never read project files,
    // hidden reasoning, other chats or personal notes to build excerpts.
    internal sealed class ChatContext
    {
        readonly int capacity;
        readonly string format,question;
        internal int Shortened { get; private set; }

        internal ChatContext(int context,string creationFormat=null,string question=null)
        {
            capacity=context;
            format=creationFormat;
            this.question=question;
        }

        // Used to select candidates. A local worker checks the actual template
        // and tokenizer before prefill. A remote endpoint may count differently.
        static long Estimate(string text) => (Encoding.UTF8.GetByteCount(text)+2L)/3;
        static long Cost(Turn t) => Cost(t,null);
        static long Cost(Turn t,Func<Attachment,int?> imageTokens)
        {
            long total=10+Estimate(t.Text)+t.Calls.Sum(c=>12+Estimate(c.Name)+Estimate(c.Arguments));
            // Only the current local worker knows how many tokens a picture used.
            foreach (var file in t.Files) {
                int? count=imageTokens?.Invoke(file);
                total+=count>0 ? count.Value : 1024;
            }
            return total;
        }

        sealed class Exchange
        {
            internal readonly List<Turn> Turns=new List<Turn>();
            internal long Size;
            internal bool Required;
            internal Turn Prompt => Turns[0];
            internal Turn Answer => Turns[Turns.Count-1];
            internal bool Plain => Turns.Count==2 && Answer.Role=="assistant" &&
                Turns.All(t=>t.Files.Count==0 && t.Calls.Count==0) && Answer.Notice==null &&
                !string.IsNullOrWhiteSpace(Answer.Text);

            internal bool HasSource(string format)
            {
                // An import or editor save can link to a file while keeping its
                // contents private. A receipt must never displace the draft.
                if (!Plain || ChatWindow.IsKeepRequest(Prompt.Text) ||
                    (Answer.Text==ChatWindow.DocumentEditReceipt && Prompt.Text.StartsWith("Save my edits to ",StringComparison.Ordinal)))
                    return false;
                bool saved=string.Equals(Path.GetExtension(Answer.Creation),format,StringComparison.OrdinalIgnoreCase);
                if (!saved && (Answer.CreationFormat!=format || Answer.FileStatus!=null)) return false;
                return (saved && Creations.IsScript(format)) || !string.IsNullOrWhiteSpace(Creations.Source(Answer.Text,format));
            }
        }

        // Never separate tool results from their calls. An edit also needs the
        // last complete source, even when several unrelated turns followed it.
        List<Exchange> Group(IList<Turn> history, Func<Attachment,int?> imageTokens)
        {
            var groups=new List<Exchange>();
            foreach (var turn in history) {
                if (turn.Role=="user") groups.Add(new Exchange());
                var group=groups[groups.Count-1];
                group.Turns.Add(turn);
                group.Size+=Cost(turn,imageTokens);
            }
            groups.Last().Required=true;
            if (format!=null) {
                var project=groups.LastOrDefault(g=>g.HasSource(format));
                if (project!=null) project.Required=true;
            }
            return groups;
        }

        static readonly Regex Word=new Regex(@"[\p{L}\p{Nd}_-]{3,}",RegexOptions.CultureInvariant);
        static readonly Regex Instruction=new Regex(@"\b(always|never|remember|prefer|instead|correction|must|do not)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        // Select verbatim passages, retaining their original roles and order.
        // Favor the opening brief, explicit preferences, and matches to this
        // question. Never splice old generated code into a newer file.
        static string Passage(string text,HashSet<string> query,int max,out int score)
        {
            int at=0,longest=0;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Word.Matches(text)) {
                if (!query.Contains(match.Value) || !seen.Add(match.Value)) continue;
                // If we have to clip, prefer a specific term over an early
                // match on a short word like "the".
                if (match.Length>longest) { at=match.Index; longest=match.Length; }
            }
            score=seen.Count;
            if (text.Length<=max) return text;
            int start=Math.Min(text.Length-max,Math.Max(0,at-max/3));
            int end=start+max;
            if (start>0 && char.IsLowSurrogate(text[start])) start--;
            if (end<text.Length && char.IsLowSurrogate(text[end])) end++;
            return (start==0 ? "" : "…")+text.Substring(start,end-start)+(end==text.Length ? "" : "…");
        }

        IList<Turn> Select(List<Exchange> groups,long allowance,out int shortened)
        {
            var keep=new Dictionary<Exchange,List<Turn>>();
            foreach (var group in groups.Where(g=>g.Required)) {
                keep.Add(group,group.Turns);
                allowance-=group.Size;
            }
            long notes=Math.Max(0,allowance/4);
            for (int i=groups.Count-2;i>=0;i--) {
                var group=groups[i];
                if (group.Required) continue;
                if (group.Size>allowance-notes) break;
                keep.Add(group,group.Turns);
                allowance-=group.Size;
            }
            if (allowance>=32) {
                var query=new HashSet<string>(Word.Matches(question ?? groups.Last().Prompt.Text).Cast<Match>()
                    .Select(m=>m.Value),StringComparer.OrdinalIgnoreCase);
                var candidates=new List<(int score,int index,List<Turn> turns)>();
                int excerpt=(int)Math.Min(360,Math.Max(36,allowance-32));
                for (int i=0;i<groups.Count-1;i++) {
                    var group=groups[i];
                    if (!group.Plain || keep.ContainsKey(group)) continue;
                    var user=Passage(group.Prompt.Text,query,excerpt,out int matches);
                    int score=(i==0 ? 5 : 0)+(Instruction.IsMatch(user) ? 4 : 0)+matches*3;
                    string answer;
                    if (group.Answer.Creation!=null || group.Answer.CreationFormat!=null)
                        answer="[Earlier file omitted]";
                    else {
                        answer=Passage(group.Answer.Text,query,excerpt,out int replyMatches);
                        score+=replyMatches;
                    }
                    var pair=new List<Turn> {new Turn("user","[Earlier chat] "+user),new Turn("assistant",answer)};
                    candidates.Add((score,i,pair));
                }
                var ranked=candidates.OrderByDescending(c=>c.score).ThenByDescending(c=>c.index).ToArray();
                foreach (var item in ranked) {
                    var size=item.turns.Sum(Cost);
                    if (size>allowance) continue;
                    keep.Add(groups[item.index],item.turns);
                    allowance-=size;
                    if (allowance<32) break;
                }
                // Spend spare room on the complete user instructions. Do this
                // after selection so a long brief cannot crowd out other facts.
                foreach (var item in ranked) {
                    var group=groups[item.index];
                    if (!keep.ContainsKey(group) || group.Prompt.Text.Length<=excerpt) continue;
                    var prompt=item.turns[0];
                    var full="[Earlier chat] "+group.Prompt.Text;
                    long extra=Estimate(full)-Estimate(prompt.Text);
                    if (extra>allowance) continue;
                    prompt.Text=full;
                    allowance-=extra;
                }
            }
            shortened=groups.Count-keep.Count(p=>p.Key.Turns==p.Value);
            return groups.Where(keep.ContainsKey).SelectMany(g=>keep[g]).ToArray();
        }

        // Local measurement also prepares the exact IDs that Generate will use.
        // Recheck a smaller selection if an estimate was optimistic.
        internal IList<Turn> Prepare(IList<Turn> history,int reply,Generation opt,
            Func<IList<Turn>,int> measure=null,IList<Turn> rejected=null,Func<Attachment,int?> imageTokens=null)
        {
            Shortened=0;
            if (opt.Raw || history.Count<3 || history[0].Role!="user") {
                measure?.Invoke(history);
                return history;
            }
            var groups=Group(history,imageTokens);
            long overhead=16+Estimate(opt.SystemPrompt)+(opt.Structured ? Estimate(opt.SchemaText) : 0)+Estimate(opt.ToolText);
            long estimate=overhead+groups.Sum(g=>g.Size);
            int trigger=Math.Min((int)(capacity*.8),capacity-Math.Min(reply,capacity/2));
            long target=Math.Min((long)(capacity*.6),trigger*9L/10);
            if (rejected!=null) {
                // For a server that rejected our estimate, keep a smaller set
                // of relevant excerpts alongside the mandatory messages.
                target=Math.Min(target,(overhead+rejected.Sum(Cost))/4);
            } else {
                long total=measure!=null && estimate<=capacity*2L ? measure(history) : estimate;
                if (total<=trigger) return history;
                if (total>estimate) target=target*estimate/total;
            }
            long required=overhead+groups.Where(g=>g.Required).Sum(g=>g.Size);
            for (int attempt=0;;attempt++) {
                var view=Select(groups,target-overhead,out int shortened);
                Shortened=shortened;
                if (measure==null || measure(view)<=trigger || target<=required) return view;
                target=attempt==0 ? (target+required)/2 : required;
            }
        }
    }
}
