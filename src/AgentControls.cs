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
        internal PeerLink Connections;

        sealed class ProjectRequest
        {
            internal readonly string Id,Name,Text;
            internal readonly string Nonce=Guid.NewGuid().ToString("N");
            internal ProjectRequest(string id,string name,string text) { Id=id; Name=name; Text=text; }
        }

        internal void DelegateProject(string projectId,string task)
        {
            if (Busy) { Notice("Finish the current reply before delegating."); return; }
            var name=ProjectName(projectId);
            if (name==null) { Notice("Reopen this project before sending a task."); return; }
            var ui=new AppPages(this);
            AgentPage(ui,ui.Dialog.Close,new ProjectRequest(projectId,name,task ?? ""));
            ui.Dialog.ShowDialog();
        }

        void AgentPage(AppPages ui,Action home,ProjectRequest request=null)
        {
            var dialog=ui.Dialog;
            var landing=new StackPanel();
            var setup=new StackPanel();
            ui.Show("Agents",landing,home);
            string file=Path.ChangeExtension(settings.ServicePath,".agents");
            if (Connections==null) Connections=new PeerLink(file);
            AgentInbox inbox;
            try { inbox=new AgentInbox(file); }
            catch (Exception) {
                AppHint(landing,"Can’t read the saved connection. Choose Forget to reset it.");
                inbox=null;
            }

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
            var guidance=AppHint(setup,"Use the same private Ninja room on both computers. This PC doesn’t need a model.");
            var folder=PathField(setup,"Your Ninja ID or session folder",inbox?.Folder,"AgentFolder","session.json");
            if (!File.Exists(file)) {
                var ids=AgentInbox.LocalIds(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".ninja-p2p"));
                if (ids.Length==1) folder.Text=ids[0];
                else if (ids.Length>1) {
                    var choose=AppAction(setup,"Choose a saved Ninja ID…");
                    var menu=new ContextMenu {PlacementTarget=choose,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                    foreach (string id in ids) Choice(menu,id,()=>folder.Text=id);
                    choose.Click+=(_,e)=>menu.IsOpen=true;
                }
            }
            var paths=new StackPanel();
            var details=new Expander {Name="AgentPaths",Header="Connection settings",Content=paths,Margin=new Thickness(0,12,0,0)};
            setup.Children.Add(details);
            var node=PathField(paths,"Node.js 20 or later",inbox?.Node,"AgentNode","node.exe");
            var adapter=PathField(paths,"Ninja MCP adapter",inbox?.Adapter,"AgentAdapter","vdo-mcp-p2p.js");
            if (!File.Exists(file)) {
                if (!File.Exists(node.Text))
                    guidance.Text="First, install Node.js and Ninja using the setup guide. Already installed? Check Connection settings.";
                else if (!File.Exists(adapter.Text))
                    guidance.Text="Use the setup guide to install Ninja and its MCP adapter. Already installed? Check Connection settings.";
            }
            AppHint(setup,"Use a trusted adapter. It runs with your Windows permissions.");
            AppHint(paths,"Paths and the last 16 request references stay on this PC.");
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            setup.Children.Add(actions);
            AppAction(ui.Actions,"Setup guide ↗",()=>Browse("https://github.com/steveseguin/arcane-desktop/blob/main/docs/agents.md")).Foreground=Brush("Violet");
            var page=new StackPanel();
            var jobs=new StackPanel();
            TextBox message=null;
            var error=AppHint(landing,"");
            error.Visibility=Visibility.Collapsed;
            error.Foreground=System.Windows.Media.Brushes.Firebrick;
            error.Name="ConnectionError";
            void ShowError(string reason) {
                error.Text=reason;
                error.Foreground=System.Windows.Media.Brushes.Firebrick;
                error.Visibility=Visibility.Visible;
                error.BringIntoView();
            }
            var tabs=new DockPanel {Margin=new Thickness(24,5,24,5)};
            var bar=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Columns=2};
            var background=new Border {Background=Brush("Pale"),Padding=new Thickness(3),CornerRadius=new CornerRadius(11),Child=bar};
            tabs.Children.Add(background);
            var messages=AppAction(bar,"Messages");
            var work=AppAction(bar,"Paired work");
            messages.Name="AgentMessages";
            work.Name="AgentWork";
            bool paired=false,connected=false;
            var drafts=new System.Collections.Generic.Dictionary<string,string>();
            Func<Task> readWork=null;
            void Switch(bool showWork) {
                if (ui.Busy || showWork==paired) return;
                paired=showWork;
                OpenTab();
                if (paired) _=readWork();
            }
            void OpenTab() {
                ui.Show("Agents",paired ? jobs : page,()=>{
                    if (ui.LeaveAgents?.Invoke()!=false) AgentPage(ui,home);
                },tabs);
                foreach (var tab in new[]{messages,work}) {
                    bool current=(tab==work)==paired;
                    tab.Background=current ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent;
                    tab.Foreground=Brush(current ? "Violet" : "Muted");
                    tab.FontWeight=current ? FontWeights.SemiBold : FontWeights.Normal;
                    tab.Padding=new Thickness(11,6,11,6);
                    AutomationProperties.SetItemStatus(tab,current ? "Selected" : "");
                }
                var refresh=AppAction(ui.Actions,"Refresh",async ()=>{ if (paired) await readWork(); else await RunAgents(false); });
                refresh.Name=paired ? "WorkRefresh" : "AgentRefresh";
                refresh.Foreground=Brush("Violet");
            }
            var identity=AppHint(page,"");
            var people=new StackPanel {Name="AgentPeers"};
            page.Children.Add(new ScrollViewer {Content=people,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var selected=new TextBlock {TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold};
            page.Children.Add(selected);
            AppHint(page,"Verify IDs with their owners. Use Paired work to compare codes.");
            message=AppField(page,78);
            message.Name="AgentMessage";
            AutomationProperties.SetName(message,"Message to selected agents");
            message.MaxLength=AgentInbox.MaxText;
            var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
            page.Children.Add(buttons);
            var notice=AppHint(page,"");
            notice.Margin=new Thickness(0,4,0,6);
            notice.Name="AgentNotice";
            var recent=new StackPanel {Name="AgentRecent"};
            page.Children.Add(recent);
            Button send=null;
            readWork=PairedWork(ui,inbox,jobs,drafts,OpenTab,()=>!string.IsNullOrWhiteSpace(message.Text),request);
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
            void ShowInbox(bool keepSelection=false) {
                var chosen=keepSelection ? Selection() : Array.Empty<string>();
                if (chosen.Except(inbox.Peers).Any()) chosen=Array.Empty<string>();
                identity.Text="Sending as "+inbox.Sender+"  ·  "+(!inbox.Online ? "Ninja is offline. Restart it and refresh." :
                    inbox.Peers.Length==0 ? "No agents available. Check the room and refresh." : "Choose up to four agents");
                message.IsEnabled=inbox.Peers.Length>0 || message.Text.Length>0;
                people.Children.Clear();
                foreach (var id in inbox.Peers) {
                    var choice=new CheckBox {Content=new TextBlock {Text=id,TextWrapping=TextWrapping.Wrap,MaxWidth=384},
                        Tag=id,IsChecked=chosen.Contains(id),Margin=new Thickness(0,3,0,3)};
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
                        recent.Children.Add(AppResult(ticket.Reply));
                }
            }

            async Task RunAgents(bool submit,bool openWork=false) {
                if (ui.Busy) return;
                string[] recipients=submit ? Selection() : Array.Empty<string>();
                string body=message.Text;
                bool first=!connected;
                ui.Sending=submit;
                ui.Busy=true;
                var feedback=first ? error : notice;
                feedback.Visibility=Visibility.Visible;
                feedback.Foreground=Brush("Muted");
                feedback.Text=submit ? "Sending…" : "Checking Ninja…";
                try {
                    if (first) {
                        try { inbox.Configure(node.Text,adapter.Text,folder.Text); }
                        catch (FileNotFoundException ex) { details.IsExpanded=true; ShowError(ex.Message); return; }
                        catch (ArgumentException ex) { ShowError(ex.Message); return; }
                    }
                    using (var stop=CancellationTokenSource.CreateLinkedTokenSource(ui.Closed)) {
                        stop.CancelAfter(TimeSpan.FromSeconds(15));
                        await Task.Run(()=>inbox.Sync(recipients,body,stop.Token));
                    }
                    if (ui.Closed.IsCancellationRequested) return;
                    if (first) { connected=true; paired=openWork; OpenTab(); }
                    ShowInbox(!submit);
                    if (submit) message.Clear();
                    notice.Text=submit ? "Queued. Refresh to check for replies." : "";
                    notice.Visibility=submit ? Visibility.Visible : Visibility.Collapsed;
                    recent.Margin=new Thickness(0,submit ? 0 : 12,0,0);
                } catch (Exception) {
                    if (ui.Closed.IsCancellationRequested) return;
                    if (first) {
                        details.IsExpanded=true;
                        ShowError(Connections.Running ? "Couldn’t open the room. Go back, open Agents and reconnect." :
                            "Can’t connect. Check Node, the Ninja packages and your session.");
                    }
                    else {
                        ShowInbox();
                        identity.Text="Refresh to check which agents are available.";
                        people.Children.Clear();
                        Update();
                        notice.Text=submit ? "Send interrupted. Check recent requests and Ninja, then refresh." :
                            "Can’t check Ninja. Showing previous information. Refresh or reopen Agents.";
                    }
                } finally { ui.Busy=ui.Sending=false; }
                // Start the read in this UI turn. Do not expose a usable Messages
                // tab between connecting and populating Paired work.
                if (openWork && connected && !ui.Closed.IsCancellationRequested) await readWork();
            }
            if (Connections.Saved || !File.Exists(file)) {
                QuickSetup(ui,landing,setup,inbox,async ()=>{
                    node.Text=inbox.Node;
                    adapter.Text=inbox.Adapter;
                    folder.Text=inbox.Folder;
                    await RunAgents(false,openWork:true);
                },()=>AgentPage(ui,home,request),()=>SharePage(ui,inbox,()=>AgentPage(ui,home,request)));
            } else landing.Children.Insert(0,setup);
            if (File.Exists(file) || Connections.Saved) {
                AppAction(Connections.Saved ? (Panel)landing : actions,Connections.Saved ? "Forget this room…":"Forget",()=>{
                    string question=Connections.Saved ?
                        "Stop sharing and remove this room’s inbox, pairing keys, AI permissions, jobs and recent requests from this PC? Connection tools stay installed." :
                        "Remove all local agent connections, pairing keys, jobs and recent requests?";
                    if (MessageBox.Show(dialog,question+" Messages and work on other computers will remain.",
                        "Forget agents",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                    try {
                        var path=Path.ChangeExtension(file,".jobs");
                        using (AgentInbox.LockWork(path)) {
                            if (Connections.Saved) { Sharing?.Dispose(); Connections.Forget(); }
                            File.Delete(path);
                            File.Delete(file);
                        }
                        dialog.Close();
                    }
                    catch (Exception) { ShowError("Couldn’t remove the saved connection. Close any other Arcane window and try again."); }
                });
            }
            messages.Click+=(_,e)=>Switch(false);
            work.Click+=(_,e)=>Switch(true);
            var pair=AppAction(actions,File.Exists(Path.ChangeExtension(file,".jobs")) ? "Paired work" : "Pair a computer",
                async ()=>await RunAgents(false,openWork:true));
            pair.Name="AgentPair";
            pair.IsEnabled=inbox!=null;
            var connect=AppAction(actions,"Connect",async ()=>await RunAgents(false),true);
            connect.Name="AgentConnect";
            connect.IsEnabled=inbox!=null;
            if (request!=null) {
                connect.Visibility=Visibility.Collapsed;
                var info=AppHint(landing,"Project · "+request.Name+"\nOpen paired work to review the text and choose a recipient. This task stays on this PC until you send it.");
                landing.Children.Remove(info);
                landing.Children.Insert(0,info);
            }

            send=AppAction(buttons,"Send",async ()=>await RunAgents(true),true);
            send.Name="AgentSend";
            message.TextChanged+=(_,e)=>Update();
        }
    }
}
