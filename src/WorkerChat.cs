using System;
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

        WorkerChat LiveChat(AppPages ui,IPairedInbox inbox,string pair,string name,string model,bool vision,
            StackPanel sessions,Action back,Action remove)
        {
            var chat=new WorkerChat();
            var page=new StackPanel {Name="WorkThread"};
            var header=new StackPanel {Margin=new Thickness(24,0,24,0)};
            var identity=AppHint(header,name+"  ·  "+model);
            identity.Name="WorkIdentity";
            identity.MaxHeight=58;
            identity.ToolTip=identity.Text;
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
            bool listening=false;
            bool closed=false;
            bool Here() => ui.Body.Content==page;
            string PromptText() => (include.IsChecked==true ? context : "")+input.Text;
            void RefreshChat() {
                bool busy=running!=null,empty=string.IsNullOrWhiteSpace(input.Text);
                int size=PromptText().Length;
                chat.Running=busy || audio!=null;
                chat.HasWork=chat.Running || !empty || photo!=null;
                send.Content=busy || audio!=null ? "Stop" : photo==null ? "Send" : "Send photo";
                send.IsEnabled=busy || audio!=null || (!empty && size<=2000);
                input.IsReadOnly=busy || listening;
                tools.IsEnabled=removePhoto.IsEnabled=include.IsEnabled=!busy && audio==null;
                include.Visibility=context.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                status.Text=!busy && size>2000 ? "Shorten by "+(size-2000)+" characters or untick “Include last exchange”." : note;
                status.Visibility=status.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                badge.Text=name+"  ·  "+(busy ? "Answering…" : empty ? "Return to chat" : "Draft");
                AutomationProperties.SetName(resume,badge.Text);
                if (Here()) ui.Interrupt=busy || audio!=null ? (Action)(()=>{ running?.Cancel(); audio?.Cancel(); }) : null;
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
            async Task LocalAudio(string answer=null) {
                if (audio!=null || running!=null || !Here()) return;
                listening=answer==null;
                using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    audio=cancel;
                    note=listening ? "Listening locally… Pause to review your draft." : "Reading aloud on this PC…";
                    RefreshChat();
                    try {
                        if (listening) {
                            if (!RecognitionReady) { note="Choose an installed recognizer in Speech settings to dictate."; return; }
                            if (!Microphone.HasInput) { note="Connect a microphone to dictate."; return; }
                            var text=await PeerWords(cancel.Token);
                            cancel.Token.ThrowIfCancellationRequested();
                            if (string.IsNullOrWhiteSpace(text)) { note="I didn’t catch that. Try again."; return; }
                            string next=input.Text+(input.Text.Length>0 ? " " : "")+text;
                            if (next.Length>2000) { note="Too much speech for one question. Try a shorter phrase."; return; }
                            input.Text=next;
                            input.CaretIndex=next.Length;
                            note="Review your words before sending.";
                        } else {
                            await Task.Run(()=>SpeakNow(answer,Speech.Auto,"",cancel.Token));
                            note="";
                        }
                    } catch (Exception) {
                        note=listening ? "Check your microphone and speech settings." : "Check the audio output on this PC.";
                    } finally {
                        audio=null;
                        listening=false;
                        if (cancel.IsCancellationRequested) note="";
                        if (!closed) RefreshChat();
                    }
                }
            }
            dictate.Click+=async (_,e)=>await LocalAudio();
            chat.Close=()=>{
                closed=true;
                running?.Cancel();
                audio?.Cancel();
                sessions.Children.Remove(resume);
                remove();
            };
            chat.Open=()=>{
                if (closed) return;
                ui.Show("Live chat",page,()=>{ audio?.Cancel(); back(); },header);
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
                if (running==null && audio==null && send.IsEnabled && !e.IsRepeat) send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            send.Click+=async (_,e)=>{
                if (running!=null) { running.Cancel(); return; }
                if (audio!=null) { audio.Cancel(); return; }
                if (closed || !send.IsEnabled) return;
                string question=input.Text,prompt=PromptText();
                string image=photo==null ? null : Convert.ToBase64String(photo);
                using (var stop=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    running=stop;
                    inFlight=question;
                    input.Clear();
                    intro.Visibility=Visibility.Collapsed;
                    AddMessage(new Turn("user",image==null ? question : "Photo attached\n"+question),liveChat:page);
                    var answer=new Turn("assistant","");
                    var update=AddMessage(answer,true,page);
                    note="Connecting…";
                    RefreshChat();
                    ui.Body.ScrollToEnd();
                    string result;
                    try {
                        var response=await Task.Run(()=>inbox.Work(new {type="live",pair,text=prompt,image},stop.Token,
                            value=>ui.Dialog.Dispatcher.Invoke(()=>{
                                if (stop.IsCancellationRequested) return;
                                bool follow=Here() && ui.Body.ScrollableHeight-ui.Body.VerticalOffset<30;
                                answer.Text=value;
                                update(false);
                                note="Answering…";
                                RefreshChat();
                                if (follow) ui.Body.ScrollToEnd();
                            })));
                        result=Json.Str(response,"status");
                    } catch (Exception) { result="interrupted"; }
                    running=null;
                    inFlight=null;
                    if (closed || ui.Closed.IsCancellationRequested) return;
                    update(true);
                    if (result=="done" && answer.Text.Length>0 && !stop.IsCancellationRequested) {
                        SetPhoto(null);
                        note="";
                        context="Previous question: "+question+"\nPrevious answer: "+answer.Text+"\nFollow-up: ";
                        include.IsChecked=false;
                        if (context.Length>=2000) {
                            context="";
                            note="That exchange is too long to include. Your next question will go on its own.";
                        }
                        if (Here() && read.IsChecked==true && !answer.Text.Contains("```")) await LocalAudio(answer.Text);
                    } else {
                        note=stop.IsCancellationRequested ? "Stopped. Your question is still here." :
                            result=="busy" ? "Worker busy or paused. Try again later." :
                            result=="failed" ? "No complete answer. Check the model or try a shorter question." :
                            "Connection lost. Reconnect before sending again.";
                        AppHint(page,answer.Text.Length>0 ? "Partial answer" : "No reply");
                        input.Text=question;
                        input.CaretIndex=question.Length;
                    }
                    RefreshChat();
                    if (Here()) input.Focus();
                }
            };
            return chat;
        }
    }
}
