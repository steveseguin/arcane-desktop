using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        static string WorkStatus(string state,bool incoming,bool worker)
        {
            switch (state) {
                case "waiting": return worker ? "Waiting for worker" : "Awaiting review";
                case "review": return worker ? "Received by worker" : incoming ? "Needs your review" : "Awaiting acceptance";
                case "accepted": return "Accepted";
                case "running": return "In progress";
                case "finished": return "Finished";
                case "failed": return "Failed";
                case "stopped": return "Stopped";
                case "stopping": return "Stop requested";
                default: return "No longer paired";
            }
        }

        Func<Task> PairedWork(AppPages ui,AgentInbox inbox,StackPanel stack,Dictionary<string,string> drafts)
        {
            var dialog=ui.Dialog;
            var notice=AppHint(stack,"");
            notice.Name="WorkNotice";
            var content=new StackPanel {Name="WorkContent"};
            var unclaimed=new HashSet<string>();
            string selected=null,reviewer=null,mode="send";
            var live=new StackPanel {Visibility=Visibility.Collapsed};
            stack.Children.Add(live);
            bool manage=false,composeOpen=false,olderOpen=false;
            string S(object obj,string name) => Json.Str(obj,name);
            string Date(object obj,string name) => DateTimeOffset.FromUnixTimeMilliseconds(
                Convert.ToInt64(Json.Get(obj,name))).LocalDateTime.ToString("g");
            string Name(object pair) => string.IsNullOrEmpty(S(pair,"label")) ? S(pair,"peer") :
                S(pair,"label")+" ("+S(pair,"peer")+")";
            string Options(object pair) => (Json.Flag(pair,"live") ? " · Live answers" : "")+
                (Json.Flag(pair,"team") ? " · Draft and review" : "");
            void Heading(StackPanel panel,string title) => panel.Children.Add(new TextBlock {
                Text=title,TextWrapping=TextWrapping.Wrap,FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,9,0,4)});
            StackPanel Row(StackPanel panel) {
                var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
                    Margin=new Thickness(0,6,0,4)};
                panel.Children.Add(row);
                return row;
            }
            TextBox Draft(StackPanel panel,string id,string name,string hint) {
                unclaimed.Remove(id);
                var box=AppField(panel,66);
                box.MaxLength=2000;
                box.Name=name;
                AutomationProperties.SetName(box,hint);
                if (drafts.TryGetValue(id,out var previous)) box.Text=previous;
                box.TextChanged+=(_,e)=>{ if (box.Text.Length==0) drafts.Remove(id); else drafts[id]=box.Text; };
                return box;
            }
            Expander Section(string title,StackPanel body,bool open,Action<bool> remember) {
                var section=new Expander {Header=title,Content=body,IsExpanded=open,Margin=new Thickness(0,6,0,6)};
                section.Expanded+=(_,e)=>{ if (e.OriginalSource==section) remember(true); };
                section.Collapsed+=(_,e)=>{ if (e.OriginalSource==section) remember(false); };
                content.Children.Add(section);
                return section;
            }
            async Task Run(object action,string clear=null,bool reading=false) {
                if (ui.Busy) return;
                ui.Busy=true;
                ui.Sending=!reading;
                notice.Text="Checking paired work…";
                try {
                    var token=ui.Closed;
                    var view=await Task.Run(()=>inbox.Work(action,token));
                    if (token.IsCancellationRequested) return;
                    string warning=S(view,"warning");
                    if (clear!=null && Json.Flag(view,"applied")) {
                        drafts.Remove(clear);
                        if (clear=="send") composeOpen=false;
                    }
                    Render(view);
                    notice.Text=string.IsNullOrEmpty(warning) ? "Refresh to check for invitations and replies." : warning;
                    notice.Foreground=string.IsNullOrEmpty(warning) ? Brush("Muted") : System.Windows.Media.Brushes.Firebrick;
                    if (!string.IsNullOrEmpty(warning)) notice.BringIntoView();
                } catch (Exception) {
                    if (!ui.Closed.IsCancellationRequested) {
                        notice.Text="Can’t check paired work. Reconnect to the same Ninja session and refresh before trying again.";
                        notice.BringIntoView();
                        content.IsEnabled=false;
                    }
                } finally { ui.Busy=ui.Sending=false; }
            }
            async Task AskLive(object target,TextBox draft) {
                if (ui.Busy || ui.Streaming) return;
                using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                    string prompt=draft.Text,pair=S(target,"id"),status=null;
                    ui.Streaming=true;
                    var refresh=(Button)ui.Actions.Children[0];
                    refresh.Visibility=content.Visibility=Visibility.Collapsed;
                    var stop=AppAction(ui.Actions,"Stop",()=>cancel.Cancel(),true);
                    stop.Name="WorkStopLive";
                    live.Children.Clear();
                    live.Visibility=Visibility.Visible;
                    var question=AppResult(prompt);
                    question.Background=System.Windows.Media.Brushes.Transparent;
                    question.BorderThickness=new Thickness(0);
                    question.Padding=new Thickness(0,3,0,4);
                    live.Children.Add(question);
                    Heading(live,Name(target)+"  ·  "+S(target,"model"));
                    var output=AppResult("");
                    output.Name="WorkLiveText";
                    output.MaxHeight=220;
                    output.Visibility=Visibility.Collapsed;
                    live.Children.Add(output);
                    notice.Text="Connecting for a live answer…";
                    ui.Body.ScrollToTop();
                    try {
                        var reply=await Task.Run(()=>inbox.Work(new {type="live",pair,text=prompt},cancel.Token,
                            value=>dialog.Dispatcher.Invoke(()=>{
                                if (cancel.IsCancellationRequested) return;
                                notice.Text="Answering live…";
                                output.Visibility=Visibility.Visible;
                                output.Text=value;
                                output.ScrollToEnd();
                            })));
                        status=S(reply,"status");
                    } catch (Exception) { status="interrupted"; }
                    finally {
                        ui.Actions.Children.Remove(stop);
                        refresh.Visibility=content.Visibility=Visibility.Visible;
                        ui.Streaming=false;
                    }
                    if (ui.Closed.IsCancellationRequested) return;
                    if (status=="done" && output.Text.Length>0) {
                        draft.Clear();
                        notice.Text="Live answer · Not saved in Paired work";
                    } else {
                        notice.Text=cancel.IsCancellationRequested ? "Stopped. Your question is still here." :
                            status=="busy" ? "Worker busy or paused. Try again later." :
                            status=="failed" ? "No complete answer. Check the model or try a shorter question." :
                            "Connection lost. The live answer won’t resume.";
                        if (output.Text.Length>0) AppHint(live,"Partial answer");
                    }
                    AppAction(Row(live),"Dismiss",()=>{
                        live.Children.Clear();
                        live.Visibility=Visibility.Collapsed;
                        notice.Text="Refresh to check for invitations and replies.";
                    });
                }
            }
            void PairCard(StackPanel panel,object item) {
                string pair=S(item,"id"),phase=S(item,"phase");
                Heading(panel,Name(item));
                if (phase=="paired") {
                    unclaimed.Remove(pair);
                    AppHint(panel,(Json.Flag(item,"online") ? "Ninja connected" : "Ninja offline")+
                        "  ·  "+(S(item,"model") ?? "Human review")+Options(item)+"  ·  Until "+Date(item,"expires"));
                    var fields=new StackPanel();
                    var edit=new Expander {Header="Name on this PC",Content=fields,IsExpanded=drafts.ContainsKey(pair)};
                    panel.Children.Add(edit);
                    var label=AppField(fields);
                    string original=S(item,"label") ?? "";
                    label.Text=drafts.TryGetValue(pair,out var changed) ? changed : original;
                    label.MaxLength=32;
                    AutomationProperties.SetName(label,"Name on this PC");
                    var rename=AppAction(Row(fields),"Rename",async ()=>await Run(new {type="rename",pair,label=label.Text},pair),true);
                    rename.IsEnabled=label.Text!=original;
                    label.TextChanged+=(_,e)=>{
                        rename.IsEnabled=label.Text!=original;
                        if (rename.IsEnabled) drafts[pair]=label.Text; else drafts.Remove(pair);
                    };
                    AppAction(Row(panel),"Unpair",async ()=>{
                        if (MessageBox.Show(dialog,"Remove this pairing and stop sharing updates? Work on the other device can continue until it hears from you.",
                            "Unpair computer",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK)
                            await Run(new {type="remove",pair},pair);
                    });
                    return;
                }
                string code=S(item,"code");
                if (code!=null) {
                    AppHint(panel,"Compare all four groups in person or on a trusted call. Confirm on both computers only if they match.");
                    panel.Children.Add(new Border {Background=Brush("Pale"),CornerRadius=new CornerRadius(10),Padding=new Thickness(8,13,8,13),
                        Child=new TextBlock {Text=code,FontSize=22,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center,
                            Foreground=Brush("Violet"),Name="WorkCode"}});
                    AppHint(panel,S(item,"model") is string model ?
                        "Automatic text replies from "+model+" for 30 days."+
                        (Json.Flag(item,"live") ? " Live answers allowed." : "")+
                        (Json.Flag(item,"team") ? " You can share drafts and feedback with a second worker you choose." : "") :
                        "Pairing allows text requests for 30 days. You choose which to accept. Files and computer controls stay private.");
                }
                AppHint(panel,(phase=="pending" ? "Waiting for the other person. " :
                    phase=="confirming" ? "Waiting for their confirmation. " :
                    phase=="invite" ? "Wants to pair with you. " : "")+"Invitation expires "+Date(item,"expires")+".");
                var buttons=Row(panel);
                AppAction(buttons,phase=="invite" ? "Decline" : "Cancel",async ()=>await Run(new {type="remove",pair}));
                if (phase=="invite") AppAction(buttons,"Compare codes",async ()=>await Run(new {type="compare",pair}),true).Name="WorkCompare";
                if (phase=="compare") AppAction(buttons,"Codes match",async ()=>await Run(new {type="confirm",pair,code}),true).Name="WorkConfirm";
            }
            void JobCard(StackPanel panel,object j,object[] paired,object review) {
                string pair=S(j,"pair"),job=S(j,"job"),project=S(j,"project"),digest=S(j,"digest"),status=S(j,"status");
                string draftKey=pair+"/"+job;
                var seq=Json.Get(j,"seq");
                bool incoming=Json.Flag(j,"incoming"),ended=Json.Flag(j,"ended");
                var other=paired.FirstOrDefault(p=>S(p,"id")==pair);
                var model=other==null ? null : S(other,"model");
                if (review!=null) {
                    string reviewState=S(review,"status");
                    bool accepted=new[]{"accepted","running","finished"}.Contains(reviewState) &&
                        (status=="accepted" || status=="running");
                    Heading(panel,"Draft and review  ·  "+(accepted ? "In progress" : WorkStatus(status,false,true)));
                    AppHint(panel,S(j,"peer")+" writes  ·  "+S(review,"peer")+" reviews");
                    if (!ended && status!="stopping")
                        AppHint(panel,accepted ? "Both accepted. You can close Desktop and check back later." :
                            "Wait for both workers to accept before disconnecting.");
                } else Heading(panel,(incoming ? "From " : "To ")+(other==null ? S(j,"peer") : Name(other))+"  ·  "+WorkStatus(status,incoming,model!=null));
                var date=AppHint(panel,(ended ? "Saved until " : "Due ")+Date(j,ended ? "retainUntil" : "deadline"));
                date.Margin=new Thickness(0,0,0,8);
                date.FontSize=13;
                panel.Children.Add(AppResult(S(j,"prompt")));
                if (status=="finished") {
                    AppHint(panel,review!=null ? "Revised answer" : model==null ? "Reply" : "Reply from "+model);
                    panel.Children.Add(AppResult(S(j,"result")));
                }
                if (review!=null && S(review,"status")=="finished")
                    panel.Children.Add(new Expander {Header="Feedback from "+S(review,"peer"),
                        Content=AppResult(S(review,"result")),Margin=new Thickness(0,6,0,0)});
                if (status=="failed" && model!=null)
                    AppHint(panel,"No complete reply. Check the model on the other computer or try a shorter question.");
                if (ended || status=="stopping") return;
                TextBox response=null;
                if (incoming && status!="review") {
                    AppHint(panel,"Your reply");
                    response=Draft(panel,draftKey,"WorkReply","Your reply");
                }
                var row=Row(panel);
                async Task Act(string type) {
                    if ((type=="stop" || type=="fail") && !string.IsNullOrWhiteSpace(response?.Text) &&
                        MessageBox.Show(dialog,"End this request and discard your unsent reply?","End request",
                            MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                    await Run(new {type,pair,job,project,digest,seq,text=type=="finish" ? response.Text : null},type=="start" ? null : draftKey);
                }
                if (response==null) {
                    AppAction(row,incoming ? "Decline" : "Request stop",async ()=>await Act("stop")).Name="WorkStop";
                    if (incoming) AppAction(row,"Accept",async ()=>await Act("accept"),true).Name="WorkAccept";
                } else {
                    var menu=new ContextMenu {Placement=PlacementMode.Bottom};
                    Choice(menu,"Stop this request",async ()=>await Act("stop"));
                    Choice(menu,"Report that I can’t finish",async ()=>await Act("fail"));
                    var more=AppAction(row,"•••",()=>menu.IsOpen=true);
                    AutomationProperties.SetName(more,"More request actions");
                    menu.PlacementTarget=more;
                    if (status=="accepted") AppAction(row,"Mark in progress",async ()=>await Act("start")).Name="WorkStart";
                    var finish=AppAction(row,"Send reply",async ()=>await Act("finish"),true);
                    finish.Name="WorkFinish";
                    finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                    response.TextChanged+=(_,e)=>finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                }
            }
            void Render(object view) {
                content.Children.Clear();
                content.IsEnabled=true;
                unclaimed.Clear();
                unclaimed.UnionWith(drafts.Keys);
                var pairs=(object[])Json.Get(view,"pairs");
                var jobs=(object[])Json.Get(view,"jobs");
                var paired=pairs.Where(p=>S(p,"phase")=="paired").ToArray();
                foreach (var pending in pairs.Except(paired)) PairCard(content,pending);
                if (paired.Length>0) {
                    var compose=new StackPanel();
                    if (jobs.Length==0) {
                        Heading(content,"New request");
                        content.Children.Add(compose);
                    } else {
                        Section("New request",compose,composeOpen || drafts.ContainsKey("send"),open=>composeOpen=open);
                    }
                    var to=new ComboBox {Name="WorkTo",Padding=new Thickness(7)};
                    AutomationProperties.SetName(to,"Paired computer");
                    foreach (var p in paired) to.Items.Add(new ComboBoxItem {Content=Name(p)+(S(p,"model")==null ? "" : "  ·  AI worker"),Tag=S(p,"id")});
                    to.SelectedItem=to.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==selected);
                    if (paired.Length==1 && selected==null && !drafts.ContainsKey("send")) to.SelectedIndex=0;
                    compose.Children.Add(to);
                    var choices=new ComboBox {Name="WorkMode",Padding=new Thickness(7),Margin=new Thickness(0,5,0,0)};
                    var second=new ComboBox {Name="WorkReviewer",Padding=new Thickness(7),Margin=new Thickness(0,5,0,0)};
                    AutomationProperties.SetName(choices,"Answer mode");
                    AutomationProperties.SetName(second,"Reviewer");
                    compose.Children.Add(choices);
                    compose.Children.Add(second);
                    var destination=AppHint(compose,"");
                    destination.Name="WorkDestination";
                    var draft=Draft(compose,"send","WorkText","Text request");
                    object Target(string id) => paired.FirstOrDefault(p=>S(p,"id")==id);
                    var send=AppAction(Row(compose),"Send request",async ()=>{
                        if (mode=="live") await AskLive(Target(selected),draft);
                        else await Run(new {type=mode,pair=selected,reviewer,text=draft.Text},"send");
                    },true);
                    send.Name="WorkSend";
                    void Update() {
                        var target=Target(selected);
                        string model=S(target,"model");
                        bool team=mode=="team",stream=mode=="live",online=Json.Flag(target,"online");
                        second.Visibility=team ? Visibility.Visible : Visibility.Collapsed;
                        var other=Target(reviewer);
                        string offline=online && (!team || other==null || Json.Flag(other,"online")) ? "" : "Ninja offline. Delivery may wait. ";
                        string roles=other==null ? "Choose a reviewer." : model==S(other,"model") ?
                            "Both use "+model+"." : model+" writes. "+S(other,"model")+" reviews.";
                        destination.Text=target==null ? "Choose a computer to see who will answer." :
                            stream ? (online ? "Live from "+model+". Keep this window open. This question won’t be saved as a task." :
                                "Ninja is offline. Reconnect and refresh to ask live.") :
                            team ? (second.Items.Count<2 ? "Pair another worker with Draft and review enabled." :
                                offline+roles+
                                " They share your question, a draft and feedback for one revision.") :
                            offline+(model==null ? "A person reviews the request." : "Automatic reply from "+model+".")+
                            " Only this text is shared. Requests last up to 24 hours. Copies stay for seven more days.";
                        send.Content=team ? "Send to both" : stream ? "Ask live" : model==null ? "Send request" : "Ask worker";
                        send.IsEnabled=target!=null && !string.IsNullOrWhiteSpace(draft.Text) &&
                            (!team || other!=null && reviewer!=selected) && (!stream || online);
                    }
                    bool changing=false;
                    void Choose() {
                        changing=true;
                        selected=(string)(to.SelectedItem as ComboBoxItem)?.Tag;
                        var target=Target(selected);
                        choices.Items.Clear();
                        choices.Items.Add(new ComboBoxItem {Content="Ask and come back later",Tag="send"});
                        if (Json.Flag(target,"live")) choices.Items.Add(new ComboBoxItem {Content="Live answer",Tag="live"});
                        if (Json.Flag(target,"team")) choices.Items.Add(new ComboBoxItem {Content="Draft and review",Tag="team"});
                        choices.Visibility=choices.Items.Count>1 ? Visibility.Visible : Visibility.Collapsed;
                        choices.SelectedItem=choices.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==mode) ?? choices.Items[0];
                        mode=(string)((ComboBoxItem)choices.SelectedItem).Tag;
                        second.Items.Clear();
                        second.Items.Add(new ComboBoxItem {Content="Choose a reviewer…"});
                        foreach (var p in paired.Where(p=>Json.Flag(p,"team") && S(p,"id")!=selected))
                            second.Items.Add(new ComboBoxItem {Content=Name(p)+"  ·  Reviewer",Tag=S(p,"id")});
                        second.SelectedItem=second.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==reviewer) ?? second.Items[0];
                        reviewer=(string)((ComboBoxItem)second.SelectedItem).Tag;
                        changing=false;
                        Update();
                    }
                    to.SelectionChanged+=(_,e)=>{ mode="send"; reviewer=null; Choose(); };
                    choices.SelectionChanged+=(_,e)=>{
                        if (changing) return;
                        mode=(string)(choices.SelectedItem as ComboBoxItem)?.Tag;
                        Update();
                    };
                    second.SelectionChanged+=(_,e)=>{
                        if (changing) return;
                        reviewer=(string)(second.SelectedItem as ComboBoxItem)?.Tag;
                        Update();
                    };
                    draft.TextChanged+=(_,e)=>Update();
                    Choose();
                }
                var computers=new StackPanel();
                if (paired.Length>0)
                    Section("Manage computers",computers,manage,open=>manage=open);
                else content.Children.Add(computers);
                var available=(object[])Json.Get(view,"available");
                if (available.Length>0) {
                    Heading(computers,"Pair a computer");
                    AppHint(computers,"Choose a device in your room. Open Paired work there or use the worker’s pairing command.");
                    var pick=new ComboBox {Name="WorkPeer",ItemsSource=available,Padding=new Thickness(7)};
                    AutomationProperties.SetName(pick,"Computer to invite");
                    computers.Children.Add(pick);
                    var invite=AppAction(Row(computers),"Invite",async ()=>await Run(new {type="invite",peer=pick.SelectedItem}),true);
                    invite.Name="WorkInvite";
                    invite.IsEnabled=false;
                    pick.SelectionChanged+=(_,e)=>invite.IsEnabled=pick.SelectedItem!=null;
                } else if (pairs.Length==0) AppHint(computers,"No other computers available. Connect both to the same private Ninja room.");
                foreach (var p in paired) PairCard(computers,p);
                var visible=jobs.Where(j=>S(j,"role")!="reviewer").ToArray();
                object Review(object j) => S(j,"role")=="writer" ? jobs.FirstOrDefault(r=>
                    S(r,"role")=="reviewer" && S(r,"project")==S(j,"project") && S(r,"job")==S(j,"job")) : null;
                var active=visible.Where(j=>!Json.Flag(j,"ended")).OrderByDescending(j=>Json.Flag(j,"incoming")).ToArray();
                foreach (var job in active) JobCard(content,job,paired,Review(job));
                // A refresh can retire a request or remove a pairing while someone
                // is typing. Keep the text accessible, outside any send action.
                foreach (var key in unclaimed.ToArray()) {
                    var job=jobs.FirstOrDefault(j=>S(j,"pair")+"/"+S(j,"job")==key);
                    var recovery=new StackPanel();
                    content.Children.Insert(0,recovery);
                    Heading(recovery,job==null ? "Unsent text" : "Unsent reply to "+S(job,"peer"));
                    AppHint(recovery,(job==null ? "The connection is no longer available." : "This request has ended.")+
                        " Copy the text you want to keep before leaving.");
                    Draft(recovery,key,"WorkUnsent","Unsent text on this PC");
                }
                var past=visible.Where(j=>Json.Flag(j,"ended")).ToArray();
                int show=active.Length==0 && past.Length>0 ? 1 : 0;
                if (show==1) JobCard(content,past[0],paired,Review(past[0]));
                if (past.Length>show) {
                    var history=new StackPanel();
                    Section("Past requests ("+(past.Length-show)+")",history,olderOpen,open=>olderOpen=open);
                    foreach (var job in past.Skip(show)) JobCard(history,job,paired,Review(job));
                }
            }
            stack.Children.Add(content);
            return ()=>Run(new {type="refresh"},reading:true);
        }
    }
}
