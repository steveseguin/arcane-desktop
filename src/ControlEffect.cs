using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Dispatch tells us input was sent. Only a subsequent observation can
    // describe the visible effect. This code cannot issue another input.
    internal sealed class ActivationEffect
    {
        const RegexOptions English=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly Regex Failure=new Regex(
            @"\b(no|not|never|cannot|unable|unsuccessful|unsaved|unavailable|invalid|denied|refused|rejected|"+
            @"failed|failure|error|errors|problem|cancelled|canceled|expired|timeout|conflict|warning|required|"+
            @"incomplete|pending|retry|try again|timed out|[a-z]+n['’]t)\b",English);
        readonly ObservationSession session;
        readonly ObservedControl target;
        readonly IReadOnlyList<ObservedControl> before;
        readonly HashSet<string> prior;
        readonly string document,origin;
        readonly int revision;
        string destination;
        ObservedControl[] facts=Array.Empty<ObservedControl>();
        internal ObservedControl Proof {get; private set;}
        internal bool Blocked {get; private set;}=true;
        internal string Message {get; private set;}="Could not confirm a change. Check the target before trying again.";

        static string Key(string name) => Regex.Replace(name.Trim(),@"\s+"," ");
        static bool Notice(ObservedControl n) => n.Role=="status" || n.Role=="alert";
        static bool Relevant(ObservedControl n) => Notice(n) || n.Role=="heading" || NavigationChoices.Candidate(n);
        // Replacing a DOM node with an identical one is not visible progress.
        static IEnumerable<object> Visible(IEnumerable<ObservedControl> scene) =>
            scene.Where(Relevant).Select(n=>new {n.Role,Name=Key(n.Name).ToUpperInvariant(),n.Checked,n.Selected,
                n.Disabled,n.Actionable,n.Follow});
        static bool SameLabel(string a,string b) => string.Equals(Key(a),Key(b),StringComparison.OrdinalIgnoreCase);
        internal static bool Negative(ObservedControl n) => Notice(n) && Failure.IsMatch(n.Name);
        bool Fresh(ObservedControl n) => !string.IsNullOrWhiteSpace(n.Name) && !prior.Contains(Key(n.Name));

        internal ActivationEffect(ObservationSession session,ObservedControl target)
        {
            this.session=session;
            this.target=target;
            before=session.CurrentScene;
            prior=new HashSet<string>(before.Select(n=>Key(n.Name)),StringComparer.OrdinalIgnoreCase);
            document=session.Document;
            origin=session.Origin;
            revision=session.Revision;
        }

        // A generic message like "Ready" or a newly visible heading needs
        // interpretation. Only skip the final model call for a narrow match.
        bool MatchesAction(ObservedControl item)
        {
            if (item.Role=="button" || item.Selected==true) return true;
            if (item.Role=="status") {
                // Bind the requested result to a typed output, not to any new
                // number on the page (e.g. a cart count or an unrelated price).
                var calculation=Regex.Match(Key(target.Name),@"^(?:calculate|estimate|compute) (price|cost|total|amount|fee|tax|payment)$",English);
                if (calculation.Success && Regex.IsMatch(Key(item.Name),
                    @"^(?:[\p{L} -]+ )?(?:"+calculation.Groups[1].Value+@"|total)[: ]+[\p{Sc}]?\d[\d,.]*(?: [A-Z]{3})?$",English)) return true;
                var preview=Regex.Match(Key(target.Name),@"^preview (.+)$",English);
                if (preview.Success && Regex.IsMatch(Key(item.Name),
                    @"^(?:now )?previewing (?:.* )?"+Regex.Escape(preview.Groups[1].Value)+@"[.!]?$",English)) return true;
            }
            var action=Regex.Match(Key(target.Name),@"^(save|apply|update|submit|send|publish|delete)(?: (.+))?$",English);
            if (!action.Success) return false;
            string verb=action.Groups[1].Value.ToLowerInvariant();
            string past=verb=="apply"?"applied":verb=="send"?"sent":verb=="submit"?"submitted":
                verb.EndsWith("e",StringComparison.Ordinal)?verb+"d":verb+"ed";
            var result=Regex.Match(Key(item.Name),@"^(?:(.+?) )?(?:successfully )?"+past+@"(?: successfully)?[.!]?$",English);
            if (!result.Success) return false;
            string subject=action.Groups[2].Value;
            return subject.Length==0 ? !result.Groups[1].Success :
                Regex.IsMatch(result.Groups[1].Value,@"(?:^| )"+Regex.Escape(subject)+"$",English);
        }

        bool Direct(ObservedControl row)
        {
            if (document!=session.Document || row.Id!=target.Id || row.Role!=target.Role || row.Disabled) return false;
            if (target.Selected==false && row.Selected==true && row.Name==target.Name)
                return row.Role=="radio" || row.Role=="tab" || row.Role=="listitem" || row.Role=="treeitem";
            // A new Undo label must belong to the exact button we pressed,
            // and retain a subject from its original caption.
            if (row.Role!="button" || !Fresh(row) || !row.Name.StartsWith("Undo ",StringComparison.OrdinalIgnoreCase) ||
                target.Name.StartsWith("Undo ",StringComparison.OrdinalIgnoreCase)) return false;
            var original=Key(target.Name).Split(' ');
            var undo=Key(row.Name).Split(' ');
            if (original.Length<2 || undo.Length<2 || original[1].Length<3 || !SameLabel(original[1],undo[1])) return false;
            // Require the whole subject. A trailing inflection can change,
            // as with "archived" and "archiving", but a shared verb alone
            // or two different record numbers do not identify the item.
            if (original.Length!=undo.Length) return false;
            for (int i=2;i<original.Length;i++) {
                if (SameLabel(original[i],undo[i])) continue;
                if (i!=original.Length-1 || !Regex.IsMatch(original[i],@"^[a-z]{5,}ed$",English) ||
                    !Regex.IsMatch(undo[i],"^"+Regex.Escape(original[i].Substring(0,original[i].Length-2))+"(ing|ion)$",English)) return false;
            }
            return true;
        }

        ObservedControl[] Candidates(IReadOnlyList<ObservedControl> scene)
        {
            var unique=scene.GroupBy(n=>Key(n.Name),StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()==1).Select(g=>g.First());
            return unique.Where(n=>!n.Disabled && NavigationChoices.ShareLabel(n.Name) && !Failure.IsMatch(n.Name) &&
                (Direct(n) || (n.Role=="status" || n.Role=="heading") && Fresh(n))).ToArray();
        }

        bool Conflict(IReadOnlyList<ObservedControl> scene)
        {
            var notices=scene.Where(n=>Notice(n) && Fresh(n)).ToArray();
            return notices.Length>1 || notices.Any(n=>n.Role=="alert" || Negative(n) ||
                !NavigationChoices.ShareLabel(n.Name) || n.Disabled) ||
                scene.Any(n=>n.Role=="heading" && Fresh(n) && Failure.IsMatch(n.Name));
        }

        // Check the cited row again if planning or reading the other app has
        // intervened. A stale notification cannot justify a later "done".
        internal bool Supports(ObservedControl row,IReadOnlyList<ObservedControl> scene) =>
            !Blocked && row!=null && destination==session.Document && origin==session.Origin &&
            !NavigationChoices.Busy(scene) && !Conflict(scene) &&
            facts.Any(n=>n.SameObservation(row)) && Candidates(scene).Any(n=>n.SameObservation(row));

        internal async Task CheckAsync(NavigationReport report,Action verify,CancellationToken token,Func<bool> pause)
        {
            ObservedControl[] pending=null;
            for (int attempt=0;;attempt++) {
                if (pause?.Invoke()==true) return;
                if (session.Origin!=origin || destination!=null && destination!=session.Document) {
                    Message="The target changed. Check the new screen.";
                    return;
                }
                if (document!=session.Document) destination=session.Document;
                var scene=report.Scene;
                if (Conflict(scene)) {
                    Message="The target reported a problem or conflicting messages. Check the result before continuing.";
                    return;
                }
                bool opening=session.WindowLayers && (session.Revision==revision || scene.Count==0);
                bool changed=document!=session.Document || !Visible(before).SequenceEqual(Visible(scene));
                bool waiting=opening || !changed || scene.Count==0 || NavigationChoices.Busy(scene);
                var next=waiting?null:Candidates(scene);
                // Optimistic responses may revert to a failure. Re-read the
                // same evidence after a quiet interval, including its identity.
                if (next!=null && (next.Length==0 || pending!=null && next.Length==pending.Length &&
                    next.Select((n,i)=>n.SameObservation(pending[i])).All(same=>same))) {
                    facts=next;
                    destination=session.Document;
                    Blocked=false;
                    var matches=facts.Where(MatchesAction).Take(2).ToList();
                    if (matches.Count==1) Proof=matches[0];
                    var item=Proof ?? (facts.Length==1 ? facts[0] : null);
                    Message=item==null ? "Controls changed. Check the result." :
                        item.Selected==true ? "Selected “"+item.Name+"”." :
                        "Target shows "+item.Role+" “"+item.Name+"”. Check the result.";
                    return;
                }
                if (attempt>=4 || !session.Browser && !session.WindowLayers && !changed && attempt>=2) return;
                pending=next;
                await Task.Delay(waiting ? 60<<attempt : 250,token);
                verify();
                report.Scene=await session.SceneAsync(token);
                token.ThrowIfCancellationRequested();
                verify();
            }
        }

    }
}
