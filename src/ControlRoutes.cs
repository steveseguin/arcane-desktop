using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal sealed partial class ControlGoal
    {
        // An exact, ordered request can identify the next link again after
        // a page change. Never carry a number, URL or click across a page.
        readonly HashSet<string> followedLinks=new HashSet<string>(StringComparer.Ordinal);
        string[] literalLinks;
        int linkIndex;

        internal static string[] LiteralLinks(string request)
        {
            const RegexOptions english=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            if (!NavigationChoices.ValidTask(request)) return null;
            string text=request.Trim();
            if (text.EndsWith(".",StringComparison.Ordinal)) text=text.Substring(0,text.Length-1);
            var parts=Regex.Split(text,@",?\s+(?:and )?then\s+",english);
            if (parts.Length<2 || parts.Length>4) return null;
            var labels=new List<string>();
            foreach (string part in parts) {
                var match=Regex.Match(part,@"\A(?:open|go to|visit|follow) ([\p{L}\p{N}][\p{L}\p{N} &-]{0,99})\z",english);
                if (!match.Success) return null;
                var label=match.Groups[1].Value;
                if (label!=label.Trim() || Regex.IsMatch(label,@"\b(no|not|never|unless|except|avoid|without|if|or|instead)\b",english)
                    || labels.Contains(label,StringComparer.OrdinalIgnoreCase)) return null;
                labels.Add(label);
            }
            return labels.ToArray();
        }

        string LiteralMove()
        {
            if (literalLinks==null || view.Waiting || view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n)))
                return null;
            int row=view.FindStop(literalLinks[linkIndex]);
            return row==0 ? null : row+(linkIndex==literalLinks.Length-1?" arrive":" follow");
        }

        void AdvanceLiteral(ObservedControl link)
        {
            if (literalLinks==null) return;
            if (link==null || !string.Equals(link.Name,literalLinks[linkIndex],StringComparison.OrdinalIgnoreCase) ||
                ++linkIndex==literalLinks.Length) literalLinks=null;
        }

        string LinkKey(ObservedControl link) => document+"\n"+link.Id;

        // The old review ended before any of these steps were sent. Only
        // offer an entirely new review if all remaining controls still have
        // the same unique captions, roles and states, possibly with new IDs.
        NavigationPlan RemainingReview(NavigationPlan old,IReadOnlyList<ObservedControl> checks)
        {
            if (view.Waiting || view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n))) return null;
            var steps=new List<NavigationStep>();
            foreach (var step in old.Steps.Skip(checks.Count)) {
                var original=step.Target;
                var current=view.Choices.Items.SingleOrDefault(n=>n.Name==original.Name);
                if (current==null || current.Role!=original.Role || current.Selected!=original.Selected ||
                    current.Checked!=original.Checked || current.Follow!=original.Follow || current.Follow ||
                    old.Steps.Any(s=>s.Target.Id==current.Id && s.Target!=original)) return null;
                steps.Add(new NavigationStep(current,step.Operation,step.Text));
            }
            return new NavigationPlan(steps.AsReadOnly(),old.Final,checks);
        }

        // Allow a toolbar to add links during a model call. The original
        // rows, their states and relative order must all be intact, even
        // outside the model's preview. Only the new row number may differ.
        bool RebindLink(GoalView before,ref string reply)
        {
            if (!session.Browser || reply==null || before.Waiting || view.Waiting ||
                view.Scene.Count<=before.Scene.Count || view.Scene.Count-before.Scene.Count>8 ||
                view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n))) return false;
            var move=Regex.Match(reply,@"\A([1-9][0-9]{0,2}) (follow|arrive)\z");
            if (!move.Success) return false;
            var old=before.Row(int.Parse(move.Groups[1].Value));
            if (old?.Role!="link" || !old.Follow || followedLinks.Contains(LinkKey(old))) return false;
            int next=view.FindStop(old.Name);
            if (!old.SameObservation(view.Row(next))) return false;
            int i=0;
            foreach (var row in view.Scene) {
                if (i<before.Scene.Count && before.Scene[i].SameObservation(row)) i++;
                else if (row.Role!="link" || !row.Follow || row.Selected==true) return false;
            }
            if (i!=before.Scene.Count) return false;
            route.Clear();
            reply=next+" "+move.Groups[2].Value;
            return true;
        }
    }
}
