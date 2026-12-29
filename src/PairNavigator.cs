using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        static CheckBox VisualButtonLabels() => new CheckBox {
            Name="VisualButtonLabels",Margin=new Thickness(0,8,0,5),
            Content=new TextBlock {TextWrapping=TextWrapping.Wrap,MaxWidth=400,
                Text="Read unnamed Windows buttons with local OCR (updated v4 pack). Cylon renders the chosen window locally. Recognized labels may be private or wrong and are shared with approved plans. Check before clicking."}
        };

        void PairNavigator(AppPages ui,Action back,ArcaneServer model,string observer)
        {
            var page=new StackPanel {Name="PairNavigator"};
            ui.Show("Work across two apps",page,back);
            var setup=new StackPanel();
            page.Children.Add(setup);
            AppHint(setup,"Choose a temporary browser and one open window, or two different windows. Use a v4 pack. Window titles and the list stay on this PC.");
            var useWeb=new CheckBox {Name="PairBrowser",Content="Use a temporary browser for A",IsChecked=true};
            setup.Children.Add(useWeb);
            var address=AppField(setup);
            address.Name="PairAddress";
            AutomationProperties.SetName(address,"Starting web address for A");
            var webHint=AppHint(setup,"A · Enter a web address or leave blank for the practice page.");
            var list=AppAction(setup,"List open windows");
            list.Name="PairList";
            var windowA=new StackPanel();
            setup.Children.Add(windowA);
            var windowB=new StackPanel();
            setup.Children.Add(windowB);
            var options=new List<WindowView>();
            ComboBox Picker(StackPanel panel,string side) {
                AppHint(panel,side+" · Find a window by title, then select it.");
                var filter=AppField(panel);
                filter.Name="Filter"+side;
                AutomationProperties.SetName(filter,"Filter windows for "+side);
                var pick=new ComboBox {Name="Window"+side,DisplayMemberPath=nameof(WindowView.ObservationLabel),
                    Height=36,Margin=new Thickness(0,4,0,6),Padding=new Thickness(5)};
                AutomationProperties.SetName(pick,"Choose window "+side);
                panel.Children.Add(pick);
                filter.TextChanged+=(_,e)=>{
                    pick.SelectedIndex=-1;
                    pick.ItemsSource=options.Where(w=>w.ToString().IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToList();
                };
                return pick;
            }
            var first=Picker(windowA,"A");
            var second=Picker(windowB,"B");
            void Mode() {
                bool web=useWeb.IsChecked==true;
                address.Visibility=webHint.Visibility=web?Visibility.Visible:Visibility.Collapsed;
                windowA.Visibility=web?Visibility.Collapsed:Visibility.Visible;
                if (web) first.SelectedIndex=-1;
            }
            Mode();
            useWeb.Checked+=(_,e)=>Mode();
            useWeb.Unchecked+=(_,e)=>Mode();
            var visual=VisualButtonLabels();
            var layers=WindowLayersOption();
            setup.Children.Add(layers);
            setup.Children.Add(visual);
            var open=AppAction(setup,"Read both apps",primary:true);
            open.Name="PairOpen";

            var live=new StackPanel {Visibility=Visibility.Collapsed};
            page.Children.Add(live);
            var preview=new StackPanel();
            live.Children.Add(preview);
            var scope=AppHint(preview,"");
            scope.Name="PairScope";
            var labels=AppResult("");
            labels.Name="PairLabels";
            labels.MaxHeight=180;
            AutomationProperties.SetName(labels,"Labels for both apps");
            preview.Children.Add(labels);
            var task=AppField(preview,62);
            task.MaxLength=512;
            task.AcceptsReturn=false;
            task.Name="PairTask";
            AutomationProperties.SetName(task,"Goal across both apps");
            AppHint(preview,"Try “Open the project in A and copy its heading into Project name in B.”");
            var buttons=new WrapPanel();
            preview.Children.Add(buttons);
            var start=AppAction(buttons,"Approve and start goal",primary:true);
            start.Name="PairStart";
            var refresh=AppAction(buttons,"Read both again");
            refresh.Name="PairRefresh";

            var review=new StackPanel {Visibility=Visibility.Collapsed};
            live.Children.Add(review);
            var summary=AppHint(review,"");
            summary.Foreground=Brush("Ink");
            summary.Name="PairProposal";
            AppHint(review,"Check both apps and the exact input. Edits can submit data or trigger actions. Approval expires after 30 seconds or when the goal times out, whichever comes first.");
            var decisions=new WrapPanel();
            review.Children.Add(decisions);
            var once=AppAction(decisions,"Run once",primary:true);
            once.Name="PairOnce";
            var resume=AppAction(decisions,"Run and resume goal");
            resume.Name="PairResume";
            var discard=AppAction(decisions,"Discard");
            discard.Name="PairDiscard";
            var note=AppHint(page,"");
            note.Name="PairStatus";
            void Tell(string message) {
                note.Text=message;
                if (message.Length>0) note.BringIntoView();
            }
            var stop=AppAction(ui.Actions,"Stop");
            stop.Name="PairStop";
            var pause=AppAction(ui.Actions,"Pause");
            pause.Name="PairPause";
            stop.Visibility=pause.Visibility=Visibility.Collapsed;
            var expiry=new DispatcherTimer();
            var modelId=model.Model;
            var addressLabel=model.Address;
            bool detached=false,busy=false,stopping=false;
            WindowView left=null,right=null;
            ObservationSession a=null,b=null;
            CancellationTokenSource lifetime=null;
            PairScene scene=null;
            PairedGoal goal=null;
            NavigationPlan pending=null;
            string names="";
            void Busy(bool running) {
                busy=running;
                setup.IsEnabled=live.IsEnabled=!running;
                pause.Visibility=running && goal!=null ? Visibility.Visible : Visibility.Collapsed;
            }
            void Verify() {
                if (detached || lifetime==null || server!=model || model.Model!=modelId ||
                    model.Address!=addressLabel || model.UsesKeeper) throw new InvalidOperationException();
                left?.VerifyObservation();
                right.VerifyObservation();
            }
            void ClearReview() {
                expiry.Stop();
                pending=null;
                summary.Text="";
                preview.Visibility=Visibility.Visible;
                review.Visibility=Visibility.Collapsed;
            }
            void Publish(PairScene next) {
                scene=next;
                ClearReview();
                string Safe(string text) => Regex.Replace(text,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"," ");
                names="A · "+Safe(left?.ObservationLabel ?? scene.A.Origin)+a.LayerLabel+
                    "\nB · "+Safe(right.ObservationLabel)+b.LayerLabel;
                scope.Text=names+"\n\nApproval sends your goal, recent moves and changing labels, short visible text, "+
                    "headings and states from both apps"+(a.WindowLayers || b.WindowLayers?" including menus and dialogs":"")+
                    " to "+Safe(modelId+" at "+addressLabel)+
                    ". They may include private text. Links, scrolling and tab selections can have effects. "+
                    "Other input pauses for review. Up to six moves, eight calls and 90 seconds.";
                labels.Text=scene.A.View.Preview+"\n"+scene.B.View.Preview;
                labels.ScrollToHome();
                start.IsEnabled=scene.Available;
                if (!scene.Available) Tell("No eligible labels or too much text. Choose simpler screens.");
            }

            async Task Stop(string message) {
                if (stopping || lifetime==null) return;
                stopping=true;
                var closing=lifetime;
                lifetime=null;
                closing.Cancel();
                var shutdown=Task.WhenAll(a?.CloseAsync() ?? Task.CompletedTask,b?.CloseAsync() ?? Task.CompletedTask);
                ObserverShutdown=shutdown;
                a=b=null;
                scene=null;
                goal=null;
                left=right=null;
                ui.Interrupt=null;
                ClearReview();
                stop.Visibility=pause.Visibility=live.Visibility=Visibility.Collapsed;
                labels.Clear();
                task.Clear();
                scope.Text=names="";
                options.Clear();
                first.ItemsSource=second.ItemsSource=null;
                first.SelectedIndex=second.SelectedIndex=-1;
                foreach (var box in new[]{windowA,windowB}.SelectMany(p=>p.Children.OfType<TextBox>())) box.Clear();
                address.Clear();
                visual.IsChecked=false;
                layers.IsChecked=false;
                if (!detached) Tell("Closing both observers…");
                try { await shutdown; }
                catch (Exception) { message="Could not confirm shutdown. Check both apps."; }
                closing.Dispose();
                stopping=false;
                if (detached) return;
                setup.Visibility=Visibility.Visible;
                Busy(false);
                Tell(message);
            }
            void Interrupt() => _=Stop(busy?"Stopped. Check both apps for partial changes.":"Stopped. Both previews were cleared.");
            ui.OnAway=Interrupt;
            stop.Click+=(_,e)=>Interrupt();
            pause.Click+=(_,e)=>goal?.Pause();
            ui.PageLeaving=()=>{
                detached=true;
                if (busy && goal!=null) Notice("Goal interrupted. Check both apps.");
                Interrupt();
            };
            list.Click+=(_,e)=>{
                options=WindowView.Choices().OrderBy(w=>w.ToString(),StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var box in new[]{windowA,windowB}.SelectMany(p=>p.Children.OfType<TextBox>())) box.Clear();
                first.ItemsSource=second.ItemsSource=options;
                first.SelectedIndex=second.SelectedIndex=-1;
                Tell(options.Count==0?"Open or restore a window and list again.":"");
            };
            ObservationSession Create(WindowView window,bool recognize) {
                var args=new List<string>(window==null ? new[]{"--browser"} : window.ObservationArguments()) {"--guide"};
                if (window!=null && recognize) args.Add("--button-labels");
                bool includeLayers=window!=null && layers.IsChecked==true;
                if (includeLayers) args.Add("--window-layers");
                var pipe=new ObservationPipe(observer,args.ToArray());
                var owner=lifetime;
                pipe.Disconnected+=()=>ui.Dialog.Dispatcher.InvokeAsync(()=>{
                    if (owner==lifetime) _=Stop("Observer disconnected. Check both targets and your v4 pack.");
                });
                return new ObservationSession(window==null?"browser":"window",pipe.ExchangeAsync,pipe.CloseAsync,includeLayers);
            }
            open.Click+=async (_,e)=>{
                if (busy || detached || lifetime!=null) return;
                if (!ObserverShutdown.IsCompleted) { Tell("The previous observer is still closing."); return; }
                bool web=useWeb.IsChecked==true;
                left=web?null:first.SelectedItem as WindowView;
                right=second.SelectedItem as WindowView;
                string url=web?address.Text.Trim():"";
                if ((!web && left==null) || right==null || right.SameWindow(left)) {
                    Tell("Select a different window for each app."); return;
                }
                if (url.Length>0 && !ObservationSession.WebAddress(url)) { Tell("Enter an HTTP or HTTPS address without credentials."); return; }
                var owner=lifetime=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed);
                var token=owner.Token;
                Busy(true);
                stop.Visibility=Visibility.Visible;
                ui.Interrupt=Interrupt;
                Tell("Reading both apps locally…");
                try {
                    Verify();
                    a=Create(left,visual.IsChecked==true);
                    b=Create(right,visual.IsChecked==true);
                    await Task.WhenAll(a.StartGuideAsync(token,url.Length>0?url:null),b.StartGuideAsync(token));
                    token.ThrowIfCancellationRequested();
                    var next=await PairScene.ReadAsync(a,b,Verify,token);
                    if (owner!=lifetime) return;
                    setup.Visibility=Visibility.Collapsed;
                    live.Visibility=Visibility.Visible;
                    Tell("");
                    Publish(next);
                    ui.Body.ScrollToTop();
                } catch (Exception) {
                    if (owner==lifetime) await Stop("Could not open both apps. Check the windows, address and observer pack.");
                } finally { if (owner==lifetime) Busy(false); }
            };
            refresh.Click+=async (_,e)=>{
                if (busy || lifetime==null || pending!=null) return;
                var owner=lifetime;
                Busy(true);
                try {
                    var next=await PairScene.ReadAsync(a,b,Verify,owner.Token);
                    if (owner==lifetime) { Tell(""); Publish(next); }
                } catch (Exception) {
                    if (owner==lifetime) await Stop("Could not read both apps. Choose the targets again.");
                } finally { if (owner==lifetime) Busy(false); }
            };

            void Discard(string message) {
                if (pending==null || busy) return;
                ClearReview();
                goal=null;
                Tell(message);
            }
            discard.Click+=(_,e)=>Discard("Discarded. No input sent.");
            expiry.Tick+=(_,e)=>Discard("Review expired. Start the goal again.");
            async Task Run(bool approve,bool again) {
                if (busy || lifetime==null || scene==null || approve!=(pending!=null)) return;
                var owner=lifetime;
                var token=owner.Token;
                string request=task.Text.Trim();
                if (!NavigationChoices.ValidTask(request)) { Tell("Enter a short goal without sensitive information."); return; }
                if (approve && (!goal.CanApprove || (again && !goal.CanResume))) { Discard("Review expired."); return; }
                var plan=pending;
                ClearReview();
                try {
                    void Check() {
                        Verify();
                        if (task.Text.Trim()!=request) throw new InvalidOperationException();
                    }
                    Check();
                    if (!approve) goal=new PairedGoal(request,scene);
                    Busy(true);
                    Tell(approve?"Rechecking both apps…":"Planning…");
                    var result=approve ? await goal.RunReviewedAsync(plan,again,Check,Tell,token) :
                        await goal.RunAsync(model,Check,Tell,token);
                    if (owner!=lifetime) return;
                    Publish(goal.Scene);
                    if (result.Review==null) {
                        goal=null;
                        Tell(result.Message+"\n"+result.Actions+" automatic moves · "+result.Calls+" model calls");
                        return;
                    }
                    var remaining=goal.Remaining;
                    if (remaining<=TimeSpan.Zero || !goal.CanApprove) {
                        goal=null;
                        Tell("Review expired. Start the goal again.");
                        return;
                    }
                    pending=result.Review;
                    preview.Visibility=Visibility.Collapsed;
                    review.Visibility=Visibility.Visible;
                    summary.Text=names+"\n\n"+goal.ReviewSummary;
                    resume.Visibility=goal.CanResume?Visibility.Visible:Visibility.Collapsed;
                    Tell("");
                    expiry.Interval=remaining<TimeSpan.FromSeconds(30)?remaining:TimeSpan.FromSeconds(30);
                    expiry.Start();
                    summary.BringIntoView();
                } catch (Exception) {
                    if (owner==lifetime) await Stop("Goal interrupted. Check both apps before trying again.");
                } finally { if (owner==lifetime) Busy(false); }
            }
            start.Click+=async (_,e)=>await Run(false,false);
            once.Click+=async (_,e)=>await Run(true,false);
            resume.Click+=async (_,e)=>await Run(true,true);
            task.TextChanged+=(_,e)=>Discard("Goal changed. Review again.");
        }
    }
}
