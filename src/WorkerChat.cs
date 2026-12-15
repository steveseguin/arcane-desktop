using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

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
            internal bool HasWork;
        }

        WorkerChat LiveChat(AppPages ui,AgentInbox inbox,string pair,string name,string model,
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
            var intro=AppHint(page,"Only text you send here goes to this worker. Back keeps this chat open. Leaving Agents clears it.");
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
            bool closed=false;
            bool Here() => ui.Body.Content==page;
            string PromptText() => (include.IsChecked==true ? context : "")+input.Text;
            void RefreshChat() {
                bool busy=running!=null,empty=string.IsNullOrWhiteSpace(input.Text);
                int size=PromptText().Length;
                chat.HasWork=busy || !empty;
                send.Content=busy ? "Stop" : "Send";
                send.IsEnabled=busy || (!empty && size<=2000);
                input.IsReadOnly=busy;
                include.IsEnabled=!busy;
                include.Visibility=context.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                status.Text=!busy && size>2000 ? "Shorten by "+(size-2000)+" characters or untick “Include last exchange”." : note;
                status.Visibility=status.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
                badge.Text=name+"  ·  "+(busy ? "Answering…" : empty ? "Return to chat" : "Draft");
                AutomationProperties.SetName(resume,badge.Text);
                if (Here()) ui.Interrupt=busy ? (Action)(()=>running.Cancel()) : null;
            }
            chat.Close=()=>{
                closed=true;
                running?.Cancel();
                sessions.Children.Remove(resume);
                remove();
            };
            chat.Open=()=>{
                if (closed) return;
                ui.Show("Live chat",page,back,header);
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
                if (running==null && send.IsEnabled && !e.IsRepeat) send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            send.Click+=async (_,e)=>{
                if (running!=null) { running.Cancel(); return; }
                if (closed || !send.IsEnabled) return;
                string question=input.Text,prompt=PromptText();
                using (var stop=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    running=stop;
                    inFlight=question;
                    input.Clear();
                    intro.Visibility=Visibility.Collapsed;
                    AddMessage(new Turn("user",question),liveChat:page);
                    var answer=new Turn("assistant","");
                    var update=AddMessage(answer,true,page);
                    note="Connecting…";
                    RefreshChat();
                    ui.Body.ScrollToEnd();
                    string result;
                    try {
                        var response=await Task.Run(()=>inbox.Work(new {type="live",pair,text=prompt},stop.Token,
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
                        note="";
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
                    RefreshChat();
                    if (Here()) input.Focus();
                }
            };
            return chat;
        }
    }
}
