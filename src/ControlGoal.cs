using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Keep the same row numbers as the manual planner. Additional read-only
    // rows can show where we landed but can never be turned into an input.
    internal sealed class GoalView
    {
        readonly List<ObservedControl> rows=new List<ObservedControl>();
        internal readonly NavigationChoices Choices;
        internal readonly string Labels,Preview;
        internal readonly IReadOnlyList<ObservedControl> Scene;

        internal GoalView(IReadOnlyList<ObservedControl> scene,ObservationSession session,string side=null,ActivationEffect effect=null)
        {
            Scene=scene;
            Choices=new NavigationChoices(scene,session.Browser);
            var lines=new List<string>();
            var facts=scene.Where(n=>(IsEvidence(n) || (n.Role=="option" || n.Role=="radio") && n.Selected==true && n.Actionable) &&
                !Choices.Items.Contains(n) &&
                NavigationChoices.ShareLabel(n.Name));
            // A verified playback button is now disabled. Let the planner
            // cite the observed state, never propose it as a new action.
            if (side==null && effect?.PlaybackObserved==true)
                facts=scene.Where(n=>n.Disabled && effect.Proof.SameObservation(n) &&
                    NavigationChoices.ShareLabel(n.Name)).Concat(facts);
            // Only the two-app preview includes short, unique plain text
            // that could be the source of a reviewed draft.
            if (side!=null) facts=facts.Concat(scene.Where(n=>n.Role=="text" &&
                NavigationChoices.ShareLabel(n.Name) && ControlRequest.DraftSource(n,scene)));
            object Number(int index) => side==null ? (object)index : side+index;
            foreach (var row in Choices.Items.Concat(facts.Take(12))) {
                rows.Add(row);
                var fields=new List<object>{Number(rows.Count),row.Role=="searchbox"?"textbox":row.Role,row.Name};
                if (row.Disabled && effect?.PlaybackObserved==true && effect.Proof.SameObservation(row)) fields.Add("disabled");
                else if (row.Follow) fields.Add("follow");
                else if (row.Checked!=null) fields.Add(row.Checked=="true"?"on":"off");
                else if (row.Selected.HasValue) fields.Add(row.Selected.Value?"selected":"unselected");
                lines.Add(Json.Write(fields));
            }
            if (session.ScrollDirections.Length>0)
                lines.Add(Json.Write(new object[]{Number(0),"page","Scroll",string.Join(" or ",session.ScrollDirections)}));
            Labels="["+string.Join(",",lines)+"]";
            Preview=string.Join(Environment.NewLine,lines);
        }

        internal static bool IsEvidence(ObservedControl item) => item.Role=="heading" || item.Role=="status" ||
            (item.Role=="tab" && item.Selected==true);

        internal bool Supports(ObservedControl item,ActivationEffect effect,string task) =>
            item!=null && !Waiting && (IsEvidence(item) || effect?.Proof?.SameObservation(item)==true) &&
            !ActivationEffect.Negative(item) && (effect==null || effect.Supports(item,Scene,task));

        // Windows often presents destinations as buttons. A navigation
        // suggestion can become an ordinary proposal, never a click grant.
        internal static bool NeedsReview(ObservationSession session,ObservedControl row) =>
            !session.Browser && (row?.Role=="button" || session.WindowLayers && row?.Role=="menuitem");

        internal ObservedControl Row(int number) =>
            number>0 && number<=rows.Count ? rows[number-1] : null;

        // A planner may nominate a final link or tab, never its own proof.
        // Require a fresh, unambiguous destination in the visible preview.
        internal ObservedControl Arrival(GoalView before,ObservedControl target,bool newDocument)
        {
            if (!target.Follow) return null;
            if (target.Role=="tab")
                return rows.SingleOrDefault(n=>n.Role=="tab" && n.Selected==true &&
                    n.Id==target.Id && n.Name==target.Name);
            bool Matches(ObservedControl n) {
                if (n.Role!="heading") return false;
                string heading=n.Name.Trim(),label=target.Name.Trim();
                if (string.Equals(heading,label,StringComparison.OrdinalIgnoreCase)) return true;
                // A manual may prefix the destination with its section number.
                // Require an actual parent section in the previous document.
                var section=Regex.Match(heading,@"^(\d+(?:\.\d+)*)\.\d+\s+(.+)$");
                if (section.Success && string.Equals(section.Groups[2].Value,label,StringComparison.OrdinalIgnoreCase) &&
                    before.Scene.Any(old=>old.Role=="heading" && old.Name.StartsWith(section.Groups[1].Value+" ",StringComparison.Ordinal)))
                    return true;
                return Scene.Any(a=>a.Role=="link" && (a.Name=="#" || a.Name=="¶") &&
                    string.Equals(heading,label+a.Name,StringComparison.OrdinalIgnoreCase));
            }
            if (target.Role!="link" || !newDocument || before.Scene.Any(Matches) ||
                Scene.Count(Matches)!=1) return null;
            return rows.SingleOrDefault(Matches);
        }

        internal int FindStop(string label)
        {
            int index=rows.FindIndex(n=>n.Follow && string.Equals(n.Name,label,StringComparison.OrdinalIgnoreCase));
            // The observer enforces unique actionable names. Also decline
            // ambiguous names among read-only or truncated rows.
            return index>=0 && Scene.Count(n=>string.Equals(n.Name.Trim(),label,StringComparison.OrdinalIgnoreCase))==1 ?
                index+1 : 0;
        }

        internal bool Same(GoalView other) => Labels==other.Labels &&
            rows.Select(n=>n.Id).SequenceEqual(other.rows.Select(n=>n.Id));

        // A toolbar can gain a button on article pages even when the entire
        // visible navigation and section headings are still the same.
        internal bool SameMenu(GoalView before,ObservedControl link)
        {
            IEnumerable<string> Menu(GoalView page) => page.rows.Where(n=>n.Role=="link" || n.Role=="heading")
                .Select(n=>n.Role+" "+n.Name);
            return link.Role=="link" && rows.Any(n=>n.Role=="link" && n.Name==link.Name) &&
                Menu(this).SequenceEqual(Menu(before));
        }

        // After a dispatch the new document may arrive before its contents.
        // Only poll observations. A loading screen is never completion evidence.
        internal const int MaxSettleReads=4;
        internal bool Waiting => Labels=="[]" || NavigationChoices.Busy(Scene);
        internal bool Settling(GoalView before,bool newDocument) => Waiting || (!newDocument && Same(before));
    }

    internal sealed class GoalResult
    {
        internal string Message,Evidence,EvidenceRole,Confirmation;
        internal NavigationPlan Review;
        internal GoalRecovery Recovery;
        internal IReadOnlyList<ObservedControl> Scene;
        internal int Actions,Calls;
    }

    // One press approves bounded navigation and its label previews for this
    // target only. Never execute an ordinary planner response in this loop.
    internal sealed partial class ControlGoal
    {
        internal const int MaxMoves=6,MaxCalls=8,MaxSeconds=90;
        readonly Stopwatch age=Stopwatch.StartNew();
        readonly ObservationSession session;
        readonly string origin;
        string task;
        readonly List<string> history=new List<string>();
        readonly HashSet<string> visited=new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> route=new Queue<string>();
        GoalView view;
        string document;
        int actions,calls,recoveries,waits;
        bool started,correctedRoute,previewChecked,replacedReview;
        ObservedControl lastToggle;
        string toggleLayer;
        bool paused;
        CancellationTokenSource planning;
        NavigationPlan held;
        readonly Queue<NavigationPlan> laterClicks=new Queue<NavigationPlan>();
        ActivationEffect effect;
        internal ActivationEffect LastClick {get; private set;}
        string[] clicks;
        int clickIndex;
        ArcaneServer connection;
        string modelId;

        internal ControlGoal(string task,ObservationSession session,IReadOnlyList<ObservedControl> scene)
        {
            if (!session.Guiding || session.Document==null || !NavigationChoices.ValidTask(task))
                throw new ArgumentException("Choose a goal and a v4 target.");
            this.task=task;
            this.session=session;
            if (session.WindowLayers) clicks=LocalClicks.Parse(task);
            if (session.Browser) literalLinks=LiteralLinks(task);
            origin=session.Origin;
            document=session.Document;
            view=new GoalView(scene,session);
        }

        internal TimeSpan Remaining => TimeSpan.FromSeconds(MaxSeconds)-age.Elapsed;
        internal bool CanResume => held!=null && !held.Expired && calls<MaxCalls && !Expired && !paused;
        bool Expired => Remaining<=TimeSpan.Zero;

        // Cancelling a pipe exchange would close the temporary browser. Pause
        // cancels a model call immediately and lets any in-flight move settle.
        internal void Pause()
        {
            paused=true;
            pendingRecovery=null;
            planning?.Cancel();
        }

        // A route hint can only name a later stop stated literally by the
        // user. Never retain row numbers, destinations or actions across pages.
        string ReadRoute(string reply)
        {
            route.Clear();
            var lines=reply.Replace("\r\n","\n").Split('\n');
            // Some models put the optional stops on the same line. Only
            // recognize this in a navigation reply. If the task itself uses
            // "next" it could be part of a label, so ask for one fresh move.
            if (lines.Length==1 && Regex.IsMatch(reply,@"\A(?:[1-9][0-9]{0,2} follow|0 (?:down|up)) next ")) {
                if (Regex.IsMatch(task,@"\bnext\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return null;
                lines=reply.Replace(" next ","\nnext ").Split('\n');
            }
            if (lines.Length<2 || lines.Length>4 ||
                !Regex.IsMatch(lines[0],@"\A(?:[1-9][0-9]{0,2} follow|0 (?:down|up))\z")) return reply;
            // A nonliteral route hint invalidates the whole move. Distinguish
            // that recoverable case from mixed commands and malformed replies.
            var stops=new List<string>();
            foreach (string line in lines.Skip(1)) {
                if (!line.StartsWith("next ",StringComparison.Ordinal)) return "none";
                string label=line.Substring(5);
                if (!NavigationChoices.ShareLabel(label) || label!=label.Trim()) return "none";
                stops.Add(label);
            }
            int offset=0;
            foreach (string label in stops) {
                var match=Regex.Match(task.Substring(offset),@"(?<![\p{L}\p{N}_-])"+Regex.Escape(label)+@"(?![\p{L}\p{N}_-])");
                if (!match.Success) return null;
                offset+=match.Index+match.Length;
            }
            foreach (string label in stops) route.Enqueue(label);
            return lines[0];
        }

        GoalResult End(string message,ObservedControl evidence=null,NavigationPlan review=null,string confirmation=null)
        {
            pendingRecovery=null;
            held=review;
            return new GoalResult {Message=message,Evidence=evidence?.Name,EvidenceRole=evidence?.Role,
                Review=review,Scene=view.Scene,Actions=actions,Calls=calls,
                Confirmation=confirmation ?? (evidence==null ? null : "model")};
        }

        internal Task<GoalResult> RunAsync(ArcaneServer model,Action verify,Action<string> progress,CancellationToken token)
        {
            if (started) throw new InvalidOperationException("Start a new goal.");
            started=true;
            connection=model;
            modelId=model.Model;
            return Continue(verify,progress,token);
        }

        // A proposed Windows sequence is only a planning hint. Never pass
        // more than one click to the executor or carry forward its approval.
        NavigationPlan ReviewedClicks(string reply)
        {
            if (session.Browser || laterClicks.Count!=0 || !reply.Contains("\n")) return null;
            var lines=reply.Replace("\r\n","\n").Split('\n');
            if (lines.Length<2 || lines.Length>3) return null;
            var seen=new HashSet<int>();
            var plans=new List<NavigationPlan>();
            foreach (string line in lines) {
                var candidate=view.Choices.Parse(task,line,goal:true);
                if (candidate==null || candidate.Steps.Count!=1 || RepeatedReview(candidate) ||
                    candidate.Final && plans.Count!=lines.Length-1) return null;
                var step=candidate.Steps[0];
                if (step.Operation!="activate" || !seen.Add(step.Target.Id) ||
                    (step.Target.Role!="button" && step.Target.Role!="radio") || step.Target.Selected==true) return null;
                plans.Add(candidate);
            }
            foreach (var proposal in plans.Skip(1)) laterClicks.Enqueue(proposal);
            return plans[0];
        }

        NavigationPlan NextReviewedClick(string previousDocument,string layer)
        {
            if (laterClicks.Count==0) return null;
            if (previousDocument==session.Document && layer==session.Layer &&
                effect?.Proof!=null && !view.Waiting && !effect.Conflict(view.Scene)) {
                var candidate=laterClicks.Dequeue();
                var current=view.Choices.Match(candidate.Steps[0].Target);
                if (current!=null && view.Choices.Items.Contains(current) && !RepeatedReview(candidate))
                    return new NavigationPlan(new[]{new NavigationStep(current,"activate")},candidate.Final);
            }
            laterClicks.Clear();
            return null;
        }

        // Only the separate, explicit Run and resume button can take this path.
        internal async Task<GoalResult> RunReviewedAsync(NavigationPlan plan,Action verify,Action<string> progress,CancellationToken token)
        {
            if (!CanResume || plan!=held) throw new InvalidOperationException("Goal review expired.");
            held=null;
            literalLinks=null;
            CheckGoal(verify,token);
            var expected=clicks==null ? null : view.Choices.Local(clicks[clickIndex]);
            if (expected==null || plan.Steps.Count!=1 || plan.Steps[0].Operation!="activate" ||
                expected.Steps[0].Target!=plan.Steps[0].Target) clicks=null;
            var before=view;
            var beforeScreen=ScreenKey();
            var previousDocument=document;
            var layer=session.Layer;
            lastToggle=null;
            var result=await plan.RunAsync(session,verify,token,()=>paused || Expired);
            LastClick=result.Effect;
            view=new GoalView(result.Scene,session,effect:result.Effect);
            document=session.Document;
            if (result.Completed!=plan.Steps.Count) {
                if (result.VerifiedChecks!=null && !replacedReview && !paused && !Expired &&
                    layer==session.Layer && previousDocument==document && origin==session.Origin) {
                    var replacement=RemainingReview(plan,result.VerifiedChecks);
                    if (replacement!=null) {
                        replacedReview=true;
                        foreach (var completed in plan.Steps.Take(result.Completed)) {
                            reviewed.Add(ControlKey(beforeScreen,completed.Target));
                            history.Add(completed.Receipt);
                        }
                        return End(result.Completed+" verified. The form changed. Review the remaining steps again.",review:replacement);
                    }
                }
                return End(result.Message);
            }
            foreach (var step in plan.Steps) reviewed.Add(ControlKey(beforeScreen,step.Target));
            effect=result.Effect;
            if (paused || Expired) return End("Goal paused or expired. Check the result.");
            if (effect?.Blocked==true) return End(result.Message);
            if (effect==null && result.VerifiedEdit==null) return End(result.Message);
            if (result.VerifiedEdit!=null && layer!=session.Layer) return End("The window changed. Check the edited controls.");
            if (!session.Browser && calls>0 && plan.Steps.Count==1 && result.VerifiedEdit?.Role=="checkbox") {
                if (SingleOptionGoal(task)) {
                    lastToggle=result.VerifiedEdit;
                    toggleLayer=layer;
                } else if (plan.Final) return End("The checkbox was verified. Check the remaining steps.");
            }
            if (plan.Final && result.VerifiedEdit!=null)
                return End(result.Message,result.VerifiedEdit,confirmation:"values");
            if (plan.Final && effect?.Proof!=null)
                return End(effect.Message,effect.Proof,confirmation:"observed");
            // A literal local request has no remaining goal to plan. If its
            // effect is inconclusive, leave the result for the user to check.
            if (calls==0) {
                if (plan.Steps.Count==1 && plan.Steps[0].Target?.Role=="dropdown" &&
                    before.Choices.OpenForSelection(task)?.Steps[0].Target==plan.Steps[0].Target &&
                    previousDocument==session.Document && layer==session.Layer && !view.Waiting) {
                    var choice=view.Choices.RequestedOption(task);
                    if (choice!=null) return End("Review the requested selection.",review:choice);
                }
                return End(result.Message);
            }
            if (session.WindowLayers && plan.Steps.Last().Operation=="activate" &&
                (view.Waiting || view.Same(before) && effect?.TextProgress!=true)) return End("Click sent. Check the window before continuing.");
            foreach (var step in plan.Steps)
                history.Add(step.Receipt+(step.Operation=="activate" && effect?.TextProgress==true ?
                    ". Visible text changed. Contents withheld." :
                    step.Operation=="activate" && effect?.PlaybackObserved==true ? ". "+effect.TransportReceipt+"." :
                    lastToggle!=null ? ". If that option was the entire task, cite this verified checkbox with N done." : ""));
            var following=NextReviewedClick(previousDocument,layer);
            if (following!=null) return End("Review the next proposed click.",review:following);
            // Reuse only the user's literal next click, never an old row or
            // approval. Only an opened menu or dialog can offer a new review.
            if (clicks!=null && ++clickIndex<clicks.Length && !paused && !Expired &&
                (session.Layer=="menu" || session.Layer=="dialog") && !view.Waiting) {
                var next=view.Choices.Local(clicks[clickIndex]);
                if (next!=null && next.Steps[0].Target.Id!=plan.Steps[0].Target.Id &&
                    (next.Steps[0].Target.Role=="button" || next.Steps[0].Target.Role=="menuitem"))
                    return End("Review the next requested click.",review:next);
            }
            clicks=null;
            // RunAsync just awaited a complete post-action observation
            // and rechecked the target. No await intervenes before planning.
            return await Continue(verify,progress,token,justRead:!session.Browser || effect!=null);
        }

        // A checkbox can show its own state, never the completion of another
        // command. A trailing preservation constraint requests no extra input.
        static bool SingleOptionGoal(string request)
        {
            const RegexOptions english=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            string goal=Regex.Replace(request.Trim(),@"[.!?]\s+leave (?:the |my )?[\w -]+ alone[.!?]?$","",english);
            return !Regex.IsMatch(goal,@"[;,&—]|[.!?]\s*\S|\b(and|then|also|apply|save|submit|send|click|press|before|after|"+
                @"both|all|every|each|plus)\b|\s+(open|choose|select|set)\b",english);
        }

        // A model may cite only the immediately preceding, reviewed checkbox.
        // Rebind after planning, even when the new row looks identical.
        bool VerifiedToggle(ObservedControl row) =>
            lastToggle!=null && lastToggle.SameObservation(row) && session.Layer==toggleLayer &&
            view.Choices.Match(lastToggle)!=null && !view.Waiting &&
            !view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n));

        void CheckGoal(Action verify,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            session.Closed.ThrowIfCancellationRequested();
            verify();
            if (connection.Model!=modelId || connection.UsesKeeper) throw new InvalidOperationException();
        }

        async Task<GoalResult> Continue(Action verify,Action<string> progress,CancellationToken token,
            bool justRead=false,string firstMove=null)
        {
            const string boundary="The target changed. Review the new screen before sharing more labels.";
            const string limit="Goal limit reached. Check the screen before continuing.";
            const string stalled="No clear progress. Check the screen or refine the goal.";
            const string pause="Paused. Check the screen before starting again.";
            void Check() => CheckGoal(verify,token);
            async Task<GoalView> Read()
            {
                Check();
                var scene=await session.SceneAsync(token);
                Check();
                return new GoalView(scene,session,effect:effect);
            }

            while (calls<MaxCalls && !Expired) {
                Check();
                if (session.Origin!=origin || session.Document!=document) return End(boundary);
                if (paused) return End(pause);
                // Confirm the approved preview before the first transfer, and
                // refresh after each move before sending anything off this PC.
                var previous=view;
                if (!justRead) view=await Read();
                justRead=false;
                if (session.Origin!=origin || session.Document!=document) return End(boundary);
                bool initial=!previewChecked;
                if (initial && !previous.Same(view)) return End("The preview changed. Check the updated labels and start again.");
                // An initial busy preview cannot authorize sending a new set
                // of labels. Once navigating, wait locally for pending work.
                long busyUntil=age.ElapsedMilliseconds+ActivationEffect.BusyMs;
                for (int delay=50;NavigationChoices.Busy(view.Scene);delay=Math.Min(delay*2,350)) {
                    if (paused) return End(pause);
                    if (Expired) return End(limit);
                    if (effect?.Conflict(view.Scene)==true) return End("The target reported a problem. Check the result.");
                    if (initial || age.ElapsedMilliseconds>=busyUntil)
                        return End("The target is still busy. Read the controls again when it is ready.");
                    await Task.Delay(delay,token);
                    if (paused) return End(pause);
                    view=await Read();
                    if (session.Origin!=origin || session.Document!=document) return End(boundary);
                }
                previewChecked=true;
                if (view.Labels=="[]") return End("No eligible controls or headings are visible.");
                if (effect?.Conflict(view.Scene)==true) return End("The target reported a problem. Check the result.");
                if (paused) return End(pause);
                if (Expired) return End(limit);
                if (initial && !view.Waiting && (!session.Browser || view.Choices.Items.Any(n=>n.Role=="option"))) {
                    var local=view.Choices.LocalState(task);
                    if (local==null && !session.Browser) local=view.Choices.OpenForSelection(task);
                    if (local!=null && (!session.Browser || local.Steps.All(s=>s.Target.Role=="option")))
                        return End("Review the requested change.",review:local);
                }
                string reply;
                string literalMove=LiteralMove();
                int next=route.Count==0 ? 0 : view.FindStop(route.Dequeue());
                bool picked=firstMove!=null;
                if (picked) { reply=firstMove; firstMove=null; }
                else if (literalMove!=null) { route.Clear(); reply=literalMove; }
                else if (next>0) reply=next+" follow";
                else {
                    route.Clear();
                    calls++;
                    progress("Checking the screen · "+calls+" of "+MaxCalls+" model calls"+
                        (history.Count>0 ? "\n"+history.Last() : ""));
                    using (var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        deadline.CancelAfter(Math.Max(1,MaxSeconds*1000-(int)age.ElapsedMilliseconds));
                        try {
                            Check();
                            if (paused) return End(pause);
                            planning=deadline;
                            reply=ReadRoute((await connection.PlanControlsAsync(task,view.Labels,deadline.Token,history.ToArray(),window:!session.Browser)).Trim('\r','\n'));
                        } catch (OperationCanceledException) when (!token.IsCancellationRequested) { return End(paused?pause:limit); }
                        catch (Exception ex) when (ex is System.IO.IOException || ex is TimeoutException) {
                            return End("Could not get a complete answer. Check the target and connection before starting again.");
                        }
                        finally { planning=null; }
                    }
                }
                Check();
                if (Expired) return End(limit);
                if (reply=="wait" && ++waits<=2) {
                    await Task.Delay(250,token);
                    history.Add("Waited for content");
                    continue;
                }
                // The model can be much slower than the page. Bind its row
                // numbers again and discard a stale decision, even a claim of success.
                previous=view;
                if (!picked) view=await Read(); // A user's pick was just rebound by RecoverAsync.
                if (session.Origin!=origin || session.Document!=document) return End(boundary);
                if (paused) return End(pause);
                if (effect?.Conflict(view.Scene)==true) return End("The target reported a problem. Check the result.");
                if (session.Browser && view.Scene.Any(n=>n.Role=="alert" || ActivationEffect.Negative(n)))
                    return End("The page reported a problem. Check the result.");
                if (!previous.Same(view) && !RebindLink(previous,ref reply)) {
                    literalLinks=null;
                    route.Clear();
                    if (++recoveries>2) return Stall(stalled);
                    history.Add("Controls changed during planning. Discarded the old answer.");
                    continue;
                }
                if (reply==null) {
                    if (correctedRoute) return Stall(stalled);
                    correctedRoute=true;
                    history.Add("No move made. Future labels did not match the task. Return only one current move without next lines.");
                    continue;
                }
                if (reply=="none" || reply=="wait") return Stall(stalled);
                if (Expired) return End(limit);
                var match=Regex.Match(reply,@"\A([1-9][0-9]{0,2}) (follow|arrive|done)\z");
                bool scroll=session.Browser && (reply=="0 down" || reply=="0 up");
                if (scroll && !session.ScrollDirections.Contains(reply.Substring(2))) {
                    route.Clear();
                    if (++recoveries>2) return Stall(stalled);
                    history.Add("Scroll unavailable. Use only the current rows.");
                    continue;
                }
                ObservedControl target=null;
                if (match.Success) {
                    target=view.Row(int.Parse(match.Groups[1].Value));
                    if (target==null) return Stall(stalled);
                    if (match.Groups[2].Value=="done") {
                        if (VerifiedToggle(target))
                            return End("Verified “"+target.Name+"” is "+(target.Checked=="true"?"on.":"off."),target,confirmation:"values");
                        if (!view.Supports(target,effect,task)) return End("Could not confirm the model’s result on this screen.");
                        return End("Model stopped at visible "+target.Role+" “"+target.Name+"”. Check the result.",target);
                    }
                    if (GoalView.NeedsReview(session,target)) {
                        route.Clear();
                        var proposed=view.Choices.Suggestion(target);
                        return proposed==null || RepeatedReview(proposed) ? Stall(stalled) : End("This click requires review.",review:proposed);
                    }
                    if (!target.Follow) return Stall("That control requires review. Choose a single plan.");
                } else if (!scroll) {
                    var plan=view.Choices.Parse(task,reply,goal:true) ?? ReviewedClicks(reply);
                    if (plan==null || plan.Steps.Any(s=>s.ScrollScene!=null) || RepeatedReview(plan)) return Stall(stalled);
                    return End("Review required. Automatic navigation paused.",review:plan);
                }

                if (actions>=MaxMoves) return End(limit);
                // Follow and arrive dispatch the same input. Changing the
                // proposed stopping condition cannot authorize a repeat.
                string move=scroll ? reply : match.Groups[1].Value+" follow";
                if (!visited.Add(view.Labels+"\n"+move) ||
                    target?.Role=="link" && followedLinks.Contains(LinkKey(target)))
                    return Stall("Repeated route detected. Stopped before another input.");
                string action=scroll ? "Scroll "+reply.Substring(2) : "Follow "+target.Role+" “"+target.Name+"”";
                progress((actions+1)+" of "+MaxMoves+" moves · "+action);
                Check();
                if (paused) return End(pause);
                if (Expired) return End(limit);
                string outcome=scroll ?
                    await session.NavigateAsync(new NavigationStep(view.Scene,reply.Substring(2)),token) :
                    await session.FollowAsync(target,token);
                lastToggle=null;
                if (outcome=="dispatched") actions++;
                previous=view;
                view=await Read();
                if (session.Origin!=origin) return End(boundary);
                if (outcome=="unknown") return End("Outcome unknown. Check the target. No input was repeated.");
                if (outcome=="withheld") {
                    literalLinks=null;
                    route.Clear();
                    if (document!=session.Document || view.Waiting || previous.Labels==view.Labels || ++recoveries>2)
                        return End(stalled);
                    history.Add("Input withheld because the controls changed");
                    continue;
                }
                if (outcome!="dispatched") return End(stalled);
                if (!scroll) {
                    if (target.Role=="link") followedLinks.Add(LinkKey(target));
                    effect=null;
                }
                // A followed link may replace the document once. Pin that
                // destination while it renders. A scroll cannot switch pages.
                string destination=scroll?document:null;
                for (int i=0;;i++) {
                    if (session.Origin!=origin || (destination!=null && session.Document!=destination))
                        return End(boundary);
                    if (paused) return End(pause);
                    if (Expired) return End(limit);
                    if (session.Document!=document) destination=session.Document;
                    if (!view.Settling(previous,document!=session.Document)) break;
                    if (i==GoalView.MaxSettleReads) return End(stalled);
                    await Task.Delay(50<<i,token);
                    view=await Read();
                }
                if (!scroll && literalLinks!=null) {
                    if (document==session.Document) literalLinks=null;
                    else AdvanceLiteral(target);
                }
                if (!session.Browser && !view.Scene.Any(n=>n.Id==target.Id && n.Role=="tab" &&
                    n.Name==target.Name && n.Selected==true)) return End("Could not verify the selected tab. Check the window.");
                if (match.Success && match.Groups[2].Value=="arrive") {
                    if (paused) return End(pause);
                    if (Expired) return End(limit);
                    // Some documentation sites show the same long menu above
                    // every article. After a final link changes the document,
                    // look just below an identical menu once, within budget.
                    if (session.Browser && document!=session.Document && view.SameMenu(previous,target) &&
                        session.ScrollDirections.Contains("down") && actions<MaxMoves) {
                        string page=session.Document;
                        progress((actions+1)+" of "+MaxMoves+" moves · Look below the navigation menu");
                        Check();
                        if (paused) return End(pause);
                        if (Expired) return End(limit);
                        var menu=view;
                        string sent=await session.NavigateAsync(new NavigationStep(menu.Scene,"down"),token);
                        if (sent=="dispatched") actions++;
                        view=await Read();
                        if (session.Origin!=origin || session.Document!=page) return End(boundary);
                        if (sent=="unknown") return End("Scroll outcome unknown. Check the screen.");
                        if (sent!="dispatched" || view.Settling(menu,false)) return End(stalled);
                        if (paused) return End(pause);
                        if (Expired) return End(limit);
                        action+=". Scrolled below the navigation menu.";
                    }
                    var proof=view.Arrival(previous,target,document!=session.Document);
                    if (proof!=null)
                        return End("Destination matches visible "+proof.Role+" “"+proof.Name+"”. Check the result.",proof,confirmation:"arrival");
                    action+=". Check the current heading before navigating further.";
                }
                document=session.Document;
                history.Add(action);
            }
            return End(limit);
        }
    }
}
