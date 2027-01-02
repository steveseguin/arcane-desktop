using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // A temporary thread belongs to one verified pairing, never to a model,
        // a display name or the selected local conversation.
        sealed class WorkerChat
        {
            internal Action Open, Close;
            internal Func<string> Draft;
            internal bool HasWork,Running;
        }

        // Only this live session's previous spoken question can accompany a
        // correction. A cancelled worker's partial answer never becomes context.
        internal static string PairedVoicePrompt(string next,string completed,string interrupted)
        {
            const RegexOptions match=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            if (string.IsNullOrWhiteSpace(next) || next.Length>2000) return null;
            if (Regex.IsMatch(next,@"^\s*(?:new (?:topic|question)|start over|forget (?:it|that)|ignore (?:that|my last question))\b",match))
                return next;
            if (!string.IsNullOrEmpty(interrupted)) {
                if (!Regex.IsMatch(next,@"^\s*(?:(?:(?:no|wait|sorry)[,.\s]+)?I (?:meant|mean)|correction|actually|instead)\b",match))
                    return next;
                string prompt="Interrupted question for context only\n"+interrupted+
                    "\nUse this correction instead\n"+next;
                return prompt.Length<=2000 ? prompt : null;
            }
            return !string.IsNullOrEmpty(completed) && completed.Length+next.Length<=2000 ? completed+next : next;
        }

        static void SafeCancel(CancellationTokenSource source)
        {
            try { source?.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        WorkerChat LiveChat(AppPages ui,IPairedInbox inbox,string pair,string name,string model,bool vision,
            StackPanel sessions,Action back,Action remove)
        {
            var chat=new WorkerChat();
            var page=new StackPanel {Name="WorkThread"};
            var header=new StackPanel {Margin=new Thickness(24,0,24,0)};
            var identity=AppHint(header,name+"  \u00B7  "+model);
            identity.Name="WorkIdentity";
            identity.MaxHeight=58;
            identity.ToolTip=identity.Text;
            var quick=new WrapPanel();
            header.Children.Add(quick);
            var check=AppAction(quick,"Check in  /btw");
            check.Name="WorkCheckIn";
            var mute=AppAction(quick,"Mute reply");
            mute.Name="WorkMute";
            var microphone=AppAction(quick,"Mute mic");
            microphone.Name="WorkMicrophone";
            var footer=new StackPanel {Margin=new Thickness(24,2,24,16)};
            var photoBox=new StackPanel {Orientation=Orientation.Horizontal,Visibility=Visibility.Collapsed};
            var preview=new Image {Height=72,MaxWidth=120,Margin=new Thickness(0,0,8,0)};
            preview.Name="WorkPhoto";
            photoBox.Children.Add(preview);
            footer.Children.Add(photoBox);
            byte[] photo=null;
            var removePhoto=AppAction(photoBox,"Remove photo");
            removePhoto.Name="WorkRemovePhoto";
            var status=AppHint(footer,"");
            status.Name="WorkLiveStatus";
            var latency=AppHint(footer,"");
            latency.Name="WorkVoiceLatency";
            latency.FontSize=12;
            latency.Margin=new Thickness(0,0,0,6);
            latency.Visibility=Visibility.Collapsed;
            var entry=new DockPanel();
            var actions=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,0,0)};
            DockPanel.SetDock(actions,Dock.Right);
            entry.Children.Add(actions);
            var field=new StackPanel();
            entry.Children.Add(field);
            footer.Children.Add(entry);
            var input=AppField(field,60);
            input.Style=(Style)Window.FindResource("Input");
            input.Name="WorkChatInput";
            input.MaxLength=2000;
            AutomationProperties.SetName(input,"Message to "+name);
            var include=new CheckBox {Content="Include last exchange",Name="WorkContext",
                Margin=new Thickness(0,9,0,0),VerticalContentAlignment=VerticalAlignment.Center,
                ToolTip="Share just your previous question and its complete reply in this chat."};
            footer.Children.Add(include);
            var tools=new WrapPanel {Margin=new Thickness(0,5,0,0)};
            footer.Children.Add(tools);
            var dictate=AppAction(tools,"Dictate");
            dictate.Name="WorkDictate";
            var handsFree=AppAction(tools,"Voice chat");
            handsFree.Name="WorkVoice";
            handsFree.ToolTip="Speak to send text to this worker and interrupt its reply.";
            var echo=new CheckBox {Content="Echo cancellation",Name="WorkEcho",IsChecked=DuplexAudio.Available,
                Visibility=DuplexAudio.Available ? Visibility.Visible : Visibility.Collapsed,
                ToolTip="For speakers. Uses local noise suppression and automatic microphone gain. Uncheck for raw headset audio.",
                VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,6,0)};
            tools.Children.Add(echo);
            var camera=AppAction(tools,"Camera");
            camera.Name="WorkCamera";
            camera.Visibility=vision ? Visibility.Visible : Visibility.Collapsed;
            var read=new CheckBox {Content="Read replies",Name="WorkRead",VerticalAlignment=VerticalAlignment.Center,
                VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
            tools.Children.Add(read);
            var intro=AppHint(page,(vision ? "Review each photo before sending. " : "Only text goes to this worker. ")+
                "Dictation and playback stay on this PC. Back keeps this chat open. Leaving Agents clears it.");
            var send=AppAction(actions,"Send",null,true);
            send.Name="WorkChatSend";
            var resume=AppAction(sessions,"Live chat",()=>chat.Open());
            resume.Style=(Style)Window.FindResource("Tile");
            resume.Margin=new Thickness(0,3,0,3);
            resume.Name="WorkResume";
            var badge=new TextBlock {TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brush("Violet")};
            resume.Content=badge;
            string context="",note="";
            string inFlight=null;
            chat.Draft=()=>inFlight ?? input.Text;
            CancellationTokenSource running=null;
            CancellationTokenSource audio=null;
            CancellationTokenSource session=null;
            ReplyPlayback spoken=null;
            VoiceInput voiceGate=null;
            DuplexAudio duplex=null;
            string caption="";
            int received=0;
            bool closed=false;
            bool Here() => ui.Body.Content==page;
            void Quiet() { spoken?.Mute(); }
            void StopAll() { SafeCancel(session); Quiet(); SafeCancel(running); SafeCancel(audio); }
            string Progress() => running==null ? name+" has no live reply in progress." :
                received==0 ? "Waiting for "+name+"." : name+" has returned "+received+" characters so far.";
            void CheckProgress(string text) {
                if (!Here() || closed) return;
                OpenCheckIn(text,ui.Dialog,inbox,Progress,Quiet,()=>voiceGate,context:chat);
            }
            check.Click+=(_,e)=>CheckProgress("");
            mute.Click+=(_,e)=>{ Quiet(); RefreshChat(); };
            microphone.Click+=(_,e)=>{
                if (voiceGate==null) return;
                voiceGate.SetMuted(!voiceGate.Muted);
                caption=voiceGate.Muted ? "" : "Resuming microphone\u2026";
                RefreshChat();
            };
            string PromptText() => (include.IsChecked==true ? context : "")+input.Text;
            void RefreshChat() {
                bool busy=running!=null,empty=string.IsNullOrWhiteSpace(input.Text);
                int size=PromptText().Length;
                bool engaged=session!=null;
                chat.Running=busy || audio!=null || engaged;
                chat.HasWork=chat.Running || !empty || photo!=null;
                send.Content=chat.Running ? "Stop" : photo==null ? "Send" : "Send photo";
                send.IsEnabled=chat.Running || (!empty && size<=2000);
                input.IsReadOnly=chat.Running;
                tools.IsEnabled=removePhoto.IsEnabled=include.IsEnabled=!chat.Running;
                handsFree.IsEnabled=empty && photo==null && include.IsChecked!=true;
                mute.Visibility=spoken!=null && !spoken.Token.IsCancellationRequested ? Visibility.Visible : Visibility.Collapsed;
                microphone.Visibility=engaged ? Visibility.Visible : Visibility.Collapsed;
                microphone.Content=voiceGate?.Muted==true ? "Resume mic" : "Mute mic";
                check.IsEnabled=audio==null;
                include.Visibility=context.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                status.Text=caption.Length!=0 ? caption : !busy && size>2000 ? "Shorten by "+(size-2000)+" characters or untick \u201CInclude last exchange\u201D." : note;
                if (voiceGate?.Muted==true) status.Text="Microphone muted. Resume to listen again.";
                status.Visibility=status.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                badge.Text=name+"  \u00B7  "+(busy ? "Answering\u2026" : empty ? "Return to chat" : "Draft");
                AutomationProperties.SetName(resume,badge.Text);
                if (Here()) ui.Interrupt=chat.Running ? (Action)StopAll : null;
            }
            void SetPhoto(byte[] bytes) {
                photo=bytes;
                preview.Source=null;
                if (bytes!=null) {
                    using (var stream=new System.IO.MemoryStream(bytes))
                        preview.Source=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                }
                photoBox.Visibility=bytes==null ? Visibility.Collapsed : Visibility.Visible;
                note=bytes==null ? "" : "One photo will go to "+name+" with this question.";
                RefreshChat();
            }
            camera.Click+=(_,e)=>{
                if (!vision || !Here()) return;
                var result=TakePeerPhoto(ui,name);
                if (result!=null) SetPhoto(result);
            };
            removePhoto.Click+=(_,e)=>SetPhoto(null);
            dictate.Click+=async (_,e)=>{
                if (chat.Running || !Here()) return;
                using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    audio=cancel;
                    note="Listening locally\u2026 Pause to review your draft.";
                    RefreshChat();
                    try {
                        if (!RecognitionReady) { note="Choose an installed recognizer in Speech settings to dictate."; return; }
                        if (!Microphone.HasInput) { note="Connect a microphone to dictate."; return; }
                        var text=await PeerWords(cancel.Token);
                        cancel.Token.ThrowIfCancellationRequested();
                        string next=input.Text+(input.Text.Length>0 ? " " : "")+text;
                        if (next.Length>2000) { note="Too much speech for one question. Try a shorter phrase."; return; }
                        input.Text=next;
                        input.CaretIndex=next.Length;
                        note="Review your words before sending.";
                    } catch (Exception) { note="Check your microphone and speech settings."; }
                    finally {
                        audio=null;
                        if (cancel.IsCancellationRequested) note="";
                        if (!closed) RefreshChat();
                    }
                }
            };
            chat.Close=()=>{
                closed=true;
                CloseCheckInForContext(chat);
                ui.Dialog.StateChanged-=Minimized;
                ui.Dialog.PreviewKeyDown-=Shortcut;
                StopAll();
                sessions.Children.Remove(resume);
                remove();
            };
            chat.Open=()=>{
                if (closed) return;
                ui.Show("Live chat",page,back,header);
                ui.PageLeaving=()=>{ CloseCheckInForContext(chat); SafeCancel(session); SafeCancel(audio); Quiet(); };
                ui.OnAway=()=>{
                    if (session!=null) StopAll();
                    else { SafeCancel(audio); Quiet(); }
                    RefreshChat();
                };
                ui.Dialog.SizeToContent=SizeToContent.Manual;
                ui.Dialog.Height=ui.Dialog.MaxHeight;
                ui.Footer.Content=footer;
                var end=AppAction(ui.Actions,"End chat",()=>{
                    if (page.Children.Count>1 || chat.HasWork) {
                        if (MessageBox.Show(ui.Dialog,"Stop any reply and clear this temporary chat?","End chat",
                            MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                    }
                    chat.Close();
                    back();
                });
                end.Foreground=Brush("Violet");
                RefreshChat();
                ui.Body.ScrollToEnd();
                input.Focus();
            };
            input.TextChanged+=(_,e)=>RefreshChat();
            include.Checked+=(_,e)=>RefreshChat();
            include.Unchecked+=(_,e)=>RefreshChat();
            input.PreviewKeyDown+=(_,e)=>{
                if (e.Key!=Key.Enter || Keyboard.Modifiers!=ModifierKeys.None) return;
                e.Handled=true;
                if (!chat.Running && send.IsEnabled && !e.IsRepeat) send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            async Task<bool> SendTurn(string question,string prompt,string image,bool voice,Action<ReplyPlayback> ready=null)
            {
                using (var stop=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    running=stop;
                    inFlight=question;
                    received=0;
                    bool complete=false, played=false;
                    try {
                        input.Clear();
                        intro.Visibility=Visibility.Collapsed;
                        AddMessage(new Turn("user",image==null ? question : "Photo attached\n"+question),liveChat:page);
                        var answer=new Turn("assistant","");
                        var update=AddMessage(answer,true,page);
                        note="Connecting\u2026";
                        var timing=voice ? voiceGate?.TakeTiming() : null;
                        if (voice || read.IsChecked==true)
                            spoken=new ReplyPlayback(speech,stop.Token,()=>{ note="Reading on this PC\u2026"; },
                                voice:LocalVoice,duplex:duplex,timing:timing);
                        RefreshChat();
                        ui.Body.ScrollToEnd();
                        string result;
                        try {
                            ready?.Invoke(spoken);
                            var response=await Task.Run(()=>inbox.Work(new {type="live",pair,text=prompt,image},stop.Token,
                                value=>ui.Dialog.Dispatcher.Invoke(()=>{
                                    if (value==null || stop.IsCancellationRequested || closed) return;
                                    bool follow=Here() && ui.Body.ScrollableHeight-ui.Body.VerticalOffset<30;
                                    answer.Text=value;
                                    received=value.Length;
                                    update(false);
                                    note="Answering\u2026";
                                    // The verified wire emits cumulative, prefix-stable text.
                                    if (Here()) spoken?.Push(value);
                                    RefreshChat();
                                    if (follow) ui.Body.ScrollToEnd();
                                })));
                            result=Json.Str(response,"status");
                        } catch (Exception) { result="interrupted"; }
                        complete=result=="done" && answer.Text.Length>0 && !stop.IsCancellationRequested;
                        played=spoken==null || await spoken.Finish(complete ? answer.Text : null);
                        if (closed || ui.Closed.IsCancellationRequested) return false;
                        if (voice) VoiceLatency.Show(latency,complete && played ? timing : null);
                        update(true);
                        if (complete) {
                            SetPhoto(null);
                            note=played ? "" : "The reply is here. Check the audio output on this PC.";
                            context="Previous question: "+question+"\nPrevious answer: "+answer.Text+"\nFollow-up: ";
                            include.IsChecked=false;
                            if (context.Length>=2000) {
                                context="";
                                note="That exchange is too long to include. Your next question will go on its own.";
                            }
                        } else {
                            note=stop.IsCancellationRequested ? "Stopped. Your question is still here." :
                                result=="busy" ? "Worker busy or paused. Try again later." :
                                result=="failed" ? "No complete answer. Check the model or try a shorter question." :
                                "Connection lost. Reconnect before sending again.";
                            AppHint(page,answer.Text.Length>0 ? "Partial answer" : "No reply");
                            input.Text=question;
                            input.CaretIndex=question.Length;
                        }
                    } finally {
                        spoken=null;
                        running=null;
                        inFlight=null;
                    }
                    RefreshChat();
                    if (Here() && !voice) input.Focus();
                    return complete && (!voice || played);
                }
            }

            async Task<string> Question(CancellationToken token,ReplyPlayback reply=null)
            {
                int misses=0;
                string follow=null;
                bool repeat=false;
                async Task<string> Listen(CancellationToken capture)
                {
                    capture.ThrowIfCancellationRequested();
                    var waiting=reply!=null && !reply.Token.IsCancellationRequested;
                    caption=repeat ? "Please repeat. Nothing was sent. Listening \u00B7 Pause to send to "+name+"." :
                        waiting ? "Mic on \u00B7 Speak to interrupt or ask for progress." : "Listening \u00B7 Pause to send to "+name+".";
                    RefreshChat();
                    bool active=true;
                    void Show(string value) {
                        ui.Dialog.Dispatcher.BeginInvoke(new Action(()=>{
                            if (active && !closed && Here() && !capture.IsCancellationRequested) {
                                caption=value;
                                RefreshChat();
                            }
                        }));
                    }
                    var transcript=MicrophoneTranscript(services.EnglishVoice,capture,Show,warm:true);
                    voiceGate.Track(transcript);
                    try {
                        return await Microphone.Listen(capture,_=>{},false,transcript,waiting ? (Action)(()=>
                            ui.Dialog.Dispatcher.BeginInvoke(new Action(()=>{
                                if (!active || closed || capture.IsCancellationRequested) return;
                                reply.Mute();
                                Show("Listening\u2026");
                            }))) : null,null,reply?.Token ?? CancellationToken.None,duplex);
                    } finally { active=false; }
                }
                while (true) {
                    token.ThrowIfCancellationRequested();
                    string text;
                    try { text=follow ?? await voiceGate.Read(token,Listen); }
                    catch (NoWords ex) when (misses++<2) { repeat=ex.Overlap; continue; }
                    repeat=false;
                    follow=null;
                    token.ThrowIfCancellationRequested();
                    if (CheckIn.End(text)) {
                        reply?.Mute();
                        SafeCancel(session);
                        token.ThrowIfCancellationRequested();
                    }
                    if (CheckIn.Quiet(text)) { reply?.Mute(); continue; }
                    if (!CheckIn.Aside(text)) return text;
                    reply?.Mute();
                    caption="Checking progress on this PC\u2026";
                    RefreshChat();
                    string summary=CheckIn.Switch(text) ? "End paired chat to open a local project. Your worker stays selected." :
                        await QuickStatus(text,inbox,token,Progress);
                    token.ThrowIfCancellationRequested();
                    caption=summary;
                    RefreshChat();
                    try {
                        follow=await ReadAside(summary,value=>{ caption=value; RefreshChat(); },token,duplex,voiceGate);
                    } catch (NoWords ex) when (misses++<2) { repeat=ex.Overlap; }
                }
            }

            async Task Converse()
            {
                if (!Here() || closed || chat.Running || photo!=null || input.Text.Length!=0) return;
                if (!RecognitionReady || !Microphone.HasInput || !Microphone.HasOutput) {
                    note="Choose a speech model and connect a microphone and speakers or headphones.";
                    RefreshChat();
                    return;
                }
                bool clean=echo.IsChecked==true;
                string route=clean ? "Echo cancellation is on. " : "Echo cancellation is off. Use headphones. ";
                if (host!=null && !sessionRegistered) route+="Lock detection is unavailable. Stop voice chat before locking Windows. ";
                if (MessageBox.Show(ui.Dialog,"Start voice chat with "+name+"?\n\n"+route+"Pausing sends your words and up to one previous exchange to this worker. A correction like \u201CI meant\u2026\u201D can include your interrupted question. Say \u201CNew topic\u201D to start fresh. Audio stays on this PC. Speak to interrupt. Stop ends voice chat.",
                    "Voice chat",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    session=lifetime;
                    voiceGate=new VoiceInput(advanced);
                    var token=lifetime.Token;
                    Task<string> next=null;
                    Task warm=null;
                    Task<bool> answer=null;
                    try {
                        caption=clean ? "Starting echo cancellation\u2026" : "Starting voice chat\u2026";
                        RefreshChat();
                        if (clean) duplex=await Task.Run(()=>new DuplexAudio(),token);
                        token.ThrowIfCancellationRequested();
                        warm=WarmVoice(LocalVoice,token);
                        _=warm.ContinueWith(t=>{ _=t.Exception; },TaskContinuationOptions.OnlyOnFaulted);
                        string question=await Question(token);
                        await warm;
                        warm=null;
                        string prompt=PairedVoicePrompt(question,null,null);
                        while (Here() && !closed && !token.IsCancellationRequested) {
                            if (prompt==null) {
                                input.Text=question;
                                input.CaretIndex=question.Length;
                                note="Too long for one voice turn. Review your draft before sending.";
                                break;
                            }
                            caption="";
                            answer=SendTurn(question,prompt,null,true,play=>next=Question(token,play));
                            if (next==null) { await answer; answer=null; break; }
                            bool replace=await ReplyPlayback.Replace(next,answer,token,()=>SafeCancel(running));
                            bool ok=await answer;
                            answer=null;
                            if (!ok && !replace) break;
                            token.ThrowIfCancellationRequested();
                            string follow=await next;
                            token.ThrowIfCancellationRequested();
                            prompt=PairedVoicePrompt(follow,ok ? context : null,replace && !ok ? question : null);
                            if (replace) input.Clear();
                            question=follow;
                            next=null;
                        }
                    } catch (Exception ex) { if (!token.IsCancellationRequested) note=ex.Message; }
                    finally {
                        SafeCancel(lifetime);
                        if (answer!=null) try { await answer; } catch (Exception) { }
                        if (next!=null) try { await next; } catch (Exception) { }
                        if (warm!=null) try { await warm; } catch (Exception) { }
                        duplex?.Dispose();
                        duplex=null;
                        caption="";
                        session=null;
                        voiceGate=null;
                        VoiceLatency.Show(latency,null);
                        if (!closed && !ui.Closed.IsCancellationRequested) RefreshChat();
                    }
                }
            }
            handsFree.Click+=async (_,e)=>await Converse();
            void Minimized(object sender,EventArgs e) {
                if (ui.Dialog.WindowState==WindowState.Minimized) { SafeCancel(session); SafeCancel(audio); Quiet(); }
            }
            ui.Dialog.StateChanged+=Minimized;
            void Shortcut(object sender,KeyEventArgs e) {
                if (!Here() || !check.IsEnabled || e.IsRepeat || e.Key!=Key.B ||
                    Keyboard.Modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)) return;
                e.Handled=true;
                CheckProgress("");
            }
            ui.Dialog.PreviewKeyDown+=Shortcut;
            send.Click+=async (_,e)=>{
                if (chat.Running) { StopAll(); return; }
                if (closed || !send.IsEnabled) return;
                if (CheckIn.Command(input.Text)) {
                    string query=input.Text;
                    input.Clear();
                    CheckProgress(query);
                    return;
                }
                await SendTurn(input.Text,PromptText(),photo==null ? null : Convert.ToBase64String(photo),false);
            };
            return chat;
        }
    }
}
