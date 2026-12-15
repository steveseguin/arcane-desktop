using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        internal Window AgentDialog()
        {
            var dialog=AppDialog("Agents",out var stack);
            string file=Path.ChangeExtension(settings.ServicePath,".agents");
            AgentInbox inbox;
            try { inbox=new AgentInbox(file); }
            catch (Exception) {
                AppHint(stack,"Can’t read the saved connection. Reset it to connect again.");
                inbox=null;
            }
            var setup=new StackPanel();
            stack.Children.Add(setup);
            TextBox PathField(StackPanel parent,string title,string initial,string name,string filename) {
                AppHint(parent,title);
                var row=new DockPanel();
                parent.Children.Add(row);
                var left=new StackPanel();
                var right=new StackPanel();
                DockPanel.SetDock(right,Dock.Right);
                row.Children.Add(right);
                row.Children.Add(left);
                var field=AppField(left);
                field.Name=name;
                AutomationProperties.SetName(field,title);
                field.Height=double.NaN;
                field.MinHeight=36;
                field.MaxHeight=82;
                field.Text=initial;
                var browse=AppAction(right,"Browse…",()=>{
                    var picker=new OpenFileDialog {Title="Find "+filename,Filter=filename+"|"+filename};
                    if (picker.ShowDialog(dialog)==true)
                        field.Text=filename=="session.json" ? Path.GetDirectoryName(picker.FileName) : picker.FileName;
                });
                AutomationProperties.SetName(browse,"Find "+filename);
                return field;
            }
            AppHint(setup,"Send a message without loading a model. Start Ninja P2P in a private room first.");
            var folder=PathField(setup,"Your Ninja ID or session folder",inbox?.Folder,"AgentFolder","session.json");
            var paths=new StackPanel();
            var details=new Expander {Header="Connection settings",Content=paths,IsExpanded=!File.Exists(file),Margin=new Thickness(0,12,0,0)};
            setup.Children.Add(details);
            var node=PathField(paths,"Node.js 20 or later",inbox?.Node,"AgentNode","node.exe");
            var adapter=PathField(paths,"Ninja MCP adapter",inbox?.Adapter,"AgentAdapter","vdo-mcp-p2p.js");
            AppHint(setup,"Connect runs the selected Ninja script as you. Use a trusted installation. Arcane saves these paths and the last 16 request references on this PC.");
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            setup.Children.Add(actions);
            AppAction(actions,"Setup guide ↗",()=>Browse("https://github.com/steveseguin/arcane-desktop/blob/main/docs/agents.md"));
            var page=new StackPanel {Visibility=Visibility.Collapsed};
            stack.Children.Add(page);
            var identity=AppHint(page,"");
            var people=new StackPanel {Name="AgentPeers"};
            page.Children.Add(new ScrollViewer {Content=people,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var selected=new TextBlock {TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold};
            page.Children.Add(selected);
            AppHint(page,"Only this message is shared. Verify the selected IDs with their owners before sending.");
            var message=AppField(page,78);
            message.Name="AgentMessage";
            AutomationProperties.SetName(message,"Message to selected agents");
            message.MaxLength=AgentInbox.MaxText;
            var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
            page.Children.Add(buttons);
            AppAction(buttons,"Paired work…",()=>WorkDialog(inbox,dialog).ShowDialog()).Foreground=Brush("Violet");
            var notice=AppHint(stack,"");
            notice.Margin=new Thickness(0,4,0,6);
            notice.Name="AgentNotice";
            var recent=new StackPanel {Name="AgentRecent"};
            stack.Children.Add(recent);
            Button send=null;
            string[] Selection() => people.Children.OfType<CheckBox>().Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag).ToArray();
            void Update() {
                var recipients=Selection();
                int count=recipients.Length;
                selected.Text=count>0 && people.Children.Count>4 ? "To "+string.Join(", ",recipients) : "";
                selected.Visibility=selected.Text=="" ? Visibility.Collapsed : Visibility.Visible;
                send.IsEnabled=count>0 && count<=AgentInbox.MaxPeers && !string.IsNullOrWhiteSpace(message.Text);
                send.Content=count>0 ? "Send to "+count : "Send";
                foreach (var choice in people.Children.OfType<CheckBox>())
                    choice.IsEnabled=count<AgentInbox.MaxPeers || choice.IsChecked==true;
            }
            void ShowInbox() {
                setup.Visibility=Visibility.Collapsed;
                page.Visibility=Visibility.Visible;
                identity.Text="Sending as "+inbox.Sender+"  ·  "+(!inbox.Online ? "Ninja is offline. Check your sidecar and refresh." :
                    inbox.Peers.Length==0 ? "No agents available. Check the room and refresh." : "Choose up to four agents");
                people.Children.Clear();
                foreach (var id in inbox.Peers) {
                    var choice=new CheckBox {Content=new TextBlock {Text=id,TextWrapping=TextWrapping.Wrap,MaxWidth=384},
                        Tag=id,Margin=new Thickness(0,3,0,3)};
                    AutomationProperties.SetName(choice,id);
                    choice.Click+=(_,e)=>Update();
                    people.Children.Add(choice);
                }
                Update();
                recent.Children.Clear();
                if (inbox.Recent.Any())
                    recent.Children.Add(new TextBlock {Text="Recent requests",FontSize=16,FontWeight=FontWeights.SemiBold});
                foreach (var ticket in inbox.Recent) {
                    var row=new DockPanel {Margin=new Thickness(0,10,0,5)};
                    var time=new TextBlock {Text=ticket.When,FontSize=12,Foreground=Brush("Muted"),Margin=new Thickness(8,2,0,0)};
                    if (ticket.Id!=null) row.ToolTip="Ninja request ID  "+ticket.Id;
                    DockPanel.SetDock(time,Dock.Right);
                    row.Children.Add(time);
                    row.Children.Add(new TextBlock {Text=ticket.Peer+"  ·  "+(ticket.Status ?? "Send uncertain · check Ninja before resending"),
                        FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
                    recent.Children.Add(row);
                    if (!string.IsNullOrEmpty(ticket.Reply))
                        recent.Children.Add(new TextBox {Text=ticket.Reply,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                            Padding=new Thickness(7),MaxHeight=116,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                }
            }

            var closed=new CancellationTokenSource();
            bool sending=false;
            dialog.Closing+=(_,e)=>{ if (sending) e.Cancel=true; };
            dialog.Closed+=(_,e)=>{ closed.Cancel(); closed.Dispose(); };
            async Task RunAgents(bool submit) {
                if (!stack.IsEnabled) return;
                string[] recipients=submit ? Selection() : Array.Empty<string>();
                string request=message.Text;
                bool first=setup.Visibility==Visibility.Visible;
                sending=submit;
                stack.IsEnabled=false;
                notice.Text=submit ? "Sending…" : "Checking Ninja…";
                try {
                    if (first) {
                        try { inbox.Configure(node.Text,adapter.Text,folder.Text); }
                        catch (ArgumentException ex) { details.IsExpanded=true; notice.Text=ex.Message; return; }
                    }
                    using (var stop=CancellationTokenSource.CreateLinkedTokenSource(closed.Token)) {
                        stop.CancelAfter(TimeSpan.FromSeconds(15));
                        await Task.Run(()=>inbox.Sync(recipients,request,stop.Token));
                    }
                    if (closed.IsCancellationRequested) return;
                    ShowInbox();
                    if (submit) message.Clear();
                    notice.Text=submit ? "Queued. Refresh to check for replies." : "";
                } catch (Exception) {
                    if (closed.IsCancellationRequested) return;
                    if (first) {
                        details.IsExpanded=true;
                        notice.Text="Can’t connect. Check Node, the Ninja packages and your session.";
                    }
                    else {
                        ShowInbox();
                        identity.Text="Refresh to check which agents are available.";
                        people.Children.Clear();
                        Update();
                        notice.Text=submit ? "Send interrupted. Check recent requests and Ninja, then refresh." :
                            "Can’t check Ninja. Showing previous information. Refresh or reopen Agents.";
                    }
                } finally { stack.IsEnabled=true; sending=false; }
            }
            if (File.Exists(file)) {
                AppAction(actions,"Forget",()=>{
                    if (MessageBox.Show(dialog,"Remove all local agent connections, pairing keys, jobs and recent requests? Messages and work on other computers will remain.",
                        "Forget agents",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
                    try {
                        var jobs=Path.ChangeExtension(file,".jobs");
                        using (AgentInbox.LockWork(jobs)) { File.Delete(jobs); File.Delete(file); }
                        dialog.Close();
                    }
                    catch (Exception) { notice.Text="Couldn’t remove the saved connection."; }
                });
            }
            var connect=AppAction(actions,"Connect",async ()=>await RunAgents(false),true);
            connect.Name="AgentConnect";
            connect.IsEnabled=inbox!=null;
            AppAction(buttons,"Refresh",async ()=>await RunAgents(false)).Name="AgentRefresh";
            send=AppAction(buttons,"Send",async ()=>await RunAgents(true),true);
            send.Name="AgentSend";
            message.TextChanged+=(_,e)=>Update();
            return dialog;
        }
    }
}
