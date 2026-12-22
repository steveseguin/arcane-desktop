using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ArcaneDesktop
{
    // Each target retains its own v4 pipe, scene identifiers and grants.
    // The letters are local aliases. Window titles and addresses stay local.
    internal sealed class PairScene
    {
        internal sealed class Target
        {
            internal readonly string Side,Document,Origin;
            internal readonly ObservationSession Session;
            internal readonly GoalView View;
            readonly int revision;

            internal Target(string side,ObservationSession session,IReadOnlyList<ObservedControl> rows)
            {
                Side=side;
                Session=session;
                Document=session.Document;
                Origin=session.Origin;
                revision=session.Revision;
                View=new GoalView(rows,session,side);
            }

            internal bool Same(Target other) => Session==other.Session && Document==other.Document &&
                Origin==other.Origin && revision==other.revision && View.Same(other.View);
        }

        internal readonly Target A,B;
        internal readonly string Labels;
        internal Target At(string side) => side=="A" ? A : side=="B" ? B : throw new ArgumentException();
        internal bool Same(PairScene other) => A.Same(other.A) && B.Same(other.B);
        internal bool Available => Labels!="[]" && Labels.Length<=32768;

        PairScene(Target a,Target b)
        {
            A=a;
            B=b;
            Labels="["+string.Join(",",new[]{a.View.Labels,b.View.Labels}.Where(s=>s!="[]")
                .Select(s=>s.Substring(1,s.Length-2)))+"]";
        }

        internal static async Task<PairScene> ReadAsync(ObservationSession a,ObservationSession b,
            Action verify,CancellationToken token)
        {
            if (a==b || b.Browser || !a.Guiding || !b.Guiding) throw new InvalidOperationException();
            token.ThrowIfCancellationRequested();
            verify();
            var scenes=await Task.WhenAll(a.SceneAsync(token),b.SceneAsync(token));
            token.ThrowIfCancellationRequested();
            verify();
            return new PairScene(new Target("A",a,scenes[0]),new Target("B",b,scenes[1]));
        }
    }

    // One bounded goal across two explicitly chosen targets. All ordinary
    // inputs remain single-target NavigationPlans with an independent review.
    internal sealed class PairedGoal
    {
        const string Changed="A target changed. Read both apps again before continuing.";
        const string Stalled="No clear next step. Check both screens or try a simpler request.";
        const string Limit="Goal limit reached. Check both apps before continuing.";
        const string Paused="Paused. Check both apps before starting again.";
        readonly Stopwatch age=Stopwatch.StartNew();
        readonly List<string> history=new List<string>();
        readonly HashSet<string> visited=new HashSet<string>(StringComparer.Ordinal);
        readonly string task;
        ArcaneServer model;
        string modelId,heldReply;
        int moves,calls,waits,changes;
        bool paused;
        NavigationPlan held;
        ActivationEffect effect;
        string effectSide;
        CancellationTokenSource planning;

        internal PairScene Scene {get; private set;}
        internal string ReviewSide {get; private set;}
        internal string ReviewSummary {get; private set;}
        internal TimeSpan Remaining => TimeSpan.FromSeconds(ControlGoal.MaxSeconds)-age.Elapsed;
        bool Expired => Remaining<=TimeSpan.Zero;
        internal bool CanApprove => held!=null && !held.Expired && !Expired && !paused;
        internal bool CanResume => CanApprove && calls<ControlGoal.MaxCalls;

        internal PairedGoal(string task,PairScene initial)
        {
            if (!NavigationChoices.ValidTask(task) || !initial.Available) throw new ArgumentException();
            this.task=task;
            Scene=initial;
        }

        internal void Pause() { paused=true; planning?.Cancel(); }

        GoalResult End(string message,string evidence=null)
        {
            return new GoalResult {Message=message,Review=held,Evidence=evidence,Calls=calls,Actions=moves};
        }

        void Check(Action verify,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Scene.A.Session.Closed.ThrowIfCancellationRequested();
            Scene.B.Session.Closed.ThrowIfCancellationRequested();
            verify();
            if (model.Model!=modelId || model.UsesKeeper) throw new InvalidOperationException();
        }

        async Task<PairScene> Read(Action verify,CancellationToken token) =>
            await PairScene.ReadAsync(Scene.A.Session,Scene.B.Session,()=>Check(verify,token),token);

        internal Task<GoalResult> RunAsync(ArcaneServer connection,Action verify,Action<string> progress,CancellationToken token)
        {
            if (model!=null) throw new InvalidOperationException();
            model=connection;
            modelId=connection.Model;
            return Continue(verify,progress,token);
        }

        // A transfer never accepts text supplied by the model. Resolve both
        // exact IDs and run the same label and field policy as Inspect controls.
        internal static NavigationPlan ParseReview(PairScene scene,string task,string reply,out string summary)
        {
            summary=null;
            if (!NavigationChoices.ValidTask(task) || string.IsNullOrEmpty(reply) || reply.Length>1024) return null;
            var copy=Regex.Match(reply,@"\A([AB])([1-9][0-9]{0,2}) copy ([AB])([1-9][0-9]{0,2})\z");
            if (copy.Success) {
                var to=scene.At(copy.Groups[1].Value);
                var from=scene.At(copy.Groups[3].Value);
                if (from==to) return null;
                var source=from.View.Row(int.Parse(copy.Groups[4].Value));
                var field=to.View.Row(int.Parse(copy.Groups[2].Value));
                var draft=ControlRequest.Draft(source,from.View.Scene,field,to.View.Scene);
                if (draft==null || !to.View.Choices.Items.Contains(field)) return null;
                summary="Copy “"+draft.Text+"” from "+from.Side+" into “"+field.Name+"” in "+to.Side+".";
                return new NavigationPlan(new[]{new NavigationStep(field,"fill",draft.Text)});
            }
            var lines=reply.Split('\n');
            if (lines.Length>6 || (reply[0]!='A' && reply[0]!='B') ||
                lines.Any(s=>s.Length<2 || s[0]!=reply[0])) return null;
            var target=scene.At(reply.Substring(0,1));
            if (lines.Any(s=>s.Substring(1)=="finish")) return null;
            var plan=target.View.Choices.Parse(task,string.Join("\n",lines.Select(s=>s.Substring(1))),goal:true);
            if (plan==null || plan.Steps.Any(s=>s.ScrollScene!=null)) return null;
            summary=target.Side+" · "+plan.Summary;
            return plan;
        }

        GoalResult Hold(string reply)
        {
            held=ParseReview(Scene,task,reply,out string summary);
            if (held==null) return End(Stalled);
            heldReply=reply;
            ReviewSide=reply.Substring(0,1);
            ReviewSummary=summary;
            return End("Review required.");
        }

        // Retain only an instruction to propose a draft, never a future
        // control ID. The destination scene must be unchanged. Ambiguous,
        // ineligible or unseen labels require a new planning decision.
        static int NewLabel(PairScene.Target before,PairScene.Target after,string role)
        {
            var existing=new HashSet<string>(before.View.Scene.Select(n=>n.Name.Trim()),StringComparer.OrdinalIgnoreCase);
            var candidates=after.View.Scene.Where(n=>n.Role==role && !string.IsNullOrWhiteSpace(n.Name) &&
                !existing.Contains(n.Name.Trim())).Take(2).ToList();
            if (candidates.Count!=1 || !ControlRequest.DraftSource(candidates[0],after.View.Scene)) return 0;
            for (int i=1;after.View.Row(i)!=null;i++)
                if (after.View.Row(i)==candidates[0]) return i;
            return 0;
        }

        internal async Task<GoalResult> RunReviewedAsync(NavigationPlan plan,bool resume,Action verify,
            Action<string> progress,CancellationToken token)
        {
            if (plan!=held || !CanApprove || (resume && !CanResume))
                throw new InvalidOperationException("Review expired.");
            held=null;
            var before=Scene;
            Scene=await Read(verify,token);
            if (!before.Same(Scene)) return End(Changed);
            // Fresh observations replace object references even when nothing
            // changed. Rebind the proposal, never carry an earlier grant over.
            var current=ParseReview(Scene,task,heldReply,out string summary);
            if (current==null || ReviewSummary!=summary) return End(Changed);
            if (paused) return End(Paused);
            if (plan.Expired || Expired) return End(Limit);
            var target=Scene.At(ReviewSide);
            var outcome=await current.RunAsync(target.Session,()=>Check(verify,token),token,
                ()=>paused || plan.Expired || Expired);
            var other=target==Scene.A ? Scene.B : Scene.A;
            string document=target.Session.Document;
            Scene=await Read(verify,token);
            if (outcome.Completed!=current.Steps.Count) return End(outcome.Message);
            if (Scene.A.Origin!=before.A.Origin || document!=Scene.At(ReviewSide).Document || !other.Same(Scene.At(other.Side)))
                return End("Input sent. The other app or site changed. Check both screens.");
            if (!resume || paused) return End(outcome.Message);
            var updated=Scene.At(ReviewSide);
            effect=outcome.Effect;
            effectSide=ReviewSide;
            if (Expired) return End(Limit);
            if (effect?.Blocked==true) return End(outcome.Message);
            if (effect==null && outcome.VerifiedEdit==null) return End(outcome.Message);
            if (effect?.Conflict(updated.View.Scene)==true) return End(Changed);
            if (current.Final && effect?.Proof!=null) {
                if (!effect.Supports(effect.Proof,updated.View.Scene,task)) return End(Changed);
                return End(ReviewSide+" · "+effect.Message,effect.Proof.Name);
            }
            if (target.Session.WindowLayers && current.Steps.Last().Operation=="activate" &&
                (updated.View.Waiting || target.View.Same(updated.View) && effect?.TextProgress!=true))
                return End("Click sent. Check both apps before continuing.");
            bool copy=Regex.IsMatch(heldReply,@"\A[AB][0-9]+ copy ");
            foreach (var step in current.Steps)
                history.Add(ReviewSide+(copy ? " copied to "+step.Target.Name : " "+step.Receipt));
            return await Continue(verify,progress,token);
        }

        async Task<GoalResult> Continue(Action verify,Action<string> progress,CancellationToken token)
        {
            // Only the initial user preview can have aged here. Later iterations
            // start with the fresh pair just read after an action or decision.
            if (calls==0) {
                var preview=Scene;
                Scene=await Read(verify,token);
                if (!preview.Same(Scene)) return End(Changed);
            }
            while (calls<ControlGoal.MaxCalls && !Expired) {
                if (paused) return End(Paused);
                Check(verify,token);
                if (!Scene.Available) return End(Changed);
                progress("Checking both apps · "+(++calls)+" of "+ControlGoal.MaxCalls+" model calls");
                string reply;
                using (var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    deadline.CancelAfter(Math.Max(1,ControlGoal.MaxSeconds*1000-(int)age.ElapsedMilliseconds));
                    try {
                        planning=deadline;
                        reply=(await model.PlanControlsAsync(task,Scene.Labels,deadline.Token,history.ToArray(),paired:true))
                            .Replace("\r\n","\n").Trim('\n');
                    } catch (OperationCanceledException) when (!token.IsCancellationRequested) { return End(paused?Paused:Limit); }
                    catch (Exception ex) when (ex is System.IO.IOException || ex is TimeoutException) {
                        return End("Could not get a complete answer. Check both apps and the connection before starting again.");
                    }
                    finally { planning=null; }
                }
                if (paused) return End(Paused);
                if (reply=="wait" && ++waits<=2) await Task.Delay(250,token);
                var before=Scene;
                Scene=await Read(verify,token);
                if (paused) return End(Paused);
                if (Expired) return End(Limit);
                if (before.A.Document!=Scene.A.Document || before.A.Origin!=Scene.A.Origin ||
                    before.B.Document!=Scene.B.Document) return End(Changed);
                if (effect?.Conflict(Scene.At(effectSide).View.Scene)==true) return End(Changed);
                if (!before.Same(Scene)) {
                    if (++changes>2) return End(Changed);
                    history.Add("Screen changed. Previous answer discarded.");
                    continue;
                }
                if (reply=="wait" && waits<=2) { history.Add("Waited for content"); continue; }
                var transfer=Regex.Match(reply,@"\A([AB])[1-9][0-9]{0,2} follow\n([AB])([1-9][0-9]{0,2}) copy new (heading|text|status)\z");
                if (transfer.Success) {
                    string destination=transfer.Groups[2].Value;
                    var view=Scene.At(destination).View;
                    var field=view.Row(int.Parse(transfer.Groups[3].Value));
                    if (destination==transfer.Groups[1].Value || !view.Choices.Items.Contains(field) ||
                        !ControlRequest.DraftTargets(view.Scene).Contains(field)) return End(Stalled);
                    reply=reply.Split('\n')[0];
                }
                var move=Regex.Match(reply,@"\A([AB])([1-9][0-9]{0,2}) (follow|arrive|done)\z");
                bool scroll=reply=="A0 up" || reply=="A0 down";
                if (!scroll && !move.Success) return Hold(reply);
                var target=scroll ? Scene.A : Scene.At(move.Groups[1].Value);
                var row=scroll ? null : target.View.Row(int.Parse(move.Groups[2].Value));
                string op=scroll ? reply.Substring(3) : move.Groups[3].Value;
                if (op=="done")
                    return (effect==null || target.Side==effectSide) && target.View.Supports(row,effect,task) ?
                        End(target.Side+" shows “"+row.Name+"”. Check the result.",row.Name) : End(Stalled);
                if (!transfer.Success && GoalView.NeedsReview(target.Session,row))
                    return Hold(target.Side+move.Groups[2].Value+" activate");
                if (scroll ? !target.Session.Browser || !target.Session.ScrollDirections.Contains(op) : row?.Follow!=true)
                    return End(Stalled);
                if (moves>=ControlGoal.MaxMoves) return End(Limit);
                if (!visited.Add(target.View.Labels+"\n"+(scroll?reply:target.Side+row.Id))) return End(Stalled);
                progress(target.Side+" · "+(scroll?"Scroll "+op:"Follow “"+row.Name+"”"));
                Check(verify,token);
                if (paused) return End(Paused);
                string status=scroll ?
                    await target.Session.NavigateAsync(new NavigationStep(target.View.Scene,op),token) :
                    await target.Session.FollowAsync(row,token);
                if (status=="dispatched") moves++;
                var other=target==Scene.A ? Scene.B : Scene.A;
                Scene=await Read(verify,token);
                if (status=="unknown") return End("Outcome unknown. Check both apps. No input was repeated.");
                if (status=="withheld") {
                    var current=Scene.At(target.Side);
                    if (!other.Same(Scene.At(other.Side)) || current.Document!=target.Document ||
                        current.Origin!=target.Origin || current.View.Waiting || current.View.Labels==target.View.Labels ||
                        ++changes>2) return End(Changed);
                    // Discard the entire move, including any pending transfer.
                    // Only a new model decision can use the updated labels.
                    history.Add("Input withheld because the controls changed. Use only the current rows.");
                    continue;
                }
                if (status!="dispatched") return End(Changed);
                if (!scroll) effect=null;
                string destinationDocument=scroll?target.Document:null;
                for (int i=0;;i++) {
                    var after=Scene.At(target.Side);
                    if (after.Origin!=target.Origin || !other.Same(Scene.At(other.Side)) ||
                        (destinationDocument!=null && after.Document!=destinationDocument)) return End(Changed);
                    if (paused) return End(Paused);
                    if (Expired) return End(Limit);
                    if (after.Document!=target.Document) destinationDocument=after.Document;
                    if (!after.View.Settling(target.View,after.Document!=target.Document)) break;
                    if (i==GoalView.MaxSettleReads) return End(Stalled);
                    await Task.Delay(50<<i,token);
                    Scene=await Read(verify,token);
                }
                var reached=Scene.At(target.Side);
                if (!target.Session.Browser && !reached.View.Scene.Any(n=>n.Id==row.Id && n.Role=="tab" &&
                    n.Name==row.Name && n.Selected==true)) return End("Could not verify the selected tab.");
                if (paused) return End(Paused);
                if (Expired) return End(Limit);
                history.Add(target.Side+(scroll?" scrolled "+op:" followed "+row.Name));
                if (transfer.Success) {
                    int source=NewLabel(target,reached,transfer.Groups[4].Value);
                    if (source>0)
                        return Hold(other.Side+transfer.Groups[3].Value+" copy "+target.Side+source);
                }
                if (op=="arrive") {
                    var proof=reached.View.Arrival(target.View,row,target.Document!=reached.Document);
                    if (proof!=null) return End(target.Side+" shows “"+proof.Name+"”. Check the result.",proof.Name);
                }
            }
            return End(Limit);
        }
    }
}
