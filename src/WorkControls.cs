using System;
using System.Collections.Generic;
using System.Linq;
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
            string selected=null;
            bool manage=false,composeOpen=false,olderOpen=false;
            string S(object obj,string name) => Json.Str(obj,name);
            string Date(object obj,string name) => DateTimeOffset.FromUnixTimeMilliseconds(
                Convert.ToInt64(Json.Get(obj,name))).LocalDateTime.ToString("g");
            string Name(object pair) => string.IsNullOrEmpty(S(pair,"label")) ? S(pair,"peer") :
                S(pair,"label")+" ("+S(pair,"peer")+")";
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
            void PairCard(StackPanel panel,object item) {
                string pair=S(item,"id"),phase=S(item,"phase");
                Heading(panel,Name(item));
                if (phase=="paired") {
                    unclaimed.Remove(pair);
                    AppHint(panel,(Json.Flag(item,"online") ? "Ninja connected" : "Ninja offline")+
                        "  ·  "+(S(item,"model") ?? "Human review")+"  ·  Until "+Date(item,"expires"));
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
                        "This worker can answer automatically with "+model+" for 30 days. Only text you send is shared." :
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
            void JobCard(StackPanel panel,object j,object[] paired) {
                string pair=S(j,"pair"),job=S(j,"job"),project=S(j,"project"),digest=S(j,"digest"),status=S(j,"status");
                string draftKey=pair+"/"+job;
                var seq=Json.Get(j,"seq");
                bool incoming=Json.Flag(j,"incoming"),ended=Json.Flag(j,"ended");
                var other=paired.FirstOrDefault(p=>S(p,"id")==pair);
                var model=other==null ? null : S(other,"model");
                Heading(panel,(incoming ? "From " : "To ")+(other==null ? S(j,"peer") : Name(other))+"  ·  "+WorkStatus(status,incoming,model!=null));
                var date=AppHint(panel,(ended ? "Saved until " : "Due ")+Date(j,ended ? "retainUntil" : "deadline"));
                date.Margin=new Thickness(0,0,0,8);
                date.FontSize=13;
                panel.Children.Add(AppResult(S(j,"prompt")));
                if (status=="finished") {
                    AppHint(panel,model==null ? "Reply" : "Reply from "+model);
                    panel.Children.Add(AppResult(S(j,"result")));
                }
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
                    var destination=AppHint(compose,"");
                    destination.Name="WorkDestination";
                    var draft=Draft(compose,"send","WorkText","Text request");
                    var send=AppAction(Row(compose),"Send request",async ()=>await Run(new {type="send",pair=selected,text=draft.Text},"send"),true);
                    send.Name="WorkSend";
                    void Update() {
                        selected=(string)(to.SelectedItem as ComboBoxItem)?.Tag;
                        var target=paired.FirstOrDefault(p=>S(p,"id")==selected);
                        string model=target==null ? null : S(target,"model");
                        destination.Text=target==null ? "Choose a computer to see who will answer." :
                            (!Json.Flag(target,"online") ? "Ninja offline. Delivery may wait. " : "")+
                            (model==null ? "A person reviews the request." : "Automatic reply from "+model+".")+
                            " Only this text is shared. Requests last up to 24 hours. Copies stay for seven more days.";
                        send.Content=model==null ? "Send request" : "Ask worker";
                        send.IsEnabled=selected!=null && !string.IsNullOrWhiteSpace(draft.Text);
                    }
                    to.SelectionChanged+=(_,e)=>Update();
                    draft.TextChanged+=(_,e)=>Update();
                    Update();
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
                var active=jobs.Where(j=>!Json.Flag(j,"ended")).OrderByDescending(j=>Json.Flag(j,"incoming")).ToArray();
                foreach (var job in active) JobCard(content,job,paired);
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
                var past=jobs.Where(j=>Json.Flag(j,"ended")).ToArray();
                int show=active.Length==0 && past.Length>0 ? 1 : 0;
                if (show==1) JobCard(content,past[0],paired);
                if (past.Length>show) {
                    var history=new StackPanel();
                    Section("Past requests ("+(past.Length-show)+")",history,olderOpen,open=>olderOpen=open);
                    foreach (var job in past.Skip(show)) JobCard(history,job,paired);
                }
            }
            stack.Children.Add(content);
            return ()=>Run(new {type="refresh"},reading:true);
        }
    }
}
