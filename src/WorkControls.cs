using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        static string WorkStatus(string state,bool incoming)
        {
            switch (state) {
                case "waiting": return "Awaiting review";
                case "review": return incoming ? "Needs your review" : "Awaiting acceptance";
                case "accepted": return "Accepted";
                case "running": return "In progress";
                case "finished": return "Finished";
                case "failed": return "Failed";
                case "stopped": return "Stopped";
                case "stopping": return "Stop requested";
                default: return "No longer paired";
            }
        }

        internal Window WorkDialog(AgentInbox inbox,Window owner)
        {
            var dialog=AppDialog("Paired work",out var stack);
            if (owner.IsLoaded) dialog.Owner=owner;
            var closed=new CancellationTokenSource();
            dialog.Closed+=(_,e)=>{ closed.Cancel(); closed.Dispose(); };
            var notice=AppHint(stack,"");
            notice.Name="WorkNotice";
            var content=new StackPanel {Name="WorkContent"};
            var drafts=new Dictionary<string,string>();
            string selected=null;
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
                var box=AppField(panel,66);
                box.MaxLength=2000;
                box.Name=name;
                AutomationProperties.SetName(box,hint);
                if (drafts.TryGetValue(id,out var previous)) box.Text=previous;
                box.TextChanged+=(_,e)=>drafts[id]=box.Text;
                return box;
            }
            void ShowText(StackPanel panel,string text) {
                panel.Children.Add(new TextBox {Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                    Padding=new Thickness(7),MaxHeight=108,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            }
            async Task Run(object action,string clear=null) {
                if (!stack.IsEnabled) return;
                stack.IsEnabled=false;
                notice.Text="Checking paired work…";
                try {
                    var token=closed.Token;
                    var view=await Task.Run(()=>inbox.Work(action,token));
                    if (token.IsCancellationRequested) return;
                    string warning=S(view,"warning");
                    if (clear!=null && Json.Flag(view,"applied")) drafts.Remove(clear);
                    Render(view);
                    notice.Text=string.IsNullOrEmpty(warning) ? "Refresh to check for invitations, requests and replies." : warning;
                } catch (Exception) {
                    if (!closed.IsCancellationRequested) {
                        notice.Text="Can’t check paired work. Reconnect to the same Ninja session and refresh before trying again.";
                        content.IsEnabled=false;
                    }
                } finally { stack.IsEnabled=true; }
            }
            void PairCard(StackPanel panel,object item) {
                string pair=S(item,"id"),phase=S(item,"phase");
                Heading(panel,Name(item));
                if (phase=="paired") {
                    AppHint(panel,"Text requests until "+Date(item,"expires"));
                    var label=AppField(panel);
                    label.Text=S(item,"label") ?? "";
                    label.MaxLength=32;
                    AutomationProperties.SetName(label,"Name on this PC");
                    var row=Row(panel);
                    AppAction(row,"Rename",async ()=>await Run(new {type="rename",pair,label=label.Text}));
                    AppAction(row,"Unpair",async ()=>{
                        if (MessageBox.Show(dialog,"Remove this pairing and stop sharing updates? Work on the other device can continue until it hears from you.",
                            "Unpair computer",MessageBoxButton.OKCancel,MessageBoxImage.Question)==MessageBoxResult.OK)
                            await Run(new {type="remove",pair});
                    });
                    return;
                }
                string code=S(item,"code");
                if (code!=null) {
                    AppHint(panel,"Compare this code on both screens or over a trusted call. Confirm on both devices only if every group matches.");
                    panel.Children.Add(new TextBlock {Text=code,FontSize=21,FontWeight=FontWeights.SemiBold,
                        Foreground=Brush("Violet"),Name="WorkCode"});
                    AppHint(panel,"Allows text requests for 30 days. Each person decides what to accept. No files or computer controls.");
                }
                AppHint(panel,(phase=="pending" ? "Waiting for the other person. " :
                    phase=="confirming" ? "Waiting for their confirmation. " :
                    phase=="invite" ? "Wants to pair with you. " : "")+"Invitation expires "+Date(item,"expires")+".");
                var buttons=Row(panel);
                AppAction(buttons,phase=="invite" ? "Decline" : "Cancel",async ()=>await Run(new {type="remove",pair}));
                if (phase=="invite") AppAction(buttons,"Compare codes",async ()=>await Run(new {type="compare",pair}),true).Name="WorkCompare";
                if (phase=="compare") AppAction(buttons,"Codes match",async ()=>await Run(new {type="confirm",pair,code}),true).Name="WorkConfirm";
            }
            void JobCard(object j,object[] paired) {
                string pair=S(j,"pair"),job=S(j,"job"),project=S(j,"project"),digest=S(j,"digest"),status=S(j,"status");
                var seq=Json.Get(j,"seq");
                bool incoming=Json.Flag(j,"incoming"),ended=Json.Flag(j,"ended");
                var other=paired.FirstOrDefault(p=>S(p,"id")==pair);
                Heading(content,(incoming ? "From " : "To ")+(other==null ? S(j,"peer") : Name(other))+"  ·  "+WorkStatus(status,incoming));
                AppHint(content,(ended ? "Saved until " : "Due ")+Date(j,ended ? "retainUntil" : "deadline"));
                ShowText(content,S(j,"prompt"));
                if (status=="finished") {
                    AppHint(content,"Reply");
                    ShowText(content,S(j,"result"));
                }
                if (ended || status=="stopping") return;
                TextBox response=null;
                if (incoming && status!="review") {
                    AppHint(content,"Your reply");
                    response=Draft(content,job,"WorkReply","Your reply");
                }
                var row=Row(content);
                Button Act(string title,string type,bool primary=false) => AppAction(row,title,async ()=>
                    await Run(new {type,pair,job,project,digest,seq,text=type=="finish" ? response.Text : null},type=="start" ? null : job),primary);
                Act(incoming && status=="review" ? "Decline" : "Stop","stop").Name="WorkStop";
                if (!incoming) return;
                if (status=="review") Act("Accept","accept",true).Name="WorkAccept";
                else {
                    Act("Can’t finish","fail");
                    if (status=="accepted") Act("Start","start").Name="WorkStart";
                    var finish=Act("Send reply","finish",true);
                    finish.Name="WorkFinish";
                    finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                    response.TextChanged+=(_,e)=>finish.IsEnabled=!string.IsNullOrWhiteSpace(response.Text);
                }
            }
            void Render(object view) {
                content.Children.Clear();
                content.IsEnabled=true;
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
                        content.Children.Add(new Expander {Header="New request",Content=compose,
                            IsExpanded=drafts.ContainsKey("send"),Margin=new Thickness(0,7,0,4)});
                    }
                    var to=new ComboBox {Name="WorkTo",Padding=new Thickness(7)};
                    AutomationProperties.SetName(to,"Paired computer");
                    foreach (var p in paired) to.Items.Add(new ComboBoxItem {Content=Name(p),Tag=S(p,"id")});
                    to.SelectedItem=to.Items.OfType<ComboBoxItem>().FirstOrDefault(i=>(string)i.Tag==selected);
                    if (paired.Length==1 && selected==null && !drafts.ContainsKey("send")) to.SelectedIndex=0;
                    compose.Children.Add(to);
                    AppHint(compose,"Only this text is shared. Allow up to 24 hours for a reply. Both PCs keep a copy for seven more days.");
                    var draft=Draft(compose,"send","WorkText","Text request");
                    var send=AppAction(Row(compose),"Send request",async ()=>await Run(new {type="send",pair=selected,text=draft.Text},"send"),true);
                    send.Name="WorkSend";
                    void Update() {
                        selected=(string)(to.SelectedItem as ComboBoxItem)?.Tag;
                        send.IsEnabled=selected!=null && !string.IsNullOrWhiteSpace(draft.Text);
                    }
                    to.SelectionChanged+=(_,e)=>Update();
                    draft.TextChanged+=(_,e)=>Update();
                    Update();
                }
                var computers=new StackPanel();
                if (paired.Length>0)
                    content.Children.Add(new Expander {Header="Manage computers",Content=computers,Margin=new Thickness(0,7,0,7)});
                else content.Children.Add(computers);
                var available=(object[])Json.Get(view,"available");
                if (available.Length>0) {
                    Heading(computers,"Pair a computer");
                    AppHint(computers,"Choose another Arcane user in this room. Open Paired work on both devices.");
                    var pick=new ComboBox {Name="WorkPeer",ItemsSource=available,Padding=new Thickness(7)};
                    AutomationProperties.SetName(pick,"Computer to invite");
                    computers.Children.Add(pick);
                    var invite=AppAction(Row(computers),"Invite",async ()=>await Run(new {type="invite",peer=pick.SelectedItem}),true);
                    invite.Name="WorkInvite";
                    invite.IsEnabled=false;
                    pick.SelectionChanged+=(_,e)=>invite.IsEnabled=pick.SelectedItem!=null;
                } else if (pairs.Length==0) AppHint(computers,"No other computers available. Connect both to the same private Ninja room.");
                foreach (var p in paired) PairCard(computers,p);
                foreach (var job in jobs.OrderBy(j=>Json.Flag(j,"ended")).ThenByDescending(j=>Json.Flag(j,"incoming"))) JobCard(job,paired);
            }
            AppHeaderAction(stack,"Refresh",async ()=>await Run(new {type="refresh"})).Name="WorkRefresh";
            stack.Children.Add(content);
            dialog.Loaded+=async (_,e)=>await Run(new {type="refresh"});
            return dialog;
        }
    }
}
