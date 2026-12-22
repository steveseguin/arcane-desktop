using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // A plan refers only to rows from one observation. Model indices are local
    // to the reviewed list and never become Cylon IDs or commands.
    internal sealed class NavigationStep
    {
        internal readonly ObservedControl Target;
        internal readonly IReadOnlyList<ObservedControl> ScrollScene;
        internal readonly string Operation,Text;
        internal NavigationStep(ObservedControl target,string operation,string text=null)
        {
            Target=target; Operation=operation; Text=text;
        }
        internal NavigationStep(IReadOnlyList<ObservedControl> scene,string direction)
        {
            ScrollScene=scene; Operation=direction;
        }
        internal string Describe() => ScrollScene!=null ? "Scroll "+Operation+" by 85% of the screen" :
            Operation=="fill" ? "Fill “"+Target.Name+"” with “"+Text+"”" :
            Target.Role=="option" ? "Select “"+Target.Name+"”" :
            Target.Role=="dropdown" ? "Open dropdown “"+Target.Name+"”" :
            Operation=="activate" ? "Activate "+Target.Role+" “"+Target.Name+"”" :
            "Turn "+Operation+" “"+Target.Name+"”";

        // Describe the receipt, never the current contents of a textbox.
        internal string Receipt => Operation=="fill" ? "Filled and verified “"+Target.Name+"” with the requested value" :
            Target?.Role=="dropdown" ? "Requested dropdown “"+Target.Name+"” after approval" :
            Target?.Role=="option" ? "Requested selection “"+Target.Name+"” after approval" :
            Operation=="activate" ? "Clicked “"+Target.Name+"” after approval" :
            "Verified “"+Target.Name+"” is "+Operation;
    }

    internal sealed class NavigationChoices
    {
        static readonly Regex Private=new Regex(
            @"password|passcode|passphrase|one[-_ ]?time|cc-|credit[-_ ]?card|card[-_ ]?(?:number|no)|"+
            @"(?:security|verification)[-_ ]?code|(?:api|private|access)[-_ ]?key|credential|\b(pin|otp|cvv|cvc|ssn|secret|token)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex UnsafeText=new Regex(@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]");
        static readonly HashSet<string> ActivateRoles=new HashSet<string>{
            "button","link","tab","menuitem","listitem","treeitem"
        };
        readonly Dictionary<string,ObservedControl> named=new Dictionary<string,ObservedControl>(StringComparer.OrdinalIgnoreCase);
        readonly IReadOnlyList<ObservedControl> scrollScene;
        internal IReadOnlyList<ObservedControl> Items {get;}
        internal string Labels {get;}
        internal bool Truncated {get;}
        internal string Preview {get;}
        static string Normalize(string name) => Regex.Replace(name.Trim(),@"\s+"," ");
        internal static bool ValidTask(string text) => !string.IsNullOrWhiteSpace(text) && text.Length<=512 &&
            !UnsafeText.IsMatch(text) && !Private.IsMatch(text);
        internal static bool ShareLabel(string text) => text?.Length<=140 && ValidTask(text);
        static readonly Regex InProgress=new Regex(
            @"^\s*(?:(?:Saving|Loading|Working|Processing|Submitting|Buffering|Please wait)\b(?!\s+(?:offline|complete|completed|finished|done)\b)|Pending[\s.…!]*$)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool Busy(IReadOnlyList<ObservedControl> scene) =>
            scene.Any(n=>(n.Role=="status" || n.Role=="statusbar") && InProgress.IsMatch(n.Name));
        internal static bool Candidate(ObservedControl row) =>
            row.Actionable && !row.Disabled && ShareLabel(row.Name) &&
            (row.Role=="checkbox" ? row.Checked=="true" || row.Checked=="false" :
                row.Checked==null && (row.Role=="textbox" || row.Role=="searchbox" || CanActivate(row)));

        static bool CanActivate(ObservedControl row) => ActivateRoles.Contains(row.Role) ||
            (row.Role=="radio" && row.Selected==false && row.Actionable) ||
            (row.Role=="option" && row.Selected==false && row.Actionable) ||
            (row.Role=="dropdown" && row.Selected==null && row.Actionable);

        internal NavigationChoices(IReadOnlyList<ObservedControl> scene,bool browser=false)
        {
            var unique=scene.GroupBy(n=>Normalize(n.Name),StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()==1).Select(g=>g.First()).Where(Candidate).ToList();
            foreach (var row in unique) named.Add(Normalize(row.Name),row);
            var labels=new List<string>();
            int size=2;
            foreach (var row in unique) {
                var item=new List<object>{labels.Count+1,row.Role=="searchbox"?"textbox":row.Role,row.Name};
                if (row.Checked!=null) item.Add(row.Checked=="true" ? "on" : "off");
                else if (row.Selected.HasValue) item.Add(row.Selected.Value ? "selected" : "unselected");
                string label=Json.Write(item);
                if (labels.Count>=100 || (size+=label.Length+1)>12000) break;
                labels.Add(label);
            }
            Items=unique.Take(labels.Count).ToList().AsReadOnly();
            Truncated=Items.Count<unique.Count;
            if (browser) {
                scrollScene=scene;
                labels.Add("[0,\"page\",\"Scroll\"]");
            }
            Labels="["+string.Join(",",labels)+"]";
            Preview=string.Join(Environment.NewLine,labels);
        }

        static NavigationStep Build(ObservedControl row,string operation,string value,string request)
        {
            switch(operation) {
                case "activate":
                    if (!CanActivate(row)) return null;
                    break;
                case "on": case "off":
                    if (row.Role!="checkbox") return null;
                    break;
                case "fill":
                    if ((row.Role!="textbox" && row.Role!="searchbox") || value==null || value.Length>100 ||
                        !Regex.IsMatch(value,@"\A[A-Za-z0-9]+(?:[ -][A-Za-z0-9]+)*\z") || Private.IsMatch(value) ||
                        !Regex.IsMatch(request,@"(?<![\p{L}\p{N}_-])"+Regex.Escape(value)+@"(?![\p{L}\p{N}_-])")) return null;
                    break;
                default: return null;
            }
            if (operation!="fill" && value!=null) return null;
            return new NavigationStep(row,operation,value);
        }

        static NavigationPlan Plan(List<NavigationStep> steps,bool final=false)
        {
            if (steps.Count<1 || steps.Count>6 || steps.Any(s=>s==null) ||
                steps.Select(s=>s.Target.Id).Distinct().Count()!=steps.Count ||
                steps.Take(steps.Count-1).Any(s=>s.Operation=="activate")) return null;
            return new NavigationPlan(steps.AsReadOnly(),final);
        }

        internal NavigationPlan Suggestion(ObservedControl row)
        {
            if (row==null || !named.TryGetValue(Normalize(row.Name),out var match) || row!=match) return null;
            return Plan(new List<NavigationStep>{Build(row,"activate",null,"")});
        }

        internal NavigationPlan Parse(string request,string response,bool goal=false)
        {
            if (!ValidTask(request) || string.IsNullOrWhiteSpace(response) || response.Length>1024) return null;
            if (response.Trim('\n','\r')=="0 down" || response.Trim('\n','\r')=="0 up")
                return Scroll(response.Trim('\n','\r').Substring(2));
            var steps=new List<NavigationStep>();
            bool final=false;
            string body=response.Replace("\r\n","\n").Trim('\n');
            bool editsOnly=goal && body.EndsWith("\nfinish",StringComparison.Ordinal);
            if (editsOnly) body=body.Substring(0,body.Length-7);
            foreach (var line in body.Split('\n')) {
                var m=Regex.Match(line,@"\A([1-9][0-9]{0,2}) (activate|finish|fill|on|off)(?: (.+))?\z");
                if (!m.Success || !int.TryParse(m.Groups[1].Value,out int index) || index>Items.Count) return null;
                final=m.Groups[2].Value=="finish";
                if (final && !goal) return null;
                steps.Add(Build(Items[index-1],final?"activate":m.Groups[2].Value,m.Groups[3].Success?m.Groups[3].Value:null,request));
            }
            if (editsOnly && steps.Any(s=>s?.Operation=="activate")) return null;
            return Plan(steps,final || editsOnly);
        }

        NavigationPlan Scroll(string direction) => scrollScene==null ? null :
            new NavigationPlan(new[]{new NavigationStep(scrollScene,direction)});

        // Exact commands can address the whole scene without any network request.
        internal NavigationPlan Local(string request)
        {
            if (!ValidTask(request)) return null;
            var scroll=Regex.Match(request.Trim(),@"\Ascroll (up|down)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if (scroll.Success) return Scroll(scroll.Groups[1].Value.ToLowerInvariant());
            var steps=new List<NavigationStep>();
            foreach (var part in Regex.Split(request.Trim(),@"\s*;\s*|\s+(?:and )?then\s+",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) {
                var m=Regex.Match(part,@"\A(?:(?:click|press|open|select|choose|activate) (.+)|(?:turn (on|off)|check|uncheck) (.+)|(?:fill (.+?) with |set (.+?) to )(.+))\z",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                if (!m.Success) return null;
                string op,display,value=null;
                if (m.Groups[1].Success) { op="activate";display=m.Groups[1].Value; }
                else if (m.Groups[3].Success) {
                    op=m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant() :
                        part.StartsWith("uncheck ",StringComparison.OrdinalIgnoreCase) ? "off" : "on";
                    display=m.Groups[3].Value;
                } else {
                    op="fill";
                    display=m.Groups[4].Value+m.Groups[5].Value;
                    value=m.Groups[6].Value;
                }
                if (!named.TryGetValue(Normalize(display),out var row)) return null;
                steps.Add(Build(row,op,value,request));
            }
            return Plan(steps);
        }

        // A closed native dropdown has no option IDs yet. Bind only the
        // opening step, then require a new review of the actual option.
        internal NavigationPlan OpenForSelection(string request)
        {
            if (!ValidTask(request)) return null;
            var m=Regex.Match(request.Trim(),@"\A(?:select|choose) ([^();]+) \(([^();]+)\)\z",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if (!m.Success || string.IsNullOrWhiteSpace(m.Groups[2].Value)) return null;
            var field=Normalize(m.Groups[1].Value);
            var matches=Items.Where(n=>n.Role=="dropdown" &&
                (string.Equals(Normalize(n.Name),field,StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(Normalize(n.Name),field+" (dropdown)",StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
            return matches.Length==1 ? Suggestion(matches[0]) : null;
        }

        internal NavigationPlan RequestedOption(string command)
        {
            var next=Local(command);
            if (next?.Steps.Count!=1 || next.Steps[0].Target?.Role!="option" ||
                !Items.Contains(next.Steps[0].Target)) return null;
            return new NavigationPlan(next.Steps,true);
        }

        // Reuse the exact command grammar for a complete Windows request.
        // A local match can only propose a review, never grant an input.
        internal NavigationPlan LocalState(string task)
        {
            var plan=Local(task);
            if (plan==null || plan.Steps.Any(s=>s.Target==null || !Items.Contains(s.Target))) return null;
            if (plan.Steps.All(s=>s.Operation=="on" || s.Operation=="off"))
                return new NavigationPlan(plan.Steps,true);
            if (plan.Steps.Count!=1) return null;
            var row=plan.Steps[0].Target;
            bool button=row.Role=="button" &&
                Regex.IsMatch(task.Trim(),@"^(click|press|activate) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            bool select=(row.Role=="listitem" || row.Role=="radio" || row.Role=="treeitem" || row.Role=="option") &&
                row.Selected==false && Regex.IsMatch(task.Trim(),@"^(select|choose) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return button || select ? new NavigationPlan(plan.Steps,true) : null;
        }

        internal ObservedControl Match(ObservedControl before) =>
            named.TryGetValue(Normalize(before.Name),out var row) && before.SameObservation(row) ? row : null;
    }

    // Only the text of subsequent requests survives a screen change. Bind
    // exactly one unique control per screen, with a new review each time.
    internal static class LocalClicks
    {
        const RegexOptions English=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;

        internal static string[] Parse(string request)
        {
            if (!NavigationChoices.ValidTask(request)) return null;
            var commands=Regex.Split(request.Trim(),@"\s*;\s*|,?\s+(?:and )?then\s+",English);
            if (commands.Length<2 || commands.Length>6) return null;
            for (int i=0;i<commands.Length;i++) {
                var m=Regex.Match(commands[i],@"\A(?:click|press|open|select|choose|activate) (.+)\z",English);
                if (!m.Success) return null;
                string label=m.Groups[1].Value;
                var quoted=Regex.Match(label,@"\A(?:""([^""]+)""|“([^”]+)”)\.?\z");
                if (quoted.Success) label=quoted.Groups[1].Value+quoted.Groups[2].Value;
                if (!NavigationChoices.ShareLabel(label) || label!=label.Trim() ||
                    label.IndexOfAny(new[]{'"','“','”'})>=0) return null;
                commands[i]="click "+label;
            }
            return commands;
        }
    }

    internal sealed class NavigationReport
    {
        internal int Completed;
        internal string Message;
        internal IReadOnlyList<ObservedControl> Scene;
        internal ActivationEffect Effect;
        internal ObservedControl VerifiedEdit;
        internal IReadOnlyList<ObservedControl> VerifiedChecks;
    }

    internal sealed class NavigationPlan
    {
        readonly Stopwatch age=Stopwatch.StartNew();
        int used;
        internal IReadOnlyList<NavigationStep> Steps {get;}
        internal string Summary => string.Join(Environment.NewLine,Steps.Select((s,i)=>(i+1)+". "+s.Describe()));
        internal bool Final {get;}
        readonly IReadOnlyList<ObservedControl> priorChecks;
        internal NavigationPlan(IReadOnlyList<NavigationStep> steps,bool final=false,IReadOnlyList<ObservedControl> priorChecks=null)
        {
            Steps=steps;
            Final=final;
            this.priorChecks=priorChecks;
        }
        internal bool Expired => age.Elapsed.TotalSeconds>=30;

        internal async Task<NavigationReport> RunAsync(ObservationSession session,Action verify,CancellationToken token,
            Func<bool> pause=null)
        {
            if (Interlocked.Exchange(ref used,1)!=0 || Expired) throw new InvalidOperationException("Review the steps again.");
            string document=session.Document;
            var report=new NavigationReport();
            var confirmed=new List<ObservedControl>();
            if (priorChecks!=null) {
                // The user reviewed a smaller plan after the form redrew.
                // Keep the first plan's checkbox receipts, never its grant.
                var before=session.CurrentScene;
                int revision=session.Revision;
                verify();
                report.Scene=await session.SceneAsync(token);
                token.ThrowIfCancellationRequested();
                verify();
                if (document!=session.Document || revision!=session.Revision || before==null ||
                    before.Count!=report.Scene.Count || before.Where((n,i)=>!n.SameObservation(report.Scene[i])).Any()) {
                    report.Message="The form changed again. Review the controls.";
                    return report;
                }
                confirmed.AddRange(priorChecks);
            }
            string outcome=null;
            foreach (var approved in Steps) {
                token.ThrowIfCancellationRequested();
                if (report.Scene!=null && pause?.Invoke()==true) {
                    outcome="Paused before the next input. Check the target.";
                    break;
                }
                verify();
                var step=approved;
                if (report.Scene!=null) {
                    var current=new NavigationChoices(report.Scene);
                    var row=current.Match(approved.Target);
                    bool intact=document==session.Document && !Expired &&
                        confirmed.All(item=>current.Match(item)!=null);
                    if (!intact || row==null || Steps.Skip(report.Completed+1).Any(later=>current.Match(later.Target)==null)) {
                        // Only a checkbox exposes its post-edit value in the
                        // next scene. Never infer that a draft survived a redraw.
                        if (intact && priorChecks==null && confirmed.Count>0 && confirmed.All(n=>n.Role=="checkbox"))
                            report.VerifiedChecks=confirmed.AsReadOnly();
                        outcome="Stopped before the next step. Check the controls and review again.";
                        break;
                    }
                    step=new NavigationStep(row,approved.Operation,approved.Text);
                }
                // A fill or checkbox can itself produce a Saved notification.
                // Compare against the last observation immediately before the click.
                var effect=step.Operation=="activate" ? new ActivationEffect(session,step.Target) : null;
                var status=await session.NavigateAsync(step,token);
                token.ThrowIfCancellationRequested();
                verify();
                report.Scene=await session.SceneAsync(token);
                token.ThrowIfCancellationRequested();
                verify();
                if (status=="withheld" || status=="unknown") {
                    outcome=status=="withheld" ? "Next input withheld. Review the updated controls." :
                        "Outcome unknown. Check the target before trying again.";
                    break;
                }
                if (step.ScrollScene!=null || step.Operation=="activate") {
                    if (effect!=null) {
                        report.Effect=effect;
                        if (status=="dispatched") await effect.CheckAsync(report,verify,token,pause);
                        outcome=effect.Message;
                    } else outcome="Scroll sent. Check the updated controls.";
                    report.Completed++;
                    break;
                }
                var after=report.Scene.SingleOrDefault(n=>n.Id==step.Target.Id);
                if (session.Document!=document || after==null || after.Name!=step.Target.Name || after.Role!=step.Target.Role ||
                    ((step.Operation=="on" || step.Operation=="off") && after.Checked!=(step.Operation=="on"?"true":"false"))) {
                    outcome="Target changed. Check the result before continuing.";
                    break;
                }
                confirmed.Add(after);
                report.Completed++;
            }
            if (report.Completed==Steps.Count && confirmed.Count==Steps.Count+(priorChecks?.Count ?? 0)) {
                // Cylon checked each value in its own provider. A later input
                // can remove a field or undo an earlier checkbox change.
                if (confirmed.All(n=>report.Scene.Any(row=>row.SameObservation(n))) &&
                    !NavigationChoices.Busy(report.Scene) && !report.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n)))
                    report.VerifiedEdit=confirmed.Last();
                else outcome="Values were entered. Check the updated controls before continuing.";
            }
            report.Message=report.Completed+" of "+Steps.Count+" steps · "+(outcome ?? "Values verified.");
            return report;
        }
    }
}
