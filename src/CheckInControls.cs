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
        Window checkWindow;
        Action<string> changeCheck;
        internal void OpenCheckIn(string query="",Window owner=null,IPairedInbox inbox=null,Func<string> live=null,Action quiet=null)
        {
            if (checkWindow!=null) {
                checkWindow.Activate();
                if (query.Length>0) changeCheck(query);
                return;
            }
            var dialog=ProjectDialog("Check in",out var page,out var footer);
            checkWindow=dialog;
            if (owner!=null) dialog.Owner=owner;
            var life=new CancellationTokenSource();
            var token=life.Token;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            var status=AppHint(page,"Reading projects on this PC…");
            status.Name="CheckStatus";
            var picker=new ComboBox {Name="CheckProjects",Margin=new Thickness(0,0,0,8),Padding=new Thickness(8)};
            AutomationProperties.SetName(picker,"Project to check");
            page.Children.Add(picker);
            var output=AppResult("");
            output.Name="CheckAnswer";
            output.MaxHeight=172;
            page.Children.Add(output);
            AppHint(page,"Ask for progress, what needs you, or a project name. This stays out of chat. You can also prepare a task for the selected project.");
            var box=ProjectField(page,"Question or task",query,36,2000);
            box.Name="CheckQuestion";
            var controls=ProjectActions(page);
            var ask=AppAction(controls,"Check",null,true);
            ask.Name="CheckAsk";
            var voice=AppAction(controls,"Ask by voice");
            voice.Name="CheckVoice";
            var read=AppAction(controls,"Read");
            var info=AppHint(page,"");
            var open=AppAction(footer,"Open project");
            open.Name="CheckSwitch";
            var delegateTask=AppAction(footer,"Review task…");
            delegateTask.Name="CheckDelegate";
            AppAction(footer,"Close",dialog.Close);
            open.IsEnabled=delegateTask.IsEnabled=voice.IsEnabled=read.IsEnabled=ask.IsEnabled=false;
            var check=new CheckIn();
            string filter=query,error="";
            bool updating=false,selecting=false;
            CancellationTokenSource sound=null;
            CheckIn.Project Selected() => picker.SelectedItem as CheckIn.Project;
            bool CanSwitch() => owner==null && !Busy && !Editing && pending.Count==0 && voiceStop==null;
            void Render() {
                if (token.IsCancellationRequested) return;
                var project=Selected();
                var here=(live==null ? "" : live()+"  ")+HereStatus();
                status.Text=here;
                string answer=check.Answer(filter,here,false,project?.Id);
                if (answer!=output.Text) output.Text=answer;
                if (error.Length>0) status.Text=error;
                bool idle=sound==null;
                open.IsEnabled=idle && project!=null && CanSwitch();
                delegateTask.IsEnabled=open.IsEnabled && !string.IsNullOrWhiteSpace(box.Text) && !CheckIn.Aside(box.Text);
                open.Visibility=delegateTask.Visibility=owner==null ? Visibility.Visible : Visibility.Collapsed;
                if (idle) {
                    info.Text=(!CanSwitch() && project!=null && owner==null ? "Finish this turn or review pending edits before switching. " : "")+
                        (check.Checked==default(DateTime) ? "" : "Mailbox checked "+check.Checked.ToString("T")+". ");
                    voice.IsEnabled=RecognitionReady && Microphone.HasInput && voiceStop==null;
                    voice.ToolTip=voice.IsEnabled ? "Speak a progress question on this PC" : "Choose a microphone and an installed speech model.";
                }
            }
            void Select(string text) {
                filter=text;
                selecting=true;
                picker.SelectedItem=(object)check.Find(text) ?? picker.Items[0];
                selecting=false;
                Render();
            }
            changeCheck=text=>{ box.Text=text; Select(text); };
            picker.Items.Add("All projects and paired work");
            picker.SelectedIndex=0;
            picker.SelectionChanged+=(_,e)=>{
                if (selecting) return;
                filter="";
                Render();
            };
            box.TextChanged+=(_,e)=>{ error=""; Render(); };
            async Task RefreshMail() {
                if (updating || token.IsCancellationRequested) return;
                updating=true;
                try {
                    var old=check.Projects;
                    var next=await Task.Run(()=>CheckIn.Read(projectStore,token,old),token);
                    await Task.Run(()=>ReadPairedStatus(next,inbox,token),token);
                    if (token.IsCancellationRequested || picker.IsDropDownOpen) return;
                    if (!old.SequenceEqual(next.Projects)) {
                        var selected=Selected()?.Id;
                        selecting=true;
                        picker.Items.Clear();
                        picker.Items.Add("All projects and paired work");
                        foreach (var p in next.Projects) picker.Items.Add(p);
                        picker.SelectedItem=(object)next.Projects.FirstOrDefault(p=>p.Id==selected) ?? picker.Items[0];
                        selecting=false;
                    }
                    check=next;
                    Render();
                } catch (OperationCanceledException) { }
                finally { updating=false; }
            }
            async Task Ask() {
                error="";
                Select(box.Text);
                await RefreshMail();
            }
            ask.Click+=async (_,e)=>await Ask();
            box.PreviewKeyDown+=async (_,e)=>{
                if (e.Key!=Key.Enter) return;
                e.Handled=true;
                if (!e.IsRepeat) await Ask();
            };
            void Target(bool send) {
                var target=Selected();
                if (target==null || !CanSwitch() || sound!=null) return;
                try {
                    if (ProjectName(target.Id)!=target.Name) { info.Text="Project changed. Reopen Check in."; return; }
                    if (!send) {
                        OpenWorkspace(target.Id);
                        if (workspace?.Id!=target.Id) { info.Text="Couldn’t switch. Check unsaved changes."; return; }
                    }
                    dialog.Close();
                    if (send) DelegateProject(target.Id,box.Text);
                } catch (Exception ex) { if (dialog.IsVisible) info.Text=ex.Message; else Notice(ex.Message); }
            }
            open.Click+=(_,e)=>Target(false);
            delegateTask.Click+=(_,e)=>Target(true);
            async Task Audio(bool listen) {
                if (sound!=null) { sound.Cancel(); return; }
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
                            box.Text=text;
                            if (Selected()!=null && !CheckIn.Aside(text) && check.Find(text)==null && owner==null) {
                                error="Task drafted. Review it before sending.";
                                return;
                            }
                            Select(text);
                        }
                        var answer=check.Answer(filter,(live==null ? "" : live()+"  ")+HereStatus(),true,Selected()?.Id);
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
                if (++ticks%5==0) await RefreshMail();
            };
            dialog.Deactivated+=(_,e)=>sound?.Cancel();
            dialog.Closed+=(_,e)=>{
                timer.Stop();
                life.Cancel();
                life.Dispose();
                checkWindow=null;
                changeCheck=null;
            };
            dialog.StateChanged+=(_,e)=>{ if (dialog.WindowState==WindowState.Minimized) sound?.Cancel(); };
            dialog.Loaded+=async (_,e)=>{
                try {
                    check=await Task.Run(()=>CheckIn.Read(projectStore,token),token);
                    if (token.IsCancellationRequested) return;
                    foreach (var p in check.Projects) picker.Items.Add(p);
                    check.Problem="Checking paired work…";
                    read.IsEnabled=ask.IsEnabled=true;
                    Select(filter);
                    box.Focus();
                    box.SelectAll();
                    timer.Start();
                    await RefreshMail();
                } catch (OperationCanceledException) { }
            };
            dialog.Show();
        }
    }
}
