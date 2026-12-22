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
            readonly Button ask,example;
            readonly Expander modelPanel;
            readonly ObservationSession session;
            readonly ArcaneServer model;
            NavigationChoices choices;
            NavigationPlan proposal;
            bool busy;

            internal ControlNavigator(ChatWindow chat,AppPages ui,ObservationSession session,Action<bool> reading,
                Action verify,Action<IReadOnlyList<ObservedControl>> publish,Func<string,Task> stop,
                string window,TextBlock status)
            {
                this.session=session;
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
                } else chat.AppHint(compose,"For natural language planning, connect a model without ctxkeeper before opening Apps.");
                Body.Children.Add(review);
                summary=chat.AppHint(review,"");
                summary.Name="NavigationPlan";
                summary.Foreground=chat.Brush("Ink");
                chat.AppHint(review,"Check every step. Input can submit data or trigger other actions. Approval expires in 30 seconds.");
                var buttons=new WrapPanel();
                review.Children.Add(buttons);
                var approve=chat.AppAction(buttons,"Run once",primary:true);
                approve.Name="ApproveNavigation";
                chat.AppAction(buttons,"Discard",()=>{ Discard(); task.Focus(); }).Name="DiscardNavigation";
                feedback=chat.AppHint(Body,"");
                feedback.Name="NavigationResult";
                expiry.Interval=TimeSpan.FromSeconds(30);
                expiry.Tick+=(_,e)=>{ Discard(); Tell("Review expired. Plan again to continue."); };
                task.TextChanged+=(_,e)=>Discard();
                local.Click+=async (_,e)=>await Plan(false);
                task.KeyDown+=async (_,e)=>{
                    if (e.Key!=Key.Enter) return;
                    e.Handled=true;
                    if (!e.IsRepeat) await Plan(false);
                };
                approve.Click+=async (_,e)=>await Run();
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
                        if (send) {
                            Tell("Waiting for the connected model…");
                            source="Model suggestion";
                            string answer=await model.PlanControlsAsync(request,original.Labels,token);
                            if (model!=chat.server || token.IsCancellationRequested) return;
                            plan=original.Parse(request,answer);
                        } else {
                            source="Local command";
                            plan=original.Local(request);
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
                        proposal=plan;
                        string target=Regex.Replace(window ?? (session.Origin=="about:blank" ? "Temporary tab (about:blank)" : session.Origin),
                            @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ");
                        string timing=timer.ElapsedMilliseconds>0 ? timer.ElapsedMilliseconds+" ms" : "<1 ms";
                        summary.Text=source+" · "+timing+"\n"+target+"\n\n"+plan.Summary;
                        Tell("");
                        compose.Visibility=Visibility.Collapsed;
                        review.Visibility=Visibility.Visible;
                        expiry.Start();
                        review.BringIntoView();
                    } catch (Exception) {
                        if (token.IsCancellationRequested) return;
                        if (session.Closed.IsCancellationRequested) await stop("Cylon disconnected. Read the target again.");
                        else Tell("Could not build a plan. Check the target and model or try a local command.");
                    } finally { if (!token.IsCancellationRequested) Busy(false); }
                }
                async Task Run() {
                    var plan=proposal;
                    if (busy || token.IsCancellationRequested || plan==null) return;
                    if (plan.Expired) { Discard(); Tell("Review expired. Plan again."); return; }
                    expiry.Stop();
                    proposal=null;
                    Pending=true;
                    Busy(true);
                    var timer=Stopwatch.StartNew();
                    try {
                        Tell("Running reviewed steps…");
                        var result=await plan.RunAsync(session,verify,token);
                        if (token.IsCancellationRequested) return;
                        Pending=false;
                        publish(result.Scene);
                        status.Text=result.Scene.Count+" items · Updated after input";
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
                bool practice=session.Origin=="about:blank" && scene.Any(n=>n.Name=="Sound check");
                example.Visibility=practice?Visibility.Visible:Visibility.Collapsed;
                help.Text=practice ?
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
            }

            internal void Close()
            {
                lifetime.Cancel();
                lifetime.Dispose();
                Discard();
                choices=null;
                task.Clear();
                labels?.Clear();
            }
        }
    }
}
