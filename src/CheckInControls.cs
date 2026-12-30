using System;
using System.Linq;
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
        static readonly object LocalCheckContext=new object();
        Window checkWindow;
        Action<string> changeCheck;
        object checkContext;
        internal async Task<(bool opened,string summary)> SwitchProjectByVoice(string words,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var origin=workspace;
            bool Allowed() => !closing && !Busy && !Guiding && pending.Count==0 && server==null &&
                workspace==origin && CanTalk;
            const string waiting="Your current work is still open. Switch projects in Check in when you’re ready.";
            if (!Allowed() || !CheckIn.Switch(words)) return (false,waiting);
            bool back=CheckIn.Previous(words);
            var previous=origin==null ? null : previousProject;
            var snapshot=await Task.Run(()=>CheckIn.Read(projectStore,token),token);
            token.ThrowIfCancellationRequested();
            if (!Allowed()) return (false,waiting);
            var picked=back ? snapshot.Projects.FirstOrDefault(p=>p.Id==previous) : snapshot.Find(words);
            if (picked==null || (!back && snapshot.Missing))
                return (false,back ? "The previous project isn’t available. Try list projects." :
                    "I couldn’t match a unique project. Try list projects.");
            OpenWorkspace(picked.Id,picked.Name);
            return workspace?.Id==picked.Id ? (true,"Opened "+workspace.Name+".") :
                (false,"Couldn’t switch. Check your draft and project name.");
        }

        internal void CloseCheckInForContext(object context)
        {
            if (context!=null && checkWindow!=null && ReferenceEquals(checkContext,context))
                checkWindow.Close();
        }

        internal void OpenCheckIn(string query="",Window owner=null,IPairedInbox inbox=null,Func<string> live=null,
            Action quiet=null,Func<VoiceInput> pairedMic=null,object context=null)
        {
            object ctx=context ?? (owner==null ? LocalCheckContext : (object)owner);
            if (checkWindow!=null) {
                if (ReferenceEquals(checkContext,ctx)) {
                    checkWindow.Activate();
                    if (query.Length>0) changeCheck(query);
                    return;
                }
                checkWindow.Close();
            }
            var dialog=ProjectDialog("Check in",out var page,out var footer);
            checkWindow=dialog;
            checkContext=ctx;
            if (owner!=null) dialog.Owner=owner;
            var life=new CancellationTokenSource();
            var token=life.Token;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            var status=AppHint(page,"Reading projects on this PC…");
            status.Name="CheckStatus";
            var views=ProjectActions(page);
            var activity=AppAction(views,"All activity");
            activity.Name="CheckActivity";
            var needs=AppAction(views,"Needs you");
            needs.Name="CheckNeeds";
            var computers=AppAction(views,"Computers");
            computers.Name="CheckComputers";
            computers.ToolTip="See paired computers and open task counts in this PC’s mailbox";
            var fleetView=AppAction(views,"Fleet");
            fleetView.Name="CheckFleet";
            fleetView.ToolTip="See live ninja-p2p peers, active projects, locks, blockers and completions";
            var refresh=AppAction(views,"Refresh");
            refresh.Name="CheckRefresh";
            refresh.ToolTip="Read projects and the local mailbox without contacting another computer";
            var picker=new ComboBox {Name="CheckProjects",Margin=new Thickness(0,0,0,8),Padding=new Thickness(8)};
            AutomationProperties.SetName(picker,"Project to check");
            page.Children.Add(picker);
            var output=AppResult("");
            output.Name="CheckAnswer";
            output.MinHeight=82;
            output.MaxHeight=156;
            AutomationProperties.SetName(output,"Latest progress");
            page.Children.Add(output);
            AppHint(page,"Try /btw Orchard or /btw Orchard on Studio. Select a project to draft a task. Checks stay out of chat.");
            var box=ProjectField(page,"Question or task",query,36,2000);
            box.Name="CheckQuestion";
            var controls=ProjectActions(page);
            var ask=AppAction(controls,"Check",null,true);
            ask.Name="CheckAsk";
            var voice=AppAction(controls,"Ask by voice");
            voice.Name="CheckVoice";
            var read=AppAction(controls,"Read");
            read.Name="CheckRead";
            var resume=AppAction(controls,"Return to draft");
            resume.Name="CheckReturn";
            resume.Visibility=Visibility.Collapsed;
            var info=AppHint(page,"");
            info.Name="CheckInfo";
            info.MinHeight=38;
            var open=AppAction(footer,"Open project");
            open.Name="CheckSwitch";
            var delegateTask=AppAction(footer,"Review task…");
            delegateTask.Name="CheckDelegate";
            AppAction(footer,"Close",dialog.Close);
            open.IsEnabled=delegateTask.IsEnabled=voice.IsEnabled=read.IsEnabled=ask.IsEnabled=false;
            var check=new CheckIn {Problem="Checking paired work…"};
            string filter=query,error="",aside=null;
            int generation=0;
            bool reading=false,mailing=false,selecting=false,verifying=false;
            CancellationTokenSource sound=null;
            CheckIn.Project Selected() => picker.SelectedItem as CheckIn.Project;
            bool CanSwitch() => owner==null && !closing && !Busy && !Editing && pending.Count==0 && voiceStop==null;
            bool Draft() => owner==null && !string.IsNullOrWhiteSpace(box.Text) &&
                !CheckIn.Aside(box.Text) && !CheckIn.End(box.Text) && !CheckIn.Quiet(box.Text) &&
                !check.Matches(box.Text).Any();
            string Focus() => aside==null && filter.Length==0 ? Selected()?.Id : null;
            void Render() {
                if (token.IsCancellationRequested) return;
                check.Fleet=CurrentFleetSummary();
                var project=Selected();
                status.Text=error.Length>0 ? error : (live==null ? "" : live()+"  ")+HereStatus();
                // Resolve typed names again. A manual selection or draft follows its ID.
                string view=aside ?? filter;
                string answer=null;
                if (!CheckIn.ListFleet(view) && check.Find(view)==null && !string.IsNullOrWhiteSpace(view)) {
                    var bridge=EnsureFleetBridge();
                    if (bridge!=null) {
                        string stripped=CheckIn.Command(view)
                            ? System.Text.RegularExpressions.Regex.Replace(view,@"^\s*/btw(?:[, :]+|$)","",
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant).Trim()
                            : view;
                        if (!string.IsNullOrWhiteSpace(stripped)) {
                            var intent=FleetRouter.Route(stripped,bridge.GetRoster());
                            if (intent!=null && !intent.Sends && !string.IsNullOrWhiteSpace(intent.Speech))
                                answer=intent.Speech;
                        }
                    }
                }
                if (answer==null) answer=check.Answer(view,null,focus:Focus());
                if (answer!=output.Text) output.Text=answer;
                bool idle=sound==null && !verifying;
                activity.IsEnabled=needs.IsEnabled=computers.IsEnabled=fleetView.IsEnabled=idle;
                bool requests=CheckIn.Needs(view);
                needs.Foreground=Brush(requests ? "Violet" : "Ink");
                computers.Foreground=Brush(CheckIn.ListComputers(view) ? "Violet" : "Ink");
                fleetView.Foreground=Brush(CheckIn.ListFleet(view) ? "Violet" : "Ink");
                fleetView.Content=check.Fleet?.ConnectionState=="reconnecting" ? "Fleet (reconnecting)" :
                    check.Fleet!=null && check.Fleet.OnlinePeers>0 ? "Fleet ("+check.Fleet.OnlinePeers+")" : "Fleet";
                activity.Foreground=Brush((project==null || aside!=null) && view.Length==0 ? "Violet" : "Ink");
                needs.Content=check.Problem==null || check.Fleet!=null ? "Needs you ("+check.NeedsAttentionCount+")" : "Needs you";
                refresh.IsEnabled=idle && !reading;
                resume.Visibility=aside==null ? Visibility.Collapsed : Visibility.Visible;
                resume.IsEnabled=idle;
                picker.IsEnabled=box.IsEnabled=ask.IsEnabled=idle && aside==null;
                open.IsEnabled=idle && aside==null && project!=null && CanSwitch();
                delegateTask.IsEnabled=open.IsEnabled && Draft();
                open.Visibility=delegateTask.Visibility=owner==null ? Visibility.Visible : Visibility.Collapsed;
                var mic=pairedMic?.Invoke() ?? voiceInput;
                if ((voiceStop!=null || mic!=null) && idle) {
                    voice.IsEnabled=read.IsEnabled=false;
                    info.Text=mic?.Muted==true ? "The voice session is muted. Check progress here by typing." :
                        "Voice is open. Type here or use the microphone in the voice window.";
                } else if (verifying) {
                    voice.IsEnabled=read.IsEnabled=false;
                    info.Text="Checking the selected project…";
                } else if (idle) {
                    read.IsEnabled=true;
                    info.Text=(aside!=null ? "Your task draft is unchanged. " : !CanSwitch() && project!=null && owner==null ?
                        (Busy ? "You can switch when the reply finishes. " : "Finish editing or reviewing media before switching. ") : "")+
                        (check.Checked==default(DateTime) ? "" : "Local mailbox checked "+check.Checked.ToString("T")+".");
                    voice.IsEnabled=RecognitionReady && Microphone.HasInput && voiceStop==null;
                    voice.ToolTip=voice.IsEnabled ? "Speak a progress question on this PC" : "Choose a microphone and an installed speech model.";
                }
            }
            void Select(string text) {
                aside=null;
                filter=text;
                selecting=true;
                picker.SelectedItem=(object)check.Find(text) ?? picker.Items[0];
                selecting=false;
                Render();
            }
            // An external /btw or a spoken progress question must not replace
            // a task draft or silently change its intended project.
            bool PreserveDraft(string text,bool allowUnselected=false) {
                if (aside==null && ((!allowUnselected && Selected()==null) || !Draft())) return false;
                aside=text;
                Render();
                return true;
            }
            resume.Click+=(_,e)=>{ aside=null; Render(); box.Focus(); };
            changeCheck=text=>{
                if (PreserveDraft(text,allowUnselected:true)) return;
                box.Text=text; Select(text); box.Focus(); box.SelectAll();
            };
            picker.Items.Add("All projects and paired work");
            picker.SelectedIndex=0;
            picker.SelectionChanged+=(_,e)=>{
                if (selecting) return;
                filter=error="";
                Render();
            };
            box.TextChanged+=(_,e)=>{
                error="";
                if (CheckIn.Command(box.Text)) Select(box.Text);
                else {
                    // Once a task draft replaces a lookup, it belongs to the selected
                    // project. A new project with the old name must not inherit it.
                    if (Selected()!=null) filter="";
                    Render();
                }
            };
            // A slow or offline mailbox must never delay a local name lookup.
            async Task RefreshProjects(bool verify=false) {
                if (token.IsCancellationRequested || (!verify && (reading || verifying || picker.IsDropDownOpen))) return;
                int request=++generation;
                reading=true;
                refresh.IsEnabled=false;
                try {
                    var old=check.Projects;
                    var next=await Task.Run(()=>CheckIn.Read(projectStore,token,old),token);
                    if (request!=generation || token.IsCancellationRequested || picker.IsDropDownOpen) return;
                    if (!old.SequenceEqual(next.Projects)) {
                        var selected=Selected()?.Id;
                        selecting=true;
                        picker.Items.Clear();
                        picker.Items.Add("All projects and paired work");
                        foreach (var group in next.Projects.GroupBy(p=>CheckIn.Clean(p.Name),StringComparer.OrdinalIgnoreCase)) {
                            bool duplicate=group.Count()>1;
                            foreach (var p in group) p.PickerHint=duplicate ?
                                " · "+p.Saved.ToLocalTime().ToString("g")+" · "+p.Id.Substring(0,6) : "";
                        }
                        foreach (var p in next.Projects) picker.Items.Add(p);
                        var resolved=filter.Length==0 ? next.Projects.FirstOrDefault(p=>p.Id==selected) : next.Find(filter);
                        picker.SelectedItem=(object)resolved ?? picker.Items[0];
                        selecting=false;
                    }
                    check.Projects=next.Projects;
                    check.Missing=next.Missing;
                } catch (OperationCanceledException) { }
                finally {
                    if (request==generation) { reading=false; Render(); }
                }
            }
            async Task RefreshMail() {
                if (mailing || token.IsCancellationRequested) return;
                mailing=true;
                try {
                    var next=new CheckIn();
                    await Task.Run(()=>ReadPairedStatus(next,inbox,token),token);
                    if (token.IsCancellationRequested) return;
                    check.Remote=next.Remote;
                    check.Checked=next.Checked;
                    check.Problem=next.Problem;
                    check.Fleet=CurrentFleetSummary();
                    if (PanelOpen("VoiceOverlay") && check.Problem==null) NotifyProactiveAttention(check);
                    Render();
                } catch (OperationCanceledException) { }
                finally { mailing=false; }
            }
            Task RefreshStatus() => Task.WhenAll(RefreshProjects(),RefreshMail());
            async Task Ask(string text,bool preserveUnselected=false) {
                error="";
                if (!PreserveDraft(text,preserveUnselected)) Select(text);
                await RefreshStatus();
            }
            ask.Click+=async (_,e)=>await Ask(box.Text);
            activity.Click+=async (_,e)=>await Ask("");
            needs.Click+=async (_,e)=>await Ask("What needs my attention?");
            computers.Click+=async (_,e)=>await Ask("List computers");
            fleetView.Click+=async (_,e)=>await Ask("Fleet status",preserveUnselected:true);
            refresh.Click+=async (_,e)=>{ error=""; await RefreshStatus(); };
            box.PreviewKeyDown+=async (_,e)=>{
                if (e.Key!=Key.Enter) return;
                e.Handled=true;
                if (!e.IsRepeat) await Ask(box.Text);
            };
            async Task Target(bool send) {
                var target=Selected();
                var requested=filter;
                var task=box.Text;
                if (target==null || !CanSwitch() || sound!=null || verifying || picker.IsDropDownOpen ||
                    !(send ? delegateTask : open).IsEnabled) return;
                verifying=true;
                Render();
                try {
                    // A duplicate, rename or replacement may have arrived between polls.
                    await RefreshProjects(verify:true);
                    if (token.IsCancellationRequested || !CanSwitch()) return;
                    if (filter!=requested || box.Text!=task || Selected()?.Id!=target.Id || ProjectName(target.Id)!=target.Name) {
                        error="Project changed. Check your selection and try again.";
                        return;
                    }
                    if (!send) {
                        OpenWorkspace(target.Id,target.Name);
                        if (workspace?.Id!=target.Id) { error="Couldn’t switch. Check unsaved changes."; return; }
                    }
                    dialog.Close();
                    if (send) DelegateProject(target.Id,task);
                } catch (Exception ex) { if (dialog.IsVisible) error=ex.Message; else Notice(ex.Message); }
                finally { verifying=false; Render(); }
            }
            open.Click+=async (_,e)=>await Target(false);
            delegateTask.Click+=async (_,e)=>await Target(true);
            async Task Audio(bool listen) {
                if (sound!=null) { sound.Cancel(); return; }
                if (voiceStop!=null || pairedMic?.Invoke()!=null) return;
                using (var active=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    quiet?.Invoke();
                    playback?.Cancel();
                    sound=active;
                    error="";
                    var ct=active.Token;
                    var button=listen ? voice : read;
                    var title=button.Content;
                    button.Content="Stop audio";
                    voice.IsEnabled=listen;
                    read.IsEnabled=!listen;
                    picker.IsEnabled=box.IsEnabled=ask.IsEnabled=false;
                    Render();
                    try {
                        if (listen) {
                            info.Text="Listening on this PC…";
                            var transcript=MicrophoneTranscript(services.EnglishVoice,ct,part=>
                                dialog.Dispatcher.BeginInvoke(new Action(()=>{
                                    if (sound==active && !ct.IsCancellationRequested) info.Text=part;
                                })),warm:true);
                            var text=await Microphone.Listen(ct,_=>{},false,transcript);
                            ct.ThrowIfCancellationRequested();
                            if (CheckIn.Quiet(text) || CheckIn.End(text)) return;
                            if (aside==null && Selected()!=null && !CheckIn.Aside(text) && !check.Matches(text).Any() && owner==null) {
                                var task=Draft() ? box.Text+" "+text : text;
                                if (task.Length>box.MaxLength) { error="Too long. Your existing text is unchanged."; return; }
                                box.Text=task;
                                error="Task drafted. Review it before sending.";
                                return;
                            }
                            if (!PreserveDraft(text)) { box.Text=text; Select(text); }
                        }
                        var answer=check.Answer(aside ?? filter,(live==null || (aside==null && Selected()!=null) ? "" : live()+"  ")+HereStatus(),
                            true,Focus(),workspace?.Id);
                        info.Text="Reading progress on this PC…";
                        await Task.Run(()=>SpeakNow(answer,LocalVoice,"",ct),ct);
                    } catch (Exception ex) { if (!ct.IsCancellationRequested) error=ex.Message; }
                    finally {
                        sound=null;
                        button.Content=title;
                        picker.IsEnabled=box.IsEnabled=ask.IsEnabled=read.IsEnabled=true;
                        Render();
                    }
                }
            }
            voice.Click+=async (_,e)=>await Audio(true);
            read.Click+=async (_,e)=>await Audio(false);
            int ticks=0;
            timer.Tick+=async (_,e)=>{
                Render();
                if (++ticks%5==0) await RefreshStatus();
            };
            dialog.Deactivated+=(_,e)=>sound?.Cancel();
            void Away() => sound?.Cancel();
            SessionAway+=Away;
            dialog.Closed+=(_,e)=>{
                SessionAway-=Away;
                timer.Stop();
                life.Cancel();
                life.Dispose();
                if (checkWindow==dialog) {
                    checkWindow=null;
                    changeCheck=null;
                    checkContext=null;
                }
            };
            dialog.StateChanged+=(_,e)=>{ if (dialog.WindowState==WindowState.Minimized) sound?.Cancel(); };
            dialog.Loaded+=async (_,e)=>{
                await RefreshProjects();
                if (token.IsCancellationRequested) return;
                Select(filter);
                box.Focus();
                box.SelectAll();
                timer.Start();
                await RefreshMail();
            };
            dialog.Show();
        }
    }
}
