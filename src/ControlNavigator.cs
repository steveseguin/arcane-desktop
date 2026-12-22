using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Planning, sending labels and dispatching input are distinct user gestures.
        sealed class ControlNavigator
        {
            internal readonly StackPanel Body=new StackPanel();
            internal bool Pending {get; private set;}
            readonly CancellationTokenSource lifetime;
            readonly DispatcherTimer expiry=new DispatcherTimer();
            readonly StackPanel review=new StackPanel(),compose=new StackPanel();
            readonly TextBox task,labels;
            readonly TextBlock summary,feedback,sharing,help;
            readonly Button ask,example,resume;
            readonly Expander modelPanel,goalPanel;
            readonly TextBlock goalScope;
            readonly TextBox goalLabels;
            readonly Button startGoal;
            ControlGoal continuation;
            IReadOnlyList<ObservedControl> displayed;
            readonly ObservationSession session;
            readonly string windowLabel;
            readonly ArcaneServer model;
            NavigationChoices choices;
            NavigationPlan proposal;
            string[] localSteps;
            readonly Button nextLocal;
            bool busy;

            internal ControlNavigator(ChatWindow chat,AppPages ui,ObservationSession session,Action<bool> reading,
                Action verify,Action<IReadOnlyList<ObservedControl>> publish,Func<string,Task> stop,
                string window,TextBlock status,bool allowGoals)
            {
                this.session=session;
                windowLabel=Regex.Replace(window ?? "",@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ");
                lifetime=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed);
                var token=lifetime.Token;
                Body.Children.Add(compose);
                help=chat.AppHint(compose,"");
                task=AppField(compose,58);
                task.Name="NavigationTask";
                task.AcceptsReturn=false;
                AutomationProperties.SetName(task,"Navigation task");
                var controls=new WrapPanel();
                compose.Children.Add(controls);
                var local=chat.AppAction(controls,"Plan locally",primary:true);
                local.Name="PlanLocally";
                var dictate=chat.AppAction(controls,"Dictate");
                dictate.Name="DictateNavigation";
                example=chat.AppAction(controls,"Load example",()=>{
                    task.Text="fill Workspace name with Studio; check Live captions; click Save settings";
                    task.Focus();
                });
                example.Name="NavigationExample";
                dictate.Click+=async (_,e)=>{
                    if (busy || token.IsCancellationRequested || proposal!=null) return;
                    if (!chat.speech.Whisper.Ready || !Microphone.HasInput) {
                        Tell("Set up local Whisper and a microphone to dictate.");
                        return;
                    }
                    Busy(true);
                    Tell("Listening locally… Pause when finished.");
                    try {
                        string transcript=await chat.PeerWords(token,english:true);
                        if (token.IsCancellationRequested) return;
                        if (string.IsNullOrWhiteSpace(transcript) || transcript.Length>512) {
                            Tell("Try a shorter request.");
                            return;
                        }
                        task.Text=transcript.Trim().TrimEnd('.');
                        Tell("Check your words before planning.");
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) Tell("Could not hear a task. Check your microphone.");
                    } finally { if (!token.IsCancellationRequested) Busy(false); }
                };
                model=chat.server;
                if (model!=null && !model.UsesKeeper && !string.IsNullOrWhiteSpace(model.Model)) {
                    var preview=new StackPanel();
                    modelPanel=new Expander {Header="Ask connected model…",Content=preview,Name="ReviewNavigationLabels",
                        Margin=new Thickness(0,6,0,4)};
                    compose.Children.Add(modelPanel);
                    sharing=chat.AppHint(preview,"");
                    labels=chat.AppResult("");
                    AutomationProperties.SetName(labels,"Control labels and states to send");
                    preview.Children.Add(labels);
                    ask=chat.AppAction(preview,"Send task and labels");
                    ask.Name="AskNavigationModel";
                    ask.Click+=async (_,e)=>await Plan(true);
                    modelPanel.Expanded+=(_,e)=>ask.Dispatcher.InvokeAsync(()=>{
                        if (ask.IsVisible && !token.IsCancellationRequested) ui.Body.ScrollToEnd();
                    },DispatcherPriority.Loaded);
                    if (allowGoals && session.Guiding) {
                        var goal=new StackPanel();
                        goalPanel=new Expander {Header="Follow a goal…",Content=goal,Name="ReviewGoal",
                            Margin=new Thickness(0,4,0,4)};
                        compose.Children.Add(goalPanel);
                        goalScope=chat.AppHint(goal,"");
                        goalLabels=chat.AppResult("");
                        AutomationProperties.SetName(goalLabels,"First screen for this goal");
                        goal.Children.Add(goalLabels);
                        startGoal=chat.AppAction(goal,"Approve and start goal",primary:true);
                        startGoal.Name="StartGoal";
                        startGoal.Click+=async (_,e)=>await Follow(false);
                        modelPanel.Expanded+=(_,e)=>goalPanel.IsExpanded=false;
                        goalPanel.Expanded+=(_,e)=>{
                            modelPanel.IsExpanded=false;
                            goalPanel.Focus();
                            startGoal.Dispatcher.InvokeAsync(()=>{
                                if (goalPanel.IsExpanded && !token.IsCancellationRequested) ui.Body.ScrollToEnd();
                            },DispatcherPriority.ContextIdle);
                        };
                    }
                } else chat.AppHint(compose,"For natural language planning, connect a model without ctxkeeper before opening Apps.");
                Body.Children.Add(review);
                summary=chat.AppHint(review,"");
                summary.Name="NavigationPlan";
                summary.Foreground=chat.Brush("Ink");
                chat.AppHint(review,"Check every step. Input can submit data or trigger other actions. Approval lasts up to 30 seconds and ends when a goal times out.");
                var buttons=new WrapPanel();
                review.Children.Add(buttons);
                var approve=chat.AppAction(buttons,"Run once",primary:true);
                approve.Name="ApproveNavigation";
                nextLocal=chat.AppAction(buttons,"Run and review next");
                nextLocal.Name="NextLocal";
                nextLocal.Click+=async (_,e)=>await Run(true);
                resume=chat.AppAction(buttons,"Run and resume goal");
                resume.Name="ResumeGoal";
                resume.Click+=async (_,e)=>await Follow(true);
                chat.AppAction(buttons,"Discard",()=>{ Discard(); task.Focus(); }).Name="DiscardNavigation";
                feedback=chat.AppHint(Body,"");
                feedback.Name="NavigationResult";
                expiry.Tick+=(_,e)=>{ Discard(); Tell("Review expired. Plan again to continue."); };
                task.TextChanged+=(_,e)=>Discard();
                local.Click+=async (_,e)=>await Plan(false);
                task.KeyDown+=async (_,e)=>{
                    if (e.Key!=Key.Enter) return;
                    e.Handled=true;
                    if (!e.IsRepeat) await Plan(false);
                };
                approve.Click+=async (_,e)=>await Run(false);
                Discard();
                Body.Visibility=Visibility.Collapsed;

                void Busy(bool value) {
                    busy=value;
                    reading(value);
                }
                async Task Plan(bool send) {
                    if (busy || token.IsCancellationRequested || proposal!=null || choices==null ||
                        (send && (modelPanel?.IsExpanded!=true || model!=chat.server || !ask.IsEnabled))) return;
                    string request=task.Text.Trim();
                    if (!NavigationChoices.ValidTask(request)) {
                        Tell("Use a single line of up to 512 characters. Leave out passwords, codes and keys.");
                        return;
                    }
                    var original=choices;
                    var timer=Stopwatch.StartNew();
                    Busy(true);
                    try {
                        verify();
                        NavigationPlan plan;
                        string source;
                        string[] sequence=null;
                        if (send) {
                            Tell("Waiting for the connected model…");
                            source="Model suggestion";
                            string answer=await model.PlanControlsAsync(request,original.Labels,token);
                            if (model!=chat.server || token.IsCancellationRequested) return;
                            plan=original.Parse(request,answer);
                        } else {
                            source="Local command";
                            plan=original.Local(request);
                            if (plan==null && session.WindowLayers) {
                                sequence=LocalClicks.Parse(request);
                                if (sequence!=null) plan=original.Local(sequence[0]);
                            }
                            if (plan==null && !Regex.IsMatch(request,@"[;]|\b(then|and|fill|set|check|uncheck|turn)\b",RegexOptions.IgnoreCase)) {
                                source="Cylon suggestion";
                                plan=original.Suggestion(await session.SuggestAsync(request,token));
                            }
                        }
                        if (token.IsCancellationRequested || choices!=original || task.Text.Trim()!=request) return;
                        verify();
                        if (plan==null) {
                            Tell(send ? "No usable plan. Check the labels or try a simpler task." :
                                "No match. Use a unique label, with one button or link at the end.");
                            return;
                        }
                        ShowProposal(plan,source,timer,sequence:sequence);
                    } catch (Exception) {
                        if (token.IsCancellationRequested) return;
                        if (session.Closed.IsCancellationRequested) await stop("Cylon disconnected. Read the target again.");
                        else Tell("Could not build a plan. Check the target and model or try a local command.");
                    } finally { if (!token.IsCancellationRequested) Busy(false); }
                }
                void ShowProposal(NavigationPlan plan,string source,Stopwatch timer,ControlGoal goal=null,string[] sequence=null) {
                    var remaining=goal?.Remaining ?? TimeSpan.FromSeconds(30);
                    if (remaining<=TimeSpan.Zero) { Discard(); Tell("Goal expired. Check the target before starting again."); return; }
                    expiry.Interval=remaining<TimeSpan.FromSeconds(30)?remaining:TimeSpan.FromSeconds(30);
                    proposal=plan;
                    continuation=goal;
                    localSteps=sequence;
                    nextLocal.Visibility=sequence?.Length>1 ? Visibility.Visible : Visibility.Collapsed;
                    string target=session.Browser ? (session.Origin=="about:blank" ? "Temporary tab (about:blank)" : session.Origin) : windowLabel+session.LayerLabel;
                    string timing=timer.ElapsedMilliseconds>0 ? timer.ElapsedMilliseconds+" ms" : "<1 ms";
                    summary.Text=source+" · "+timing+"\n"+target+"\n\n"+plan.Summary;
                    if (sequence?.Length>1) summary.Text+="\n\nThe next step will need a separate review.\n"+sequence[1];
                    resume.Visibility=goal?.CanResume==true ? Visibility.Visible : Visibility.Collapsed;
                    Tell("");
                    compose.Visibility=Visibility.Collapsed;
                    review.Visibility=Visibility.Visible;
                    expiry.Start();
                    review.BringIntoView();
                }
                async Task Follow(bool continuing) {
                    if (busy || token.IsCancellationRequested || !session.Guiding || model!=chat.server ||
                        displayed==null || (continuing ? continuation==null || proposal==null :
                            proposal!=null || goalPanel?.IsExpanded!=true || !startGoal.IsEnabled)) return;
                    string request=task.Text.Trim();
                    if (!NavigationChoices.ValidTask(request)) {
                        Tell("Use a single line of up to 512 characters. Leave out passwords, codes and keys.");
                        return;
                    }
                    if (continuing && !continuation.CanResume) {
                        Discard(); Tell("Goal expired. Check the target before starting again."); return;
                    }
                    var goal=continuing?continuation:new ControlGoal(request,session,displayed);
                    var plan=proposal;
                    Discard();
                    goalPanel.IsExpanded=false;
                    Busy(true);
                    Pending=true;
                    var pause=chat.AppAction(ui.Actions,"Pause",goal.Pause);
                    pause.Name="PauseGoal";
                    var timer=Stopwatch.StartNew();
                    try {
                        void VerifyGoal() {
                            verify();
                            if (chat.server!=model || task.Text.Trim()!=request) throw new InvalidOperationException();
                        }
                        Tell(continuing ? "Running reviewed steps…" : "Checking the first screen…");
                        var result=continuing ? await goal.RunReviewedAsync(plan,VerifyGoal,Tell,token) :
                            await goal.RunAsync(model,VerifyGoal,Tell,token);
                        if (token.IsCancellationRequested) return;
                        Pending=false;
                        publish(result.Scene);
                        string count=result.Actions+" automatic "+(result.Actions==1?"move":"moves")+" · "+
                            result.Calls+" model "+(result.Calls==1?"call":"calls");
                        status.Text=count;
                        if (result.Review!=null) ShowProposal(result.Review,"Goal paused for review",timer,goal);
                        else Tell(result.Message+"\n"+count+" · "+timer.Elapsed.TotalSeconds.ToString("0.0")+" s");
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) await stop("Goal interrupted. Check the target before starting again.");
                    } finally {
                        ui.Actions.Children.Remove(pause);
                        if (!token.IsCancellationRequested) Busy(false);
                    }
                }
                async Task Run(bool next) {
                    var plan=proposal;
                    var sequence=localSteps;
                    string request=task.Text;
                    if (busy || token.IsCancellationRequested || plan==null ||
                        (next && (sequence==null || sequence.Length<2))) return;
                    if (plan.Expired || (continuation!=null && continuation.Remaining<=TimeSpan.Zero)) {
                        Discard(); Tell("Review expired. Plan again."); return;
                    }
                    var goal=continuation;
                    expiry.Stop();
                    proposal=null;
                    Pending=true;
                    Busy(true);
                    var timer=Stopwatch.StartNew();
                    try {
                        Tell("Running reviewed steps…");
                        var result=await plan.RunAsync(session,verify,token,()=>goal!=null && goal.Remaining<=TimeSpan.Zero);
                        if (token.IsCancellationRequested) return;
                        Pending=false;
                        publish(result.Scene);
                        status.Text=result.Scene.Count+" items · Updated after input";
                        if (next && result.Completed==plan.Steps.Count && task.Text==request) {
                            var remaining=sequence.Skip(1).ToArray();
                            task.Text=string.Join("; ",remaining);
                            var following=choices.Local(remaining[0]);
                            if (following!=null && !NavigationChoices.Busy(result.Scene)) {
                                ShowProposal(following,"Local command",timer,sequence:remaining);
                            } else Tell("Step sent. Check the updated controls before planning the remaining steps.");
                            return;
                        }
                        if (result.Completed==plan.Steps.Count) task.Clear();
                        string message=result.Message+" · "+timer.ElapsedMilliseconds+" ms";
                        var notice=result.Scene.FirstOrDefault(n=>n.Role=="status" && n.Name.Length>0 && n.Name.Length<=120);
                        if (notice!=null) message+="\nTarget status “"+Regex.Replace(notice.Name,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ")+"”";
                        Tell(message);
                    } catch (Exception) {
                        if (!token.IsCancellationRequested) await stop("Check the target before trying again.");
                    } finally { if (!token.IsCancellationRequested) Busy(false); }
                }
            }

            void Tell(string message)
            {
                feedback.Text=message;
                feedback.Visibility=message.Length>0 ? Visibility.Visible : Visibility.Collapsed;
                if (message.Length>0) feedback.BringIntoView();
            }

            internal void Discard()
            {
                proposal=null;
                localSteps=null;
                continuation=null;
                expiry.Stop();
                summary.Text="";
                compose.Visibility=Visibility.Visible;
                review.Visibility=Visibility.Collapsed;
                Tell("");
            }

            internal void Update(IReadOnlyList<ObservedControl> scene)
            {
                Discard();
                Body.Visibility=Visibility.Visible;
                choices=new NavigationChoices(scene,session.Browser);
                displayed=scene;
                bool practice=session.Origin=="about:blank" && scene.Any(n=>n.Name=="Sound check");
                example.Visibility=practice?Visibility.Visible:Visibility.Collapsed;
                help.Text=session.WindowLayers ?
                    "For a local sequence, try “click Tools then click Preferences”. Each click needs a separate review." :
                    practice ?
                    "Load the Sound Check example to practice. To visit a site, type an address in the browser and choose Read controls." :
                    "Try “fill Profile name with Studio; check Live captions; click Preview”."+
                    (session.Browser?" Use “scroll down” for more.":"")+" Use empty fields and leave out secrets.";
                if (modelPanel==null) return;
                modelPanel.IsExpanded=false;
                labels.Text=choices.Preview;
                labels.ScrollToHome();
                ask.IsEnabled=choices.Items.Count>0 || session.Browser;
                string destination=Regex.Replace(model.Model+" at "+model.Address,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ");
                sharing.Text="Your task and "+(choices.Truncated?"the first ":"")+choices.Items.Count+
                    " labels and states"+(session.Browser?" plus a scroll option":"")+" will go to "+destination+
                    ". Labels may contain private text. Review before sending.";
                if (goalPanel!=null) {
                    goalPanel.IsExpanded=false;
                    var view=new GoalView(scene,session);
                    goalLabels.Text=view.Preview;
                    goalLabels.ScrollToHome();
                    startGoal.IsEnabled=view.Labels!="[]";
                    goalScope.Text=(session.Browser ? "Allow scrolling and following eligible links on "+
                        (practice?"the practice page":session.Origin)+
                        ". Links can have effects or redirect. A different site ends the goal." :
                        "Allow tab selection in "+windowLabel+session.LayerLabel+". This can trigger app actions."+
                        (session.WindowLayers?" This includes menus and modal dialogs owned by the selected window.":""))+
                        "\nSend your goal, moves and visible labels, states, headings and status from each screen to "+
                        destination+". These may include private text. Buttons and edits pause for review."+
                        "\nUp to "+ControlGoal.MaxMoves+" moves, "+ControlGoal.MaxCalls+" model calls and "+
                        ControlGoal.MaxSeconds+" seconds.\n\nFirst screen";
                }
            }

            internal void Close()
            {
                lifetime.Cancel();
                lifetime.Dispose();
                Discard();
                choices=null;
                displayed=null;
                task.Clear();
                labels?.Clear();
                goalLabels?.Clear();
            }
        }
    }
}
