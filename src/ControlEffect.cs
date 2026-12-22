using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            @"incomplete|partial(?:ly)?|none|nothing|retry|try again|timed out|[a-z]+n['’]t)\b",English);
        static readonly Regex Receipt=new Regex(
            @"^(?:(.+?) )?(?:successfully )?(saved|applied|updated|submitted|sent|published|deleted)(?: successfully)?[.!]?$",English);
        static readonly Regex ActionName=new Regex(@"^(save|apply|update|submit|send|publish|delete)(?: (.+))?$",English);
        static readonly Regex Count=new Regex(@"(?<![\d/])\b(\d+)\s*(?:of|/|out of)\s*(\d+)\b(?!/)",English);
        readonly ObservationSession session;
        readonly ObservedControl target;
        readonly IReadOnlyList<ObservedControl> before;
        readonly HashSet<string> prior;
        readonly string document,origin,layer;
        readonly ObservedControl[] transport;
        readonly string transportVerb,transportSuffix;
        readonly int revision;
        string destination;
        ObservedControl[] facts=Array.Empty<ObservedControl>();
        internal ObservedControl Proof {get; private set;}
        internal string Outcome {get; private set;}="unconfirmed";
        internal bool Blocked => Outcome!="observed" && Outcome!="changed";
        internal bool TextProgress {get; private set;}
        internal bool PlaybackObserved {get; private set;}
        internal long CheckMs {get; private set;}
        internal string Message {get; private set;}="Could not confirm a change. Check the target before trying again.";

        static string Key(string name) => Regex.Replace(name.Trim(),@"\s+"," ");
        static bool Notice(ObservedControl n) => n.Role=="status" || n.Role=="alert";
        static bool Relevant(ObservedControl n) => Notice(n) || n.Role=="heading" || NavigationChoices.Candidate(n);
        // Replacing a DOM node with an identical one is not visible progress.
        static IEnumerable<object> Visible(IEnumerable<ObservedControl> scene) =>
            scene.Where(Relevant).Select(n=>new {n.Role,Name=Key(n.Name).ToUpperInvariant(),n.Checked,n.Selected,
                n.Disabled,n.Actionable,n.Follow});
        static IEnumerable<string> Text(IEnumerable<ObservedControl> scene) =>
            scene.Where(n=>(n.Role=="text" || n.Role=="statusbar") && !string.IsNullOrWhiteSpace(n.Name)).Select(n=>Key(n.Name));
        static bool SameLabel(string a,string b) => string.Equals(Key(a),Key(b),StringComparison.OrdinalIgnoreCase);

        // Quantities in receipts can describe a partial or empty operation.
        // Do not infer the result from the final verb, even for a model citation.
        static bool Incomplete(string name)
        {
            if (!Regex.IsMatch(name,@"\b(saved|applied|updated|submitted|sent|published|deleted|processed|completed|succeeded|changed|imported|exported|copied|synced|uploaded|delivered)\b",English))
                return false;
            if (Regex.IsMatch(name,@"(?:^|[\s:])(?:zero|0)(?:\s|$|[.!]$)",English))
                return true;
            foreach (Match match in Count.Matches(name)) {
                if (!int.TryParse(match.Groups[1].Value,out int a) || !int.TryParse(match.Groups[2].Value,out int b) ||
                    a==0 || a!=b) return true;
            }
            return false;
        }
        internal static bool Negative(ObservedControl n) =>
            (Notice(n) && Failure.IsMatch(n.Name)) || ((Notice(n) || n.Role=="heading") && Incomplete(n.Name));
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
            layer=session.Layer;
            if (!session.Browser && target.Role=="button") {
                var action=Regex.Match(target.Name,@"^(Play|Pause|Stop)(?= |$)",English);
                if (action.Success) {
                    transportVerb=action.Value.ToLowerInvariant();
                    transportSuffix=target.Name.Substring(action.Length);
                    transport=Transport(before,transportVerb=="play"?"stop":"play");
                    if (transport==null && transportVerb!="pause") transport=Transport(before,"pause");
                }
            }
        }

        // Adapt Cylon selection.playback to a single reviewed Windows click.
        // Confirm only a stable transition within one complete control group.
        internal string TransportReceipt => transportVerb=="play" ? "Play disabled and Stop enabled" :
            transportVerb=="pause" ? "Pause disabled and Play enabled" : "Stop disabled and Play and Pause enabled";

        ObservedControl[] Transport(IReadOnlyList<ObservedControl> scene,string disabledVerb)
        {
            var buttons=new List<ObservedControl>();
            foreach (string verb in new[]{"Play","Pause","Stop"}) {
                var matches=scene.Where(n=>n.Role=="button" && SameLabel(n.Name,verb+transportSuffix)).Take(2).ToArray();
                if (matches.Length!=1) return null;
                var button=matches[0];
                bool disabled=verb.ToLowerInvariant()==disabledVerb;
                if (button.Disabled!=disabled || button.Actionable==disabled || button.Checked!=null ||
                    button.Selected.HasValue || button.Follow) return null;
                buttons.Add(button);
            }
            return buttons.ToArray();
        }

        ObservedControl[] PlaybackChange(IReadOnlyList<ObservedControl> scene)
        {
            if (transport==null || document!=session.Document || layer!=session.Layer ||
                scene.Any(n=>n.Role=="alert" || Negative(n) ||
                    ((n.Role=="status" || n.Role=="heading" || (n.Role=="statusbar" || n.Role=="text") && Fresh(n)) &&
                        (Failure.IsMatch(n.Name) || Incomplete(n.Name))))) return null;
            var after=Transport(scene,transportVerb);
            return after!=null && after.Select((n,i)=>n.Id==transport[i].Id && n.Name==transport[i].Name).All(ok=>ok) ?
                after : null;
        }

        static string Past(string verb)
        {
            verb=verb.ToLowerInvariant();
            return verb=="apply"?"applied":verb=="send"?"sent":verb=="submit"?"submitted":
                verb.EndsWith("e",StringComparison.Ordinal)?verb+"d":verb+"ed";
        }

        // Only exact subjects and verbs can skip the final planner call.
        bool MatchesAction(ObservedControl item)
        {
            if (Direct(item)) return true;
            var action=ActionName.Match(Key(target.Name));
            var result=Receipt.Match(Key(item.Name));
            return action.Success && result.Success && !Regex.IsMatch(item.Name,@"\d") &&
                SameLabel(Past(action.Groups[1].Value),result.Groups[2].Value) &&
                SameLabel(action.Groups[2].Value,result.Groups[1].Value);
        }

        // A model can interpret a qualified result only if the extra subject
        // comes from the task. "Other profile saved" is not "Profile saved".
        bool Consistent(ObservedControl row,string task)
        {
            if (Direct(row)) return true;
            string name=Key(row.Name);
            bool InTask(string word) => Regex.IsMatch(task,@"\b"+Regex.Escape(word)+@"s?\b",English);
            var action=ActionName.Match(Key(target.Name));
            var result=Receipt.Match(name);
            if (action.Success && result.Success) {
                if (!SameLabel(Past(action.Groups[1].Value),result.Groups[2].Value)) return false;
                string subject=action.Groups[2].Value, actual=result.Groups[1].Value;
                var count=Count.Match(actual);
                if (count.Success && count.Index==0) {
                    actual=actual.Substring(count.Length).Trim();
                    // A service can process all of a smaller batch. Compare
                    // the stated total with an explicit quantity for this noun.
                    if (actual!="") {
                        var requested=Regex.Match(task,@"\b(\d+)\s+(?:selected\s+)?"+Regex.Escape(actual)+@"\b",English);
                        if (requested.Success && requested.Groups[1].Value!=count.Groups[2].Value) return false;
                    }
                }
                if (actual=="" || SameLabel(subject,actual)) return true;
                if (subject=="") return actual.Split(' ').All(InTask);
                if (!actual.EndsWith(" "+subject,StringComparison.OrdinalIgnoreCase)) return false;
                return actual.Substring(0,actual.Length-subject.Length-1).Split(' ').All(InTask);
            }
            var calculation=Regex.Match(Key(target.Name),@"^(?:calculate|estimate|compute) (.+)$",English);
            if (calculation.Success && Regex.IsMatch(name,@"\btotal\b",English)) {
                if (!Regex.IsMatch(calculation.Groups[1].Value,@"\b(price|cost|total|amount)\b",English)) return false;
                var prefix=Regex.Match(name,@"^(.+?) total\b",English);
                if (prefix.Success && !prefix.Groups[1].Value.Split(' ').All(InTask)) return false;
            }
            return true;
        }

        bool Direct(ObservedControl row)
        {
            if (document!=session.Document || row.Id!=target.Id || row.Role!=target.Role || row.Disabled) return false;
            if (target.Selected==false && row.Selected==true && row.Name==target.Name)
                return row.Role=="radio" || row.Role=="tab" || row.Role=="listitem" || row.Role=="treeitem" ||
                    row.Role=="option" && row.Actionable;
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
            // A details pane can echo the selected item in a heading.
            // Keep the exact ID-bound selection, never the duplicate heading.
            var labels=scene.ToLookup(n=>Key(n.Name),StringComparer.OrdinalIgnoreCase);
            return scene.Where(n=>!n.Disabled && NavigationChoices.ShareLabel(n.Name) && !Failure.IsMatch(n.Name) &&
                (n.Selected==true && Direct(n) || labels[Key(n.Name)].Count()==1 &&
                    (Direct(n) || (n.Role=="status" || n.Role=="heading") && Fresh(n)))).ToArray();
        }

        internal bool Conflict(IReadOnlyList<ObservedControl> scene)
        {
            var notices=scene.Where(n=>Notice(n) && Fresh(n)).ToArray();
            return notices.Length>1 || notices.Any(n=>n.Role=="alert" || Negative(n) ||
                !NavigationChoices.ShareLabel(n.Name) || n.Disabled) ||
                scene.Any(n=>n.Role=="heading" && Fresh(n) && (Failure.IsMatch(n.Name) || Negative(n)));
        }

        // Check the cited row again if planning or reading the other app has
        // intervened. A stale notification cannot justify a later "done".
        internal bool Supports(ObservedControl row,IReadOnlyList<ObservedControl> scene,string task) =>
            !Blocked && row!=null && destination==session.Document && origin==session.Origin &&
            !NavigationChoices.Busy(scene) && !Conflict(scene) &&
            (PlaybackObserved ? Proof.SameObservation(row) && PlaybackChange(scene)!=null :
                facts.Any(n=>n.SameObservation(row)) && Candidates(scene).Any(n=>n.SameObservation(row)) && Consistent(row,task));

        // Keep polling a quiet screen briefly. A disabled control or a busy
        // indicator warrants a longer wait. New messages can be optimistic,
        // so require the same result to survive a second observation.
        internal const int BusyMs=4000;
        const int QuietMs=1400, MessageMs=800;
        static bool Same(ObservedControl[] left,ObservedControl[] right) =>
            left!=null && left.Length==right.Length && left.Select((n,i)=>n.SameObservation(right[i])).All(x=>x);

        internal async Task CheckAsync(NavigationReport report,Action verify,CancellationToken token,Func<bool> pause)
        {
            var clock=Stopwatch.StartNew();
            try { await SettleAsync(report,verify,token,pause,clock); }
            finally { CheckMs=clock.ElapsedMilliseconds; }
        }

        async Task SettleAsync(NavigationReport report,Action verify,CancellationToken token,Func<bool> pause,Stopwatch clock)
        {
            ObservedControl[] pending=null;
            var controls=Visible(before).ToArray();
            var words=Text(before).ToArray();
            long since=0;
            int delay=50,budget=QuietMs;
            for (;;) {
                token.ThrowIfCancellationRequested();
                if (pause?.Invoke()==true) return;
                if (session.Origin!=origin || destination!=null && destination!=session.Document) {
                    Outcome="scope";
                    Message="The target changed. Check the new screen.";
                    return;
                }
                if (document!=session.Document) destination=session.Document;
                var scene=report.Scene;
                if (Conflict(scene)) {
                    Outcome="rejected";
                    Message="The target reported a problem or conflicting messages. Check the result before continuing.";
                    return;
                }
                bool opening=session.WindowLayers && (session.Revision==revision || scene.Count==0);
                bool changed=document!=session.Document || !controls.SequenceEqual(Visible(scene));
                bool textOnly=!changed && !words.SequenceEqual(Text(scene),StringComparer.OrdinalIgnoreCase);
                bool busy=NavigationChoices.Busy(scene);
                bool disabled=scene.Any(n=>n.Id==target.Id && n.Role==target.Role && n.Disabled);
                if (busy || disabled) budget=BusyMs;
                var playback=PlaybackChange(scene);
                var next=playback ?? Candidates(scene);
                bool waiting=opening || scene.Count==0 || busy || !(changed || textOnly) ||
                    (disabled && next.Length==0 && document==session.Document);
                long now=clock.ElapsedMilliseconds;
                int wait;
                if (waiting) {
                    pending=null;
                    if (now>=budget) return;
                    wait=(int)Math.Min(delay,budget-now);
                    delay=Math.Min(delay*2,350);
                } else {
                    bool same=Same(pending,next);
                    if (!same) since=now;
                    // A populated UIA layer is already a navigation boundary.
                    // Ordinary text changes can advance a wizard, never prove success.
                    bool layer=session.WindowLayers && session.Revision!=revision && next.Length==0 && !textOnly;
                    int quiet=next.Length==0 ? 150 :
                        next.All(n=>n.Selected==true && Direct(n)) ? 60 : MessageMs;
                    if (layer || same && now-since>=quiet) {
                        facts=next;
                        destination=session.Document;
                        TextProgress=textOnly;
                        if (playback!=null) {
                            PlaybackObserved=true;
                            Proof=playback.Single(n=>n.Disabled);
                            Outcome="observed";
                            Message="The playback controls now show "+TransportReceipt+". Check playback.";
                            return;
                        }
                        var matches=facts.Where(MatchesAction).Take(2).ToList();
                        if (matches.Count==1) Proof=matches[0];
                        Outcome=Proof!=null?"observed":"changed";
                        var item=Proof ?? (facts.Length==1 ? facts[0] : null);
                        Message=textOnly ? "Visible text changed. Check the result." :
                            item==null ? "Controls changed. Check the result." :
                            item.Selected==true ? "Selected “"+item.Name+"”." :
                            "Target shows "+item.Role+" “"+item.Name+"”. Check the result.";
                        return;
                    }
                    if (now>=BusyMs+MessageMs) return;
                    pending=next;
                    wait=(int)Math.Min(quiet-(now-since),250);
                }
                await Task.Delay(wait,token);
                if (pause?.Invoke()==true) return;
                verify();
                report.Scene=await session.SceneAsync(token);
                token.ThrowIfCancellationRequested();
                verify();
            }
        }
    }
}
