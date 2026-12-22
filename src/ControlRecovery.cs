using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    internal sealed class GoalOption
    {
        internal readonly ObservedControl Target;
        internal readonly string Move;
        internal bool Navigate => Target==null || Target.Follow;

        internal GoalOption(ObservedControl target,string move)
        {
            Target=target;
            Move=move;
        }

        public override string ToString()
        {
            if (Target==null) return "Scroll "+Move.Substring(2);
            string verb=Target.Checked!=null ? (Target.Checked=="true"?"Turn off":"Turn on") :
                Target.Follow ? (Target.Role=="link"?"Follow":"Select") : "Activate";
            return verb+" "+Target.Role+" “"+Target.Name+"”";
        }
    }

    // This snapshot carries no input grant. The goal accepts it only once,
    // while the same model, target and preview are still current.
    internal sealed class GoalRecovery
    {
        internal readonly string TaskText,Layer,LastStep;
        internal readonly int Revision;
        internal readonly IReadOnlyList<GoalOption> Options;

        internal GoalRecovery(string task,ObservationSession session,string lastStep,List<GoalOption> options)
        {
            TaskText=task;
            Layer=session.Layer;
            Revision=session.Revision;
            LastStep=lastStep;
            Options=options.AsReadOnly();
        }

        internal string Extend(string detail)
        {
            if (!NavigationChoices.ValidTask(detail)) return null;
            string combined=TaskText+" — "+detail.Trim();
            return NavigationChoices.ValidTask(combined) ? combined : null;
        }
    }

    internal sealed partial class ControlGoal
    {
        GoalRecovery pendingRecovery;
        internal bool CanHelp => pendingRecovery!=null && !paused && !Expired;
        bool helped;
        readonly HashSet<string> reviewed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // A wizard may reuse Next on several pages of the same window.
        // Distinguish destinations by heading, active tab and field names.
        // Status, text and checkbox changes alone cannot re-arm a click.
        string ScreenKey()
        {
            var landmarks=view.Scene.Where(n=>(n.Role=="heading" || n.Role=="tab" && n.Selected==true) &&
                NavigationChoices.ShareLabel(n.Name)).Take(12);
            var fields=view.Choices.Items.Where(n=>n.Role=="textbox" || n.Role=="searchbox");
            return document+"\n"+session.Layer+"\n"+string.Join("\n",landmarks.Concat(fields)
                .Select(n=>n.Role+" "+n.Name.Trim()).OrderBy(s=>s,StringComparer.OrdinalIgnoreCase));
        }

        static string ControlKey(string screen,ObservedControl row) => screen+"\n"+row.Role+"\n"+row.Name.Trim();

        bool RepeatedReview(NavigationPlan plan)
        {
            if (!helped) return false;
            string screen=ScreenKey();
            return plan.Steps.Any(s=>reviewed.Contains(ControlKey(screen,s.Target)));
        }

        // Only call from planning stops. An uncertain dispatch, failed
        // confirmation or scope violation must never mint a new continuation.
        GoalResult Stall(string reason)
        {
            var result=End(reason);
            if (paused || Expired || actions>=MaxMoves || calls>=MaxCalls || view.Waiting ||
                session.Document!=document || session.Origin!=origin ||
                view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n))) return result;
            route.Clear();
            literalLinks=null;
            clicks=null;
            var options=new List<GoalOption>();
            void Offer(ObservedControl row,string move)
            {
                if (!visited.Contains(view.Labels+"\n"+move)) options.Add(new GoalOption(row,move));
            }
            string screen=ScreenKey();
            int i=0;
            foreach (var row in view.Choices.Items) {
                i++;
                if (row.Selected==true || reviewed.Contains(ControlKey(screen,row))) continue;
                if (row.Follow) {
                    if (row.Role!="link" || !followedLinks.Contains(LinkKey(row))) Offer(row,i+" follow");
                }
                else if (row.Role=="checkbox") Offer(row,i+(row.Checked=="true"?" off":" on"));
                else if (row.Role!="link" && row.Role!="tab" && view.Choices.Suggestion(row)!=null)
                    Offer(row,i+" activate");
            }
            foreach (string direction in session.ScrollDirections) Offer(null,"0 "+direction);
            result.Recovery=pendingRecovery=new GoalRecovery(task,session,history.LastOrDefault(),options);
            return result;
        }

        // Use Cylon only to order the eligible choices on screen. Never
        // introduce a row from outside the preview or select it for the user.
        internal async Task<IEnumerable<GoalOption>> RankAsync(GoalRecovery ticket,CancellationToken token)
        {
            if (ticket==null || ticket!=pendingRecovery || ticket.Options.Count(o=>o.Target!=null)<2)
                return ticket?.Options;
            var suggestion=await session.SuggestAsync(task,token);
            return suggestion==null ? ticket.Options :
                ticket.Options.OrderByDescending(o=>o.Target==suggestion).ToArray();
        }

        internal async Task<GoalResult> RecoverAsync(GoalRecovery ticket,GoalOption pick,string detail,
            Action verify,Action<string> progress,CancellationToken token)
        {
            string updated=ticket?.Extend(detail);
            if (ticket==null || (pick==null ? updated==null : detail!=null || !ticket.Options.Contains(pick)) ||
                Interlocked.CompareExchange(ref pendingRecovery,null,ticket)!=ticket)
                throw new InvalidOperationException("Choose one step or add a detail to this goal.");
            bool Current() => !paused && !Expired && session.Document==document && session.Origin==origin &&
                session.Layer==ticket.Layer && (pick==null || session.Revision==ticket.Revision);
            const string stop="Goal paused, expired or changed. Check the current controls and start again.";
            CheckGoal(verify,token);
            if (!Current() || view.Scene!=session.CurrentScene) return End(stop);
            var previous=view;
            view=new GoalView(await session.SceneAsync(token),session,effect:effect);
            CheckGoal(verify,token);
            // A clarification requests a new plan. A clock in plain text can
            // tick without changing the shared rows. A pick binds everything.
            bool Changed(ObservedControl row,int index)
            {
                var now=view.Scene[index];
                if (pick==null && row.Role=="text" && now.Role=="text" && now.Id==row.Id) return false;
                return !row.SameObservation(now);
            }
            if (!Current() || !previous.Same(view) || previous.Scene.Count!=view.Scene.Count ||
                previous.Scene.Where(Changed).Any()) return End(stop);

            helped=true;
            waits=recoveries=0;
            correctedRoute=false;
            if (pick==null) {
                // A verified option may no longer be the entire request.
                lastToggle=null;
                task=updated;
            } else if (!pick.Navigate) {
                var plan=view.Choices.Parse(task,pick.Move,goal:true);
                if (plan==null || plan.Steps.Single().Target!=view.Choices.Match(pick.Target)) return End(stop);
                return End("Review the selected step.",review:plan);
            }
            return await Continue(verify,progress,token,justRead:true,firstMove:pick?.Move);
        }
    }
}
